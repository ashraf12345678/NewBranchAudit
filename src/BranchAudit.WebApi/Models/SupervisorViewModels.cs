// Superseded by resource-oriented view models as part of the role-controller -> resource-
// controller refactor (2026-09-15) — see CLAUDE.md, "Resource-oriented controllers" section.
// Its types now live in Models/VisitsViewModels.cs, used by the new VisitsController
// (SelectBranchViewModel, CreateAuditViewModel, AnswerInputModel, QuestionViewModel,
// HistoryViewModel, VisitRow, AuditReportViewModel, CategoryScoreRow).
//
// This file is intentionally left with no types (emptied, not deleted) — the session that
// made this change had no shell access on the dev machine, only file read/write, so it could
// not delete the file outright. Please delete
// src/BranchAudit.WebApi/Models/SupervisorViewModels.cs from the repo.

namespace BranchAudit.WebApi.Models;
