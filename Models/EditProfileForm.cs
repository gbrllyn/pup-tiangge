using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Tiangge.Models;

public sealed class EditProfileForm : ProfileForm
{
    public ProfilePhotosForm Photos { get; set; } = new();
    public ShopProfileForm? Shop { get; set; }
}

public sealed class ShopProfileForm
{
    [Display(Name = "Shop description"), StringLength(2000)]
    public string? Description { get; set; }
    public ProfilePhotosForm Photos { get; set; } = new();
}

public sealed class ProfilePhotosForm
{
    [Display(Name = "Profile photo")] public IFormFile? Avatar { get; set; }
    [Display(Name = "Cover photo")] public IFormFile? Cover { get; set; }
    public bool RemoveAvatar { get; set; }
    public bool RemoveCover { get; set; }
    [BindNever] public string? AvatarUrl { get; set; }
    [BindNever] public string? CoverUrl { get; set; }
}
