# 02 · Live Supply Chain and Order Control Tower

A runnable .NET 10 sandbox for live logistics exceptions. A simulated port-delay event starts three specialist agents concurrently, retrieves local warehouse inventory over stdio MCP, optionally queries a hosted carrier-issue MCP server, computes ETA/freight/SLA impact using the OpenAI Responses Code Interpreter, asks a separate A2A carrier-compliance agent for an SLA review, and convenes the specialists in a bounded group chat to negotiate one reroute and customer-recovery proposal. A Blazor control tower streams the event trace as it happens.

> **Safety and scope:** all inventory, carrier SLA terms, and port-dwell rates in the local sample are synthetic. The hosted issue MCP URL is optional and must be configured to use a real hosted MCP server. This project proposes changes; it does not reserve stock, create Jira/GitHub issues, reroute real freight, or issue compensation.

## Business problem and real-time flow

A port congestion event can leave inventory, carrier, and customer teams with different views of the best response. The dashboard models the event as an order-level exception with SKU, units, ETA, lane, delay, order value, and a quoted incremental freight cost.

1. Press **Simulate Live Port Delay Event**. The dashboard posts the alert to an SSE endpoint and renders trace entries as they arrive.
2. `AgentWorkflowBuilder.BuildConcurrent(...)` runs the `InventoryAgent`, `LogisticsRoutingAgent`, and `CustomerRetentionAgent` against the same exception. Inventory discovers tools from the local Warehouse MCP server. If configured, the routing specialist receives an allowlisted hosted issue MCP tool for read-only SLA incident lookup.
3. In parallel, the API calls the isolated `FreightCalculatorService`. Its MAF 1.3 `AIAgent` carries the native OpenAI Responses Code Interpreter tool and executes Python calculations using event-specific order, ETA, freight, dwell, penalty, and credit fields.
4. The API makes an A2A HTTP+JSON request to the independent `CarrierComplianceService` agent. The service reviews the carrier/lane evidence and explicitly separates scenario assumptions from contractual facts.
5. The concurrent findings, calculation, and A2A review become the input to a three-participant `RoundRobinGroupChatManager`. Inventory, routing, and retention negotiate one recommended warehouse/carrier/ETA and optional compensation. It is a proposal—not a mutation.
6. The control tower receives SSE `trace`, `result`, or `error` events, displays the event timeline and plan, and can open an AG-UI chat stream for customer-recovery drafting.

## Architecture

```mermaid
flowchart LR
    Browser[Interactive Blazor control tower] -->|SSE delay event| Api[ControlTower API]
    Browser -->|AG-UI stream| Retention[CustomerRetentionAgent]
    Api --> Concurrent[Concurrent AgentWorkflowBuilder]
    Concurrent --> Inventory[InventoryAgent]
    Concurrent --> Routing[LogisticsRoutingAgent]
    Concurrent --> Care[CustomerRetentionAgent]
    Inventory -->|stdio MCP discovery/calls| LocalMcp[WarehouseMcp.Server]
    Routing -->|optional hosted MCP| HostedMcp[GitHub/Jira issue MCP endpoint]
    Api -->|HTTP via Aspire discovery| Calculator[FreightCalculatorService]
    Calculator -->|native Responses Code Interpreter| Python[Isolated Python sandbox]
    Api -->|A2A HTTP+JSON| A2A[CarrierComplianceService]
    Concurrent --> Findings[Specialist findings]
    Calculator --> Findings
    A2A --> Findings
    Findings --> Group[Bounded Group Chat negotiation]
    Group --> Api
    Api --> Browser
    AppHost[Aspire AppHost] -. starts .-> Api
    AppHost -. starts .-> A2A
    AppHost -. starts .-> Calculator
    AppHost -. starts .-> Browser
    Api --> Defaults[ServiceDefaults / OTel / resilience]
    A2A --> Defaults
    Calculator --> Defaults
    Browser --> Defaults
```

## End-to-end sequence

