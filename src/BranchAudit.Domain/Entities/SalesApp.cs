using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-21: a delivery app («تطبيق توصيل») managed on «إعدادات المبيعات». Never hard-deleted (IsActive = false);
/// old entries keep resolving their app. Color = a key of the fixed palette (SalesText.AppColors → the
/// --rgb-app-* tokens in site.css), never a raw hex. The commission rate lives in SalesAppCommissionRate (history).
/// </summary>
public class SalesApp : BaseEntity
{
    public string NameAr { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public string Color { get; set; } = "orange";
    public SalesSettlementCycle SettlementCycle { get; set; } = SalesSettlementCycle.Weekly;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }

    public ICollection<SalesAppCommissionRate> Rates { get; set; } = new List<SalesAppCommissionRate>();
}

/// <summary>
/// 2026-10-21: an app's commission rate (percent) from EffectiveFrom onwards — the rate for a day = the row with the
/// latest EffectiveFrom ≤ that day (SalesCommission.RateOn). Unique (SalesAppId, EffectiveFrom).
/// </summary>
public class SalesAppCommissionRate : BaseEntity
{
    public int SalesAppId { get; set; }
    public SalesApp App { get; set; } = null!;
    public decimal Rate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
}

/// <summary>2026-10-21: whether a fixed payment method is offered on the entry form (ViaApp is always on).</summary>
public class SalesPaymentMethodSetting
{
    public int Id { get; set; }
    public SalesPaymentMethod Method { get; set; } = SalesPaymentMethod.Cash;
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// 2026-10-21: invoice proof of a shift (image / PDF; 2026-10-24: per shift) — stored privately (IFileStorageService.SavePrivateAsync,
/// folder "sales"), served only by SalesEntryController.Attachment after an access check. Soft delete (IsActive),
/// allowed while the shift is open.
/// </summary>
public class SalesAttachment : BaseEntity
{
    public int SalesShiftEntryId { get; set; }
    public SalesShiftEntry ShiftEntry { get; set; } = null!;
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string UploadedByUserId { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public bool IsImage => ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
}
