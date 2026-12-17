using System.Windows;
using System.Windows.Controls;

namespace ThoughtFlow;

public partial class AppDialogWindow : UserControl
{
    private readonly bool _isConfirmation;
    public event EventHandler? DismissRequested;
    public event EventHandler? Confirmed;

    public AppDialogWindow(string title, string message, bool isConfirmation = false, bool isDestructive = false)
    {
        InitializeComponent();
        Heading.Text = title;
        BodyText.Text = message;
        _isConfirmation = isConfirmation;
        if (isDestructive)
        {
            DialogIcon.Text = "\uE74D";
            AcceptButton.Content = "Delete";
            AcceptButton.Style = (Style)FindResource("DangerButton");
        }
        else if (!isConfirmation)
        {
            DialogIcon.Text = "\uE946";
            DialogIcon.Foreground = (System.Windows.Media.Brush)FindResource("Accent");
            DialogIconPlate.Background = (System.Windows.Media.Brush)FindResource("AccentSurface");
        }
        if (isConfirmation)
        {
            CancelButton.Visibility = Visibility.Visible;
            CancelButton.IsDefault = isDestructive;
            AcceptButton.IsDefault = !isDestructive;
        }
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (_isConfirmation) Confirmed?.Invoke(this, EventArgs.Empty);
        else DismissRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke(this, EventArgs.Empty);
}
