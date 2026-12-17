using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace ThoughtFlow;

public partial class MainWindow : Window
{
    // Do not follow redirects: an HTTPS Ollama endpoint must not be able to redirect
    // prompt data to an unencrypted HTTP destination.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectCallback = ConnectPreferringIPv4Async })
    {
        Timeout = TimeSpan.FromMinutes(5)
    };

    /// <summary>
    /// Ollama listens on 127.0.0.1, but "localhost" resolves to ::1 first and Windows takes ~2 s
    /// to give up on a refused IPv6 connection. Trying IPv4 addresses first removes that delay.
    /// </summary>
    private static async ValueTask<Stream> ConnectPreferringIPv4Async(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = System.Net.IPAddress.TryParse(host, out var literal)
            ? new[] { literal }
            : await System.Net.Dns.GetHostAddressesAsync(host, token);
        Exception? lastError = null;
        foreach (var address in addresses.OrderBy(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 0 : 1))
        {
            var socket = new System.Net.Sockets.Socket(address.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new System.Net.IPEndPoint(address, context.DnsEndPoint.Port), token);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                socket.Dispose();
                lastError = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw lastError ?? new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
    }
    private readonly ObservableCollection<Conversation> _conversations = new();
    private readonly ObservableCollection<ChatMessage> _messages = new();
    private readonly ObservableCollection<Conversation> _openTabs = new();
    private readonly ICollectionView _conversationView;
    private readonly string _dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThoughtFlow");
    private readonly string _settingsFile;
    private readonly string _conversationsFile;
    private readonly string[] _legacyConversationFiles;
    private readonly string _legacyConversationsFile;
    private Conversation? _active;
    private string _endpoint = EndpointPolicy.LocalDefault;
    private string _model = "llama3.2";
    private bool _showArchived;
    private bool _sidebarVisible = true;
    private bool _saveErrorShown;
    private bool _canSaveSettings = true;
    private bool _canSaveConversations = true;
    private bool _synchronizingSelections;
    private bool _loadingDraft;
    private Settings _settings = new();
    private List<Guid> _savedTabIds = new();
    private bool _endpointWasRejected;
    private bool _isSending;
    private CancellationTokenSource? _sendCts;
    private bool _checkingConnection;
    private bool _isConnected;
    private string _searchQuery = "";
    private readonly bool _usingFallbackStorage;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(20) };

    public MainWindow()
    {
        InitializeComponent();
        WindowChromeHelper.EnableDarkTitleBar(this);
        _settingsFile = Path.Combine(_dataDir, "settings.json");
        (_conversationsFile, _usingFallbackStorage) = StoragePaths.ResolveConversationsFile(AppContext.BaseDirectory, _dataDir);
        _legacyConversationFiles = new[]
        {
            Path.Combine(_dataDir, "Chats", "conversations.json"),
            Path.Combine(_dataDir, "conversations.json")
        };
        _legacyConversationsFile = Path.Combine(_dataDir, "conversations.json");
        MessageList.ItemsSource = _messages;
        ChatTabs.ItemsSource = _openTabs;
        _conversationView = CollectionViewSource.GetDefaultView(_conversations);
        _conversationView.Filter = item => item is Conversation chat && chat.IsArchived == _showArchived && ConversationText.Matches(chat, _searchQuery);
        ConversationList.ItemsSource = _conversationView;
        LoadData();
        // Keep the status honest: re-check Ollama while the app is open (e.g. after you start it).
        _statusTimer.Tick += async (_, _) => await CheckConnectionAsync();
        _statusTimer.Start();
        Activated += async (_, _) => { if (!_isConnected) await CheckConnectionAsync(); };
        if (_endpointWasRejected)
            ShowInfoOverlay("Ollama address reset", "The saved Ollama address was invalid or used unencrypted HTTP for a remote server. ThoughtFlow reset it to the local address (http://localhost:11434). Review it in Connection settings (bottom of the sidebar) before sending prompts.");
        RestoreOpenTabs();
        UpdateConversationEmptyState();
        UpdatePromptPlaceholder();
        _ = CheckConnectionAsync();
    }

    private void NewChat_Click(object sender, RoutedEventArgs e)
    {
        // An untouched chat is already a fresh start: reuse it instead of piling up empty "New chat"s.
        if (_active is { Messages.Count: 0 } blank && !blank.IsArchived && _conversations.Contains(blank))
        {
            blank.ModeName = "";
            blank.AiInstruction = "";
            if (!blank.IsTitleCustomized) blank.Title = ConversationText.UniqueTitle("New chat", OtherTitles(blank));
            SetPromptDraft("");
            blank.Draft = "";
            ConversationList.Items.Refresh();
            ChatTabs.Items.Refresh();
            SaveData();
            PromptInput.Focus();
            return;
        }
        StartConversation();
    }

