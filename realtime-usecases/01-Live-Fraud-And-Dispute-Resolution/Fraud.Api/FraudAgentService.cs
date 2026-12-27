using System.Collections.Concurrent;
using System.Text.Json;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel.Connectors.Qdrant;
using Qdrant.Client;
using QdrantVectorStoreType = Microsoft.SemanticKernel.Connectors.Qdrant.QdrantVectorStore;

namespace Fraud.Api;

public sealed class FraudAgentService
{
    private readonly IConfiguration _configuration;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IChatClient _chatClient;
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly QdrantClient _qdrantClient;
    private readonly QdrantVectorStoreType _vectorStore;
    private readonly string _collectionName;
    private readonly CustomerRiskContextProvider _riskContext = new();
    private readonly ConcurrentDictionary<string, AgentSession> _conversationSessions = new();
    private readonly ConcurrentDictionary<string, PendingApproval> _pendingApprovals = new();
    private AIAgent _triageAgent = null!;
    private AIAgent _investigationAgent = null!;
    private AIAgent _resolutionAgent = null!;
    private AIAgent _approvalAgent = null!;
    private Workflow _handoffWorkflow = null!;
    private Workflow _sequentialWorkflow = null!;
    private VectorStoreCollection<Guid, BankingPolicyRecord> _policies = null!;

    public FraudAgentService(IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        _configuration = configuration;
        _loggerFactory = loggerFactory;

        var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
            endpoint = configuration["AzureOpenAI:Endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new InvalidOperationException("Set AZURE_OPENAI_ENDPOINT or AzureOpenAI:Endpoint in User Secrets.");
        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME")
            ?? configuration["AzureOpenAI:DeploymentName"]
            ?? "gpt-5-mini";
        var embeddingDeployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_EMBEDDING_DEPLOYMENT")
            ?? configuration["AzureOpenAI:EmbeddingDeployment"]
            ?? "text-embedding-3-small";

        var azureClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential());
        _chatClient = azureClient.GetChatClient(deployment).AsIChatClient();
        _embeddingGenerator = azureClient.GetEmbeddingClient(embeddingDeployment).AsIEmbeddingGenerator();

        _collectionName = configuration["Qdrant:Collection"] ?? "banking_policies";
        _qdrantClient = new QdrantClient(
            Environment.GetEnvironmentVariable("QDRANT_HOST") ?? configuration["Qdrant:Host"] ?? "localhost",
            int.TryParse(Environment.GetEnvironmentVariable("QDRANT_PORT"), out var port)
                ? port
                : configuration.GetValue("Qdrant:Port", 6334));
        _vectorStore = new QdrantVectorStoreType(_qdrantClient, ownsClient: true);
    }

