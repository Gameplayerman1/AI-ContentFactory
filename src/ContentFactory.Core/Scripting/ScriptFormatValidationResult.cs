using System.Text;

namespace ContentFactory.Core.Scripting;

public sealed record ScriptFormatIssue(string Field, string Message);

public sealed class ScriptFormatValidationResult
{
    public ScriptFormatValidationResult(IReadOnlyList<ScriptFormatIssue> issues)
    {
        Issues = issues;
    }

    public IReadOnlyList<ScriptFormatIssue> Issues { get; }

    public bool IsValid => Issues.Count == 0;

    /// <summary>Elenco puntato dei problemi, adatto a essere inserito in un prompt di nuovo tentativo.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        foreach (var issue in Issues)
        {
            sb.Append("- ")
              .Append(issue.Field)
              .Append(": ")
              .Append(issue.Message)
              .AppendLine();
        }

        return sb.ToString().TrimEnd();
    }
}