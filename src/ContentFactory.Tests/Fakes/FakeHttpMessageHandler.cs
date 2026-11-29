namespace ContentFactory.Tests.Fakes;

public sealed record RecordedRequest(HttpMethod Method, string PathAndQuery, string? Body);

/// <summary>Handler HTTP finto: registra le richieste e risponde tramite la funzione fornita.</summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<RecordedRequest, HttpResponseMessage> _respond;

    public FakeHttpMessageHandler(Func<RecordedRequest, HttpResponseMessage> respond)
    {
        _respond = respond;
    }

    public List<RecordedRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var recorded = new RecordedRequest(request.Method, request.RequestUri!.PathAndQuery, body);
        Requests.Add(recorded);

        return _respond(recorded);
    }
}