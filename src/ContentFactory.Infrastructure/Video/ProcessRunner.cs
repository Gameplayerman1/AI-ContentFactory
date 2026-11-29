using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ContentFactory.Core.Video;

namespace ContentFactory.Infrastructure.Video;

internal static class ProcessRunner
{
    private const int MaxErrorLength = 500;

    /// <summary>
    /// Esegue un processo e restituisce lo standard output.
    /// Exit code diverso da 0 o timeout → VideoRenderException; annullamento → OperationCanceledException.
    /// </summary>
    public static async Task<string> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? standardInput,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var toolName = Path.GetFileName(fileName);

        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = standardInput is not null,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (standardInput is not null)
        {
            startInfo.StandardInputEncoding = new UTF8Encoding(false);
        }

        if (workingDirectory is not null)
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };

        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new VideoRenderException($"Impossibile avviare {toolName}: {ex.Message}", ex);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            if (standardInput is not null)
            {
                try
                {
                    await process.StandardInput.WriteAsync(standardInput);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // Il processo è terminato prima di leggere tutto l'input: l'exit code lo segnalerà.
                }
            }

            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Già terminato.
            }

            await Task.WhenAll(stdoutTask, stderrTask);

            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            throw new VideoRenderException(
                $"{toolName} non ha terminato entro {(int)timeout.TotalSeconds} secondi.");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (process.ExitCode != 0)
        {
            throw new VideoRenderException(
                $"{toolName} è terminato con codice {process.ExitCode}: {Tail(stderr)}");
        }

        return stdout;
    }

    private static string Tail(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= MaxErrorLength ? trimmed : "…" + trimmed[^MaxErrorLength..];
    }
}