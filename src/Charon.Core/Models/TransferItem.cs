namespace Charon.Core.Models;

public enum TransferItemType
{
    Text,
    Image,
    File,
    Folder
}

public enum StorageMode
{
    Inline,
    CachedCopy,
    PathReference
}

public enum DockEdge
{
    None,
    Left,
    Right,
    Top
}

public enum CategoryFilter
{
    All,
    Text,
    Image,
    File
}

public sealed class TransferItem
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico"
    };

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public TransferItemType Type { get; set; }
    public StorageMode StorageMode { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? TextContent { get; set; }
    public string? CachedRelativePath { get; set; }
    public string? OriginalPath { get; set; }
    public long SizeBytes { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public bool IsPinned { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;

    public string? ResolveEffectivePath(string cacheDirectory)
    {
        return StorageMode switch
        {
            StorageMode.CachedCopy when !string.IsNullOrWhiteSpace(CachedRelativePath) =>
                Path.Combine(cacheDirectory, CachedRelativePath),
            StorageMode.PathReference => OriginalPath,
            _ => null
        };
    }

    public bool MatchesCategory(CategoryFilter filter) => filter switch
    {
        CategoryFilter.All => true,
        CategoryFilter.Text => Type == TransferItemType.Text,
        CategoryFilter.Image => Type == TransferItemType.Image,
        CategoryFilter.File => Type is TransferItemType.File or TransferItemType.Folder,
        _ => true
    };

    public bool MatchesSearch(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        var trimmed = query.Trim();
        if (Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(TextContent) && TextContent.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!string.IsNullOrEmpty(OriginalPath) && OriginalPath.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public static bool IsImageFile(string path)
    {
        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && ImageExtensions.Contains(ext);
    }
}
