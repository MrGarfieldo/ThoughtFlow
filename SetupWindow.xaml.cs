using System.Windows;
using System.Windows.Controls;
namespace ThoughtFlow;
public partial class SetupWindow : UserControl
{
    private readonly Func<string, Task<IReadOnlyList<string>>> _loadModels;
    private int _loadVersion;
    public event EventHandler? DismissRequested;
    public event EventHandler? Saved;
    public string Endpoint => EndpointPolicy.RequireValid(EndpointBox.Text);
    public string Model => ModelBox.Text.Trim();

    public SetupWindow(string endpoint, string model, Func<string, Task<IReadOnlyList<string>>> loadModels)
    {
        InitializeComponent();
        _loadModels = loadModels;
        EndpointBox.Text = endpoint;
        ModelBox.Text = model;
        Loaded += async (_, _) =>
        {
            EndpointBox.Focus();
            EndpointBox.SelectAll();
            await LoadModelsAsync();
        };
    }

    private async void RefreshModels_Click(object sender, RoutedEventArgs e) => await LoadModelsAsync();

    /// <summary>Fills the model list from Ollama; typing a name by hand still works if it can't be reached.</summary>
    private async Task LoadModelsAsync()
    {
        var version = ++_loadVersion;
        if (!EndpointPolicy.TryNormalize(EndpointBox.Text, out var endpoint, out _))
        {
            ModelHint.Text = "Enter a valid address to see installed models.";
            return;
        }
        ModelHint.Text = "Looking for installed models…";
        RefreshModelsButton.IsEnabled = false;
        try
        {
            var models = await _loadModels(endpoint);
            if (version != _loadVersion) return;
            var typed = ModelBox.Text;
            ModelBox.ItemsSource = models;
            ModelBox.Text = typed;
            ModelHint.Text = models.Count == 0
                ? "Ollama is running but has no models yet. Run “ollama pull llama3.2” first."
                : models.Count == 1 ? "1 model installed. Pick it or type another name." : $"{models.Count} models installed. Pick one or type a name.";
        }
        catch
        {
            if (version != _loadVersion) return;
            ModelBox.ItemsSource = null;
            ModelHint.Text = "Couldn’t reach Ollama at that address, so type the model name (for example llama3.2).";
        }
        finally
        {
            if (version == _loadVersion) RefreshModelsButton.IsEnabled = true;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!EndpointPolicy.TryNormalize(EndpointBox.Text, out _, out var endpointError))
        {
            ShowValidation(endpointError);
            return;
        }
        if (Model.Length == 0)
        {
            ShowValidation("Enter the name of a model installed in Ollama.");
            return;
        }
        Saved?.Invoke(this, EventArgs.Empty);
    }

    private void ShowValidation(string message)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke(this, EventArgs.Empty);
}
