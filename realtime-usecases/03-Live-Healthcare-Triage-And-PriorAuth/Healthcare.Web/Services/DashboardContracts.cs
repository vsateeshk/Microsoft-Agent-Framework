namespace Healthcare.Web.Services;

public sealed record PatientIntakeRequest(
    string PatientKey,
    string EncounterId,
    int Age,
    string Symptoms,
    string RequestedService,
    string ClinicalReason,
    string PayerPlan,
    DateTimeOffset EncounterTime);

public sealed record IntakeTriage(string Urgency, string Summary, bool NeedsImmediateClinicianReview, string[] MissingInformation);
public sealed record HealthcareTraceEvent(string Phase, string Agent, string Text);
public sealed record ClinicianApprovalView(string ApprovalId, string ToolName, string Arguments, string Status);
public sealed record HealthcareTriageResponse(string CaseId, string SessionId, PatientIntakeRequest Intake, IntakeTriage IntakeTriage, string ConcurrentEvidence, string ClinicalSummary, string PayerAgentEndpoint, ClinicianApprovalView? Approval, IReadOnlyList<HealthcareTraceEvent> Trace);
public sealed record ClinicianDecisionRequest(bool Approved, string ClinicianId, string? Rationale);
public sealed record PatientFollowUpRequest(string Message);
public sealed record PatientFollowUpResponse(string SessionId, string Response);
