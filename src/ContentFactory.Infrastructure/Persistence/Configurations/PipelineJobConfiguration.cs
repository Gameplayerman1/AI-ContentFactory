using ContentFactory.Core.Pipeline;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class PipelineJobConfiguration : IEntityTypeConfiguration<PipelineJob>
{
    private const int EnumMaxLength = 20;

    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private static readonly ValueConverter<DateTime?, DateTime?> NullableUtcConverter =
        new(v => v, v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

    public void Configure(EntityTypeBuilder<PipelineJob> builder)
    {
        builder.ToTable("PipelineJobs");

        builder.HasKey(j => j.Id);

        builder.Property(j => j.Type)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(EnumMaxLength);

        // Id dell'entità su cui lavora il job: dipende dal tipo, quindi nessuna FK.
        builder.Property(j => j.TargetId).IsRequired();

        builder.Property(j => j.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(EnumMaxLength);

        builder.Property(j => j.ResultId);

        builder.Property(j => j.Error).HasMaxLength(PipelineJob.ErrorMaxLength);

        builder.Property(j => j.Attempts).IsRequired();

        builder.Property(j => j.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(j => j.StartedAtUtc).HasConversion(NullableUtcConverter);
        builder.Property(j => j.FinishedAtUtc).HasConversion(NullableUtcConverter);

        // Prelievo del prossimo job Pending ed elenco per stato.
        builder.HasIndex(j => new { j.Status, j.CreatedAtUtc });

        // Rete di sicurezza: un solo job attivo per tipo e target.
        builder.HasIndex(j => new { j.Type, j.TargetId })
            .IsUnique()
            .HasFilter("\"Status\" IN ('Pending', 'Running')")
            .HasDatabaseName("IX_PipelineJobs_Active_Type_TargetId");
    }
}