namespace BranchAudit.Domain.Pos;

// 2026-12-01: POS («نقطة البيع»). Stored as strings; the zero value is the default (rule 5); new values ONLY at the end.

/// <summary>
/// Open = saved but not paid (a held order «معلّق»; only the same cashier on the same shift resumes it) → Paid (Σ payments
/// = Total) → Voided (same open shift, VoidPosOrders + reason). Open → Cancelled (the held order is dropped; keeps its number).
/// Transitions only through Application/Pos/PosOrderRules.
/// </summary>
public enum PosOrderStatus
{
    Open = 0,
    Paid = 1,
    Voided = 2,
    Cancelled = 3
}
