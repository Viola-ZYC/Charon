using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Charon.App.Services;

namespace Charon.App.Views;

public partial class ConfirmDialog : Window
{
    private bool _isClosingAnimated;
    private bool _allowClose;

    public ConfirmDialog(string message, string title = "确认删除")
    {
        InitializeComponent();
        TitleBlock.Text = title;
        MessageBlock.Text = message;

        Loaded += (_, _) => WindowAnimationHelper.AnimateDialogOpen(
            DialogFrame, DialogScale, DialogTranslate, durationMs: 155, startScale: 0.93, startOffsetY: 8);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseWithAnimation(false);
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CloseWithAnimation(true);
            }
        };

        Closing += OnDialogClosing;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => CloseWithAnimation(true);

    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseWithAnimation(false);

    private void OnDialogClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        CloseWithAnimation(false);
    }

    private async void CloseWithAnimation(bool result)
    {
        if (_isClosingAnimated) return;
        _isClosingAnimated = true;
        IsHitTestVisible = false;

        await WindowAnimationHelper.AnimateDialogCloseAsync(
            DialogFrame, DialogScale, DialogTranslate, durationMs: 120, endScale: 0.93, endOffsetY: 6);

        _allowClose = true;
        if (ComponentDispatcher.IsThreadModal)
            DialogResult = result;
        else
            Close();
    }
}
