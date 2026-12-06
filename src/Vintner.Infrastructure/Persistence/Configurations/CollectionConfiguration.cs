using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vintner.Core.Library;

namespace Vintner.Infrastructure.Persistence.Configurations;

internal sealed class CollectionConfiguration : IEntityTypeConfiguration<GameCollection>
{
    public void Configure(EntityTypeBuilder<GameCollection> builder)
    {
        builder.ToTable("Collections");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Name).IsRequired().HasMaxLength(200);
        builder.Property(c => c.GameIds).HasConversion(new JsonColumnConverter<List<Guid>>(), new JsonColumnComparer<List<Guid>>()).IsRequired();
        builder.Property(c => c.Rule).HasConversion(new JsonColumnConverter<CollectionRule?>(), new JsonColumnComparer<CollectionRule?>());
        builder.Ignore(c => c.IsSmart);
    }
}
