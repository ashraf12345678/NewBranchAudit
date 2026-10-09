namespace BranchAudit.WebApi.Models;

// ---- Resource: TicketTypes (TicketTypesController, 2026-10-02) — list/add/rename/deactivate. ----

public class TicketTypesIndexViewModel
{
    public List<TicketTypeRow> Types { get; set; } = new();
    public List<string> ErrorMessages { get; set; } = new();
}

public class TicketTypeRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? NameEn { get; set; }
    public bool IsActive { get; set; }

    /// <summary>2026-10-08: «نوع صيانة» (TicketType.IsMaintenance) — routed to the maintenance department.</summary>
    public bool IsMaintenance { get; set; }

    /// <summary>Tickets of this type (any status).</summary>
    public int TicketsCount { get; set; }

    /// <summary>Active questions that use it as DefaultTicketTypeId.</summary>
    public int QuestionsCount { get; set; }
}
