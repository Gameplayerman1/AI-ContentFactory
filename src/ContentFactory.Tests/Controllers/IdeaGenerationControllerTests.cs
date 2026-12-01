using System.Text.Json;
using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ContentFactory.Tests.Controllers;

public class IdeaGenerationControllerTests
{
    private readonly FakeChannelStore _channelStore = new();
    private readonly FakeIdeaStore _ideaStore = new();
    private readonly FakeTextGenerator _generator = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly IdeaService _ideas;
    private readonly IdeaGenerationController _controller;
    private readonly Channel _channel;

    public IdeaGenerationControllerTests()
    {
        var channels = new ChannelService(_channelStore, new FakeGenerationFormatStore(), _time);
        _ideas = new IdeaService(_ideaStore, _channelStore, _time);
        _controller = new IdeaGenerationController(
            new IdeaGenerationService(_generator, channels, _ideas), _ideas, channels)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider())
        };
        _channel = _channelStore.AddChannel("Canale");
    }

    private static string Json(params (string Title, string Description)[] ideas)
        => JsonSerializer.Serialize(new
        {
            ideas = ideas.Select(i => new { title = i.Title, description = i.Description })
        });

    private static IdeaProposalRequestViewModel Request(int channelId, int? count = 3, string? hint = null)
        => new() { ChannelId = channelId, Count = count, Hint = hint };

    private bool HasErrorOn(string key)
        => _controller.ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0;

    private static T ModelOf<T>(IActionResult result, string? viewName = null)
    {
        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(viewName, view.ViewName);
        return Assert.IsType<T>(view.Model);
    }

    private static IdeaProposalReviewViewModel Review(int channelId, params (string Title, string Description, bool Selected)[] rows)
        => new()
        {
            ChannelId = channelId,
            Rows = rows.Select(r => new IdeaProposalRowViewModel
            {
                Title = r.Title, Description = r.Description, Selected = r.Selected
            }).ToList()
        };

    // ---- Propose (GET) ----

    [Fact]
    public async Task Propose_Get_ShowsFormWithDefaultCountAndChannel()
    {
        var model = ModelOf<IdeaProposalRequestViewModel>(await _controller.Propose(_channel.Id, CancellationToken.None));

        Assert.Equal(IdeaGenerationService.DefaultCount, model.Count);
        Assert.Same(_channel, model.Channel);
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Propose_Get_UnknownChannel_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Propose(999, CancellationToken.None));
    }

    // ---- Propose (POST) ----

    [Fact]
    public async Task Propose_Post_Success_ShowsUnselectedProposalsAndSavesNothing()
    {
        _generator.Response = Json(("Uno", "d1"), ("Due", "d2"));

        var result = await _controller.Propose(Request(_channel.Id, 2, "tema"), CancellationToken.None);

        var model = ModelOf<IdeaProposalReviewViewModel>(result, "Review");
        Assert.Equal(new[] { "Uno", "Due" }, model.Rows.Select(r => r.Title).ToArray());
        Assert.All(model.Rows, r => Assert.False(r.Selected));
        Assert.Equal(_channel.Id, model.ChannelId);
        Assert.Equal(0, model.DiscardedCount);
        Assert.Equal(1, _generator.Calls);

        // Nessuna scrittura finché l'utente non salva.
        Assert.Equal(0, _ideaStore.Count);
        Assert.Equal(0, _ideaStore.AddCalls);
        Assert.Equal(0, _ideaStore.AddRangeCalls);
    }

    [Fact]
    public async Task Propose_Post_ReportsDiscardedProposals()
    {
        _generator.Response = Json(("Uno", ""), ("uno", ""), ("Due", ""));

        var model = ModelOf<IdeaProposalReviewViewModel>(
            await _controller.Propose(Request(_channel.Id, 5), CancellationToken.None), "Review");

        Assert.Equal(2, model.Rows.Count);
        Assert.Equal(1, model.DiscardedCount);
    }

    [Fact]
    public async Task Propose_Post_MissingCount_ReturnsFormWithErrorWithoutCallingGenerator()
    {
        var result = await _controller.Propose(Request(_channel.Id, count: null), CancellationToken.None);

        var model = ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(nameof(IdeaProposalRequestViewModel.Count)));
        Assert.Same(_channel, model.Channel);
        Assert.Equal(0, _generator.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(IdeaGenerationService.MaxCount + 1)]
    public async Task Propose_Post_CountOutOfRange_ReturnsFormWithErrorOnCount(int count)
    {
        var result = await _controller.Propose(Request(_channel.Id, count), CancellationToken.None);

        ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(nameof(IdeaProposalRequestViewModel.Count)));
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Propose_Post_HintTooLong_ReturnsFormWithErrorOnHintAndKeepsValues()
    {
        var hint = new string('x', IdeaGenerationService.HintMaxLength + 1);

        var result = await _controller.Propose(Request(_channel.Id, 4, hint), CancellationToken.None);

        var model = ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(nameof(IdeaProposalRequestViewModel.Hint)));
        Assert.Equal(hint, model.Hint);
        Assert.Equal(4, model.Count);
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Propose_Post_GeneratorFails_ReturnsFormWithMessageKeepsValuesAndSavesNothing()
    {
        _generator.Failure = new TextGenerationException("Ollama non raggiungibile");

        var result = await _controller.Propose(Request(_channel.Id, 4, "tema"), CancellationToken.None);

        var model = ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(string.Empty));
        Assert.Equal("Ollama non raggiungibile", _controller.ModelState[string.Empty]!.Errors[0].ErrorMessage);
        Assert.Equal(("tema", 4), (model.Hint, model.Count));
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Propose_Post_NoValidProposal_ReturnsFormWithMessage()
    {
        _generator.Response = Json();

        var result = await _controller.Propose(Request(_channel.Id), CancellationToken.None);

        ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(string.Empty));
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Propose_Post_InactiveChannel_ReturnsFormWithErrorWithoutCallingGenerator()
    {
        var inactive = _channelStore.AddChannel("Spento", isActive: false);

        var result = await _controller.Propose(Request(inactive.Id), CancellationToken.None);

        ModelOf<IdeaProposalRequestViewModel>(result);
        Assert.True(HasErrorOn(string.Empty));
        Assert.Equal(0, _generator.Calls);
    }

    [Fact]
    public async Task Propose_Post_UnknownChannel_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Propose(Request(999), CancellationToken.None));
        Assert.Equal(0, _generator.Calls);
    }

    // ---- Save ----

    [Fact]
    public async Task Save_SavesOnlySelectedRowsAsNewIdeasAndRedirects()
    {
        var model = Review(_channel.Id, ("Uno", "d1", true), ("Due", "d2", false), ("Tre", "d3", true));

        var result = await _controller.Save(model, CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("Ideas", redirect.ControllerName);
        Assert.Equal(_channel.Id, redirect.RouteValues!["channelId"]);

        var saved = await _ideas.ListByChannelAsync(_channel.Id);
        Assert.Equal(new[] { "Tre", "Uno" }, saved.Select(i => i.Title).OrderBy(t => t).ToArray());
        Assert.All(saved, i => Assert.Equal(IdeaStatus.New, i.Status));
        Assert.Equal("2 idee salvate.", _controller.TempData["Message"]);
        Assert.Equal(1, _ideaStore.AddRangeCalls);
    }

    [Fact]
    public async Task Save_UsesTheEditedValues()
    {
        var model = Review(_channel.Id, ("  Titolo modificato ", " descrizione modificata ", true));

        await _controller.Save(model, CancellationToken.None);

        var idea = Assert.Single(await _ideas.ListByChannelAsync(_channel.Id));
        Assert.Equal("Titolo modificato", idea.Title);
        Assert.Equal("descrizione modificata", idea.Description);
        Assert.Equal("1 idea salvata.", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task Save_NothingSelected_ReturnsReviewWithErrorAndSavesNothing()
    {
        var model = Review(_channel.Id, ("Uno", "", false), ("Due", "", false));

        var result = await _controller.Save(model, CancellationToken.None);

        var shown = ModelOf<IdeaProposalReviewViewModel>(result, "Review");
        Assert.Same(model, shown);
        Assert.True(HasErrorOn(string.Empty));
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Save_InvalidTitleOnASelectedRow_ShowsErrorOnThatRowKeepsValuesAndSavesNothing()
    {
        // La riga 0 non è selezionata: l'errore della seconda idea selezionata va alla riga 2.
        var model = Review(_channel.Id, ("Scartata", "", false), ("Valida", "d", true), ("  ", "d", true));

        var result = await _controller.Save(model, CancellationToken.None);

        var shown = ModelOf<IdeaProposalReviewViewModel>(result, "Review");
        Assert.Same(model, shown);
        Assert.True(HasErrorOn("Rows[2].Title"));
        Assert.Equal("Valida", shown.Rows[1].Title);
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Save_DescriptionTooLong_ShowsErrorOnTheDescriptionOfThatRow()
    {
        var model = Review(
            _channel.Id, ("Uno", new string('d', Idea.DescriptionMaxLength + 1), true), ("Due", "", true));

        var result = await _controller.Save(model, CancellationToken.None);

        ModelOf<IdeaProposalReviewViewModel>(result, "Review");
        Assert.True(HasErrorOn("Rows[0].Description"));
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Save_SubmittedTwice_DoesNotCreateDuplicates()
    {
        await _controller.Save(Review(_channel.Id, ("Uno", "d", true)), CancellationToken.None);

        var second = await _controller.Save(Review(_channel.Id, ("Uno", "d", true)), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(second);
        Assert.Equal(1, _ideaStore.Count);
        Assert.Equal("Nessuna idea salvata: quelle selezionate esistono già nel canale.", _controller.TempData["Error"]);
    }

    [Fact]
    public async Task Save_SomeAlreadyExisting_SavesTheOthersAndReportsTheSkippedOnes()
    {
        await _ideas.CreateAsync(_channel.Id, "Esistente", null);

        await _controller.Save(
            Review(_channel.Id, ("esistente", "", true), ("Nuova", "", true)), CancellationToken.None);

        Assert.Equal(2, _ideaStore.Count);
        Assert.Equal("1 idea salvata (1 già presente, non salvata).", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task Save_InactiveChannel_ReturnsReviewWithErrorAndSavesNothing()
    {
        var inactive = _channelStore.AddChannel("Spento", isActive: false);

        var result = await _controller.Save(Review(inactive.Id, ("Uno", "", true)), CancellationToken.None);

        ModelOf<IdeaProposalReviewViewModel>(result, "Review");
        Assert.True(HasErrorOn(string.Empty));
        Assert.Equal(0, _ideaStore.Count);
    }

    [Fact]
    public async Task Save_UnknownChannel_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(
            await _controller.Save(Review(999, ("Uno", "", true)), CancellationToken.None));
    }

    [Fact]
    public async Task Save_NeverCallsTheGenerator()
    {
        await _controller.Save(Review(_channel.Id, ("Uno", "", true)), CancellationToken.None);

        Assert.Equal(0, _generator.Calls);
    }

    // ---- Convenzioni ----

    [Fact]
    public void PostActions_AreProtectedByAntiForgeryToken()
    {
        var posts = typeof(IdeaGenerationController).GetMethods()
            .Where(m => m.DeclaringType == typeof(IdeaGenerationController))
            .Where(m => m.GetCustomAttributes(typeof(HttpPostAttribute), false).Length > 0)
            .ToList();

        Assert.Equal(2, posts.Count); // Propose, Save
        Assert.All(posts, m =>
            Assert.NotEmpty(m.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false)));
    }

    [Theory]
    [InlineData(typeof(IdeaProposalRequestViewModel), nameof(IdeaProposalRequestViewModel.Channel))]
    [InlineData(typeof(IdeaProposalReviewViewModel), nameof(IdeaProposalReviewViewModel.Channel))]
    [InlineData(typeof(IdeaProposalReviewViewModel), nameof(IdeaProposalReviewViewModel.DiscardedCount))]
    public void DisplayOnlyProperties_AreNotBoundFromTheForm(Type model, string property)
    {
        Assert.NotEmpty(model.GetProperty(property)!.GetCustomAttributes(typeof(BindNeverAttribute), false));
    }

    [Fact]
    public void ProposalRows_AreNotSelectedByDefault()
    {
        Assert.False(new IdeaProposalRowViewModel().Selected);
    }
}