    private IEnumerable<string> OtherTitles(Conversation? except) =>
        _conversations.Where(c => !ReferenceEquals(c, except)).Select(c => c.Title);

    private void ChatTabScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer || viewer.ExtentWidth <= viewer.ViewportWidth) return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e) => SetSidebarVisible(!_sidebarVisible);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && OverlayHost.Visibility == Visibility.Visible)
        {
            HideOverlay();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && _isSending)
        {
            _sendCts?.Cancel();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.B && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            SetSidebarVisible(!_sidebarVisible);
            e.Handled = true;
        }
    }

    private void SetSidebarVisible(bool isVisible)
    {
        _sidebarVisible = isVisible;
        SidebarPanel.Visibility = isVisible ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = isVisible ? new GridLength(272) : new GridLength(0);
        var label = isVisible ? "Hide conversations" : "Show conversations";
        ToggleSidebarButton.ToolTip = label + " (Ctrl+B)";
        AutomationProperties.SetName(ToggleSidebarButton, label);
    }

    private void StartConversation(Conversation? conversation = null)
    {
        if (_showArchived)
        {
            _showArchived = false;
            ArchiveViewLabel.Text = "Archived";
            ConversationHeading.Text = "Chats";
            _conversationView.Refresh();
        }
        conversation ??= new Conversation { Title = NextUntitledTitle(), UpdatedAt = DateTime.Now };
        _conversations.Insert(0, conversation);
        ActivateConversation(conversation);
        UpdateConversationEmptyState();
        PromptInput.Focus();
    }

    private string NextUntitledTitle()
    {
        var number = 1;
        string title;
        do { title = number == 1 ? "New chat" : $"New chat {number}"; number++; }
        while (_conversations.Any(c => string.Equals(c.Title, title, StringComparison.OrdinalIgnoreCase)));
        return title;
    }

    private void RestoreOpenTabs()
    {
        foreach (var id in _savedTabIds)
        {
            var conversation = _conversations.FirstOrDefault(c => c.Id == id);
            if (conversation is not null && !_openTabs.Contains(conversation)) _openTabs.Add(conversation);
        }
        if (_openTabs.Count == 0)
        {
            var recent = _conversations.FirstOrDefault(c => !c.IsArchived);
            if (recent is not null) _openTabs.Add(recent);
        }
        if (_openTabs.Count > 0) ActivateConversation(_openTabs[0]);
        else StartConversation();
    }

    private void ArchiveView_Click(object sender, RoutedEventArgs e)
    {
        _showArchived = !_showArchived;
        ArchiveViewLabel.Text = _showArchived ? "All chats" : "Archived";
        ConversationHeading.Text = _showArchived ? "Archived chats" : "Chats";
        AutomationProperties.SetName(ArchiveViewButton, _showArchived ? "Show all conversations" : "Show archived conversations");
        _conversationView.Refresh();
        _synchronizingSelections = true;
        if (_active is not null && _conversations.Contains(_active))
            ConversationList.SelectedItem = _active.IsArchived == _showArchived ? _active : null;
        else if (ConversationList.Items.Count > 0)
            ConversationList.SelectedIndex = 0;
        else
            ConversationList.SelectedIndex = -1;
        _synchronizingSelections = false;
        UpdateConversationEmptyState();
    }

    private void GuidedCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode }) return;
        // Starting from a card while the open chat is still empty reuses that chat.
        var reuse = _active is { Messages.Count: 0 } blank && !blank.IsArchived && _conversations.Contains(blank) ? _active : null;
        var conversation = reuse ?? new Conversation { Title = NextUntitledTitle(), UpdatedAt = DateTime.Now };
        switch (mode)
        {
            case "problem":
                conversation.ModeName = "Problem clarity";
                conversation.AiInstruction = _settings.ProblemInstruction;
                conversation.Draft = "Help me understand this problem: ";
                break;
            case "decision":
                conversation.ModeName = "Decision support";
                conversation.AiInstruction = _settings.DecisionInstruction;
                conversation.Draft = "I’m facing a decision. Help me weigh my options: ";
                break;
            case "idea":
                conversation.ModeName = "Idea exploration";
                conversation.AiInstruction = _settings.IdeaInstruction;
                conversation.Draft = "I have an idea I’d like to explore: ";
                break;
            case "plan":
                conversation.ModeName = "Planning";
                conversation.AiInstruction = _settings.PlanInstruction;
                conversation.Draft = "Help me turn this goal into a practical plan: ";
                break;
            default:
                return;
        }
        if (!conversation.IsTitleCustomized)
            conversation.Title = ConversationText.UniqueTitle(conversation.ModeName, OtherTitles(conversation));
        if (reuse is not null)
        {
            conversation.UpdatedAt = DateTime.Now;
            SetPromptDraft(conversation.Draft);
            ConversationList.Items.Refresh();
            ChatTabs.Items.Refresh();
            SaveData();
        }
        else StartConversation(conversation);
        PromptInput.CaretIndex = PromptInput.Text.Length;
        PromptInput.Focus();
    }

    private void ChatTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Conversation conversation }) ActivateConversation(conversation);
    }

    private void CloseChatTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { Tag: Conversation conversation }) return;
        var tabIndex = _openTabs.IndexOf(conversation);
        if (tabIndex < 0) return;
        _openTabs.RemoveAt(tabIndex);
        if (ReferenceEquals(_active, conversation))
        {
            _active = null;
            _messages.Clear();
            if (_openTabs.Count > 0) ActivateConversation(_openTabs[Math.Min(tabIndex, _openTabs.Count - 1)]);
            else
            {
                _synchronizingSelections = true;
                ConversationList.SelectedIndex = -1;
                _synchronizingSelections = false;
                SetPromptDraft("");
                RefreshChat();
            }
        }
        ChatTabs.Items.Refresh();
        SaveData();
    }

    private void ActivateConversation(Conversation conversation)
    {
        if (!_openTabs.Contains(conversation)) _openTabs.Add(conversation);
        _active = conversation;
        foreach (var tab in _openTabs) tab.IsActiveTab = tab.Id == conversation.Id;
        _messages.Clear();
        foreach (var message in conversation.Messages) _messages.Add(message);
        SetPromptDraft(conversation.Draft);
        _synchronizingSelections = true;
        ConversationList.SelectedItem = conversation.IsArchived == _showArchived ? conversation : null;
        _synchronizingSelections = false;
        ChatTabs.Items.Refresh();
        RefreshChat();
        UpdateConversationEmptyState();
        SaveData();
    }

    private void ConversationMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is ContextMenu menu)
        {
            if (menu.Items.Count > 1 && menu.Items[1] is MenuItem archiveItem)
                archiveItem.Header = _showArchived ? "Unarchive" : "Archive";
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private Conversation? GetConversationFromMenu(object sender)
    {
        return sender is MenuItem { Parent: ContextMenu menu } && menu.PlacementTarget is Button { Tag: Conversation conversation }
            ? conversation : null;
    }

    private void RenameConversation_Click(object sender, RoutedEventArgs e)
    {
        var conversation = GetConversationFromMenu(sender);
        if (conversation is null) return;
        var dialog = new RenameWindow(conversation.Title);
        dialog.DismissRequested += (_, _) => HideOverlay();
        dialog.Saved += (_, _) =>
        {
            conversation.Title = dialog.NewTitle;
            conversation.IsTitleCustomized = true;
            ConversationList.Items.Refresh();
            ChatTabs.Items.Refresh();
            HideOverlay();
            SaveData();
        };
        ShowOverlay(dialog);
    }

    private void ArchiveConversation_Click(object sender, RoutedEventArgs e)
    {
        var conversation = GetConversationFromMenu(sender);
        if (conversation is null) return;
        conversation.IsArchived = !_showArchived;
        RefreshConversationList();
        SaveData();
    }

    private void DeleteConversation_Click(object sender, RoutedEventArgs e)
    {
        var conversation = GetConversationFromMenu(sender);
        if (conversation is null) return;
        var confirmation = new AppDialogWindow("Delete conversation", $"Delete “{conversation.Title}” and its messages? This can’t be undone.", isConfirmation: true, isDestructive: true);
        confirmation.DismissRequested += (_, _) => HideOverlay();
        confirmation.Confirmed += (_, _) =>
        {
            HideOverlay();
            DeleteConversation(conversation);
        };
        ShowOverlay(confirmation);
    }

    private void ExportConversation_Click(object sender, RoutedEventArgs e)
    {
        var conversation = GetConversationFromMenu(sender);
        if (conversation is null) return;
        var dialog = new SaveFileDialog
        {
            Title = "Export conversation",
            FileName = ConversationText.FileNameFor(conversation),
            DefaultExt = ".md",
            Filter = "Markdown (*.md)|*.md|Text file (*.txt)|*.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, ConversationText.ToMarkdown(conversation), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            ShowInfoOverlay("Couldn’t export", "ThoughtFlow couldn’t write that file: " + ex.Message);
        }
    }

    private async void CopyMessage_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ChatMessage message } button) return;
        try { Clipboard.SetText(message.Content); }
        catch { return; } // the clipboard can be briefly locked by another app
        var original = button.Content;
        button.Content = "Copied";
        AutomationProperties.SetName(button, "Copied");
        await Task.Delay(1400);
        button.Content = original;
        AutomationProperties.SetName(button, "Copy reply");
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchQuery = SearchBox.Text;
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchButton.Visibility = SearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _conversationView.Refresh();
        _synchronizingSelections = true;
        ConversationList.SelectedItem = _active is not null && _active.IsArchived == _showArchived && ConversationText.Matches(_active, _searchQuery) ? _active : null;
        _synchronizingSelections = false;
        UpdateConversationEmptyState();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void DeleteConversation(Conversation conversation)
    {
        var tabIndex = _openTabs.IndexOf(conversation);
        if (tabIndex >= 0) _openTabs.RemoveAt(tabIndex);
        if (ReferenceEquals(_active, conversation))
        {
            _active = null;
            _messages.Clear();
            if (_openTabs.Count > 0) ActivateConversation(_openTabs[Math.Min(tabIndex, _openTabs.Count - 1)]);
        }
        _conversations.Remove(conversation);
        ChatTabs.Items.Refresh();
        RefreshConversationList();
        SaveData();
    }

    private void RefreshConversationList()
    {
        _conversationView.Refresh();
        if (_active is not null && _conversations.Contains(_active))
        {
            _synchronizingSelections = true;
            ConversationList.SelectedItem = _active.IsArchived == _showArchived ? _active : null;
            _synchronizingSelections = false;
            UpdateConversationEmptyState();
            return;
        }
        ConversationList.SelectedIndex = -1;
        if (ConversationList.Items.Count > 0) ConversationList.SelectedIndex = 0;
        else
        {
            _active = null;
            _messages.Clear();
            RefreshChat();
        }
        UpdateConversationEmptyState();
    }

    private void ConversationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_synchronizingSelections) return;
        if (ConversationList.SelectedItem is not Conversation conversation) return;
        ActivateConversation(conversation);
    }

    private void UpdateConversationEmptyState()
    {
        var isEmpty = ConversationList.Items.Count == 0;
        ConversationEmpty.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        ConversationEmptyTitle.Text = string.IsNullOrWhiteSpace(_searchQuery) ? "No chats here yet" : "No matching chats";
        ConversationEmptyHint.Text = !string.IsNullOrWhiteSpace(_searchQuery)
            ? $"Nothing matches “{_searchQuery.Trim()}”. Try another word."
            : _showArchived
                ? "Conversations you archive will appear here."
                : "Start a new conversation to begin.";
    }

    private void PromptInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePromptPlaceholder();
        if (!_loadingDraft && _active is not null) _active.Draft = PromptInput.Text;
    }

    private void SetPromptDraft(string draft)
    {
        _loadingDraft = true;
        PromptInput.Text = draft;
        _loadingDraft = false;
        UpdatePromptPlaceholder();
    }

    private void UpdatePromptPlaceholder()
    {
        if (PromptPlaceholder is not null && PromptInput is not null)
            PromptPlaceholder.Visibility = string.IsNullOrEmpty(PromptInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_isSending) { _sendCts?.Cancel(); return; }
        await SendPromptAsync();
    }

    private void SetSending(bool isSending)
    {
        _isSending = isSending;
        BusyOverlay.Visibility = isSending ? Visibility.Visible : Visibility.Collapsed;
        SendButton.Content = isSending ? "" : "";
        SendButton.ToolTip = isSending ? "Stop (Esc)" : "Send (Ctrl+Enter)";
        AutomationProperties.SetName(SendButton, isSending ? "Stop generating" : "Send message");
    }

    private bool IsNearBottom() => MessageScroll.ScrollableHeight - MessageScroll.VerticalOffset < 80;

    private async void PromptInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            await SendPromptAsync();
        }
    }

    private async Task SendPromptAsync()
    {
        var text = PromptInput.Text.Trim();
        if (text.Length == 0 || _isSending) return;
        if (_active is null) StartConversation();
        var active = _active!;
        SetPromptDraft("");
        active.Draft = ""; // SetPromptDraft skips the draft sync, so clear the sent text explicitly
        var userMessage = new ChatMessage { Role = "user", Content = text, IsUser = true };
        active.Messages.Add(userMessage);
        _messages.Add(userMessage);
        if (!active.IsTitleCustomized && active.Messages.Count == 1) active.Title = text.Length > 38 ? text[..38].TrimEnd() + "…" : text;
        TouchConversation(active);
        RefreshChat();
        SaveData();

        BusyText.Text = "Thinking…";
        SetSending(true);
        _sendCts = new CancellationTokenSource();
        var token = _sendCts.Token;
        ChatMessage? assistantMessage = null;
        try
        {
            var context = active.Messages.Where(m => !m.IsError).TakeLast(40).Select(m => new { role = m.Role, content = m.Content });
            var systemInstruction = "You are ThoughtFlow, a calm and thoughtful thinking partner. Help the user clarify what matters, consider options, and choose a useful next step. Be warm, concise, curious, and nonjudgmental. Ask one focused question when more context would help. Do not claim certainty you do not have.";
            var userContext = new List<string>();
            if (!string.IsNullOrWhiteSpace(_settings.UserName)) userContext.Add("The user prefers to be called " + _settings.UserName + ".");
            if (!string.IsNullOrWhiteSpace(_settings.UserContext)) userContext.Add("Helpful context about the user: " + _settings.UserContext);
            if (!string.IsNullOrWhiteSpace(_settings.ResponseStyle)) userContext.Add("The user’s response preferences: " + _settings.ResponseStyle);
            if (userContext.Count > 0) systemInstruction += "\n\nAbout the user:\n" + string.Join("\n", userContext);
            if (!string.IsNullOrWhiteSpace(active.AiInstruction)) systemInstruction += "\n\nFor this conversation: " + active.AiInstruction;
            var messages = new[] { new { role = "system", content = systemInstruction } }.Concat(context).ToArray();
            var body = new { model = _model, stream = true, messages };
            var endpoint = EndpointPolicy.RequireValid(_endpoint);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(endpoint + "/"), "api/chat")) { Content = JsonContent.Create(body) };
            // Stream the reply token by token so it appears as it is written.
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode)
            {
                var detail = await response.Content.ReadAsStringAsync(token);
                throw new InvalidOperationException(ExplainOllamaError(response.StatusCode, detail));
            }

            assistantMessage = new ChatMessage { Role = "assistant", IsStreaming = true };
            active.Messages.Add(assistantMessage);
            if (ReferenceEquals(_active, active)) { _messages.Add(assistantMessage); RefreshChat(); }
            BusyText.Text = "Writing…";

            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var reply = new StringBuilder();
            var sinceFlush = Stopwatch.StartNew();
            string? line;
            while ((line = await reader.ReadLineAsync(token)) is not null)
            {
                if (line.Length == 0) continue;
                using var chunk = JsonDocument.Parse(line);
                var root = chunk.RootElement;
                if (root.TryGetProperty("error", out var error)) throw new InvalidOperationException("Ollama reported an error: " + error.GetString());
                if (root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var content)) reply.Append(content.GetString());
                if (root.TryGetProperty("done", out var done) && done.GetBoolean()) break;
                if (sinceFlush.ElapsedMilliseconds >= 60)
                {
                    var follow = IsNearBottom();
                    assistantMessage.Content = reply.ToString();
                    if (follow && ReferenceEquals(_active, active)) MessageScroll.ScrollToEnd();
                    sinceFlush.Restart();
                }
            }
            var answer = reply.ToString().Trim();
            assistantMessage.Content = answer.Length > 0 ? answer : "I didn’t get a response that time. Try again with a little more detail.";
            assistantMessage.IsStreaming = false;
            TouchConversation(active);
            SaveData();
            if (ReferenceEquals(_active, active)) MessageScroll.ScrollToEnd();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stopped by the user: keep whatever was written so far.
            if (assistantMessage is not null)
            {
                assistantMessage.IsStreaming = false;
                if (string.IsNullOrWhiteSpace(assistantMessage.Content))
                {
                    active.Messages.Remove(assistantMessage);
                    _messages.Remove(assistantMessage);
                }
                else assistantMessage.Content = assistantMessage.Content.TrimEnd() + "\n\n_(stopped)_";
            }
            TouchConversation(active);
            SaveData();
            if (ReferenceEquals(_active, active)) RefreshChat();
        }
        catch (Exception ex)
        {
            if (assistantMessage is not null)
            {
                // Drop an empty half-made reply; keep partial text if the stream broke mid-way.
                assistantMessage.IsStreaming = false;
                if (string.IsNullOrWhiteSpace(assistantMessage.Content)) { active.Messages.Remove(assistantMessage); _messages.Remove(assistantMessage); }
            }
            var errorMessage = new ChatMessage { Role = "assistant", IsError = true, Content = ex is HttpRequestException || ex is TaskCanceledException
                ? $"I can’t reach Ollama. Check that it’s running at {_endpoint}, then try again. You can change the address or model in Connection settings at the bottom of the sidebar."
                : ex.Message };
            active.Messages.Add(errorMessage);
            if (ReferenceEquals(_active, active)) _messages.Add(errorMessage);
            SaveData();
            if (ReferenceEquals(_active, active)) RefreshChat();
        }
        finally
        {
            _sendCts?.Dispose();
            _sendCts = null;
            SetSending(false);
            PromptInput.Focus();
        }
    }

    private static string ExplainOllamaError(System.Net.HttpStatusCode status, string detail)
    {
        if ((int)status == 404) return "Ollama is running, but that model isn’t available. Download it in Ollama or choose an installed model in Connection settings.";
        if (detail.Length > 600) detail = detail[..600] + "…";
        return $"Ollama returned {(int)status}: {detail}";
    }

    /// <summary>Lists models installed in Ollama at <paramref name="endpointText"/>. Throws when Ollama can't be reached.</summary>
    private static async Task<IReadOnlyList<string>> FetchModelsAsync(string endpointText)
    {
        var endpoint = EndpointPolicy.RequireValid(endpointText);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var response = await Http.GetAsync(new Uri(new Uri(endpoint + "/"), "api/tags"), timeout.Token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("Ollama returned " + (int)response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return doc.RootElement.GetProperty("models").EnumerateArray()
            .Select(m => m.GetProperty("name").GetString())
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void StatusPill_Click(object sender, RoutedEventArgs e) => _ = CheckConnectionAsync();

    private async Task CheckConnectionAsync()
    {
        if (_checkingConnection) return;
        _checkingConnection = true;
        try
        {
            var models = await FetchModelsAsync(_endpoint);
            _isConnected = true;
            var match = models.FirstOrDefault(n => string.Equals(n, _model, StringComparison.OrdinalIgnoreCase))
                        ?? models.FirstOrDefault(n => n.StartsWith(_model + ":", StringComparison.OrdinalIgnoreCase));
            if (match is not null) _model = match;
            var isLocal = Uri.TryCreate(_endpoint, UriKind.Absolute, out var endpointUri) && endpointUri.IsLoopback;
            string status, top, brushKey;
            if (models.Count == 0) { status = "Ollama ready · no models"; top = "No model installed"; brushKey = "StatusWarning"; }
            else if (match is null) { status = "Model not installed"; top = $"“{_model}” isn’t installed"; brushKey = "StatusWarning"; }
            else { status = "Ollama connected"; top = isLocal ? "Running on this device" : "Remote Ollama server"; brushKey = "StatusOnline"; }
            ApplyStatus(status, top, brushKey);
        }
        catch
        {
            _isConnected = false;
            ApplyStatus("Ollama not connected", "Ollama not connected", "StatusOffline");
        }
        finally { _checkingConnection = false; }
    }

    private void ApplyStatus(string status, string top, string brushKey)
    {
        var brush = (Brush)FindResource(brushKey);
        ConnectionText.Text = status;
        TopConnectionText.Text = top;
        StatusDot.Fill = brush;
        TopStatusDot.Fill = brush;
        ModelText.Text = "Model: " + _model;
        StatusPill.ToolTip = $"{status} · {_endpoint} · click to check again";
    }

    private void Setup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SetupWindow(_endpoint, _model, FetchModelsAsync);
        dialog.DismissRequested += (_, _) => HideOverlay();
        dialog.Saved += async (_, _) =>
        {
            _endpoint = dialog.Endpoint;
            _model = dialog.Model;
            ModelText.Text = "Model: " + _model;
            HideOverlay();
            SaveData();
            await CheckConnectionAsync();
        };
        ShowOverlay(dialog);
    }

    private void AppSettings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_settings);
        dialog.DismissRequested += (_, _) => HideOverlay();
        dialog.Saved += (_, _) =>
        {
            _settings = dialog.UpdatedSettings;
            HideOverlay();
            SaveData();
        };
        ShowOverlay(dialog);
    }

    private void ShowOverlay(UserControl content)
    {
        OverlayContent.Content = content;
        OverlayHost.Visibility = Visibility.Visible;
        Keyboard.Focus(content);
    }

    private void HideOverlay()
    {
        OverlayHost.Visibility = Visibility.Collapsed;
        OverlayContent.Content = null;
    }

    private void OverlayHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (OverlayCard.IsMouseOver) return;
        HideOverlay();
        e.Handled = true;
    }

    private void ShowInfoOverlay(string title, string message)
    {
        var dialog = new AppDialogWindow(title, message);
        dialog.DismissRequested += (_, _) => HideOverlay();
        ShowOverlay(dialog);
    }

    private void RefreshChat()
    {
        WelcomePanel.Visibility = _messages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        MessageScroll.ScrollToEnd();
    }

    private void LoadData()
    {
        if (File.Exists(_settingsFile))
        {
            try
            {
                var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_settingsFile));
                if (settings is not null)
                {
                    _settings = settings;
                    if (EndpointPolicy.TryNormalize(settings.Endpoint, out var safeEndpoint, out _))
                    {
                        _endpoint = safeEndpoint;
                    }
                    else
                    {
                        _endpoint = EndpointPolicy.LocalDefault;
                        _settings.Endpoint = _endpoint;
                        _endpointWasRejected = true;
                    }
                    _model = settings.Model;
                    _savedTabIds = settings.OpenTabIds ?? new List<Guid>();
                }
            }
            catch
            {
                _canSaveSettings = PreserveCorruptFile(_settingsFile);
                if (!_canSaveSettings)
                    ShowInfoOverlay("Settings need recovery", "ThoughtFlow couldn’t preserve the damaged settings file, so it will leave that file untouched. Check the app data folder before changing settings.");
            }
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_conversationsFile)!);
            // The app folder is read-only (e.g. installed under Program Files): carry its history
            // over to LocalAppData by copying. The original is never modified or deleted.
            var besideApp = StoragePaths.BesideApp(AppContext.BaseDirectory);
            if (_usingFallbackStorage && !File.Exists(_conversationsFile) && File.Exists(besideApp))
                CopyAtomically(besideApp, _conversationsFile);
            if (!File.Exists(_conversationsFile))
            {
                var legacyFile = _legacyConversationFiles.FirstOrDefault(File.Exists);
                if (legacyFile is not null)
                {
                    CopyAtomically(legacyFile, _conversationsFile);
                    if (!FilesMatch(legacyFile, _conversationsFile))
                        throw new IOException("The chat history copy could not be verified.");
                    File.Delete(legacyFile);
                    RemoveMatchingLegacyCopies();
                }
            }
            else
                RemoveMatchingLegacyCopies();

            if (File.Exists(_conversationsFile))
            {
                try
                {
                    var saved = JsonSerializer.Deserialize<List<Conversation>>(File.ReadAllText(_conversationsFile));
                    if (saved is not null)
                    {
                        foreach (var chat in saved.OrderByDescending(c => c.UpdatedAt))
                        {
                            foreach (var message in chat.Messages)
                            {
                                if (message.Role == "user") message.IsUser = true;
                                if (message.Role == "assistant" && (message.Content.StartsWith("I can’t reach Ollama at ", StringComparison.Ordinal) || message.Content.StartsWith("I can’t reach Ollama. ", StringComparison.Ordinal) || message.Content.StartsWith("Ollama returned ", StringComparison.Ordinal))) message.IsError = true;
                            }
                            _conversations.Add(chat);
                        }
                    }
                }
                catch
                {
                    _canSaveConversations = PreserveCorruptFile(_conversationsFile);
                    var message = _canSaveConversations
                        ? "The Chats history file could not be read. ThoughtFlow saved a recovery copy beside it and will start with an empty history."
                        : "The Chats history file could not be read and couldn’t be copied. ThoughtFlow will leave it untouched to avoid overwriting your history.";
                    ShowInfoOverlay("Conversation history needs recovery", message);
                }
            }
        }
        catch
        {
            _canSaveConversations = false;
            ShowInfoOverlay("Chats folder unavailable", "ThoughtFlow couldn’t finish moving or saving conversations beside the app. Any history that wasn’t safely copied was left untouched. Check that the app folder is writable, then restart ThoughtFlow.");
        }
        ModelText.Text = "Model: " + _model;
    }

    private static bool PreserveCorruptFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return true;
            File.Move(path, path + ".recovery-" + Guid.NewGuid().ToString("N"));
            return true;
        }
        catch { return false; }
    }

    private void RemoveMatchingLegacyCopies()
    {
        foreach (var legacyFile in _legacyConversationFiles)
        {
            if (!File.Exists(legacyFile)) continue;
            if (FilesMatch(legacyFile, _conversationsFile))
                File.Delete(legacyFile);
            else
                ShowInfoOverlay("Older chat copy kept", "ThoughtFlow found another conversation file in LocalAppData that differs from the copy beside the app. It kept that file untouched to avoid losing conversations.");
        }
    }

    private static bool FilesMatch(string firstPath, string secondPath)
    {
        using var first = File.OpenRead(firstPath);
        using var second = File.OpenRead(secondPath);
        return first.Length == second.Length && CryptographicOperations.FixedTimeEquals(SHA256.HashData(first), SHA256.HashData(second));
    }

    private static void CopyAtomically(string sourcePath, string destinationPath)
    {
        var tempPath = destinationPath + ".migration-" + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(sourcePath, tempPath);
            File.Move(tempPath, destinationPath);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    private void TouchConversation(Conversation conversation)
    {
        conversation.UpdatedAt = DateTime.Now;
        var oldIndex = _conversations.IndexOf(conversation);
        if (oldIndex > 0) _conversations.Move(oldIndex, 0);
        ConversationList.Items.Refresh();
        ChatTabs.Items.Refresh(); // keep tab titles in step with auto-titled chats
    }

    private void SaveData()
    {
        try
        {
            Directory.CreateDirectory(_dataDir);
            if (_canSaveSettings)
            {
                _settings.Endpoint = _endpoint;
                _settings.Model = _model;
                _settings.OpenTabIds = _openTabs.Select(tab => tab.Id).ToList();
                WriteAtomically(_settingsFile, JsonSerializer.Serialize(_settings));
            }
            if (_canSaveConversations) WriteAtomically(_conversationsFile, JsonSerializer.Serialize(_conversations));
            if (ConversationList.ItemsSource is not null) ConversationList.Items.Refresh();
        }
        catch
        {
            if (!_saveErrorShown)
            {
                _saveErrorShown = true;
                ShowInfoOverlay("Could not save", "ThoughtFlow couldn’t save your changes. Check that your local app data folder is writable.");
            }
        }
    }

    private static void WriteAtomically(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, contents);
        File.Move(tempPath, path, true);
    }
}

