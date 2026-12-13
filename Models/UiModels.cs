namespace Tiangge.Models;

public sealed record NavItem(string Label, string Icon, string Url, bool Current);

public sealed record TopBarModel(string Title, string HomeUrl, IReadOnlyList<NavItem> Items,
    bool Welcome, bool AuthScreen);

public sealed record ToastMessage(string Type, string Title, string Message, bool Transient = false,
    string? ActionLabel = null, string? ActionUrl = null, string? Detail = null);

public enum PatchShape { Oval, Hexagon, Circle, Cloud, Pill }

public sealed record PatchCardModel(PatchShape Shape, string Label, string Tagline, string Icon, string Href);
