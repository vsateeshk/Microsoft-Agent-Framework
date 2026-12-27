var builder = DistributedApplication.CreateBuilder(args);

var qdrant = builder.AddContainer("qdrant-clinical", "qdrant/qdrant", "v1.13.3")
    .WithEndpoint(name: "grpc", port: 6334, targetPort: 6334)
    .WithEndpoint(name: "http", port: 6333, targetPort: 6333);

var payer = builder.AddProject<Projects.InsurancePayerAgent>("insurance-payer-a2a")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini");

var ehrMcpProject = Path.GetFullPath(Path.Combine(
    builder.Environment.ContentRootPath,
    "..",
    "EhrMcp.Server",
    "EhrMcp.Server.csproj"));

var api = builder.AddProject<Projects.Healthcare_Api>("healthcare-api")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini")
    .WithEnvironment("AZURE_OPENAI_EMBEDDING_DEPLOYMENT", builder.Configuration["AZURE_OPENAI_EMBEDDING_DEPLOYMENT"] ?? "text-embedding-3-small")
    .WithEnvironment("QDRANT_HOST", "localhost")
    .WithEnvironment("QDRANT_PORT", "6334")
    .WithEnvironment("EHR_MCP_PROJECT_PATH", ehrMcpProject)
    .WithReference(payer)
    .WaitFor(qdrant)
    .WaitFor(payer);

builder.AddProject<Projects.Healthcare_Web>("healthcare-triage-dashboard")
    .WithReference(api)
    .WithEnvironment("HealthcareApi__BaseUrl", "http://healthcare-api")
    .WaitFor(api);

builder.Build().Run();
