# 01 · Live Fraud and Dispute Resolution

A runnable sandbox for a card-issuer fraud operations workflow. A transaction alert is triaged into a typed risk decision, investigated against ledger and policy context, handed from the router to specialist agents, summarized for the customer, and paused for an analyst before a high-value refund or any corporate-card freeze.

> **Safety boundary:** all ledger data and payment functions in this sample are simulated. The refund/freeze functions return a simulated result; they do not connect to a card network, processor, or bank account. The in-memory approval store and unauthenticated analyst endpoint are for local learning only.

## Business problem and live event flow

Fraud operations need sub-second alert intake without allowing the model to make irrevocable financial decisions. The system separates model analysis from protected action:

1. The dashboard posts a synthetic card event to the API. The response uses server-sent events (SSE), so triage and agent handoff trace entries appear while the workflow is running.
2. `LiveTransactionTriageAgent` uses `RunAsync<TransactionTriage>` for schema-constrained risk classification and may call the `LookupTransaction` tool. Its custom session context can retain customer risk notes across follow-up turns.
3. The default topology is a MAF handoff workflow: triage → fraud investigation → dispute resolution. A dashboard switch exercises a MAF sequential workflow with the same agents.
4. The investigator receives retrieved policy passages from Qdrant through `TextSearchProvider` before invocation. The seeded documents cover dispute intake, corporate-card containment, chargeback evidence, and separation of analyst duties.
5. If the alert amount is greater than $500 or the card is corporate, the approval agent invokes a tool wrapped in `ApprovalRequiredAIFunction`. The tool call pauses; the UI posts an analyst decision; only the resumed approved call invokes the simulated action.
6. A separate AG-UI endpoint streams assistant responses into the Blazor chat panel. Aspire ServiceDefaults adds health checks, resilience, service discovery, and OpenTelemetry instrumentation/export support.

## Architecture

```mermaid
flowchart LR
    Browser[Blazor interactive dashboard] -->|SSE transaction event| Api[Fraud API]
    Browser -->|AG-UI SSE chat| Agui[AG-UI endpoint]
    Api --> Triage[Structured triage agent]
    Triage --> Ledger[Transaction lookup tool]
    Triage -->|handoff| Investigator[Fraud investigation agent]
    Investigator -->|TextSearchProvider| Qdrant[(Qdrant policy vectors)]
    Investigator -->|handoff| Resolution[Dispute resolution agent]
    Triage --> Memory[CustomContextProvider + AgentSession]
    Resolution --> Gate{High value or corporate?}
    Gate -->|No| Result[Case summary]
    Gate -->|Yes| Approval[ApprovalRequiredAIFunction]
    Approval -->|pending request| Analyst[Analyst approve/reject]
    Analyst -->|resume AgentSession| Approval
    Approval --> Result
    AppHost[Aspire AppHost] -. orchestrates .-> Api
    AppHost -. starts .-> Qdrant
    Api --> Defaults[ServiceDefaults: OTEL, health, resilience]
    Browser --> Defaults
```

## End-to-end sequence

```mermaid
sequenceDiagram
    autonumber
    actor Analyst
    participant UI as Blazor dashboard
    participant API as Fraud API / SSE
    participant T as Structured triage agent
    participant L as Ledger lookup tool
    participant W as AgentWorkflowBuilder handoff/sequential workflow
    participant I as Investigation agent
    participant Q as Qdrant + TextSearchProvider
    participant R as Resolution agent
    participant A as Approval agent + protected function

    Analyst->>UI: Submit transaction alert
    UI->>API: POST /api/transactions/analyze/stream
    API->>T: RunAsync<TransactionTriage>(event, AgentSession)
    T->>L: LookupTransaction(transactionId)
    L-->>T: Ledger evidence (simulated)
    T-->>API: Typed risk decision
    API-->>UI: SSE trace: triage decision
    API->>W: RunStreamingAsync(workflow, ChatMessage[])
    W->>I: Handoff specialist investigation
    I->>Q: Embed query and search top 3 records
    Q-->>I: Policy passages with source URIs
    I-->>UI: SSE trace: investigation updates
    W->>R: Handoff / sequential resolution
    R-->>UI: SSE trace: resolution updates
    alt Amount > $500 or corporate card
        API->>A: Request protected refund/freeze tool
        A-->>API: ToolApprovalRequestContent (paused)
        API-->>UI: SSE trace + approval ID and arguments
        Analyst->>UI: Approve or reject with rationale
        UI->>API: POST /api/approvals/{approvalId}
        API->>A: RunAsync(approval response, same AgentSession)
        A-->>API: Approved simulated action or rejection
        API-->>UI: Decision outcome
    else Standard value consumer-card case
        API-->>UI: No separate protected-action gate
    end
    API-->>UI: SSE result event with case summary
```

