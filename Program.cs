using System.Globalization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Tiangge.Controllers;
using Tiangge.Data;
using Tiangge.Models;
using Tiangge.Services;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-PH");
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-PH");
var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["RENDER_EXTERNAL_HOSTNAME"] is { } renderHostname &&
    renderHostname.EndsWith(".onrender.com", StringComparison.OrdinalIgnoreCase) &&
    Uri.CheckHostName(renderHostname) == UriHostNameType.Dns)
{
    builder.Configuration["AllowedHosts"] = renderHostname;
}

if (builder.Environment.IsDevelopment())
{
    using var local = new ConfigurationManager();
    local.SetBasePath(builder.Environment.ContentRootPath)
        .AddJsonFile(".local/appsettings.json", optional: true);
    var hasDatabaseUrl = !string.IsNullOrWhiteSpace(builder.Configuration["TIANGGE_DATABASE_URL"]) ||
        !string.IsNullOrWhiteSpace(builder.Configuration["DATABASE_URL"]);
    var localSettings = local.AsEnumerable()
        .Where(setting => setting.Value is not null && builder.Configuration[setting.Key] is null)
        .Where(setting => !hasDatabaseUrl || !setting.Key.Equals("ConnectionStrings:Tiangge", StringComparison.OrdinalIgnoreCase))
        .ToArray();
    builder.Configuration.AddInMemoryCollection(localSettings);
    if (builder.Configuration["DataProtection:KeyPath"] is { } keyPath)
        builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}
builder.Services.AddControllersWithViews(o => o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<PasswordHasher<string>>();
builder.Services.AddScoped<Marketplace>();
builder.Services.AddHostedService<ScheduleReminders>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "Tiangge.Session";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Denied";
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.Events.OnValidatePrincipal = async context =>
    {
        var account = context.HttpContext.RequestServices.GetRequiredService<Marketplace>().Session(context.Principal!.AccountId());
        if (account is null || context.Principal!.SessionVersion() != account["session_version"])
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
        }
        else if (context.Principal!.Identity?.Name != account["first_name"] || !context.Principal.IsInRole(account["role"]))
        {
            context.ReplacePrincipal(account.Principal());
            context.ShouldRenew = true;
        }
    };
}).AddCookie(AccountController.GoogleRegistrationScheme, options =>
{
    options.Cookie.Name = "Tiangge.GoogleRegistration";
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
    options.SlidingExpiration = false;
});
var app = builder.Build();
app.Services.GetRequiredService<Database>().CheckReady();
app.UseExceptionHandler("/Home/Error");
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute("welcome", "", new { controller = "Home", action = "Welcome" });
app.MapControllerRoute("marketplace", "marketplace", new { controller = "Home", action = "Index" });
app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
app.Run();
