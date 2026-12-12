using BranchAudit.Application;
using BranchAudit.Application.Common.Interfaces;
using BranchAudit.Domain.Enums;
using BranchAudit.Domain.Permissions;
using BranchAudit.Infrastructure;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.Infrastructure.Persistence;
using BranchAudit.WebApi;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Hubs;
using BranchAudit.WebApi.Localization;
using BranchAudit.WebApi.Persistence;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Authorization;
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
// 2026-10-10 (positions plan, phase 4): scope + hierarchy (visibility, escalation, approval routing).
builder.Services.AddScoped<OrgScopeService>();
builder.Services.AddScoped<IOrgScopeService>(sp => sp.GetRequiredService<OrgScopeService>());
builder.Services.AddScoped<IHierarchyResolver>(sp => sp.GetRequiredService<OrgScopeService>());
builder.Services.AddScoped<IEscalationService, EscalationService>();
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
// 2026-10-09 (positions plan, phase 3): the rules for putting a user on a position (Employees create/edit).
builder.Services.AddScoped<PositionAssignmentService>();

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
builder.Services.AddScoped<IExecutiveHomeService, ExecutiveHomeService>(); // 2026-10-13: «لوحة المدير التنفيذي»
builder.Services.AddScoped<TicketListQuery>(); // 2026-10-13: Tickets page — the one ticket-list query (Index / Results / Stats)
builder.Services.AddScoped<TicketStatsService>(); // 2026-10-13: Tickets page header / KPI cards / charts
builder.Services.AddScoped<ISidebarDataService, SidebarDataService>();
// 2026-10-07: data-driven grouped sidebar (Services/SidebarNavigation.cs → Views/Shared/_SidebarNav.cshtml).
builder.Services.AddScoped<ISidebarNavigationService, SidebarNavigationService>();
// 2026-09-27: real-time task comments (SignalR hub + shared conversation logic).
builder.Services.AddScoped<ITaskConversationService, TaskConversationService>();
// 2026-10-12: Trello board («المهام») — board/access, the one completion path, recipient rules, attachments.
builder.Services.AddScoped<ITaskBoardService, TaskBoardService>();
builder.Services.AddScoped<ITaskColumnService, TaskColumnService>();
builder.Services.AddScoped<ITaskCompletionService, TaskCompletionService>();
builder.Services.AddScoped<ITaskRecipientResolver, TaskRecipientResolver>();
builder.Services.AddScoped<ITaskAttachmentService, TaskAttachmentService>();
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
builder.Services.AddScoped<IBranchManagerLookup, BranchManagerLookup>();
// 2026-10-07: warnings when no department is flagged «قسم صيانة» (Departments page + maintenance home).
builder.Services.AddScoped<IDepartmentSetupService, DepartmentSetupService>();
// 2026-10-06 (maintenance phase 3): shared maintenance numbers (branches & assets page, later home + reports).
builder.Services.AddScoped<IMaintenanceMetricsService, MaintenanceMetricsService>();
// 2026-10-06 (maintenance phase 5): the report + the lazy «تقرير الأسبوع / الشهر جاهز» notification.
builder.Services.AddScoped<IMaintenanceReportService, MaintenanceReportService>();
builder.Services.AddScoped<IMaintenanceReportNotifier, MaintenanceReportNotifier>();
// 2026-10-13: Coffee Calibration («معايرة القهوة»), phase 1 — «CoffeeCalibration» appsettings, the one judging rule
// (Application/Calibrations/CalibrationEvaluator) and the scoped monthly numbers (Services/CalibrationStatsService).
builder.Services.Configure<BranchAudit.Application.Calibrations.CoffeeCalibrationOptions>(
    builder.Configuration.GetSection(BranchAudit.Application.Calibrations.CoffeeCalibrationOptions.SectionName));
builder.Services.AddScoped<BranchAudit.Application.Calibrations.ICalibrationEvaluator>(sp =>
    new BranchAudit.Application.Calibrations.CalibrationEvaluator(
        sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BranchAudit.Application.Calibrations.CoffeeCalibrationOptions>>().Value));
builder.Services.AddScoped<ICalibrationStatsService, CalibrationStatsService>();
// 2026-10-21: Sales («المبيعات») — the shared currency/VAT read path, the sales lookups (apps + rates, payment switches,
// cashiers) and THE metrics service (every sales number; scoped through IBranchAccessService).
builder.Services.Configure<BranchAudit.Application.Sales.SalesOptions>(builder.Configuration.GetSection(BranchAudit.Application.Sales.SalesOptions.SectionName));
builder.Services.AddScoped<IMoneySettingsService, MoneySettingsService>();
builder.Services.AddScoped<ISalesLookupService, SalesLookupService>();
builder.Services.AddScoped<ISalesExcelService, SalesExcelService>();
builder.Services.AddScoped<ISalesMetricsService, SalesMetricsService>();
// 2026-11-22: Inventory («المخزن»), phase 1 — «Inventory» appsettings (ExtraOrderCutoff), THE order service (every status
// change; Application/Inventory/StockRequestRules) and the sheet-«01» item import. The ledger (IStockLedgerService) is
// registered by AddInfrastructure.
builder.Services.Configure<BranchAudit.Application.Inventory.InventoryOptions>(
    builder.Configuration.GetSection(BranchAudit.Application.Inventory.InventoryOptions.SectionName));
