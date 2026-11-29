namespace ContentFactory.Web.ViewModels;

public class SceneRowViewModel
{
    public string? Narration { get; set; }
    public string? VisualDescription { get; set; }
    public int EstimatedDurationSeconds { get; set; } = 5;
}