using ContentFactory.Core.Scripting;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Web.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace ContentFactory.Web.Controllers;

/// <summary>Serve in sola lettura l'immagine già generata di una scena.</summary>
public class ScriptImagesController : Controller
{
    private readonly ScriptService _scripts;
    private readonly ComfyUiOptions _imageOptions;

    public ScriptImagesController(ScriptService scripts, ComfyUiOptions imageOptions)
    {
        _scripts = scripts;
        _imageOptions = imageOptions;
    }

    // Il percorso del file non arriva mai dalla richiesta: si usano solo id dello script e ordine della scena,
    // e la scena deve esistere nello script. Il file viene servito solo se è un PNG completo.
    [HttpGet]
    public async Task<IActionResult> Scene(int scriptId, int order, CancellationToken ct)
    {
        var script = await _scripts.GetAsync(scriptId, ct);
        if (script is null || script.Scenes.All(s => s.Order != order))
        {
            return NotFound();
        }

        var path = SceneImageFiles.TryGetPath(_imageOptions, scriptId, order);
        if (path is null)
        {
            return NotFound();
        }

        byte[] bytes;
        DateTime modifiedUtc;

        try
        {
            bytes = await System.IO.File.ReadAllBytesAsync(path, ct);
            modifiedUtc = System.IO.File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return NotFound();
        }

        if (!ComfyUiImageGenerator.IsCompletePng(bytes))
        {
            return NotFound();
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-cache";

        // Last-Modified ed ETag permettono al browser di rivalidare senza riscaricare l'immagine.
        var etag = new EntityTagHeaderValue($"\"{modifiedUtc.Ticks:x}-{bytes.Length:x}\"");
        return File(bytes, "image/png", new DateTimeOffset(modifiedUtc, TimeSpan.Zero), etag);
    }
}
