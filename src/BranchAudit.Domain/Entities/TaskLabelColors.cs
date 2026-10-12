using BranchAudit.Domain.Common;

namespace BranchAudit.Domain.Entities;

/// <summary>The fixed label colours (each maps to a theme token in site.css: .tl-{key}).</summary>
public static class TaskLabelColors
{
    public const string Danger = "danger";
    public const string Accent = "accent";
    public const string Gold = "gold";
    public const string Navy = "navy";
    public const string Success = "success";
    public const string Plum = "plum";

    public static readonly IReadOnlyList<string> All = new[] { Danger, Accent, Gold, Navy, Success, Plum };
}

