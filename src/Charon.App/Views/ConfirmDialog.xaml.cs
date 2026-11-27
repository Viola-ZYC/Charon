using System.Windows;

namespace Charon.App.Views;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string message, string title = "确认删除")
    {
        InitializeComponent();
        TitleBlock.Text = title;
        MessageBlock.Text = message;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
