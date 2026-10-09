using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BranchAudit.Infrastructure.Persistence;

/// <summary>
/// Design-time-only factory for `dotnet ef migrations add`/`dotnet ef migrations remove`.
/// Without this, EF's tooling falls back to executing the WebApi's actual Program.cs top-level
/// statements up to (and including) `app.Build()` to discover the configured DbContext — but
/// Program.cs also runs `db.Database.MigrateAsync()` and `DbSeeder.SeedAsync()` between `Build()`
/// and `Run()`, which would execute for real against the live remote SQL Server configured in
/// appsettings.json just from generating a migration file. This factory short-circuits that
/// entirely: EF prefers an `IDesignTimeDbContextFactory` when one exists, so it never falls back
/// to running the app at all. The connection string below is never actually opened — scaffolding
/// a migration only diffs the compiled model against the last migration snapshot, it doesn't
/// need (or attempt) a live connection.
/// </summary>
public class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        optionsBuilder.UseSqlServer("Server=localhost;Database=BranchAuditDesignTimeOnly;Trusted_Connection=True;TrustServerCertificate=True;");
        return new ApplicationDbContext(optionsBuilder.Options);
    }
}
