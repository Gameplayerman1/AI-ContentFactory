using ContentFactory.Core.Channels;
using ContentFactory.Core.Formats;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ContentFactory.Tests.Controllers;

public class ChannelsControllerTests
{
    private readonly FakeChannelStore _channelStore = new();
    private readonly FakeGenerationFormatStore _formatStore = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly ChannelService _channels;
    private readonly ChannelsController _controller;

    public ChannelsControllerTests()
    {
        _channels = new ChannelService(_channelStore, _formatStore, _time);
        _controller = new ChannelsController(_channels, new GenerationFormatService(_formatStore, _time))
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider())
        };
    }

    private async Task<GenerationFormat> AddFormatAsync(string name, bool isActive = true)
    {
        var format = new GenerationFormat(name, 2, 3, 3, 10, 30, 0, string.Empty, _time.Now);
        if (!isActive)
        {
            format.SetActive(false, _time.Now);
        }

        await _formatStore.AddAsync(format);
        return format;
    }

    private static ChannelFormViewModel Model(
        string name = "Nuovo", int? formatId = null,
        string? audience = null, string? guidelines = null, string? avoidTopics = null) => new()
    {
        Name = name,
        Platform = ChannelPlatform.YouTube,
        Niche = "Tech",
        Tone = null,
        Language = "it",
        Audience = audience,
        Guidelines = guidelines,
        AvoidTopics = avoidTopics,
        DefaultFormatId = formatId
    };

    private bool HasErrorOn(string key)
        => _controller.ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0;

    private static ChannelFormViewModel FormModel(IActionResult result)
    {
        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Form", view.ViewName);
        return Assert.IsType<ChannelFormViewModel>(view.Model);
    }

    // ---- Create ----

    [Fact]
    public async Task Create_Get_ListsOnlyActiveFormatsAndNoSelection()
    {
        var active = await AddFormatAsync("Attivo");
        await AddFormatAsync("Spento", isActive: false);

        var model = FormModel(await _controller.Create(CancellationToken.None));

        Assert.Equal(new[] { active.Id }, model.FormatOptions.Select(o => o.Id).ToArray());
        Assert.Null(model.DefaultFormatId);
        Assert.Null(model.UnusableStoredFormat);
        Assert.Equal("it", model.Language);
    }

    [Fact]
    public async Task Create_Post_WithoutFormat_CreatesChannelWithNoFormat()
    {
        var result = await _controller.Create(Model(), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(1, _channelStore.Count);
        var channel = (await _channels.ListAsync()).Single();
        Assert.Null(channel.DefaultFormatId);
    }

    [Fact]
    public async Task Create_Post_WithActiveFormat_StoresIt()
    {
        var format = await AddFormatAsync("Attivo");

        var result = await _controller.Create(Model(formatId: format.Id), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var channel = (await _channels.ListAsync()).Single();
        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.Equal("Canale \"Nuovo\" creato.", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task Create_Post_WithInactiveFormat_ReturnsFormWithFieldErrorAndOnlyActiveOptions()
    {
        var active = await AddFormatAsync("Attivo");
        var inactive = await AddFormatAsync("Spento", isActive: false);

        var result = await _controller.Create(Model(formatId: inactive.Id), CancellationToken.None);

        var model = FormModel(result);
        Assert.True(HasErrorOn(nameof(Channel.DefaultFormatId)));
        Assert.Equal(new[] { active.Id }, model.FormatOptions.Select(o => o.Id).ToArray());
        Assert.Equal(0, _channelStore.Count);
    }

    [Fact]
    public async Task Create_Post_InvalidModel_RepopulatesFormatOptions()
    {
        var active = await AddFormatAsync("Attivo");
        var model = Model(name: "  ", formatId: active.Id);

        var result = await _controller.Create(model, CancellationToken.None);

        var shown = FormModel(result);
        Assert.True(HasErrorOn(nameof(Channel.Name)));
        Assert.Single(shown.FormatOptions);
        Assert.Equal(active.Id, shown.DefaultFormatId);
    }

    // ---- Edit (GET) ----

    [Fact]
    public async Task Edit_Get_StoredActiveFormat_IsSelectedWithoutWarning()
    {
        var format = await AddFormatAsync("Attivo");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);

        var model = FormModel(await _controller.Edit(channel.Id, CancellationToken.None));

        Assert.Equal(format.Id, model.DefaultFormatId);
        Assert.Null(model.UnusableStoredFormat);
        Assert.Contains(model.FormatOptions, o => o.Id == format.Id);
    }

    [Fact]
    public async Task Edit_Get_StoredFormatDeactivated_ShowsAnomalyKeepsReferenceAndExcludesItFromActiveList()
    {
        var format = await AddFormatAsync("Vecchio");
        var other = await AddFormatAsync("Altro");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);
        format.SetActive(false, _time.Now);

        var model = FormModel(await _controller.Edit(channel.Id, CancellationToken.None));

        Assert.Equal(format.Id, model.DefaultFormatId); // il riferimento non viene sostituito
        Assert.NotNull(model.UnusableStoredFormat);
        Assert.Equal(format.Id, model.UnusableStoredFormat.Id);
        Assert.Contains("disattivato", model.UnusableStoredFormat.Label);
        Assert.Equal(new[] { other.Id }, model.FormatOptions.Select(o => o.Id).ToArray());
        Assert.Equal(format.Id, channel.DefaultFormatId); // nulla è cambiato sul canale
    }

    [Fact]
    public async Task Edit_Get_ChannelWithoutFormat_HasNoSelectionAndNoWarning()
    {
        await AddFormatAsync("Attivo");
        var channel = _channelStore.AddChannel("Canale");

        var model = FormModel(await _controller.Edit(channel.Id, CancellationToken.None));

        Assert.Null(model.DefaultFormatId);
        Assert.Null(model.UnusableStoredFormat);
    }

    [Fact]
    public async Task Edit_Get_UnknownChannel_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Edit(999, CancellationToken.None));
    }

    // ---- Edit (POST) ----

    [Fact]
    public async Task Edit_Post_KeepingDeactivatedFormat_SavesOtherFieldsAndPreservesReference()
    {
        var format = await AddFormatAsync("Vecchio");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);
        format.SetActive(false, _time.Now);

        var result = await _controller.Edit(
            channel.Id, Model(name: "Rinominato", formatId: format.Id), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Rinominato", channel.Name);
        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.False(format.IsActive);
    }

    [Fact]
    public async Task Edit_Post_SwitchesDeactivatedFormatToActiveOne()
    {
        var old = await AddFormatAsync("Vecchio");
        var replacement = await AddFormatAsync("Nuovo formato");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", old.Id);
        old.SetActive(false, _time.Now);

        var result = await _controller.Edit(
            channel.Id, Model(name: "Canale", formatId: replacement.Id), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(replacement.Id, channel.DefaultFormatId);
    }

    [Fact]
    public async Task Edit_Post_BlankSelection_ClearsFormatExplicitly()
    {
        var format = await AddFormatAsync("Attivo");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", format.Id);

        var result = await _controller.Edit(channel.Id, Model(name: "Canale", formatId: null), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Null(channel.DefaultFormatId);
    }

    [Fact]
    public async Task Edit_Post_ChangingToAnotherInactiveFormat_ShowsErrorAndKeepsStoredReference()
    {
        var stored = await AddFormatAsync("Vecchio");
        var other = await AddFormatAsync("Altro spento");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", stored.Id);
        stored.SetActive(false, _time.Now);
        other.SetActive(false, _time.Now);

        var result = await _controller.Edit(
            channel.Id, Model(name: "Cambiato", formatId: other.Id), CancellationToken.None);

        var model = FormModel(result);
        Assert.True(HasErrorOn(nameof(Channel.DefaultFormatId)));
        Assert.Equal(channel.Id, model.Id);
        Assert.Equal(stored.Id, model.UnusableStoredFormat?.Id); // l'anomalia resta segnalata
        Assert.Equal(stored.Id, channel.DefaultFormatId);
        Assert.Equal("Canale", channel.Name);
    }

    [Fact]
    public async Task Edit_Post_InvalidModel_RepopulatesOptionsFromStoredChannel()
    {
        var stored = await AddFormatAsync("Vecchio");
        var active = await AddFormatAsync("Attivo");
        var channel = await _channels.CreateAsync("Canale", ChannelPlatform.YouTube, "Tech", null, "it", stored.Id);
        stored.SetActive(false, _time.Now);
        _controller.ModelState.AddModelError(nameof(ChannelFormViewModel.Niche), "Errore di binding");

        var result = await _controller.Edit(channel.Id, Model(formatId: stored.Id), CancellationToken.None);

        var model = FormModel(result);
        Assert.Equal(new[] { active.Id }, model.FormatOptions.Select(o => o.Id).ToArray());
        Assert.Equal(stored.Id, model.UnusableStoredFormat?.Id);
    }

    [Fact]
    public async Task Edit_Post_UnknownChannel_ThrowsKeyNotFound()
    {
        // Il filtro [NotFoundOnKeyNotFound] la trasforma in 404 durante una richiesta reale.
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _controller.Edit(999, Model(), CancellationToken.None));
    }

    // ---- Contesto editoriale ----

    [Fact]
    public async Task Create_Get_HasEmptyEditorialFields()
    {
        var model = FormModel(await _controller.Create(CancellationToken.None));

        Assert.Null(model.Audience);
        Assert.Null(model.Guidelines);
        Assert.Null(model.AvoidTopics);
    }

    [Fact]
    public async Task Create_Post_SavesEditorialFieldsTogetherWithFormat()
    {
        var format = await AddFormatAsync("Attivo");

        var result = await _controller.Create(
            Model(formatId: format.Id, audience: " adulti ", guidelines: "linee", avoidTopics: "temi"),
            CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        var channel = (await _channels.ListAsync()).Single();
        Assert.Equal(("adulti", "linee", "temi"), (channel.Audience, channel.Guidelines, channel.AvoidTopics));
        Assert.Equal(format.Id, channel.DefaultFormatId);
        Assert.Equal(1, _channelStore.AddCalls);
    }

    [Fact]
    public async Task Create_Post_EmptyEditorial_KeepsServiceBehavior()
    {
        await _controller.Create(Model(), CancellationToken.None);

        var channel = (await _channels.ListAsync()).Single();
        Assert.Equal((string.Empty, string.Empty, string.Empty),
            (channel.Audience, channel.Guidelines, channel.AvoidTopics));
    }

    [Theory]
    [InlineData(nameof(Channel.Audience), Channel.AudienceMaxLength)]
    [InlineData(nameof(Channel.Guidelines), Channel.GuidelinesMaxLength)]
    [InlineData(nameof(Channel.AvoidTopics), Channel.AvoidTopicsMaxLength)]
    public async Task Create_Post_OverLimit_ShowsErrorOnFieldKeepsAllValuesAndSavesNothing(string field, int max)
    {
        var active = await AddFormatAsync("Attivo");
        var model = Model(formatId: active.Id, audience: "pubblico", guidelines: "linee", avoidTopics: "temi");
        typeof(ChannelFormViewModel).GetProperty(field)!.SetValue(model, new string('x', max + 1));

        var result = await _controller.Create(model, CancellationToken.None);

        var shown = FormModel(result);
        Assert.True(HasErrorOn(field));
        Assert.Same(model, shown);
        Assert.Equal(max + 1, ((string)typeof(ChannelFormViewModel).GetProperty(field)!.GetValue(shown)!).Length);
        Assert.Equal(active.Id, shown.DefaultFormatId);
        Assert.Single(shown.FormatOptions);
        Assert.Equal(0, _channelStore.Count);
    }

    [Fact]
    public async Task Edit_Get_PrefillsEditorialFields()
    {
        var channel = await _channels.CreateAsync(
            "Canale", ChannelPlatform.YouTube, "Tech", null, "it",
            new ChannelEditorialSettings("adulti", "linee", "temi", null));

        var model = FormModel(await _controller.Edit(channel.Id, CancellationToken.None));

        Assert.Equal(("adulti", "linee", "temi"), (model.Audience, model.Guidelines, model.AvoidTopics));
    }

    [Fact]
    public async Task Edit_Post_ChangingOnlyTheName_KeepsEditorialContextWhenFormIsEchoed()
    {
        var channel = await _channels.CreateAsync(
            "Canale", ChannelPlatform.YouTube, "Tech", null, "it",
            new ChannelEditorialSettings("adulti", "linee", "temi", null));
        var form = FormModel(await _controller.Edit(channel.Id, CancellationToken.None));
        form.Name = "Rinominato";

        var result = await _controller.Edit(channel.Id, form, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Rinominato", channel.Name);
        Assert.Equal(("adulti", "linee", "temi"), (channel.Audience, channel.Guidelines, channel.AvoidTopics));
    }

    [Fact]
    public async Task Edit_Post_BlankFields_ClearThemExplicitly()
    {
        var channel = await _channels.CreateAsync(
            "Canale", ChannelPlatform.YouTube, "Tech", null, "it",
            new ChannelEditorialSettings("adulti", "linee", "temi", null));

        await _controller.Edit(channel.Id, Model(name: "Canale"), CancellationToken.None);

        Assert.Equal((string.Empty, string.Empty, string.Empty),
            (channel.Audience, channel.Guidelines, channel.AvoidTopics));
    }

    [Fact]
    public async Task Edit_Post_SavesEditorialAndFormatInASingleSave()
    {
        var format = await AddFormatAsync("Attivo");
        var channel = _channelStore.AddChannel("Canale");

        var result = await _controller.Edit(
            channel.Id, Model(name: "Canale", formatId: format.Id, audience: "a", guidelines: "g", avoidTopics: "t"),
            CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(("a", "g", "t", (int?)format.Id),
            (channel.Audience, channel.Guidelines, channel.AvoidTopics, channel.DefaultFormatId));
        Assert.Equal(1, _channelStore.UpdateCalls);
    }

    [Theory]
    [InlineData(nameof(Channel.Audience), Channel.AudienceMaxLength)]
    [InlineData(nameof(Channel.Guidelines), Channel.GuidelinesMaxLength)]
    [InlineData(nameof(Channel.AvoidTopics), Channel.AvoidTopicsMaxLength)]
    public async Task Edit_Post_OverLimit_ShowsErrorKeepsTypedValuesAndLeavesChannelUntouched(string field, int max)
    {
        var stored = await AddFormatAsync("Vecchio");
        var channel = await _channels.CreateAsync(
            "Canale", ChannelPlatform.YouTube, "Tech", null, "it",
            new ChannelEditorialSettings("adulti", "linee", "temi", stored.Id));
        stored.SetActive(false, _time.Now);
        var model = Model(name: "Cambiato", formatId: stored.Id, audience: "nuovo", guidelines: "nuove", avoidTopics: "nuovi");
        typeof(ChannelFormViewModel).GetProperty(field)!.SetValue(model, new string('x', max + 1));

        var result = await _controller.Edit(channel.Id, model, CancellationToken.None);

        var shown = FormModel(result);
        Assert.True(HasErrorOn(field));
        Assert.Equal(channel.Id, shown.Id);
        Assert.Equal("Cambiato", shown.Name); // i valori digitati non si perdono
        Assert.Equal(stored.Id, shown.UnusableStoredFormat?.Id); // l'anomalia del formato resta segnalata
        Assert.Equal("Canale", channel.Name); // il canale non è stato modificato
        Assert.Equal(("adulti", "linee", "temi", (int?)stored.Id),
            (channel.Audience, channel.Guidelines, channel.AvoidTopics, channel.DefaultFormatId));
    }

    // ---- Convenzioni ----

    [Fact]
    public void PostActions_AreProtectedByAntiForgeryToken()
    {
        var posts = typeof(ChannelsController).GetMethods()
            .Where(m => m.DeclaringType == typeof(ChannelsController))
            .Where(m => m.GetCustomAttributes(typeof(HttpPostAttribute), false).Length > 0)
            .ToList();

        Assert.Equal(3, posts.Count); // Create, Edit, SetActive
        Assert.All(posts, m =>
            Assert.NotEmpty(m.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false)));
    }

    [Theory]
    [InlineData(nameof(ChannelFormViewModel.FormatOptions))]
    [InlineData(nameof(ChannelFormViewModel.UnusableStoredFormat))]
    public void DisplayOnlyProperties_AreNotBoundFromTheForm(string property)
    {
        var info = typeof(ChannelFormViewModel).GetProperty(property)!;

        Assert.NotEmpty(info.GetCustomAttributes(typeof(BindNeverAttribute), false));
    }
}
