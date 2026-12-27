# Real-Time Enterprise Use Cases

A study-oriented set of .NET 10, .NET Aspire, Microsoft Agent Framework (MAF), Microsoft Foundry, and AG-UI solutions. Each use case is an independent `.slnx` with its own AppHost, ServiceDefaults, agent API, and Blazor frontend.

## Feature comparison

| Capability | 01 · Fraud & Disputes | 02 · Supply Chain | 03 · Healthcare |
|---|---:|---:|---:|
| MCP (local / hosted) | — | ✓ | Planned |
| A2A | — | ✓ | Planned |
| Qdrant RAG / `TextSearchProvider` | ✓ | — | ✓ |
| `ApprovalRequiredAIFunction` | ✓ | — | ✓ |
| Group chat | — | ✓ | — |
| Handoff workflow | ✓ | — | — |
| Code Interpreter | — | ✓ | — |
| AG-UI + Blazor | ✓ | ✓ | Planned |
| Microsoft Foundry hosting comparison | Foundry endpoint-ready | — | Planned |
| .NET Aspire AppHost / ServiceDefaults | ✓ | ✓ | ✓ |

**Delivery status:** Phase 1 is verified in [01-Live-Fraud-And-Dispute-Resolution](01-Live-Fraud-And-Dispute-Resolution/README.md); Phase 2 is implemented in [02-Live-SupplyChain-And-Order-ControlTower](02-Live-SupplyChain-And-Order-ControlTower/README.md). Use Case 3 is planned for Phase 3; its marks describe intended coverage, not files delivered yet.

## Reference alignment and package baseline

The examples in `src/develop-agents.slnx` target `net10.0`, enable nullable reference types and implicit usings, and use direct `PackageReference` version pins (there is no central package version file in the inspected source). Package versions vary by teaching example, so each independent solution chooses a compatible set rather than claiming a universal MAF version:

- Azure OpenAI: `Azure.AI.OpenAI` 2.9.0-beta.1 and `Azure.Identity` 1.21.0.
- MAF agent integration: `Microsoft.Agents.AI.OpenAI` 1.5.0 and `Microsoft.Agents.AI.Workflows` 1.5.0 in this solution. The reference workflow samples use 1.4.0, but the AG-UI 1.5 hosting dependency requires Workflows 1.5.0, so this solution raises the workflow package to avoid a NuGet downgrade.
- Qdrant RAG: `Microsoft.SemanticKernel.Connectors.Qdrant` 1.74.0-preview.
- AG-UI: `Microsoft.Agents.AI.Hosting.AGUI.AspNetCore` and `Microsoft.Agents.AI.AGUI` 1.5.0-preview.260507.1.
- Aspire AppHost SDK: the inspected reference samples use 13.2.3/13.2.4; both generated AppHosts use patched 13.6.5 from the compatible 13.x line. ServiceDefaults pins the .NET 10.5.x resilience/service-discovery packages and OpenTelemetry 1.15.x packages, following the reference pattern.
- Aspire AppHost explicitly pins transitive `YamlDotNet` 18.1.2 (patched advisory version) and enables the CLI bundle; this is an AppHost hardening override rather than a MAF reference package.
- Use Case 2 keeps MAF Code Interpreter 1.3.0 in a separate service, following section 6's Responses-native tool setup; its MAF 1.5 workflow/API and AG-UI packages remain isolated from that service.

Preview and beta packages are intentionally pinned to match the reference APIs. Re-evaluate versions and API compatibility before production deployment.

## Build

From each use-case folder, restore/build its solution, for example:

```powershell
dotnet build .\01-Live-Fraud-And-Dispute-Resolution\LiveFraud.slnx
```

See each use-case README for credentials, Qdrant startup, Aspire launch, and live test prompts. Avoid checking credentials into `appsettings.json`; use .NET User Secrets or environment variables.
