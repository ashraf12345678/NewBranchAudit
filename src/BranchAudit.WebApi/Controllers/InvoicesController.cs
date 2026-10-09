using BranchAudit.Application.Common.Interfaces;
using BranchAudit.WebApi.Localization;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Controllers;

/// <summary>
/// Resource: Invoices — read-only. New 2026-09-19 alongside Ticket.RequiredInvoice/Invoice: a
/// ticket can collect zero or more invoices when resolved (see TicketsController.Resolve). This
/// is deliberately just a flat admin-visible list for now, not a dashboard with real statistics
/// — the request was explicit about not over-engineering this until real data exists to design
/// against. Reuses Policies.ViewDashboard (same admin-hub audience as Branches/Employees/
/// Supervisors/Questions/Departments) rather than adding a new policy for one read-only screen.
/// </summary>
[Authorize(Policy = Policies.ViewDashboard)]
public class InvoicesController : Controller
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public InvoicesController(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var invoices = await _context.Invoices
            .Include(i => i.Ticket).ThenInclude(t => t.Branch)
            .Include(i => i.Ticket).ThenInclude(t => t.TicketType)
            .OrderByDescending(i => i.CreatedAt)
            .ToListAsync();

        // أسماء كل اللي رفعوا فواتير، بضربة واحدة بدل استعلام لكل صف
        var createdByIds = invoices.Select(i => i.CreatedById).Distinct().ToList();
        var nameById = new Dictionary<string, string>();
        foreach (var id in createdByIds)
        {
            var user = await _userManager.FindByIdAsync(id);
            if (user is not null)
                nameById[id] = user.FullName;
        }

        var vm = new InvoicesViewModel
        {
            Invoices = invoices.Select(i => new InvoiceRow
            {
                Id = i.Id,
                TicketId = i.TicketId,
                TicketTypeName = UiLanguage.Pick(i.Ticket.TicketType.Name, i.Ticket.TicketType.NameEn),
                BranchName = UiLanguage.Pick(i.Ticket.Branch.Name, i.Ticket.Branch.NameEn),
                Amount = i.Amount,
                ImageUrl = i.ImageUrl,
                CreatedByName = nameById.TryGetValue(i.CreatedById, out var name) ? name : UiText.T("غير معروف"),
                CreatedAt = i.CreatedAt
            }).ToList(),
            TotalAmount = invoices.Sum(i => i.Amount)
        };

        return View(vm);
    }
}
