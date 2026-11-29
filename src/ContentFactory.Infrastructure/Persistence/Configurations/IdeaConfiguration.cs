using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class IdeaConfiguration : IEntityTypeConfiguration<Idea>
{
    private const int StatusMaxLength = 20;

    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public void Configure(EntityTypeBuilder<Idea> builder)
    {
        builder.ToTable("Ideas");

        builder.HasKey(i => i.Id);

        builder.Property(i => i.ChannelId).IsRequired();

        // FK senza navigation property; i canali non vengono cancellati.
        builder.HasOne<Channel>()
            .WithMany()
            .HasForeignKey(i => i.ChannelId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(i => i.Title)
            .IsRequired()
            .HasMaxLength(Idea.TitleMaxLength);

        builder.Property(i => i.Description)
            .IsRequired()
            .HasMaxLength(Idea.DescriptionMaxLength);

        builder.Property(i => i.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(StatusMaxLength);

        builder.HasIndex(i => new { i.ChannelId, i.Status });

        builder.Property(i => i.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(i => i.UpdatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);
    }
}