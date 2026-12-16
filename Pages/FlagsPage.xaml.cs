using Krypt.Controls;
using Krypt.Core;
using Krypt.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Krypt.Pages;

public sealed partial class FlagsPage : Page
{
    private readonly Dictionary<string, string> _selected = new(StringComparer.Ordinal);
    private readonly List<Action<string>> _setters = new();
    private bool _loading = true;

    public FlagsPage()
    {
        InitializeComponent();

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
                    Margin = new Thickness(0, _setters.Count == 0 ? 24 : 28, 0, 8),
                };
                header.SetValue(StyleProperty, (Style)Application.Current.Resources["SectionHeader"]);
                Groups.Children.Add(header);

                panel = new StackPanel();
                var card = new Border();
                card.SetValue(StyleProperty, (Style)Application.Current.Resources["CardGroup"]);
                card.Child = panel;
                Groups.Children.Add(card);
            }

            if (panel!.Children.Count > 0)
            {
                panel.Children.Add(new Microsoft.UI.Xaml.Shapes.Rectangle
                {
                    Style = (Style)Application.Current.Resources["RowDivider"],
                });
            }

            panel.Children.Add(BuildRow(def));
        }

        LoadFromDisk();
        _loading = false;
        Refresh();
    }

    private FrameworkElement BuildRow(FlagDef def)
    {
        var row = new SettingsRow
        {
            Title = def.Name,
            Description = $"{def.Key} - {def.Description}",
            Icon = "\uE790",
        };

        if (def.Kind == FlagKind.Toggle)
        {
            var toggle = new ToggleSwitch
            {
                OnContent = "",
                OffContent = "",
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0,
            };
            toggle.Toggled += (_, _) =>
            {
                if (_loading)
                {
                    return;
                }

                if (toggle.IsOn)
                {
                    _selected[def.Key] = "true";
                }
                else
                {
                    _selected.Remove(def.Key);
                }

                Refresh();
            };
            _setters.Add(value =>
            {
                toggle.IsOn = value == "true";
            });
            row.Body = toggle;
        }
        else if (def.Kind == FlagKind.Choice)
        {
            var combo = new ComboBox
            {
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 200,
            };
            combo.Items.Add("Default");
            foreach (string label in def.Labels!)
            {
                combo.Items.Add(label);
            }

            combo.SelectionChanged += (_, _) =>
            {
                if (_loading)
                {
                    return;
                }

                if (combo.SelectedIndex <= 0)
                {
                    _selected.Remove(def.Key);
                }
                else
                {
                    _selected[def.Key] = def.Allowed![combo.SelectedIndex - 1].ToString();
                }

                Refresh();
            };
            _setters.Add(value =>
            {
                int index = 0;
                if (int.TryParse(value, out int parsed))
                {
                    int found = Array.IndexOf(def.Allowed!, parsed);
                    if (found >= 0)
                    {
                        index = found + 1;
                    }
                }

                combo.SelectedIndex = index;
            });
            row.Body = combo;
        }
        else
        {
            var box = new NumberBox
            {
                Width = 150,
                VerticalAlignment = VerticalAlignment.Center,
                Minimum = def.Min,
                Maximum = def.Max,
                SmallChange = Math.Max(1, def.Max <= 100 ? 1 : 10),
                LargeChange = Math.Max(10, def.Max <= 100 ? 10 : 100),
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                PlaceholderText = "Default",
                IsWrapEnabled = false,
            };
            box.ValueChanged += (_, e) =>
            {
                if (_loading)
                {
                    return;
                }

                if (double.IsNaN(e.NewValue))
                {
                    _selected.Remove(def.Key);
                }
                else
                {
                    _selected[def.Key] = ((int)Math.Round(e.NewValue)).ToString();
                }

                Refresh();
            };
            _setters.Add(value =>
            {
                box.Value = int.TryParse(value, out int parsed) ? parsed : double.NaN;
            });
            row.Body = box;
        }

        return row;
    }

    private void LoadFromDisk()
    {
        Dictionary<string, string> existing = RobloxFlags.Load();
        foreach (FlagDef def in RobloxFlags.Catalog)
        {
            if (existing.TryGetValue(def.Key, out string? value))
            {
                _selected[def.Key] = value;
            }
        }

        ApplyToControls();
    }

    private void ApplyToControls()
    {
        _loading = true;
        foreach (FlagDef def in RobloxFlags.Catalog)
        {
            string value = _selected.TryGetValue(def.Key, out string? v) ? v : "";
            ApplySetter(def, value);
        }

        _loading = false;
    }

    private void ApplySetter(FlagDef def, string value)
    {
        int index = RobloxFlags.Catalog.ToList().IndexOf(def);
        if (index >= 0 && index < _setters.Count)
        {
            _setters[index](value);
        }
    }

    private void Refresh()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        Preview.Text = RobloxFlags.BuildPreview(_selected);

        IReadOnlyList<string> targets = RobloxFlags.TargetPaths();
        SaveStatus.Text = $"{targets.Count} file{(targets.Count == 1 ? "" : "s")}: shared ClientSettings and every installed version.";
    }

    private void ShowError(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            ErrorText.Visibility = Visibility.Collapsed;
        }
        else
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string? error = RobloxFlags.Validate(_selected);
        if (error != null)
        {
            ShowError(error);
            return;
        }

        (bool ok, string message) = RobloxFlags.Save(_selected);
        if (ok)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            SaveStatus.Text = message;
            AppState.Current.Report(message);
        }
        else
        {
            SaveStatus.Text = message;
            ShowError(message);
        }
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        _selected.Clear();
        foreach (KeyValuePair<string, string> pair in RobloxFlags.Preset())
        {
            _selected[pair.Key] = pair.Value;
        }

        ApplyToControls();
        Refresh();
        SaveStatus.Text = "Preset loaded into the editor. Press Save to write it.";
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _selected.Clear();
        ApplyToControls();
        Refresh();
        SaveStatus.Text = "Everything cleared in the editor. Press Save to remove the flags from disk.";
    }

    private async void Docs_Click(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Spacing = 10, Width = 540 };

        void Heading(string text)
        {
            panel.Children.Add(new TextBlock
            {
                Text = text,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                FontSize = 15,
                Margin = new Thickness(0, 8, 0, 0),
            });
        }

        void Body(string text)
        {
            panel.Children.Add(new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
            });
        }

        Heading("What this page does");
        Body("Writes Roblox client fast flags (ClientAppSettings.json) for you. Every control here maps to one real key, checks the value type and range, and shows the exact JSON before anything touches disk. Leave a control on Default / off to keep Roblox's own value.");

        Heading("The allowlist");
        Body($"Since {RobloxFlags.DocsAllowlistDate}, the Roblox player only honours keys on its internal fast-flag allowlist. Any other key in the file is ignored by the client. This page lists that allowlist in full, so nothing here is a placebo. Krypt edits the settings file only; it does not inject into Roblox memory, which is bannable.");

        Heading("Where it writes");
        Body("1. %LocalAppData%\\Roblox\\ClientSettings\\ClientAppSettings.json\n2. ClientSettings\\ClientAppSettings.json inside every installed version-<hash> folder.\n\nFiles are UTF-8 without BOM, values are JSON strings, and no trailing commas. Keys Krypt does not manage that already exist in a file are preserved. If an existing file is not valid JSON, Krypt backs it up as ClientAppSettings.json.bak before writing a clean one.");

        Heading("Applying changes");
        Body("Flags are read when a Roblox client starts. Already-open clients keep their old flags until you close and relaunch them. Krypt never asks you to restart Windows.");

        Heading("Safety notes");
        Body("- Render API: pick only one of Direct3D 11, Vulkan or OpenGL. Krypt refuses to save if more than one is on.\n- Texture quality 3 can crash GPUs with 4 GB VRAM or less. Level 1 is the safe low setting.\n- Grass start distance cannot be greater than the end distance.\n- FPS limits are not fast flags on the allowlist. The FPS cap lives in GlobalBasicSettings_13.xml and is not touched by this page.");

        Heading("Safe performance preset");
        Body("Sets graphics quality level to 4, grass range to 100-200, and turns grass movement off. It does not touch the render API, MSAA, DPI scaling or texture quality, so it will not crash or break rendering. It loads into the editor first; press Save to apply.");

        var dialog = new ContentDialog
        {
            Title = "FFlags documentation",
            Content = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 520,
            },
            CloseButtonText = "Got it",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };

        await dialog.ShowAsync();
    }
}
