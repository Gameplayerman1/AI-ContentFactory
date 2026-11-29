using ContentFactory.Core.Formats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class GenerationFormatConfiguration : IEntityTypeConfiguration<GenerationFormat>
{
    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public void Configure(EntityTypeBuilder<GenerationFormat> builder)
    {
        builder.ToTable("GenerationFormats");

        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedOnAdd();

        builder.Property(f => f.Name)
            .IsRequired()
            .HasMaxLength(GenerationFormat.NameMaxLength)
            .UseCollation("NOCASE");

        builder.HasIndex(f => f.Name).IsUnique();

        builder.Property(f => f.MinScenes).IsRequired();
        builder.Property(f => f.MaxScenes).IsRequired();
        builder.Property(f => f.MinSceneSeconds).IsRequired();
        builder.Property(f => f.MaxSceneSeconds).IsRequired();
        builder.Property(f => f.MaxTotalSeconds).IsRequired();
        builder.Property(f => f.HookTargetSeconds).IsRequired();

        builder.Property(f => f.Instructions)
            .IsRequired()
            .HasMaxLength(GenerationFormat.InstructionsMaxLength);

        builder.Property(f => f.IsActive).IsRequired();

        builder.Property(f => f.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(f => f.UpdatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);
    }
}