using ContentFactory.Core.Pipeline;
using ContentFactory.Web.Helpers;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class ScriptGenerationController : Controller
{
    private readonly JobService _jobs;

    public ScriptGenerationController(JobService jobs)
    {
        _jobs = jobs;
    }

    // Accoda il job: la generazione avviene in background (JobRunnerService).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Generate(int ideaId, CancellationToken ct)
    {
        try
        {
            var job = await _jobs.EnqueueGenerateScriptAsync(ideaId, ct);

            TempData["Message"] = "Generazione accodata.";
            return RedirectToAction("Details", "Jobs", new { id = job.Id });
        }
        catch (JobValidationException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToAction("Index", "Scripts", new { ideaId });
        }
    }
}