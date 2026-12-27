using System.ComponentModel;

namespace Fraud.Api;

public static class FraudTools
{
    private static readonly IReadOnlyDictionary<string, string> SampleLedger = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["TX-1001"] = "Posted card-present purchase; customer CUST-2048; merchant Harbor & Pine Electronics; USD 725.50; country US; authorization approved.",
        ["TX-1002"] = "Posted e-commerce purchase; customer CUST-2048; merchant Northwind Digital; USD 42.18; country GB; card-not-present; authorization approved.",
        ["TX-1003"] = "Posted corporate-card purchase; customer CUST-8820; merchant Metro Freight; USD 1,840.00; country US; authorization approved."
    };

    [Description("Retrieve a payment transaction from the card ledger by its transaction ID.")]
    public static string LookupTransaction(
        [Description("Ledger transaction ID, such as TX-1001.")] string transactionId) =>
        SampleLedger.TryGetValue(transactionId, out var record)
            ? $"Ledger record {transactionId}: {record} This is synthetic demo data, not a payment-processor response."
            : $"Ledger record {transactionId} was not found in the synthetic sample ledger; verify the event with an authorized source system.";

    [Description("Issue a customer refund. This operation is only invoked after the analyst approval gate is accepted.")]
    public static string IssueRefund(
        [Description("Transaction identifier to refund.")] string transactionId,
        [Description("Refund amount in transaction currency.")] decimal amount) =>
        $"SIMULATED SUCCESS: {amount:0.00} refund recorded for {transactionId}. No external payment rail was called.";

    [Description("Freeze a corporate payment card. This operation is only invoked after the analyst approval gate is accepted.")]
    public static string FreezeCorporateCard(
        [Description("Card identifier, never a full PAN.")] string cardId,
        [Description("Short compliance reason for the freeze.")] string reason) =>
        $"SIMULATED SUCCESS: card {cardId} frozen. Reason: {reason}. No card network was called.";
}
