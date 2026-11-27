using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Charon.App.Services;
using Charon.Core.Models;
using Microsoft.Win32;

namespace Charon.App.Views;

public partial class SettingsWindow : Window
{
    private uint _capturedModifiers;
    private uint _capturedVk;
    private bool _isClosingAnimated;
    private bool _allowClose;

    public string ResultStorageRoot { get; private set; }
    public int ResultLargeFileThresholdMb { get; private set; }
    public bool ResultAutoStart { get; private set; }
    public bool ResultAutoRemoveAfterDragOut { get; private set; }
    public uint ResultHotkeyModifiers => _capturedModifiers;
    public uint ResultHotkeyVirtualKey => _capturedVk;

    public SettingsWindow(AppSettings currentSettings, bool isAutoStartEnabled)
    {
        InitializeComponent();

        _capturedModifiers = currentSettings.HotkeyModifiers;
        _capturedVk = currentSettings.HotkeyVirtualKey;

        ResultStorageRoot = currentSettings.StorageRootPath;
        ResultLargeFileThresholdMb = currentSettings.LargeFileThresholdMb;
        ResultAutoStart = isAutoStartEnabled;
        ResultAutoRemoveAfterDragOut = currentSettings.AutoRemoveAfterDragOut;

        HotkeyBox.Text = currentSettings.FormatHotkeyDisplay();
        StoragePathBox.Text = currentSettings.ResolveStorageRoot();
        ThresholdBox.Text = currentSettings.LargeFileThresholdMb.ToString();
        AutoStartCheck.IsChecked = isAutoStartEnabled;
        AutoRemoveCheck.IsChecked = currentSettings.AutoRemoveAfterDragOut;

        Loaded += (_, _) => WindowAnimationHelper.AnimateDialogOpen(
            DialogFrame, DialogScale, DialogTranslate, durationMs: 170, startScale: 0.94, startOffsetY: 10);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !HotkeyBox.IsKeyboardFocusWithin)
            {
                e.Handled = true;
                CloseWithAnimation(false);
            }
        };

        Closing += OnSettingsClosing;
    }

    private void OnHeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OnHotkeyBoxGotFocus(object sender, RoutedEventArgs e)
    {
        HotkeyHintText.Text = "请直接按下新的组合键...";
    }

    private void OnHotkeyBoxLostFocus(object sender, RoutedEventArgs e)
    {
        HotkeyHintText.Text = "点击输入框后按下组合键（需包含 Ctrl / Alt / Shift 之一）";
    }

    private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        uint mods = 0;
        var kbMods = Keyboard.Modifiers;
        if ((kbMods & ModifierKeys.Control) != 0) mods |= AppSettings.ModControl;
        if ((kbMods & ModifierKeys.Alt) != 0) mods |= AppSettings.ModAlt;
        if ((kbMods & ModifierKeys.Shift) != 0) mods |= AppSettings.ModShift;

        if (mods == 0)
        {
            HotkeyHintText.Text = "请至少搭配 Ctrl、Alt 或 Shift 修饰键";
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;

        _capturedModifiers = mods;
        _capturedVk = vk;

        var preview = new AppSettings { HotkeyModifiers = mods, HotkeyVirtualKey = vk };
        HotkeyBox.Text = preview.FormatHotkeyDisplay();
        HotkeyHintText.Text = "已录入新快捷键，点击“保存设置”生效";
    }

    private void OnResetHotkeyClick(object sender, RoutedEventArgs e)
    {
        _capturedModifiers = AppSettings.ModAlt;
        _capturedVk = AppSettings.VkSpace;
        HotkeyBox.Text = "Alt + Space";
        HotkeyHintText.Text = "已恢复默认快捷键 Alt + Space";
    }

    private void OnBrowseStorageClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 Charon 本地数据与缓存目录",
            InitialDirectory = StoragePathBox.Text
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ResultStorageRoot = dialog.FolderName;
            StoragePathBox.Text = dialog.FolderName;
        }
    }

    private void OnResetStorageClick(object sender, RoutedEventArgs e)
    {
        ResultStorageRoot = string.Empty;
        StoragePathBox.Text = AppSettings.DefaultLocalAppDataRoot;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(ThresholdBox.Text.Trim(), out int mb) && mb >= 1 && mb <= 10240)
            ResultLargeFileThresholdMb = mb;
        else
            ResultLargeFileThresholdMb = 100;

        ResultAutoStart = AutoStartCheck.IsChecked == true;
        ResultAutoRemoveAfterDragOut = AutoRemoveCheck.IsChecked == true;

        CloseWithAnimation(true);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => CloseWithAnimation(false);

    private void OnSettingsClosing(object? sender, CancelEventArgs e)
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
            DialogFrame, DialogScale, DialogTranslate, durationMs: 130, endScale: 0.94, endOffsetY: 8);

        _allowClose = true;
        if (ComponentDispatcher.IsThreadModal)
            DialogResult = result;
        else
            Close();
    }
}
