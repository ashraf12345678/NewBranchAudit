using BranchAudit.Domain.Entities;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BranchAudit.WebApi.Persistence;

/// <summary>
/// 2026-10-06: DEV-ONLY maintenance demo data, so the filled maintenance pages can be compared with the designs.
/// Never runs on a normal start. It runs only when ALL of these hold — otherwise it refuses and exits non-zero:
///   1. the command line contains <see cref="Flag"/> (default off);
///   2. ASPNETCORE_ENVIRONMENT is Development;
///   3. the target SQL Server is local (localhost / . / (local) / 127.0.0.1 / this machine / (localdb));
///   4. the target (server + database) is NOT the one in appsettings.json — that file is treated as production,
///      so the demo must point at a copy via --ConnectionStrings:DefaultConnection=… (or appsettings.Development.json);
///   5. neither the server nor the database name contains a production marker (MaintenanceDemo:ProductionMarkers,
///      default site4now / smarterasp / winhost);
///   6. the database has no pending EF migrations (it never migrates anything itself);
///   7. it hasn't seeded this database before (marker: suppliers with Notes = "[demo]").
/// Then it writes ~6 branches (+ a BranchManager each), a MaintenanceManager + an OperationsManager, suppliers, assets,
/// ~26 work orders across every stage/priority with quotations, invoices (pending / approved / paid, one > 10% variance
/// with a reason), approval-log rows, this month's budget, SLA/repair targets, one recurring asset, and 6 months of
/// history. Amounts in SAR (pre-tax + VAT from the settings row). The app then exits; it never starts the web host.
/// </summary>
public static class MaintenanceDemoSeeder
{
    public const string Flag = "--seed-maintenance-demo";
    public const string DemoPassword = "Demo#2026Raqib";

    /// <summary>
    /// "--seed-maintenance-demo=true" (recommended: a bare "--seed-maintenance-demo" followed by another --key=value would be
    /// read by the command-line configuration provider as that flag's value and swallow the next setting).
    /// </summary>
    public static bool IsRequested(string[] args) =>
        args.Any(a => a == Flag || a.Equals(Flag + "=true", StringComparison.OrdinalIgnoreCase));
    private const string Marker = "[demo]";

