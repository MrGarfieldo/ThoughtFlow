using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace ThoughtFlow;

public partial class SettingsWindow : UserControl
{
    private readonly Settings _settings;
    public event EventHandler? DismissRequested;
    public event EventHandler? Saved;

    public SettingsWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        UserNameBox.Text = settings.UserName;
        UserContextBox.Text = settings.UserContext;
        ResponseStyleBox.Text = settings.ResponseStyle;
        ProblemInstructionBox.Text = settings.ProblemInstruction;
        DecisionInstructionBox.Text = settings.DecisionInstruction;
        IdeaInstructionBox.Text = settings.IdeaInstruction;
        PlanInstructionBox.Text = settings.PlanInstruction;
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        VersionText.Text = version is null ? "" : $"Version {version.Major}.{version.Minor}.{version.Build}";
    }

    public Settings UpdatedSettings => _settings;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.UserName = UserNameBox.Text.Trim();
        _settings.UserContext = UserContextBox.Text.Trim();
        _settings.ResponseStyle = ResponseStyleBox.Text.Trim();
        _settings.ProblemInstruction = ProblemInstructionBox.Text.Trim();
        _settings.DecisionInstruction = DecisionInstructionBox.Text.Trim();
        _settings.IdeaInstruction = IdeaInstructionBox.Text.Trim();
        _settings.PlanInstruction = PlanInstructionBox.Text.Trim();
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke(this, EventArgs.Empty);

    private void GitHub_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string url } ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            (uri.Host != "github.com" && uri.Host != "www.github.com")) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { /* no default browser: ignore */ }
    }
}
