using Healthcare.Api;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddValidation();
builder.Services.AddOpenApi();
builder.Services.AddHttpClient();
builder.Services.AddAGUI();
builder.Services.AddSingleton<HealthcareOrchestrator>();

var app = builder.Build();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

var orchestrator = app.Services.GetRequiredService<HealthcareOrchestrator>();
await orchestrator.InitializeAsync();

app.MapGet("/", () => TypedResults.Ok(new
{
    service = "Healthcare Triage and Prior Authorization Demo",
    endpoints = new[]
    {
        "/api/intake/triage/stream",
        "/api/intake/sessions",
        "/api/clinician-approvals/{approvalId}",
        "/api/clinical-knowledge/sources",
        "/agui/healthcare"
    },
    data = "synthetic demo fixtures only"
}));
app.MapHealthcareEndpoints();
app.MapAGUI("/agui/healthcare", orchestrator.IntakeAgent);
app.Run();
