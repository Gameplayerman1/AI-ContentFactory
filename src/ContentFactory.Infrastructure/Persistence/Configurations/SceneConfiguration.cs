using ContentFactory.Core.Scripting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ContentFactory.Infrastructure.Persistence.Configurations;

internal sealed class SceneConfiguration : IEntityTypeConfiguration<Scene>
{
    public void Configure(EntityTypeBuilder<Scene> builder)
    {
        builder.ToTable("Scenes");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.ScriptId).IsRequired();
        builder.Property(s => s.Order).IsRequired();

        // La relazione con Script è configurata in ScriptConfiguration.
        builder.HasIndex(s => new { s.ScriptId, s.Order }).IsUnique();

        builder.Property(s => s.Narration)
            .IsRequired()
            .HasMaxLength(Scene.NarrationMaxLength);

        builder.Property(s => s.VisualDescription)
            .IsRequired()
            .HasMaxLength(Scene.VisualDescriptionMaxLength);

        builder.Property(s => s.EstimatedDurationSeconds).IsRequired();
    }
}