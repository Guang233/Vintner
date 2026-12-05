using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vintner.Core.Games;
using Vintner.Core.Metadata;
using Vintner.Core.Steam;

namespace Vintner.Infrastructure.Persistence.Configurations;

internal sealed class GameConfiguration : IEntityTypeConfiguration<Game>
{
    private static PropertyBuilder<T> Json<T>(PropertyBuilder<T> property) =>
        property.HasConversion(new JsonColumnConverter<T>(), new JsonColumnComparer<T>());

    public void Configure(EntityTypeBuilder<Game> builder)
    {
        builder.ToTable("Games");
        builder.HasKey(g => g.Id);
        builder.Property(g => g.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(g => g.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(g => g.Title).IsRequired();
        builder.Property(g => g.InstallDirectory).IsRequired();
        builder.Property(g => g.Settings)
            .HasConversion(new LaunchSettingsJsonConverter(), new LaunchSettingsComparer())
            .IsRequired();

        builder.Property(g => g.MetadataStatus).HasConversion<string>().HasMaxLength(16);
        builder.Property(g => g.PlaytimeMode).HasConversion<string>().HasMaxLength(16);
        builder.Property(g => g.IsInstalled).HasDefaultValue(true).HasSentinel(true);
        builder.HasIndex(g => g.SteamAppId);
        Json(builder.Property(g => g.Developers)).IsRequired();
        Json(builder.Property(g => g.Publishers)).IsRequired();
        Json(builder.Property(g => g.Tags)).IsRequired();
        Json(builder.Property(g => g.LockedFields)).IsRequired();
        Json(builder.Property(g => g.Screenshots)).IsRequired();
        Json(builder.Property(g => g.Cover));
        Json(builder.Property(g => g.Hero));
        Json(builder.Property(g => g.Logo));

        builder.Ignore(g => g.EffectiveSortTitle);
        builder.Ignore(g => g.EffectiveLastPlayedAt);
        builder.Ignore(g => g.DefaultProfile);

        builder.HasMany(g => g.LaunchProfiles)
            .WithOne()
            .HasForeignKey(p => p.GameId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class MetadataLinkConfiguration : IEntityTypeConfiguration<MetadataLink>
{
    public void Configure(EntityTypeBuilder<MetadataLink> builder)
    {
        builder.ToTable("MetadataLinks");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Provider).HasConversion<string>().HasMaxLength(16);
        builder.Property(l => l.ExternalId).IsRequired();
        builder.HasIndex(l => new { l.GameId, l.Provider }).IsUnique();
        builder.HasOne<Game>()
            .WithMany()
            .HasForeignKey(l => l.GameId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class LaunchProfileConfiguration : IEntityTypeConfiguration<LaunchProfile>
{
    public void Configure(EntityTypeBuilder<LaunchProfile> builder)
    {
        builder.ToTable("LaunchProfiles");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Executable).IsRequired();
        builder.Property(p => p.Settings)
            .HasConversion(new LaunchSettingsJsonConverter(), new LaunchSettingsComparer())
            .IsRequired();
        builder.HasIndex(p => p.GameId);
    }
}

internal sealed class PlaySessionConfiguration : IEntityTypeConfiguration<PlaySession>
{
    public void Configure(EntityTypeBuilder<PlaySession> builder)
    {
        builder.ToTable("PlaySessions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Source).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.State).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.TrackingMethod).HasMaxLength(32);
        builder.HasOne<Game>()
            .WithMany()
            .HasForeignKey(s => s.GameId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.GameId, s.StartedAt });
        builder.HasIndex(s => s.State);
    }
}

internal sealed class SteamPlaytimeSnapshotConfiguration : IEntityTypeConfiguration<SteamPlaytimeSnapshot>
{
    public void Configure(EntityTypeBuilder<SteamPlaytimeSnapshot> builder)
    {
        builder.ToTable("SteamPlaytimeSnapshots");
        builder.HasKey(s => s.Id);
        builder.HasIndex(s => new { s.AccountId, s.AppId, s.CapturedAt });
    }
}
