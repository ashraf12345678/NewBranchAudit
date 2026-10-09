using BranchAudit.Application;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.Infrastructure.Persistence;
using BranchAudit.WebApi;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Hubs;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Persistence;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.WebEncoders;
using System.Text.Encodings.Web;
using System.Text.Unicode;

var builder = WebApplication.CreateBuilder(args);

// QuestPDF (audit report PDF + assessment report PDF) — set once at startup (2026-10-03; was in
// AuditPdfService's static constructor). The free Community license applies only to organisations under
// USD 1M annual gross revenue (not public-sector / publicly traded) — self-certified, see
// https://www.questpdf.com/pricing; otherwise a paid license is required.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// ---------- Services ----------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// MVC (Controllers + Views) + Identity عن طريق Cookie Authentication (مؤقتًا لحد ما نعمل مشروع Angular منفصل)
// 2026-09-27: localization (Arabic default + English) — UI strings via IStringLocalizer<SharedResource>
// (Resources/SharedResource.en.resx), language from a cookie. See Localization/UiLanguage.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
// Razor's default encoder only passes Basic Latin through, so every @-rendered Arabic string came
// out as &#x...; entities (correct on screen, but ~6x the bytes). Allow all Unicode ranges —
// HTML-special characters (<, >, &, quotes) are still encoded.
builder.Services.Configure<WebEncoderOptions>(options =>
    options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
builder.Services.AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(SharedResource)));

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});

// 2026-10-06: persist the Data Protection key ring. Without this, on the shared IIS host (no user
// profile) the keys lived in memory only, so every app-pool recycle / idle shutdown made every auth
// cookie and antiforgery token unreadable — a supervisor filling a visit for 30 minutes was sent to
// Login on submit and lost the whole report. Keys go to App_Data (outside wwwroot, never served;
// IIS also hides App_Data). Override the folder with DataProtection:KeysPath. The fixed application
// name keeps the keys valid if the site folder is moved.
var dataProtectionKeysPath = builder.Configuration["DataProtection:KeysPath"];
if (string.IsNullOrWhiteSpace(dataProtectionKeysPath))
    dataProtectionKeysPath = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtection-Keys");
builder.Services.AddDataProtection()
    .SetApplicationName("BranchAudit")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));

// Data Scope: IBranchAccessService (see Services/IBranchAccessService.cs) — needs
// IHttpContextAccessor, registered defensively here (idempotent; AddInfrastructure may or may
// not already register it for CurrentUserService).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IBranchAccessService, BranchAccessService>();
// 2026-09-22: audit report PDF — back to an in-process renderer (QuestPDF) after the headless-
// Chromium attempt (2026-09-21) couldn't start on the shared host. See AuditPdfService's doc
// comment for the full history/reasoning.
builder.Services.AddSingleton<AuditPdfFonts>();
// 2026-09-22, later the same day: resized/cached evidence-photo thumbnails — see
// ReportImageService's own doc comment (fixes a slow live report page + a PDF export that failed
// only after deploy, both traced to embedding/transferring full camera-resolution photos).
builder.Services.AddScoped<IReportImageService, ReportImageService>();
builder.Services.AddScoped<ICompanyLogoService, CompanyLogoService>();
// 2026-10-03: «Company» appsettings section — fallbacks for the printable assessment report (see CompanyOptions).
builder.Services.Configure<CompanyOptions>(builder.Configuration.GetSection(CompanyOptions.SectionName));
// 2026-10-03: assessment result report → QuestPDF download (AssessmentReportBuilder = the data, the PDF service draws it).
builder.Services.AddScoped<IAssessmentReportBuilder, AssessmentReportBuilder>();
builder.Services.AddScoped<IAssessmentReportPdfService, AssessmentReportPdfService>();
builder.Services.AddScoped<AuditPdfService>();
// 2026-10-09: one audit's report data (moved out of AuditsController) — also the «زيارة مجمّعة» PDF part sections.
builder.Services.AddScoped<AuditReportBuilder>();

