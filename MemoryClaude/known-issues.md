# BranchAudit — Known issues and things to double check

> Moved verbatim from the root CLAUDE.md on 2026-09-26 (original: MemoryClaude/CLAUDE.backup.md). Sections keep their original order and dates; later dated sections in other MemoryClaude files may supersede them — see the index in CLAUDE.md.

## Known issue: local dev DB schema does not match the current EF model

Discovered 2026-09-14 while testing `/Supervisor/CreateAudit`: `SqlNullValueException` reading `AuditQuestion.Weight` (a column that exists but had `NULL` in at least one row), then separately `SqlException: Invalid column name 'UploadedAt'` on `AuditAnswerAttachments` (a column EF's model declares — `AuditAnswerAttachment.UploadedAt` — that the physical table doesn't have at all). Both point at the same root cause already flagged elsewhere in this doc: **no `Migrations` folder exists, so the dev database was created/altered by some means other than a clean EF migration from the current model, and has drifted from it.** Treat any "Invalid column name" or unexpected `SqlNullValueException` as this same class of bug, not a new code bug, until the schema has been regenerated from a real `Add-Migration`/`Update-Database` pass (see the entries above and in "Things to double check" for detail). Expect more of these to surface as untested areas of the app get exercised.

## Things to double check before relying on this doc

- **Build not yet verified** — see "WebApi layer notes", "Resource-oriented controllers" and "Admin: Employees + branch-manager assignment" above. Run `dotnet build` after confirming the `Pages` folder and the nine paths listed in "Resource-oriented controllers" are gone; fix anything that doesn't compile before trusting any of these passes are complete.
- No `Migrations` folder was found — confirm whether migrations exist elsewhere or still need to be generated.
- No test projects exist anywhere in the solution as of this review.
- The dashboard/report views (`Dashboard/Index`, `Visits/Report`, etc.) carry over the original Razor Pages markup essentially unchanged (just re-pointed at controllers/actions across two refactors now) — worth a visual smoke-test after the build is confirmed working.
- `QuestionsController`/`TemplatesController` still build templates/categories/questions through separate simple actions rather than dedicated MediatR commands — inconsistent with the CQRS pattern used for audit submission; flag if this should be refactored to match. `SupervisorsController`/`EmployeesController`/`BranchesController` follow the same simple-action style for consistency, not the MediatR pattern.
- The Supervisors admin screen still has no server-side check preventing a QualityManager from unassigning every branch from a supervisor who has open audits/history there — that's allowed by design (assignment only gates *starting new* visits, via `VisitsController.SelectBranch`/`SubmitAuditCommandHandler`), but flag if product wants a warning before removing a branch with in-progress work.
- The `Policies` in `Authorization/Policies.cs` are all currently 1:1 or simple unions of roles (e.g. `ViewTickets` = BranchManager OR QualityManager) — there's no per-user/per-resource permission override anywhere. If a future request needs finer-grained authorization (e.g. "this specific BranchManager may also view another branch"), that's a bigger change than adding a policy; flag it rather than trying to force it into the current role-based policy scheme.
- There is no server-side check preventing a QualityManager from deactivating their own only-remaining QualityManager account via `EmployeesController.ToggleActive`, or from creating a second `Supervisor`/`BranchManager` account with an email that's already a `Supervisor`/`BranchManager` elsewhere in a different role (Identity's own duplicate-email check on `CreateAsync` still applies — you can't reuse an email at all — but nothing stops one physical person needing two logins if they end up needing two roles). Neither was in scope for this pass; flag if it comes up.

## 2026-10-09 — Every visit submit returned 500: `AddTicketTypeMaintenanceFlag` was skipped on the local DB

**Symptom:** every audit submit showed «حصل خطأ في السيرفر (500)».

**Cause (checked against `localhost\SQLEXPRESS` / `BranchAuditDb`):** `TicketTypes.IsMaintenance` didn't exist. The migrations before and after it were applied (`AddDepartmentSystemFlags`, `AddAuditRevisitSwitch`, `AddAuditAnswerCountDeduction`), but `20261008154839_AddTicketTypeMaintenanceFlag` never was. `SubmitAuditCommandHandler` reads `TicketTypes.IsMaintenance` on every submit (maintenance routing), so every submit failed.

**Fix applied:** ran `sql/AddTicketTypeMaintenanceFlag.sql` (column + filtered unique index + history row). **Run these scripts with `sqlcmd -I`.** Without `-I`, QUOTED_IDENTIFIER is off and the filtered `CREATE UNIQUE INDEX` fails with Msg 1934; the transaction rolls back cleanly.

**Also found:**
- `Program.cs` does **not** migrate at startup. Its "Migration + Seed" block is empty, so every `sql/*.sql` must be run by hand, in order.
- The local DB has the `AssessmentsV2QuestionParts` schema but no history row for `20261002205636_AssessmentsV2QuestionParts`. That's harmless at runtime and was left as is. The DB also has history rows for three old drafts (`AddScheduledVisits`, `AddCountQuestionType` 20260918233454, `AddAssessments` 20261002182802), which are already documented.

**How to check for drift:** diff `ls src/BranchAudit.Infrastructure/Migrations/*.cs` (excluding Designer and the snapshot) against `SELECT MigrationId FROM __EFMigrationsHistory`.
