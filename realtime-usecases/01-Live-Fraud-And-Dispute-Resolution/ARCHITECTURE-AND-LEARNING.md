# Architecture and learning notes · Fraud and dispute resolution

## Topology choices

### Why a handoff workflow is the default

Fraud triage is a routing task, not a voting task. A `LiveTransactionTriageAgent` has the short alert and returns control to a specialist investigation agent; the investigator retrieves policy evidence and hands the case to dispute resolution. This maps naturally to `AgentWorkflowBuilder.CreateHandoffBuilderWith(...)`: one routing agent owns delegation, and the named handoff edges make ownership transitions explicit. It avoids asking every specialist to duplicate the initial ledger/policy work and keeps the investigator focused on evidence.

The sample also exposes `AgentWorkflowBuilder.BuildSequential(...)` as an operator-selectable alternate. Sequential review is useful when every transaction must pass through a fixed compliance pipeline regardless of intent; it is less flexible when an event needs routing or escalation. The two topologies share agent roles so the dashboard can compare trace ordering while the risk/action policy remains outside the LLM.

A concurrent workflow is deliberately not used: parallel duplicate investigations increase embedding/model spend and add reconciliation work when evidence conflicts. A group-chat topology is also intentionally omitted: fraud action authority is not a consensus problem. A group conversation can produce useful advisory perspectives but should never establish approval or authorization by itself.

The handoff builder diagnostic `MAAIW001` is suppressed around its construction because the reference sample marks it evaluation-only and subject to change. Pin package versions, test the generated workflow behavior, and revisit that warning when upgrading MAF.

### Typed triage, RAG, sessions, and gates

- **Structured output:** `RunAsync<TransactionTriage>` asks the provider for a bounded JSON contract. The fallback is conservative (`review`) if no typed result is returned. A typed response is a parsing/schema aid, not proof that its decision is correct; server-side amount/corporate-card rules independently decide when the approval gate must be invoked.
- **Tools:** `AIFunctionFactory.Create` exposes ledger lookup with descriptions. The lookup is synthetic. It is read-only; protected actions are isolated in a separate agent.
- **Agentic RAG mapping:** the investigator receives a Qdrant-backed `TextSearchProvider` in `AIContextProviders`. It embeds the invocation query and retrieves the top three records before model invocation, including source URIs and titles. That is grounded retrieval, not a model-selected search tool loop. For a true agent-selected retrieval pattern, expose search as a tool and require the investigator to justify whether it needs retrieval.
- **Memory:** `CustomerRiskContextProvider : AIContextProvider` stores bounded notes in `ProviderSessionState<CustomerRiskMemory>` associated with `AgentSession`. A process-local dictionary holds sessions for the `/api/sessions` teaching endpoint. This illustrates session context and multi-turn continuity; it is not durable or tenant-safe storage.
- **Approval:** `ApprovalRequiredAIFunction` turns refund/freeze calls into `ToolApprovalRequestContent`; the API retains the session and request and later submits `CreateResponse(approved)` in a user `ChatMessage`. The normal workflow agents cannot call the protected tools. The deterministic rule uses `amount > 500` or `CorporateCard`; the model does not get to lower that threshold.
- **Streaming:** the workflow event watcher forwards agent update events to an API SSE response. The dashboard processes `trace`, `result`, and `error` events. AG-UI is a separate mapped endpoint used by a browser-side `AGUIChatClient`; it demonstrates MAF's AG-UI transport rather than replacing the business API's approval endpoints.

## Mapping to the reference curriculum

The source inspected was `src/develop-agents.slnx` in the requested `develop-agents-main` repository. Package versions in that reference are decentralized across sample `.csproj` files; this solution pins a compatible use-case set.

| Reference | Pattern in this solution |
|---|---|
| `section4-setup/HelloAgent` | .NET 10 web/worker conventions, explicit Azure OpenAI endpoint, `AzureCliCredential`, environment/User Secrets configuration. |
| `section5-getting-started/StructuredOutput` | `AgentResponse<T>` and `RunAsync<T>` pattern, applied to `TransactionTriage`. `MultiTurn` supplies the `AgentSession` model. |
| `section6-tool-use/FunctionCall` | `AIFunctionFactory.Create`, `[Description]` tool/argument metadata, tool-use agent. |
| `section6-tool-use/ApproveRequiredFunc` | `ApprovalRequiredAIFunction`, `ToolApprovalRequestContent`, `FunctionCallContent`, `CreateResponse(bool)`, and `RunAsync(ChatMessage, session)` to resume. |
| `section7-memory/CustomContextProvider` | `AIContextProvider`, `ProviderSessionState<T>`, `StateKeys`, `ProvideAIContextAsync`, `StoreAIContextAsync`, and `AgentSession` continuity. This demo keeps state in memory; the reference also illustrates session serialization. |
| `section8-workflows/AgentsWorkflow` | MAF workflow execution model and workflow-run events. |
| `section9-workflow-patterns/AgenticWorkflowPatterns` | `CreateHandoffBuilderWith`, `WithHandoffs`, `BuildSequential`, `InProcessExecution.RunStreamingAsync`, `TurnToken`, `AgentResponseUpdateEvent`, and `WorkflowOutputEvent`. |
| `section11-agentic-rag/QdrantVectorStore` | Qdrant vector store, `VectorStoreCollection`, `[VectorStoreKey]`, `[VectorStoreData]`, `[VectorStoreVector(1536)]`, `IEmbeddingGenerator`, and `TextSearchProvider` adapter. |
| `section15-ag-ui/Server` and `Client` | `AddAGUI`, `MapAGUI`, `AGUIChatClient`, `AsAIAgent`, and `RunStreamingAsync`; the course's client is console-based, this solution renders the stream in Blazor. |
| `section5` / `section9` Aspire MinimalAgent | `Aspire.AppHost.Sdk`, `AddProject`, shared ServiceDefaults, health, resilience, service discovery, and OpenTelemetry. |

