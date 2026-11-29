using ContentFactory.Core.Ideas;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Pipeline;

namespace ContentFactory.Web.Helpers;

public static class StatusLabels
{
    public static string Name(IdeaStatus status) => status switch
    {
        IdeaStatus.New => "Nuova",
        IdeaStatus.Approved => "Approvata",
        IdeaStatus.Rejected => "Rifiutata",
        IdeaStatus.Used => "Utilizzata",
        _ => status.ToString()
    };

    public static string Action(IdeaStatus status) => status switch
    {
        IdeaStatus.New => "Riporta a nuova",
        IdeaStatus.Approved => "Approva",
        IdeaStatus.Rejected => "Rifiuta",
        IdeaStatus.Used => "Segna come utilizzata",
        _ => status.ToString()
    };

    public static string Badge(IdeaStatus status) => status switch
    {
        IdeaStatus.Approved => "text-bg-success",
        IdeaStatus.Rejected => "text-bg-danger",
        IdeaStatus.Used => "text-bg-dark",
        _ => "text-bg-secondary"
    };

    public static string Name(ScriptStatus status) => status switch
    {
        ScriptStatus.Draft => "Bozza",
        ScriptStatus.Approved => "Approvato",
        ScriptStatus.Rejected => "Rifiutato",
        _ => status.ToString()
    };

    public static string Action(ScriptStatus status) => status switch
    {
        ScriptStatus.Draft => "Riporta in bozza",
        ScriptStatus.Approved => "Approva",
        ScriptStatus.Rejected => "Rifiuta",
        _ => status.ToString()
    };

    public static string Badge(ScriptStatus status) => status switch
    {
        ScriptStatus.Approved => "text-bg-success",
        ScriptStatus.Rejected => "text-bg-danger",
        _ => "text-bg-secondary"
    };

    public static string Name(JobStatus status) => status switch
    {
        JobStatus.Pending => "In coda",
        JobStatus.Running => "In esecuzione",
        JobStatus.Succeeded => "Completato",
        JobStatus.Failed => "Fallito",
        _ => status.ToString()
    };

    public static string Badge(JobStatus status) => status switch
    {
        JobStatus.Running => "text-bg-primary",
        JobStatus.Succeeded => "text-bg-success",
        JobStatus.Failed => "text-bg-danger",
        _ => "text-bg-secondary"
    };
}