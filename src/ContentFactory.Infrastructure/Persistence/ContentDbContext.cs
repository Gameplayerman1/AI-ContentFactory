using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using Microsoft.EntityFrameworkCore;

namespace ContentFactory.Infrastructure.Persistence;

public class ContentDbContext : DbContext
{
    public ContentDbContext(DbContextOptions<ContentDbContext> options)
        : base(options)
    {
    }

    public DbSet<Channel> Channels => Set<Channel>();

    public DbSet<Idea> Ideas => Set<Idea>();

    public DbSet<Script> Scripts => Set<Script>();

    public DbSet<PipelineJob> PipelineJobs => Set<PipelineJob>();

    public DbSet<VisualProfile> VisualProfiles => Set<VisualProfile>();

    public DbSet<GenerationFormat> GenerationFormats => Set<GenerationFormat>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ContentDbContext).Assembly);
    }
}