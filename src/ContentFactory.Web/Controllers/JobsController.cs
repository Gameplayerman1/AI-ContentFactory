using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Video;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class JobsController : Controller
{
    private readonly JobService _jobs;
    private readonly IdeaService _ideas;
    private readonly ScriptService _scripts;
    private readonly VideoOptions _videoOptions;

    public JobsController(JobService jobs, IdeaService ideas, ScriptService scripts, VideoOptions videoOptions)
    {
        _jobs = jobs;
        _ideas = ideas;
        _scripts = scripts;
        _videoOptions = videoOptions;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await _jobs.ListRecentAsync(50, ct));

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var job = await _jobs.GetAsync(id, ct);
        if (job is null)
        {
            return NotFound();
        }

        return job.Type is JobType.RenderVideo or JobType.GenerateImages
            ? View(new JobDetailsViewModel(job, null, await _scripts.GetAsync(job.TargetId, ct)))
            : View(new JobDetailsViewModel(job, await _ideas.GetAsync(job.TargetId, ct)));
    }

    // Percorso derivato dall'id del job: nessun percorso arbitrario del filesystem.
    public async Task<IActionResult> Video(int id, CancellationToken ct)
    {
        var job = await _jobs.GetAsync(id, ct);
        if (job is not { Type: JobType.RenderVideo, Status: JobStatus.Succeeded })
        {
            return NotFound();
        }

        var path = _videoOptions.OutputPathFor(job.Id);
        if (!System.IO.File.Exists(path))
        {
            return NotFound();
        }

        return PhysicalFile(path, "video/mp4", $"video-{job.Id}.mp4", enableRangeProcessing: true);
    }
}