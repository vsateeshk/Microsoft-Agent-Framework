using ControlTower.Api;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddValidation();
builder.Services.AddOpenApi();
builder.Services.AddHttpClient();
builder.Services.AddAGUI();
builder.Services.AddSingleton<SupplyChainOrchestrator>();

var app = builder.Build();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

var orchestrator = app.Services.GetRequiredService<SupplyChainOrchestrator>();
await orchestrator.InitializeAsync();

app.MapGet("/", () => TypedResults.Ok(new
{
    service = "Live Supply Chain Order Control Tower",
    endpoints = new[]
    {
        "/api/orders/port-delay/stream",
        "/api/partners/carrier-compliance",
        "/agui/controltower"
    }
}));
app.MapControlTowerEndpoints();
app.MapAGUI("/agui/controltower", orchestrator.RetentionAgent);
app.Run();
