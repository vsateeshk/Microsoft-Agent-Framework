using Fraud.Api;
using System.Text.Json;
using Microsoft.Agents.AI.Hosting.AGUI.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddAGUI();
builder.Services.AddSingleton<FraudAgentService>();

var app = builder.Build();
app.MapDefaultEndpoints();

var agents = app.Services.GetRequiredService<FraudAgentService>();
await agents.InitializeAsync();

app.MapGet("/", () => Results.Ok(new
{
    service = "Live Fraud and Dispute Resolution API",
    endpoints = new[] { "/api/transactions/analyze", "/api/approvals/{approvalId}", "/agui/fraud" }
}));

app.MapPost("/api/transactions/analyze", async (
    TransactionAlert transaction,
    FraudAgentService service,
    CancellationToken cancellationToken) =>
{
    var result = await service.AnalyzeAsync(transaction, "handoff", cancellationToken);
    return Results.Ok(result);
});

app.MapPost("/api/transactions/analyze-sequential", async (
    TransactionAlert transaction,
    FraudAgentService service,
    CancellationToken cancellationToken) =>
{
    var result = await service.AnalyzeAsync(transaction, "sequential", cancellationToken);
    return Results.Ok(result);
});

app.MapPost("/api/transactions/analyze/stream", async (
    TransactionAlert transaction,
    HttpContext context,
    FraudAgentService service) =>
{
    context.Response.ContentType = "text/event-stream";
    context.Response.Headers.CacheControl = "no-cache";
    context.Response.Headers.Append("X-Accel-Buffering", "no");

    async Task WriteEventAsync(string eventName, object payload)
    {
        var json = JsonSerializer.Serialize(payload);
        await context.Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    try
    {
        var topology = string.Equals(context.Request.Query["topology"], "sequential", StringComparison.OrdinalIgnoreCase)
            ? "sequential"
            : "handoff";
        var analysis = await service.AnalyzeAsync(
            transaction,
            topology,
            context.RequestAborted,
            item => WriteEventAsync("trace", item));
        await WriteEventAsync("result", analysis);
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // The browser disconnected; cancel the in-flight model and retrieval calls.
    }
    catch (Exception exception)
    {
        await WriteEventAsync("error", new { message = exception.Message });
    }
});

app.MapPost("/api/approvals/{approvalId}", async (
    string approvalId,
    ApprovalDecision decision,
    FraudAgentService service,
    CancellationToken cancellationToken) =>
{
    var outcome = await service.DecideApprovalAsync(approvalId, decision, cancellationToken);
    return outcome is null
        ? Results.NotFound(new { error = "Approval request not found or already handled." })
        : Results.Ok(new { approvalId, decision = decision.Approved ? "approved" : "rejected", decision.Analyst, decision.Reason, outcome });
});

app.MapPost("/api/sessions", async (FraudAgentService service, CancellationToken cancellationToken) =>
    Results.Ok(new { sessionId = await service.CreateConversationAsync(cancellationToken) }));

app.MapPost("/api/sessions/{sessionId}/messages", async (
    string sessionId,
    SessionMessageRequest request,
    FraudAgentService service,
    CancellationToken cancellationToken) =>
{
    var response = await service.SendConversationMessageAsync(sessionId, request.Message, cancellationToken);
    return response is null ? Results.NotFound() : Results.Ok(response);
});

app.MapAGUI("/agui/fraud", agents.ConversationAgent);
app.Run();
