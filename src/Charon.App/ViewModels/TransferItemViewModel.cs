using System.IO;
using System.Windows.Media;
using Charon.App.Services;
using Charon.Core.Models;
using Charon.Core.Services;

namespace Charon.App.ViewModels;

public sealed class TransferItemViewModel : ObservableObject
{
    private readonly Action<TransferItemViewModel> _onTextEditedDebounced;
    private readonly Action<TransferItemViewModel> _onTextEditCommitted;
    private readonly Func<string> _getCacheDirectory;

    private bool _isSelected;
    private bool _isEditing;
    private bool _isSourceMissing;
    private ImageSource? _thumbnail;
    private ImageSource? _fileIcon;

    public TransferItem Model { get; }

    public TransferItemViewModel(
        TransferItem model,
        Func<string> getCacheDirectory,
        Action<TransferItemViewModel> onTextEditedDebounced,
        Action<TransferItemViewModel> onTextEditCommitted)
    {
        Model = model;
        _getCacheDirectory = getCacheDirectory;
        _onTextEditedDebounced = onTextEditedDebounced;
        _onTextEditCommitted = onTextEditCommitted;

        RefreshVisuals();
    }

    public string Id => Model.Id;
    public TransferItemType Type => Model.Type;
    public StorageMode StorageMode => Model.StorageMode;

    public bool IsText => Model.Type == TransferItemType.Text;
    public bool IsImage => Model.Type == TransferItemType.Image;
    public bool IsFileOrFolder => Model.Type is TransferItemType.File or TransferItemType.Folder;
    public bool IsFolder => Model.Type == TransferItemType.Folder;
    public bool IsPathReference => Model.StorageMode == StorageMode.PathReference;

    public string Title
    {
        get => Model.Title;
        set
        {
            if (Model.Title != value)
            {
                Model.Title = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public string EditableText
    {
        get => Model.TextContent ?? string.Empty;
        set
        {
            if (Model.TextContent == value) return;
            Model.TextContent = value;
            Model.Title = TextUtility.DeriveTitle(value);
            Model.UpdatedAt = DateTimeOffset.Now;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(MetadataText));
            _onTextEditedDebounced(this);
        }
    }

    public bool IsPinned
    {
        get => Model.IsPinned;
        set
        {
            if (Model.IsPinned == value) return;
            Model.IsPinned = value;
            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        set
        {
            if (SetProperty(ref _isEditing, value) && !value)
            {
                _onTextEditCommitted(this);
            }
        }
    }

    public bool IsSourceMissing
    {
        get => _isSourceMissing;
        private set
        {
            if (SetProperty(ref _isSourceMissing, value))
                OnPropertyChanged(nameof(MetadataText));
        }
    }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        private set => SetProperty(ref _thumbnail, value);
    }

    public ImageSource? FileIcon
    {
        get => _fileIcon;
        private set => SetProperty(ref _fileIcon, value);
    }

    public string? EffectivePath => Model.ResolveEffectivePath(_getCacheDirectory());

    public string MetadataText
    {
        get
        {
            if (IsSourceMissing)
                return "源文件已失效";

            return Model.Type switch
            {
                TransferItemType.Text =>
                    $"{(Model.TextContent?.Length ?? 0)} 字 · {Model.UpdatedAt:HH:mm}",
                TransferItemType.Image =>
                    Model.ImageWidth > 0 && Model.ImageHeight > 0
                        ? $"{Model.ImageWidth} × {Model.ImageHeight} · {TextUtility.FormatByteSize(Model.SizeBytes)}"
                        : TextUtility.FormatByteSize(Model.SizeBytes),
                TransferItemType.Folder =>
                    $"文件夹 · {TextUtility.FormatByteSize(Model.SizeBytes)}",
                _ =>
                    TextUtility.FormatByteSize(Model.SizeBytes)
            };
        }
    }

    public string ToolTipText
    {
        get
        {
            if (IsText)
                return $"{Title}\n更新于 {Model.UpdatedAt:yyyy-MM-dd HH:mm:ss}";

            var path = !string.IsNullOrWhiteSpace(Model.OriginalPath)
                ? Model.OriginalPath
                : EffectivePath;

            return string.IsNullOrWhiteSpace(path)
                ? Title
                : $"{Title}\n{path}";
        }
    }

    public void RefreshVisuals()
    {
        if (IsText)
        {
            IsSourceMissing = false;
            return;
        }

        var path = EffectivePath;
        bool exists = !string.IsNullOrWhiteSpace(path) && (IsFolder ? Directory.Exists(path) : File.Exists(path));
        IsSourceMissing = !exists;

        if (IsImage)
        {
            if (exists && path is not null)
            {
                if (Model.ImageWidth == 0 || Model.ImageHeight == 0)
                {
                    var (w, h) = ShellIconService.ReadImageDimensions(path);
                    Model.ImageWidth = w;
                    Model.ImageHeight = h;
                    OnPropertyChanged(nameof(MetadataText));
                }

                Thumbnail ??= ShellIconService.LoadThumbnailUnlocked(path, 360);
            }
            else
            {
                Thumbnail = null;
            }
        }
        else if (IsFileOrFolder)
        {
            FileIcon ??= ShellIconService.GetIconForPath(path ?? Model.Title, IsFolder);
        }
    }

    public void ApplyPlainText()
    {
        if (!IsText) return;
        EditableText = TextUtility.ToPlainText(EditableText);
        _onTextEditCommitted(this);
    }

    public void ApplyRemoveBlankLines()
    {
        if (!IsText) return;
        EditableText = TextUtility.RemoveExtraBlankLinesAndTrim(EditableText);
        _onTextEditCommitted(this);
    }
}
