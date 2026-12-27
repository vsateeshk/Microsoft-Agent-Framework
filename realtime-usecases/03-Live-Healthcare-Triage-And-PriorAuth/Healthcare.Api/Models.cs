using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Healthcare.Api;

/// <summary>Synthetic patient intake data for the healthcare triage demonstration.</summary>
public sealed record PatientIntakeRequest
{
    /// <summary>Non-identifying demo patient key; never use a real medical record number.</summary>
    [Required, StringLength(40, MinimumLength = 3)]
    public required string PatientKey { get; init; }

    /// <summary>Encounter identifier within the demo workspace.</summary>
    [Required, StringLength(40, MinimumLength = 3)]
    public required string EncounterId { get; init; }

    /// <summary>Patient age in whole years for the synthetic case.</summary>
    [Range(0, 120)]
    public int Age { get; init; } = 42;

    /// <summary>Patient's current symptom description; demo data only.</summary>
    [Required, StringLength(2000, MinimumLength = 5)]
    public required string Symptoms { get; init; }

    /// <summary>Requested service for a synthetic prior-authorization review.</summary>
    [Required, StringLength(120, MinimumLength = 2)]
    public required string RequestedService { get; init; }

    /// <summary>Diagnosis or clinical reason associated with the request.</summary>
    [Required, StringLength(300, MinimumLength = 2)]
    public required string ClinicalReason { get; init; }

    /// <summary>Coverage plan identifier from synthetic demo data.</summary>
    [Required, StringLength(50, MinimumLength = 2)]
    public required string PayerPlan { get; init; }

    /// <summary>Encounter time in ISO-8601 with an explicit offset.</summary>
    public DateTimeOffset EncounterTime { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>Typed initial intake classification.</summary>
public sealed record IntakeTriage(
    [property: JsonPropertyName("urgency")] string Urgency,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("needsImmediateClinicianReview")] bool NeedsImmediateClinicianReview,
    [property: JsonPropertyName("missingInformation")] string[] MissingInformation);

/// <summary>Trace event for the hybrid clinical/prior-authorization orchestration.</summary>
public sealed record HealthcareTraceEvent(string Phase, string Agent, string Text);

/// <summary>Clinician approval prompt held until an explicit decision is made.</summary>
public sealed record ClinicianApprovalView(string ApprovalId, string ToolName, string Arguments, string Status);

/// <summary>Final triage and prior-authorization recommendation returned to the dashboard.</summary>
public sealed record HealthcareTriageResponse(
    string CaseId,
    string SessionId,
    PatientIntakeRequest Intake,
    IntakeTriage IntakeTriage,
    string ConcurrentEvidence,
    string ClinicalSummary,
    string PayerAgentEndpoint,
    ClinicianApprovalView? Approval,
    IReadOnlyList<HealthcareTraceEvent> Trace);

/// <summary>Clinician's explicit approve/reject decision.</summary>
public sealed record ClinicianDecisionRequest
{
    /// <summary>Whether the proposed care or prior-authorization plan is approved.</summary>
    public bool Approved { get; init; }

    /// <summary>Demo clinician identifier. Production identity must come from authenticated claims.</summary>
    [Required, StringLength(80, MinimumLength = 2)]
    public required string ClinicianId { get; init; }

    /// <summary>Reason recorded with the clinician's decision.</summary>
    [StringLength(1000)]
    public string? Rationale { get; init; }
}

/// <summary>Follow-up turn for the multi-turn intake session.</summary>
public sealed record PatientFollowUpRequest
{
    /// <summary>Patient's additional symptom, history, or question.</summary>
    [Required, StringLength(2000, MinimumLength = 1)]
    public required string Message { get; init; }
}

/// <summary>Follow-up response associated with a persisted in-process session.</summary>
public sealed record PatientFollowUpResponse(string SessionId, string Response);
