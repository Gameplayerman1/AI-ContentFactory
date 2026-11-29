using ContentFactory.Core.Pipeline;
using ContentFactory.Web.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class VideoGenerationController : Controller
{
    private readonly JobService _jobs;

    public VideoGenerationController(JobService jobs)
    {
        _jobs = jobs;
    }

    // Accoda il job: il render avviene in background (JobRunnerService).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Generate(int scriptId, CancellationToken ct)
    {
        try
        {
            var job = await _jobs.EnqueueRenderVideoAsync(scriptId, ct);

            TempData["Message"] = "Generazione video accodata.";
            return RedirectToAction("Details", "Jobs", new { id = job.Id });
        }
        catch (JobValidationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction("Details", "Scripts", new { id = scriptId });
        }
    }
}