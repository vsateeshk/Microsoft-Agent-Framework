using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

namespace ControlTower.Api;

public sealed class SupplyChainOrchestrator : IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly IChatClient _chatClient;
    private readonly HttpClient _httpClient;
    private readonly ILogger<SupplyChainOrchestrator> _logger;
    private McpClient? _warehouseMcpClient;
    private AIAgent _inventoryAgent = null!;
    private AIAgent _routingAgent = null!;
    private AIAgent _retentionAgent = null!;
    private Workflow _concurrentWorkflow = null!;
    private Workflow _groupChatWorkflow = null!;

    public AIAgent RetentionAgent => _retentionAgent;

    public SupplyChainOrchestrator(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<SupplyChainOrchestrator> logger)
    {
        _configuration = configuration;
        _httpClient = httpClientFactory.CreateClient();
        _logger = logger;

        var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
            endpoint = configuration["AzureOpenAI:Endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new InvalidOperationException("Set AZURE_OPENAI_ENDPOINT in AppHost User Secrets.");

        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME")
            ?? configuration["AzureOpenAI:DeploymentName"]
            ?? "gpt-5-mini";
        var azureClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential());
        _chatClient = azureClient.GetChatClient(deployment)
            .AsIChatClient()
            .AsBuilder()
            .UseOpenTelemetry(configure: options => options.EnableSensitiveData = false)
            .Build();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var projectPath = Environment.GetEnvironmentVariable("WAREHOUSE_MCP_PROJECT_PATH")
            ?? _configuration["WarehouseMcp:ProjectPath"]
            ?? Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..", "WarehouseMcp.Server", "WarehouseMcp.Server.csproj"));
        if (!File.Exists(projectPath))
            throw new FileNotFoundException($"Local warehouse MCP server project was not found at '{projectPath}'. Set WAREHOUSE_MCP_PROJECT_PATH.", projectPath);

        _warehouseMcpClient = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "warehouse-inventory-local",
            Command = "dotnet",
            Arguments = ["run", "--project", projectPath, "--no-build"]
        }), cancellationToken: cancellationToken);
        var warehouseTools = (await _warehouseMcpClient.ListToolsAsync(cancellationToken: cancellationToken))
            .Cast<AITool>()
            .ToList();

        _inventoryAgent = _chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Name = "InventoryAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "For a shipment delay, call GetWarehouseInventory and FindAlternateWarehouses using the order SKU and required units. Report which fulfillment centers have stock and their incremental freight costs. Do not reserve stock or claim any inventory mutation.",
                Tools = warehouseTools
            }
        });

        var hostedIssueTools = new List<AITool>();
        var hostedIssueUrl = Environment.GetEnvironmentVariable("HOSTED_ISSUE_MCP_URL")
            ?? _configuration["HostedIssueMcp:Url"];
        if (!string.IsNullOrWhiteSpace(hostedIssueUrl))
        {
            var toolNames = (Environment.GetEnvironmentVariable("HOSTED_ISSUE_MCP_TOOLS")
                ?? _configuration["HostedIssueMcp:AllowedTools"]
                ?? "search_issues,get_issue")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            hostedIssueTools.Add(new HostedMcpServerTool(
                serverName: "carrier-sla-issues",
                serverAddress: hostedIssueUrl)
            {
                AllowedTools = toolNames
            });
        }

        _routingAgent = _chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Name = "LogisticsRoutingAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "Compare alternate carrier and warehouse routes for the delayed order. If a hosted carrier issue MCP tool is available, use the allowed search/get issue tools to find an existing SLA incident; never create or update external tickets. State assumptions and distinguish live MCP evidence from recommendations.",
                Tools = hostedIssueTools
            }
        });

        _retentionAgent = _chatClient.AsAIAgent(
            name: "CustomerRetentionAgent",
            instructions: "Recommend a proportional customer communication and compensation option based on the delay, order value context, and service promise. Prefer service recovery that preserves margin and trust. Do not promise a credit or send a message; this workflow only proposes actions.");

        _concurrentWorkflow = AgentWorkflowBuilder.BuildConcurrent(
            [_inventoryAgent, _routingAgent, _retentionAgent]);
        _groupChatWorkflow = AgentWorkflowBuilder.CreateGroupChatBuilderWith(agents =>
                new RoundRobinGroupChatManager(agents) { MaximumIterationCount = 3 })
            .AddParticipants([_inventoryAgent, _routingAgent, _retentionAgent])
            .WithName("OrderDelayGroupChat")
            .WithDescription("Inventory, logistics, and retention specialists negotiate one actionable port-delay recovery plan.")
            .Build();
    }

    public async Task<DelayPlanResponse> SimulatePortDelayAsync(
        SimulatePortDelayRequest alert,
        Func<ControlTowerTraceEvent, Task>? onTrace = null,
        CancellationToken cancellationToken = default)
    {
        var planId = Guid.NewGuid().ToString("N");
        var alertJson = JsonSerializer.Serialize(alert);
        var analysisPrompt = $"""
            A live port delay alert was received for order {alert.OrderId}: {alertJson}
            Gather independent inventory, routing/SLA, and customer-retention findings. The InventoryAgent must call the local warehouse MCP tools.
            The LogisticsRoutingAgent should inspect existing SLA issues through the configured hosted MCP tools when available.
            Return only your specialist recommendation and supporting evidence; do not execute changes.
            """;

        await PublishAsync(new ControlTowerTraceEvent("event", "PortDelayEvent", $"Order {alert.OrderId}: {alert.DelayHours}h port delay reported by {alert.CarrierCode}."), onTrace);

        var concurrentTask = RunWorkflowAsync(
            _concurrentWorkflow,
            analysisPrompt,
            "concurrent",
            onTrace,
            cancellationToken);
        var calculationTask = CalculateFreightAndEtaAsync(alert, onTrace, cancellationToken);
        var carrierComplianceTask = QueryCarrierComplianceAsync(alert, planId, onTrace, cancellationToken);
        await Task.WhenAll(concurrentTask, calculationTask, carrierComplianceTask);

        var concurrentFindings = await concurrentTask;
        var calculation = await calculationTask;
        var compliance = await carrierComplianceTask;

        var groupPrompt = $"""
            Negotiate a single recovery recommendation for this delayed order.
            ALERT: {alertJson}
            PARALLEL SPECIALIST FINDINGS: {concurrentFindings}
            CODE INTERPRETER CALCULATION: {calculation}
            CARRIER COMPLIANCE AGENT (A2A) FINDING: {compliance}
            Select a warehouse, carrier/reroute, revised ETA, and an optional customer discount/credit. Explain the trade-offs and point out anything requiring a human business decision. Do not execute a reservation, compensation, or ticket mutation.
            """;

        var negotiatedPlan = await RunWorkflowAsync(
            _groupChatWorkflow,
            groupPrompt,
            "group-chat",
            onTrace,
            cancellationToken);

        return new DelayPlanResponse(
            planId,
            alert,
            concurrentFindings,
            calculation,
            negotiatedPlan,
            _configuration["CarrierCompliance:BaseUrl"] ?? "http://carrier-compliance",
            []);
    }

    private async Task<string> CalculateFreightAndEtaAsync(
        SimulatePortDelayRequest alert,
        Func<ControlTowerTraceEvent, Task>? onTrace,
        CancellationToken cancellationToken)
    {
        var now = alert.EventTime == default ? DateTimeOffset.UtcNow : alert.EventTime;
        var originalEta = alert.OriginalEta == default ? now.AddDays(2) : alert.OriginalEta;
        var revisedEta = originalEta.AddHours(alert.DelayHours);
        var requestBody = new
        {
            orderId = alert.OrderId,
            units = alert.Units,
            delayHours = alert.DelayHours,
            originalEta,
            revisedEta,
            orderValueUsd = alert.OrderValueUsd,
            incrementalFreightPerUnitUsd = alert.IncrementalFreightPerUnitUsd,
            freeDwellHours = alert.FreeDwellHours,
            penaltyPerContainerHourUsd = alert.PenaltyPerContainerHourUsd,
            containerCount = alert.ContainerCount,
            proposedCustomerCreditPercent = alert.ProposedCustomerCreditPercent
        };
        var baseAddress = _configuration["FreightCalculator:BaseUrl"] ?? "http://freight-calculator";
        using var response = await _httpClient.PostAsJsonAsync(
            new Uri(new Uri(baseAddress.TrimEnd('/') + "/"), "api/freight/calculate"),
            requestBody,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<FreightCalculationResponse>(cancellationToken: cancellationToken))?.Calculation
            ?? "Code Interpreter service returned no calculation text.";
        await PublishAsync(new ControlTowerTraceEvent("calculation", "FreightSlaCodeInterpreter", result), onTrace);
        return result;
    }

    private async Task<string> QueryCarrierComplianceAsync(
        SimulatePortDelayRequest alert,
        string planId,
        Func<ControlTowerTraceEvent, Task>? onTrace,
        CancellationToken cancellationToken)
    {
        var baseAddress = _configuration["CarrierCompliance:BaseUrl"] ?? "http://carrier-compliance";
        var uri = new Uri(new Uri(baseAddress.TrimEnd('/') + "/"), "a2a/carrier-compliance/message:stream");
        var requestBody = new
        {
            message = new
            {
                kind = "message",
                role = 1,
                parts = new[]
                {
                    new
                    {
                        kind = "text",
                        text = $"Assess carrier {alert.CarrierCode} on lane {alert.Origin} to {alert.Destination}. Order {alert.OrderId} has a reported {alert.DelayHours}-hour delay caused by: {alert.DelayReason}. Determine SLA breach implications, required evidence, and escalation steps. No real contract was supplied, so state any assumptions.",
                        metadata = new { }
                    }
                },
                messageId = $"{planId}-carrier-review",
                contextId = alert.OrderId
            }
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = JsonContent.Create(requestBody)
            };
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var body = await ReadA2AStreamAsync(response, cancellationToken);
            await PublishAsync(new ControlTowerTraceEvent("a2a", "CarrierComplianceService", body), onTrace);
            return body;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            _logger.LogWarning(exception, "Carrier compliance A2A call failed for order {OrderId}", alert.OrderId);
            var fallback = $"A2A compliance service unavailable for this demo run: {exception.Message}";
            await PublishAsync(new ControlTowerTraceEvent("a2a", "CarrierComplianceService", fallback), onTrace);
            return fallback;
        }
    }

    private static async Task<string> ReadA2AStreamAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.Content.Headers.ContentType?.MediaType?.Contains("event-stream", StringComparison.OrdinalIgnoreCase) ?? true)
            return await response.Content.ReadAsStringAsync(cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var payload = new StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                payload.AppendLine(line[5..].TrimStart());
            }
        }
        return payload.Length == 0 ? "A2A stream completed without data events." : payload.ToString();
    }

    private static async Task<string> RunWorkflowAsync(
        Workflow workflow,
        string prompt,
        string phase,
        Func<ControlTowerTraceEvent, Task>? onTrace,
        CancellationToken cancellationToken)
    {
        var resultText = new StringBuilder();
        var messages = new List<ChatMessage> { new(ChatRole.User, prompt) };
        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, messages);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));

        await foreach (WorkflowEvent workflowEvent in run.WatchStreamAsync().WithCancellation(cancellationToken))
        {
            if (workflowEvent is AgentResponseUpdateEvent updateEvent)
            {
                var text = updateEvent.Update.Text;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    resultText.Append(text);
                    await PublishAsync(new ControlTowerTraceEvent(phase, updateEvent.ExecutorId, text), onTrace);
                }
            }
            else if (workflowEvent is WorkflowOutputEvent output)
            {
                var outputMessages = output.As<List<ChatMessage>>();
                var finalText = outputMessages?.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text;
                if (!string.IsNullOrWhiteSpace(finalText))
                    resultText.Clear().Append(finalText);
            }
        }

        return resultText.Length == 0 ? "No agent recommendation was produced." : resultText.ToString();
    }

    private static Task PublishAsync(ControlTowerTraceEvent item, Func<ControlTowerTraceEvent, Task>? onTrace) =>
        onTrace is null ? Task.CompletedTask : onTrace(item);

    private sealed record FreightCalculationResponse(string Calculation);

    public async ValueTask DisposeAsync()
    {
        if (_warehouseMcpClient is not null)
            await _warehouseMcpClient.DisposeAsync();
        _httpClient.Dispose();
    }
}