// 2026-09-19: visits/scheduling rework — lazy top-up for recurring Visit occurrences (see
// VisitRecurrenceService's own doc comment for why this isn't a background job).
builder.Services.AddScoped<IVisitRecurrenceService, VisitRecurrenceService>();
// 2026-09-26: notifications + "مهامي". INotificationService is declared in the Application layer
// (SubmitAuditCommandHandler uses it) and implemented here, where ticket Handlers can be resolved.
builder.Services.AddScoped<ITicketHandlerService, TicketHandlerService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IMyWorkService, MyWorkService>();
builder.Services.AddScoped<IBranchHomeService, BranchHomeService>();
builder.Services.AddScoped<IQualityDashboardService, QualityDashboardService>();
// 2026-10-07: «صندوق القرارات» (Ops + QM homes) and the Operations Manager home.
builder.Services.AddScoped<IDecisionInboxService, DecisionInboxService>();
builder.Services.AddScoped<IOperationsHomeService, OperationsHomeService>();
builder.Services.AddScoped<ISidebarDataService, SidebarDataService>();
// 2026-10-07: data-driven grouped sidebar (Services/SidebarNavigation.cs → Views/Shared/_SidebarNav.cshtml).
builder.Services.AddScoped<ISidebarNavigationService, SidebarNavigationService>();
// 2026-09-27: real-time task comments (SignalR hub + shared conversation logic).
builder.Services.AddScoped<ITaskConversationService, TaskConversationService>();
builder.Services.AddSignalR();
// 2026-10-02: Employee Assessments (التقييمات).
builder.Services.AddScoped<IAssessmentSuggestionService, AssessmentSuggestionService>();
builder.Services.AddScoped<IAssessmentAssignmentService, AssessmentAssignmentService>();
builder.Services.AddScoped<IAssessmentOutcomeService, AssessmentOutcomeService>();
builder.Services.AddScoped<IAssessmentAttemptService, AssessmentAttemptService>();
builder.Services.AddScoped<IAssessmentGradingService, AssessmentGradingService>();
builder.Services.AddScoped<IAssessmentReadService, AssessmentReadService>();
// 2026-10-06: Maintenance module (الصيانة), phase 1 — settings (SLA/VAT/currency) + work-order transitions.
builder.Services.AddScoped<IMaintenanceSettingsService, MaintenanceSettingsService>();
builder.Services.AddScoped<IWorkOrderService, WorkOrderService>();
// 2026-10-08: the same work-order hook for audit-generated maintenance-type tickets (Application layer).
builder.Services.AddScoped<ITicketWorkOrderHook, TicketWorkOrderHook>();
// 2026-10-07: warnings when no department is flagged «قسم صيانة» (Departments page + maintenance home).
builder.Services.AddScoped<IDepartmentSetupService, DepartmentSetupService>();
// 2026-10-06 (maintenance phase 3): shared maintenance numbers (branches & assets page, later home + reports).
builder.Services.AddScoped<IMaintenanceMetricsService, MaintenanceMetricsService>();
// 2026-10-06 (maintenance phase 5): the report + the lazy «تقرير الأسبوع / الشهر جاهز» notification.
builder.Services.AddScoped<IMaintenanceReportService, MaintenanceReportService>();
builder.Services.AddScoped<IMaintenanceReportNotifier, MaintenanceReportNotifier>();
// 2026-10-02: password onboarding (invite link / temporary password / admin reset / unlock).
builder.Services.AddScoped<IUserAccessService, UserAccessService>();
// Identity's error texts in the UI language (registered after AddIdentity's TryAdd, so this one wins).
builder.Services.AddScoped<IdentityErrorDescriber, LocalizedIdentityErrorDescriber>();

// Authorization: named policies (Authorization/Policies.cs) express "what actions a role may
// perform", kept separate from Data Scope above ("which branch data"). Resource controllers
// declare [Authorize(Policy = Policies.X)] against these instead of repeating role lists.
// 2026-09-16: OperationsManager/MaintenanceManager get the exact same admin privileges as
// QualityManager (per business decision — they're "full admin like the quality manager", not a
// narrower role) — every policy that used to list QualityManager alone now lists all three. CEO
// is the opposite: read-only company-wide visibility, added ONLY to ViewTickets and
// ViewExecutiveDashboard, never to any Manage*/Resolve/Validate policy.
// 2026-10-06 (security fix): MaintenanceManager removed from fullAdminRoles — it had QualityManager-
// level rights (approve/reopen any ticket, visits, templates, employees, assessments, dashboards,
// invoices). It now keeps only what its maintenance-ticket work needs: ViewTickets + ResolveTickets
// (added explicitly below), as the manager of the department tickets are routed to. Its data scope is
// narrowed too (BranchAccessService). Maintenance-module policies will come with that module.
var fullAdminRoles = new[]
{
    nameof(UserRole.QualityManager),
    nameof(UserRole.OperationsManager)
};
// 2026-10-07: MaintenanceManager removed from ViewTickets + ResolveTickets — it works only through work
// orders (WorkOrders/*, ViewMaintenance + ManageWorkOrders); every Tickets/* URL is AccessDenied for it.

