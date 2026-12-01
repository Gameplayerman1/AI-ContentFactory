using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Visuals;
using ContentFactory.Infrastructure.Images;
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
    private readonly ScriptVisualService _visual;
    private readonly VisualProfileService _profiles;
    private readonly ComfyUiOptions _imageOptions;

    public ScriptsController(
        ScriptService scripts, IdeaService ideas, ScriptVisualService visual,
        VisualProfileService profiles, ComfyUiOptions imageOptions)
    {
        _scripts = scripts;
        _ideas = ideas;
        _visual = visual;
        _profiles = profiles;
        _imageOptions = imageOptions;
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

        return View(new ScriptDetailsViewModel(
            script, idea, SceneImageFiles.GetGenerated(_imageOptions, script), await BuildVisualInfoAsync(script, ct)));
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

    // Assegna un profilo (o riapplica quello corrente, rifacendo la copia). La regola "solo se non approvato"
    // e il rifiuto dei profili disattivati sono di ScriptVisualService.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetVisualProfile(int id, int? visualProfileId, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        if (visualProfileId is null)
        {
            TempData["Error"] = "Seleziona un profilo visivo.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var previousProfileId = script.VisualProfileId;

        try
        {
            var updated = await _visual.SetVisualProfileAsync(id, visualProfileId, ct);
            var name = updated.Visual!.ProfileName;

            TempData["Message"] = previousProfileId == visualProfileId
                ? $"Profilo visivo \"{name}\" riapplicato: la copia nello script è stata aggiornata."
                : $"Profilo visivo \"{name}\" assegnato.";
        }
        catch (ScriptValidationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearVisualProfile(int id, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(id, ct);
        if (script is null)
        {
            return NotFound();
        }

        var hadProfile = script.Visual is not null || script.VisualProfileId is not null;

        try
        {
            await _visual.SetVisualProfileAsync(id, null, ct);
            TempData["Message"] = hadProfile ? "Profilo visivo rimosso." : "Lo script non ha un profilo visivo.";
        }
        catch (ScriptValidationException ex)
        {
            TempData["Error"] = ex.Message;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    /// <summary>
    /// Profili selezionabili (solo attivi) e stato della copia salvata nello script rispetto al profilo di origine.
    /// Non modifica nulla: la copia resta quella salvata anche se il profilo cambia o viene disattivato.
    /// </summary>
    private async Task<ScriptVisualInfo> BuildVisualInfoAsync(Script script, CancellationToken ct)
    {
        var profiles = await _profiles.ListAsync(ct);
        var available = profiles.Where(p => p.IsActive).ToList();

        var source = script.VisualProfileId is { } sourceId
            ? profiles.FirstOrDefault(p => p.Id == sourceId)
            : null;

        ScriptVisualState state;
        if (script.Visual is null)
        {
            state = ScriptVisualState.NoProfile;
        }
        else if (source is null)
        {
            state = ScriptVisualState.ProfileNotFound;
        }
        else if (!source.IsActive)
        {
            state = ScriptVisualState.ProfileDeactivated;
        }
        else
        {
            // Confronto per valore: la copia salvata contro il profilo com'è ora.
            state = VisualSnapshot.From(source) == script.Visual
                ? ScriptVisualState.UpToDate
                : ScriptVisualState.ProfileChanged;
        }

        var canEdit = script.Status != ScriptStatus.Approved;
        var canReapply = canEdit && (state == ScriptVisualState.UpToDate || state == ScriptVisualState.ProfileChanged);

        return new ScriptVisualInfo(
            state,
            canEdit,
            canReapply,
            ShowApprovalReminder: canEdit && state == ScriptVisualState.NoProfile && script.Scenes.Count > 0,
            available,
            PreselectedProfileId: source is { IsActive: true } ? source.Id : null);
    }

    private IActionResult RedirectApproved(int id)
    {
        TempData["Error"] = "Uno script approvato non può essere modificato: riportalo prima in bozza.";
        return RedirectToAction(nameof(Details), new { id });
    }
}