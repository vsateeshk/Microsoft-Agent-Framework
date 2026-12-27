namespace OrderControlTower.Web.Services;

public sealed record SimulatePortDelayRequest(
    string OrderId,
    string CarrierCode,
    string Origin,
    string Destination,
    string Sku,
    int Units,
    int DelayHours,
    DateTimeOffset OriginalEta,
    DateTimeOffset EventTime,
    string DelayReason,
    decimal OrderValueUsd = 240.00m,
    decimal IncrementalFreightPerUnitUsd = 4.50m,
    int ContainerCount = 1,
    int FreeDwellHours = 4,
    decimal PenaltyPerContainerHourUsd = 85m,
    decimal ProposedCustomerCreditPercent = 5m);

public sealed record ControlTowerTraceEvent(string Phase, string Agent, string Text);
public sealed record DelayPlanResponse(string PlanId, SimulatePortDelayRequest Alert, string ConcurrentFindings, string FreightAndEtaCalculation, string NegotiatedPlan, string CarrierComplianceEndpoint, IReadOnlyList<ControlTowerTraceEvent> Trace);
