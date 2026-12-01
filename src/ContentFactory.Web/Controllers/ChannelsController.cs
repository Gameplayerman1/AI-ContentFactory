using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Web.Helpers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

[NotFoundOnKeyNotFound]
public class ChannelsController : Controller
{
    private static readonly string[] FormFields =
    {
        nameof(Channel.Name), nameof(Channel.Platform), nameof(Channel.Niche),
        nameof(Channel.Tone), nameof(Channel.Language), nameof(Channel.Audience),
        nameof(Channel.Guidelines), nameof(Channel.AvoidTopics), nameof(Channel.DefaultFormatId)
    };

    private readonly ChannelService _channels;
    private readonly GenerationFormatService _formats;

    public ChannelsController(ChannelService channels, GenerationFormatService formats)
    {
        _channels = channels;
        _formats = formats;
    }

    public async Task<IActionResult> Index(CancellationToken ct)
        => View(await _channels.ListAsync(ct));

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken ct)
        => await FormViewAsync(new ChannelFormViewModel { Language = "it" }, storedFormatId: null, ct);

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ChannelFormViewModel model, CancellationToken ct)
    {
        if (model.Platform is null)
        {
            ModelState.AddModelError(nameof(model.Platform), "Seleziona una piattaforma.");
        }

        if (!ModelState.IsValid)
        {
            return await FormViewAsync(model, storedFormatId: null, ct);
        }

        try
        {
            var channel = await _channels.CreateAsync(
                model.Name, model.Platform!.Value, model.Niche, model.Tone, model.Language,
                EditorialFrom(model), ct);

            TempData["Message"] = $"Canale \"{channel.Name}\" creato.";
            return RedirectToAction(nameof(Index));
        }
        catch (ChannelValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return await FormViewAsync(model, storedFormatId: null, ct);
        }
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var channel = await _channels.GetAsync(id, ct);
        if (channel is null)
        {
            return NotFound();
        }

        return await FormViewAsync(new ChannelFormViewModel
        {
            Id = channel.Id,
            Name = channel.Name,
            Platform = channel.Platform,
            Niche = channel.Niche,
            Tone = channel.Tone,
            Language = channel.Language,
            Audience = channel.Audience,
            Guidelines = channel.Guidelines,
            AvoidTopics = channel.AvoidTopics,
            DefaultFormatId = channel.DefaultFormatId
        }, channel.DefaultFormatId, ct);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ChannelFormViewModel model, CancellationToken ct)
    {
        model.Id = id;

        if (!ModelState.IsValid)
        {
            return await RedisplayEditAsync(id, model, ct);
        }

        try
        {
            var channel = await _channels.UpdateAsync(
                id, model.Name, model.Niche, model.Tone, model.Language, EditorialFrom(model), ct);

            TempData["Message"] = $"Canale \"{channel.Name}\" aggiornato.";
            return RedirectToAction(nameof(Index));
        }
        catch (ChannelValidationException ex)
        {
            ModelState.AddDomainError(ex.Field, ex.Message, FormFields);
            return await RedisplayEditAsync(id, model, ct);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool isActive, CancellationToken ct)
    {
        var channel = await _channels.SetActiveAsync(id, isActive, ct);

        TempData["Message"] = $"Canale \"{channel.Name}\" {(channel.IsActive ? "attivato" : "disattivato")}.";
        return RedirectToAction(nameof(Index));
    }

    // La form invia sempre i tre campi (precompilati in modifica): un campo vuoto significa "nessuna indicazione".
    private static ChannelEditorialSettings EditorialFrom(ChannelFormViewModel model)
        => new(model.Audience, model.Guidelines, model.AvoidTopics, model.DefaultFormatId);

    // Il formato già salvato è quello del canale nel database, non quello inviato dal form.
    private async Task<IActionResult> RedisplayEditAsync(int id, ChannelFormViewModel model, CancellationToken ct)
    {
        var stored = await _channels.GetAsync(id, ct);
        if (stored is null)
        {
            return NotFound();
        }

        return await FormViewAsync(model, stored.DefaultFormatId, ct);
    }

    /// <summary>
    /// Prepara la form con i soli formati attivi. Se il formato già salvato sul canale non è più utilizzabile
    /// lo aggiunge come voce selezionabile e segnalata, senza sostituirlo.
    /// </summary>
    private async Task<IActionResult> FormViewAsync(
        ChannelFormViewModel model, int? storedFormatId, CancellationToken ct)
    {
        var all = await _formats.ListAsync(ct);

        model.FormatOptions = all
            .Where(f => f.IsActive)
            .Select(f => new FormatOption(f.Id, f.Name))
            .ToList();

        model.UnusableStoredFormat = null;

        if (storedFormatId is { } id && model.FormatOptions.All(o => o.Id != id))
        {
            var stored = all.FirstOrDefault(f => f.Id == id);
            model.UnusableStoredFormat = stored is null
                ? new FormatOption(id, $"Formato {id} (non trovato)")
                : new FormatOption(id, $"{stored.Name} (disattivato)");
        }

        return View("Form", model);
    }
}
