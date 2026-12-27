# Architecture and learning notes · Supply chain control tower

## Why this orchestration topology

### Concurrent first, bounded group chat second

The delay alert creates three independent evidence-gathering responsibilities: warehouse feasibility, logistics alternatives and service-level risk, and customer-retention options. `AgentWorkflowBuilder.BuildConcurrent(...)` sends the same event to those agents concurrently; independent analysis reduces serial latency and keeps each prompt/tool surface limited to one specialty. It is not used to mutate inventory or make a binding decision.

A bounded group chat follows because the options trade off against each other: a cheaper warehouse can add ETA; the fastest route can exceed the margin budget; a credit can restore trust but compounds freight and SLA cost. `RoundRobinGroupChatManager` with three iterations gives each participant a chance to inspect and refine a shared plan while bounding latency/token consumption. The negotiated response remains advisory.

A sequential pipeline is not the primary topology because inventory, route, and retention analysis are not prerequisites for one another. A handoff topology is not the best fit because the system benefits from collecting all three specialist viewpoints before choosing an option. Group chat alone would waste tokens if used to gather evidence sequentially; it is therefore only the synthesis stage.

### External calculators and partner agent

Code Interpreter is hosted in its own `FreightCalculatorService` because section 6's Code Interpreter sample uses a native OpenAI Responses `ResponseTool` via the OpenAI `ChatClient` adapter, with MAF 1.3.0. This deployment is distinct from the API's MAF 1.5 `IChatClient` workflow stack, and the tool is not forced through the generic chat-completions adapter. The API passes a deterministic input record over Aspire service discovery; the microservice executes Python and returns the formula/result text. This is a package/API-version boundary, not an application workflow boundary.

`CarrierComplianceService` is independently deployable and maps `MapA2AHttpJson` at `/a2a/carrier-compliance`. The API sends an A2A `message:stream` request so that a partner-style agent review can be included in group-chat context. External partners may query the same endpoint with the published A2A message envelope.

### Local and hosted MCP are intentionally different

- The **local MCP** server is a separately buildable .NET console project using the official `ModelContextProtocol` SDK and stdio transport. `ControlTower.Api` launches it as a child process, discovers its tool schemas with `McpClient.ListToolsAsync()`, and supplies those MCP tools to `InventoryAgent`. Local tools are deterministic, read-only synthetic stock/SLA fixtures.
- The **hosted MCP** server is not bundled. If `HOSTED_ISSUE_MCP_URL` is set, the API gives a `HostedMcpServerTool` to the routing specialist, with a narrow comma-separated tool allowlist. The URL must point to an authorized hosted MCP server compatible with the selected OpenAI Responses/Foundry deployment. Without it, the workflow still runs and labels the remote issue lookup as unavailable/optional; no fake remote service is claimed.
- GitHub/Jira issue tracker names and authentication differ by server. Do not hard-code provider assumptions; set the real endpoint and exact read-only tool names supported by the authorized gateway.

## Event flow and data contracts

`SimulatePortDelayRequest` validates required identifiers/strings, delay, quantity and calculation ranges; API minimal endpoint validation is registered with `AddValidation()`. Time values use `DateTimeOffset`. The two HTTP paths are:

- `POST /api/orders/port-delay` — one final JSON plan (useful for tests/automation).
- `POST /api/orders/port-delay/stream` — named SSE `trace`, `result`, or `error` events for the dashboard.

During one run, concurrent agent events, Python output, and A2A response data may arrive from independent tasks, so the SSE handler uses a concurrent trace queue. The event payload contains synthetic operational facts only. The result includes `ConcurrentFindings`, `FreightAndEtaCalculation`, `NegotiatedPlan`, A2A endpoint, and collected trace events. `ControlTower.Api.http` and `CarrierComplianceService.http` contain copy-ready requests.

The `CustomerRetentionAgent` is exposed through `MapAGUI`; the Blazor side wraps the protocol client using `AGUIChatClient`, `AsAIAgent`, and `RunStreamingAsync`. AG-UI is a separate conversational surface—it does not authorize shipment or compensation changes.

## Mapping back to `src/develop-agents.slnx`

| Reference sample | Use Case 2 implementation |
|---|---|
| `section4-setup/HelloAgent` | .NET 10/nullable/implicit-using conventions; `AzureCliCredential` plus Azure endpoint/deployment configuration. |
| `section5-getting-started/StructuredOutput` / `MultiTurn` | The event is an explicit typed request DTO; no unnecessary chat turns are retained for a stateless one-event shipment plan. AG-UI has its own stream conversation. |
| `section6-tool-use/CodeInterpreter` | Native `ResponseTool.CreateCodeInterpreterTool`, automatic container configuration, `OPENAI001` suppression, and the exact `AzureOpenAIClient.GetChatClient(...).AsAIAgent(..., tools: ...)` pattern isolated in FreightCalculatorService. |
| `section8-workflows/AgentsWorkflow` | MAF workflow run inputs and `AgentResponseUpdateEvent`/`WorkflowOutputEvent` stream capture. |
| `section9-workflow-patterns/AgenticWorkflowPatterns` | `BuildConcurrent`, `CreateGroupChatBuilderWith`, `RoundRobinGroupChatManager`, bounded iteration, and `InProcessExecution.RunStreamingAsync` event loop. |
| `section13-a2a/EnterpriseComplianceService` | `builder.AddAIAgent`, `AddA2AServer()`, `MapA2AHttpJson(...)`, plus HTTP+JSON `message:stream` request envelope. |
| `section14-mcp/LocalGitHubMcpExample` | `McpClient.CreateAsync(new StdioClientTransport(...))`, `ListToolsAsync()`, cast discovered MCP client tools to `AITool`, attach to an agent. The local server implementation is added using official .NET MCP SDK tool attributes. |
| `section14-mcp/HostedMcpGovernanceExample` | `HostedMcpServerTool(serverName, serverAddress)`, `AllowedTools`, and hosted remote MCP integration; endpoint is configurable rather than tied to Microsoft Learn. |
| `section15-ag-ui/Server` + `Client` | `AddAGUI`, `MapAGUI`, `AGUIChatClient`, `AsAIAgent`, `RunStreamingAsync`; the course's console client is replaced with Blazor streaming. |
| `section5` / `section9` Aspire MinimalAgent | `Aspire.AppHost.Sdk`, service project references, `AddServiceDefaults`, health, HTTP resilience, service discovery and OpenTelemetry. |

