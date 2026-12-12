using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed class MediaController(Marketplace market) : AppController(market)
{
    public IActionResult Image(Guid id) => Asset(Market.Image(id, Viewer, IsAdmin));

    [Authorize]
    public IActionResult Permit(int id)
    {
        var upload = Market.Permit(id, Viewer, IsAdmin);
        return upload is null ? NotFound() : File(upload.Content, upload.Type, "permit-" + id + Extension(upload.Type));
    }

    [Authorize]
    public IActionResult Qr(int id) => Asset(Market.Qr(id, Viewer));

    private IActionResult Asset(Upload? upload) => upload is null ? NotFound() : File(upload.Content, upload.Type);

    private static string Extension(string type) => type switch
    {
        "image/png" => ".png", "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".pdf"
    };
}