    public static async Task<int> RunAsync(WebApplication app)
    {
        var log = app.Logger;
        void Refuse(string why) => log.LogError("Maintenance demo seeder REFUSED: {Reason}", why);

        if (!app.Environment.IsDevelopment())
        {
            Refuse("ASPNETCORE_ENVIRONMENT is not Development.");
            return 2;
        }

        var connectionString = app.Configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
        SqlConnectionStringBuilder target;
        try { target = new SqlConnectionStringBuilder(connectionString); }
        catch (Exception) { Refuse("the connection string can't be parsed."); return 2; }

        if (!IsLocalServer(target.DataSource))
        {
            Refuse($"server '{target.DataSource}' is not local. The demo seeder only writes to a local SQL Server.");
            return 2;
        }

        var markers = app.Configuration.GetSection("MaintenanceDemo:ProductionMarkers").Get<string[]>()
                      ?? new[] { "site4now", "smarterasp", "winhost" };
        if (markers.Any(m => target.DataSource.Contains(m, StringComparison.OrdinalIgnoreCase)
                             || target.InitialCatalog.Contains(m, StringComparison.OrdinalIgnoreCase)))
        {
            Refuse("the connection string matches a production marker.");
            return 2;
        }

        // The connection string in appsettings.json is treated as production: the demo must target a different DB.
        var baseConfig = new ConfigurationBuilder()
            .SetBasePath(app.Environment.ContentRootPath)
            .AddJsonFile("appsettings.json", optional: true)
            .Build();
        var baseCs = baseConfig.GetConnectionString("DefaultConnection");
        if (!string.IsNullOrWhiteSpace(baseCs))
        {
            var prod = new SqlConnectionStringBuilder(baseCs);
            if (SameServer(prod.DataSource, target.DataSource)
                && string.Equals(prod.InitialCatalog, target.InitialCatalog, StringComparison.OrdinalIgnoreCase))
            {
                Refuse($"'{target.DataSource}/{target.InitialCatalog}' is the database in appsettings.json (treated as production). " +
                       "Point --ConnectionStrings:DefaultConnection at a COPY with another database name.");
                return 2;
            }
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        if (pending.Count > 0)
        {
            Refuse($"the database has {pending.Count} pending migration(s) ({string.Join(", ", pending)}). Apply them first, e.g. " +
                   "dotnet ef database update --project src/BranchAudit.Infrastructure --startup-project src/BranchAudit.WebApi --connection \"<same connection string>\"");
            return 2;
        }

        if (await db.Suppliers.AnyAsync(s => s.Notes == Marker))
        {
            Refuse("this database already has the maintenance demo data (suppliers marked [demo]).");
            return 2;
        }

        log.LogWarning("Seeding maintenance demo data into {Server}/{Database} …", target.DataSource, target.InitialCatalog);
        await SeedAsync(db, users, roles, log);
        log.LogWarning("Maintenance demo data done. Demo accounts use the password {Password} (dev only).", DemoPassword);
        return 0;
    }

    private static string Host(string dataSource)
    {
        var host = dataSource.Trim();
        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        host = host.Split('\\')[0].Split(',')[0].Trim();
        return host;
    }

    private static bool IsLocalServer(string dataSource)
    {
        if (dataSource.TrimStart().StartsWith("(localdb)", StringComparison.OrdinalIgnoreCase))
            return true;
        var host = Host(dataSource);
        return host is "." || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("(local)", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "::1"
            || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SameServer(string a, string b)
    {
        static string Norm(string s)
        {
            var host = Host(s);
            var local = host is "." || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                        || host.Equals("(local)", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1"
                        || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
            var instance = s.Contains('\\') ? s.Split('\\')[1].Split(',')[0].Trim() : string.Empty;
            return (local ? "local" : host).ToLowerInvariant() + "\\" + instance.ToLowerInvariant();
        }
        return Norm(a) == Norm(b);
    }

    // =====================================================================================================

    private sealed record Spec(int Branch, string Title, string Category, WorkOrderPriority Priority, WorkOrderStage Stage,
        double DaysAgo, int? Asset = null, int Supplier = 0, decimal Quote = 0, InvoiceStatus? Invoice = null,
        decimal InvoiceFactor = 1m, string? VarianceReason = null, double RepairHours = 20, bool WaitingParts = false,
        bool NoCost = false, bool Reopened = false, bool RejectedQuote = false);

    private static async Task SeedAsync(ApplicationDbContext db, UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, ILogger log)
    {
        var now = DateTime.UtcNow;
        foreach (var r in new[] { UserRole.MaintenanceManager, UserRole.OperationsManager, UserRole.BranchManager })
            if (!await roles.RoleExistsAsync(r.ToString()))
                await roles.CreateAsync(new IdentityRole(r.ToString()));

        async Task<ApplicationUser> User(string email, string name, UserRole role)
        {
            var u = await users.FindByEmailAsync(email);
            if (u is null)
            {
                u = new ApplicationUser { UserName = email, Email = email, FullName = name, IsActive = true, EmailConfirmed = true, PasswordSetAt = now };
                var created = await users.CreateAsync(u, DemoPassword);
                if (!created.Succeeded)
                    throw new InvalidOperationException("Demo user: " + string.Join("; ", created.Errors.Select(e => e.Description)));
            }
            if (!await users.IsInRoleAsync(u, role.ToString()))
                await users.AddToRoleAsync(u, role.ToString());
            return u;
        }

        var maint = await User("demo.maintenance@raqib.local", "م. كريم عادل", UserRole.MaintenanceManager);
        var ops = await User("demo.operations@raqib.local", "أ. سامي فؤاد", UserRole.OperationsManager);

        // ---- Maintenance department, managed by the demo MaintenanceManager ----
        // 2026-10-07: found by the IsMaintenance flag, never by name. With none flagged a separate demo
        // department is created (own name, so it can't collide with a real «الصيانة»).
        var dept = await db.Departments.FirstOrDefaultAsync(d => d.IsMaintenance);
        if (dept is null)
        {
            dept = new Department { Name = "الصيانة (تجريبي)", NameEn = "Maintenance (demo)", IsActive = true, CreatedAt = now };
            db.Departments.Add(dept);
        }
        dept.IsMaintenance = true;
        dept.IsActive = true;
        await db.SaveChangesAsync();
        foreach (var other in await db.Users.Where(u => u.ManagedDepartmentId == dept.Id && u.Id != maint.Id).ToListAsync())
        {
            log.LogWarning("Demo: «الصيانة» was managed by {User} — moved to the demo MaintenanceManager.", other.Email);
            other.ManagedDepartmentId = null;
        }
        maint.ManagedDepartmentId = dept.Id;
        maint.DepartmentId = dept.Id;
        await db.SaveChangesAsync();

        var ticketType = await db.TicketTypes.FirstOrDefaultAsync(t => t.Name == "صيانة")
                         ?? db.TicketTypes.Add(new TicketType { Name = "صيانة", NameEn = "Maintenance", IsActive = true, CreatedAt = now }).Entity;

        // ---- Branches + a BranchManager each ----
        var branchSpecs = new (string Name, string En, string Code, string City)[]
        {
            ("فرع الدقي", "Dokki", "DOK", "الجيزة"), ("فرع المعادي", "Maadi", "MAA", "القاهرة"), ("فرع مدينة نصر", "Nasr City", "NSR", "القاهرة"),
            ("فرع التجمع", "Tagamoa", "TGM", "القاهرة"), ("فرع الزمالك", "Zamalek", "ZAM", "القاهرة"), ("فرع حلوان", "Helwan", "HLW", "القاهرة")
        };
        var branches = new List<Branch>();
        var managers = new List<ApplicationUser>();
        for (var i = 0; i < branchSpecs.Length; i++)
        {
            var (name, en, code, city) = branchSpecs[i];
            var b = await db.Branches.FirstOrDefaultAsync(x => x.Name == name);
            if (b is null)
            {
                b = new Branch { Name = name, NameEn = en, Code = code, City = city, IsActive = true, CreatedAt = now };
                db.Branches.Add(b);
                await db.SaveChangesAsync();
            }
            branches.Add(b);
            var bm = await User($"demo.bm{i + 1}@raqib.local", $"مدير {name}", UserRole.BranchManager);
            bm.ManagedBranchId = b.Id;
            managers.Add(bm);
        }
        await db.SaveChangesAsync();

        // ---- Suppliers (+ the seeded internal technician) ----
        var internalTech = await db.Suppliers.FirstOrDefaultAsync(s => s.Kind == SupplierKind.Internal && s.IsActive)
                           ?? db.Suppliers.Add(new Supplier { Name = "الفني الداخلي", Kind = SupplierKind.Internal, IsVatRegistered = false, IsActive = true, CreatedAt = now }).Entity;
        var suppliers = new List<Supplier>
        {
            internalTech,
            new() { Name = "كول تك للتبريد", Kind = SupplierKind.External, Phone = "0500000001", IsVatRegistered = true, Notes = Marker, CreatedAt = now },
            new() { Name = "Barista Service", Kind = SupplierKind.External, Phone = "0500000002", IsVatRegistered = true, Notes = Marker, CreatedAt = now },
            new() { Name = "المهندس للمقاولات", Kind = SupplierKind.External, Phone = "0500000003", IsVatRegistered = true, Notes = Marker, CreatedAt = now },
            new() { Name = "المهندس للكهرباء", Kind = SupplierKind.External, Phone = "0500000004", IsVatRegistered = false, Notes = Marker, CreatedAt = now }
        };
        foreach (var sp in suppliers.Where(x => x.Id == 0 && x != internalTech))
            db.Suppliers.Add(sp);
        await db.SaveChangesAsync();

        // ---- Settings: targets (only when empty) + this month's budget ----
        var settings = await db.MaintenanceSettings.OrderBy(x => x.Id).FirstOrDefaultAsync()
                       ?? db.MaintenanceSettings.Add(new MaintenanceSettings { CreatedAt = now }).Entity;
        settings.RepairTimeTargetHours ??= 24;
        settings.SlaComplianceTargetPercent ??= 90;
        var today = BranchAudit.Domain.Common.AppClock.Today;
        if (!await db.MaintenanceBudgets.AnyAsync(b => b.Year == today.Year && b.Month == today.Month))
            db.MaintenanceBudgets.Add(new MaintenanceBudget { Year = today.Year, Month = today.Month, Amount = 60000m, CreatedAt = now, CreatedBy = ops.Id });
        await db.SaveChangesAsync();

        var categories = await db.MaintenanceCategories.ToDictionaryAsync(c => c.Name, c => c.Id);
        int Cat(string name) => categories.TryGetValue(name, out var id) ? id : categories.Values.First();

        // ---- Assets (index 0 at branch 0 = the recurring fridge) ----
        var assetSpecs = new (int Branch, string Name, string Category, int Year, decimal? Replace, DateOnly? Warranty)[]
        {
            (0, "ثلاجة العرض الرئيسية", "تبريد", 2021, 15000m, null),
            (0, "ماكينة إسبريسو La Marzocco", "ماكينات القهوة", 2023, 42000m, new DateOnly(2027, 3, 31)),
            (0, "تكييف الصالة 5 حصان", "تبريد", 2020, 18000m, null),
            (1, "ماكينة إسبريسو", "ماكينات القهوة", 2022, 38000m, null),
            (1, "فريزر أفقي", "تبريد", 2022, null, null),
            (2, "لوحة الكهرباء الرئيسية", "كهرباء", 2019, 9000m, null),
            (2, "قاطع كهرباء المطبخ", "كهرباء", 2021, null, null),
            (3, "واجهة الكاشير", "نجارة ودهانات", 2020, null, null),
            (3, "فرن الكونفكشن", "معدات مطبخ", 2022, 26000m, new DateOnly(2026, 12, 31)),
            (4, "حوض غسيل الأواني", "سباكة", 2018, null, null),
            (5, "باب الثلاجة الواقفة", "تبريد", 2021, 12000m, null)
        };
        var assets = new List<Asset>();
        var seq = new Dictionary<int, int>();
        foreach (var a in assetSpecs)
        {
            var b = branches[a.Branch];
            seq[a.Branch] = seq.GetValueOrDefault(a.Branch) + 1;
            var code = $"AS-{b.Code}-{seq[a.Branch]:000}";
            while (await db.Assets.AnyAsync(x => x.Code == code)) code += "D";
            var asset = new Asset { BranchId = b.Id, Code = code, Name = a.Name, CategoryId = Cat(a.Category), PurchaseYear = a.Year,
                ReplacementCost = a.Replace, WarrantyUntil = a.Warranty, IsActive = true, CreatedAt = now };
            db.Assets.Add(asset);
            assets.Add(asset);
        }
        await db.SaveChangesAsync();

        // ---- Work orders (suppliers: 0 internal, 1 كول تك, 2 Barista, 3 مقاولات, 4 كهرباء) ----
        var specs = new List<Spec>
        {
            // closed history over ~6 months (feeds the 6-month chart, SLA %, average repair time)
            new(1, "صيانة دورية لماكينة الإسبريسو", "ماكينات القهوة", WorkOrderPriority.Normal, WorkOrderStage.Closed, 160, 3, 2, 1800m, InvoiceStatus.Paid, RepairHours: 30),
            new(2, "تغيير قاطع كهرباء", "كهرباء", WorkOrderPriority.High, WorkOrderStage.Closed, 140, 6, 4, 950m, InvoiceStatus.Paid, RepairHours: 20),
            new(3, "دهان واجهة الكاشير", "نجارة ودهانات", WorkOrderPriority.Low, WorkOrderStage.Closed, 120, 7, 3, 6400m, InvoiceStatus.Paid, RepairHours: 120),
            new(4, "تسريب حوض غسيل الأواني", "سباكة", WorkOrderPriority.Normal, WorkOrderStage.Closed, 100, 9, 3, 850m, InvoiceStatus.Paid, RepairHours: 50),
            new(0, "ثلاجة العرض لا تبرد — شحن فريون", "تبريد", WorkOrderPriority.High, WorkOrderStage.Closed, 75, 0, 1, 3800m, InvoiceStatus.Paid, RepairHours: 40),
            new(5, "باب الثلاجة الواقفة لا يُغلق", "تبريد", WorkOrderPriority.Normal, WorkOrderStage.Closed, 60, 10, 1, 1400m, InvoiceStatus.Paid, RepairHours: 90),
            new(0, "ثلاجة العرض — تغيير مروحة", "تبريد", WorkOrderPriority.Urgent, WorkOrderStage.Closed, 45, 0, 1, 2600m, InvoiceStatus.Paid, RepairHours: 18),
            new(2, "فحص لوحة الكهرباء", "كهرباء", WorkOrderPriority.Normal, WorkOrderStage.Closed, 30, 5, 0, NoCost: true, RepairHours: 10),
            new(3, "صيانة فرن الكونفكشن", "معدات مطبخ", WorkOrderPriority.High, WorkOrderStage.Closed, 20, 8, 3, 4750m, InvoiceStatus.Approved, RepairHours: 60),
            new(1, "إصلاح الفريزر الأفقي", "تبريد", WorkOrderPriority.Normal, WorkOrderStage.Closed, 12, 4, 1, 2300m, InvoiceStatus.Paid, RepairHours: 26),
            // stage 8 / 7 / 6
            new(4, "تسريب حوض غسيل الأواني — إعادة", "سباكة", WorkOrderPriority.Normal, WorkOrderStage.Closure, 9, 9, 3, 1200m, InvoiceStatus.Approved, RepairHours: 48),
            new(3, "دهان واجهة الكاشير — تشطيب", "نجارة ودهانات", WorkOrderPriority.Low, WorkOrderStage.BranchConfirmation, 8, 7, 3, 6400m, InvoiceStatus.Approved, RepairHours: 100),
            new(1, "ماكينة الإسبريسو تسرّب مياه", "ماكينات القهوة", WorkOrderPriority.High, WorkOrderStage.BranchConfirmation, 6, 3, 2, 1900m, InvoiceStatus.PendingApproval, RepairHours: 30),
            new(0, "صيانة شاملة لماكينة الإسبريسو", "ماكينات القهوة", WorkOrderPriority.Normal, WorkOrderStage.Completion, 7, 1, 2, 4100m, InvoiceStatus.PendingApproval,
                InvoiceFactor: 1.12m, VarianceReason: "قطعة إضافية: ثرموستات", RepairHours: 70),
            // stage 5 (one overdue, one waiting for parts, one sent back by the branch)
            new(0, "ثلاجة العرض الرئيسية لا تبرد", "تبريد", WorkOrderPriority.Urgent, WorkOrderStage.Execution, 3, 0, 1, 3200m),
            new(4, "تسريب حوض غسيل الأواني", "سباكة", WorkOrderPriority.Normal, WorkOrderStage.Execution, 8, 9, 0, NoCost: true, WaitingParts: true),
            new(2, "قاطع كهرباء المطبخ يفصل", "كهرباء", WorkOrderPriority.Urgent, WorkOrderStage.Execution, 2, 6, 0, NoCost: true),
            new(3, "إصلاح مفصلات الأبواب", "نجارة ودهانات", WorkOrderPriority.Low, WorkOrderStage.Execution, 10, null, 3, 600m, Reopened: true),
            // stage 4 (nominated, awaiting the Operations Manager) / 3 / 2 / 1
            new(1, "ماكينة الإسبريسو تسرّب — تغيير جوان", "ماكينات القهوة", WorkOrderPriority.High, WorkOrderStage.QuoteApproval, 5, 3, 2, 4750m),
            new(5, "تغيير خرطوم الغاز", "معدات مطبخ", WorkOrderPriority.High, WorkOrderStage.QuoteApproval, 4, null, 3, 1200m),
            new(2, "قاطع كهرباء المطبخ — تقييم", "كهرباء", WorkOrderPriority.Normal, WorkOrderStage.Quotation, 4, 6, 4, 2100m, RejectedQuote: true),
            new(5, "باب الثلاجة الواقفة لا يُغلق", "تبريد", WorkOrderPriority.High, WorkOrderStage.Quotation, 3, 10, 1, 1600m),
            new(2, "قاطع كهرباء المطبخ يفصل", "كهرباء", WorkOrderPriority.Urgent, WorkOrderStage.Assessment, 2, 6),
            new(4, "تسريب حوض غسيل الأواني", "سباكة", WorkOrderPriority.Normal, WorkOrderStage.Assessment, 1.5, 9),
            new(5, "باب الثلاجة الواقفة لا يُغلق", "تبريد", WorkOrderPriority.High, WorkOrderStage.TicketReceived, 0.3, 10),
            new(3, "إضاءة الصالة لا تعمل", "كهرباء", WorkOrderPriority.Low, WorkOrderStage.TicketReceived, 1, null)
        };

        var invoiceNo = 3300;
        foreach (var s in specs)
        {
            await CreateAsync(db, s, branches[s.Branch], managers[s.Branch], maint, ops, dept, ticketType, settings,
                s.Asset is int ai ? assets[ai] : null, suppliers, Cat(s.Category), ++invoiceNo, now);
        }
        log.LogWarning("Demo: {Count} work orders created.", specs.Count);
    }

    private static async Task CreateAsync(ApplicationDbContext db, Spec s, Branch branch, ApplicationUser bm, ApplicationUser maint,
        ApplicationUser ops, Department dept, TicketType ticketType, MaintenanceSettings settings, Asset? asset,
        List<Supplier> suppliers, int categoryId, int invoiceNo, DateTime now)
    {
        var created = now.AddDays(-s.DaysAgo);
        var stage = s.Stage;
        var assessed = stage >= WorkOrderStage.Quotation;
        var executed = stage >= WorkOrderStage.Execution;
        var completedAt = stage >= WorkOrderStage.Completion ? created.AddHours(s.RepairHours) : (DateTime?)null;
        var supplier = suppliers[s.Supplier];
        var vatRate = settings.VatRatePercent / 100m;
        decimal Vat(Supplier sp, decimal preTax) => sp.IsVatRegistered ? Math.Round(preTax * vatRate, 2) : 0m;

        var ticket = new Ticket
        {
            BranchId = branch.Id, TicketTypeId = ticketType.Id, CreatedById = bm.Id, CreatedManually = true, Description = s.Title,
            Severity = s.Priority is WorkOrderPriority.Urgent or WorkOrderPriority.High ? SeverityLevel.High : s.Priority == WorkOrderPriority.Low ? SeverityLevel.Low : SeverityLevel.Medium,
            AssignedToDepartmentId = dept.Id, CreatedAt = created,
            Status = stage switch
            {
                WorkOrderStage.TicketReceived => TicketStatus.Open,
                WorkOrderStage.Closed => TicketStatus.Closed,
                >= WorkOrderStage.BranchConfirmation => TicketStatus.Resolved,
                _ when s.Reopened => TicketStatus.Reopened,
                _ => TicketStatus.InProgress
            }
        };
        if (stage == WorkOrderStage.Closed) { ticket.ClosedAt = completedAt!.Value.AddDays(2); ticket.ClosedById = ops.Id; }
        ticket.StatusLogs.Add(new TicketStatusLog { Status = TicketStatus.Open, ChangedById = bm.Id, ChangedAt = created, CreatedAt = created });
        if (ticket.Status != TicketStatus.Open)
            ticket.StatusLogs.Add(new TicketStatusLog { Status = ticket.Status, ChangedById = ticket.Status == TicketStatus.Closed ? ops.Id : maint.Id, ChangedAt = completedAt ?? created.AddHours(2), CreatedAt = now });

        var hours = settings.SlaHoursFor(s.Priority);
        var wo = new WorkOrder
        {
            Ticket = ticket, Title = s.Title, Priority = s.Priority, Stage = stage, SlaHours = hours, SlaDueAt = created.AddHours(hours),
            CategoryId = assessed ? categoryId : null, AssetId = assessed ? asset?.Id : null,
            AssessedById = assessed ? maint.Id : null, AssessedAt = assessed ? created.AddHours(2) : null,
            AssessmentNotes = assessed ? "زيارة + تشخيص" : null,
            NoCost = s.NoCost && executed, ExecutorSupplierId = executed ? supplier.Id : null,
            ExecutionStartedAt = executed ? created.AddHours(6) : null, ExecutionCompletedAt = completedAt,
            IsWaitingForParts = s.WaitingParts,
            SubmittedToBranchAt = stage >= WorkOrderStage.BranchConfirmation ? completedAt!.Value.AddHours(2) : null,
            BranchConfirmedAt = stage >= WorkOrderStage.Closure ? completedAt!.Value.AddDays(1) : null,
            BranchConfirmedById = stage >= WorkOrderStage.Closure ? bm.Id : null,
            BranchRejectedAt = s.Reopened ? created.AddDays(3) : null, BranchRejectedById = s.Reopened ? bm.Id : null,
            BranchRejectionReason = s.Reopened ? "المفصلة لسه بتزيّق" : null,
            ClosedAt = stage == WorkOrderStage.Closed ? ticket.ClosedAt : null, ClosedById = stage == WorkOrderStage.Closed ? ops.Id : null,
            ClosedByRole = stage == WorkOrderStage.Closed ? nameof(UserRole.OperationsManager) : null,
            CreatedAt = created, CreatedBy = bm.Id, UpdatedAt = now, UpdatedBy = maint.Id
        };
        wo.StageLogs.Add(new WorkOrderStageLog { FromStage = null, ToStage = WorkOrderStage.TicketReceived, ActorUserId = bm.Id, ActorRole = nameof(UserRole.BranchManager), At = created });
        if (stage != WorkOrderStage.TicketReceived)
            wo.StageLogs.Add(new WorkOrderStageLog { FromStage = WorkOrderStage.TicketReceived, ToStage = stage, ActorUserId = maint.Id, ActorRole = nameof(UserRole.MaintenanceManager), At = completedAt ?? created.AddHours(3), Notes = "[demo]" });
        db.WorkOrders.Add(wo);
        await db.SaveChangesAsync();

        // ---- Quotations ----
        Quotation? chosen = null;
        if (assessed && !s.NoCost && s.Quote > 0)
        {
            var alt = suppliers[s.Supplier == 3 ? 1 : 3];
            var other = new Quotation { WorkOrderId = wo.Id, SupplierId = alt.Id, Description = "عرض بديل", PreTaxAmount = Math.Round(s.Quote * 1.2m),
                VatAmount = Vat(alt, Math.Round(s.Quote * 1.2m)), WarrantyText = null, CreatedAt = created.AddHours(4), CreatedBy = maint.Id };
            other.Total = other.PreTaxAmount + other.VatAmount;
            chosen = new Quotation { WorkOrderId = wo.Id, SupplierId = supplier.Id, Description = s.Title, PreTaxAmount = s.Quote,
                VatAmount = Vat(supplier, s.Quote), WarrantyText = "ضمان 6 شهور", CreatedAt = created.AddHours(4), CreatedBy = maint.Id };
            chosen.Total = chosen.PreTaxAmount + chosen.VatAmount;
            if (stage == WorkOrderStage.Quotation)
            {
                other.Status = s.RejectedQuote ? QuotationStatus.Rejected : QuotationStatus.Collected;
                if (s.RejectedQuote) { other.DecisionReason = "السعر أعلى من السوق"; other.DecidedById = ops.Id; other.DecidedAt = created.AddHours(8); }
            }
            else if (stage == WorkOrderStage.QuoteApproval)
            {
                chosen.Status = QuotationStatus.Nominated;
                chosen.NominatedAt = created.AddHours(5);
            }
            else
            {
                chosen.Status = QuotationStatus.Approved;
                chosen.NominatedAt = created.AddHours(5);
                chosen.DecidedById = ops.Id;
                chosen.DecidedAt = created.AddHours(6);
                other.Status = QuotationStatus.NotSelected;
            }
            db.Quotations.AddRange(other, chosen);
            await db.SaveChangesAsync();

            if (chosen.Status is QuotationStatus.Nominated or QuotationStatus.Approved)
                db.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog { EntityType = MaintenanceApprovalEntity.Quotation, EntityId = chosen.Id, WorkOrderId = wo.Id,
                    Action = MaintenanceApprovalAction.Nominated, Amount = chosen.Total, ActorUserId = maint.Id, ActorRole = nameof(UserRole.MaintenanceManager), At = created.AddHours(5) });
            if (chosen.Status == QuotationStatus.Approved)
                db.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog { EntityType = MaintenanceApprovalEntity.Quotation, EntityId = chosen.Id, WorkOrderId = wo.Id,
                    Action = MaintenanceApprovalAction.Approved, Amount = chosen.Total, ActorUserId = ops.Id, ActorRole = nameof(UserRole.OperationsManager), At = created.AddHours(6) });
        }

        // ---- Invoice ----
        if (s.Invoice is InvoiceStatus status && chosen is not null && completedAt is DateTime done)
        {
            var preTax = Math.Round(s.Quote * s.InvoiceFactor);
            var vat = Vat(supplier, preTax);
            var invoiceAt = done.AddHours(1);
            var invoice = new Invoice
            {
                TicketId = ticket.Id, WorkOrderId = wo.Id, QuotationId = chosen.Id, SupplierId = supplier.Id,
                InvoiceNumber = $"DEMO-{invoiceNo}", PreTaxAmount = preTax, VatAmount = vat, Amount = preTax + vat,
                VariancePercent = Math.Round((preTax + vat - chosen.Total) / chosen.Total * 100m, 2), VarianceReason = s.VarianceReason,
                Status = status, ImageUrl = "/img/company-logo.png", CreatedById = maint.Id, CreatedAt = invoiceAt,
                ApprovedById = status is InvoiceStatus.Approved or InvoiceStatus.Paid ? ops.Id : null,
                ApprovedAt = status is InvoiceStatus.Approved or InvoiceStatus.Paid ? invoiceAt.AddHours(5) : null,
                PaidById = status == InvoiceStatus.Paid ? ops.Id : null,
                PaidAt = status == InvoiceStatus.Paid ? invoiceAt.AddDays(3) : null
            };
            db.Invoices.Add(invoice);
            await db.SaveChangesAsync();

            void Log(MaintenanceApprovalAction action, string actor, string role, DateTime at) =>
                db.MaintenanceApprovalLogs.Add(new MaintenanceApprovalLog { EntityType = MaintenanceApprovalEntity.Invoice, EntityId = invoice.Id, WorkOrderId = wo.Id,
                    Action = action, Amount = invoice.Amount, Reason = action == MaintenanceApprovalAction.Submitted ? s.VarianceReason : null, ActorUserId = actor, ActorRole = role, At = at });
            Log(MaintenanceApprovalAction.Submitted, maint.Id, nameof(UserRole.MaintenanceManager), invoiceAt);
            if (invoice.ApprovedAt is DateTime ap) Log(MaintenanceApprovalAction.Approved, ops.Id, nameof(UserRole.OperationsManager), ap);
            if (invoice.PaidAt is DateTime pd) Log(MaintenanceApprovalAction.Paid, ops.Id, nameof(UserRole.OperationsManager), pd);
        }
        await db.SaveChangesAsync();
    }
}
