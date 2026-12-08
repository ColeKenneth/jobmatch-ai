using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace JobMatchAI.Web.Services;

public sealed class PrivateProfilePhotos(IConfiguration config, IWebHostEnvironment environment, IDataProtectionProvider protection)
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private string Root => Path.Combine(config["Data:Directory"] ??
        Path.Combine(Directory.GetParent(environment.ContentRootPath)!.FullName, "Data"), "private-profile-photos");
    private string PhotoPath(Guid owner) => Path.Combine(Root, owner.ToString("N") + ".protected");
    private IDataProtector Protector(Guid owner) => protection.CreateProtector("JobMatch.ProfilePhoto.v1", owner.ToString("N"));
    public bool Exists(Guid owner) => File.Exists(PhotoPath(owner));

    public async Task<bool> SaveAsync(Guid owner, IFormFile photo, CancellationToken ct)
    {
        if (photo.Length is <= 0 or > MaxBytes) return false;
        using var content = new MemoryStream();
        await photo.CopyToAsync(content, ct);
        var bytes = content.ToArray();
        if (bytes.Length > MaxBytes || MediaType(bytes) == null) return false;

        Directory.CreateDirectory(Root);
        var temporary = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, Protector(owner).Protect(bytes), ct);
            File.Move(temporary, PhotoPath(owner), overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
        return true;
    }

    public async Task<(byte[] Bytes, string ContentType)?> ReadAsync(Guid owner, CancellationToken ct)
    {
        try
        {
            var bytes = Protector(owner).Unprotect(await File.ReadAllBytesAsync(PhotoPath(owner), ct));
            var type = MediaType(bytes);
            return type == null ? null : (bytes, type);
        }
        catch (Exception e) when (e is IOException or CryptographicException)
        {
            return null;
        }
    }

    public void Remove(Guid owner) => File.Delete(PhotoPath(owner));

    private static string? MediaType(ReadOnlySpan<byte> photo)
    {
        if (photo.Length >= 33 && photo.StartsWith(PngSignature) && photo[12..16].SequenceEqual("IHDR"u8))
            return "image/png";
        if (photo.Length >= 12 && photo.StartsWith(new byte[] { 255, 216, 255 })
            && photo[^2] == 255 && photo[^1] == 217)
            return "image/jpeg";
        return null;
    }
}
