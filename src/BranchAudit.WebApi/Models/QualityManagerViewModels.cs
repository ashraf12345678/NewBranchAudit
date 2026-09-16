// Superseded by resource-oriented view models as part of the role-controller -> resource-
// controller refactor (2026-09-15) — see CLAUDE.md, "Resource-oriented controllers" section.
// Its types now live, split by resource, across:
//   - Models/DashboardViewModels.cs   (DashboardViewModel, AdminViewModel, BranchRow)
//   - Models/BranchesViewModels.cs    (BranchesViewModel)
//   - Models/SupervisorsViewModels.cs (SupervisorsViewModel, SupervisorRow, SupervisorBranchesViewModel, BranchAssignmentRow)
//   - Models/QuestionsViewModels.cs   (QuestionsViewModel, CategoryViewModel, QuestionRowViewModel)
//   - Models/VisitsViewModels.cs      (VisitDetailsViewModel — was QualityManagerAuditReportViewModel; AuditAnswerDetailRow, CategoryScoreRow)
//   - Models/TicketsViewModels.cs     (BranchTicketsViewModel)
//
// This file is intentionally left with no types (emptied, not deleted) — the session that
// made this change had no shell access on the dev machine, only file read/write, so it could
// not delete the file outright. Please delete
// src/BranchAudit.WebApi/Models/QualityManagerViewModels.cs from the repo.

namespace BranchAudit.WebApi.Models;
