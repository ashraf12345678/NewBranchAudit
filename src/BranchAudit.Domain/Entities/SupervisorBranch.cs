namespace BranchAudit.Domain.Entities;

/// <summary>
/// Links a Supervisor (Identity user) to the branches they are responsible for visiting.
/// SupervisorId references the ASP.NET Identity user Id (string), kept as a plain
/// foreign key here so the Domain layer has no dependency on Identity.
/// </summary>
public class SupervisorBranch
{
    public int Id { get; set; }

    public string SupervisorId { get; set; } = string.Empty;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
}