## Projects

| Project | Responsibility |
|---|---|
| [Fraud.AppHost](Fraud.AppHost/README.md) | Aspire composition root; starts API, Blazor dashboard, and Qdrant container. |
| [Fraud.ServiceDefaults](Fraud.ServiceDefaults/README.md) | Shared health, service discovery, resilience, and OpenTelemetry configuration. |
| [Fraud.Api](Fraud.Api/README.md) | MAF agents and workflows, policy retrieval, approval pause/resume, SSE, and AG-UI endpoint. |
| [Fraud.Web](Fraud.Web/README.md) | Interactive Blazor dashboard, SSE event timeline, approval controls, and AG-UI streaming client. |

## Prerequisites and credentials

- Windows, .NET 10 SDK, and Docker Desktop (or a compatible Docker engine) for the Aspire-managed Qdrant container.
- An Azure OpenAI or Microsoft Foundry deployment exposing the Azure OpenAI chat client endpoint used by `Azure.AI.OpenAI`; a chat deployment (default `gpt-5-mini`) and an embeddings deployment (default `text-embedding-3-small`, 1,536 dimensions).
- Azure CLI authenticated to the tenant/subscription that can access the deployments: `az login`.
- Ports 6333 and 6334 available for Qdrant. The AppHost maps HTTP 6333 and gRPC 6334 to the local machine.

No credential belongs in checked-in JSON. The AppHost uses User Secrets to forward endpoint/deployment settings to the API:

```powershell
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_ENDPOINT "https://YOUR-RESOURCE.openai.azure.com/"
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_DEPLOYMENT_NAME "gpt-5-mini"
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_EMBEDDING_DEPLOYMENT "text-embedding-3-small"
```

The API also accepts `AzureOpenAI:Endpoint`, `AzureOpenAI:DeploymentName`, and `AzureOpenAI:EmbeddingDeployment` from its own configuration when it is run outside Aspire. `AzureCliCredential` is used, not an API key. The deployment identifiers must match names in your Azure OpenAI / Foundry resource. `appsettings.json` contains only non-secret defaults for deployment names and Qdrant.

## Run

From this folder:

```powershell
dotnet build .\LiveFraud.slnx
dotnet run --project .\Fraud.AppHost\Fraud.AppHost.csproj
```

Wait for Qdrant, API, and dashboard resources to become healthy in the Aspire Dashboard. Open the `fraud-dashboard` resource URL. The first API startup creates the `banking_policies` collection and upserts four sample policies; each content vector is generated from the configured embeddings deployment.

If running services separately, start Qdrant on `localhost:6334`, set the API endpoint/deployment secrets, and run the API at `http://localhost:5280`. Then run the Blazor project. The dashboard defaults to `http://localhost:5280` for its API in standalone mode.

## Live scenarios to test

1. **High-value refund approval:** leave amount at `725.50`, use `TX-1001`, and submit. Watch triage → investigation → resolution in the event timeline; inspect the proposed refund tool arguments; press Approve or Reject. The function returns a simulated result only after an approval response resumes the same `AgentSession`.
2. **Corporate card freeze gate:** select **Corporate card**, keep any amount, and submit. The API requests the protected freeze function; test both decisions. The sample uses a synthetic `CARD-{CustomerId}` identifier, never a PAN.
3. **No high-value gate:** enter `250.00` and clear Corporate card. The workflow still triages, retrieves policy context, and summarizes, but does not request refund/freeze approval.
4. **Sequential topology:** select **Use sequential review pipeline**. The SSE trace still arrives live, with the sequential workflow topology instead of handoff routing.
5. **AG-UI policy chat:** ask “What evidence is needed for a high-value card dispute?” or “When does a corporate-card freeze require an analyst?” The frontend receives AG-UI streamed response updates.
6. **Session memory endpoint:** `POST /api/sessions` returns a session ID; send multiple `POST /api/sessions/{id}/messages` requests to keep the custom provider state attached to one `AgentSession`.

Sample API payload:

```json
{
  "transactionId": "TX-1001",
  "customerId": "CUST-2048",
  "merchant": "Harbor & Pine Electronics",
  "amount": 725.50,
  "currency": "USD",
  "country": "US",
  "corporateCard": false,
  "customerNote": "I don't recognize this charge."
}
```

## Known demo boundaries

The ledger lookup and protected financial functions are deterministic simulated tools, the seeded policy material is illustrative rather than legal advice, approval/session state is process-local, and the analyst endpoint has no authentication or authorization. `TextSearchProvider` runs retrieval before the investigator invocation; the example demonstrates Qdrant-grounded retrieval, not an autonomous model-selected search loop. Do not connect this sample to real card data or financial rails without the hardening described in [ARCHITECTURE-AND-LEARNING.md](ARCHITECTURE-AND-LEARNING.md).
