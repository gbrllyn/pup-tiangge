using Npgsql;
using Tiangge.Data;
using Tiangge.Models;

namespace Tiangge.Services;

public sealed partial class Marketplace
{
    public Task<Row?> Personal(int id) => As(id, db => db.One("""
        SELECT u.first_name,u.last_name,u.email,u.notify_schedule_reminders,u.notify_followed_listings,
               u.google_subject IS NOT NULL AS google_connected,u.profile_avatar_id,u.profile_cover_id,
               s.id AS shop_id,s.business_name,s.description AS shop_description,
               s.avatar_url AS shop_avatar_url,s.cover_url AS shop_cover_url
        FROM users u LEFT JOIN seller_profiles s ON s.user_id=u.id
        WHERE u.id=$1 AND u.status='active'
        """, id));

    public async Task UpdateAccount(int id, EditProfileForm form, CancellationToken cancellationToken)
    {
        var personal = await ReadPhotoChanges(form.Photos, cancellationToken);
        var shop = form.Shop is null ? null : await ReadPhotoChanges(form.Shop.Photos, cancellationToken);
        try
        {
            await Run(id, "member", async db =>
            {
                var previous = Required(await db.One("""
                    SELECT profile_avatar_id,profile_cover_id FROM users
                    WHERE id=$1 AND status='active' FOR UPDATE
                    """, id), "An active account is required.");

                var avatar = await SavePhoto(db, id, personal.Avatar, personal.RemoveAvatar, previous["profile_avatar_id"]);
                var cover = await SavePhoto(db, id, personal.Cover, personal.RemoveCover, previous["profile_cover_id"]);
                await db.Execute("""
                    UPDATE users SET first_name=$2,last_name=$3,email=$4,profile_avatar_id=$5::uuid,profile_cover_id=$6::uuid
                    WHERE id=$1
                    """, id, form.FirstName.Trim(), form.LastName.Trim(), Email(form.Email), avatar, cover);
                await RemoveReplacedPhotos(db, previous["profile_avatar_id"], previous["profile_cover_id"], avatar, cover);

                if (shop is not null && form.Shop is { } shopForm)
                {
                    var store = Required(await db.One("""
                        SELECT avatar_url,cover_url FROM seller_profiles WHERE user_id=$1 FOR UPDATE
                        """, id), "Create a shop profile before editing its details.");
                    var shopAvatar = await SavePhoto(db, id, shop.Avatar, shop.RemoveAvatar, store["avatar_url"]);
                    var shopCover = await SavePhoto(db, id, shop.Cover, shop.RemoveCover, store["cover_url"]);
                    await db.Execute("""
                        UPDATE seller_profiles SET description=$2,avatar_url=$3,cover_url=$4 WHERE user_id=$1
                        """, id, Clean(shopForm.Description), shopAvatar, shopCover);
                    await RemoveReplacedPhotos(db, store["avatar_url"], store["cover_url"], shopAvatar, shopCover);
                }
                return true;
            }, cancellationToken);
        }
        catch (PostgresException error) when (IsDuplicateEmail(error))
        {
            throw new RuleException("An account already uses this email address.");
        }
    }

    private sealed record PhotoChanges(Upload? Avatar, Upload? Cover, bool RemoveAvatar, bool RemoveCover);

    private static async Task<PhotoChanges> ReadPhotoChanges(ProfilePhotosForm form, CancellationToken cancellationToken) =>
        new(await ValidateUpload(form.Avatar, cancellationToken), await ValidateUpload(form.Cover, cancellationToken),
            form.RemoveAvatar, form.RemoveCover);

    private static Task<string?> SavePhoto(Session db, int owner, Upload? replacement, bool remove, string current) =>
        replacement is not null ? SaveUpload(db, owner, "image", replacement)
            : Task.FromResult(remove ? null : Clean(current));

    private static async Task RemoveReplacedPhotos(Session db, string oldAvatar, string oldCover,
        string? newAvatar, string? newCover)
    {
        if (oldAvatar != newAvatar && oldAvatar != newCover)
            await RemoveUpload(db, oldAvatar);
        if (oldCover != oldAvatar && oldCover != newCover && oldCover != newAvatar)
            await RemoveUpload(db, oldCover);
    }
}
