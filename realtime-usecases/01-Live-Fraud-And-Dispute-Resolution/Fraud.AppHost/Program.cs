var builder = DistributedApplication.CreateBuilder(args);

var qdrant = builder.AddContainer("qdrant", "qdrant/qdrant", "v1.13.3")
    .WithEndpoint(name: "grpc", port: 6334, targetPort: 6334)
    .WithEndpoint(name: "http", port: 6333, targetPort: 6333);

var api = builder.AddProject<Projects.Fraud_Api>("fraud-api")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini")
    .WithEnvironment("AZURE_OPENAI_EMBEDDING_DEPLOYMENT", builder.Configuration["AZURE_OPENAI_EMBEDDING_DEPLOYMENT"] ?? "text-embedding-3-small")
    .WithEnvironment("QDRANT_HOST", "localhost")
    .WithEnvironment("QDRANT_PORT", "6334")
    .WaitFor(qdrant);

builder.AddProject<Projects.Fraud_Web>("fraud-dashboard")
    .WithReference(api)
    .WithEnvironment("FraudApi__BaseUrl", "http://fraud-api")
    .WaitFor(api);

builder.Build().Run();
