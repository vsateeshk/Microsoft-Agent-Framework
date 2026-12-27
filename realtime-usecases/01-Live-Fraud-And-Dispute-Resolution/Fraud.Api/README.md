# Fraud.Api

## Role

An ASP.NET Core API for synthetic card fraud review. It composes the triage, investigation, resolution, policy retrieval, approval pause/resume, customer session, transaction SSE, and AG-UI chat endpoints. All tool side effects and ledger rows are simulated; the API is not connected to banking infrastructure.

## Key MAF APIs

- `AzureOpenAIClient`, `AzureCliCredential`, and `AsIChatClient()` construct the chat and embedding adapters in [FraudAgentService.cs](FraudAgentService.cs#L48).
- `RunAsync<TransactionTriage>(...)` requests a typed triage result in [FraudAgentService.cs](FraudAgentService.cs#L110); the JSON-annotated contract is [Models.cs](Models.cs#L14).
- `AIFunctionFactory.Create(...)` wraps described ledger/refund/freeze functions, and `ChatClientAgentOptions.AIContextProviders` attaches custom memory and policy retrieval in [FraudAgentService.cs](FraudAgentService.cs#L178). Tool methods and `[Description]` metadata live in [FraudTools.cs](FraudTools.cs#L5).
- `CreateHandoffBuilderWith(...).WithHandoffs(...).Build()` and `BuildSequential(...)` create the two workflow topologies in [FraudAgentService.cs](FraudAgentService.cs#L216). `RunStreamingAsync` through `InProcessExecution.RunStreamingAsync`, `TurnToken`, `AgentResponseUpdateEvent`, and `WorkflowOutputEvent` executes/streams workflow updates in [FraudAgentService.cs](FraudAgentService.cs#L310).
- `TextSearchProvider`, `TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke`, `IEmbeddingGenerator`, and vector collection `SearchAsync` implement Qdrant retrieval in [FraudAgentService.cs](FraudAgentService.cs#L229). The vector schema is [BankingPolicyRecord.cs](BankingPolicyRecord.cs#L5).
- `AIContextProvider`, `ProviderSessionState<CustomerRiskMemory>`, `StateKeys`, `ProvideAIContextAsync(...)`, and `StoreAIContextAsync(...)` implement session memory in [CustomerRiskContextProvider.cs](CustomerRiskContextProvider.cs#L14).
- `ApprovalRequiredAIFunction`, `ToolApprovalRequestContent`, `CreateResponse(bool)`, and resumed `RunAsync(ChatMessage, session)` implement the analyst gate in [FraudAgentService.cs](FraudAgentService.cs#L136) and [FraudAgentService.cs](FraudAgentService.cs#L172).
- `AddAGUI()` and `MapAGUI(...)` expose the agent transport in [Program.cs](Program.cs#L7) and [Program.cs](Program.cs#L103).

## Step-by-step execution flow

1. `Program.cs` adds ServiceDefaults and AG-UI, registers `FraudAgentService`, initializes Qdrant and policy embeddings, then maps HTTP routes in [Program.cs](Program.cs#L5-L15).
2. The streamed transaction endpoint accepts `TransactionAlert`, writes named SSE events, and calls the same service orchestration as the non-streaming endpoints in [Program.cs](Program.cs#L39-L76).
3. `FraudAgentService.AnalyzeAsync` creates a transaction case, opens a triage `AgentSession`, calls the typed triage agent, emits the structured risk decision, then runs either the handoff or sequential workflow.
4. Workflow input moves through ledger-aware triage, policy-grounded investigation, and resolution. Qdrant stores policy text plus 1,536-dimension embeddings; retrieval runs before investigator invocation.
5. For amount above `$500` or any corporate card, the approval agent is asked to call a protected function. The API returns its pending call and keeps the request/session in process memory. Posting the decision resumes the same session; rejection is also sent as a tool response.
6. The UI's AG-UI endpoint is mapped to the conversational triage agent. The customer conversation endpoints preserve one `AgentSession` per in-memory session ID.

## Configuration

`appsettings.json` provides non-secret chat/embedding deployment defaults and local Qdrant settings. Provide `AZURE_OPENAI_ENDPOINT`, optionally `AZURE_OPENAI_DEPLOYMENT_NAME`, `AZURE_OPENAI_EMBEDDING_DEPLOYMENT`, `QDRANT_HOST`, and `QDRANT_PORT` via AppHost/User Secrets/environment. The identity must have access to both model deployments. Qdrant's gRPC port must be reachable.

## Copy/paste scenarios

Use the payload and event routes described in the [use-case run guide](../README.md#live-scenarios-to-test). Important branches:

- Tool lookup + Qdrant policy match: transaction note `I don't recognize this duplicate charge. What evidence is needed?`, merchant `Harbor & Pine Electronics`, amount `725.50`, then run analysis. Triage calls `LookupTransaction`; investigation retrieves dispute/evidence policy context.
- Approval-required refund: amount `725.50`, `corporateCard: false`; inspect the proposed `IssueRefund` arguments and approve/reject.
- Corporate freeze: amount `250.00`, `corporateCard: true`; approval is still required for `FreezeCorporateCard`.
- No protected action: amount `250.00`, `corporateCard: false`; workflow runs without a separate protected action.
- Session continuity: call `POST /api/sessions`, then twice call `/api/sessions/{sessionId}/messages`; send a first message containing `Customer ID: CUST-2048` and a follow-up such as “What is the prior dispute count you have in context?”.
- Workflow comparison: post the same payload to `/api/transactions/analyze` and `/api/transactions/analyze-sequential` or select the UI pipeline toggle.

Copy/paste JSON payloads for the API's `POST /api/transactions/analyze` endpoint (change only the values shown to hit each rule):

```json
{
	"transactionId": "TX-1001",
	"customerId": "CUST-2048",
	"merchant": "Harbor & Pine Electronics",
	"amount": 725.50,
	"currency": "USD",
	"country": "US",
	"corporateCard": false,
	"customerNote": "I don't recognize this charge. Was this transaction a duplicate?"
}
```

This calls the transaction lookup tool, runs the default handoff workflow, and should produce a high-value refund approval request. For the un-gated branch, change `amount` to `250.00`. For the corporate freeze branch, use `amount: 250.00` and `corporateCard: true`. For the sequential topology, post the same high-value JSON to `POST /api/transactions/analyze-sequential`.

Policy-chat prompts to send through `/agui/fraud`:

- `What evidence is needed for a high-value card dispute?`
- `When does a corporate-card freeze require an analyst, and what information may be stored?`
- `Does a historical fraud similarity match prove the transaction is unauthorized?`

To resume a pending approval, copy the `approvalId` returned in the analysis and POST `{"approved":false,"analyst":"Alex Morgan","reason":"Insufficient evidence"}` to `/api/approvals/{approvalId}`; replace `false` with `true` to exercise the simulated action. Do not treat the sample `analyst` field as authenticated identity.

The `/api/approvals/{approvalId}` sample route is intentionally not authenticated. Its `Analyst` field is demo input, not trusted identity. Never expose these operations outside a protected local environment.
