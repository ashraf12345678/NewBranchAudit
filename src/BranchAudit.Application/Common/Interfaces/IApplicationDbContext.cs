using BranchAudit.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.Application.Common.Interfaces;

/// <summary>
/// Abstraction over the EF Core DbContext so the Application layer depends
/// only on this interface, not on Infrastructure. Implemented by
/// ApplicationDbContext in the Infrastructure project.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<Branch> Branches { get; }
    DbSet<SupervisorBranch> SupervisorBranches { get; }

    DbSet<AuditTemplate> AuditTemplates { get; }
    DbSet<AuditCategory> AuditCategories { get; }
    DbSet<AuditQuestion> AuditQuestions { get; }

    DbSet<Audit> Audits { get; }
    DbSet<AuditAnswer> AuditAnswers { get; }
    DbSet<AuditAnswerAttachment> AuditAnswerAttachments { get; }
    DbSet<AuditCategoryScore> AuditCategoryScores { get; }

    DbSet<TicketType> TicketTypes { get; }
    DbSet<Ticket> Tickets { get; }
    DbSet<TicketStatusLog> TicketStatusLogs { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
