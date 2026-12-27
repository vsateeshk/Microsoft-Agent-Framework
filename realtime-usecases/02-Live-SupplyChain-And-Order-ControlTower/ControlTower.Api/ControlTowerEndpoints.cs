using System.Text.Json;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ControlTower.Api;

public static class ControlTowerEndpoints
{
    public static IEndpointRouteBuilder MapControlTowerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/orders/port-delay", async Task<Ok<DelayPlanResponse>> (
            SimulatePortDelayRequest request,
            SupplyChainOrchestrator orchestrator,
            CancellationToken cancellationToken) =>
        {
            var plan = await orchestrator.SimulatePortDelayAsync(request, cancellationToken: cancellationToken);
            return TypedResults.Ok(plan);
        })
            .WithName("AnalyzePortDelay")
            .WithSummary("Run concurrent logistics analysis, freight calculation, A2A compliance review, and group-chat planning.")
            .WithTags("Orders");

        endpoints.MapPost("/api/orders/port-delay/stream", async (
            SimulatePortDelayRequest request,
            HttpContext context,
            SupplyChainOrchestrator orchestrator) =>
        {
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.Append("X-Accel-Buffering", "no");
            var trace = new ConcurrentQueue<ControlTowerTraceEvent>();
            using var responseWriteLock = new SemaphoreSlim(1, 1);

            async Task WriteEventAsync(string eventName, object payload)
            {
                var json = JsonSerializer.Serialize(payload);
                await responseWriteLock.WaitAsync(context.RequestAborted);
                try
                {
                    await context.Response.WriteAsync($"event: {eventName}\ndata: {json}\n\n", context.RequestAborted);
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                }
                finally
                {
                    responseWriteLock.Release();
                }
            }

            try
            {
                var plan = await orchestrator.SimulatePortDelayAsync(request, async item =>
                {
                    trace.Enqueue(item);
                    await WriteEventAsync("trace", item);
                }, context.RequestAborted);
                await WriteEventAsync("result", plan with { Trace = trace.ToArray() });
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // Stop concurrent model and MCP work when the browser leaves the stream.
            }
            catch (Exception exception)
            {
                await WriteEventAsync("error", new { message = exception.Message });
            }
        })
            .WithName("StreamPortDelayPlan")
            .WithSummary("Stream live port-delay planning trace events using server-sent events.")
            .WithTags("Orders")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");

        endpoints.MapGet("/api/partners/carrier-compliance", (IConfiguration configuration) =>
                TypedResults.Ok(new
                {
                    protocol = "A2A HTTP+JSON",
                    baseUrl = configuration["CarrierCompliance:BaseUrl"] ?? "http://carrier-compliance",
                    endpoint = "/a2a/carrier-compliance",
                    agentCard = "/.well-known/agent-card.json"
                }))
            .WithName("GetCarrierComplianceAgent")
            .WithSummary("Return the independent carrier-compliance A2A endpoint information.")
            .WithTags("Partners");

        return endpoints;
    }
}
