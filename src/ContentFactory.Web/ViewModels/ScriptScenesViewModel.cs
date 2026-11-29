namespace ContentFactory.Web.ViewModels;

public class ScriptScenesViewModel
{
    public int Id { get; set; }

    // Solo per la visualizzazione: nullable per non essere considerati obbligatori dal binder.
    public int IdeaId { get; set; }
    public string? Title { get; set; }

    public List<SceneRowViewModel> Scenes { get; set; } = new();
}