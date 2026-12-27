using System.ComponentModel.DataAnnotations;

namespace ControlTower.Api;

/// <summary>Simulated carrier event that starts live order re-planning.</summary>
public sealed record SimulatePortDelayRequest
{
    /// <summary>Unique order identifier from the commerce system.</summary>
    [Required, StringLength(40, MinimumLength = 3)]
    public required string OrderId { get; init; }

    /// <summary>Carrier code used for local SLA and optional hosted issue lookup.</summary>
    [Required, StringLength(40, MinimumLength = 2)]
    public required string CarrierCode { get; init; }

    /// <summary>Origin port or warehouse.</summary>
    [Required, StringLength(80, MinimumLength = 2)]
    public required string Origin { get; init; }

    /// <summary>Customer delivery destination.</summary>
    [Required, StringLength(80, MinimumLength = 2)]
    public required string Destination { get; init; }

    /// <summary>Item SKU to fulfill after rerouting.</summary>
    [Required, StringLength(40, MinimumLength = 3)]
    public required string Sku { get; init; }

    /// <summary>Units in the delayed order.</summary>
    [Range(1, 10000)]
    public int Units { get; init; } = 24;

    /// <summary>Estimated delay at the port.</summary>
    [Range(1, 240)]
    public int DelayHours { get; init; } = 18;

    /// <summary>Expected delivery time before the delay event.</summary>
    public DateTimeOffset OriginalEta { get; init; }

    /// <summary>Reported timestamp for the carrier event.</summary>
    public DateTimeOffset EventTime { get; init; }

    /// <summary>Estimated order value in USD used to compare compensation options.</summary>
    [Range(0.01, 1000000)]
    public decimal OrderValueUsd { get; init; } = 240.00m;

    /// <summary>Incremental reroute freight per unit, supplied by the lane quote service.</summary>
    [Range(0, 100000)]
    public decimal IncrementalFreightPerUnitUsd { get; init; } = 4.50m;

    /// <summary>Number of containers covered by the delay event.</summary>
    [Range(1, 1000)]
    public int ContainerCount { get; init; } = 1;

    /// <summary>Free port dwell allowance from the current SLA.</summary>
    [Range(0, 240)]
    public int FreeDwellHours { get; init; } = 4;

    /// <summary>Port dwell penalty in USD per container-hour after free time.</summary>
    [Range(0, 100000)]
    public decimal PenaltyPerContainerHourUsd { get; init; } = 85m;

    /// <summary>Customer credit percentage proposed for the order.</summary>
    [Range(0, 100)]
    public decimal ProposedCustomerCreditPercent { get; init; } = 5m;

    /// <summary>Concise carrier-provided reason or port alert.</summary>
    [StringLength(500)]
    public string DelayReason { get; init; } = "Port congestion following a berth closure";
}

/// <summary>Trace event emitted during the concurrent and group-chat planning phases.</summary>
public sealed record ControlTowerTraceEvent(string Phase, string Agent, string Text);

/// <summary>Complete rerouting and customer-retention recommendation.</summary>
public sealed record DelayPlanResponse(
    string PlanId,
    SimulatePortDelayRequest Alert,
    string ConcurrentFindings,
    string FreightAndEtaCalculation,
    string NegotiatedPlan,
    string CarrierComplianceEndpoint,
    IReadOnlyList<ControlTowerTraceEvent> Trace);
