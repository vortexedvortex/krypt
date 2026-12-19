using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Krypt.Controls;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.Web.WebView2.Core;
using Windows.UI;

namespace Krypt.Pages;

public sealed partial class FlagsPage : Page, IAnchorHost
{
    private static Task<CoreWebView2Environment>? _environmentTask;

    private static readonly string[] RenderApiKeys =
    {
        "FFlagDebugGraphicsPreferD3D11",
        "FFlagDebugGraphicsPreferVulkan",
        "FFlagDebugGraphicsPreferOpenGL",
    };

    private readonly Dictionary<string, string> _graphicsValues = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Action<string?>> _graphicSetters = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _loadingTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    private JsonObject? _graphicsExtras;
    private string _initialText = "{}\n";
    private string _latestText = "{}\n";
    private string? _pendingAnchor;
    private bool _editorReady;
    private bool _editorFailed;
    private bool _graphicsLoading;
    private bool _webViewStarted;

    public FlagsPage()
    {
        InitializeComponent();

        AppState state = AppState.Current;
        _initialText = RobloxFlags.LoadInitial(state.Settings.FlagsJson);
        _latestText = _initialText;

        if (string.IsNullOrWhiteSpace(state.Settings.FlagsJson) && _initialText.Trim() != "{}")
        {
            state.Settings.FlagsJson = _initialText;
            state.Save();
        }

        BuildGraphics();
        BuildDocs();

        FlagAnalysis initial = RobloxFlags.Analyze(_initialText);
        if (initial.Ok)
        {
            _graphicsValues = new Dictionary<string, string>(initial.Values, StringComparer.Ordinal);
            _graphicsExtras = (JsonObject)initial.Extras.DeepClone();
        }

        ApplyGraphicsControls();
        Tabs.SelectedItem = TabEditor;

        ActualThemeChanged += (_, _) => ApplyEditorTheme();
        Loaded += FlagsPage_Loaded;
        _loadingTimer.Tick += LoadingTimer_Tick;
    }

