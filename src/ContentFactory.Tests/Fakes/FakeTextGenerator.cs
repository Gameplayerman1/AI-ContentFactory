using ContentFactory.Core.Ai;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeTextGenerator : ITextGenerator
{
    public string Response { get; set; } = "{}";

    public Exception? Failure { get; set; }

    public int Calls { get; private set; }

    public string? LastSystemPrompt { get; private set; }

    public string? LastUserPrompt { get; private set; }

    public Task<string> GenerateJsonAsync(
        string systemPrompt, string userPrompt, string jsonSchema, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastSystemPrompt = systemPrompt;
        LastUserPrompt = userPrompt;

        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.FromResult(Response);
    }
}