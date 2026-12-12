using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Application.Inventory;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BranchAudit.WebApi.Services;

public interface IStockRequestViewBuilder
{
    /// <summary>Loads an order with lines + attachments (no tracking), or null.</summary>
    Task<StockRequest?> LoadAsync(int id, CancellationToken ct);

    /// <summary>The read model of one order (timeline, lines with the warehouse quantity on hand, files, receipt summary).</summary>
    Task<StockRequestDetailsViewModel> BuildAsync(StockRequest request, StockRequestAccess access, IUrlHelper url, CancellationToken ct);
}

/// <summary>2026-11-22: Inventory — the one read model of a branch order, shared by «تفاصيل الطلب», «استلام الطلب» and the
/// side panel of «طلبات الفروع».</summary>
public class StockRequestViewBuilder : IStockRequestViewBuilder
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _users;
    private readonly InventoryOptions _options;

    public StockRequestViewBuilder(IApplicationDbContext context, UserManager<ApplicationUser> users, IOptions<InventoryOptions> options)
    {
        _context = context;
        _users = users;
        _options = options.Value;
    }

    public Task<StockRequest?> LoadAsync(int id, CancellationToken ct) =>
        _context.StockRequests.AsNoTracking()
            .Include(r => r.Branch)
            .Include(r => r.Lines).ThenInclude(l => l.Item)
            .Include(r => r.Attachments)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<StockRequestDetailsViewModel> BuildAsync(StockRequest r, StockRequestAccess access, IUrlHelper url, CancellationToken ct)
    {
        var userIds = new[] { r.CreatedBy, r.SubmittedBy, r.ApprovedBy, r.ShippedBy, r.ReceivedBy, r.RejectedBy, r.CancelledBy }
            .Concat(r.Attachments.Select(a => a.UploadedByUserId)).Where(u => u != null).Distinct().ToList();
        var names = await _users.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.FullName) ? u.Email ?? "" : u.FullName, ct);
        string? Who(string? id) => id is null ? null : names.GetValueOrDefault(id);

        var available = await StockRequestQueries.BalancesAsync(_context, r.FromLocationId, r.Lines.Select(l => l.ItemId), ct);
        var lines = r.Lines.OrderBy(l => l.Item.SortOrder).ThenBy(l => l.Id).Select(l => new RequestLineView
        {
            LineId = l.Id, ItemId = l.ItemId, Name = InventoryText.ItemName(l.Item), UomText = l.Item.UomText,
            Requested = l.Requested, Approved = l.Approved, Sent = l.Sent, Received = l.Received, Note = l.Note, IsDamaged = l.IsDamaged,
            Available = available.GetValueOrDefault(l.ItemId)
        }).ToList();

        var vm = new StockRequestDetailsViewModel
        {
            Id = r.Id, Number = r.Number, BranchName = UiLanguage.Pick(r.Branch.Name, r.Branch.NameEn), Kind = r.Kind, Priority = r.Priority,
            Status = r.Status, NeededBy = r.NeededBy, Notes = r.Notes, ReceiptNote = r.ReceiptNote, RejectReason = r.RejectReason,
            AfterExtraCutoff = IsLateExtra(r),
            Lines = lines, Access = access,
            Timeline = Timeline(r, Who),
            Attachments = r.Attachments.Where(a => a.IsActive).OrderBy(a => a.Id).Select(a => new AttachmentView(a.Id, a.FileName,
                url.Action("Attachment", "StockRequests", new { id = a.Id }) ?? "", a.IsImage, a.Purpose,
                InventoryText.When(a.CreatedAt) + " · " + (Who(a.UploadedByUserId) ?? ""))).ToList()
        };

        // receipt summary (pre-filled with what was sent while not yet received)
        foreach (var l in lines)
        {
            var sent = l.Sent ?? 0m;
            var received = l.Received ?? sent;
            if (StockRequestRules.HasDifference(sent, received, l.IsDamaged)) vm.DifferenceLines++;
            else vm.MatchingLines++;
        }
        vm.PendingLines = lines.Where(l => l.Pending > 0 && r.Status is not (StockRequestStatus.Draft or StockRequestStatus.Submitted
            or StockRequestStatus.Rejected or StockRequestStatus.Cancelled)).ToList();
        return vm;
    }

    /// <summary>An Extra order sent after the configured cutoff (warning only).</summary>
    public bool IsLateExtra(StockRequest r) => r.Kind == StockRequestKind.Extra && r.SubmittedAt is DateTime at
        && _options.IsAfterExtraCutoff(BranchAudit.Domain.Common.AppClock.ToBusinessTime(at));

    private static List<TimelineStep> Timeline(StockRequest r, Func<string?, string?> who)
    {
        // state: done / current / todo / bad
        var steps = new List<TimelineStep>();
        string State(DateTime? at, bool isCurrent) => at is not null ? "done" : isCurrent ? "current" : "todo";

        if (r.Status == StockRequestStatus.Draft)
            steps.Add(new TimelineStep(UiText.T("مسودة"), InventoryText.When(r.CreatedAt), who(r.CreatedBy), "current"));
        else
            steps.Add(new TimelineStep(UiText.T("أرسل الطلب"), InventoryText.When(r.SubmittedAt), who(r.SubmittedBy), "done"));

        if (r.Status == StockRequestStatus.Cancelled)
        {
            steps.Add(new TimelineStep(UiText.T("ملغي"), InventoryText.When(r.CancelledAt), who(r.CancelledBy), "bad"));
            return steps;
        }
        if (r.Status == StockRequestStatus.Rejected)
        {
            if (r.ApprovedAt is not null)
                steps.Add(new TimelineStep(UiText.T("اعتمده المخزن"), InventoryText.When(r.ApprovedAt), who(r.ApprovedBy), "done"));
            steps.Add(new TimelineStep(UiText.T("مرفوض"), InventoryText.When(r.RejectedAt), who(r.RejectedBy), "bad"));
            return steps;
        }

        steps.Add(new TimelineStep(UiText.T("اعتمده المخزن"), r.ApprovedAt is null ? null : InventoryText.When(r.ApprovedAt), who(r.ApprovedBy),
            State(r.ApprovedAt, r.Status == StockRequestStatus.Submitted)));
        steps.Add(new TimelineStep(UiText.T("تم الشحن"), r.ShippedAt is null ? null : InventoryText.When(r.ShippedAt), who(r.ShippedBy),
            State(r.ShippedAt, r.Status == StockRequestStatus.Approved)));
        var receivedLabel = r.Status == StockRequestStatus.ReceivedWithDifferences ? UiText.T("استلام بفروقات")
            : r.ReceivedAt is null ? UiText.T("بانتظار تأكيد الفرع") : UiText.T("استلام الفرع");
        steps.Add(new TimelineStep(receivedLabel, r.ReceivedAt is null ? null : InventoryText.When(r.ReceivedAt), who(r.ReceivedBy),
            r.Status == StockRequestStatus.ReceivedWithDifferences ? "bad" : State(r.ReceivedAt, r.Status == StockRequestStatus.Shipped)));
        return steps;
    }
}