public sealed class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "New chat";
    public bool IsArchived { get; set; }
    public string ModeName { get; set; } = "";
    public string AiInstruction { get; set; } = "";
    public string Draft { get; set; } = "";
    public bool IsTitleCustomized { get; set; }
    [JsonIgnore] public bool IsActiveTab { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
    public string UpdatedLabel => UpdatedAt.ToString("MMM d · h:mm tt");
    public List<ChatMessage> Messages { get; set; } = new();
}

public sealed class ChatMessage : INotifyPropertyChanged
{
    private string _content = "";
    private bool _isStreaming;

    public string Role { get; set; } = "user";
    public string Content { get => _content; set { if (_content != value) { _content = value; OnChanged(); } } }
    public bool IsUser { get; set; }
    public bool IsError { get; set; }
    /// <summary>True while the reply is still arriving from Ollama.</summary>
    [JsonIgnore] public bool IsStreaming { get => _isStreaming; set { if (_isStreaming != value) { _isStreaming = value; OnChanged(); } } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class Settings
{
    public string Endpoint { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "llama3.2";
    public List<Guid> OpenTabIds { get; set; } = new();
    public string UserName { get; set; } = "";
    public string UserContext { get; set; } = "";
    public string ResponseStyle { get; set; } = "";
    public string ProblemInstruction { get; set; } = "Help the user clarify the problem before trying to solve it. Ask one focused question at a time, separate facts from interpretations, and suggest a small next step only when useful.";
    public string DecisionInstruction { get; set; } = "Help the user think through a decision without choosing for them. Clarify what matters, compare options and tradeoffs, note unknowns and reversibility, and ask one focused question if needed.";
    public string IdeaInstruction { get; set; } = "Collaborate on exploring the user’s idea. Help shape it, surface assumptions, consider alternatives, and suggest a lightweight way to try it.";
    public string PlanInstruction { get; set; } = "Help turn the user’s goal into a realistic plan. Break it into small ordered steps, identify the first action, and keep the plan flexible and manageable.";
}
