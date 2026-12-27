# Fraud.AppHost

## Role

The .NET Aspire composition root for the local learning deployment. It starts a Qdrant container, the fraud API, and the Blazor dashboard; the API waits for Qdrant, and the frontend receives an Aspire service-discovery reference to the API. Project and Qdrant declarations are in [Program.cs](Program.cs#L3), [API registration](Program.cs#L7), and [dashboard registration](Program.cs#L15); `net10.0` and patched `Aspire.AppHost.Sdk/13.6.5` are pinned in [Fraud.AppHost.csproj](Fraud.AppHost.csproj#L1).

## Key Aspire APIs

- `DistributedApplication.CreateBuilder(args)` and `builder.Build().Run()` create/run the Aspire application.
- `AddContainer("qdrant", ...)`, `WithEndpoint(...)`, and `WaitFor(qdrant)` manage Qdrant and startup dependency.
- `AddProject<Projects.Fraud_Api>(...)` and `AddProject<Projects.Fraud_Web>(...)` register services; `WithReference(api)` gives the dashboard the service-discovery relationship.
- `WithEnvironment(...)` forwards Azure deployment settings from the AppHost's configuration, and sets the sample Qdrant host and port.
- The AppHost enables `AspireUseCliBundle` in [Fraud.AppHost.csproj](Fraud.AppHost.csproj#L7) and pins `YamlDotNet` 18.1.2 to a patched release in [Fraud.AppHost.csproj](Fraud.AppHost.csproj#L14).

## Execution flow

1. Aspire loads AppHost configuration, including its user secrets.
2. Qdrant starts with local HTTP port 6333 and gRPC port 6334.
3. Fraud.Api starts after Qdrant, reads the Azure endpoint/deployment settings, authenticates through Azure CLI, seeds policy vectors, then serves APIs.
4. Fraud.Web starts after Fraud.Api and resolves `http://fraud-api` using service discovery.
5. Aspire Dashboard displays resource health, console output, traces, and metrics. The API and UI both call `AddServiceDefaults()` through their startup code.

## Configuration and launch

Set User Secrets on this project (do not add endpoint credentials to JSON):

```powershell
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_ENDPOINT "https://YOUR-RESOURCE.openai.azure.com/"
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_DEPLOYMENT_NAME "gpt-5-mini"
dotnet user-secrets --project .\Fraud.AppHost\Fraud.AppHost.csproj set AZURE_OPENAI_EMBEDDING_DEPLOYMENT "text-embedding-3-small"
dotnet run --project .\Fraud.AppHost\Fraud.AppHost.csproj
```

Requires .NET 10 SDK, Docker Desktop/engine, Azure CLI sign-in, an Azure OpenAI-compatible chat deployment, and a 1,536-dimensional embeddings deployment. See [the use-case README](../README.md#prerequisites-and-credentials) for full setup and test prompts.

## Sample live inputs

The dashboard submits these scenarios to the API. The AppHost itself has no business logic:

- High-value refund approval: `TX-1001`, `CUST-2048`, `Harbor & Pine Electronics`, amount `725.50`, consumer card.
- Corporate freeze approval: same sample event with `CorporateCard = true`, amount `250.00`.
- Non-gated case: amount `250.00`, `CorporateCard = false`.
- To exercise Qdrant retrieval, the event's investigator asks about a duplicate charge, chargeback evidence, or corporate-card containment; those subjects match seeded policy documents.

## Notes

The reference course pins Aspire AppHost SDK 13.2.4; this solution uses patched 13.6.5 from the compatible 13.x release line to avoid carrying known advisories from that older SDK. Re-audit all dependencies as part of every deployment/update.
