using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class ScriptsController : Controller
{
    private static readonly string[] FormFields = { nameof(Script.Title), nameof(Script.Hook) };

    private readonly ScriptService _scripts;
    private readonly IdeaService _ideas;

    public ScriptsController(ScriptService scripts, IdeaService ideas)
    {
        _scripts = scripts;
        _ideas = ideas;
    }

    public async Task<IActionResult> Index(int ideaId, CancellationToken ct)
    {
        var idea = await _ideas.GetAsync(ideaId, ct);
        if (idea is null)
        {
            return NotFound();
        }

        var scripts = await _scripts.ListByIdeaAsync(ideaId, ct);
        return View(new ScriptListViewModel(idea, scripts));
    }

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        var idea = await _ideas.GetAsync(script.IdeaId, ct);
        if (idea is null)
        {
            return NotFound();
        }

        return View(new ScriptDetailsViewModel(script, idea));
    }

    [HttpGet]
    public async Task<IActionResult> Create(int ideaId, CancellationToken ct)
    {
        if (await _ideas.GetAsync(ideaId, ct) is null)
        {
            return NotFound();
        }

        return View("Form", new ScriptFormViewModel { IdeaId = ideaId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ScriptFormViewModel model, CancellationToken ct)
    {
        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            var script = await _scripts.CreateAsync(
                model.IdeaId, model.Title, model.Hook, cancellationToken: ct);

            TempData["Message"] = "Script creato: aggiungi le scene.";
            return RedirectToAction(nameof(Scenes), new { id = script.Id });
        }
        catch (ScriptValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        if (script.Status == ScriptStatus.Approved)
        {
            return RedirectApproved(id);
        }

        return View("Form", new ScriptFormViewModel
        {
            Id = script.Id,
            IdeaId = script.IdeaId,
            Title = script.Title,
            Hook = script.Hook
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ScriptFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            return View("Form", model);
        }

        try
        {
            await _scripts.UpdateAsync(id, model.Title, model.Hook, ct);

            TempData["Message"] = "Script aggiornato.";
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (ScriptValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Scenes(int id, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        if (script.Status == ScriptStatus.Approved)
        {
            return RedirectApproved(id);
        }

        var model = new ScriptScenesViewModel
        {
            Id = script.Id,
            IdeaId = script.IdeaId,
            Title = script.Title,
            Scenes = script.Scenes.Select(s => new SceneRowViewModel
            {
                Narration = s.Narration,
                VisualDescription = s.VisualDescription,
                EstimatedDurationSeconds = s.EstimatedDurationSeconds
            }).ToList()
        };

        if (model.Scenes.Count == 0)
        {
            model.Scenes.Add(new SceneRowViewModel());
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Scenes(int id, ScriptScenesViewModel model, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            try
            {
                var scenes = model.Scenes
                    .Select(s => new SceneInput(
                        s.Narration ?? string.Empty,
                        s.VisualDescription ?? string.Empty,
                        s.EstimatedDurationSeconds))
                    .ToList();

                await _scripts.ReplaceScenesAsync(id, scenes, ct);

                TempData["Message"] = "Scene salvate.";
                return RedirectToAction(nameof(Details), new { id });
            }
            catch (ScriptValidationException ex)
            {
                ModelState.AddDomainError(ex.Field, ex.Message);
            }
        }

        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        model.Id = id;
        model.IdeaId = script.IdeaId;
        model.Title = script.Title;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetStatus(int id, ScriptStatus status, CancellationToken ct)
    {
        try
        {
            await _scripts.SetStatusAsync(id, status, ct);
            TempData["Message"] = $"Stato aggiornato: {StatusLabels.Name(status)}.";
        }
        catch (ScriptValidationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    private IActionResult RedirectApproved(int id)
    {
        TempData["Error"] = "Uno script approvato non può essere modificato: riportalo prima in bozza.";
        return RedirectToAction(nameof(Details), new { id });
    }
}