```mermaid
sequenceDiagram
    autonumber
    actor Operator
    participant UI as Blazor control tower
    participant API as ControlTower API / SSE
    participant WF as Concurrent workflow
    participant Inv as Inventory agent
    participant Local as Local warehouse MCP
    participant Route as Logistics routing agent
    participant Hosted as Hosted issue MCP (optional)
    participant Ret as Customer retention agent
    participant CI as FreightCalculatorService / Code Interpreter
    participant A2A as CarrierComplianceService
    participant Group as Group chat

    Operator->>UI: Click Simulate Live Port Delay Event
    UI->>API: POST /api/orders/port-delay/stream
    API-->>UI: SSE event: port delay received
    par Independent specialist analysis
        API->>WF: RunStreamingAsync(alert)
        WF->>Inv: Inventory question + SKU + units
        Inv->>Local: GetWarehouseInventory / FindAlternateWarehouses
        Local-->>Inv: Synthetic stock and lane cost options
        Inv-->>UI: SSE trace: inventory options
    and Routing & incident review
        WF->>Route: Port, lane, carrier, delay evidence
        opt Hosted MCP endpoint configured
            Route->>Hosted: Allowlisted issue search/get only
            Hosted-->>Route: Existing SLA incident evidence
        end
        Route-->>UI: SSE trace: route/SLA options
    and Customer recovery analysis
        WF->>Ret: Promise impact and order context
        Ret-->>UI: SSE trace: retention options
    and Executed arithmetic
        API->>CI: POST /api/freight/calculate with event values
        CI->>CI: Python computes ETA/freight/dwell/credit
        CI-->>UI: SSE trace: calculation
    and Independent carrier review
        API->>A2A: message:stream over A2A HTTP+JSON
        A2A-->>UI: SSE trace: compliance finding
    end
    API->>Group: Findings + calculations + A2A context
    Group->>Inv: Review inventory feasibility
    Group->>Route: Balance service and carrier risk
    Group->>Ret: Balance compensation and trust
    Group-->>UI: SSE trace: negotiated turns
    Group-->>API: One proposed recovery plan
    API-->>UI: SSE result with trace and plan
    Operator->>UI: Ask for customer-facing explanation
    UI->>Ret: AG-UI streaming request
    Ret-->>UI: AG-UI token updates
```

## Projects

| Project | Responsibility |
|---|---|
| [SupplyChain.AppHost](SupplyChain.AppHost/README.md) | Aspire startup graph for API, A2A service, Code Interpreter service, MCP child-server path, and UI. |
| [SupplyChain.ServiceDefaults](SupplyChain.ServiceDefaults/README.md) | Shared telemetry, health endpoints, service discovery, and resilient HTTP defaults. |
| [ControlTower.Api](ControlTower.Api/README.md) | Live SSE endpoint, concurrent/group-chat workflows, local/hosted MCP tool registration, and A2A client request. |
| [FreightCalculatorService](FreightCalculatorService/README.md) | MAF 1.3 native Responses Code Interpreter microservice for Python-based freight/ETA/SLA arithmetic. |
| [CarrierComplianceService](CarrierComplianceService/README.md) | Independent MAF agent exposed through A2A HTTP+JSON for external partner-agent queries. |
| [WarehouseMcp.Server](WarehouseMcp.Server/README.md) | Local .NET MCP stdio server exposing read-only synthetic warehouse inventory and SLA tools. |
| [OrderControlTower.Web](OrderControlTower.Web/README.md) | Blazor dashboard, SSE event timeline, and AG-UI client for streaming recovery chat. |

## Prerequisites and configuration

- .NET 10 SDK and Azure CLI; sign in with `az login` to an identity that can call the Azure OpenAI-compatible deployment.
- Chat deployment (default `gpt-5-mini`) for the workflow agents, carrier A2A agent, and Code Interpreter deployment. Verify that your chosen Azure OpenAI / Microsoft Foundry resource supports the OpenAI Responses API and Code Interpreter tool; support varies by model/deployment/endpoint.
- Optional hosted issue-tracker MCP endpoint using a hosted MCP capability supported by the selected model endpoint. Configure the URL and only the tool names exposed by that server. Hosted tool authorization must be configured by the provider/gateway; never add access tokens to prompts or JSON files.
- No Docker service is required. The local MCP process is launched by the API through `dotnet`; Node.js is not required.

