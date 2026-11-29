using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeVideoRenderer : IVideoRenderer
{
    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public Task RenderAsync(Script script, string outputPath, CancellationToken cancellationToken = default)
    {
        Calls++;

        if (Failure is not null)
        {
            throw Failure;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        File.WriteAllText(outputPath, "video");
        return Task.CompletedTask;
    }
}