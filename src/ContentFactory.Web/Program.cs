using ContentFactory.Core.Ai;
using ContentFactory.Core.Channels;
using ContentFactory.Core.Ideas;
using ContentFactory.Core.Pipeline;
using ContentFactory.Core.Scripting;
using ContentFactory.Core.Video;
using ContentFactory.Core.Images;
using ContentFactory.Core.Visuals;
using ContentFactory.Core.Formats;
using ContentFactory.Infrastructure.Images;
using ContentFactory.Infrastructure.Video;
using ContentFactory.Infrastructure.Ai;
using ContentFactory.Infrastructure.Jobs;
using ContentFactory.Infrastructure.Persistence;
using ContentFactory.Infrastructure.Persistence.Stores;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

// Database SQLite
var dataDirectory = Path.GetFullPath(
    Path.Combine(builder.Environment.ContentRootPath, "..", "..", "data"));

Directory.CreateDirectory(dataDirectory);

var databasePath = Path.Combine(dataDirectory, "contentfactory.db");

builder.Services.AddDbContext<ContentDbContext>(options =>
    options.UseSqlite($"Data Source={databasePath}"));

// Servizi di sistema
builder.Services.AddSingleton(TimeProvider.System);

// Channels
builder.Services.AddScoped<IChannelStore, ChannelStore>();
builder.Services.AddScoped<ChannelService>();

// Ideas
builder.Services.AddScoped<IIdeaStore, IdeaStore>();
builder.Services.AddScoped<IdeaService>();

// Scripting
builder.Services.AddScoped<IScriptStore, ScriptStore>();
builder.Services.AddScoped<ScriptService>();

// AI (Ollama)
var ollamaOptions = builder.Configuration.GetSection("Ollama").Get<OllamaOptions>() ?? new OllamaOptions();
builder.Services.AddSingleton(ollamaOptions);

builder.Services.AddHttpClient<OllamaTextGenerator>(client =>
{
    client.BaseAddress = new Uri(ollamaOptions.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(ollamaOptions.TimeoutSeconds);
});

// Lo stesso generatore Ollama genera il testo e può scaricare il modello dalla memoria della scheda video.
builder.Services.AddTransient<ITextGenerator>(sp => sp.GetRequiredService<OllamaTextGenerator>());
builder.Services.AddTransient<IModelUnloader>(sp => sp.GetRequiredService<OllamaTextGenerator>());

// Diagnostica temporanea della generazione degli script: risposte originali del modello su file locali
// (data/diagnostics/script-generation). Per disattivarla basta togliere questa riga.
builder.Services.AddSingleton<IScriptGenerationDiagnostics>(_ =>
    new ContentFactory.Infrastructure.Diagnostics.FileScriptGenerationDiagnostics(
        Path.Combine(dataDirectory, "diagnostics", "script-generation")));

builder.Services.AddScoped<ScriptGenerationService>();
builder.Services.AddScoped<IdeaGenerationService>();

// Pipeline / Jobs
builder.Services.AddScoped<IJobStore, JobStore>();
builder.Services.AddScoped<JobService>();
builder.Services.AddHostedService<JobRunnerService>();

// Visual profiles
builder.Services.AddScoped<IVisualProfileStore, VisualProfileStore>();
builder.Services.AddScoped<VisualProfileService>();
builder.Services.AddScoped<ScriptVisualService>();

// Generation formats
builder.Services.AddScoped<IGenerationFormatStore, GenerationFormatStore>();
builder.Services.AddScoped<GenerationFormatService>();

// Video (Piper + FFmpeg)
var videoOptions = builder.Configuration.GetSection("Video").Get<VideoOptions>() ?? new VideoOptions();
builder.Services.AddSingleton(videoOptions);
builder.Services.AddSingleton<IVideoRenderer, FfmpegVideoRenderer>();

// Immagini (ComfyUI)
var comfyOptions = builder.Configuration.GetSection("ComfyUi").Get<ComfyUiOptions>() ?? new ComfyUiOptions();
builder.Services.AddSingleton(comfyOptions);
builder.Services.AddSingleton<SceneImageMetadataStore>();

// Traduzione inglese delle descrizioni delle scene (una chiamata per script) e sua cache su file.
builder.Services.AddSingleton<SceneTranslationStore>();
builder.Services.AddScoped<SceneDescriptionTranslator>();
builder.Services.AddScoped<SceneTranslationService>();

// Il timeout (300 s per immagine, coda inclusa) è gestito dal generatore.
builder.Services.AddHttpClient<IImageGenerator, ComfyUiImageGenerator>(client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
});

var app = builder.Build();

// Inizializzazione database MVP
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ContentDbContext>();
    db.Database.EnsureCreated();
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();