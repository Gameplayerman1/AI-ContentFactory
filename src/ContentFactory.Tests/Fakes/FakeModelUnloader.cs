using ContentFactory.Core.Ai;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeModelUnloader : IModelUnloader
{
    public int Calls { get; private set; }

    public Exception? Failure { get; set; }

    /// <summary>Eseguita a ogni scaricamento: permette ai test di verificare l'ordine rispetto ad altre chiamate.</summary>
    public Action? OnUnload { get; set; }

    public Task UnloadAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        OnUnload?.Invoke();

        if (Failure is not null)
        {
            throw Failure;
        }

        return Task.CompletedTask;
    }
}
