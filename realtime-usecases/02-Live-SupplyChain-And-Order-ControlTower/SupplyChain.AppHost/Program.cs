var builder = DistributedApplication.CreateBuilder(args);

var carrierCompliance = builder.AddProject<Projects.CarrierComplianceService>("carrier-compliance")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini");

var freightCalculator = builder.AddProject<Projects.FreightCalculatorService>("freight-calculator")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini");

var warehouseMcpProject = Path.GetFullPath(Path.Combine(
    builder.Environment.ContentRootPath,
    "..",
    "WarehouseMcp.Server",
    "WarehouseMcp.Server.csproj"));

var api = builder.AddProject<Projects.ControlTower_Api>("control-tower-api")
    .WithEnvironment("AZURE_OPENAI_ENDPOINT", builder.Configuration["AZURE_OPENAI_ENDPOINT"] ?? string.Empty)
    .WithEnvironment("AZURE_OPENAI_DEPLOYMENT_NAME", builder.Configuration["AZURE_OPENAI_DEPLOYMENT_NAME"] ?? "gpt-5-mini")
    .WithEnvironment("HOSTED_ISSUE_MCP_URL", builder.Configuration["HOSTED_ISSUE_MCP_URL"] ?? string.Empty)
    .WithEnvironment("HOSTED_ISSUE_MCP_TOOLS", builder.Configuration["HOSTED_ISSUE_MCP_TOOLS"] ?? "search_issues,get_issue")
    .WithEnvironment("WAREHOUSE_MCP_PROJECT_PATH", warehouseMcpProject)
    .WithReference(carrierCompliance)
    .WithReference(freightCalculator)
    .WaitFor(carrierCompliance)
    .WaitFor(freightCalculator);

builder.AddProject<Projects.OrderControlTower_Web>("order-control-tower")
    .WithReference(api)
    .WithEnvironment("ControlTowerApi__BaseUrl", "http://control-tower-api")
    .WaitFor(api);

builder.Build().Run();
