using System.ComponentModel;
using ModelContextProtocol.Server;

[McpServerToolType]
public sealed class SyntheticEhrTools
{
    [McpServerTool, Description("Read the synthetic EHR summary for a non-identifying demo patient key, including allergies, medications, and relevant history.")]
    public static SyntheticPatientSummary GetPatientSummary(
        [Description("Synthetic demo patient key such as PT-DEMO-104. Do not use a real medical record number.")] string patientKey) =>
        patientKey.Equals("PT-DEMO-104", StringComparison.OrdinalIgnoreCase)
            ? new SyntheticPatientSummary(patientKey, ["Penicillin (reported rash)"], ["Lisinopril 10 mg daily"], ["Hypertension (demo history)", "No prior imaging authorization on file"], "Synthetic fixture; not a real patient record.")
            : new SyntheticPatientSummary(patientKey, [], [], [], "No matching synthetic fixture. Do not infer missing history.");

    [McpServerTool, Description("Find synthetic outpatient scheduling slots for a requested service and date range. Returns availability only; it does not book an appointment.")]
    public static IReadOnlyList<SyntheticAppointmentSlot> FindAppointmentSlots(
        [Description("Requested service, for example MRI knee without contrast.")] string requestedService,
        [Description("Number of calendar days to search ahead.")] int daysAhead = 14)
    {
        if (daysAhead is < 1 or > 90)
            throw new ArgumentOutOfRangeException(nameof(daysAhead), "daysAhead must be from 1 through 90.");

        var first = DateTimeOffset.UtcNow.AddDays(3);
        return
        [
            new SyntheticAppointmentSlot("SLOT-DEMO-21", requestedService, first, "North Clinic", "Availability fixture; not reserved."),
            new SyntheticAppointmentSlot("SLOT-DEMO-22", requestedService, first.AddDays(Math.Min(5, daysAhead)), "Central Imaging", "Availability fixture; not reserved.")
        ];
    }

    [McpServerTool, Description("Read a synthetic medication-allergy safety summary for a demo patient key.")]
    public static string GetAllergySummary(
        [Description("Synthetic demo patient key; never a real medical record number.")] string patientKey) =>
        patientKey.Equals("PT-DEMO-104", StringComparison.OrdinalIgnoreCase)
            ? "PT-DEMO-104: reported penicillin-associated rash in synthetic fixture; verify against an authorized EHR before any care decision."
            : $"No allergy fixture found for {patientKey}; this is not evidence that the patient has no allergies.";
}

public sealed record SyntheticPatientSummary(
    string PatientKey,
    IReadOnlyList<string> ReportedAllergies,
    IReadOnlyList<string> CurrentMedications,
    IReadOnlyList<string> RelevantHistory,
    string DataBoundary);

public sealed record SyntheticAppointmentSlot(
    string SlotId,
    string Service,
    DateTimeOffset StartTime,
    string Location,
    string Status);
