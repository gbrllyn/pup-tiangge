namespace Tiangge.Models;

public sealed record ListPage(int RequestedPage, int RequestedSize, bool HasMore = false)
{
    public int Page => Math.Clamp(RequestedPage, 1, 100_000);
    public int Size => Math.Clamp(RequestedSize, 1, 50);
    public int Offset => (Page - 1) * Size;
    public int Limit => Size + 1;
    public ListPage WithMore(int results) => this with { HasMore = results > Size && Page < 100_000 };
}

public sealed record SectionPager(ListPage Page, string Parameter = "page", string? Fragment = null);
