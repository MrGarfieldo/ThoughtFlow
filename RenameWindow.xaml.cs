using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
namespace ThoughtFlow;
public partial class RenameWindow : UserControl
{
    public event EventHandler? DismissRequested;
    public event EventHandler? Saved;
    public string NewTitle => TitleBox.Text.Trim();
    public RenameWindow(string title)
    {
        InitializeComponent();
        TitleBox.Text = title;
        TitleBox.SelectAll();
        Loaded += (_, _) => TitleBox.Focus();
    }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (NewTitle.Length == 0)
        {
            ValidationText.Text = "Enter a conversation name.";
            ValidationText.Visibility = Visibility.Visible;
            return;
        }
        Saved?.Invoke(this, EventArgs.Empty);
    }
    private void Close_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke(this, EventArgs.Empty);
    private void TitleBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Save_Click(sender, new RoutedEventArgs());
    }
}
