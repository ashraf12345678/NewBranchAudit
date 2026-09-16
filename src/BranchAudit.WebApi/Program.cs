using BranchAudit.Application;
using BranchAudit.Domain.Enums;
using BranchAudit.Infrastructure;
using BranchAudit.Infrastructure.Identity;
using BranchAudit.Infrastructure.Persistence;
using BranchAudit.WebApi.Authorization;
using BranchAudit.WebApi.Persistence;
using BranchAudit.WebApi.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------- Services ----------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// MVC (Controllers + Views) + Identity عن طريق Cookie Authentication (مؤقتًا لحد ما نعمل مشروع Angular منفصل)
builder.Services.AddControllersWithViews();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});

// Data Scope: IBranchAccessService (see Services/IBranchAccessService.cs) — needs
// IHttpContextAccessor, registered defensively here (idempotent; AddInfrastructure may or may
// not already register it for CurrentUserService).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IBranchAccessService, BranchAccessService>();

// Authorization: named policies (Authorization/Policies.cs) express "what actions a role may
// perform", kept separate from Data Scope above ("which branch data"). Resource controllers
// declare [Authorize(Policy = Policies.X)] against these instead of repeating role lists.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.ViewTickets, p => p.RequireRole(nameof(UserRole.BranchManager), nameof(UserRole.QualityManager)));
    // 2026-09-15: BranchManager can only resolve a ticket (hand it to QualityManager); only
    // QualityManager can validate it — approve (close) or reject (reopen). Replaces the old
    // single CloseTickets policy that let BranchManager close directly.
    options.AddPolicy(Policies.ResolveTickets, p => p.RequireRole(nameof(UserRole.BranchManager)));
    options.AddPolicy(Policies.ValidateTickets, p => p.RequireRole(nameof(UserRole.QualityManager)));
    // 2026-09-15, later same day: manual ticket creation entry point for the Branch Manager's
    // home dashboard quick action.
    options.AddPolicy(Policies.CreateTickets, p => p.RequireRole(nameof(UserRole.BranchManager)));
    options.AddPolicy(Policies.SubmitVisits, p => p.RequireRole(nameof(UserRole.Supervisor)));
    options.AddPolicy(Policies.ViewAnyVisit, p => p.RequireRole(nameof(UserRole.QualityManager)));
    options.AddPolicy(Policies.ManageBranches, p => p.RequireRole(nameof(UserRole.QualityManager)));
    options.AddPolicy(Policies.ManageSupervisors, p => p.RequireRole(nameof(UserRole.QualityManager)));
    options.AddPolicy(Policies.ManageEmployees, p => p.RequireRole(nameof(UserRole.QualityManager)));
    options.AddPolicy(Policies.ManageTemplates, p => p.RequireRole(nameof(UserRole.QualityManager)));
    options.AddPolicy(Policies.ViewDashboard, p => p.RequireRole(nameof(UserRole.QualityManager)));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ---------- Migration + Seed تلقائي وقت التشغيل ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(scope.ServiceProvider);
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

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
