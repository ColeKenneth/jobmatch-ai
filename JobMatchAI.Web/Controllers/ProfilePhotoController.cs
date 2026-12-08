using System.Security.Claims;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Web.Controllers;

[Authorize(Roles = "Student,Alumni,Employer")]
[Route("portal/profile-photo")]
public sealed class ProfilePhotoController(PrivateProfilePhotos photos) : Controller
{
    private Guid Owner => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public IActionResult Index() => View(photos.Exists(Owner));

    [HttpPost, RequestSizeLimit(PrivateProfilePhotos.MaxBytes + 65536)]
    public async Task<IActionResult> Save(IFormFile? photo, CancellationToken ct)
    {
        try
        {
            if (photo != null && await photos.SaveAsync(Owner, photo, ct))
            {
                TempData["Success"] = "Profile photo saved.";
                return RedirectToAction(nameof(Index));
            }
            ModelState.AddModelError("", "Choose a JPEG or PNG photo up to 2 MB.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ModelState.AddModelError("", "The photo could not be saved. Please try again.");
        }
        return View(nameof(Index), photos.Exists(Owner));
    }

    [HttpGet("image")]
    public async Task<IActionResult> Image(CancellationToken ct)
    {
        var photo = await photos.ReadAsync(Owner, ct);
        if (photo == null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(photo.Value.Bytes, photo.Value.ContentType);
    }

    [HttpPost("remove")]
    public IActionResult Remove()
    {
        if (photos.Exists(Owner)) photos.Remove(Owner);
        return RedirectToAction(nameof(Index));
    }
}
