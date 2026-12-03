namespace ContentFactory.Core.Images;

/// <summary>
/// Stima approssimata e deterministica dei token CLIP di un testo, senza tokenizer. Serve solo a decidere quando usare
/// le descrizioni brevi dei soggetti e a segnalare i prompt troppo lunghi: non è un conteggio esatto.
/// Euristica: ogni sequenza di lettere/cifre vale ceil(lunghezza / 6) token, ogni segno di punteggiatura 1 token.
/// </summary>
public static class PromptTokenEstimator
{
    private const int CharsPerToken = 6;

    public static int Estimate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var tokens = 0;
        var run = 0;

        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                run++;
                continue;
            }

            tokens += Flush(ref run);

            if (!char.IsWhiteSpace(c))
            {
                tokens++;
            }
        }

        return tokens + Flush(ref run);
    }

    private static int Flush(ref int run)
    {
        var tokens = (run + CharsPerToken - 1) / CharsPerToken;
        run = 0;
        return tokens;
    }
}
