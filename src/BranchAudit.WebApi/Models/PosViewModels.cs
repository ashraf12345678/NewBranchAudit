using BranchAudit.Application.Pos.Contracts;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Pos;
using BranchAudit.WebApi.Services;

namespace BranchAudit.WebApi.Models;

// 2026-12-01: POS («نقطة البيع») view models.

/// <summary>The cashier screen (pos-1-main.png …): either the free-shift picker («افتح الشيفت أولًا») or the selling screen.</summary>
public class PosScreenViewModel
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public List<OptionItem> Branches { get; set; } = new();
    public string CashierName { get; set; } = string.Empty;
    public DateOnly BusinessDay { get; set; }

    /// <summary>Null = no open POS shift → the picker.</summary>
    public PosShiftInfo? Shift { get; set; }
    public string? ShiftName { get; set; }
    public string? OpenedAt { get; set; }
    public List<PosShiftChipView> Chips { get; set; } = new();
    public string? Problem { get; set; }

    public PosCatalogData Catalog { get; set; } = new(Array.Empty<PosCatalogCategory>(), Array.Empty<PosCatalogProduct>());
    public IReadOnlyList<PosSalesApp> Apps { get; set; } = Array.Empty<PosSalesApp>();
    public IReadOnlyList<SalesPaymentMethod> Methods { get; set; } = Array.Empty<SalesPaymentMethod>();
    public MoneySettings Money { get; set; } = new("", "", 0m);
    public bool PricesIncludeVat { get; set; }
    public BranchAudit.WebApi.Services.Pos.PosShiftStats Stats { get; set; } = new(0m, 0, 0);
    public bool CanSeeOrders { get; set; }
}

public sealed record PosShiftChipView(SalesShift Shift, string Name, bool IsFree, bool IsMine, string? Taken);

/// <summary>Shift close (pos-5-shift-close.png).</summary>
public class PosCloseViewModel
{
    public int BranchId { get; set; }
    public bool NoShift { get; set; }
    public int ShiftId { get; set; }
    public string ShiftName { get; set; } = string.Empty;
    public DateOnly BusinessDate { get; set; }
    public string CashierName { get; set; } = string.Empty;
    public decimal Gross { get; set; }
    public decimal Tax { get; set; }
    public int Orders { get; set; }
    public decimal AverageOrder { get; set; }
    public decimal ExpectedCash { get; set; }
    public int OpenOrders { get; set; }
    public int VoidedOrders { get; set; }
    public int RefundOrders { get; set; }
    public bool IsReturned { get; set; }
    public string? ReturnNote { get; set; }
    public string? ReturnedByName { get; set; }
    public List<PosCloseRow> Channels { get; set; } = new();
    public List<PosCloseRow> Payments { get; set; } = new();
    public MoneySettings Money { get; set; } = new("", "", 0m);
    public decimal? CountedCash { get; set; }
    public string? Note { get; set; }
    public List<string> ErrorMessages { get; set; } = new();
}

public sealed record PosCloseRow(string Label, decimal Amount, int Orders);