    public AIAgent ConversationAgent => _triageAgent;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _policies = _vectorStore.GetCollection<Guid, BankingPolicyRecord>(_collectionName);
        await _policies.EnsureCollectionExistsAsync(cancellationToken);
        await SeedPoliciesAsync(cancellationToken);
        BuildAgents();
    }

    public async Task<string> CreateConversationAsync(CancellationToken cancellationToken = default)
    {
        var session = await _triageAgent.CreateSessionAsync(cancellationToken);
        var id = Guid.NewGuid().ToString("N");
        _conversationSessions[id] = session;
        return id;
    }

    public async Task<SessionMessageResponse?> SendConversationMessageAsync(
        string sessionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_conversationSessions.TryGetValue(sessionId, out var session))
            return null;

        var response = await _triageAgent.RunAsync(message, session, cancellationToken: cancellationToken);
        return new SessionMessageResponse(sessionId, response.Text);
    }

    public async Task<TransactionAnalysis> AnalyzeAsync(
        TransactionAlert transaction,
        string topology = "handoff",
        CancellationToken cancellationToken = default,
        Func<WorkflowEventDto, Task>? onEvent = null)
    {
        var caseId = Guid.NewGuid().ToString("N");
        var prompt = $"""
            Analyze this live card transaction alert. Use the ledger lookup tool for transaction {transaction.TransactionId}.
            Transaction: {JsonSerializer.Serialize(transaction)}
            Return a structured risk decision with riskLevel, reason, recommendedAction, and requiresHumanReview.
            Do not claim to freeze a card or issue a refund; those are gated actions.
            """;

        var triageSession = await _triageAgent.CreateSessionAsync(cancellationToken);
        var typedResponse = await _triageAgent.RunAsync<TransactionTriage>(prompt, triageSession, cancellationToken: cancellationToken);
        var triage = typedResponse.Result ?? new TransactionTriage(
            "review", "The model returned no typed result; analyst review is required.", "investigate", true);
        await PublishAsync(new WorkflowEventDto("LiveTransactionTriageAgent", $"Structured triage: {triage.RiskLevel} risk; {triage.RecommendedAction}. {triage.Reason}"), onEvent);

        var workflowPrompt = $"""
            Live fraud case {caseId}. Transaction event: {JsonSerializer.Serialize(transaction)}
            Structured triage: {JsonSerializer.Serialize(triage)}
            Inspect relevant banking policy and fraud-pattern context; explain the disposition. Never perform financial side effects.
            """;
        var workflow = string.Equals(topology, "sequential", StringComparison.OrdinalIgnoreCase)
            ? _sequentialWorkflow
            : _handoffWorkflow;
        var (summary, events) = await RunWorkflowAsync(workflow, workflowPrompt, cancellationToken, onEvent);

        ApprovalView? approval = null;
        var requiresGate = transaction.Amount > 500m || transaction.CorporateCard;
        if (requiresGate)
        {
            var toolPrompt = transaction.CorporateCard
                ? $"Freeze the corporate card for transaction {transaction.TransactionId}, customer {transaction.CustomerId}. Use card identifier CARD-{transaction.CustomerId} and explain the fraud reason."
                : $"Issue a refund of {transaction.Amount:0.00} USD for transaction {transaction.TransactionId}.";
            var approvalSession = await _approvalAgent.CreateSessionAsync(cancellationToken);
            var approvalResponse = await _approvalAgent.RunAsync(toolPrompt, approvalSession, cancellationToken: cancellationToken);
            var approvalRequest = approvalResponse.Messages
                .SelectMany(message => message.Contents)
                .OfType<ToolApprovalRequestContent>()
                .FirstOrDefault();

            if (approvalRequest is not null)
            {
                var approvalId = Guid.NewGuid().ToString("N");
                _pendingApprovals[approvalId] = new PendingApproval(approvalSession, approvalRequest);
                var call = (FunctionCallContent)approvalRequest.ToolCall;
                approval = new ApprovalView(
                    approvalId,
                    call.Name,
                    JsonSerializer.Serialize(call.Arguments),
                    "Pending analyst decision");
                events.Add(new WorkflowEventDto("ApprovalGate", $"Approval required for {call.Name}: {approval.Arguments}"));
                await PublishAsync(events[^1], onEvent);
            }
            else
            {
                events.Add(new WorkflowEventDto("ApprovalGate", "Policy requires analyst review. The tool did not produce a resumable approval request; no action was executed."));
                await PublishAsync(events[^1], onEvent);
            }
        }

        return new TransactionAnalysis(caseId, transaction, triage, summary, events, approval);
    }

    public async Task<string?> DecideApprovalAsync(
        string approvalId,
        ApprovalDecision decision,
        CancellationToken cancellationToken = default)
    {
        if (!_pendingApprovals.TryRemove(approvalId, out var pending))
            return null;

        var responseMessage = new ChatMessage(
            ChatRole.User,
            [pending.Request.CreateResponse(decision.Approved)]);
        var result = await _approvalAgent.RunAsync(responseMessage, pending.Session, cancellationToken: cancellationToken);
        return result.Text;
    }

    private void BuildAgents()
    {
        var lookupTool = AIFunctionFactory.Create(FraudTools.LookupTransaction);
        var triageOptions = new ChatClientAgentOptions
        {
            Name = "LiveTransactionTriageAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "You triage card transaction alerts. Call LookupTransaction for the supplied transaction ID. When asked to classify an alert, return a structured decision and flag high-value or corporate-card cases for analyst review. When participating in the case workflow, provide a concise triage note and ALWAYS hand off to FraudInvestigationAgent; do not resolve the case yourself. Never claim financial side effects occurred.",
                Tools = [lookupTool]
            },
            AIContextProviders = [_riskContext]
        };
        _triageAgent = _chatClient.AsAIAgent(triageOptions);

        var investigationOptions = new ChatClientAgentOptions
        {
            Name = "FraudInvestigationAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "Investigate the supplied transaction using the ledger lookup tool and retrieved compliance/chargeback policy context. Cite policy titles in your findings. After investigation, ALWAYS hand off to DisputeResolutionAgent. Do not authorize actions.",
                Tools = [lookupTool]
            },
            AIContextProviders = [CreatePolicySearchProvider()]
        };
        _investigationAgent = _chatClient.AsAIAgent(investigationOptions);

        _resolutionAgent = _chatClient.AsAIAgent(
            name: "DisputeResolutionAgent",
            instructions: "Summarize a customer-safe dispute resolution plan, identify any evidence still needed, and state whether a human decision is required. Never execute a refund or card freeze.");

        var refundFunction = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(FraudTools.IssueRefund));
        var freezeFunction = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(FraudTools.FreezeCorporateCard));
        _approvalAgent = _chatClient.AsAIAgent(
            name: "AnalystApprovalGate",
            instructions: "When explicitly asked for an eligible refund or corporate-card freeze, call exactly the matching protected tool with the supplied arguments. Never report success before the tool returns. The tool will pause for an analyst decision.",
            tools: [refundFunction, freezeFunction]);

