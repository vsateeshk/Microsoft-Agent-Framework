# WarehouseMcp.Server

## Role

A local .NET MCP server using stdio transport. It publishes read-only synthetic warehouse stock, alternate-warehouse freight quotes, and a carrier SLA snapshot. The API launches it locally and discovers its tools through the MCP C# client. Its stdout is reserved for MCP JSON-RPC; console logging is directed to stderr.

## Key MCP APIs

- `Host.CreateApplicationBuilder(args)` initializes the standard MCP server host in [Program.cs](Program.cs#L6), and `builder.Services.AddMcpServer()` registers MCP in [Program.cs](Program.cs#L12).
- `WithStdioServerTransport()` configures process-based MCP transport in [Program.cs](Program.cs#L13); `WithTools<WarehouseInventoryTools>()` exports the tool definitions in [Program.cs](Program.cs#L14).
- `[McpServerToolType]` marks the tool class and `[McpServerTool]` exposes methods with `[Description]` metadata in [WarehouseInventoryTools.cs](WarehouseInventoryTools.cs#L4).
- `GetWarehouseInventory(...)`, `FindAlternateWarehouses(...)`, and `GetCarrierSla(...)` perform fixture reads in [WarehouseInventoryTools.cs](WarehouseInventoryTools.cs#L22).
- `ModelContextProtocol` package 1.3.0 mirrors the course local-MCP client stack and official C# SDK hosting API.

## Step-by-step execution flow

1. Aspire builds the console project through an AppHost project reference.
2. ControlTower.Api launches `dotnet run --project <absolute csproj> --no-build` with `StdioClientTransport`.
3. The server initializes `AddMcpServer`, stdio transport, and tools; all logs go to stderr so stdout remains protocol-safe.
4. The API calls `McpClient.ListToolsAsync()`, turns discovered client tools into `AITool`s, and attaches them to `InventoryAgent`.
5. During concurrent analysis, the agent requests SKU/quantity inventory; the tool returns stock remaining after the requested units and per-unit incremental freight.

## Standalone and VS Code setup

From this project directory, run `dotnet run --project .\WarehouseMcp.Server.csproj`. The same server is configured in the parent `.vscode/mcp.json`; open the Use Case 2 folder as the workspace and start the `warehouse-inventory-local` stdio server. No Azure credential is needed to call MCP tools directly; model credentials are only required by the agent that consumes them.

## Copy/paste tool scenarios

The tool registry is discoverable from MCP inspector/host; ask the ControlTower API to run these sample operations:

- `GetWarehouseInventory(sku: "SKU-CH-42", requestedUnits: 24)` — returns the LAX/Phoenix/Dallas inventory fixture after accounting for 24 requested units.
- `FindAlternateWarehouses(sku: "SKU-CH-42", requestedUnits: 24)` — lists only fulfillment warehouses with enough stock, lowest incremental freight first.
- `GetWarehouseInventory(sku: "SKU-CO-17", requestedUnits: 30)` — exercises the alternate SKU inventory fixture.
- `FindAlternateWarehouses(sku: "SKU-UNKNOWN", requestedUnits: 24)` — returns an empty list so the inventory agent must report no fixture evidence rather than invent stock.
- `GetCarrierSla(carrierCode: "BLUEWAVE", lane: "PORT-LAX-PHX")` — returns the sample on-time target, free dwell, and penalty terms.

All inventory/SLA values are sample data and read-only; no reserve, warehouse update, or carrier mutation tool is exposed.