builder.Services.AddScoped<IStockRequestService, StockRequestService>();
builder.Services.AddScoped<IStockRequestViewBuilder, StockRequestViewBuilder>();
builder.Services.AddScoped<IInventoryImportService, InventoryImportService>();
// 2026-11-28: Inventory phase 2 — «جرد اليوم» (day draft / close / reopen), transfers between branches, opening balances,
// the monthly reports. Stock still only through IStockLedgerService (AddInfrastructure).
builder.Services.AddScoped<IBranchInventoryService, BranchInventoryService>();
builder.Services.AddScoped<IStockTransferService, StockTransferService>();
builder.Services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
builder.Services.AddScoped<IInventoryReportService, InventoryReportService>();
// 2026-11-28: menu & recipes (inventory phase 3) — costing rule = Application/Menu/RecipeCosting; effective branch price =
// Services/MenuQueries; numbers = IMenuMetricsService; product / recipe saves = IProductService; branch menu = IBranchMenuService.
builder.Services.Configure<BranchAudit.Application.Menu.MenuOptions>(builder.Configuration.GetSection(BranchAudit.Application.Menu.MenuOptions.SectionName));
builder.Services.AddScoped<IMenuMetricsService, MenuMetricsService>();
builder.Services.AddScoped<IProductService, ProductService>();
builder.Services.AddScoped<IBranchMenuService, BranchMenuService>();
// 2026-12-01: built-in POS («نقطة البيع», inventory phase 4) — a self-contained module. Contracts (Application/Pos/Contracts)
// and their adapters over Menu / Sales; order rules = Application/Pos/PosOrderRules; every order change = IPosOrderService;
// shift open / close = IPosShiftService; shift lines = IPosShiftTotals; consumption read by inventory = IPosConsumptionSource.
builder.Services.AddScoped<BranchAudit.Application.Pos.Contracts.IPosCatalog, BranchAudit.WebApi.Services.Pos.Adapters.PosCatalog>();
builder.Services.AddScoped<BranchAudit.Application.Pos.Contracts.IPosBranchSwitch, BranchAudit.WebApi.Services.Pos.Adapters.PosBranchSwitch>();
builder.Services.AddScoped<BranchAudit.Application.Pos.Contracts.IPosShiftGateway, BranchAudit.WebApi.Services.Pos.Adapters.PosShiftGateway>();
builder.Services.AddScoped<BranchAudit.Application.Pos.Contracts.IPosConsumptionSource, BranchAudit.WebApi.Services.Pos.PosConsumptionSource>();
builder.Services.AddScoped<BranchAudit.WebApi.Services.Pos.IPosAccess, BranchAudit.WebApi.Services.Pos.PosAccess>();
builder.Services.AddScoped<BranchAudit.WebApi.Services.Pos.IPosShiftTotals, BranchAudit.WebApi.Services.Pos.PosShiftTotals>();
builder.Services.AddScoped<BranchAudit.WebApi.Services.Pos.IPosOrderService, BranchAudit.WebApi.Services.Pos.PosOrderService>();
builder.Services.AddScoped<BranchAudit.WebApi.Services.Pos.IPosShiftService, BranchAudit.WebApi.Services.Pos.PosShiftService>();
builder.Services.AddScoped<BranchAudit.WebApi.Services.Pos.IPosQueries, BranchAudit.WebApi.Services.Pos.PosQueries>();
// recipe-based consumption for «جرد اليوم» (rule = Application/Menu/RecipeConsumption; reads the POS only via IPosConsumptionSource)
builder.Services.AddScoped<IRecipeConsumptionService, RecipeConsumptionService>();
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
// 2026-10-09 (positions plan, phase 1): the role lists that used to live here (fullAdminRoles /
// adminAreaRoles + one RequireRole per policy) moved, unchanged, into Domain/Permissions/PermissionCatalog
// (DefaultRoles). Every catalog policy is now "the user's position holds this key"
// (PermissionAuthorizationHandler); DefaultRoles only seeds the 7 default positions and is the safety net
// for a user who has no position yet. The organization administration of decision 6 stays a fixed
// SystemAdmin role rule — never in the catalog, never grantable. Full history of who had what: permissions.md.
builder.Services.AddMemoryCache();
builder.Services.AddScoped<IPermissionService, PermissionService>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

builder.Services.AddAuthorization(options =>
{
    foreach (var permission in PermissionCatalog.All)
        options.AddPolicy(permission.Key, p => p.AddRequirements(new PermissionRequirement(permission.Key)));

    // Decision 6 — SystemAdmin only, fixed in code (phase 0): branches (+ branch managers), employees,
    // supervisor accounts, departments, ticket types.
    foreach (var systemAdminOnly in new[] { Policies.ManageBranches, Policies.ManageSupervisors, Policies.ManageEmployees,
                                            Policies.ManageDepartments, Policies.ManageTicketTypes, Policies.ManagePositions })
        options.AddPolicy(systemAdminOnly, p => p.RequireRole(nameof(UserRole.SystemAdmin)));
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
