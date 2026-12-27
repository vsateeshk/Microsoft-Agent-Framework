using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.VectorData;
using Microsoft.SemanticKernel.Connectors.Qdrant;
using ModelContextProtocol.Client;
using Qdrant.Client;
using QdrantVectorStoreType = Microsoft.SemanticKernel.Connectors.Qdrant.QdrantVectorStore;

namespace Healthcare.Api;

public sealed class HealthcareOrchestrator : IAsyncDisposable
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<HealthcareOrchestrator> _logger;
    private readonly IChatClient _chatClient;
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly HttpClient _httpClient;
    private readonly QdrantClient _qdrantClient;
    private readonly QdrantVectorStoreType _vectorStore;
    private readonly string _collectionName;
    private readonly ConcurrentDictionary<string, AgentSession> _intakeSessions = new();
    private readonly ConcurrentDictionary<string, PendingApproval> _pendingApprovals = new();
    private McpClient? _ehrMcpClient;
    private VectorStoreCollection<Guid, ClinicalKnowledgeRecord> _clinicalKnowledge = null!;
    private IReadOnlyList<AITool> _ehrTools = [];
    private AIAgent _intakeAgent = null!;
    private AIAgent _clinicalAgent = null!;
    private AIAgent _coverageAgent = null!;
    private AIAgent _evidenceReviewAgent = null!;
    private AIAgent _clinicalSummaryAgent = null!;
    private AIAgent _clinicianApprovalAgent = null!;
    private Workflow _concurrentEvidenceWorkflow = null!;
    private Workflow _sequentialSummaryWorkflow = null!;

    public AIAgent IntakeAgent => _intakeAgent;

    public HealthcareOrchestrator(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        ILogger<HealthcareOrchestrator> logger)
    {
        _configuration = configuration;
        _logger = logger;
        _httpClient = httpClientFactory.CreateClient();

        var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT");
        if (string.IsNullOrWhiteSpace(endpoint))
            endpoint = configuration["AzureOpenAI:Endpoint"];
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new InvalidOperationException("Set AZURE_OPENAI_ENDPOINT in AppHost User Secrets.");

        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME")
            ?? configuration["AzureOpenAI:DeploymentName"]
            ?? "gpt-5-mini";
        var embeddingDeployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_EMBEDDING_DEPLOYMENT")
            ?? configuration["AzureOpenAI:EmbeddingDeployment"]
            ?? "text-embedding-3-small";
        var azureClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential());
        _chatClient = azureClient.GetChatClient(deployment)
            .AsIChatClient()
            .AsBuilder()
            .UseOpenTelemetry(configure: options => options.EnableSensitiveData = false)
            .Build();
        _embeddingGenerator = azureClient.GetEmbeddingClient(embeddingDeployment).AsIEmbeddingGenerator();

        _collectionName = configuration["Qdrant:Collection"] ?? "clinical_prior_auth";
        _qdrantClient = new QdrantClient(
            Environment.GetEnvironmentVariable("QDRANT_HOST") ?? configuration["Qdrant:Host"] ?? "localhost",
            int.TryParse(Environment.GetEnvironmentVariable("QDRANT_PORT"), out var port)
                ? port
                : configuration.GetValue("Qdrant:Port", 6334));
        _vectorStore = new QdrantVectorStoreType(_qdrantClient, ownsClient: true);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _clinicalKnowledge = _vectorStore.GetCollection<Guid, ClinicalKnowledgeRecord>(_collectionName);
        await _clinicalKnowledge.EnsureCollectionExistsAsync(cancellationToken);
        await SeedClinicalKnowledgeAsync(cancellationToken);
        await ConnectEhrMcpAsync(cancellationToken);
        BuildAgents();
    }

    public async Task<string> CreateIntakeSessionAsync(CancellationToken cancellationToken = default)
    {
        var session = await _intakeAgent.CreateSessionAsync(cancellationToken);
        var sessionId = Guid.NewGuid().ToString("N");
        _intakeSessions[sessionId] = session;
        return sessionId;
    }

    public async Task<PatientFollowUpResponse?> SendFollowUpAsync(
        string sessionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_intakeSessions.TryGetValue(sessionId, out var session))
            return null;

        var response = await _intakeAgent.RunAsync(message, session, cancellationToken: cancellationToken);
        return new PatientFollowUpResponse(sessionId, response.Text);
    }

    public async Task<HealthcareTriageResponse> RunHybridTriageAsync(
        PatientIntakeRequest request,
        Func<HealthcareTraceEvent, Task>? onTrace = null,
        CancellationToken cancellationToken = default)
    {
        var caseId = Guid.NewGuid().ToString("N");
        var sessionId = await CreateIntakeSessionAsync(cancellationToken);
        var session = _intakeSessions[sessionId];
        var initialPrompt = $"""
            Begin a synthetic patient intake for case {caseId}. Patient key {request.PatientKey}, encounter {request.EncounterId}, age {request.Age}.
            Patient's own symptom statement: {request.Symptoms}
            Requested service: {request.RequestedService}. Clinical reason: {request.ClinicalReason}. Payer plan: {request.PayerPlan}.
            Call GetPatientSummary and FindAppointmentSlots for this synthetic record. Ask a concise follow-up question if a safety-critical intake field is missing. Return a structured administrative intake classification; do not diagnose or recommend treatment.
            """;
        var intakeResult = await _intakeAgent.RunAsync<IntakeTriage>(initialPrompt, session, cancellationToken: cancellationToken);
        var intake = intakeResult.Result ?? new IntakeTriage(
            "clinician-review", "Typed intake response unavailable; clinician review is required.", true, ["Model returned no typed result"]);
        await PublishAsync(new HealthcareTraceEvent("intake", "PatientIntakeAgent", $"Urgency {intake.Urgency}: {intake.Summary}"), onTrace);

        var evidencePrompt = $"""
            Evaluate this synthetic healthcare operations case. Cite clinical guideline and payer criterion titles/source URIs returned from the Qdrant context.
            Patient key: {request.PatientKey}; age: {request.Age}; encounter: {request.EncounterId}.
            Patient-reported symptoms: {request.Symptoms}
            Requested service: {request.RequestedService}; clinical reason: {request.ClinicalReason}; synthetic plan: {request.PayerPlan}.
            Structured intake result: {JsonSerializer.Serialize(intake)}
            Use EHR MCP tools to read synthetic history/allergies and check scheduling availability. Do not diagnose, prescribe, or finalize a care decision. Explain missing evidence and uncertainty.
            """;
        var (concurrentEvidence, concurrentEvents) = await RunWorkflowAsync(
            _concurrentEvidenceWorkflow,
            evidencePrompt,
            "concurrent-check",
            onTrace,
            cancellationToken);
        _ = concurrentEvents;

        var summaryPrompt = $"""
            Produce a careful clinician-facing and operations-facing summary for case {caseId}.
            Intake: {JsonSerializer.Serialize(intake)}
            Concurrent clinical and insurance check results: {concurrentEvidence}
            Requested procedure: {request.RequestedService}; reason: {request.ClinicalReason}; plan: {request.PayerPlan}.
            Include an administrative prior-authorization recommendation (ready for clinician review / more information required / criteria not demonstrated), evidence citations, key missing items, and a plain-language patient-safe summary. Explicitly state that this synthetic demo is not a diagnosis, actual coverage determination, or care recommendation. Do not approve or sign off.
            """;
        var (finalSummary, summaryEvents) = await RunWorkflowAsync(
            _sequentialSummaryWorkflow,
            summaryPrompt,
            "sequential-summary",
            onTrace,
            cancellationToken);
        _ = summaryEvents;

        var approvalPrompt = $"""
            This is case {caseId}, patient key {request.PatientKey}, encounter {request.EncounterId}.
            Clinical/administrative summary: {finalSummary}
            Proposed authorization/care coordination decision: clinician review required.
            You must call ClinicianSignOff exactly once with the case ID, patient key, recommendation "requires clinician sign-off", and a brief rationale that reflects the summary. The function call must remain pending until an authorized clinician makes an explicit decision. Never state that sign-off has already happened.
            """;
        var approvalSession = await _clinicianApprovalAgent.CreateSessionAsync(cancellationToken);
        var approvalResponse = await _clinicianApprovalAgent.RunAsync(approvalPrompt, approvalSession, cancellationToken: cancellationToken);
        var requestContent = approvalResponse.Messages
            .SelectMany(message => message.Contents)
            .OfType<ToolApprovalRequestContent>()
            .FirstOrDefault();

        ClinicianApprovalView? approval = null;
        if (requestContent is not null)
        {
            var approvalId = Guid.NewGuid().ToString("N");
            _pendingApprovals[approvalId] = new PendingApproval(approvalSession, requestContent, caseId);
            var call = (FunctionCallContent)requestContent.ToolCall;
            approval = new ClinicianApprovalView(
                approvalId,
                call.Name,
                JsonSerializer.Serialize(call.Arguments),
                "Pending clinician decision");
            await PublishAsync(new HealthcareTraceEvent("approval", "ClinicianApprovalGate", $"Mandatory clinician sign-off requested: {approval.Arguments}"), onTrace);
        }
        else
        {
            await PublishAsync(new HealthcareTraceEvent("approval-error", "ClinicianApprovalGate", "The mandatory approval tool did not pause. The case is not signed off; retry or escalate through a clinician."), onTrace);
        }

        return new HealthcareTriageResponse(
            caseId,
            sessionId,
            request,
            intake,
            concurrentEvidence,
            finalSummary,
            _configuration["InsurancePayer:BaseUrl"] ?? "http://insurance-payer-a2a",
            approval,
            []);
    }

    public async Task<string?> DecideApprovalAsync(
        string approvalId,
        ClinicianDecisionRequest decision,
        CancellationToken cancellationToken = default)
    {
        if (!_pendingApprovals.TryRemove(approvalId, out var pending))
            return null;

        var message = new ChatMessage(ChatRole.User, [pending.Request.CreateResponse(decision.Approved)]);
        var response = await _clinicianApprovalAgent.RunAsync(message, pending.Session, cancellationToken: cancellationToken);
        return $"Case {pending.CaseId}: {(decision.Approved ? "approved" : "rejected")} by demo clinician {decision.ClinicianId}. {decision.Rationale ?? "No additional rationale supplied."} Tool result: {response.Text}";
    }

    private async Task ConnectEhrMcpAsync(CancellationToken cancellationToken)
    {
        var projectPath = Environment.GetEnvironmentVariable("EHR_MCP_PROJECT_PATH")
            ?? _configuration["EhrMcp:ProjectPath"]
            ?? Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..", "EhrMcp.Server", "EhrMcp.Server.csproj"));
        if (!File.Exists(projectPath))
            throw new FileNotFoundException($"Local EHR MCP project was not found at '{projectPath}'. Set EHR_MCP_PROJECT_PATH.", projectPath);

        _ehrMcpClient = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "synthetic-ehr-scheduling-local",
            Command = "dotnet",
            Arguments = ["run", "--project", projectPath, "--no-build"]
        }), cancellationToken: cancellationToken);
        _ehrTools = (await _ehrMcpClient.ListToolsAsync(cancellationToken: cancellationToken))
            .Cast<AITool>()
            .ToList();
    }

    private void BuildAgents()
    {
        var intakeOptions = new ChatClientAgentOptions
        {
            Name = "PatientIntakeAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "You conduct a respectful, concise administrative intake using only the synthetic data provided. Call GetPatientSummary and FindAppointmentSlots when relevant. Ask clarifying questions for missing facts, summarize the patient's own wording without changing its meaning, and flag potential urgency for a clinician. Do not diagnose, prescribe, or make a clinical disposition.",
                Tools = _ehrTools
            }
        };
        _intakeAgent = _chatClient.AsAIAgent(intakeOptions);

        var clinicalOptions = new ChatClientAgentOptions
        {
            Name = "ClinicalGuidelineAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "You support licensed clinicians by retrieving relevant synthetic triage protocol and coverage evidence. Use the EHR MCP tools to inspect synthetic allergy/history and scheduling availability. Cite the retrieved source title and source URI. Highlight uncertainty and urgent escalation markers for clinician review. Never diagnose or prescribe.",
                Tools = _ehrTools
            },
            AIContextProviders = [CreateClinicalSearchProvider()]
        };
        _clinicalAgent = _chatClient.AsAIAgent(clinicalOptions);

        var payerTool = AIFunctionFactory.Create(RequestPayerReviewAsync);
        var coverageOptions = new ChatClientAgentOptions
        {
            Name = "PriorAuthorizationEvidenceAgent",
            ChatOptions = new ChatOptions
            {
                Instructions = "Review the requested service and plan criteria using the supplied payer policy retrieval context. Then call RequestPayerReview to query the external synthetic InsurancePayerAgent over A2A. Include its result, cite the criteria title/source, identify missing documents, and label the result provisional. Do not represent it as a real coverage decision.",
                Tools = [payerTool]
            },
            AIContextProviders = [CreateClinicalSearchProvider()]
        };
        _coverageAgent = _chatClient.AsAIAgent(coverageOptions);

        _evidenceReviewAgent = _chatClient.AsAIAgent(
            name: "EvidenceCitationReviewAgent",
            instructions: "Normalize the supplied parallel clinical and payer findings into a compact evidence ledger. Preserve source titles, source links, contradictory facts, and missing documentation. Do not add facts not present in the provided material.");
        _clinicalSummaryAgent = _chatClient.AsAIAgent(
            name: "ClinicalPriorAuthSummaryAgent",
            instructions: "Create the final concise clinician-facing clinical triage and prior-authorization summary from the normalized evidence ledger. Show a provisional administrative recommendation and sources. Explicitly state that clinician approval is still required. Do not diagnose, prescribe, or assert that a payer has guaranteed coverage.");

        var signOff = new ApprovalRequiredAIFunction(AIFunctionFactory.Create(ClinicianSignOff));
        _clinicianApprovalAgent = _chatClient.AsAIAgent(
            name: "MandatoryClinicianSignOffAgent",
            instructions: "You are an approval-gate router, not a clinician. When asked to record the clinician's sign-off, call ClinicianSignOff exactly once with the supplied case and patient keys, recommendation, and rationale. The tool is approval-required; never claim the case is signed off before its tool response is approved.",
            tools: [signOff]);

        _concurrentEvidenceWorkflow = AgentWorkflowBuilder.BuildConcurrent(
            [_clinicalAgent, _coverageAgent]);
        _sequentialSummaryWorkflow = AgentWorkflowBuilder.BuildSequential(
            "ClinicalPriorAuthSequentialSummary",
            _evidenceReviewAgent,
            _clinicalSummaryAgent);
    }

    private TextSearchProvider CreateClinicalSearchProvider()
    {
        async Task<IEnumerable<TextSearchProvider.TextSearchResult>> SearchClinicalKnowledge(
            string query,
            CancellationToken cancellationToken)
        {
            var embedding = await _embeddingGenerator.GenerateAsync(query, cancellationToken: cancellationToken);
            var search = _clinicalKnowledge.SearchAsync(
                embedding.Vector,
                4,
                new VectorSearchOptions<ClinicalKnowledgeRecord>(),
                cancellationToken);
            var results = new List<TextSearchProvider.TextSearchResult>();
            await foreach (var result in search.WithCancellation(cancellationToken))
            {
                results.Add(new TextSearchProvider.TextSearchResult
                {
                    SourceName = $"{result.Record.Title} ({result.Record.Source})",
                    SourceLink = result.Record.Source,
                    Text = $"Title: {result.Record.Title}\nSource: {result.Record.Source}\n{result.Record.Content}"
                });
            }
            return results;
        }

        return new TextSearchProvider(
            SearchClinicalKnowledge,
            new TextSearchProviderOptions
            {
                SearchTime = TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke
            });
    }

    private async Task<string> RequestPayerReviewAsync(
        [Description("Synthetic demo patient key; never a real medical record number.")] string patientKey,
        [Description("Synthetic payer plan name.")] string payerPlan,
        [Description("Requested service requiring authorization.")] string requestedService,
        [Description("Clinical reason provided for the administrative coverage review.")] string clinicalReason,
        CancellationToken cancellationToken = default)
    {
        var payerUrl = _configuration["InsurancePayer:BaseUrl"] ?? "http://insurance-payer-a2a";
        var endpoint = new Uri(new Uri(payerUrl.TrimEnd('/') + "/"), "a2a/insurance-prior-auth/message:stream");
        var text = $"Perform a provisional prior-authorization evidence review for synthetic patient {patientKey}, plan {payerPlan}, requested service {requestedService}, clinical reason {clinicalReason}. The payer criteria in the request context are illustrative only; state the criterion names provided, any missing evidence, and a provisional administrative status. Do not make a real coverage commitment.";
        var body = new
        {
            message = new
            {
                kind = "message",
                role = 1,
                parts = new[] { new { kind = "text", text, metadata = new { } } },
                messageId = $"{Guid.NewGuid():N}-payer-review",
                contextId = patientKey
            }
        };

        using var response = await _httpClient.PostAsJsonAsync(endpoint, body, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await ReadA2AResponseAsync(response, cancellationToken);
    }

    private static string ClinicianSignOff(
        [Description("Healthcare case identifier.")] string caseId,
        [Description("Synthetic patient key.")] string patientKey,
        [Description("Recommendation awaiting clinician sign-off.")] string recommendation,
        [Description("Clinical or administrative rationale to be acknowledged by the clinician.")] string rationale) =>
        $"SIMULATED SIGN-OFF RECORDED for case {caseId}, patient {patientKey}. Recommendation: {recommendation}. Rationale: {rationale}. This action does not change an EHR or submit an insurance claim.";

    private async Task SeedClinicalKnowledgeAsync(CancellationToken cancellationToken)
    {
        var seed = new[]
        {
            new ClinicalKnowledgeRecord
            {
                DocumentId = Guid.Parse("a1111111-1111-1111-1111-111111111111"),
                Title = "Synthetic urgent symptom escalation protocol",
                Source = "clinical-protocol://demo/urgent-symptom-escalation-v1",
                Content = "TRAINING FIXTURE — not an official clinical guideline. New or severe chest discomfort, breathing difficulty, sudden weakness, or rapidly worsening symptoms are red-flag examples requiring immediate review by a qualified clinician or emergency response under local policy. Do not use this fixture to diagnose or triage real patients."
            },
            new ClinicalKnowledgeRecord
            {
                DocumentId = Guid.Parse("a2222222-2222-2222-2222-222222222222"),
                Title = "Synthetic outpatient imaging prior-authorization criteria",
                Source = "payer-criteria://demo/imaging-mri-v2",
                Content = "TRAINING FIXTURE — mock plan criteria only, not a contract. The demo imaging plan asks for a clinician order, documented symptoms and duration, relevant examination findings, prior conservative management where applicable, and evidence that the requested imaging matches the clinical question. Missing documents should be labeled as missing; no coverage promise may be made."
            },
            new ClinicalKnowledgeRecord
            {
                DocumentId = Guid.Parse("a3333333-3333-3333-3333-333333333333"),
                Title = "Synthetic payer documentation and appeal checklist",
                Source = "payer-criteria://demo/documentation-and-appeal-v1",
                Content = "TRAINING FIXTURE — not legal or payer policy. An administrative prior-authorization request may include the ordering clinician, diagnosis/reason, requested service and site, supporting visit notes, relevant test results, and plan identifier. If a request is denied or incomplete, route it to an authorized clinician and payer specialist for review; only they can submit an appeal."
            },
            new ClinicalKnowledgeRecord
            {
                DocumentId = Guid.Parse("a4444444-4444-4444-4444-444444444444"),
                Title = "Synthetic patient communication and consent boundary",
                Source = "clinical-operations://demo/patient-communications-v1",
                Content = "TRAINING FIXTURE. Use plain language, preserve the patient's words, minimize sensitive information, and verify identity/consent through an authorized channel before sharing medical information. A model-generated summary is a draft for clinician review, not a chart entry."
            }
        };

        foreach (var record in seed)
        {
            var embedding = await _embeddingGenerator.GenerateAsync(record.Content, cancellationToken: cancellationToken);
            record.ContentVector = embedding.Vector;
            await _clinicalKnowledge.UpsertAsync(record, cancellationToken);
        }
    }

    private static async Task<(string Text, List<HealthcareTraceEvent> Events)> RunWorkflowAsync(
        Workflow workflow,
        string prompt,
        string phase,
        Func<HealthcareTraceEvent, Task>? onTrace,
        CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var events = new List<HealthcareTraceEvent>();
        var messages = new List<ChatMessage> { new(ChatRole.User, prompt) };
        await using StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, messages);
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));

        await foreach (WorkflowEvent workflowEvent in run.WatchStreamAsync().WithCancellation(cancellationToken))
        {
            if (workflowEvent is AgentResponseUpdateEvent updateEvent && !string.IsNullOrWhiteSpace(updateEvent.Update.Text))
            {
                text.Append(updateEvent.Update.Text);
                var item = new HealthcareTraceEvent(phase, updateEvent.ExecutorId, updateEvent.Update.Text);
                events.Add(item);
                await PublishAsync(item, onTrace);
            }
            else if (workflowEvent is WorkflowOutputEvent output)
            {
                var outputMessages = output.As<List<ChatMessage>>();
                var finalText = outputMessages?.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text;
                if (!string.IsNullOrWhiteSpace(finalText))
                    text.Clear().Append(finalText);
            }
        }

        return (text.Length == 0 ? "No workflow evidence returned." : text.ToString(), events);
    }

    private static async Task<string> ReadA2AResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.Content.Headers.ContentType?.MediaType?.Contains("event-stream", StringComparison.OrdinalIgnoreCase) ?? true)
            return await response.Content.ReadAsStringAsync(cancellationToken);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var body = new StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
                body.AppendLine(line[5..].TrimStart());
        }
        return body.Length == 0 ? "A2A payer agent returned no message events." : body.ToString();
    }

    private static Task PublishAsync(HealthcareTraceEvent item, Func<HealthcareTraceEvent, Task>? onTrace) =>
        onTrace is null ? Task.CompletedTask : onTrace(item);

    public async ValueTask DisposeAsync()
    {
        if (_ehrMcpClient is not null)
            await _ehrMcpClient.DisposeAsync();
        _httpClient.Dispose();
        await _qdrantClient.DisposeAsync();
    }

    private sealed record PendingApproval(
        AgentSession Session,
        ToolApprovalRequestContent Request,
        string CaseId);
}