## Package/framework decisions

All projects target `net10.0`, nullable enabled and implicit usings. Aspire AppHost SDK 13.6.5 (patched 13.x line) and YamlDotNet 18.1.2 are used in the AppHost; ServiceDefaults pins `Microsoft.Extensions.Http.Resilience`/`Microsoft.Extensions.ServiceDiscovery` 10.5.0 and OpenTelemetry packages 1.15.x.

The MAF package versions are intentionally isolated by project:

- ControlTower.Api / CarrierComplianceService / OrderControlTower.Web: MAF OpenAI 1.5.0; `Microsoft.Agents.AI.Workflows` 1.5.0; AG-UI packages 1.5.0-preview.260507.1; A2A hosting 1.5.0-preview.260507.1.
- FreightCalculatorService: MAF OpenAI 1.3.0 and `Microsoft.Extensions.AI.OpenAI` 10.5.0 to mirror the Code Interpreter reference path.
- WarehouseMcp.Server and ControlTower.Api MCP client: `ModelContextProtocol` 1.3.0.
- Azure clients: `Azure.AI.OpenAI` 2.9.0-beta.1 and `Azure.Identity` 1.21.0.
- OpenAPI and validation packages use patched 10.0.16. The .NET 10.0.0 packages produced advisories (fixed validation version 10.0.16; `Microsoft.OpenApi` fixed 2.7.5+), so patched packages are pinned.

Use Case 1 confirmed that AG-UI Hosting 1.5 requires Workflows 1.5, which is why Workflow 1.5 remains in the primary API. Do not merge the Code Interpreter worker's 1.3.0 dependency stack into the 1.5 workflow API without testing tool/API compatibility.

## Aspire telemetry and tracing

Every web service calls `AddServiceDefaults()` and `MapDefaultEndpoints()`. HTTP clients get service discovery and extended resilience budgets suitable for model calls. OpenTelemetry traces include `*Microsoft.Extensions.AI` and `*Microsoft.Extensions.Agents*` sources; metrics include ASP.NET Core, HttpClient, and runtime. Aspire OTLP export is enabled when its endpoint is configured.

Recommended correlation attributes: `order.id` (pseudonymized or test ID), `shipment.event_id`, `carrier.code`, `workflow.run_id`, `workflow.phase`, `agent.name`, `mcp.server`, `mcp.tool`, `a2a.partner`, `calculation.model`, duration and status. Avoid logging raw customer addresses, account details, hosted MCP arguments, credentials, or full prompts.

## Production hardening checklist

- [ ] Replace synthetic inventory, route cost, and SLA policies with authenticated authoritative domain APIs; validate freshness/version and provenance for every retrieved fact.
- [ ] Authenticate and authorize operator access and all service-to-service/A2A calls. Bind A2A identities, tenant IDs, request size limits, and partner trust policy.
- [ ] Configure hosted MCP endpoint trust, OAuth/workload identity, HTTPS, egress restrictions, short tool allowlists, timeouts, audit, and rate limits. Do not permit issue creation/update tools in a read-only review flow.
- [ ] Separate local MCP stdio process identity and filesystem/network permissions; validate input schemas and bound outputs/time. Never let tool output override system policy.
- [ ] Treat Code Interpreter input/output as untrusted and sandboxed; set CPU, memory, file/network and wall-clock caps. Validate numeric ranges and recompute critical cost totals in deterministic domain code before committing money.
- [ ] Treat AI group chat as proposal only. Require deterministic feasibility filters for capacity, delivery promise, contract, margin, and credit cap; persist approved decisions and route mutations through separate authenticated command APIs.
- [ ] Use idempotency keys for reservations, carrier changes and compensation; this sample does not perform those actions. Persist event, plan, evidence IDs, model versions, and operator decisions.
- [ ] Apply retries only to idempotent calls; do not retry hosted MCP mutations or A2A operations without a request ID. Add cancellation/deadline budgets and circuit-breaker behavior per dependency.
- [ ] Redact telemetry by default, encrypt transport/storage, rotate secrets, isolate tenants, and test retention/privacy controls.
- [ ] Monitor MAF workflow, AG-UI, A2A, MCP and Aspire preview packages; run NuGet vulnerability checks and upgrade security patches before deployment.
- [ ] Verify Azure OpenAI / Foundry API compatibility for both Chat Completions and Responses/Code Interpreter. Use managed identity/workload identity instead of `AzureCliCredential` in production; the dedicated `AddFoundryResponses` deployment comparison is reserved for Use Case 3.
- [ ] Exercise service outages, malformed MCP tool output, A2A disconnects, failed Code Interpreter runs, browser disconnect/cancellation, and group-chat iteration exhaustion in automated tests.