    private void FlagsPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_pendingAnchor != null)
        {
            string anchor = _pendingAnchor;
            _pendingAnchor = null;
            ApplyAnchor(anchor);
        }

        if (_webViewStarted)
        {
            return;
        }

        _webViewStarted = true;
        _ = InitEditorAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _loadingTimer.Stop();

        if (Editor.CoreWebView2 != null)
        {
            Editor.CoreWebView2.WebMessageReceived -= OnWebMessage;
            Editor.CoreWebView2.NavigationCompleted -= OnNavigationCompleted;
        }

        try
        {
            Editor.Close();
        }
        catch
        {
        }
    }

    private static Task<CoreWebView2Environment> GetEnvironmentAsync()
    {
        if (_environmentTask == null)
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KryptLauncher",
                "WebView2");
            Directory.CreateDirectory(folder);
            _environmentTask = CoreWebView2Environment.CreateWithOptionsAsync(null, folder, null).AsTask();
        }

        return _environmentTask;
    }

    private async Task InitEditorAsync()
    {
        try
        {
            CoreWebView2Environment environment = await GetEnvironmentAsync();
            await Editor.EnsureCoreWebView2Async(environment);

            CoreWebView2 core = Editor.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsSwipeNavigationEnabled = false;
            core.WebMessageReceived += OnWebMessage;
            core.NavigationCompleted += OnNavigationCompleted;

            ApplyEditorBackground(ActualTheme == ElementTheme.Dark);

            string assets = Path.Combine(AppContext.BaseDirectory, "Assets", "Flags");
            if (!Directory.Exists(assets))
            {
                ShowEditorFailure("The editor files are missing from this build.");
                return;
            }

            core.SetVirtualHostNameToFolderMapping(
                "krypt.flags",
                assets,
                CoreWebView2HostResourceAccessKind.DenyCors);
            _loadingTimer.Start();
            core.Navigate("https://krypt.flags/index.html");
        }
        catch
        {
            if (_environmentTask != null && _environmentTask.IsFaulted)
            {
                _environmentTask = null;
            }

            ShowEditorFailure("The editor could not start. Install the Microsoft Edge WebView2 Runtime and open this page again.");
        }
    }

    private void LoadingTimer_Tick(object? sender, object e)
    {
        _loadingTimer.Stop();

        if (!_editorReady)
        {
            ShowEditorFailure("The editor did not finish loading. Close Krypt and open it again.");
        }
    }

    private async void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            ShowEditorFailure("The editor failed to load. Close Krypt and open it again.");
            return;
        }

        try
        {
            string schema = RobloxFlags.BuildSchemaJson();
            string value = JsonSerializer.Serialize(_initialText);
            string theme = ActualTheme == ElementTheme.Dark ? "dark" : "light";
            string script = $"window.krypt && window.krypt.init({schema}, {value}, \"{theme}\")";
            await sender.ExecuteScriptAsync(script);
        }
        catch
        {
            ShowEditorFailure("The editor failed to start.");
        }
    }

    private void OnWebMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        string? raw;

        try
        {
            raw = args.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            JsonElement root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out JsonElement typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                return;
            }

            string type = typeElement.GetString() ?? "";

            if (type == "ready")
            {
                DispatcherQueue.TryEnqueue(OnEditorReady);
            }
            else if (type == "change")
            {
                string text = root.TryGetProperty("text", out JsonElement textElement) && textElement.ValueKind == JsonValueKind.String
                    ? textElement.GetString() ?? ""
                    : "";
                DispatcherQueue.TryEnqueue(() => OnEditorTextChanged(text));
            }
            else if (type == "save")
            {
                DispatcherQueue.TryEnqueue(() => _ = SaveAsync());
            }
            else if (type == "error")
            {
                string message = root.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString() ?? "Editor error."
                    : "Editor error.";
                DispatcherQueue.TryEnqueue(() => OnEditorError(message));
            }
        }
        catch (JsonException)
        {
        }
    }

    private void OnEditorReady()
    {
        if (_editorFailed)
        {
            return;
        }

        _editorReady = true;
        _loadingTimer.Stop();
        EditorLoadingRing.IsActive = false;
        EditorLoading.Visibility = Visibility.Collapsed;
        ApplyEditorBackground(ActualTheme == ElementTheme.Dark);

        if (Tabs.SelectedItem == TabGraphics)
        {
            _ = SyncGraphicsAsync();
        }
    }

    private void OnEditorError(string message)
    {
        if (_editorReady)
        {
            SetEditorStatus("Editor error: " + message, StatusKind.Error);
            return;
        }

        ShowEditorFailure("Editor error: " + message);
    }

    private void ShowEditorFailure(string message)
    {
        _editorFailed = true;
        _loadingTimer.Stop();
        EditorLoadingRing.IsActive = false;
        EditorLoading.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Collapsed;
        SetEditorStatus(message, StatusKind.Error);
    }

    private void ApplyEditorTheme()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        ApplyEditorBackground(dark);

        if (_editorReady && !_editorFailed && Editor.CoreWebView2 != null)
        {
            _ = Editor.CoreWebView2.ExecuteScriptAsync($"window.krypt.setTheme(\"{(dark ? "dark" : "light")}\")");
        }
    }

    private void ApplyEditorBackground(bool dark)
    {
        try
        {
            Editor.DefaultBackgroundColor = dark
                ? Color.FromArgb(255, 32, 32, 32)
                : Color.FromArgb(255, 255, 255, 255);
        }
        catch
        {
        }
    }

    private async Task<string> GetEditorTextAsync()
    {
        if (!_editorReady || _editorFailed || Editor.CoreWebView2 == null)
        {
            return _latestText;
        }

        try
        {
            string raw = await Editor.CoreWebView2.ExecuteScriptAsync("window.krypt.getText()");
            string? text = JsonSerializer.Deserialize<string>(raw);
            if (text != null)
            {
                _latestText = text;
                return text;
            }
        }
        catch
        {
        }

        return _latestText;
    }

    private async Task SetEditorTextAsync(string text)
    {
        _latestText = text;

        if (!_editorReady || _editorFailed || Editor.CoreWebView2 == null)
        {
            _initialText = text;
            return;
        }

        try
        {
            await Editor.CoreWebView2.ExecuteScriptAsync($"window.krypt.setText({JsonSerializer.Serialize(text)})");
        }
        catch
        {
        }
    }

    private async Task RevealInEditorAsync(string key)
    {
        if (!_editorReady || _editorFailed || Editor.CoreWebView2 == null)
        {
            return;
        }

        try
        {
            await Editor.CoreWebView2.ExecuteScriptAsync($"window.krypt.revealKey({JsonSerializer.Serialize(key)})");
        }
        catch
        {
        }
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        SelectorBarItem? selected = sender.SelectedItem;
        bool editorTab = selected == null || selected == TabEditor;

        EditorTab.Visibility = editorTab ? Visibility.Visible : Visibility.Collapsed;
        GraphicsTab.Visibility = selected == TabGraphics ? Visibility.Visible : Visibility.Collapsed;
        DocsTab.Visibility = selected == TabDocs ? Visibility.Visible : Visibility.Collapsed;

        if (selected == TabGraphics)
        {
            _ = SyncGraphicsAsync();
        }
        else if (editorTab && _editorReady && !_editorFailed && Editor.CoreWebView2 != null)
        {
            _ = Editor.CoreWebView2.ExecuteScriptAsync("window.krypt.focus()");
        }
    }

    public void Reveal(string anchor)
    {
        if (!IsLoaded)
        {
            _pendingAnchor = anchor;
            return;
        }

        ApplyAnchor(anchor);
    }

    private void ApplyAnchor(string anchor)
    {
        if (string.Equals(anchor, "graphics", StringComparison.OrdinalIgnoreCase))
        {
            Tabs.SelectedItem = TabGraphics;
        }
        else if (string.Equals(anchor, "docs", StringComparison.OrdinalIgnoreCase))
        {
            Tabs.SelectedItem = TabDocs;
        }
        else
        {
            Tabs.SelectedItem = TabEditor;
        }
    }

    private void OnEditorTextChanged(string text)
    {
        if (_editorFailed)
        {
            return;
        }

        _latestText = text;
        FlagCheck check = RobloxFlags.Check(text);

        if (!check.Valid)
        {
            SetEditorStatus(check.Error ?? "Fix the JSON.", StatusKind.Error);
            return;
        }

        int count = check.Analysis.Values.Count;
        string noun = count == 1 ? "flag" : "flags";

        if (check.Warning != null)
        {
            SetEditorStatus($"{count} {noun} set. {check.Warning}", StatusKind.Warning, showRemove: true);
        }
        else if (count == 0)
        {
            SetEditorStatus("No flags set. Add one above or load a preset in Graphics.", StatusKind.Normal);
        }
        else
        {
            SetEditorStatus($"{count} {noun} set, all on Roblox's allowlist. Press Save and apply, then relaunch Roblox.", StatusKind.Normal);
        }
    }

    private void SetEditorStatus(string message, StatusKind kind, bool showRemove = false)
    {
        EditorStatus.Text = message;
        EditorStatus.Foreground = PickBrush(kind);
        RemoveIgnoredBtn.Visibility = showRemove ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetGraphicsStatus(string message, StatusKind kind)
    {
        GraphicsStatus.Text = message;
        GraphicsStatus.Foreground = PickBrush(kind);
    }

    private static Brush PickBrush(StatusKind kind) => kind switch
    {
        StatusKind.Error => (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        StatusKind.Warning => (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
        StatusKind.Ok => (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"],
        _ => (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
    };

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        await SaveAsync();
    }

    private async Task SaveAsync()
    {
        if (!_editorReady || _editorFailed)
        {
            SetEditorStatus("The editor is not ready yet.", StatusKind.Error);
            return;
        }

        string text = await GetEditorTextAsync();
        await SaveTextAsync(text);
    }

    private async Task<bool> SaveTextAsync(string text)
    {
        FlagCheck check = RobloxFlags.Check(text);

        if (!check.Valid)
        {
            SetEditorStatus(check.Error ?? "Fix the JSON first.", StatusKind.Error);
            SetGraphicsStatus(check.Error ?? "Fix the JSON first.", StatusKind.Error);
            return false;
        }

        string? pretty = RobloxFlags.Pretty(text);
        if (pretty == null)
        {
            SetEditorStatus("Invalid JSON.", StatusKind.Error);
            return false;
        }

        AppState state = AppState.Current;
        state.Settings.FlagsJson = pretty;
        state.Save();

        (bool ok, int written, string? error) = RobloxFlags.WriteToInstalls(pretty);

        if (!ok)
        {
            string failure = $"Saved in Krypt, but writing to a Roblox version failed: {error}";
            SetEditorStatus(failure, StatusKind.Error);
            SetGraphicsStatus(failure, StatusKind.Error);
            state.Report("Flags saved, but Roblox files could not be updated.", true);
            return false;
        }

        string message = written switch
        {
            0 => "Flags saved. No Roblox version found yet, so Krypt will write them before launch.",
            1 => "Flags saved to 1 Roblox version. Relaunch Roblox to apply.",
            _ => $"Flags saved to {written} Roblox versions. Relaunch Roblox to apply.",
        };

        string suffix = check.Warning != null ? " " + check.Warning : "";
        SetEditorStatus(message + suffix, check.Warning != null ? StatusKind.Warning : StatusKind.Ok, check.Warning != null);
        SetGraphicsStatus(check.Warning != null ? "Saved. " + check.Warning : "Saved. Relaunch Roblox to apply.", check.Warning != null ? StatusKind.Warning : StatusKind.Ok);
        state.Report("Fast flags saved.");
        return true;
    }

    private void Autofill_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            sender.ItemsSource = null;
            return;
        }

        string query = sender.Text.Trim();
        if (query.Length == 0)
        {
            sender.ItemsSource = null;
            return;
        }

        sender.ItemsSource = RobloxFlags.Catalog
            .Where(def =>
                def.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                def.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                def.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(8)
            .ToList();
    }

    private void Autofill_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is FlagDef def)
        {
            sender.Text = def.ToString();
        }
    }

    private async void Autofill_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        FlagDef? def = args.ChosenSuggestion as FlagDef;

        if (def == null)
        {
            string query = args.QueryText.Trim();
            if (query.Length == 0)
            {
                return;
            }

            def = RobloxFlags.Catalog.FirstOrDefault(d => d.Key.Equals(query, StringComparison.OrdinalIgnoreCase))
                ?? RobloxFlags.Catalog.FirstOrDefault(d => d.Name.Equals(query, StringComparison.OrdinalIgnoreCase))
                ?? RobloxFlags.Catalog.FirstOrDefault(d =>
                    d.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    d.Name.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        if (def == null)
        {
            SetEditorStatus("No allowlisted flag matches that name. Open Docs to see all 18.", StatusKind.Warning);
            return;
        }

        sender.Text = "";
        sender.ItemsSource = null;
        await AddFlagFromPickerAsync(def);
    }

    private async Task AddFlagFromPickerAsync(FlagDef def)
    {
        string text = await GetEditorTextAsync();
        FlagAnalysis analysis = RobloxFlags.Analyze(text);

        if (!analysis.Ok)
        {
            AnnounceAdd("Fix the JSON in the Editor tab first.", true);
            return;
        }

        if (analysis.Values.ContainsKey(def.Key))
        {
            await RevealInEditorAsync(def.Key);
            AnnounceAdd($"{def.Key} is already in the editor.", false);
            return;
        }

        string? updated = RobloxFlags.AddFlag(text, def.Key, def.Sample);

        if (updated != null && def.Key == "DFIntTextureQualityOverride")
        {
            updated = RobloxFlags.AddFlag(updated, "DFFlagTextureQualityOverrideEnabled", "True");
        }

        if (updated == null)
        {
            AnnounceAdd("Could not add that flag. Fix the JSON in the Editor tab first.", true);
            return;
        }

        await SetEditorTextAsync(updated);
        await RevealInEditorAsync(def.Key);
        AnnounceAdd($"Added {def.Key} to the editor.", false);
    }

    private void AnnounceAdd(string message, bool error)
    {
        if (DocsTab.Visibility == Visibility.Visible)
        {
            DocsStatus.Text = message;
            DocsStatus.Foreground = PickBrush(error ? StatusKind.Error : StatusKind.Warning);
            DocsStatus.Visibility = Visibility.Visible;
        }

        AppState.Current.Report(message, error);
    }

    private async void Format_Click(object sender, RoutedEventArgs e)
    {
        string text = await GetEditorTextAsync();
        FlagCheck check = RobloxFlags.Check(text);

        if (!check.Valid)
        {
            SetEditorStatus(check.Error ?? "Fix the JSON first.", StatusKind.Error);
            return;
        }

        string? pretty = RobloxFlags.Pretty(text);
        if (pretty != null)
        {
            await SetEditorTextAsync(pretty);
            SetEditorStatus("Formatted.", StatusKind.Ok);
        }
    }

    private async void Clear_Click(object sender, RoutedEventArgs e)
    {
        await SetEditorTextAsync("{}\n");
        SetEditorStatus("Cleared in the editor. Press Save and apply to use Roblox defaults.", StatusKind.Warning);
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        AppState state = AppState.Current;
        (bool ok, int removed, string? error) = RobloxFlags.ResetInstalls();
        string? restoreError = RobloxFlags.RestoreLaunchSettings();

        state.Settings.FlagsJson = "";
        state.Save();

        _graphicsValues.Clear();
        _graphicsExtras = null;
        ApplyGraphicsControls();
        await SetEditorTextAsync("{}\n");
        await Task.Delay(350);

        if (!ok || restoreError != null)
        {
            string failure = "Reset in Krypt, but cleaning Roblox files failed: " +
                string.Join(" ", new[] { error, restoreError }.Where(x => !string.IsNullOrEmpty(x)));
            SetEditorStatus(failure, StatusKind.Error);
            SetGraphicsStatus(failure, StatusKind.Error);
            state.Report("Fast flags reset, but Roblox files could not be restored.", true);
            return;
        }

        string message = removed switch
        {
            0 => "Flags reset. Roblox uses its own settings again.",
            1 => "Flags reset and removed from 1 Roblox version. Roblox uses its own settings again.",
            _ => $"Flags reset and removed from {removed} Roblox versions. Roblox uses its own settings again.",
        };

        SetEditorStatus(message, StatusKind.Ok);
        SetGraphicsStatus(message, StatusKind.Ok);
        state.Report("Fast flags reset to defaults.");
    }

    private async void RemoveIgnored_Click(object sender, RoutedEventArgs e)
    {
        string text = await GetEditorTextAsync();
        FlagAnalysis analysis = RobloxFlags.Analyze(text);

        if (!analysis.Ok || analysis.UnknownKeys.Count == 0)
        {
            return;
        }

        string? cleaned = RobloxFlags.RemoveKeys(text, analysis.UnknownKeys);
        if (cleaned != null)
        {
            await SetEditorTextAsync(cleaned);
        }
    }

    private void DocsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        BuildDocs();
    }

    private void BuildDocs()
    {
        DocsList.Children.Clear();

        string query = DocsSearch.Text.Trim();
        List<FlagDef> matches = RobloxFlags.Catalog
            .Where(def =>
                query.Length == 0 ||
                def.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                def.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                def.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                def.Group.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        DocsCount.Text = query.Length == 0
            ? $"{RobloxFlags.Catalog.Count} flags"
            : $"{matches.Count} of {RobloxFlags.Catalog.Count}";

        if (matches.Count == 0)
        {
            DocsList.Children.Add(new TextBlock
            {
                Text = "No allowlisted flag matches that search.",
                FontSize = 14,
                Margin = new Thickness(2, 16, 0, 0),
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            });
            return;
        }

        string group = "";
        StackPanel? panel = null;

        foreach (FlagDef def in matches)
        {
            if (def.Group != group)
            {
                group = def.Group;
                var header = new TextBlock
                {
                    Text = group,
                    Margin = new Thickness(0, DocsList.Children.Count == 0 ? 0 : 18, 0, 8),
                    Style = (Style)Application.Current.Resources["SectionHeader"],
                };
                DocsList.Children.Add(header);

                panel = new StackPanel();
                var card = new Border
                {
                    Style = (Style)Application.Current.Resources["CardGroup"],
                    Child = panel,
                };
                DocsList.Children.Add(card);
            }

            if (panel!.Children.Count > 0)
            {
                panel.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }

            panel.Children.Add(BuildDocRow(def));
        }
    }

    private FrameworkElement BuildDocRow(FlagDef def)
    {
        Brush primary = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        Brush secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

        var text = new StackPanel { Spacing = 3 };
        text.Children.Add(new TextBlock
        {
            Text = def.Key,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Foreground = secondary,
            IsTextSelectionEnabled = true,
        });
        text.Children.Add(new TextBlock
        {
            Text = def.Name,
            FontSize = 15,
            Foreground = primary,
            TextWrapping = TextWrapping.Wrap,
        });
        text.Children.Add(new TextBlock
        {
            Text = def.Description,
            FontSize = 13,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });
        text.Children.Add(new TextBlock
        {
            Text = $"Values: {RobloxFlags.ValuesText(def)}. Leave it out to keep the Roblox default.",
            FontSize = 12,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });
        text.Children.Add(new TextBlock
        {
            Text = RobloxFlags.PresetSummary(def.Key),
            FontSize = 12,
            Foreground = secondary,
            TextWrapping = TextWrapping.Wrap,
        });

        var add = new Button
        {
            Content = "Add",
            Tag = def,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0),
        };
        add.Click += DocAdd_Click;

        var grid = new Grid
        {
            Padding = new Thickness(16, 11, 16, 11),
            ColumnSpacing = 8,
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(text, 0);
        Grid.SetColumn(add, 1);
        grid.Children.Add(text);
        grid.Children.Add(add);
        return grid;
    }

    private async void DocAdd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FlagDef def })
        {
            await AddFlagFromPickerAsync(def);
        }
    }

    private void BuildGraphics()
    {
        GraphicsPanel.Children.Add(BuildPresetCards());

        string group = "";
        StackPanel? panel = null;

        foreach (FlagDef def in RobloxFlags.Catalog)
        {
            if (def.Group != group)
            {
                group = def.Group;
                var header = new TextBlock
                {
                    Text = group,
                    Margin = new Thickness(0, 20, 0, 8),
                    Style = (Style)Application.Current.Resources["SectionHeader"],
                };
                GraphicsPanel.Children.Add(header);

                if (group == "Render API")
                {
                    GraphicsPanel.Children.Add(new TextBlock
                    {
                        Text = "Pick at most one. Direct3D 11 is the default on Windows, and some PCs ignore these flags and stay on it. Vulkan or OpenGL can cause a black screen on some drivers.",
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 13,
                        Margin = new Thickness(2, -2, 2, 8),
                        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                    });
                }

                panel = new StackPanel();
                var card = new Border
                {
                    Style = (Style)Application.Current.Resources["CardGroup"],
                    Child = panel,
                };
                GraphicsPanel.Children.Add(card);
            }

            if (panel!.Children.Count > 0)
            {
                panel.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }

            panel.Children.Add(BuildGraphicRow(def));
        }
    }

    private FrameworkElement BuildPresetCards()
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        Border potato = BuildPresetCard(
            "Potato",
            "For old laptops and weak PCs.",
            "Quality 1, textures 0, no anti-aliasing, no grass, flat gray sky, runs in a 1280x720 window at up to 240 FPS.",
            null,
            "Use potato",
            RobloxFlags.PotatoPreset,
            "Potato");

        Border balanced = BuildPresetCard(
            "Balanced",
            "For mid-range cards.",
            "Quality 10, textures 2, 2x anti-aliasing, detail distances 2000, grass out to 500 studs at half movement.",
            null,
            "Use balanced",
            RobloxFlags.BalancedPreset,
            "Balanced");

        Border glorious = BuildPresetCard(
            "Glorious",
            "Everything maxed.",
            "Quality 21, textures 3, 4x anti-aliasing, detail distances 10000, grass out to 1000 studs at full movement, sharp UI on scaled screens.",
            "Needs 8 GB of video memory. Textures at 3 can crash 4 GB cards.",
            "Use glorious",
            RobloxFlags.GloriousPreset,
            "Glorious");

        Grid.SetColumn(potato, 0);
        Grid.SetColumn(balanced, 1);
        Grid.SetColumn(glorious, 2);
        grid.Children.Add(potato);
        grid.Children.Add(balanced);
        grid.Children.Add(glorious);
        return grid;
    }

    private Border BuildPresetCard(
        string title,
        string subtitle,
        string description,
        string? warning,
        string buttonText,
        IReadOnlyDictionary<string, string> preset,
        string label)
    {
        Brush primary = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        Brush secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

        var stack = new StackPanel { Spacing = 6, Padding = new Thickness(16, 14, 16, 14) };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 17,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = primary,
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = primary,
        });
        stack.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = secondary,
        });

        if (warning != null)
        {
            stack.Children.Add(new TextBlock
            {
                Text = warning,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
            });
        }

        var button = new Button
        {
            Content = buttonText,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
        };
        button.Click += (_, _) => ApplyPreset(label, preset);
        stack.Children.Add(button);

        return new Border
        {
            Style = (Style)Application.Current.Resources["CardGroup"],
            Child = stack,
        };
    }

    private async void ApplyPreset(string label, IReadOnlyDictionary<string, string> preset)
    {
        _graphicsValues.Clear();
        foreach (KeyValuePair<string, string> pair in preset)
        {
            _graphicsValues[pair.Key] = pair.Value;
        }

        _graphicsExtras = null;
        ApplyGraphicsControls();

        string json = RobloxFlags.BuildJson(_graphicsValues);
        await SetEditorTextAsync(json);

        if (await SaveTextAsync(json))
        {
            if (label == "Potato")
            {
                string? launchError = RobloxFlags.ApplyPotatoLaunchSettings();
                SetGraphicsStatus(launchError == null
                    ? "Potato applied, starts in a 1280x720 window. Relaunch Roblox to use it."
                    : "Potato applied, but the Roblox window setting failed: " + launchError,
                    launchError == null ? StatusKind.Ok : StatusKind.Error);
            }
            else
            {
                string? restoreError = RobloxFlags.RestoreLaunchSettings();
                SetGraphicsStatus(restoreError == null
                    ? $"{label} applied. Relaunch Roblox to use it."
                    : $"{label} applied, but restoring Roblox window settings failed: " + restoreError,
                    restoreError == null ? StatusKind.Ok : StatusKind.Error);
            }
        }
    }

    private async Task SyncGraphicsAsync()
    {
        string text = await GetEditorTextAsync();
        FlagAnalysis analysis = RobloxFlags.Analyze(text);

        if (!analysis.Ok)
        {
            SetGraphicsStatus("Fix the JSON in the Editor tab first, then come back.", StatusKind.Error);
            return;
        }

        _graphicsValues.Clear();
        foreach (KeyValuePair<string, string> pair in analysis.Values)
        {
            _graphicsValues[pair.Key] = pair.Value;
        }

        _graphicsExtras = (JsonObject)analysis.Extras.DeepClone();
        ApplyGraphicsControls();

        if (analysis.Invalid.Count > 0)
        {
            SetGraphicsStatus("Fix the value errors in the Editor tab before using these controls.", StatusKind.Error);
        }
        else
        {
            SetGraphicsStatus("Change a control, then press Save and apply. Presets apply right away.", StatusKind.Normal);
        }
    }

    private void ApplyGraphicsControls()
    {
        _graphicsLoading = true;

        foreach (FlagDef def in RobloxFlags.Catalog)
        {
            if (_graphicSetters.TryGetValue(def.Key, out Action<string?>? setter))
            {
                setter(_graphicsValues.TryGetValue(def.Key, out string? value) ? value : null);
            }
        }

        _graphicsLoading = false;
    }

    private void SetGraphicValue(string key, string? value)
    {
        if (value == null)
        {
            _graphicsValues.Remove(key);
        }
        else
        {
            _graphicsValues[key] = value;
        }

        if (key == "DFFlagTextureQualityOverrideEnabled" &&
            _graphicSetters.TryGetValue("DFIntTextureQualityOverride", out Action<string?>? refresh))
        {
            _graphicsLoading = true;
            refresh(_graphicsValues.TryGetValue("DFIntTextureQualityOverride", out string? quality) ? quality : null);
            _graphicsLoading = false;
        }

        string json = RobloxFlags.BuildJson(_graphicsValues, _graphicsExtras);
        _latestText = json;
        _ = SetEditorTextAsync(json);
        SetGraphicsStatus("Unsaved changes. Press Save and apply.", StatusKind.Warning);
    }

    private FrameworkElement BuildGraphicRow(FlagDef def)
    {
        var row = new SettingsRow
        {
            Title = def.Name,
            Description = def.Description,
        };

        row.Body = def.Kind switch
        {
            FlagKind.Toggle => BuildToggle(def),
            FlagKind.Choice => BuildChoice(def),
            _ => BuildNumber(def),
        };

        return row;
    }

    private FrameworkElement BuildToggle(FlagDef def)
    {
        var toggle = new ToggleSwitch
        {
            OnContent = "",
            OffContent = "",
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };

        toggle.Toggled += (_, _) =>
        {
            if (_graphicsLoading)
            {
                return;
            }

            if (toggle.IsOn)
            {
                if (RenderApiKeys.Contains(def.Key))
                {
                    _graphicsLoading = true;

                    foreach (string other in RenderApiKeys)
                    {
                        if (other == def.Key || !_graphicsValues.ContainsKey(other))
                        {
                            continue;
                        }

                        _graphicsValues[other] = "False";
                        if (_graphicSetters.TryGetValue(other, out Action<string?>? otherSetter))
                        {
                            otherSetter("False");
                        }
                    }

                    _graphicsLoading = false;
                }

                SetGraphicValue(def.Key, "True");
            }
            else
            {
                SetGraphicValue(def.Key, _graphicsValues.ContainsKey(def.Key) ? "False" : null);
            }
        };

        _graphicSetters[def.Key] = value =>
        {
            bool was = _graphicsLoading;
            _graphicsLoading = true;
            toggle.IsOn = string.Equals(value, "True", StringComparison.OrdinalIgnoreCase);
            _graphicsLoading = was;
        };

        return toggle;
    }

    private FrameworkElement BuildChoice(FlagDef def)
    {
        var combo = new ComboBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 190,
        };
        combo.Items.Add("Game default");

        foreach (string label in def.Labels!)
        {
            combo.Items.Add(label);
        }

        combo.SelectionChanged += (_, _) =>
        {
            if (_graphicsLoading)
            {
                return;
            }

            string? value = combo.SelectedIndex > 0
                ? def.Allowed![combo.SelectedIndex - 1].ToString(CultureInfo.InvariantCulture)
                : null;
            SetGraphicValue(def.Key, value);
        };

        _graphicSetters[def.Key] = value =>
        {
            bool was = _graphicsLoading;
            _graphicsLoading = true;
            int index = 0;

            if (value != null &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                int found = Array.IndexOf(def.Allowed!, parsed);
                if (found >= 0)
                {
                    index = found + 1;
                }
            }

            combo.SelectedIndex = index;

            if (def.Key == "DFIntTextureQualityOverride")
            {
                combo.IsEnabled =
                    _graphicsValues.TryGetValue("DFFlagTextureQualityOverrideEnabled", out string? enabled) &&
                    string.Equals(enabled, "True", StringComparison.OrdinalIgnoreCase);
            }

            _graphicsLoading = was;
        };

        return combo;
    }

    private FrameworkElement BuildNumber(FlagDef def)
    {
        var box = new NumberBox
        {
            Width = 150,
            VerticalAlignment = VerticalAlignment.Center,
            Minimum = def.Min,
            Maximum = def.Max,
            SmallChange = def.Max <= 100 ? 1 : def.Max <= 1000 ? 10 : 100,
            LargeChange = def.Max <= 100 ? 10 : def.Max <= 1000 ? 100 : 1000,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            PlaceholderText = "Default",
            IsWrapEnabled = false,
        };

        box.ValueChanged += (_, e) =>
        {
            if (_graphicsLoading)
            {
                return;
            }

            if (double.IsNaN(e.NewValue))
            {
                SetGraphicValue(def.Key, null);
            }
            else
            {
                int value = (int)Math.Clamp(Math.Round(e.NewValue), def.Min, def.Max);
                SetGraphicValue(def.Key, value.ToString(CultureInfo.InvariantCulture));
            }
        };

        _graphicSetters[def.Key] = value =>
        {
            bool was = _graphicsLoading;
            _graphicsLoading = true;
            box.Value = value != null &&
                        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                ? parsed
                : double.NaN;
            _graphicsLoading = was;
        };

        return box;
    }

    private enum StatusKind
    {
        Normal,
        Ok,
        Warning,
        Error,
    }
}