Set AppHost User Secrets (values stay outside checked-in `appsettings.json`):

```powershell
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set AZURE_OPENAI_ENDPOINT "https://YOUR-RESOURCE.openai.azure.com/"
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set AZURE_OPENAI_DEPLOYMENT_NAME "gpt-5-mini"
# Optional: only set this for a hosted MCP endpoint you control and have authorized.
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set HOSTED_ISSUE_MCP_URL "https://YOUR-HOSTED-MCP-ENDPOINT/"
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set HOSTED_ISSUE_MCP_TOOLS "search_issues,get_issue"
```

The local Azure clients authenticate with `AzureCliCredential`. The AppHost forwards its secrets to the API, Code Interpreter, and A2A projects. The local warehouse server is an MCP stdio subprocess; its `WAREHOUSE_MCP_PROJECT_PATH` is computed by AppHost. Hosted MCP is deliberately optional; without it, the local MCP, workflow, interpreter, and A2A scenarios still run.

## Build and run

```powershell
dotnet build .\SupplyChain.slnx
dotnet run --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj
```

Open the `order-control-tower` URL shown by Aspire. Aspire starts the API, `CarrierComplianceService`, `FreightCalculatorService`, and dashboard; the API launches the local warehouse MCP process over stdio on first startup. Inspect service health and correlated OpenTelemetry spans in the Aspire Dashboard.

## Test live scenarios

1. **Default event / all local paths:** click **Simulate Live Port Delay Event** with `ORD-78421`, `BLUEWAVE`, `PORT-LAX` → `PHOENIX-AZ`, `SKU-CH-42`, 24 units, 18 hours. This triggers local inventory MCP, Code Interpreter, A2A compliance, concurrent agents, then group chat.
2. **Group-chat alternative:** change the SKU to `SKU-CO-17`, units to `30`, destination to `DENVER-CO`, and delay to `8`. Agents see the new event facts and negotiate from the alternate fixture inventory.
3. **Different calculation branch:** set `orderValueUsd = 1299.99`, `incrementalFreightPerUnitUsd = 11.25`, `containerCount = 3`, `freeDwellHours = 2`, `penaltyPerContainerHourUsd = 142.50`, and `proposedCustomerCreditPercent = 7.5` in the JSON payload. Code Interpreter is instructed to calculate from those values using Python.
4. **Hosted MCP:** configure the hosted endpoint and its actual read-only tool names, then submit an alert. The routing specialist is permitted only those allowlisted tools; it is instructed not to create/update external tickets.
5. **A2A external test:** call the service at `/a2a/carrier-compliance/message:stream` using the request in [CarrierComplianceService.http](CarrierComplianceService/CarrierComplianceService.http). The API's own event flow performs a matching A2A review.
6. **AG-UI:** ask “Draft a concise customer update for the 18-hour delay and explain the proposed recovery credit.” Updates stream into the lower copilot panel.
7. **SSE/API smoke test:** use [ControlTower.Api.http](ControlTower.Api/ControlTower.Api.http) for a regular response, live SSE response, and carrier A2A endpoint discovery.

The full request and direct API prompts are in [ControlTower.Api/README.md](ControlTower.Api/README.md). The solution also includes a VS Code local server entry in [.vscode/mcp.json](.vscode/mcp.json) for tool inspection outside the Aspire run.

## Limitations

The local warehouse and SLA fixtures are synthetic and read-only. The remote hosted MCP is not bundled and requires an authorized endpoint, compatible OpenAI Responses/Foundry deployment, server-specific auth, and actual tool names. The A2A agent provides an advisory, not validated legal interpretation. Group-chat output is a recommendation only; no operational mutation or customer credit is performed. Microsoft Foundry hosting-specific `AddFoundryResponses` is reserved for Use Case 3; this app is Azure OpenAI/Foundry endpoint-ready, not a dedicated Foundry-hosting comparison.
