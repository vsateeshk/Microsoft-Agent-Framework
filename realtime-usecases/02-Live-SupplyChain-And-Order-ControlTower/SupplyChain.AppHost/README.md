# SupplyChain.AppHost

## Role

Aspire composition root for the local order-control-tower stack. It starts the control-tower API, separate A2A carrier-compliance agent, separate Code Interpreter worker, and Blazor dashboard. It computes the local MCP project path and passes it to the API, which launches the stdio server as a child process. The AppHost and resource graph are in [Program.cs](Program.cs#L1); .NET 10, patched Aspire SDK 13.6.5, CLI bundle, and YamlDotNet hardening pin are in [SupplyChain.AppHost.csproj](SupplyChain.AppHost.csproj#L1).

## Key Aspire APIs

- `DistributedApplication.CreateBuilder(args)` and `builder.Build().Run()` compose/run the distributed application.
- `AddProject<Projects.CarrierComplianceService>(...)`, `AddProject<Projects.FreightCalculatorService>(...)`, `AddProject<Projects.ControlTower_Api>(...)`, and `AddProject<Projects.OrderControlTower_Web>(...)` add child resources.
- `WithReference(...)` wires Aspire service discovery; `WaitFor(...)` orders dependent API startup behind the carrier and calculator services.
- `WithEnvironment(...)` forwards User Secrets and the local Warehouse MCP project path. The optional hosted issue MCP endpoint and comma-separated tool allowlist are forwarded only as configuration values, never credentials.

## Step-by-step execution

1. AppHost loads Azure OpenAI and optional hosted-MCP settings from its User Secrets.
2. It launches the independent Carrier Compliance A2A and Freight Calculator services.
3. It starts ControlTower.Api after those resources are ready and computes the local MCP server `.csproj` path.
4. ControlTower.Api launches WarehouseMcp.Server over stdio, discovers tool definitions, then runs the concurrent/group-chat agents.
5. The dashboard gets an Aspire service-discovery reference and connects to API SSE and AG-UI routes.
6. Aspire Dashboard provides health, logs, traces and metrics across the services.

## Configuration and launch

Create secrets here so Aspire forwards them to the services:

```powershell
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set AZURE_OPENAI_ENDPOINT "https://YOUR-RESOURCE.openai.azure.com/"
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set AZURE_OPENAI_DEPLOYMENT_NAME "gpt-5-mini"
# Optional; configure a trusted hosted issue MCP endpoint and actual tool names.
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set HOSTED_ISSUE_MCP_URL "https://YOUR-HOSTED-MCP-ENDPOINT/"
dotnet user-secrets --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj set HOSTED_ISSUE_MCP_TOOLS "search_issues,get_issue"
dotnet run --project .\SupplyChain.AppHost\SupplyChain.AppHost.csproj
```

Requirements: .NET 10 SDK, Azure CLI sign-in, an Azure OpenAI-compatible chat deployment, and a Responses-capable Code Interpreter deployment. Hosted MCP is optional and requires compatible authorization. See the [use-case run guide](../README.md#prerequisites-and-configuration).

## Sample live inputs

The AppHost has no business endpoint of its own; verify that it brings up every resource using the same event that the dashboard's **Simulate Live Port Delay Event** button submits: `ORD-78421`, `BLUEWAVE`, `PORT-LAX` → `PHOENIX-AZ`, `SKU-CH-42`, 24 units, 18 hours. For calculation/routing branch coverage, vary the SKU to `SKU-CO-17`, units to 30, and delay to 8 hours. Configure hosted MCP and its exact read-only tool names to exercise the remote branch; leave the URL absent to exercise the local-only branch.

## Notes

The local MCP subprocess is started by the API, not by a separate Aspire network endpoint, because stdio MCP is process-based. AppHost references the MCP project to ensure it is built before launch. All operations remain synthetic and read-only.
