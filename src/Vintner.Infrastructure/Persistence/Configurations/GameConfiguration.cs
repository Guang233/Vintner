using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vintner.Core.Games;

namespace Vintner.Infrastructure.Persistence.Configurations;

internal sealed class GameConfiguration : IEntityTypeConfiguration<Game>
{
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

        builder.Ignore(g => g.EffectiveSortTitle);
        builder.Ignore(g => g.DefaultProfile);

        builder.HasMany(g => g.LaunchProfiles)
            .WithOne()
            .HasForeignKey(p => p.GameId)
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
