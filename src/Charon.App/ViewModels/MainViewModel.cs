using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using Charon.App.Services;
using Charon.Core.Models;
using Charon.Core.Services;

namespace Charon.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly List<TransferItemViewModel> _allItems = [];
    private readonly UndoDeletionManager _undoManager = new();
    private readonly DispatcherTimer _autoSaveTimer;
    private readonly DispatcherTimer _undoTimer;
    private readonly DispatcherTimer _toastTimer;

    private CategoryFilter _selectedCategory = CategoryFilter.All;
    private string _searchQuery = string.Empty;
    private bool _isPinned;
    private bool _isImporting;
    private string _importProgressText = string.Empty;
    private bool _isUndoVisible;
    private string _undoMessage = string.Empty;
    private bool _isToastVisible;
    private string _toastMessage = string.Empty;
    private string _statusSummary = "0 项 · 0 B";
    private string? _lastSelectedId;

    public AppSettings Settings { get; }
    public StorageService Storage { get; }

    public ObservableCollection<TransferItemViewModel> PinnedItems { get; } = [];
    public ObservableCollection<TransferItemViewModel> StagingItems { get; } = [];

    public event Func<string, bool>? ConfirmPinnedDeletionRequested;
    public event Action<TransferItemViewModel>? PreviewImageRequested;
    public event Action<TransferItemViewModel>? FocusTextCardRequested;

    public MainViewModel(AppSettings settings, StorageService storage)
    {
        Settings = settings;
        Storage = storage;
        _isPinned = settings.IsPinned;

        _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _autoSaveTimer.Tick += (_, _) =>
        {
            _autoSaveTimer.Stop();
            PersistRecords();
        };

        _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            CommitPendingDeletions();
        };

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            IsToastVisible = false;
        };

        LoadInitialRecords();
    }

    public CategoryFilter SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(IsAllSelected));
                OnPropertyChanged(nameof(IsTextSelected));
                OnPropertyChanged(nameof(IsImageSelected));
                OnPropertyChanged(nameof(IsFileSelected));
                RebuildVisibleCollections();
            }
        }
    }

    public bool IsAllSelected
    {
        get => SelectedCategory == CategoryFilter.All;
        set { if (value) SelectedCategory = CategoryFilter.All; }
    }

    public bool IsTextSelected
    {
        get => SelectedCategory == CategoryFilter.Text;
        set { if (value) SelectedCategory = CategoryFilter.Text; }
    }

    public bool IsImageSelected
    {
        get => SelectedCategory == CategoryFilter.Image;
        set { if (value) SelectedCategory = CategoryFilter.Image; }
    }

    public bool IsFileSelected
    {
        get => SelectedCategory == CategoryFilter.File;
        set { if (value) SelectedCategory = CategoryFilter.File; }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                OnPropertyChanged(nameof(HasSearchQuery));
                RebuildVisibleCollections();
            }
        }
    }

    public bool HasSearchQuery => !string.IsNullOrEmpty(_searchQuery);

    public bool IsPinned
    {
        get => _isPinned;
        set
        {
            if (SetProperty(ref _isPinned, value))
            {
                Settings.IsPinned = value;
                SaveSettingsSafe();
            }
        }
    }

    public bool IsImporting
    {
        get => _isImporting;
        private set => SetProperty(ref _isImporting, value);
    }

    public string ImportProgressText
    {
        get => _importProgressText;
        private set => SetProperty(ref _importProgressText, value);
    }

    public bool IsUndoVisible
    {
        get => _isUndoVisible;
        private set => SetProperty(ref _isUndoVisible, value);
    }

    public string UndoMessage
    {
        get => _undoMessage;
        private set => SetProperty(ref _undoMessage, value);
    }

    public bool IsToastVisible
    {
        get => _isToastVisible;
        private set => SetProperty(ref _isToastVisible, value);
    }

    public string ToastMessage
    {
        get => _toastMessage;
        private set => SetProperty(ref _toastMessage, value);
    }

    public string StatusSummary
    {
        get => _statusSummary;
        private set => SetProperty(ref _statusSummary, value);
    }

    public int AllCount => _allItems.Count;
    public int TextCount => _allItems.Count(x => x.Type == TransferItemType.Text);
    public int ImageCount => _allItems.Count(x => x.Type == TransferItemType.Image);
    public int FileCount => _allItems.Count(x => x.Type is TransferItemType.File or TransferItemType.Folder);

    public bool HasPinnedItems => PinnedItems.Count > 0;
    public bool HasStagingItems => StagingItems.Count > 0;
    public bool HasAnyVisibleItems => PinnedItems.Count > 0 || StagingItems.Count > 0;
    public bool HasActiveTextEditFocus => _allItems.Any(x => x.IsEditing);

    public void LoadInitialRecords()
    {
        _allItems.Clear();
        var records = Storage.LoadRecords();

        // Startup orphan cache sweep (PRD §6)
        Storage.CleanupOrphanedCacheEntries(records);

        foreach (var record in records)
        {
            _allItems.Add(CreateItemViewModel(record));
        }

        RebuildVisibleCollections();
        RefreshCountsAndStatus();
    }

    public void ReloadFromNewStorageRoot(string newRoot)
    {
        FlushAllPendingWork();
        Storage.UpdateStorageRoot(newRoot);
        LoadInitialRecords();
    }

    public void RefreshExternalReferences()
    {
        foreach (var item in _allItems)
        {
            if (item.IsPathReference)
                item.RefreshVisuals();
        }
    }

    public TransferItemViewModel CreateNewTextCard(string? initialText = null)
    {
        var now = DateTimeOffset.Now;
        var model = new TransferItem
        {
            Type = TransferItemType.Text,
            StorageMode = StorageMode.Inline,
            TextContent = initialText ?? string.Empty,
            Title = TextUtility.DeriveTitle(initialText),
            CreatedAt = now,
            UpdatedAt = now
        };

        var vm = CreateItemViewModel(model);
        _allItems.Insert(0, vm);

        if (SelectedCategory is CategoryFilter.Image or CategoryFilter.File)
            SelectedCategory = CategoryFilter.All;

        PersistRecords();
        RebuildVisibleCollections();
        RefreshCountsAndStatus();

        if (string.IsNullOrEmpty(initialText))
            FocusTextCardRequested?.Invoke(vm);

        return vm;
    }

    public async Task ImportFromClipboardAsync()
    {
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new List<string>(files.Count);
                foreach (var f in files)
                {
                    if (!string.IsNullOrWhiteSpace(f))
                        list.Add(f);
                }

                if (list.Count > 0)
                {
                    await ImportPathsAsync(list);
                    return;
                }
            }

            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img is not null)
                {
                    IsImporting = true;
                    ImportProgressText = "正在保存截图...";
                    try
                    {
                        var (pngBytes, width, height) = ShellIconService.EncodeBitmapSourceToPng(img);
                        var model = await Storage.SaveImageBytesAsync(pngBytes, width, height);
                        var vm = CreateItemViewModel(model);
                        _allItems.Insert(0, vm);

                        if (SelectedCategory is CategoryFilter.Text or CategoryFilter.File)
                            SelectedCategory = CategoryFilter.All;

                        PersistRecords();
                        RebuildVisibleCollections();
                        RefreshCountsAndStatus();
                        ShowToast("已暂存截图");
                    }
                    finally
                    {
                        IsImporting = false;
                        ImportProgressText = string.Empty;
                    }
                    return;
                }
            }

            if (Clipboard.ContainsText())
            {
                var text = Clipboard.GetText();
                if (!string.IsNullOrEmpty(text))
                {
                    CreateNewTextCard(text);
                    ShowToast("已暂存文本");
                }
            }
        }
        catch
        {
            ShowToast("读取剪贴板失败，请重试");
        }
    }

    public async Task ImportPathsAsync(IEnumerable<string> paths)
    {
        var validPaths = paths
            .Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (validPaths.Count == 0)
            return;

        IsImporting = true;
        int importedCount = 0;
        var progress = new Progress<string>(msg => ImportProgressText = msg);

        try
        {
            long threshold = Settings.LargeFileThresholdBytes;
            foreach (var path in validPaths)
            {
                var model = await Storage.ImportPathAsync(path, threshold, progress);
                if (model is null)
                    continue;

                if (model.Type == TransferItemType.Image)
                {
                    var effPath = model.ResolveEffectivePath(Storage.CacheDirectory);
                    if (!string.IsNullOrWhiteSpace(effPath))
                    {
                        var (w, h) = ShellIconService.ReadImageDimensions(effPath);
                        model.ImageWidth = w;
                        model.ImageHeight = h;
                    }
                }

                var vm = CreateItemViewModel(model);
                _allItems.Insert(0, vm);
                importedCount++;
            }

            if (importedCount > 0)
            {
                if (SelectedCategory == CategoryFilter.Text)
                    SelectedCategory = CategoryFilter.All;

                PersistRecords();
                RebuildVisibleCollections();
                RefreshCountsAndStatus();
                ShowToast(importedCount == 1 ? "已暂存 1 项" : $"已暂存 {importedCount} 项");
            }
        }
        catch
        {
            ShowToast("部分文件暂存失败");
        }
        finally
        {
            IsImporting = false;
            ImportProgressText = string.Empty;
        }
    }

    public void TogglePinItem(TransferItemViewModel vm)
    {
        vm.IsPinned = !vm.IsPinned;
        vm.Model.UpdatedAt = DateTimeOffset.Now;
        PersistRecords();
        RebuildVisibleCollections();
    }

    public void CopyItemToClipboard(TransferItemViewModel vm)
    {
        var targets = GetEffectiveSelection(vm);
        CopyItemsToClipboard(targets);
    }

    public void CopySelectedToClipboard()
    {
        var selected = GetSelectedItems();
        if (selected.Count > 0)
            CopyItemsToClipboard(selected);
    }

    public void CopyItemsToClipboard(IReadOnlyList<TransferItemViewModel> targets)
    {
        if (targets.Count == 0) return;

        try
        {
            if (targets.Count == 1 && targets[0].IsText)
            {
                Clipboard.SetText(targets[0].EditableText);
                ShowToast("已复制文本");
                return;
            }

            var filePaths = new StringCollection();
            foreach (var item in targets)
            {
                if (item.IsText) continue;
                item.RefreshVisuals();
                if (!item.IsSourceMissing && !string.IsNullOrWhiteSpace(item.EffectivePath))
                    filePaths.Add(item.EffectivePath);
            }

            if (filePaths.Count > 0)
            {
                var data = new DataObject();
                data.SetFileDropList(filePaths);

                // If copying a single image, also provide Bitmap payload for apps expecting direct image paste
                if (targets.Count == 1 && targets[0].IsImage && targets[0].EffectivePath is { Length: > 0 } imgPath)
                {
                    var bmp = ShellIconService.LoadFullImageUnlocked(imgPath);
                    if (bmp is not null)
                        data.SetImage(bmp);
                }

                Clipboard.SetDataObject(data, true);
                ShowToast(filePaths.Count == 1 ? "已复制文件" : $"已复制 {filePaths.Count} 个文件");
            }
            else if (targets.All(t => t.IsText))
            {
                Clipboard.SetText(string.Join(Environment.NewLine + Environment.NewLine, targets.Select(t => t.EditableText)));
                ShowToast($"已复制 {targets.Count} 条文本");
            }
            else
            {
                ShowToast("源文件已失效，无法复制");
            }
        }
        catch
        {
            ShowToast("写入剪贴板失败");
        }
    }

    public void OpenItemLocation(TransferItemViewModel vm)
    {
        var path = vm.EffectivePath;
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else
            {
                ShowToast("源文件已失效");
            }
        }
        catch
        {
            ShowToast("无法打开文件位置");
        }
    }

    public void RequestPreviewImage(TransferItemViewModel vm)
    {
        if (!vm.IsImage) return;
        vm.RefreshVisuals();
        if (vm.IsSourceMissing)
        {
            ShowToast("源文件已失效");
            return;
        }
        PreviewImageRequested?.Invoke(vm);
    }

    public void DeleteItem(TransferItemViewModel vm)
    {
        DeleteItems([vm]);
    }

    public void DeleteSelectedItems()
    {
        var selected = GetSelectedItems();
        if (selected.Count > 0)
            DeleteItems(selected);
    }

    public void ClearUnpinnedItems()
    {
        var unpinned = _allItems.Where(x => !x.IsPinned).ToList();
        if (unpinned.Count == 0)
        {
            ShowToast("暂无可清空的普通暂存项");
            return;
        }

        DeleteItems(unpinned, skipPinnedConfirmation: true);
    }

    public void DeleteItems(IReadOnlyList<TransferItemViewModel> targets, bool skipPinnedConfirmation = false)
    {
        if (targets.Count == 0) return;

        if (!skipPinnedConfirmation && targets.Any(t => t.IsPinned))
        {
            int pinnedCount = targets.Count(t => t.IsPinned);
            string msg = pinnedCount == 1
                ? "该条目已置顶，确认删除？"
                : $"包含 {pinnedCount} 条已置顶常用项，确认删除？";

            bool confirmed = ConfirmPinnedDeletionRequested?.Invoke(msg) ?? true;
            if (!confirmed)
                return;
        }

        // Flush any previously staged undo batch first so its cache artifacts are physically removed
        var previousToCommit = _undoManager.StageDeletion(targets.Select(t => t.Model));
        foreach (var old in previousToCommit)
        {
            Storage.DeleteCachedArtifact(old);
        }

        var idSet = targets.Select(t => t.Id).ToHashSet();
        _allItems.RemoveAll(x => idSet.Contains(x.Id));

        PersistRecords();
        RebuildVisibleCollections();
        RefreshCountsAndStatus();

        UndoMessage = targets.Count == 1 ? "已删除 1 项" : $"已删除 {targets.Count} 项";
        IsUndoVisible = true;
        _undoTimer.Stop();
        _undoTimer.Start();
    }

    public void RemoveItemsAfterDragOut(IReadOnlyList<TransferItemViewModel> targets)
    {
        if (!Settings.AutoRemoveAfterDragOut || targets.Count == 0)
            return;

        // Only auto-remove unpinned items on drag-out to protect pinned templates
        var removable = targets.Where(t => !t.IsPinned).ToList();
        if (removable.Count > 0)
            DeleteItems(removable, skipPinnedConfirmation: true);
    }

    public void UndoLastDeletion()
    {
        _undoTimer.Stop();
        var restoredModels = _undoManager.Undo();
        IsUndoVisible = false;

        if (restoredModels.Count == 0)
            return;

        foreach (var model in restoredModels)
        {
            _allItems.Add(CreateItemViewModel(model));
        }

        PersistRecords();
        RebuildVisibleCollections();
        RefreshCountsAndStatus();
        ShowToast("已撤销删除");
    }

    public void CommitPendingDeletions()
    {
        _undoTimer.Stop();
        IsUndoVisible = false;

        var toDelete = _undoManager.FlushForPhysicalCleanup();
        if (toDelete.Count == 0)
            return;

        foreach (var item in toDelete)
        {
            Storage.DeleteCachedArtifact(item);
        }

        RefreshCountsAndStatus();
    }

    public void HandleCardSelection(TransferItemViewModel clicked, bool ctrlPressed, bool shiftPressed)
    {
        var visibleFlat = PinnedItems.Concat(StagingItems).ToList();

        if (shiftPressed && _lastSelectedId is not null)
        {
            int anchor = visibleFlat.FindIndex(x => x.Id == _lastSelectedId);
            int target = visibleFlat.FindIndex(x => x.Id == clicked.Id);
            if (anchor >= 0 && target >= 0)
            {
                int start = Math.Min(anchor, target);
                int end = Math.Max(anchor, target);

                if (!ctrlPressed)
                {
                    foreach (var item in _allItems) item.IsSelected = false;
                }

                for (int i = start; i <= end; i++)
                    visibleFlat[i].IsSelected = true;
                return;
            }
        }

        if (ctrlPressed)
        {
            clicked.IsSelected = !clicked.IsSelected;
            _lastSelectedId = clicked.Id;
        }
        else
        {
            foreach (var item in _allItems)
                item.IsSelected = ReferenceEquals(item, clicked);
            _lastSelectedId = clicked.Id;
        }
    }

    public void ClearSelection()
    {
        foreach (var item in _allItems)
            item.IsSelected = false;
        _lastSelectedId = null;
    }

    public List<TransferItemViewModel> GetSelectedItems() =>
        PinnedItems.Concat(StagingItems).Where(x => x.IsSelected).ToList();

    public List<TransferItemViewModel> GetEffectiveSelection(TransferItemViewModel activeItem)
    {
        var selected = GetSelectedItems();
        if (selected.Count > 1 && selected.Contains(activeItem))
            return selected;
        return [activeItem];
    }

    public void ShowToast(string message)
    {
        ToastMessage = message;
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public void FlushAllPendingWork()
    {
        if (_autoSaveTimer.IsEnabled)
        {
            _autoSaveTimer.Stop();
            PersistRecords();
        }
        CommitPendingDeletions();
        SaveSettingsSafe();
    }

    public void SaveSettingsSafe()
    {
        try
        {
            StorageService.SaveSettings(Settings);
        }
        catch
        {
            // Ignore transient IO failure
        }
    }

    private TransferItemViewModel CreateItemViewModel(TransferItem model) =>
        new(
            model,
            () => Storage.CacheDirectory,
            _ =>
            {
                _autoSaveTimer.Stop();
                _autoSaveTimer.Start();
            },
            _ =>
            {
                _autoSaveTimer.Stop();
                PersistRecords();
            });

    private void PersistRecords()
    {
        try
        {
            Storage.SaveRecords(_allItems.Select(x => x.Model));
        }
        catch
        {
            // Ignore transient IO error
        }
    }

    private void RebuildVisibleCollections()
    {
        var filtered = _allItems
            .Where(x => x.Model.MatchesCategory(SelectedCategory) && x.Model.MatchesSearch(SearchQuery))
            .OrderByDescending(x => x.Model.UpdatedAt)
            .ThenByDescending(x => x.Model.CreatedAt)
            .ToList();

        var pinned = filtered.Where(x => x.IsPinned).ToList();
        var staging = filtered.Where(x => !x.IsPinned).ToList();

        SyncCollection(PinnedItems, pinned);
        SyncCollection(StagingItems, staging);

        OnPropertyChanged(nameof(HasPinnedItems));
        OnPropertyChanged(nameof(HasStagingItems));
        OnPropertyChanged(nameof(HasAnyVisibleItems));
    }

    private static void SyncCollection(ObservableCollection<TransferItemViewModel> target, List<TransferItemViewModel> desired)
    {
        if (target.Count == desired.Count && target.SequenceEqual(desired))
            return;

        target.Clear();
        foreach (var item in desired)
            target.Add(item);
    }

    private void RefreshCountsAndStatus()
    {
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(TextCount));
        OnPropertyChanged(nameof(ImageCount));
        OnPropertyChanged(nameof(FileCount));

        long cacheBytes = Storage.CalculateCacheDirectoryBytes();
        StatusSummary = $"{_allItems.Count} 项 · 缓存 {TextUtility.FormatByteSize(cacheBytes)}";
    }

    public void Dispose()
    {
        _autoSaveTimer.Stop();
        _undoTimer.Stop();
        _toastTimer.Stop();
        FlushAllPendingWork();
    }
}
