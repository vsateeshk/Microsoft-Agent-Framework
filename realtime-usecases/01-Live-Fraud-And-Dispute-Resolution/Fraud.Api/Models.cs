using System.Text.Json.Serialization;

namespace Fraud.Api;

public sealed record TransactionAlert(
    string TransactionId,
    string CustomerId,
    string Merchant,
    decimal Amount,
    string Currency = "USD",
    string Country = "US",
    bool CorporateCard = false,
    string? CustomerNote = null);

public sealed record TransactionTriage(
    [property: JsonPropertyName("riskLevel")] string RiskLevel,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("recommendedAction")] string RecommendedAction,
    [property: JsonPropertyName("requiresHumanReview")] bool RequiresHumanReview);

public sealed record WorkflowEventDto(string Agent, string Text);

public sealed record ApprovalView(string ApprovalId, string ToolName, string Arguments, string Status);

public sealed record TransactionAnalysis(
    string CaseId,
    TransactionAlert Transaction,
    TransactionTriage Triage,
    string Summary,
    IReadOnlyList<WorkflowEventDto> Events,
    ApprovalView? Approval);

public sealed record ApprovalDecision(bool Approved, string Analyst, string? Reason);

public sealed record SessionMessageRequest(string Message);

public sealed record SessionMessageResponse(string SessionId, string Response);
