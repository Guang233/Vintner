using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vintner.Core.Games;
using Vintner.Core.Prefixes;

namespace Vintner.Infrastructure.Persistence.Configurations;

internal sealed class PrefixConfiguration : IEntityTypeConfiguration<Prefix>
{
    public void Configure(EntityTypeBuilder<Prefix> builder)
    {
        builder.ToTable("Prefixes");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Name).IsRequired();
        builder.Property(p => p.Path).IsRequired();
        builder.Property(p => p.RunnerType).HasConversion<string>().HasMaxLength(16);
        builder.Property(p => p.RunnerRef).IsRequired();
        builder.Property(p => p.Settings)
            .HasConversion(new LaunchSettingsJsonConverter(), new LaunchSettingsComparer())
            .IsRequired();
        builder.Ignore(p => p.ParsedRunnerRef);
        builder.Property(p => p.TemplateId).HasMaxLength(32);
        builder.Property(p => p.InstalledFonts).HasConversion(new JsonColumnConverter<List<string>>(), new JsonColumnComparer<List<string>>()).IsRequired();
        builder.Property(p => p.FontReplacements)
            .HasConversion(new JsonColumnConverter<Dictionary<string, string>>(), new JsonColumnComparer<Dictionary<string, string>>())
            .IsRequired();
        builder.Property(p => p.Components)
            .HasConversion(new JsonColumnConverter<List<Core.Runners.PrefixComponent>>(), new JsonColumnComparer<List<Core.Runners.PrefixComponent>>())
            .IsRequired();
        builder.HasIndex(p => p.OwnerGameId);

        // Games keep working (a new dedicated prefix is created) if their prefix record is removed.
        builder.HasMany<Game>()
            .WithOne()
            .HasForeignKey(g => g.PrefixId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
