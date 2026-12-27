using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.AGUI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.AI;
using OpenAI.Chat;

namespace OrderControlTower.Web.Services;

public sealed class ControlTowerApiClient(HttpClient httpClient, IConfiguration configuration)
{
    private string BaseAddress => configuration["ControlTowerApi:BaseUrl"] ?? "http://localhost:5390";

    public async Task<DelayPlanResponse> StreamPortDelayAsync(
        SimulatePortDelayRequest alert,
        Func<ControlTowerTraceEvent, Task> onTrace,
        CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(new Uri(BaseAddress), "/api/orders/port-delay/stream"))
        {
            Content = JsonContent.Create(alert)
        };
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var eventName = string.Empty;
        var data = new StringBuilder();
        DelayPlanResponse? result = null;

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length > 0)
                {
                    var payload = data.ToString();
                    if (eventName == "trace")
                    {
                        var trace = JsonSerializer.Deserialize<ControlTowerTraceEvent>(payload, options);
                        if (trace is not null) await onTrace(trace);
                    }
                    else if (eventName == "result")
                    {
                        result = JsonSerializer.Deserialize<DelayPlanResponse>(payload, options);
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

        return result ?? throw new InvalidOperationException("The control tower stream ended without a final result event.");
    }

    public async Task StreamAguiChatAsync(
        string prompt,
        Func<string, Task> onChunk,
        CancellationToken cancellationToken = default)
    {
        var agent = new AGUIChatClient(
                httpClient,
                new Uri(new Uri(BaseAddress), "/agui/controltower").ToString(),
                NullLoggerFactory.Instance)
            .AsAIAgent(name: "ControlTowerDashboardAGUIClient");

        await foreach (var update in agent.RunStreamingAsync(prompt).WithCancellation(cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
                await onChunk(update.Text);
        }
    }
}
