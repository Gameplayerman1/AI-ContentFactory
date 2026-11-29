using System.Diagnostics;
using ContentFactory.Core.Channels;
using ContentFactory.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace ContentFactory.Web.Controllers;

public class HomeController : Controller
{
    private readonly ChannelService _channels;

    public HomeController(ChannelService channels)
    {
        _channels = channels;
    }

    // La home mostra direttamente l'elenco dei canali.
    public async Task<IActionResult> Index(CancellationToken ct)
        => View("~/Views/Channels/Index.cshtml", await _channels.ListAsync(ct));

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
        => View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}