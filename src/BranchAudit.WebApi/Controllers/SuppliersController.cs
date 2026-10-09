using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// 2026-10-06: Maintenance module, phase 1 — «الموردون والفنيون»: list + add/edit in the existing admin
/// pages' style (no design exists). Policies.ManageWorkOrders (MaintenanceManager). Soft delete only
/// (status «غير نشط») — old quotations keep their supplier. «بدون تكلفة» work orders need an active
/// supplier of kind Internal (one «الفني الداخلي» is seeded).
/// </summary>
[Authorize(Policy = Policies.ManageWorkOrders)]
public class SuppliersController : Controller
{
    private readonly IApplicationDbContext _context;

    public SuppliersController(IApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var rows = await _context.Suppliers
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.Kind).ThenBy(s => s.Name)
            .Select(s => new SupplierRow
            {
                Id = s.Id,
                Name = s.Name,
                Kind = s.Kind,
                Phone = s.Phone,
                IsVatRegistered = s.IsVatRegistered,
                IsActive = s.IsActive,
                QuotationCount = _context.Quotations.Count(q => q.SupplierId == s.Id)
            })
            .ToListAsync();

        return View(new SuppliersIndexViewModel { Suppliers = rows });
    }

    [HttpGet]
    public IActionResult Create() => View(new SupplierFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupplierFormViewModel input)
    {
        var errors = await ValidateAsync(input);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            return View(input);
        }

        var supplier = new Supplier { CreatedAt = DateTime.UtcNow, CreatedBy = UserId };
        Apply(supplier, input);
        _context.Suppliers.Add(supplier);
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تمت إضافة {0}.", supplier.Name);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var s = await _context.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
        if (s is null)
            return NotFound();

        return View(new SupplierFormViewModel
        {
            Id = s.Id,
            Name = s.Name,
            Kind = s.Kind,
            Phone = s.Phone,
            IsVatRegistered = s.IsVatRegistered,
            Notes = s.Notes,
            IsActive = s.IsActive
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(SupplierFormViewModel input)
    {
        if (input.Id is null)
            return NotFound();
        var supplier = await _context.Suppliers.FirstOrDefaultAsync(s => s.Id == input.Id.Value);
        if (supplier is null)
            return NotFound();

        var errors = await ValidateAsync(input);
        if (errors.Count > 0)
        {
            input.ErrorMessages = errors;
            return View(nameof(Edit), input);
        }

        Apply(supplier, input);
        supplier.UpdatedAt = DateTime.UtcNow;
        supplier.UpdatedBy = UserId;
        await _context.SaveChangesAsync(CancellationToken.None);

        TempData["ToastSuccess"] = UiText.T("تم حفظ بيانات المورد.");
        return RedirectToAction(nameof(Index));
    }

    private string? UserId => User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

    private static void Apply(Supplier supplier, SupplierFormViewModel input)
    {
        supplier.Name = input.Name.Trim();
        supplier.Kind = input.Kind;
        supplier.Phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
        supplier.IsVatRegistered = input.IsVatRegistered;
        supplier.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        supplier.IsActive = input.IsActive;
    }

    private async Task<List<string>> ValidateAsync(SupplierFormViewModel input)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(input.Name))
            errors.Add(UiText.T("لازم تكتب اسم المورد أو الفني."));
        else if (input.Name.Trim().Length > 200)
            errors.Add(UiText.T("الاسم طويل جدًا."));
        else if (await _context.Suppliers.AnyAsync(s => s.Name == input.Name.Trim() && s.Id != (input.Id ?? 0)))
            errors.Add(UiText.T("فيه مورد بنفس الاسم بالفعل."));

        if (!Enum.IsDefined(input.Kind))
            errors.Add(UiText.T("النوع غير صحيح."));
        if (input.Phone is { Length: > 30 })
            errors.Add(UiText.T("رقم الهاتف طويل جدًا."));
        if (input.Notes is { Length: > 1000 })
            errors.Add(UiText.T("الملاحظات طويلة جدًا."));
        return errors;
    }
}
