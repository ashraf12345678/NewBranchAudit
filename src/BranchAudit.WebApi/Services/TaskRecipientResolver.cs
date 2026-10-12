using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Services;

public sealed record TaskRecipient(ApplicationUser User, Branch? Branch);

public sealed class TaskRecipientResult
{
    public List<TaskRecipient> Recipients { get; } = new();
    public List<string> Errors { get; } = new();

    /// <summary>AllBranches: active branches without a branch manager (nothing sent to them).</summary>
    public int SkippedBranches { get; set; }
}

/// <summary>
/// 2026-10-12 (Trello board): who a task may be sent to — ONE copy of the rules, used by Tasks/Create (the full
/// form) and Tasks/QuickCreate («عيّن لـ» on the board). Moved unchanged out of TasksController.Create (2026-09-26):
///   Person / Team: the sender's own managed department only (same-department rule).
///   AllBranches / Branch: the manager of each branch — any department manager may do this (decided 2026-09-26).
/// Only department managers (ManagedDepartmentId) send tasks to others; everyone may create personal tasks.
/// Recipients are always resolved from the database, never trusted from the form.
/// </summary>
public interface ITaskRecipientResolver
{
    /// <summary><paramref name="target"/> null = a value MVC couldn't bind (forged) → "لازم تختار المهمة لمين".
    /// 2026-10-12: Person takes one OR SEVERAL people (one copy each, same batch) — every id must be an active member of the
    /// sender's department, or the whole request is refused.</summary>
    Task<TaskRecipientResult> ResolveAsync(ApplicationUser sender, WorkTaskTarget? target, IReadOnlyCollection<string>? assigneeIds, int? branchId);

    /// <summary>People the sender can pick in «عيّن لـ» / «تغيير المسؤول»: themselves first, then (department
    /// managers only) the active members of their department.</summary>
    Task<List<AssigneeOption>> AssignableAsync(ApplicationUser sender);

    /// <summary>Active members of the department, excluding the manager — the recipients of a "whole team" task.</summary>
    IQueryable<ApplicationUser> TeamMembersQuery(int departmentId, string managerId);

    /// <summary>Active branch manager per branch (holders of ViewBranchHome with ManagedBranchId).</summary>
    Task<Dictionary<int, ApplicationUser>> BranchManagersAsync();
}

public class TaskRecipientResolver : ITaskRecipientResolver
{
    private readonly IApplicationDbContext _context;
    private readonly UserManager<ApplicationUser> _userManager;

    public TaskRecipientResolver(IApplicationDbContext context, UserManager<ApplicationUser> userManager)
    {
        _context = context;
        _userManager = userManager;
    }

    public async Task<TaskRecipientResult> ResolveAsync(ApplicationUser sender, WorkTaskTarget? target, IReadOnlyCollection<string>? assigneeIds, int? branchId)
    {
        var result = new TaskRecipientResult();
        if (sender.ManagedDepartmentId is not int departmentId)
        {
            result.Errors.Add(UiText.T("بس مدير القسم يقدر يبعت مهام لغيره."));
            return result;
        }

        switch (target)
        {
            case WorkTaskTarget.Person:
                var ids = (assigneeIds ?? Array.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
                if (ids.Count == 0)
                    result.Errors.Add(UiText.T("لازم تختار الموظف المسؤول عن المهمة."));
                else
                {
                    var assignees = await _userManager.Users
                        .Where(u => ids.Contains(u.Id) && (u.Id == sender.Id || (u.IsActive && u.DepartmentId == departmentId)))
                        .ToListAsync();
                    if (assignees.Count != ids.Count)
                        result.Errors.Add(UiText.T("الموظف المحدد غير موجود في قسمك."));
                    else
                        result.Recipients.AddRange(ids.Select(id => new TaskRecipient(assignees.First(a => a.Id == id), null)));
                }
                break;

            case WorkTaskTarget.Team:
                var members = await TeamMembersQuery(departmentId, sender.Id).ToListAsync();
                if (members.Count == 0)
                    result.Errors.Add(UiText.T("مفيش موظفين نشطين في قسمك تتبعتلهم المهمة."));
                result.Recipients.AddRange(members.Select(m => new TaskRecipient(m, null)));
                break;

            case WorkTaskTarget.AllBranches:
                var branches = await _context.Branches.Where(b => b.IsActive).OrderBy(b => b.Name).ToListAsync();
                var managerByBranch = await BranchManagersAsync();
                foreach (var b in branches)
                {
                    if (managerByBranch.TryGetValue(b.Id, out var bm)) result.Recipients.Add(new TaskRecipient(bm, b));
                    else result.SkippedBranches++;
                }
                if (result.Recipients.Count == 0)
                    result.Errors.Add(UiText.T("مفيش ولا فرع نشط له مدير فرع تتبعتله المهمة."));
                break;

            case WorkTaskTarget.Branch:
                var branch = branchId is null ? null
                    : await _context.Branches.FirstOrDefaultAsync(b => b.Id == branchId && b.IsActive);
                if (branch is null)
                    result.Errors.Add(UiText.T("لازم تختار فرع صحيح."));
                else if (!(await BranchManagersAsync()).TryGetValue(branch.Id, out var branchManager))
                    result.Errors.Add(UiText.T("فرع {0} مالوش مدير فرع حاليًا — مينفعش تتبعتله مهمة.", UiLanguage.Pick(branch.Name, branch.NameEn)));
                else
                    result.Recipients.Add(new TaskRecipient(branchManager, branch));
                break;

            default:
                result.Errors.Add(UiText.T("لازم تختار المهمة لمين."));
                break;
        }
        return result;
    }

    public async Task<List<AssigneeOption>> AssignableAsync(ApplicationUser sender)
    {
        var options = new List<AssigneeOption> { new() { Id = sender.Id, FullName = sender.FullName } };
        if (sender.ManagedDepartmentId is int departmentId)
        {
            options.AddRange(await _userManager.Users
                .Where(u => u.IsActive && u.DepartmentId == departmentId && u.Id != sender.Id)
                .OrderBy(u => u.FullName)
                .Select(u => new AssigneeOption { Id = u.Id, FullName = u.FullName })
                .ToListAsync());
        }
        return options;
    }

    public IQueryable<ApplicationUser> TeamMembersQuery(int departmentId, string managerId) =>
        _userManager.Users.Where(u => u.IsActive && u.DepartmentId == departmentId && u.Id != managerId);

    public async Task<Dictionary<int, ApplicationUser>> BranchManagersAsync()
    {
        var branchManagers = await PermissionHolders.UsersAsync(_context, _userManager, Policies.ViewBranchHome);
        return branchManagers
            .Where(u => u.IsActive && u.ManagedBranchId.HasValue)
            .GroupBy(u => u.ManagedBranchId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
    }
}
