using Microsoft.EntityFrameworkCore;
using Vintner.Core.Games;
using Vintner.Core.Library;
using Vintner.Core.Metadata;
using Vintner.Core.Prefixes;
using Vintner.Core.Steam;

namespace Vintner.Infrastructure.Persistence;

/// <summary>Main SQLite database (docs/03-data-model.md).</summary>
public sealed class VintnerDbContext(DbContextOptions<VintnerDbContext> options) : DbContext(options)
{
    public DbSet<Game> Games => Set<Game>();

    public DbSet<LaunchProfile> LaunchProfiles => Set<LaunchProfile>();

    public DbSet<PlaySession> PlaySessions => Set<PlaySession>();

    public DbSet<Prefix> Prefixes => Set<Prefix>();

    public DbSet<GameCollection> Collections => Set<GameCollection>();

    public DbSet<MetadataLink> MetadataLinks => Set<MetadataLink>();

    public DbSet<SteamPlaytimeSnapshot> SteamPlaytimeSnapshots => Set<SteamPlaytimeSnapshot>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UnixMillisecondsConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VintnerDbContext).Assembly);
    }
}
