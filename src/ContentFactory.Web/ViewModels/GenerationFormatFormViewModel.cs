namespace ContentFactory.Web.ViewModels;

/// <summary>I numeri sono nullable: un campo vuoto viene segnalato dal controller con un messaggio in italiano.</summary>
public class GenerationFormatFormViewModel
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public int? MinScenes { get; set; }
    public int? MaxScenes { get; set; }
    public int? MinSceneSeconds { get; set; }
    public int? MaxSceneSeconds { get; set; }
    public int? MaxTotalSeconds { get; set; }
    public int? HookTargetSeconds { get; set; }
    public string? Instructions { get; set; }
}
