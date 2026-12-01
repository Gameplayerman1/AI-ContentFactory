namespace ContentFactory.Core.Channels;

/// <summary>
/// Contesto editoriale e formato di generazione di un canale, passati insieme ai dati base.
/// Pubblico, linee guida e argomenti da evitare nulli o vuoti equivalgono a "nessuno";
/// <paramref name="DefaultFormatId"/> nullo equivale al formato di sistema.
/// È uno struct per non rendere ambigue le chiamate che passano il letterale <c>null</c> come formato.
/// </summary>
public readonly record struct ChannelEditorialSettings(
    string? Audience, string? Guidelines, string? AvoidTopics, int? DefaultFormatId);