// 2026-09-19: SystemAdmin — narrowly scoped to just the admin-area resource screens (Branches/
// Employees/Supervisors/Departments/Questions+Templates), never to Dashboard/Home, ticket
// resolve/approve/reopen, or audit reports. adminAreaRoles = fullAdminRoles + SystemAdmin is
// used ONLY for the 5 Manage* policies below (and ViewAdminHub, for reaching the Admin hub
// page itself) — every other policy in this file stays on fullAdminRoles exactly as before, so
// QualityManager/OperationsManager/MaintenanceManager's own access is unchanged and SystemAdmin
// never picks up anything beyond this explicit list.
var adminAreaRoles = fullAdminRoles.Append(nameof(UserRole.SystemAdmin)).ToArray();

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.ViewTickets, p => p.RequireRole(
        new[] { nameof(UserRole.BranchManager), nameof(UserRole.CEO) }.Concat(fullAdminRoles).ToArray()));
    // 2026-09-15: only the Handler can resolve a ticket (hand it to QualityManager); only
    // QualityManager can validate it — approve (close) or reject (reopen). Replaces the old
    // single CloseTickets policy that let BranchManager close directly.
    // 2026-09-16: broadened from BranchManager-only to every role that can plausibly be a
    // department manager at the policy level — the actual "is this person allowed to resolve
    // THIS ticket" check lives inside TicketsController.Resolve (see Policies.ResolveTickets'
    // own doc comment), not in this role list. CEO excluded — read-only, never resolves.
    options.AddPolicy(Policies.ResolveTickets, p => p.RequireRole(
        new[] { nameof(UserRole.BranchManager), nameof(UserRole.Supervisor) }.Concat(fullAdminRoles).ToArray()));
    options.AddPolicy(Policies.ValidateTickets, p => p.RequireRole(fullAdminRoles));
    // 2026-09-15, later same day: manual ticket creation entry point for the Branch Manager's
    // home dashboard quick action. Stays BranchManager-only — unrelated to the 2026-09-16 role
    // additions, since it's tied to ManagedBranchId, which the new admin/exec roles don't have.
    // 2026-10-07: + QualityManager / OperationsManager (fullAdminRoles) — they pick the branch on the form
    // (TicketsController.Create); BranchManager still only for its own branch. Never MaintenanceManager/CEO/Supervisor.
    options.AddPolicy(Policies.CreateTickets, p => p.RequireRole(
        new[] { nameof(UserRole.BranchManager) }.Concat(fullAdminRoles).ToArray()));
    options.AddPolicy(Policies.SubmitVisits, p => p.RequireRole(nameof(UserRole.Supervisor)));
    options.AddPolicy(Policies.ViewAnyVisit, p => p.RequireRole(fullAdminRoles));
    // 2026-09-19: widened to adminAreaRoles (fullAdminRoles + SystemAdmin) — these 5 Manage*
    // policies are exactly SystemAdmin's scoped admin-area resources.
    options.AddPolicy(Policies.ManageBranches, p => p.RequireRole(adminAreaRoles));
    options.AddPolicy(Policies.ManageSupervisors, p => p.RequireRole(adminAreaRoles));
    options.AddPolicy(Policies.ManageEmployees, p => p.RequireRole(adminAreaRoles));
    options.AddPolicy(Policies.ManageTemplates, p => p.RequireRole(adminAreaRoles));
    // Admin hub (links into the Manage* screens above) — fullAdminRoles only, CEO excluded.
    // Deliberately NOT widened to SystemAdmin — InvoicesController also runs under this policy,
    // and Invoices isn't one of SystemAdmin's scoped admin-area resources. See ViewAdminHub
    // below for how SystemAdmin reaches the Admin hub page itself without this side effect.
    options.AddPolicy(Policies.ViewDashboard, p => p.RequireRole(fullAdminRoles));
    // 2026-09-19: DashboardController.Admin() only — adminAreaRoles (fullAdminRoles +
    // SystemAdmin), a superset of ViewDashboard's role list so fullAdminRoles keep reaching
    // Admin() exactly as before, while SystemAdmin gets in without touching ViewDashboard
    // itself (which would have also opened InvoicesController to them).
    options.AddPolicy(Policies.ViewAdminHub, p => p.RequireRole(adminAreaRoles));
    // 2026-09-26: company logo (report header) — QualityManager only, per the request.
    options.AddPolicy(Policies.ManageCompanySettings, p => p.RequireRole(nameof(UserRole.QualityManager)));
    // 2026-10-09 — TEMPORARY «إعادة الزيارة» switch: QualityManager + SystemAdmin, as requested.
    options.AddPolicy(Policies.ToggleAuditRevisit, p => p.RequireRole(nameof(UserRole.QualityManager), nameof(UserRole.SystemAdmin)));
    options.AddPolicy(Policies.RevisitAnyVisit, p => p.RequireRole(nameof(UserRole.QualityManager))); // 2026-10-09 TEMPORARY
    // 2026-10-09: «زيارة مجمّعة» close-partial / reschedule-part — QualityManager only.
    options.AddPolicy(Policies.DecideVisitGroups, p => p.RequireRole(nameof(UserRole.QualityManager)));
    // 2026-09-16: cross-branch executive Home + branch cards — every full-admin role (unchanged
    // from before the split) plus CEO, who gets ONLY this read-only slice, never ViewDashboard.
    options.AddPolicy(Policies.ViewExecutiveDashboard, p => p.RequireRole(
        fullAdminRoles.Append(nameof(UserRole.CEO)).ToArray()));
    // 2026-09-16: departments (teams) admin — create/manage them and set each one's manager.
    // 2026-09-19: widened to adminAreaRoles — Departments is one of SystemAdmin's 5 resources.
    options.AddPolicy(Policies.ManageDepartments, p => p.RequireRole(adminAreaRoles));
    // 2026-09-19: create/manage Visits (assign a supervisor a branch+template+date). Stays
    // fullAdminRoles-only — Visits is NOT one of SystemAdmin's scoped admin-area resources.
    options.AddPolicy(Policies.ManageVisits, p => p.RequireRole(fullAdminRoles));
    // 2026-09-16: Supervisor's own home dashboard (Dashboard/SupervisorHome) — Supervisor only.
    options.AddPolicy(Policies.ViewOwnDashboard, p => p.RequireRole(nameof(UserRole.Supervisor)));
    // 2026-10-02: Employee Assessments. Manage = QualityManager-tier (never SystemAdmin/CEO); Take =
    // BranchManager only for now (+ an AssignedToUserId == caller check on every request).
    options.AddPolicy(Policies.ManageAssessments, p => p.RequireRole(fullAdminRoles));
    options.AddPolicy(Policies.TakeAssessments, p => p.RequireRole(nameof(UserRole.BranchManager)));
    // 2026-10-06: Maintenance module («الصيانة»), phase 1. Listed role by role on purpose (not via
    // fullAdminRoles): narrowing OperationsManager later must not silently change these.
    // CEO = read-only (ViewMaintenance only). SystemAdmin gets none of them.
    options.AddPolicy(Policies.ViewMaintenance, p => p.RequireRole(
        nameof(UserRole.MaintenanceManager), nameof(UserRole.OperationsManager),
        nameof(UserRole.QualityManager), nameof(UserRole.CEO)));
    options.AddPolicy(Policies.ManageWorkOrders, p => p.RequireRole(nameof(UserRole.MaintenanceManager)));
    // 2026-10-07: quotation/invoice approve-reject = OperationsManager OR QualityManager (whoever acts first).
    options.AddPolicy(Policies.ApproveMaintenanceSpend, p => p.RequireRole(
        nameof(UserRole.OperationsManager), nameof(UserRole.QualityManager)));
    // 2026-10-07: «مدفوعة» + maintenance settings/budget stay OperationsManager-only.
    options.AddPolicy(Policies.ManageMaintenanceFinance, p => p.RequireRole(nameof(UserRole.OperationsManager)));
    // 2026-10-06 (maintenance phase 2): stage 7, BranchManager only (+ branch checks in the controller).
    // Stage 8 (close/reopen) reuses ValidateTickets (QualityManager + OperationsManager).
    options.AddPolicy(Policies.ConfirmMaintenanceWork, p => p.RequireRole(nameof(UserRole.BranchManager)));
    // 2026-10-07: one-off «إنشاء أوامر العمل الناقصة» — QualityManager + OperationsManager only.
    options.AddPolicy(Policies.BackfillWorkOrders, p => p.RequireRole(
        nameof(UserRole.QualityManager), nameof(UserRole.OperationsManager)));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// 2026-09-27: static access to UI strings for C# code (see Localization/UiText).
UiText.Initialize(app.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>());

// 2026-10-06: DEV-ONLY maintenance demo data — only with the explicit flag; refuses outside Development, on a
// non-local server, on the appsettings.json database (treated as production), with pending migrations, or twice.
// Exits after seeding; the web host is never started in this mode. See Persistence/MaintenanceDemoSeeder.cs.
if (BranchAudit.WebApi.Persistence.MaintenanceDemoSeeder.IsRequested(args))
{
    Environment.ExitCode = await BranchAudit.WebApi.Persistence.MaintenanceDemoSeeder.RunAsync(app);
    return;
}

// ---------- Migration + Seed تلقائي وقت التشغيل ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
  
}

// ---------- Pipeline ----------
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseUiLanguage();

app.UseAuthentication();
// 2026-10-02: temporary password → nothing but Account/ChangePassword until it's changed.
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// 2026-09-27: real-time task comments. Cookie-authenticated like everything else; falls back from
// WebSockets to SSE / long polling automatically on hosts without WebSockets.
app.MapHub<TaskCommentsHub>("/hubs/task-comments");

app.Run();
