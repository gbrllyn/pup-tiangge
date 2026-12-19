using Tiangge.Data;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public const string QrError = "Please upload a JPG or PNG image under 2 MB.";

    public const int QrLimit = 2 * 1024 * 1024;

    public static async Task<Upload?> ValidateUpload(IFormFile? file, CancellationToken cancellationToken,
        bool permit = false, bool qr = false)
    {
        if (file is null)
            return null;
        if (qr)
            Need(file.Length is > 0 and < QrLimit, QrError);
        else
        {
            var limit = permit ? 5 * 1024 * 1024 : 2 * 1024 * 1024;
            Need(file.Length > 0, "Choose a non-empty file.");
            Need(file.Length <= limit, $"File is too large. Maximum size is {(permit ? 5 : 2)} MB.");
        }
        await using var stream = file.OpenReadStream();
        var bytes = new byte[16];
        var bytesRead = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, cancellationToken);
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var type = ext switch
        {
            ".png" when bytes.AsSpan(0, bytesRead).StartsWith(new byte[] { 137,80,78,71,13,10,26,10 }) => "image/png",
            ".jpg" or ".jpeg" when bytes.AsSpan(0, bytesRead).StartsWith(new byte[] { 255,216,255 }) => "image/jpeg",
            ".webp" when !permit && bytesRead >= 16 && bytes.AsSpan(0, bytesRead).StartsWith("RIFF"u8) &&
                bytes.AsSpan(8).StartsWith("WEBP"u8) => "image/webp",
            ".pdf" when permit && bytes.AsSpan(0, bytesRead).StartsWith("%PDF-"u8) => "application/pdf",
            _ => null
        };
        if (qr)
            Need(type is "image/jpeg" or "image/png", QrError);
        Need(type is not null, permit ? "Choose a PDF, JPG, or PNG file." : "Choose a PNG, JPEG, or WebP image.");
        return new Upload(type!, file);
    }

    private static async Task<string?> SaveUpload(Session db, int user, string kind, Upload? upload)
    {
        if (upload is null)
            return null;
        var id = Guid.NewGuid().ToString();
        await using var content = upload.File.OpenReadStream();
        await db.Execute("INSERT INTO uploads(id,user_id,kind,content_type,content) VALUES($1::uuid,$2,$3,$4,$5::bytea)",
            id, user, kind, upload.Type, content);
        return id;
    }

    private static async Task RemoveUpload(Session db, string? id)
    {
        if (Guid.TryParse(id, out var value))
            await db.Execute("DELETE FROM uploads WHERE id=$1::uuid", value);
    }

    public Task<bool> Image(Guid id, int viewer, bool admin, Func<string, long, Stream> openResponse) =>
        As(viewer, db => db.StreamContent("""
        SELECT u.content_type,octet_length(u.content),u.content FROM uploads u
        WHERE u.id=$1::uuid AND u.kind='image' AND (
          (u.user_id=$2 OR ($3::boolean AND EXISTS(SELECT 1 FROM users WHERE id=$2 AND role='admin' AND status='active')))
          OR EXISTS(SELECT 1 FROM public_products p WHERE p.image_url=$1::uuid::text)
          OR EXISTS(SELECT 1 FROM product_images i JOIN public_products p ON p.id=i.product_id WHERE i.upload_id=$1::uuid)
          OR EXISTS(SELECT 1 FROM public_seller_profiles s WHERE $1::uuid::text IN (s.avatar_url,s.cover_url))
          OR EXISTS(SELECT 1 FROM public_schedules s WHERE s.promo_image_url=$1::uuid::text))
        """, openResponse, id, viewer, admin));

    public Task<bool> Permit(int id, int viewer, bool admin, Func<string, long, Stream> openResponse)
    {
        Task<bool> Get(Session db) => db.StreamContent("""
            SELECT u.content_type,octet_length(u.content),u.content
            FROM permits p JOIN uploads u ON u.id::text=p.file_url AND u.kind='permit' WHERE p.id=$1
            """, openResponse, id);
        return admin ? Admin(viewer, Get) : As(viewer, Get);
    }

    public Task<bool> Qr(int seller, int viewer, Func<string, long, Stream> openResponse) =>
        As(viewer, db => db.StreamContent("""
        SELECT u.content_type,octet_length(u.content),u.content FROM qr_codes q
        JOIN active_sellers s ON s.id=q.seller_id
        JOIN uploads u ON u.id::text=q.image_url AND u.kind='qr' WHERE s.id=$1
        """, openResponse, seller));

    public Task SaveQr(int user, Upload? image) => As(user, async db =>
    {
        var seller = image is null
            ? Required(await db.One("SELECT id FROM seller_profiles WHERE user_id=$1 FOR UPDATE", user), "Seller profile is unavailable.").Id
            : await VerifiedStore(db, user);
        await ChangeQr(db, user, seller, image);
        return true;
    });

    private static async Task ChangeQr(Session db, int owner, int seller, Upload? image)
    {
        var old = await db.One("SELECT image_url FROM qr_codes WHERE seller_id=$1 FOR UPDATE", seller);
        var upload = await SaveUpload(db, owner, "qr", image);
        if (image is null)
            await db.Execute("DELETE FROM qr_codes WHERE seller_id=$1", seller);
        else
            await db.Execute("""
                INSERT INTO qr_codes(seller_id,image_url) VALUES($1,$2)
                ON CONFLICT(seller_id) DO UPDATE SET image_url=excluded.image_url,uploaded_at=now()
                """, seller, upload);
        await RemoveUpload(db, old?["image_url"]);
    }
}
