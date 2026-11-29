namespace ContentFactory.Core.Scripting;

/// <summary>Coppia di prompt (di sistema e utente) per la generazione di uno script.</summary>
public sealed record ScriptPrompt(string System, string User);