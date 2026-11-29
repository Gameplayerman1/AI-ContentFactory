using ContentFactory.Core.Visuals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class VisualProfileConfiguration : IEntityTypeConfiguration<VisualProfile>
{
    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public void Configure(EntityTypeBuilder<VisualProfile> builder)
    {
        builder.ToTable("VisualProfiles");

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedOnAdd();

        builder.Property(p => p.Name)
            .IsRequired()
            .HasMaxLength(VisualProfile.NameMaxLength)
            .UseCollation("NOCASE");

        builder.HasIndex(p => p.Name).IsUnique();

        builder.Property(p => p.Style)
            .IsRequired()
            .HasMaxLength(VisualProfile.DescriptorMaxLength);

        builder.Property(p => p.Technique)
            .IsRequired()
            .HasMaxLength(VisualProfile.DescriptorMaxLength);

        builder.Property(p => p.Palette)
            .IsRequired()
            .HasMaxLength(VisualProfile.DescriptorMaxLength);

        builder.Property(p => p.Lighting)
            .IsRequired()
            .HasMaxLength(VisualProfile.DescriptorMaxLength);

        builder.Property(p => p.NegativePrompt)
            .IsRequired()
            .HasMaxLength(VisualProfile.NegativePromptMaxLength);

        builder.Property(p => p.IsActive).IsRequired();

        builder.Property(p => p.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(p => p.UpdatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);
    }
}