/// <summary>An order as the receipt / the details page / the list show it.</summary>
public class PosOrderView
{
    public int Id { get; set; }
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCity { get; set; }
    public int Number { get; set; }
    public DateOnly BusinessDate { get; set; }
    public string When { get; set; } = string.Empty;
    public string Time { get; set; } = string.Empty;
    public string CashierName { get; set; } = string.Empty;
    public string ShiftName { get; set; } = string.Empty;
    public int ShiftId { get; set; }
    public PosOrderStatus Status { get; set; }
    public bool IsRefund { get; set; }
    public int? RefundOfOrderId { get; set; }
    public int? RefundOfNumber { get; set; }
    public string Channel { get; set; } = string.Empty;
    public bool IsAppOrder { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Vat { get; set; }
    public decimal VatRatePercent { get; set; }
    public decimal Total { get; set; }
    public string? Note { get; set; }
    public string? Reason { get; set; }
    public string? VoidReason { get; set; }
    public string? VoidedBy { get; set; }
    public string? VoidedAt { get; set; }
    public int ReprintCount { get; set; }
    public bool Consumed { get; set; }
    public List<PosOrderLineView> Lines { get; set; } = new();
    public List<PosPaymentView> Payments { get; set; } = new();
    public List<PosOrderBrief> Refunds { get; set; } = new();
    public decimal Change => Payments.Sum(p => p.Change ?? 0m);
}

public sealed record PosOrderLineView(int Id, string Name, string Size, int Quantity, decimal UnitPrice, decimal LineTotal, string? Note, int RefundableQty);
public sealed record PosPaymentView(string Method, decimal Amount, decimal? Tendered, decimal? Change);
public sealed record PosOrderBrief(int Id, int Number, string When, decimal Total, string Reason);

public class PosReceiptViewModel
{
    public PosOrderView Order { get; set; } = new();
    public string CompanyName { get; set; } = string.Empty;
    public string? LogoUrl { get; set; }
    public string? Header { get; set; }
    public string? Footer { get; set; }
    public string? TaxNumber { get; set; }
    public bool IsCopy { get; set; }
    public bool AutoPrint { get; set; }
    public MoneySettings Money { get; set; } = new("", "", 0m);
}

/// <summary>«طلبات الشيفت» / «طلبات نقطة البيع» (no mockup — same tokens / table style as the other list pages).</summary>
public class PosOrdersViewModel
{
    /// <summary>true = the cashier's own current shift only (no ViewPosOrders).</summary>
    public bool CashierMode { get; set; }
    public int? BranchId { get; set; }
    public List<OptionItem> Branches { get; set; } = new();
    public DateOnly Date { get; set; }
    public string? Status { get; set; }
    public int? ShiftId { get; set; }
    public List<OptionItem> Shifts { get; set; } = new();
    public string? Q { get; set; }
    public List<PosOrderView> Orders { get; set; } = new();
    public decimal PaidTotal { get; set; }
    public int PaidCount { get; set; }
    public bool CanVoid { get; set; }
    public bool CanRefund { get; set; }
    public MoneySettings Money { get; set; } = new("", "", 0m);
}

public class PosOrderDetailsViewModel
{
    public PosOrderView Order { get; set; } = new();
    public bool CanVoid { get; set; }
    public string? VoidBlockedReason { get; set; }
    public bool CanRefund { get; set; }
    public string? RefundBlockedReason { get; set; }
    public IReadOnlyList<SalesPaymentMethod> RefundMethods { get; set; } = Array.Empty<SalesPaymentMethod>();
    public bool IsAppOrder { get; set; }
    public bool CanPrint { get; set; }
    public MoneySettings Money { get; set; } = new("", "", 0m);
    public List<string> ErrorMessages { get; set; } = new();
    public string? BackUrl { get; set; }
}

public class PosSettingsViewModel
{
    public string? ReceiptHeader { get; set; }
    public string? ReceiptFooter { get; set; }
    public string? TaxNumber { get; set; }
    public List<PosBranchSwitchRow> Branches { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public sealed record PosBranchSwitchRow(int BranchId, string Name, bool UsesPos);

public class PosSettingsInput
{
    public string? ReceiptHeader { get; set; }
    public string? ReceiptFooter { get; set; }
    public string? TaxNumber { get; set; }
    /// <summary>The branch ids switched ON (every other branch → OFF).</summary>
    public List<int> PosBranchIds { get; set; } = new();
}

/// <summary>The POS top bar (pos-1-main.png): brand, branch (switch when > 1), cashier, shift status, the cashier's OWN live
/// numbers and the connection state.</summary>
public sealed record PosTopBarModel(int BranchId, string BranchName, IReadOnlyList<OptionItem> Branches, string CashierName,
    string? ShiftLabel, decimal Sales, int Orders, string Currency, bool ShowStats, bool Warn = false);