Sections 10 and 12 are not represented in the inspected `develop-agents.slnx` source tree. The reference Qdrant example uses a separately available local Qdrant instance rather than adding Qdrant through AppHost; this solution adds a container resource and host port mappings. The reference AG-UI sample has a console client, so the Blazor UI and business API/SSE channel here are additional integration code.

## Package and framework decisions

All projects target `net10.0`; web projects use `Microsoft.NET.Sdk.Web`, enable nullable reference types and implicit usings. The inspected Aspire examples use `Aspire.AppHost.Sdk` 13.2.3/13.2.4; this solution uses patched 13.6.5 from the compatible 13.x line. Direct package versions:

- `Azure.AI.OpenAI` 2.9.0-beta.1; `Azure.Identity` 1.21.0.
- `Microsoft.Agents.AI.OpenAI` 1.5.0.
- `Microsoft.Agents.AI.Workflows` 1.5.0. The reference workflow demos pin 1.4.0, but AG-UI Hosting 1.5.0-preview.260507.1 requires Workflows 1.5.0; keeping 1.4.0 caused restore error NU1605.
- `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` and `Microsoft.Agents.AI.AGUI` 1.5.0-preview.260507.1.
- `Microsoft.SemanticKernel.Connectors.Qdrant` 1.74.0-preview.
- `Microsoft.Extensions.Http.Resilience` and `Microsoft.Extensions.ServiceDiscovery` 10.5.0; OpenTelemetry exporter/hosting 1.15.3 and ASP.NET/HTTP/runtime instrumentation 1.15.x.

Aspire 13.6.5 is used instead of the vulnerable 13.2.4 reference version. The AppHost pins patched transitive `YamlDotNet` 18.1.2 and enables the Aspire CLI bundle. Validate the resolved dependency graph against current advisories on every update; do not silence vulnerability warnings to claim a clean production build.

## Local telemetry and observability

`Fraud.ServiceDefaults` adds HTTP resilience with longer total/attempt timeouts for model calls, health endpoints, service discovery, ASP.NET Core and HttpClient traces, and runtime/HTTP metrics. Agent and AI activity sources are included. If Aspire injects `OTEL_EXPORTER_OTLP_ENDPOINT`, the OTLP exporter is enabled; inspect traces in the Aspire Dashboard. Do not enable sensitive prompt/completion capture in production. Trace attributes and event payloads should use case IDs or safe classifications, never PAN, credentials, or raw customer statements.

Suggested production spans/attributes:

- `fraud.alert.accepted` (correlation ID, source system, redacted tenant ID).
- `fraud.triage.completed` (risk category, model/deployment, duration; no raw prompt).
- `fraud.policy.search` (collection, result count, source IDs, duration).
- `fraud.agent.handoff` (from/to agent names, workflow/run ID).
- `fraud.approval.requested` / `fraud.approval.decided` (approval ID, authorized principal, decision, policy version).
- `fraud.payment.action` (idempotency key, action type, external processor reference, outcome).

## Production hardening checklist

- [ ] Replace synthetic ledger and refund/freeze tool bodies with authenticated, least-privilege domain services; use idempotency keys and transactional outbox patterns.
- [ ] Authenticate every API and AG-UI request. Authorize analyst actions by role, tenant, amount limit, and separation-of-duties policy; do not trust `Analyst` text supplied by the browser.
- [ ] Persist approval request, session, workflow checkpoint, and audit event to durable encrypted storage. Make approval resume idempotent and reject expired/replayed decisions.
- [ ] Keep the approval rule in deterministic domain code and fail closed. Require dual control above configured thresholds; ensure the action arguments reviewed match the exact arguments executed.
- [ ] Validate typed triage values against enums/ranges and apply deterministic risk policy. Treat LLM output and retrieved policy passages as untrusted input; defend against prompt injection and stale/poisoned documents.
- [ ] Add request validation, rate limits, tenant isolation, PII minimization, retention/deletion policy, encryption, and secret rotation. Do not log raw transaction prompts or tool arguments.
- [ ] Add bounded retries only for safe/idempotent calls. Avoid retrying payment mutations without idempotency keys; configure circuit breakers and deadlines separately for model, embedding, and payment dependencies.
- [ ] Add durable Qdrant backups, access control, TLS, index versioning, embedding-model migration plans, ingestion provenance, and retrieval quality evaluation.
- [ ] Pin and regularly update preview/beta packages, especially MAF workflow/AG-UI and Aspire SDK dependencies; monitor advisories and remove preview dependencies when stable replacements are available.
- [ ] For Microsoft Foundry hosting, verify that the deployed model exposes the Azure OpenAI-compatible chat and embeddings APIs expected here. Configure endpoint/model deployment identities via Key Vault or managed identity where supported, and use workload identity instead of local `AzureCliCredential`. The separate `AddFoundryResponses` comparison host is planned for Use Case 3; this project does not claim to demonstrate Foundry-specific hosting APIs.
- [ ] Deploy API, Blazor, and Qdrant as separate managed resources, set OTLP/Azure Monitor exporters, secure service-to-service traffic, and test disaster recovery and approval-path failure modes.
