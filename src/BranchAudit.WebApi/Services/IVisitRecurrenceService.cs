namespace BranchAudit.WebApi.Services;

public interface IVisitRecurrenceService
{
    /// <summary>Extends any recurring Visit group whose furthest-out generated occurrence is
    /// within 30 days by another ~3 months. See VisitRecurrenceService's own doc comment for why
    /// this is a lazy on-read check rather than a background job.</summary>
    Task TopUpRecurringVisitsAsync();
}
