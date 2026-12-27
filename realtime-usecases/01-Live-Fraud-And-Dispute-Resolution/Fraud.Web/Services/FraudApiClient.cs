using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.AGUI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fraud.Web.Services;

public sealed class FraudApiClient(HttpClient httpClient, IConfiguration configuration)
{
    private string BaseAddress => configuration["FraudApi:BaseUrl"] ?? "http://localhost:5280";

    public async Task<TransactionAnalysis> AnalyzeAsync(TransactionAlert transaction, bool sequential = false)
    {
        var path = sequential ? "/api/transactions/analyze-sequential" : "/api/transactions/analyze";
        using var response = await httpClient.PostAsJsonAsync(new Uri(new Uri(BaseAddress), path), transaction);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TransactionAnalysis>())
            ?? throw new InvalidOperationException("The fraud API returned an empty analysis response.");
    }

    public async Task<TransactionAnalysis> AnalyzeStreamingAsync(
        TransactionAlert transaction,
        bool sequential,
        Func<WorkflowEventDto, Task> onTrace)
    {
        var path = "/api/transactions/analyze/stream" + (sequential ? "?topology=sequential" : string.Empty);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(BaseAddress), path))
        {
            Content = JsonContent.Create(transaction)
        };
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var eventName = string.Empty;
        var data = new StringBuilder();
        TransactionAnalysis? analysis = null;
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length > 0)
                {
                    var payload = data.ToString();
                    if (eventName == "trace")
                    {
                        var trace = JsonSerializer.Deserialize<WorkflowEventDto>(payload, options);
                        if (trace is not null) await onTrace(trace);
                    }
                    else if (eventName == "result")
                    {
                        analysis = JsonSerializer.Deserialize<TransactionAnalysis>(payload, options);
                    }
                    else if (eventName == "error")
                    {
                        throw new InvalidOperationException(JsonDocument.Parse(payload).RootElement.GetProperty("message").GetString());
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

        return analysis ?? throw new InvalidOperationException("The fraud API stream ended without a result event.");
    }

    public async Task<string> DecideApprovalAsync(string approvalId, bool approved, string analyst, string? reason)
    {
        using var response = await httpClient.PostAsJsonAsync(
            new Uri(new Uri(BaseAddress), $"/api/approvals/{approvalId}"),
            new ApprovalDecision(approved, analyst, reason));
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ApprovalResult>();
        return result?.Outcome ?? "Decision recorded.";
    }

    public async Task StreamAguiChatAsync(string prompt, Func<string, Task> onChunk, CancellationToken cancellationToken = default)
    {
        var agent = new AGUIChatClient(
                httpClient,
                new Uri(new Uri(BaseAddress), "/agui/fraud").ToString(),
                NullLoggerFactory.Instance)
            .AsAIAgent(name: "FraudDashboardAGUIClient");

        await foreach (var update in agent.RunStreamingAsync(prompt).WithCancellation(cancellationToken))
        {
            if (!string.IsNullOrEmpty(update.Text))
                await onChunk(update.Text);
        }
    }

    private sealed record ApprovalResult(string ApprovalId, string Decision, string Analyst, string? Reason, string Outcome);
}
