using ContentFactory.Core.Visuals;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class VisualProfilesController : Controller
{
    private static readonly string[] FormFields =
    {
        nameof(VisualProfile.Name), nameof(VisualProfile.Style), nameof(VisualProfile.Technique),
        nameof(VisualProfile.Palette), nameof(VisualProfile.Lighting), nameof(VisualProfile.NegativePrompt)
    };

    private readonly VisualProfileService _profiles;

    public VisualProfilesController(VisualProfileService profiles)
    {
        _profiles = profiles;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await _profiles.ListAsync(ct));

    [HttpGet]
    public IActionResult Create()
        => View("Form", new VisualProfileFormViewModel());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(VisualProfileFormViewModel model, CancellationToken ct)
    {
        try
        {
            var profile = await _profiles.CreateAsync(
                model.Name, model.Style, model.Technique, model.Palette, model.Lighting, model.NegativePrompt, ct);

            TempData["Message"] = $"Profilo \"{profile.Name}\" creato.";
            return RedirectToAction(nameof(Index));
        }
        catch (VisualProfileValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var profile = await _profiles.GetAsync(id, ct);
        if (profile is null)
        {
            return NotFound();
        }

        return View("Form", new VisualProfileFormViewModel
        {
            Id = profile.Id,
            Name = profile.Name,
            Style = profile.Style,
            Technique = profile.Technique,
            Palette = profile.Palette,
            Lighting = profile.Lighting,
            NegativePrompt = profile.NegativePrompt
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, VisualProfileFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        try
        {
            var profile = await _profiles.UpdateAsync(
                id, model.Name, model.Style, model.Technique, model.Palette, model.Lighting, model.NegativePrompt, ct);

            TempData["Message"] = $"Profilo \"{profile.Name}\" aggiornato.";
            return RedirectToAction(nameof(Index));
        }
        catch (VisualProfileValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return View("Form", model);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct)
    {
        var profile = await _profiles.SetActiveAsync(id, isActive, ct);

        TempData["Message"] = $"Profilo \"{profile.Name}\" {(profile.IsActive ? "attivato" : "disattivato")}.";
        return RedirectToAction(nameof(Index));
    }
}