using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Services;

namespace Tiangge.Controllers;

public sealed class MediaController(Marketplace market) : AppController(market)
{
    public async Task<IActionResult> Image(Guid id) =>
        await Market.Image(id, Viewer, IsAdmin, OpenResponse) ? new EmptyResult() : NotFound();

    [Authorize]
    public async Task<IActionResult> Permit(int id) =>
        await Market.Permit(id, Viewer, IsAdmin, (type, length) =>
        {
            Response.Headers.ContentDisposition = $"attachment; filename=permit-{id}{Extension(type)}";
            return OpenResponse(type, length);
        }) ? new EmptyResult() : NotFound();

    [Authorize]
    public async Task<IActionResult> Qr(int id) =>
        await Market.Qr(id, Viewer, OpenResponse) ? new EmptyResult() : NotFound();

    private Stream OpenResponse(string type, long length)
    {
        Response.ContentType = type;
        Response.ContentLength = length;
        return Response.Body;
    }

    private static string Extension(string type) => type switch
    {
        "image/png" => ".png", "image/jpeg" => ".jpg", "image/webp" => ".webp", _ => ".pdf"
    };
}
