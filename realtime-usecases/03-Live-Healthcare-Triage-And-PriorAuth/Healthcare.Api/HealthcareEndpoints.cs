using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Healthcare.Api;

public static class HealthcareEndpoints
{
    public static IEndpointRouteBuilder MapHealthcareEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/intake/triage/stream", async (
            PatientIntakeRequest request,
            HttpContext context,
            HealthcareOrchestrator orchestrator,
            ILoggerFactory loggerFactory) =>
        {
            context.Response.ContentType = "text/event-stream";
            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.Append("X-Accel-Buffering", "no");
            var trace = new ConcurrentQueue<HealthcareTraceEvent>();
            using var responseWriteLock = new SemaphoreSlim(1, 1);
            var logger = loggerFactory.CreateLogger("Healthcare.SseEndpoint");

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
                var result = await orchestrator.RunHybridTriageAsync(request, async item =>
                {
                    trace.Enqueue(item);
                    await WriteEventAsync("trace", item);
                }, context.RequestAborted);
                await WriteEventAsync("result", result with { Trace = trace.ToArray() });
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // Disconnect cancels in-flight model, Qdrant, MCP and A2A calls.
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Triage workflow failed for synthetic encounter {EncounterId}", request.EncounterId);
                await WriteEventAsync("error", new { message = "The triage workflow could not be completed.", traceId = context.TraceIdentifier });
            }
        })
            .WithName("StreamPatientTriage")
            .WithSummary("Run intake, concurrent clinical and payer checks, sequential summary, and mandatory clinician approval.")
            .WithTags("Patient Intake")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream");

        endpoints.MapPost("/api/intake/sessions", async Task<Ok<IntakeSessionResponse>> (
            HealthcareOrchestrator orchestrator,
            CancellationToken cancellationToken) =>
        {
            var sessionId = await orchestrator.CreateIntakeSessionAsync(cancellationToken);
            return TypedResults.Ok(new IntakeSessionResponse(sessionId));
        })
            .WithName("CreatePatientIntakeSession")
            .WithSummary("Start a stateful synthetic patient intake session.")
            .WithTags("Patient Intake");

        endpoints.MapPost("/api/intake/sessions/{sessionId}/messages", async (
            string sessionId,
            PatientFollowUpRequest request,
            HealthcareOrchestrator orchestrator,
            CancellationToken cancellationToken) =>
        {
            var response = await orchestrator.SendFollowUpAsync(sessionId, request.Message, cancellationToken);
            return response is null ? Results.NotFound(new { error = "Intake session was not found." }) : Results.Ok(response);
        })
            .WithName("ContinuePatientIntakeSession")
            .WithSummary("Continue a patient intake conversation using the same MAF AgentSession.")
            .WithTags("Patient Intake");

        endpoints.MapPost("/api/clinician-approvals/{approvalId}", async (
            string approvalId,
            ClinicianDecisionRequest request,
            HealthcareOrchestrator orchestrator,
            CancellationToken cancellationToken) =>
        {
            var result = await orchestrator.DecideApprovalAsync(approvalId, request, cancellationToken);
            return result is null
                ? Results.NotFound(new { error = "Approval request not found or already handled." })
                : Results.Ok(new { approvalId, decision = request.Approved ? "approved" : "rejected", request.ClinicianId, request.Rationale, result });
        })
            .WithName("RecordClinicianApproval")
            .WithSummary("Approve or reject the protected clinician sign-off tool request.")
            .WithTags("Clinician Approval");

        endpoints.MapGet("/api/clinical-knowledge/sources", (IConfiguration configuration) =>
                TypedResults.Ok(new
                {
                    collection = configuration["Qdrant:Collection"] ?? "clinical_prior_auth",
                    sources = new[]
                    {
                        "clinical-protocol://demo/urgent-symptom-escalation-v1",
                        "payer-criteria://demo/imaging-mri-v2",
                        "payer-criteria://demo/documentation-and-appeal-v1",
                        "clinical-operations://demo/patient-communications-v1"
                    },
                    boundary = "Illustrative synthetic documents only; not clinical guidance or a real payer policy."
                }))
            .WithName("GetClinicalKnowledgeSources")
            .WithSummary("List synthetic clinical and payer source identifiers indexed in Qdrant.")
            .WithTags("Clinical Evidence");

        return endpoints;
    }
}

public sealed record IntakeSessionResponse(string SessionId);