#pragma warning disable MAAIW001
        _handoffWorkflow = AgentWorkflowBuilder.CreateHandoffBuilderWith(_triageAgent)
            .WithHandoffs(_triageAgent, [_investigationAgent])
            .WithHandoffs([_investigationAgent], _resolutionAgent)
            .Build();
#pragma warning restore MAAIW001

        _sequentialWorkflow = AgentWorkflowBuilder.BuildSequential(
            "FraudReviewSequential",
            _triageAgent,
            _investigationAgent,
            _resolutionAgent);
    }

    private TextSearchProvider CreatePolicySearchProvider()
    {
        async Task<IEnumerable<TextSearchProvider.TextSearchResult>> SearchPolicies(
            string query,
            CancellationToken cancellationToken)
        {
            var embedding = await _embeddingGenerator.GenerateAsync(query, cancellationToken: cancellationToken);
            var search = _policies.SearchAsync(
                embedding.Vector,
                3,
                new VectorSearchOptions<BankingPolicyRecord>(),
                cancellationToken);
            var results = new List<TextSearchProvider.TextSearchResult>();
            await foreach (var result in search.WithCancellation(cancellationToken))
            {
                results.Add(new TextSearchProvider.TextSearchResult
                {
                    SourceName = result.Record.Title,
                    SourceLink = $"bank-policy://{result.Record.DocumentId}",
                    Text = $"{result.Record.Title}\n{result.Record.Content}"
                });
            }
            return results;
        }

        return new TextSearchProvider(
            SearchPolicies,
            new TextSearchProviderOptions
            {
                SearchTime = TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke
            });
    }

    private async Task SeedPoliciesAsync(CancellationToken cancellationToken)
    {
        var records = new[]
        {
            new BankingPolicyRecord
            {
                DocumentId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                Title = "Card dispute intake and provisional credit",
                Content = "For a reported duplicate or unauthorized card purchase, record the transaction identifier, amount, merchant, customer statement, and contact timestamp. A provisional credit above $500 requires a second-person analyst approval. Preserve the original ledger entry and disclose the investigation timeline."
            },
            new BankingPolicyRecord
            {
                DocumentId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
                Title = "Corporate card containment policy",
                Content = "A suspected compromise of a corporate card must be escalated to the corporate account administrator. Card freeze requires an authorized fraud analyst approval and a documented reason. Never store or request a full primary account number in an agent prompt or case note."
            },
            new BankingPolicyRecord
            {
                DocumentId = Guid.Parse("33333333-3333-3333-3333-333333333333"),
                Title = "Chargeback evidence and response windows",
                Content = "Retain transaction authorization metadata, merchant descriptor, customer communication, and delivery or service evidence. The dispute team reviews scheme-specific deadlines before responding. A similarity match to a historical fraud pattern is an investigative signal, not proof of fraud."
            },
            new BankingPolicyRecord
            {
                DocumentId = Guid.Parse("44444444-4444-4444-4444-444444444444"),
                Title = "Analyst decision and audit separation",
                Content = "High-value refunds and corporate card freezes require an authenticated analyst decision. Record approver identity, decision, rationale, timestamp, and the exact proposed tool arguments. The person or model that proposes an action must not be treated as its approver."
            }
        };

        foreach (var record in records)
        {
            var embedding = await _embeddingGenerator.GenerateAsync(record.Content, cancellationToken: cancellationToken);
            record.ContentVector = embedding.Vector;
            await _policies.UpsertAsync(record, cancellationToken);
        }
    }

    private static async Task<(string Summary, List<WorkflowEventDto> Events)> RunWorkflowAsync(
        Workflow workflow,
        string prompt,
        CancellationToken cancellationToken,
        Func<WorkflowEventDto, Task>? onEvent)
    {
        var events = new List<WorkflowEventDto>();
        var messages = new List<ChatMessage> { new(ChatRole.User, prompt) };
        var summary = string.Empty;

        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, messages);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));
        await foreach (WorkflowEvent workflowEvent in run.WatchStreamAsync().WithCancellation(cancellationToken))
        {
            if (workflowEvent is AgentResponseUpdateEvent updateEvent)
            {
                var text = updateEvent.Update.Text;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    summary += text;
                    var item = new WorkflowEventDto(updateEvent.ExecutorId, text);
                    events.Add(item);
                    await PublishAsync(item, onEvent);
                }
            }
            else if (workflowEvent is WorkflowOutputEvent output)
            {
                var outputMessages = output.As<List<ChatMessage>>();
                summary = outputMessages?.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text ?? summary;
            }
        }

        return (summary, events);
    }

    private static Task PublishAsync(WorkflowEventDto item, Func<WorkflowEventDto, Task>? onEvent) =>
        onEvent is null ? Task.CompletedTask : onEvent(item);

    private sealed record PendingApproval(AgentSession Session, ToolApprovalRequestContent Request);
}
