using Charon.Core.Models;
using Charon.Core.Services;
using Xunit;

namespace Charon.Tests;

public class StorageServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _sourceDir;
    private readonly StorageService _storage;

    public StorageServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "CharonTests_" + Guid.NewGuid().ToString("N"));
        _sourceDir = Path.Combine(_tempRoot, "Sources");
        Directory.CreateDirectory(_sourceDir);
        _storage = new StorageService(Path.Combine(_tempRoot, "AppData"));
    }

    [Fact]
    public async Task SmallFile_IsCopiedToCache_AndPhysicallyDeletedOnCleanup()
    {
        var srcFile = Path.Combine(_sourceDir, "notes.txt");
        await File.WriteAllTextAsync(srcFile, "hello charon");

        var item = await _storage.ImportPathAsync(srcFile, largeFileThresholdBytes: 1024 * 1024);

        Assert.NotNull(item);
        Assert.Equal(TransferItemType.File, item!.Type);
        Assert.Equal(StorageMode.CachedCopy, item.StorageMode);
        Assert.NotNull(item.CachedRelativePath);

        var cachedPath = item.ResolveEffectivePath(_storage.CacheDirectory)!;
        Assert.True(File.Exists(cachedPath));

        // Original file deleted -> cached copy remains available!
        File.Delete(srcFile);
        Assert.True(_storage.DoesItemSourceExist(item));

        // Deleting cached artifact physically deletes the file in Cache\
        Assert.True(_storage.DeleteCachedArtifact(item));
        Assert.False(File.Exists(cachedPath));
    }

    [Fact]
    public async Task LargeFile_UsesPathReference_AndNeverDeletesOriginalSource()
    {
        var largeFile = Path.Combine(_sourceDir, "archive.bin");
        await File.WriteAllBytesAsync(largeFile, new byte[4096]);

        // Threshold set to 2048 bytes so 4096 bytes triggers PathReference mode
        var item = await _storage.ImportPathAsync(largeFile, largeFileThresholdBytes: 2048);

        Assert.NotNull(item);
        Assert.Equal(StorageMode.PathReference, item!.StorageMode);
        Assert.Null(item.CachedRelativePath);
        Assert.Equal(Path.GetFullPath(largeFile), item.OriginalPath);

        // Critical safety check: DeleteCachedArtifact must NEVER delete the original file!
        Assert.False(_storage.DeleteCachedArtifact(item));
        Assert.True(File.Exists(largeFile));
    }

    [Fact]
    public async Task FolderImport_CachesSmallFolderAndCleansUpSafely()
    {
        var folder = Path.Combine(_sourceDir, "SampleFolder");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "a.txt"), "alpha");

        var item = await _storage.ImportPathAsync(folder, largeFileThresholdBytes: 1024 * 1024);

        Assert.NotNull(item);
        Assert.Equal(TransferItemType.Folder, item!.Type);
        Assert.Equal(StorageMode.CachedCopy, item.StorageMode);

        var cachedDir = item.ResolveEffectivePath(_storage.CacheDirectory)!;
        Assert.True(Directory.Exists(cachedDir));
        Assert.True(File.Exists(Path.Combine(cachedDir, "a.txt")));

        Assert.True(_storage.DeleteCachedArtifact(item));
        Assert.False(Directory.Exists(cachedDir));
        Assert.True(Directory.Exists(folder)); // Original untouched
    }

    [Fact]
    public async Task OrphanCacheCleanup_RemovesOnlyUnreferencedFiles()
    {
        var active = await _storage.SaveImageBytesAsync([0x89, 0x50, 0x4E, 0x47], 100, 50);
        var orphanFile = Path.Combine(_storage.CacheDirectory, "orphan_leftover.png");
        await File.WriteAllBytesAsync(orphanFile, [1, 2, 3]);

        int cleaned = _storage.CleanupOrphanedCacheEntries([active]);

        Assert.Equal(1, cleaned);
        Assert.False(File.Exists(orphanFile));
        Assert.True(File.Exists(active.ResolveEffectivePath(_storage.CacheDirectory)!));
    }

    [Fact]
    public void RecordsPersistence_RoundTripsAtomically()
    {
        var records = new List<TransferItem>
        {
            new()
            {
                Type = TransferItemType.Text,
                StorageMode = StorageMode.Inline,
                Title = "Hello",
                TextContent = "Hello World",
                IsPinned = true
            }
        };

        _storage.SaveRecords(records);
        var loaded = _storage.LoadRecords();

        Assert.Single(loaded);
        Assert.Equal("Hello World", loaded[0].TextContent);
        Assert.True(loaded[0].IsPinned);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { }
    }
}
