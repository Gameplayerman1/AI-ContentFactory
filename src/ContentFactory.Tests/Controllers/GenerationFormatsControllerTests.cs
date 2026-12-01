using ContentFactory.Core.Formats;
using ContentFactory.Tests.Fakes;
using ContentFactory.Web.Controllers;
using ContentFactory.Web.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace ContentFactory.Tests.Controllers;

public class GenerationFormatsControllerTests
{
    private readonly FakeGenerationFormatStore _store = new();
    private readonly TestTimeProvider _time = new(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));
    private readonly GenerationFormatService _service;
    private readonly GenerationFormatsController _controller;

    public GenerationFormatsControllerTests()
    {
        _service = new GenerationFormatService(_store, _time);
        _controller = new GenerationFormatsController(_service)
        {
            TempData = new TempDataDictionary(new DefaultHttpContext(), new InMemoryTempDataProvider())
        };
    }

    private static GenerationFormatFormViewModel ValidModel(string name = "Short") => new()
    {
        Name = name,
        MinScenes = 5,
        MaxScenes = 8,
        MinSceneSeconds = 3,
        MaxSceneSeconds = 10,
        MaxTotalSeconds = 60,
        HookTargetSeconds = 3,
        Instructions = "chiusura con invito"
    };

    private bool HasErrorOn(string key)
        => _controller.ModelState.TryGetValue(key, out var entry) && entry.Errors.Count > 0;

    // ---- Index / Details ----

    [Fact]
    public async Task Index_ReturnsAllFormatsIncludingInactive()
    {
        var active = await _service.CreateAsync("Attivo", 5, 8, 3, 10, 60, 3, null);
        var inactive = await _service.CreateAsync("Spento", 5, 8, 3, 10, 60, 3, null);
        await _service.SetActiveAsync(inactive.Id, false);

        var view = Assert.IsType<ViewResult>(await _controller.Index(CancellationToken.None));

        var model = Assert.IsAssignableFrom<IReadOnlyList<GenerationFormat>>(view.Model);
        Assert.Equal(new[] { active.Id, inactive.Id }, model.Select(f => f.Id).ToArray());
    }

    [Fact]
    public async Task Details_ExistingFormat_ReturnsIt()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);

        var view = Assert.IsType<ViewResult>(await _controller.Details(format.Id, CancellationToken.None));

        Assert.Same(format, view.Model);
    }

    [Fact]
    public async Task Details_UnknownFormat_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Details(999, CancellationToken.None));
    }

    // ---- Create ----

    [Fact]
    public void Create_Get_PrefillsFromSystemDefault()
    {
        var view = Assert.IsType<ViewResult>(_controller.Create());

        Assert.Equal("Form", view.ViewName);
        var model = Assert.IsType<GenerationFormatFormViewModel>(view.Model);
        var d = GenerationFormat.Default;
        Assert.Equal(0, model.Id);
        Assert.Null(model.Name);
        Assert.Equal(
            (d.MinScenes, d.MaxScenes, d.MinSceneSeconds, d.MaxSceneSeconds, d.MaxTotalSeconds, d.HookTargetSeconds),
            (model.MinScenes, model.MaxScenes, model.MinSceneSeconds, model.MaxSceneSeconds, model.MaxTotalSeconds, model.HookTargetSeconds));
    }

    [Fact]
    public async Task Create_Valid_SavesRedirectsAndSetsMessage()
    {
        var result = await _controller.Create(ValidModel(), CancellationToken.None);

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(GenerationFormatsController.Index), redirect.ActionName);
        Assert.Equal("Formato \"Short\" creato.", _controller.TempData["Message"]);
        Assert.Equal(1, _store.Count);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("SHORT")]
    public async Task Create_DuplicateNameIgnoringCase_ReturnsFormWithErrorAndDoesNotSave(string duplicate)
    {
        await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);

        var result = await _controller.Create(ValidModel(duplicate), CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Form", view.ViewName);
        Assert.True(HasErrorOn(nameof(GenerationFormat.Name)));
        Assert.Equal(1, _store.Count);
    }

    [Theory]
    [InlineData(nameof(GenerationFormatFormViewModel.MinScenes))]
    [InlineData(nameof(GenerationFormatFormViewModel.MaxScenes))]
    [InlineData(nameof(GenerationFormatFormViewModel.MinSceneSeconds))]
    [InlineData(nameof(GenerationFormatFormViewModel.MaxSceneSeconds))]
    [InlineData(nameof(GenerationFormatFormViewModel.MaxTotalSeconds))]
    [InlineData(nameof(GenerationFormatFormViewModel.HookTargetSeconds))]
    public async Task Create_MissingNumber_ReturnsFormWithErrorOnThatFieldAndDoesNotSave(string field)
    {
        var model = ValidModel();
        typeof(GenerationFormatFormViewModel).GetProperty(field)!.SetValue(model, null);

        var result = await _controller.Create(model, CancellationToken.None);

        Assert.Equal("Form", Assert.IsType<ViewResult>(result).ViewName);
        Assert.True(HasErrorOn(field));
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_MaxScenesAboveAbsoluteLimit_ReturnsFormWithErrorOnField()
    {
        var model = ValidModel();
        model.MaxScenes = 31;

        var result = await _controller.Create(model, CancellationToken.None);

        Assert.Equal("Form", Assert.IsType<ViewResult>(result).ViewName);
        Assert.True(HasErrorOn(nameof(GenerationFormat.MaxScenes)));
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_HookTargetAboveTotal_ReturnsFormWithErrorOnField()
    {
        var model = ValidModel();
        model.HookTargetSeconds = 61;

        var result = await _controller.Create(model, CancellationToken.None);

        Assert.Equal("Form", Assert.IsType<ViewResult>(result).ViewName);
        Assert.True(HasErrorOn(nameof(GenerationFormat.HookTargetSeconds)));
        Assert.Equal(0, _store.Count);
    }

    [Fact]
    public async Task Create_EmptyName_ReturnsFormWithErrorOnName()
    {
        var result = await _controller.Create(ValidModel(name: "  "), CancellationToken.None);

        Assert.Equal("Form", Assert.IsType<ViewResult>(result).ViewName);
        Assert.True(HasErrorOn(nameof(GenerationFormat.Name)));
    }

    // ---- Edit ----

    [Fact]
    public async Task Edit_Get_ExistingFormat_FillsForm()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, "istruzioni");

        var view = Assert.IsType<ViewResult>(await _controller.Edit(format.Id, CancellationToken.None));

        Assert.Equal("Form", view.ViewName);
        var model = Assert.IsType<GenerationFormatFormViewModel>(view.Model);
        Assert.Equal(format.Id, model.Id);
        Assert.Equal("Short", model.Name);
        Assert.Equal(8, model.MaxScenes);
        Assert.Equal("istruzioni", model.Instructions);
    }

    [Fact]
    public async Task Edit_Get_UnknownFormat_ReturnsNotFound()
    {
        Assert.IsType<NotFoundResult>(await _controller.Edit(999, CancellationToken.None));
    }

    [Fact]
    public async Task Edit_Post_Valid_UpdatesRedirectsAndSetsMessage()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);
        var model = ValidModel("Rinominato");
        model.MaxScenes = 6;

        var result = await _controller.Edit(format.Id, model, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("Formato \"Rinominato\" aggiornato.", _controller.TempData["Message"]);
        Assert.Equal("Rinominato", format.Name);
        Assert.Equal(6, format.MaxScenes);
    }

    [Fact]
    public async Task Edit_Post_KeepingOwnName_Succeeds()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);

        var result = await _controller.Edit(format.Id, ValidModel("SHORT"), CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal("SHORT", format.Name);
    }

    [Fact]
    public async Task Edit_Post_NameOfAnotherFormat_ReturnsFormWithErrorAndKeepsOriginal()
    {
        await _service.CreateAsync("Altro", 5, 8, 3, 10, 60, 3, null);
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);

        var result = await _controller.Edit(format.Id, ValidModel("altro"), CancellationToken.None);

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal("Form", view.ViewName);
        Assert.Equal(format.Id, Assert.IsType<GenerationFormatFormViewModel>(view.Model).Id);
        Assert.True(HasErrorOn(nameof(GenerationFormat.Name)));
        Assert.Equal("Short", format.Name);
    }

    [Fact]
    public async Task Edit_Post_MissingNumber_ReturnsFormAndDoesNotChange()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);
        var model = ValidModel("Cambiato");
        model.MaxTotalSeconds = null;

        var result = await _controller.Edit(format.Id, model, CancellationToken.None);

        Assert.Equal("Form", Assert.IsType<ViewResult>(result).ViewName);
        Assert.True(HasErrorOn(nameof(GenerationFormat.MaxTotalSeconds)));
        Assert.Equal("Short", format.Name);
    }

    [Fact]
    public async Task Edit_Post_UnknownFormat_ThrowsKeyNotFound()
    {
        // Il filtro [NotFoundOnKeyNotFound] la trasforma in 404 durante una richiesta reale.
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _controller.Edit(999, ValidModel(), CancellationToken.None));
    }

    // ---- SetActive ----

    [Fact]
    public async Task SetActive_TogglesFormatWithoutDeletingIt()
    {
        var format = await _service.CreateAsync("Short", 5, 8, 3, 10, 60, 3, null);

        await _controller.SetActive(format.Id, false, CancellationToken.None);

        Assert.False(format.IsActive);
        Assert.Equal("Formato \"Short\" disattivato.", _controller.TempData["Message"]);
        Assert.Equal(1, _store.Count);

        var result = await _controller.SetActive(format.Id, true, CancellationToken.None);

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(format.IsActive);
        Assert.Equal("Formato \"Short\" attivato.", _controller.TempData["Message"]);
    }

    [Fact]
    public async Task SetActive_UnknownFormat_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => _controller.SetActive(999, false, CancellationToken.None));
    }

    // ---- Convenzioni ----

    [Fact]
    public void PostActions_AreProtectedByAntiForgeryToken()
    {
        var posts = typeof(GenerationFormatsController).GetMethods()
            .Where(m => m.DeclaringType == typeof(GenerationFormatsController))
            .Where(m => m.GetCustomAttributes(typeof(HttpPostAttribute), false).Length > 0)
            .ToList();

        Assert.Equal(3, posts.Count); // Create, Edit, SetActive
        Assert.All(posts, m =>
            Assert.NotEmpty(m.GetCustomAttributes(typeof(ValidateAntiForgeryTokenAttribute), false)));
    }

    [Fact]
    public void Controller_ExposesNoDeleteAction()
    {
        var actions = typeof(GenerationFormatsController).GetMethods()
            .Where(m => m.DeclaringType == typeof(GenerationFormatsController))
            .Select(m => m.Name);

        Assert.DoesNotContain(actions, n =>
            n.Contains("Delete", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Remove", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class InMemoryTempDataProvider : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
