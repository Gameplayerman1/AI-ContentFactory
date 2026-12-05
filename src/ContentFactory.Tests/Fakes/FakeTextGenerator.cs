using ContentFactory.Core.Ai;

namespace ContentFactory.Tests.Fakes;

public sealed class FakeTextGenerator : ITextGenerator
{
    private readonly Queue<(string? Response, Exception? Failure)> _queue = new();
    private readonly List<string> _userPrompts = new();
    private readonly List<string> _systemPrompts = new();
    private readonly List<string> _schemas = new();
    private readonly List<TextGenerationOptions?> _optionsList = new();

    /// <summary>Risposta usata quando la coda di risposte è vuota.</summary>
    public string Response { get; set; } = "{}";

    /// <summary>Errore sollevato quando la coda è vuota (ha la precedenza su <see cref="Response"/>).</summary>
    public Exception? Failure { get; set; }

    /// <summary>
    /// Se valorizzata (e la coda è vuota, senza <see cref="Failure"/>), produce la risposta dai prompt ricevuti
    /// (sistema, utente): serve ai test in cui la risposta dipende dal numero di scene o dal contenuto.
    /// </summary>
    public Func<string, string, string>? Responder { get; set; }

    public int Calls { get; private set; }

    public string? LastSystemPrompt { get; private set; }

    public string? LastUserPrompt { get; private set; }

    /// <summary>Schema JSON dell'ultima richiesta.</summary>
    public string? LastSchema { get; private set; }

    /// <summary>Opzioni dell'ultima richiesta (nulle se la chiamata non ne ha passate).</summary>
    public TextGenerationOptions? LastOptions { get; private set; }

    /// <summary>Schemi di tutte le chiamate, in ordine.</summary>
    public IReadOnlyList<string> Schemas => _schemas;

    /// <summary>Opzioni di tutte le chiamate, in ordine.</summary>
    public IReadOnlyList<TextGenerationOptions?> OptionsList => _optionsList;

    /// <summary>Prompt utente di tutte le chiamate, in ordine.</summary>
    public IReadOnlyList<string> UserPrompts => _userPrompts;

    /// <summary>Prompt di sistema di tutte le chiamate, in ordine.</summary>
    public IReadOnlyList<string> SystemPrompts => _systemPrompts;

    /// <summary>Accoda una risposta per la prossima chiamata libera (le chiamate successive usano le risposte in ordine).</summary>
    public FakeTextGenerator Enqueue(string response)
    {
        _queue.Enqueue((response, null));
        return this;
    }

    /// <summary>Accoda un errore per la prossima chiamata libera.</summary>
    public FakeTextGenerator EnqueueFailure(Exception failure)
    {
        _queue.Enqueue((null, failure));
        return this;
    }

    public Task<string> GenerateJsonAsync(
        string systemPrompt, string userPrompt, string jsonSchema, CancellationToken cancellationToken = default,
        TextGenerationOptions? options = null)
    {
        Calls++;
        LastOptions = options;
        _schemas.Add(jsonSchema);
        _optionsList.Add(options);
        LastSystemPrompt = systemPrompt;
        LastUserPrompt = userPrompt;
        LastSchema = jsonSchema;
        _systemPrompts.Add(systemPrompt);
        _userPrompts.Add(userPrompt);

        if (_queue.Count > 0)
        {
            var (queuedResponse, queuedFailure) = _queue.Dequeue();
            if (queuedFailure is not null)
            {
                throw queuedFailure;
            }

            return Task.FromResult(queuedResponse!);
        }

        if (Failure is not null)
        {
            throw Failure;
        }

        if (Responder is not null)
        {
            return Task.FromResult(Responder(systemPrompt, userPrompt));
        }

        return Task.FromResult(Response);
    }
}
