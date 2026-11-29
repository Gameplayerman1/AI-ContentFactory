namespace ContentFactory.Tests.Fakes;

public sealed class TestTimeProvider : TimeProvider
{
    public TestTimeProvider(DateTime utcNow)
    {
        Now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }

    public DateTime Now { get; private set; }

    public void Advance(TimeSpan delta) => Now = Now.Add(delta);

    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}