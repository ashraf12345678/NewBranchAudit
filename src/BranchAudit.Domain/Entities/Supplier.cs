using BranchAudit.Domain.Common;
using BranchAudit.Domain.Enums;

namespace BranchAudit.Domain.Entities;

/// <summary>
/// 2026-10-06 (maintenance phase 1): «الموردون والفنيون» — an outside vendor or the company's own
/// (internal) technician. Quotations name a supplier; a work order's executor is a supplier.
/// IsVatRegistered = false → VAT on its quotations is 0. Soft delete via IsActive (old quotations
/// must still resolve their supplier).
/// </summary>
public class Supplier : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public SupplierKind Kind { get; set; } = SupplierKind.External;
    public string? Phone { get; set; }
    public bool IsVatRegistered { get; set; } = true;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
}
