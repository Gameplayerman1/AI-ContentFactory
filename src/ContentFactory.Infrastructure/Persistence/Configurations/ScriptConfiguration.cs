using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class ScriptConfiguration : IEntityTypeConfiguration<Script>
{
    private const int StatusMaxLength = 20;

    // SQLite perde il DateTimeKind in lettura: lo ripristiniamo a UTC.
    private static readonly ValueConverter<DateTime, DateTime> UtcConverter =
        new(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    public void Configure(EntityTypeBuilder<Script> builder)
    {
        builder.ToTable("Scripts");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.IdeaId).IsRequired();

        // FK senza navigation property; le idee non vengono cancellate.
        builder.HasOne<Idea>()
            .WithMany()
            .HasForeignKey(s => s.IdeaId)
            .OnDelete(DeleteBehavior.Restrict);

        // Collega lo script al job che lo ha generato (null per gli script manuali).
        // L'indice univoco impedisce due script per lo stesso job; SQLite ammette più NULL.
        builder.Property(s => s.SourceJobId);
        builder.HasIndex(s => s.SourceJobId).IsUnique();

        // Profilo visivo di origine: solo informativo, volutamente senza FK.
        builder.Property(s => s.VisualProfileId);

        // Snapshot del profilo visivo: owned type nella stessa tabella, nessuna chiave propria.
        // Tutte le colonne sono nullable: gli script senza profilo hanno Visual = null.
        builder.OwnsOne(s => s.Visual, visual =>
        {
            visual.Property(v => v.ProfileName)
                .HasColumnName("Visual_ProfileName")
                .HasMaxLength(VisualProfile.NameMaxLength)
                .IsRequired(false);

            visual.Property(v => v.Style)
                .HasColumnName("Visual_Style")
                .HasMaxLength(VisualProfile.DescriptorMaxLength)
                .IsRequired(false);

            visual.Property(v => v.Technique)
                .HasColumnName("Visual_Technique")
                .HasMaxLength(VisualProfile.DescriptorMaxLength)
                .IsRequired(false);

            visual.Property(v => v.Palette)
                .HasColumnName("Visual_Palette")
                .HasMaxLength(VisualProfile.DescriptorMaxLength)
                .IsRequired(false);

            visual.Property(v => v.Lighting)
                .HasColumnName("Visual_Lighting")
                .HasMaxLength(VisualProfile.DescriptorMaxLength)
                .IsRequired(false);

            visual.Property(v => v.NegativePrompt)
                .HasColumnName("Visual_NegativePrompt")
                .HasMaxLength(VisualProfile.NegativePromptMaxLength)
                .IsRequired(false);
        });

        builder.Property(s => s.Title)
            .IsRequired()
            .HasMaxLength(Script.TitleMaxLength);

        builder.Property(s => s.Hook)
            .IsRequired()
            .HasMaxLength(Script.HookMaxLength);

        builder.Property(s => s.Status)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(StatusMaxLength);

        builder.Property(s => s.CreatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        builder.Property(s => s.UpdatedAtUtc)
            .IsRequired()
            .HasConversion(UtcConverter);

        // Aggregato: le scene appartengono allo script e seguono la sua sorte.
        builder.HasMany(s => s.Scenes)
            .WithOne()
            .HasForeignKey(scene => scene.ScriptId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(s => s.Scenes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}