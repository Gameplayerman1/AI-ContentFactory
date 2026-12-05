using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContentFactory.Core.Scripting;

namespace ContentFactory.Infrastructure.Diagnostics;

/// <summary>
/// Diagnostica temporanea: scrive su file locale (non nel database) una traccia JSON per ogni generazione di script.
/// File: <c>{cartella}/{yyyyMMdd-HHmmss}_job{id|none}_script{id|none}.json</c>. Per rimuovere la diagnostica basta
/// togliere la registrazione del servizio e cancellare la cartella.
/// </summary>
public sealed class FileScriptGenerationDiagnostics : IScriptGenerationDiagnostics
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _directory;
    private readonly TimeProvider _time;

    public FileScriptGenerationDiagnostics(string directory, TimeProvider? time = null)
    {
        _directory = directory;
        _time = time ?? TimeProvider.System;
    }

    public void Record(ScriptGenerationTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        Directory.CreateDirectory(_directory);

        var now = _time.GetUtcNow().UtcDateTime;
        var baseName = string.Create(
            CultureInfo.InvariantCulture,
            $"{now:yyyyMMdd-HHmmss}_job{Id(trace.JobId)}_script{Id(trace.ScriptId)}");

        var path = Path.Combine(_directory, baseName + ".json");
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(_directory, $"{baseName}_{n}.json");
        }

        File.WriteAllText(path, ToJson(trace, now), new UTF8Encoding(false));
    }

    private static string Id(int? id) => id?.ToString(CultureInfo.InvariantCulture) ?? "none";

    internal static string ToJson(ScriptGenerationTrace trace, DateTime writtenAtUtc)
    {
        var root = new JsonObject
        {
            ["format"] = 1,
            ["writtenAtUtc"] = writtenAtUtc.ToString("o", CultureInfo.InvariantCulture),
            ["ideaId"] = trace.IdeaId,
            ["jobId"] = trace.JobId,
            ["scriptId"] = trace.ScriptId,
            ["outcome"] = trace.Outcome
        };

        var story = new JsonArray();
        foreach (var s in trace.Story)
        {
            var item = new JsonObject { ["attempt"] = s.Attempt };
            AddResponse(item, "response", s.Response);
            item["error"] = s.Error;
            story.Add(item);
        }

        root["story"] = story;

        var scenes = new JsonArray();
        foreach (var c in trace.SceneCalls)
        {
            var item = new JsonObject
            {
                ["scene"] = c.Scene,
                ["kind"] = c.Kind,
                ["presentSent"] = new JsonArray(c.PresentSent.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray())
            };
            AddResponse(item, "response", c.Response);
            item["error"] = c.Error;

            if (c.Kind == "correction")
            {
                var correction = new JsonObject
                {
                    ["absentNames"] = new JsonArray(
                        (c.AbsentNames ?? Array.Empty<string>()).Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()),
                    ["repeatedShot"] = c.RepeatedShot
                };
                AddResponse(correction, "originalResponse", c.OriginalResponse);
                item["correction"] = correction;
            }

            scenes.Add(item);
        }

        root["sceneCalls"] = scenes;

        var final = new JsonArray();
        foreach (var f in trace.FinalScenes)
        {
            final.Add(new JsonObject { ["scene"] = f.Scene, ["visualDescription"] = f.VisualDescription });
        }

        root["finalScenes"] = final;

        return root.ToJsonString(WriteOptions);
    }

    // Risposta originale: come JSON leggibile se valida, altrimenti come testo (così anche le risposte non
    // interpretabili restano consultabili, esattamente come ricevute).
    private static void AddResponse(JsonObject target, string name, string? raw)
    {
        if (raw is null)
        {
            target[name] = null;
            return;
        }

        try
        {
            target[name] = JsonNode.Parse(raw);
        }
        catch (JsonException)
        {
            target[name] = null;
            target[name + "Text"] = raw;
        }
    }
}
