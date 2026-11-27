using System.Text.Json;
using System.Text.Json.Serialization;
using Charon.Core.Models;

namespace Charon.Core.Services;

public sealed class StorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _ioLock = new();
    public string StorageRoot { get; private set; }
    public string CacheDirectory => Path.Combine(StorageRoot, "Cache");
    public string RecordsFilePath => Path.Combine(StorageRoot, "records.json");

    public StorageService(string storageRoot)
    {
        StorageRoot = storageRoot;
        EnsureDirectories();
    }

    public void UpdateStorageRoot(string newStorageRoot)
    {
        lock (_ioLock)
        {
            StorageRoot = newStorageRoot;
            EnsureDirectories();
        }
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(StorageRoot);
        Directory.CreateDirectory(CacheDirectory);
    }

    public static AppSettings LoadSettings(string? settingsPath = null)
    {
        var path = settingsPath ?? AppSettings.SettingsAnchorFilePath;
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // Fall back to default settings if corrupted
        }

        return new AppSettings();
    }

    public static void SaveSettings(AppSettings settings, string? settingsPath = null)
    {
        var path = settingsPath ?? AppSettings.SettingsAnchorFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        AtomicWriteAllText(path, json);
    }

    public List<TransferItem> LoadRecords()
    {
        lock (_ioLock)
        {
            EnsureDirectories();
            if (!File.Exists(RecordsFilePath))
                return [];

            try
            {
                var json = File.ReadAllText(RecordsFilePath);
                return JsonSerializer.Deserialize<List<TransferItem>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void SaveRecords(IEnumerable<TransferItem> records)
    {
        lock (_ioLock)
        {
            EnsureDirectories();
            var list = records.ToList();
            var json = JsonSerializer.Serialize(list, JsonOptions);
            AtomicWriteAllText(RecordsFilePath, json);
        }
    }

    public async Task<TransferItem?> ImportPathAsync(
        string sourcePath,
        long largeFileThresholdBytes,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
            return null;

        bool isDir = Directory.Exists(sourcePath);
        bool isFile = !isDir && File.Exists(sourcePath);
        if (!isDir && !isFile)
            return null;

        EnsureDirectories();

        var fullSource = Path.GetFullPath(sourcePath);
        var displayName = Path.GetFileName(fullSource.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(displayName))
            displayName = fullSource;

        progress?.Report($"正在导入 {displayName}...");

        long sizeBytes = isFile
            ? new FileInfo(fullSource).Length
            : await Task.Run(() => CalculateDirectorySize(fullSource, largeFileThresholdBytes, ct), ct);

        var itemType = isDir
            ? TransferItemType.Folder
            : TransferItem.IsImageFile(fullSource) ? TransferItemType.Image : TransferItemType.File;

        var now = DateTimeOffset.Now;
        var id = Guid.NewGuid().ToString("N");

        if (sizeBytes < largeFileThresholdBytes)
        {
            // Small/medium file or folder -> copy into Cache\
            string safeName = SanitizeFileName(displayName);
            string relativeName = $"{now:yyyyMMddHHmmss}_{id[..6]}_{safeName}";
            string destPath = Path.Combine(CacheDirectory, relativeName);

            if (isFile)
            {
                await CopyFileAsync(fullSource, destPath, ct);
            }
            else
            {
                await Task.Run(() => CopyDirectoryRecursive(fullSource, destPath, ct), ct);
            }

            return new TransferItem
            {
                Id = id,
                Type = itemType,
                StorageMode = StorageMode.CachedCopy,
                Title = displayName,
                CachedRelativePath = relativeName,
                OriginalPath = fullSource,
                SizeBytes = sizeBytes,
                CreatedAt = now,
                UpdatedAt = now
            };
        }
        else
        {
            // Large file/folder (>= threshold) -> store path reference only, never copy
            return new TransferItem
            {
                Id = id,
                Type = itemType,
                StorageMode = StorageMode.PathReference,
                Title = displayName,
                CachedRelativePath = null,
                OriginalPath = fullSource,
                SizeBytes = sizeBytes,
                CreatedAt = now,
                UpdatedAt = now
            };
        }
    }

    public async Task<TransferItem> SaveImageBytesAsync(
        byte[] pngBytes,
        int width,
        int height,
        string? customTitle = null,
        CancellationToken ct = default)
    {
        EnsureDirectories();
        var now = DateTimeOffset.Now;
        var id = Guid.NewGuid().ToString("N");
        var fileName = string.IsNullOrWhiteSpace(customTitle)
            ? $"screenshot_{now:yyyyMMdd_HHmmss}_{id[..6]}.png"
            : $"{now:yyyyMMddHHmmss}_{id[..6]}_{SanitizeFileName(customTitle)}";

        if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            fileName += ".png";

        var destPath = Path.Combine(CacheDirectory, fileName);
        await File.WriteAllBytesAsync(destPath, pngBytes, ct);

        return new TransferItem
        {
            Id = id,
            Type = TransferItemType.Image,
            StorageMode = StorageMode.CachedCopy,
            Title = string.IsNullOrWhiteSpace(customTitle) ? $"截图 {now:HH:mm:ss}.png" : customTitle,
            CachedRelativePath = fileName,
            OriginalPath = null,
            SizeBytes = pngBytes.LongLength,
            ImageWidth = width,
            ImageHeight = height,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public bool DeleteCachedArtifact(TransferItem item)
    {
        // Critical safety rule: NEVER physically delete PathReference source files!
        if (item.StorageMode != StorageMode.CachedCopy || string.IsNullOrWhiteSpace(item.CachedRelativePath))
            return false;

        string cacheRootFull = Path.GetFullPath(CacheDirectory);
        if (!cacheRootFull.EndsWith(Path.DirectorySeparatorChar))
            cacheRootFull += Path.DirectorySeparatorChar;

        string targetFull = Path.GetFullPath(Path.Combine(CacheDirectory, item.CachedRelativePath));
        if (!targetFull.StartsWith(cacheRootFull, StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            if (File.Exists(targetFull))
            {
                File.Delete(targetFull);
                return true;
            }

            if (Directory.Exists(targetFull))
            {
                Directory.Delete(targetFull, recursive: true);
                return true;
            }
        }
        catch
        {
            // Ignore transient lock; orphan cleanup on next startup will sweep it
        }

        return false;
    }

    public int CleanupOrphanedCacheEntries(IEnumerable<TransferItem> activeRecords)
    {
        EnsureDirectories();
        var activeRelativeNames = new HashSet<string>(
            activeRecords
                .Where(r => r.StorageMode == StorageMode.CachedCopy && !string.IsNullOrWhiteSpace(r.CachedRelativePath))
                .Select(r => r.CachedRelativePath!),
            StringComparer.OrdinalIgnoreCase);

        int removed = 0;
        foreach (var file in Directory.EnumerateFiles(CacheDirectory))
        {
            var name = Path.GetFileName(file);
            if (!activeRelativeNames.Contains(name))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch
                {
                    // Skip locked files
                }
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(CacheDirectory))
        {
            var name = Path.GetFileName(dir);
            if (!activeRelativeNames.Contains(name))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                    removed++;
                }
                catch
                {
                    // Skip locked folders
                }
            }
        }

        return removed;
    }

    public long CalculateCacheDirectoryBytes()
    {
        if (!Directory.Exists(CacheDirectory))
            return 0;

        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // Ignore vanishing temp files
                }
            }
        }
        catch
        {
            // Ignore access issues
        }

        return total;
    }

    public bool DoesItemSourceExist(TransferItem item)
    {
        if (item.Type == TransferItemType.Text)
            return true;

        var path = item.ResolveEffectivePath(CacheDirectory);
        if (string.IsNullOrWhiteSpace(path))
            return false;

        return item.Type == TransferItemType.Folder
            ? Directory.Exists(path)
            : File.Exists(path);
    }

    private static async Task CopyFileAsync(string source, string destination, CancellationToken ct)
    {
        const int bufferSize = 81920;
        await using var sourceStream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize, useAsync: true);
        await using var destStream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, useAsync: true);
        await sourceStream.CopyToAsync(destStream, bufferSize, ct);
    }

    private static void CopyDirectoryRecursive(string sourceDir, string destDir, CancellationToken ct)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, target, overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            ct.ThrowIfCancellationRequested();
            var targetSubDir = Path.Combine(destDir, Path.GetFileName(subDir));
            CopyDirectoryRecursive(subDir, targetSubDir, ct);
        }
    }

    private static long CalculateDirectorySize(string dirPath, long earlyStopThreshold, CancellationToken ct)
    {
        long total = 0;
        var stack = new Stack<string>();
        stack.Push(dirPath);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                        if (total >= earlyStopThreshold)
                            return total;
                    }
                    catch { }
                }

                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    stack.Push(sub);
                }
            }
            catch { }
        }

        return total;
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray();
        var cleaned = new string(chars).Trim();
        return string.IsNullOrEmpty(cleaned) ? "item" : cleaned;
    }

    private static void AtomicWriteAllText(string path, string content)
    {
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, content);
        File.Move(tempPath, path, overwrite: true);
    }
}
