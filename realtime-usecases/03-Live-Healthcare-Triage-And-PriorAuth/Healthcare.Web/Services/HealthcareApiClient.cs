using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.AGUI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Chat;

namespace Healthcare.Web.Services;

public sealed class HealthcareApiClient(HttpClient httpClient, IConfiguration configuration)
{
    private string BaseAddress => configuration["HealthcareApi:BaseUrl"] ?? "http://localhost:5500";

    public async Task<HealthcareTriageResponse> StreamTriageAsync(
        PatientIntakeRequest request,
        Func<HealthcareTraceEvent, Task> onTrace,
        CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(BaseAddress), "/api/intake/triage/stream"))
        {
            Content = JsonContent.Create(request)
        };
        using var response = await httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var eventName = string.Empty;
        var data = new StringBuilder();
        HealthcareTriageResponse? result = null;

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length > 0)
                {
                    var payload = data.ToString();
                    if (eventName == "trace")
                    {
                        var trace = JsonSerializer.Deserialize<HealthcareTraceEvent>(payload, options);
                        if (trace is not null) await onTrace(trace);
                    }
                    else if (eventName == "result")
                    {
                        result = JsonSerializer.Deserialize<HealthcareTriageResponse>(payload, options);
                    }
                    else if (eventName == "error")
                    {
                        using var error = JsonDocument.Parse(payload);
                        throw new InvalidOperationException(error.RootElement.GetProperty("message").GetString());
                    }
                }
                eventName = string.Empty;
                data.Clear();
            }
            else if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                eventName = line[6..].Trim();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0) data.Append('\n');
                data.Append(line[5..].TrimStart());
            }
        }

        return result ?? throw new InvalidOperationException("Healthcare API stream ended without a result event.");
    }

    public async Task<string> DecideAsync(string approvalId, ClinicianDecisionRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            new Uri(new Uri(BaseAddress), $"/api/clinician-approvals/{approvalId}"),
            request,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
        return body?.RootElement.GetProperty("result").GetString() ?? "Clinician decision recorded.";
    }

    public async Task<PatientFollowUpResponse> SendFollowUpAsync(
        string sessionId,
        string message,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            new Uri(new Uri(BaseAddress), $"/api/intake/sessions/{sessionId}/messages"),
            new PatientFollowUpRequest(message),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PatientFollowUpResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Intake session returned an empty response.");
    }

    public async Task StreamAguiChatAsync(
        string prompt,
        Func<string, Task> onChunk,
        CancellationToken cancellationToken = default)
    {
        var agent = new AGUIChatClient(
                httpClient,
                new Uri(new Uri(BaseAddress), "/agui/healthcare").ToString(),
                NullLoggerFactory.Instance)
            .AsAIAgent(name: "HealthcareDashboardAGUIClient");

        await foreach (var update in agent.RunStreamingAsync(prompt).WithCancellation(cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
                await onChunk(update.Text);
        }
    }
}
