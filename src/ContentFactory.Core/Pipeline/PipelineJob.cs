namespace ContentFactory.Core.Pipeline;

public class PipelineJob
{
    public const int ErrorMaxLength = 1000;

    // Richiesto da EF Core.
    private PipelineJob()
    {
    }

    public PipelineJob(JobType type, int targetId, DateTime nowUtc)
    {
        Type = type;
        TargetId = targetId;
        Status = JobStatus.Pending;
        CreatedAtUtc = nowUtc;
    }

    public int Id { get; private set; }
    public JobType Type { get; private set; }

    /// <summary>Id dell'entità su cui lavora il job (per GenerateScript: l'idea).</summary>
    public int TargetId { get; private set; }

    public JobStatus Status { get; private set; } = JobStatus.Pending;

    /// <summary>Id dell'entità prodotta (per GenerateScript: lo script), valorizzato a successo.</summary>
    public int? ResultId { get; private set; }

    public string? Error { get; private set; }
    public int Attempts { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? StartedAtUtc { get; private set; }
    public DateTime? FinishedAtUtc { get; private set; }

    public bool IsFinished => Status is JobStatus.Succeeded or JobStatus.Failed;

    internal void MarkRunning(DateTime nowUtc)
    {
        EnsureStatus(JobStatus.Pending, JobStatus.Running);

        Status = JobStatus.Running;
        Attempts++;
        StartedAtUtc = nowUtc;
    }

    internal void MarkSucceeded(int resultId, DateTime nowUtc)
    {
        EnsureStatus(JobStatus.Running, JobStatus.Succeeded);

        Status = JobStatus.Succeeded;
        ResultId = resultId;
        Error = null;
        FinishedAtUtc = nowUtc;
    }

    internal void MarkFailed(string error, DateTime nowUtc)
    {
        EnsureStatus(JobStatus.Running, JobStatus.Failed);

        Status = JobStatus.Failed;
        Error = error.Length <= ErrorMaxLength ? error : error[..ErrorMaxLength];
        FinishedAtUtc = nowUtc;
    }

    /// <summary>Recupero dopo un'interruzione dell'applicazione.</summary>
    internal void ResetToPending()
    {
        EnsureStatus(JobStatus.Running, JobStatus.Pending);

        Status = JobStatus.Pending;
        StartedAtUtc = null;
    }

    private void EnsureStatus(JobStatus expected, JobStatus target)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException(
                $"Transizione non valida del job {Id}: da {Status} a {target}.");
        }
    }
}