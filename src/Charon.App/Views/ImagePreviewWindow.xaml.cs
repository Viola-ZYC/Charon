using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Charon.App.Services;
using Charon.App.ViewModels;

namespace Charon.App.Views;

public partial class ImagePreviewWindow : Window
{
    private readonly TransferItemViewModel _item;
    private readonly Action<TransferItemViewModel> _copyAction;
    private readonly Action<TransferItemViewModel> _openLocationAction;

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

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => _copyAction(_item);

    private void OnOpenLocationClick(object sender, RoutedEventArgs e) => _openLocationAction(_item);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
