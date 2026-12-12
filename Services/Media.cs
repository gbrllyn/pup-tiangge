using Tiangge.Data;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public static Upload? ValidateUpload(IFormFile? file, bool permit = false)
    {
        if (file is null)
            return null;
        var limit = permit ? 5 * 1024 * 1024 : 2 * 1024 * 1024;
        Need(file.Length > 0 && file.Length <= limit, permit ? "Upload a file up to 5 MB." : "Upload an image up to 2 MB.");
        using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var type = ext switch
        {
            ".png" when bytes.AsSpan().StartsWith(new byte[] { 137,80,78,71,13,10,26,10 }) => "image/png",
            ".jpg" or ".jpeg" when bytes.AsSpan().StartsWith(new byte[] { 255,216,255 }) => "image/jpeg",
            ".webp" when bytes.Length >= 16 && bytes.AsSpan().StartsWith("RIFF"u8) &&
                bytes.AsSpan(8).StartsWith("WEBP"u8) => "image/webp",
            ".pdf" when permit && bytes.AsSpan().StartsWith("%PDF-"u8) => "application/pdf",
            _ => null
        };
        Need(type is not null, permit ? "Choose a PDF, PNG, JPEG, or WebP file." : "Choose a PNG, JPEG, or WebP image.");
        return new Upload(type!, bytes);
    }

    private static string? SaveUpload(Session db, int user, string kind, Upload? upload)
    {
        if (upload is null)
            return null;
        var id = Guid.NewGuid().ToString();
        db.Execute("INSERT INTO uploads(id,user_id,kind,content_type,content) VALUES($1::uuid,$2,$3,$4,$5::bytea)",
            id, user, kind, upload.Type, upload.Content);
        return id;
    }

    private static void RemoveUpload(Session db, string? id)
    {
        if (Guid.TryParse(id, out var value))
            db.Execute("DELETE FROM uploads WHERE id=$1::uuid", value);
    }

    private static Upload? ReadUpload(Row? row) => row is null ? null :
        new Upload(row["content_type"], Convert.FromHexString(row["data"]));

    public Upload? Image(Guid id, int viewer, bool admin) => As(viewer, db => ReadUpload(db.One("""
        SELECT u.content_type,encode(u.content,'hex') AS data FROM uploads u
        WHERE u.id=$1::uuid AND u.kind='image' AND (
          (u.user_id=$2 OR ($3::boolean AND EXISTS(SELECT 1 FROM users WHERE id=$2 AND role='admin' AND status='active')))
          OR EXISTS(SELECT 1 FROM public_products p WHERE p.image_url=$1::uuid::text)
          OR EXISTS(SELECT 1 FROM product_images i JOIN public_products p ON p.id=i.product_id WHERE i.upload_id=$1::uuid)
          OR EXISTS(SELECT 1 FROM public_seller_profiles s WHERE $1::uuid::text IN (s.avatar_url,s.cover_url))
          OR EXISTS(SELECT 1 FROM public_schedules s WHERE s.promo_image_url=$1::uuid::text))
        """, id, viewer, admin)));

    public Upload? Permit(int id, int viewer, bool admin)
    {
        Upload? Get(Session db) => ReadUpload(db.One("""
            SELECT u.content_type,encode(u.content,'hex') AS data
            FROM permits p JOIN uploads u ON u.id::text=p.file_url AND u.kind='permit' WHERE p.id=$1
            """, id));
        return admin ? Admin(viewer, Get) : As(viewer, Get);
    }

    public Upload? Qr(int seller, int viewer) => As(viewer, db => ReadUpload(db.One("""
        SELECT u.content_type,encode(u.content,'hex') AS data FROM qr_codes q
        JOIN active_sellers s ON s.id=q.seller_id
        JOIN uploads u ON u.id::text=q.image_url AND u.kind='qr' WHERE s.id=$1
        """, seller)));

    public void SaveQr(int user, Upload? image) => As(user, db =>
    {
        var seller = image is null
            ? Required(db.One("SELECT id FROM seller_profiles WHERE user_id=$1 FOR UPDATE", user), "Seller profile is unavailable.").Id
            : VerifiedStore(db, user);
        ChangeQr(db, user, seller, image);
        return true;
    });

    private static void ChangeQr(Session db, int owner, int seller, Upload? image)
    {
        var old = db.One("SELECT image_url FROM qr_codes WHERE seller_id=$1 FOR UPDATE", seller);
        var upload = SaveUpload(db, owner, "qr", image);
        if (image is null)
            db.Execute("DELETE FROM qr_codes WHERE seller_id=$1", seller);
        else
            db.Execute("""
                INSERT INTO qr_codes(seller_id,image_url) VALUES($1,$2)
                ON CONFLICT(seller_id) DO UPDATE SET image_url=excluded.image_url,uploaded_at=now()
                """, seller, upload);
        RemoveUpload(db, old?["image_url"]);
    }
}
