using ContentFactory.Core.Formats;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

// Nessuna azione di eliminazione: i formati si disattivano soltanto.
[NotFoundOnKeyNotFound]
public class GenerationFormatsController : Controller
{
    private static readonly string[] FormFields =
    {
        nameof(GenerationFormat.Name), nameof(GenerationFormat.MinScenes), nameof(GenerationFormat.MaxScenes),
        nameof(GenerationFormat.MinSceneSeconds), nameof(GenerationFormat.MaxSceneSeconds),
        nameof(GenerationFormat.MaxTotalSeconds), nameof(GenerationFormat.HookTargetSeconds),
        nameof(GenerationFormat.Instructions)
    };

    private readonly GenerationFormatService _formats;

    public GenerationFormatsController(GenerationFormatService formats)
    {
        _formats = formats;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await _formats.ListAsync(ct));

    public async Task<IActionResult> Details(int id, CancellationToken ct)
    {
        var format = await _formats.GetAsync(id, ct);
        if (format is null)
        {
            return NotFound();
        }

        return View(format);
    }

    // I valori iniziali sono quelli del formato di sistema: così non vengono duplicati qui.
    [HttpGet]
    public IActionResult Create()
    {
        var d = GenerationFormat.Default;

        return View("Form", new GenerationFormatFormViewModel
        {
            MinScenes = d.MinScenes,
            MaxScenes = d.MaxScenes,
            MinSceneSeconds = d.MinSceneSeconds,
            MaxSceneSeconds = d.MaxSceneSeconds,
            MaxTotalSeconds = d.MaxTotalSeconds,
            HookTargetSeconds = d.HookTargetSeconds
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(GenerationFormatFormViewModel model, CancellationToken ct)
    {
        if (!HasAllNumbers(model))
        {
            return View("Form", model);
        }

        try
        {
            var format = await _formats.CreateAsync(
                model.Name, model.MinScenes!.Value, model.MaxScenes!.Value,
                model.MinSceneSeconds!.Value, model.MaxSceneSeconds!.Value,
                model.MaxTotalSeconds!.Value, model.HookTargetSeconds!.Value, model.Instructions, ct);

            TempData["Message"] = $"Formato \"{format.Name}\" creato.";
            return RedirectToAction(nameof(Index));
        }
        catch (GenerationFormatValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var format = await _formats.GetAsync(id, ct);
        if (format is null)
        {
            return NotFound();
        }

        return View("Form", new GenerationFormatFormViewModel
        {
            Id = format.Id,
            Name = format.Name,
            MinScenes = format.MinScenes,
            MaxScenes = format.MaxScenes,
            MinSceneSeconds = format.MinSceneSeconds,
            MaxSceneSeconds = format.MaxSceneSeconds,
            MaxTotalSeconds = format.MaxTotalSeconds,
            HookTargetSeconds = format.HookTargetSeconds,
            Instructions = format.Instructions
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, GenerationFormatFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        if (!HasAllNumbers(model))
        {
            return View("Form", model);
        }

        try
        {
            var format = await _formats.UpdateAsync(
                id, model.Name, model.MinScenes!.Value, model.MaxScenes!.Value,
                model.MinSceneSeconds!.Value, model.MaxSceneSeconds!.Value,
                model.MaxTotalSeconds!.Value, model.HookTargetSeconds!.Value, model.Instructions, ct);

            TempData["Message"] = $"Formato \"{format.Name}\" aggiornato.";
            return RedirectToAction(nameof(Index));
        }
        catch (GenerationFormatValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct)
    {
        var format = await _formats.SetActiveAsync(id, isActive, ct);

        TempData["Message"] = $"Formato \"{format.Name}\" {(format.IsActive ? "attivato" : "disattivato")}.";
        return RedirectToAction(nameof(Index));
    }

    // Un campo numerico vuoto (null) non ha un valore predefinito sensato: si segnala sul campo.
    // I valori non numerici sono già segnalati dal model binder.
    private bool HasAllNumbers(GenerationFormatFormViewModel model)
    {
        var required = new (string Field, int? Value)[]
        {
            (nameof(model.MinScenes), model.MinScenes),
            (nameof(model.MaxScenes), model.MaxScenes),
            (nameof(model.MinSceneSeconds), model.MinSceneSeconds),
            (nameof(model.MaxSceneSeconds), model.MaxSceneSeconds),
            (nameof(model.MaxTotalSeconds), model.MaxTotalSeconds),
            (nameof(model.HookTargetSeconds), model.HookTargetSeconds)
        };

        foreach (var (field, value) in required)
        {
            var alreadyReported = ModelState.TryGetValue(field, out var entry) && entry.Errors.Count > 0;
            if (value is null && !alreadyReported)
            {
                ModelState.AddModelError(field, "Inserisci un numero.");
            }
        }

        return ModelState.IsValid;
    }
}
