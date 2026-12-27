using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI.Assistants;
using OpenAI.Chat;
using OpenAI.Responses;

namespace FreightCalculatorService;

/// <summary>Inputs required for a reproducible delay recovery calculation.</summary>
public sealed record FreightCalculationRequest(
    string OrderId,
    int Units,
    int DelayHours,
    DateTimeOffset OriginalEta,
    DateTimeOffset RevisedEta,
    decimal OrderValueUsd,
    decimal IncrementalFreightPerUnitUsd,
    int FreeDwellHours,
    decimal PenaltyPerContainerHourUsd,
    int ContainerCount,
    decimal ProposedCustomerCreditPercent);

/// <summary>Python-generated calculation explanation returned to the control tower.</summary>
public sealed record FreightCalculationResponse(string Calculation);

public sealed class FreightInterpreterAgent
{
    private readonly AIAgent _agent;

    public FreightInterpreterAgent(IConfiguration configuration)
    {
        var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
            ?? throw new InvalidOperationException("Set AZURE_OPENAI_ENDPOINT in AppHost User Secrets.");
        var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME") ?? "gpt-5-mini";
        List<AITool> tools = [];
#pragma warning disable OPENAI001
        tools.Add(ResponseTool.CreateCodeInterpreterTool(
            new CodeInterpreterToolContainer(
                CodeInterpreterToolContainerConfiguration.CreateAutomaticContainerConfiguration([]))));
#pragma warning restore OPENAI001

        _agent = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential())
            .GetChatClient(deployment)
            .AsAIAgent(
                name: "FreightSlaCodeInterpreter",
                instructions: "You are a logistics analyst. For every calculation, write and execute Python in the Code Interpreter sandbox. Never estimate by mental arithmetic. Return the formulas, inputs, units, rounded totals, and a compact JSON result. Clearly state this is an estimate until confirmed against the executed carrier contract.",
                tools: tools);
    }

    public async Task<string> CalculateAsync(
        FreightCalculationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.Units < 1 || request.DelayHours < 0 || request.ContainerCount < 1 ||
            request.FreeDwellHours < 0 || request.OrderValueUsd < 0 ||
            request.IncrementalFreightPerUnitUsd < 0 || request.PenaltyPerContainerHourUsd < 0 ||
            request.ProposedCustomerCreditPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Freight calculation inputs are outside supported ranges.");
        }

        var prompt = $"""
            Use the Python Code Interpreter tool to execute the following calculation for order {request.OrderId}.
            Inputs:
            units = {request.Units}
            delay_hours = {request.DelayHours}
            original_eta_utc = "{request.OriginalEta:O}"
            revised_eta_utc = "{request.RevisedEta:O}"
            order_value_usd = {request.OrderValueUsd}
            incremental_freight_per_unit_usd = {request.IncrementalFreightPerUnitUsd}
            free_dwell_hours = {request.FreeDwellHours}
            penalty_per_container_hour_usd = {request.PenaltyPerContainerHourUsd}
            container_count = {request.ContainerCount}
            proposed_customer_credit_percent = {request.ProposedCustomerCreditPercent}

            In Python calculate:
            - ETA delta hours from the timestamps.
            - reroute_freight_delta = units * incremental_freight_per_unit_usd.
            - billable_dwell_hours = max(0, delay_hours - free_dwell_hours).
            - port_dwell_penalty = billable_dwell_hours * penalty_per_container_hour_usd * container_count.
            - proposed_customer_credit = order_value_usd * proposed_customer_credit_percent / 100.
            - total_recovery_cost = reroute_freight_delta + port_dwell_penalty + proposed_customer_credit.
            Print a JSON object with each input, each subtotal, the ETA delta, and the total. Include a short human-readable formula explanation. Execute the Python; do not return a manually estimated result.
            """;

        var response = await _agent.RunAsync(prompt, cancellationToken: cancellationToken);
        return string.IsNullOrWhiteSpace(response.Text)
            ? "Code Interpreter returned no calculation text; no cost estimate was produced."
            : response.Text;
    }
}
