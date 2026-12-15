using ClaimSphere.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Tests.Helpers;

// Each test gets its own isolated EF Core InMemory database (unique name per call), so
// tests never see each other's data regardless of execution order/parallelism. InMemory
// is used instead of the real SQL Server container so this test project runs standalone
// (no Docker dependency) and fast; it's sufficient for the application-level validation
// logic under test here (ownership/inclusion checks), which isn't relational-constraint
// behavior. It does NOT enforce the real unique index on PolicyCoverage(PolicyId,
// CoverageType) — that guarantee is covered by the migration itself, not these tests.
public static class TestDb
{
    public static ApplicationDbContext Create()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        // EnsureCreated applies the model's seed data (HasData), e.g. the products' CoverageDefinitions.
        var context = new ApplicationDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }
}
