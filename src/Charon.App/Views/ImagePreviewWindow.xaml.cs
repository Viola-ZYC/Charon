using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Charon.App.Services;
using Charon.App.ViewModels;

namespace Charon.App.Views;

public partial class ImagePreviewWindow : Window
{
    private readonly TransferItemViewModel _item;
    private readonly Action<TransferItemViewModel> _copyAction;
    private readonly Action<TransferItemViewModel> _openLocationAction;
    private bool _isClosingAnimated;
    private bool _allowClose;

    public ImagePreviewWindow(
        TransferItemViewModel item,
        Action<TransferItemViewModel> copyAction,
        Action<TransferItemViewModel> openLocationAction)
    {
        InitializeComponent();
        _item = item;
        _copyAction = copyAction;
        _openLocationAction = openLocationAction;

        TitleText.Text = item.Title;
        MetaText.Text = item.MetadataText;

        if (!string.IsNullOrWhiteSpace(item.EffectivePath))
        {
            PreviewImage.Source = ShellIconService.LoadFullImageUnlocked(item.EffectivePath);
        }

        Loaded += (_, _) => WindowAnimationHelper.AnimateDialogOpen(
            PreviewFrame, PreviewScale, PreviewTranslate, durationMs: 175, startScale: 0.93, startOffsetY: 10);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseWithAnimation();
            }
        };

        Closing += OnPreviewClosing;
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => _copyAction(_item);

    private void OnOpenLocationClick(object sender, RoutedEventArgs e) => _openLocationAction(_item);

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseWithAnimation();

    private void OnPreviewClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        CloseWithAnimation();
    }

    private async void CloseWithAnimation()
    {
        if (_isClosingAnimated) return;
        _isClosingAnimated = true;
        IsHitTestVisible = false;

        await WindowAnimationHelper.AnimateDialogCloseAsync(
            PreviewFrame, PreviewScale, PreviewTranslate, durationMs: 135, endScale: 0.93, endOffsetY: 8);

        _allowClose = true;
        Close();
    }
}
