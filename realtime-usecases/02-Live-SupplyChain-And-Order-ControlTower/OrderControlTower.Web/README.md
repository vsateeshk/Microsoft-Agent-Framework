# OrderControlTower.Web

## Role

An interactive Blazor control tower for simulated live port events. The page submits a typed delay alert, renders SSE trace updates while concurrent agents/calculation/A2A review run, displays the final group-chat recommendation, and streams customer-recovery chat via AG-UI.

## Key APIs

- `AddRazorComponents().AddInteractiveServerComponents()` and `MapRazorComponents<App>().AddInteractiveServerRenderMode()` set up interactive server rendering in [Program.cs](Program.cs#L4).
- `ControlTowerApiClient.StreamPortDelayAsync(...)` uses `HttpCompletionOption.ResponseHeadersRead` and parses SSE `trace`, `result`, and `error` events in [ControlTowerApiClient.cs](Services/ControlTowerApiClient.cs#L16).
- `AGUIChatClient`, `AsAIAgent(...)`, and `RunStreamingAsync(...)` create a browser-to-API AG-UI consumer in [ControlTowerApiClient.cs](Services/ControlTowerApiClient.cs#L82).
- The **Simulate Live Port Delay Event** button, fields, trace list, negotiated plan, and chat stream are in [Home.razor](Components/Pages/Home.razor#L1).

## Step-by-step execution flow

1. The page defaults to a synthetic order exception: 18-hour port delay, 24 units, an 18-hour delay, 5% credit suggestion.
2. Clicking **Simulate Live Port Delay Event** creates a `SimulatePortDelayRequest` with operator-edited fields and posts it to `/api/orders/port-delay/stream`.
3. Each `trace` event immediately renders in the live timeline; SSE final `result` populates the negotiated group-chat plan, Code Interpreter calculation, and A2A finding.
4. The operator can ask the retention copilot for a customer-facing explanation; AG-UI text deltas append into the response panel.
5. No UI button performs a shipment, ticket, compensation, or inventory mutation.

## Configuration and run

Recommended launch is SupplyChain.AppHost, which sets the `ControlTowerApi:BaseUrl` to the service-discovery name. Standalone mode uses `http://localhost:5390` in [appsettings.json](appsettings.json#L1). See the [use-case README](../README.md#build-and-run) for Azure secrets and Aspire launch.

## Copy/paste live prompts and scenarios

- Default event: `ORD-78421`, carrier `BLUEWAVE`, `PORT-LAX` to `PHOENIX-AZ`, `SKU-CH-42`, 24 units, 18 hours. Press **Simulate Live Port Delay Event**.
- Alternate stock and route: enter `ORD-88901`, carrier `NORTHSTAR`, `PORT-SEA`, `DENVER-CO`, `SKU-CO-17`, 30 units, delay 8; click the same button.
- Arithmetic stress branch: set order value `1299.99`, reroute freight/unit `11.25`, then send the event to the API with 3 containers, 2 free dwell hours, `$142.50`/container-hour penalty, and 7.5% credit (direct JSON in ControlTower.Api README).
- Local MCP unknown-item branch: set SKU `SKU-UNKNOWN`; the inventory tool returns no stock record. Agents must distinguish missing data from zero inventory.
- Hosted MCP branch: configure the optional trusted hosted endpoint/tool allowlist and use carrier `BLUEWAVE`; without it, the workflow still completes without remote issue results.
- AG-UI prompt: `Draft a concise customer update for this 18-hour delay and explain the proposed recovery credit.`

The dashboard uses synthetic operational examples only; do not use it with live order/customer data without authentication, authorization, PII controls, and a validated command workflow.
