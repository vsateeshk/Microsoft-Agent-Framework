# ControlTower.Api

## Role

The business orchestration API for the live supply-chain control tower. It receives a port-delay event, discovers local warehouse MCP tools, optionally attaches a hosted issue-tracker MCP tool, runs concurrent MAF workflows, calls the Code Interpreter and independent A2A compliance services, enters group chat, and streams its trace to Blazor over SSE. It exposes a separate AG-UI endpoint for retention chat. All local operational records are illustrative fixtures.

## Key APIs and implementation references

- `AddValidation()`, `AddOpenApi()`, `AddAGUI()`, `AddServiceDefaults()`, and AG-UI route mapping are in [Program.cs](Program.cs#L5).
- `McpClient.CreateAsync(new StdioClientTransport(...))` launches the local MCP server; `ListToolsAsync()` discovers `AITool`s in [SupplyChainOrchestrator.cs](SupplyChainOrchestrator.cs#L62).
- `HostedMcpServerTool(serverName, serverAddress)`, `AllowedTools`, and hosted tool injection are in [SupplyChainOrchestrator.cs](SupplyChainOrchestrator.cs#L91).
- `ChatClientAgentOptions`, `IChatClient.AsAIAgent`, `AgentWorkflowBuilder.BuildConcurrent(...)`, `CreateGroupChatBuilderWith(...)`, and `RoundRobinGroupChatManager` are wired in [SupplyChainOrchestrator.cs](SupplyChainOrchestrator.cs#L72) and [workflow builders](SupplyChainOrchestrator.cs#L113).
- `InProcessExecution.RunStreamingAsync`, `TurnToken`, `AgentResponseUpdateEvent`, and `WorkflowOutputEvent` stream workflow updates in [SupplyChainOrchestrator.cs](SupplyChainOrchestrator.cs#L289).
- A2A HTTP+JSON request creation and `message:stream` invocation are in [SupplyChainOrchestrator.cs](SupplyChainOrchestrator.cs#L213). The independent server route lives in [CarrierComplianceService/Program.cs](../CarrierComplianceService/Program.cs#L27).
- Typed input, validation ranges and response DTOs are in [Models.cs](Models.cs#L1); endpoint mapping and SSE event names are in [ControlTowerEndpoints.cs](ControlTowerEndpoints.cs#L1).

## Step-by-step execution flow

1. `Program.cs` registers `SupplyChainOrchestrator`, OpenAPI, .NET 10 validation, and AG-UI, then initializes the local MCP client and agents before accepting requests.
2. `POST /api/orders/port-delay/stream` receives `SimulatePortDelayRequest`, starts an SSE response, and calls the orchestrator with a trace callback.
3. The concurrent workflow asks inventory, routing, and retention agents for independent findings. The inventory agent invokes locally discovered stdio tools; the route agent may use hosted MCP tools when configured.
4. In parallel, the API posts real event values to `FreightCalculatorService` and an A2A `message:stream` request to `CarrierComplianceService`.
5. It combines all findings and runs the bounded group chat. Each event is serialized as an SSE `trace`; the final plan is sent as `result`.
6. `MapAGUI("/agui/controltower", ...)` exposes the retention agent to `AGUIChatClient` in the Blazor project.

## Configuration

AppHost User Secrets must provide `AZURE_OPENAI_ENDPOINT` and optionally `AZURE_OPENAI_DEPLOYMENT_NAME` (`gpt-5-mini`). To enable remote hosted MCP, add `HOSTED_ISSUE_MCP_URL` and `HOSTED_ISSUE_MCP_TOOLS` with the actual safe read-only names for that server. `WAREHOUSE_MCP_PROJECT_PATH` is set by Aspire. Local direct launch can use `WarehouseMcp:ProjectPath` and `CarrierCompliance:BaseUrl` / `FreightCalculator:BaseUrl` in appsettings or environment.

## Copy/paste scenarios

Run via [ControlTower.Api.http](ControlTower.Api.http) or post the following to `POST /api/orders/port-delay/stream`:

```json
{
  "orderId": "ORD-78421",
  "carrierCode": "BLUEWAVE",
  "origin": "PORT-LAX",
  "destination": "PHOENIX-AZ",
  "sku": "SKU-CH-42",
  "units": 24,
  "delayHours": 18,
  "originalEta": "2026-12-28T14:00:00Z",
  "eventTime": "2026-12-26T14:00:00Z",
  "delayReason": "Berth closure and congestion at Port of Los Angeles",
  "orderValueUsd": 240.00,
  "incrementalFreightPerUnitUsd": 4.50,
  "containerCount": 1,
  "freeDwellHours": 4,
  "penaltyPerContainerHourUsd": 85.00,
  "proposedCustomerCreditPercent": 5.0
}
```

- **Local inventory MCP + tool discovery:** use SKU `SKU-CH-42` and 24 units; the inventory agent is instructed to invoke `GetWarehouseInventory` and `FindAlternateWarehouses`.
- **Hosted issue MCP:** configure the URL and actual tool allowlist, then submit an order with carrier `BLUEWAVE` and a delay reason containing “SLA incident”. Without configuration, this branch is skipped.
- **Code Interpreter:** vary `units`, `delayHours`, `incrementalFreightPerUnitUsd`, `freeDwellHours`, `penaltyPerContainerHourUsd`, `containerCount`, `orderValueUsd`, and `proposedCustomerCreditPercent`; calculation service must execute Python against the supplied values.
- **A2A:** the main request automatically calls the partner service. Direct copy-ready A2A message payload is [CarrierComplianceService.http](../CarrierComplianceService/CarrierComplianceService.http).
- **Group chat:** every valid delay request gathers three concurrent specialist reports and enters group negotiation. Change SKU to `SKU-CO-17`, units 30, destination `DENVER-CO`, and delay 8 to compare an alternate lane.
- **AG-UI:** ask `/agui/controltower` “Draft a concise customer update for the 18-hour delay and explain the proposed recovery credit.”

The regular non-streaming `POST /api/orders/port-delay` returns the complete JSON plan. No endpoint performs inventory, carrier, issue-tracker, or compensation mutations.
