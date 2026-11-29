using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class ChannelConfiguration : IEntityTypeConfiguration<Channel>
{
    private const int PlatformMaxLength = 20;

    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public void Configure(EntityTypeBuilder<Channel> builder)
    {
        builder.ToTable("Channels");

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedOnAdd();

        builder.Property(c => c.Name)
            .IsRequired()
            .HasMaxLength(Channel.NameMaxLength)
            .UseCollation("NOCASE");

        builder.Property(c => c.Platform)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(PlatformMaxLength);

        // Nome univoco per piattaforma (confronto NOCASE ereditato dalla colonna Name).
        builder.HasIndex(c => new { c.Platform, c.Name }).IsUnique();

        builder.Property(c => c.Niche)
            .IsRequired()
            .HasMaxLength(Channel.NicheMaxLength);

        builder.Property(c => c.Tone)
            .IsRequired()
            .HasMaxLength(Channel.ToneMaxLength);

        builder.Property(c => c.Language)
            .IsRequired()
            .HasMaxLength(Channel.LanguageMaxLength);

        // Contesto editoriale (facoltativo: stringhe vuote se non impostato).
        builder.Property(c => c.Audience)
            .IsRequired()
            .HasMaxLength(Channel.AudienceMaxLength);

        builder.Property(c => c.Guidelines)
            .IsRequired()
            .HasMaxLength(Channel.GuidelinesMaxLength);

        builder.Property(c => c.AvoidTopics)
            .IsRequired()
            .HasMaxLength(Channel.AvoidTopicsMaxLength);

        // Formato predefinito: relazione opzionale, senza navigation.
        // Restrict: un formato usato da un canale non può essere eliminato.
        builder.Property(c => c.DefaultFormatId);

        builder.HasOne<GenerationFormat>()
            .WithMany()
            .HasForeignKey(c => c.DefaultFormatId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(c => c.IsActive).IsRequired();

        builder.Property(c => c.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(c => c.UpdatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);
    }
}