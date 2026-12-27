using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace Fraud.Api;

public sealed class CustomerRiskMemory
{
    public string? CustomerId { get; set; }
    public int PriorDisputes { get; set; }
    public List<string> RecentCaseNotes { get; set; } = [];
}

public sealed class CustomerRiskContextProvider : AIContextProvider
{
    private readonly ProviderSessionState<CustomerRiskMemory> _state = new(
        _ => new CustomerRiskMemory(), nameof(CustomerRiskContextProvider));

    public CustomerRiskContextProvider() : base(null, null) { }

    public override IReadOnlyList<string> StateKeys => [_state.StateKey];

    public CustomerRiskMemory GetMemory(AgentSession session) => _state.GetOrInitializeState(session);

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var memory = _state.GetOrInitializeState(context.Session);
        var notes = memory.RecentCaseNotes.Count == 0 ? "No prior case notes." : string.Join(" | ", memory.RecentCaseNotes.TakeLast(5));
        var instructions = new StringBuilder()
            .AppendLine($"Customer ID: {memory.CustomerId ?? "not yet identified"}.")
            .AppendLine($"Prior disputes recorded in this demo session: {memory.PriorDisputes}.")
            .AppendLine($"Recent case memory: {notes}")
            .AppendLine("Treat session memory as context only; verify every decision against the current ledger and policy.")
            .ToString();
        return ValueTask.FromResult(new AIContext { Instructions = instructions });
    }

    protected override ValueTask StoreAIContextAsync(
        InvokedContext context,
        CancellationToken cancellationToken = default)
    {
        var memory = _state.GetOrInitializeState(context.Session);
        foreach (var message in context.RequestMessages.Where(message => message.Role == ChatRole.User))
        {
            var text = message.Text ?? string.Empty;
            if (text.Contains("Customer ID:", StringComparison.OrdinalIgnoreCase))
            {
                var value = text.Split("Customer ID:", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrWhiteSpace(value))
                    memory.CustomerId = value.Split([' ', ',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                memory.RecentCaseNotes.Add(text.Length > 240 ? text[..240] : text);
                if (memory.RecentCaseNotes.Count > 20)
                    memory.RecentCaseNotes.RemoveAt(0);
            }
        }

        _state.SaveState(context.Session, memory);
        return ValueTask.CompletedTask;
    }
}
