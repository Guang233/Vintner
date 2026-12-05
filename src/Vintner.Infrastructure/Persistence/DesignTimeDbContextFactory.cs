using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Vintner.Infrastructure.Persistence;

/// <summary>Used only by <c>dotnet ef</c> tooling to create migrations.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<VintnerDbContext>
{
    public VintnerDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<VintnerDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), "vintner-design.db")}")
            .Options;
        return new VintnerDbContext(options);
    }
}
