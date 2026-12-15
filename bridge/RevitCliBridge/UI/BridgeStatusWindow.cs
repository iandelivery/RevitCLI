using RevitCliBridge.Models;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using RevitCliBridge.Hosting;

namespace RevitCliBridge
{
    /// <summary>
    /// Modeless WPF window: the bridge state on top, the settings table
    /// below in the shape of the VS Code settings panel. Every row comes
    /// from <see cref="Settings"/>, so a new key is a table row, not UI
    /// code. The toggle action is dispatched through ToggleBridgeEventHandler
    /// because a modeless window click handler is not a valid Revit API
    /// context, and Toggle() internally calls ExternalEvent.Create.
    /// </summary>
    public class BridgeStatusWindow : Window
    {
        private static BridgeStatusWindow? _current;

        private static readonly string FileVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "Unknown";

        private const string AuthorName = "CHEN YIN";
        private const string SecretMask = "••••••••••••••••";

        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C));
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x00, 0x6B, 0xB6));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
        private static readonly Brush BadgeBackground = new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xF1));
        private static readonly Brush WarnBackground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0xD6));
        private static readonly Brush WarnInk = new SolidColorBrush(Color.FromRgb(0x8A, 0x4B, 0x00));
        private static readonly Brush ErrorInk = new SolidColorBrush(Color.FromRgb(0xB0, 0x1E, 0x1E));

        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly TextBlock _detailText;
        private readonly Button _toggleButton;
        private readonly DispatcherTimer _timer;
        private readonly TextBox _search = new();
        private readonly StackPanel _rows = new();
        private readonly TextBlock _footer = new();
        private readonly List<SettingRow> _settingRows = new();
        private IDisposable? _subscription;
        private string _lastSaveMessage = "";

        private sealed class SettingRow
        {
            public SettingDefinition Definition = null!;
            public FrameworkElement Element = null!;
            public Control Control = null!;
            public TextBlock KeyLabel = null!;
            public Border Badge = null!;
            public TextBlock BadgeText = null!;
            public FrameworkElement ModifiedMark = null!;
            public Button Reset = null!;
            public string Shown = "";
        }

        /// <summary>
        /// First call shows the window; subsequent calls toggle it between
        /// hidden and visible (the window instance is kept alive).
        /// </summary>
        /// <param name="ownerHandle">Revit main window handle, so the modeless
        /// window stays above Revit and does not appear in Alt-Tab as orphan.</param>
        public static void ShowWindow(IntPtr ownerHandle)
        {
            if (_current != null)
            {
                if (_current.Visibility == Visibility.Visible)
                {
                    _current._timer.Stop();
                    _current.Hide();
                }
                else
                {
                    _current._timer.Start();
                    _current.Refresh();
                    _current.Show();
                    _current.Activate();
                }
                return;
            }

            var window = new BridgeStatusWindow();
            var helper = new System.Windows.Interop.WindowInteropHelper(window) { Owner = ownerHandle };
            window.Show();
        }

        private BridgeStatusWindow()
        {
            Title = $"Revit CLI Bridge v{FileVersion}";
            Width = 700;
            Height = 720;
            MinWidth = 600;
            MinHeight = 480;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            FontFamily = new FontFamily("Segoe UI");
            Foreground = Ink;

            var root = new Grid { Margin = new Thickness(18) };
            foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
                root.RowDefinitions.Add(new RowDefinition { Height = height });

            var header = new TextBlock
            {
                Text = "AI Mode",
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            root.Children.Add(header);

            _statusDot = new Ellipse
            {
                Width = 12,
                Height = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            _statusText = new TextBlock
            {
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusRow = new StackPanel { Orientation = Orientation.Horizontal };
            statusRow.Children.Add(_statusDot);
            statusRow.Children.Add(_statusText);
            Put(root, statusRow, 1);

            _detailText = new TextBlock
            {
                FontSize = 12,
                Foreground = Muted,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            Put(root, _detailText, 2);

            _toggleButton = new Button
            {
                MinHeight = 32,
                Margin = new Thickness(0, 12, 0, 0),
                FontWeight = FontWeights.SemiBold
            };
            _toggleButton.Click += OnToggleClick;
            Put(root, _toggleButton, 3);

            var searchHost = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            _search.Height = 28;
            _search.Padding = new Thickness(8, 3, 8, 3);
            _search.VerticalContentAlignment = VerticalAlignment.Center;
            _search.ToolTip = "Search settings by title, key or description";
            System.Windows.Automation.AutomationProperties.SetAutomationId(_search, "setting:search");
            var searchHint = new TextBlock
            {
                Text = "Search settings",
                FontSize = 12,
                Foreground = Faint,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 0, 0),
                IsHitTestVisible = false
            };
            _search.TextChanged += (_, _) =>
            {
                searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                RefreshSettings();
            };
            searchHost.Children.Add(_search);
            searchHost.Children.Add(searchHint);
            Put(root, searchHost, 4);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 4, 0, 0)
            };
            _rows.Margin = new Thickness(0, 0, 4, 0);
            scroll.Content = _rows;
            Put(root, scroll, 5);

            var footerPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _footer.FontSize = 11;
            _footer.Foreground = Muted;
            _footer.TextWrapping = TextWrapping.Wrap;
            footerPanel.Children.Add(_footer);
            footerPanel.Children.Add(new TextBlock
            {
                Text = $"by {AuthorName}",
                FontSize = 10.5,
                Foreground = Faint,
                Margin = new Thickness(0, 4, 0, 0)
            });
            Put(root, footerPanel, 6);

            Content = root;

            BuildRows();

            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (_, _) => Refresh();
            _timer.Start();

            _subscription = CliBridgeStateManager.ConfigReload?
                .Subscribe((_, _) => Dispatcher.BeginInvoke(new Action(Refresh)));

            Closed += (_, _) =>
            {
                _timer.Stop();
                _subscription?.Dispose();
                _subscription = null;
                _current = null;
            };

            Refresh();
        }

        private static void Put(Grid grid, UIElement element, int row)
        {
            Grid.SetRow(element, row);
            grid.Children.Add(element);
        }

        private void BuildRows()
        {
            foreach (var group in Settings.All.GroupBy(definition => definition.Category))
            {
                var heading = new TextBlock
                {
                    Text = group.Key,
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 14, 0, 1)
                };
                _rows.Children.Add(heading);
                _rows.Children.Add(new Border { Height = 1, Background = Rule, Margin = new Thickness(0, 0, 0, 4) });
                foreach (var definition in group)
                    _rows.Children.Add(BuildRow(definition));
            }
        }

        private FrameworkElement BuildRow(SettingDefinition definition)
        {
            var grid = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            text.Children.Add(new TextBlock { Text = definition.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = definition.Description, FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            var keyLabel = new TextBlock
            {
                Text = definition.Key,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10.5,
                Foreground = Faint,
                Margin = new Thickness(0, 3, 0, 0),
                Visibility = Visibility.Collapsed
            };
            text.Children.Add(keyLabel);

            Control control;
            var row = new SettingRow
            {
                Definition = definition,
                Element = grid,
                KeyLabel = keyLabel
            };
            if (definition.Kind == SettingKind.Bool)
            {
                var check = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0), IsThreeState = false };
                check.Click += (_, _) => Save(definition, check.IsChecked == true ? "true" : "false");
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                Grid.SetColumn(check, 0);
                line.Children.Add(check);
                Grid.SetColumn(text, 1);
                line.Children.Add(text);
                text.Margin = new Thickness(0);
                grid.Children.Add(line);
                control = check;
            }
            else
            {
                grid.Children.Add(text);
                if (definition.Kind == SettingKind.Choice)
                {
                    var combo = new ComboBox { MinHeight = 26, VerticalAlignment = VerticalAlignment.Center, ItemsSource = definition.Options };
                    combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string choice && row.Shown.Length > 0 && choice != row.Shown) Save(definition, choice); };
                    control = combo;
                }
                else
                {
                    var box = new TextBox
                    {
                        MinHeight = 26,
                        Padding = new Thickness(8, 3, 8, 3),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (definition.Kind == SettingKind.Int || definition.Kind == SettingKind.Long)
                        box.TextAlignment = TextAlignment.Right;
                    box.GotKeyboardFocus += (_, _) => box.SelectAll();
                    box.LostKeyboardFocus += (_, _) => { if (box.Text != row.Shown) Save(definition, box.Text.Trim()); };
                    box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _search.Focus(); } };
                    control = box;
                }
            }
            System.Windows.Automation.AutomationProperties.SetAutomationId(control, "setting:" + definition.Key);
            System.Windows.Automation.AutomationProperties.SetName(control, definition.Title);
            if (definition.Kind != SettingKind.Bool)
            {
                Grid.SetColumn(control, 1);
                grid.Children.Add(control);
            }
            row.Control = control;

            var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            var badgeText = new TextBlock { FontSize = 10.5, Foreground = Ink };
            var badge = new Border
            {
                Background = BadgeBackground,
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(0, 0, 8, 0),
                Child = badgeText,
                Visibility = Visibility.Collapsed
            };
            side.Children.Add(badge);
            var mark = new TextBlock { Text = "●", FontSize = 10, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed };
            side.Children.Add(mark);
            var reset = new Button
            {
                Content = "Reset",
                FontSize = 11,
                Foreground = Accent,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed
            };
            reset.Click += (_, _) => Save(definition, definition.DefaultValue);
            side.Children.Add(reset);
            Grid.SetColumn(side, 2);
            grid.Children.Add(side);

            row.Badge = badge;
            row.BadgeText = badgeText;
            row.ModifiedMark = mark;
            row.Reset = reset;
            _settingRows.Add(row);
            return grid;
        }

        private void Save(SettingDefinition definition, string text)
        {
            if (definition.IsSecret && text == SecretMask)
                return;
            var snapshot = CliBridgeConfigLoader.Snapshots.Current;
            if (snapshot is null)
                return;

            var probe = snapshot.Config.Clone();
            try
            {
                definition.Write(probe, text);
            }
            catch (Exception)
            {
                FooterError(definition.Kind == SettingKind.StringList || definition.Kind == SettingKind.Text
                    ? $"{definition.Key}: not a valid value."
                    : $"{definition.Key}: expected a whole number.");
                Refresh();
                return;
            }

            JToken token = definition.Kind switch
            {
                SettingKind.Bool => new JValue(bool.Parse(text)),
                SettingKind.Int => new JValue(int.Parse(text, CultureInfo.InvariantCulture)),
                SettingKind.Long => new JValue(long.Parse(text, CultureInfo.InvariantCulture)),
                SettingKind.StringList => text.Trim().Length == 0 ? JValue.CreateNull() : new JValue(text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToArray()),
                _ => new JValue(text)
            };

            try
            {
                if (definition.CanBeOverriddenAtRuntime)
                    CliBridgeConfigLoader.ClearRuntimeOverride(definition.Key);
                CliBridgeConfigLoader.WriteSetting(CliBridgeConfigLoader.ResolveConfigPath(), definition.Key, token);
                CliLogger.Info("config_ui_set", ("key", definition.Key));
            }
            catch (Exception ex)
            {
                FooterError($"Could not save {definition.Key}: {ex.Message}");
                CliLogger.Warn("config_ui_write_failed", ("key", definition.Key), ("error", ex.Message));
                Refresh();
                return;
            }

            _lastSaveMessage = definition.Scope switch
            {
                SettingScope.Live => $"Saved {definition.Key}. Applies within a second.",
                SettingScope.BridgeRestart => $"Saved {definition.Key}. Applies when the bridge is next started.",
                _ => $"Saved {definition.Key}. Applies when Revit is next started."
            };
            Refresh();
        }

        private void FooterError(string message)
        {
            _lastSaveMessage = "";
            _footer.Text = message;
            _footer.Foreground = ErrorInk;
        }

        private void OnToggleClick(object sender, RoutedEventArgs e)
        {
            _toggleButton.IsEnabled = false;
            try
            {
                var toggleEvent = ToggleBridgeEventHandler.ToggleEvent;
                if (toggleEvent != null)
                {
                    toggleEvent.Raise();
                }
                else
                {
                    CliBridgeStateManager.Toggle();
                }
            }
            catch (Exception ex)
            {
                CliLogger.Error($"Bridge toggle failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Re-read bridge state and update every visual; safe to call repeatedly.
        /// A control the user is typing in keeps its text.
        /// </summary>
        private void Refresh()
        {
            bool enabled = false;
            try { enabled = CliBridgeStateManager.IsEnabled; } catch { }

            int port = 0;
            try { if (enabled) port = CliBridgeStateManager.ActualPort; } catch { }

            int revitVersion = 0;
            try { revitVersion = CliBridgeStateManager.RevitVersion; } catch { }

            _statusDot.Fill = new SolidColorBrush(enabled
                ? Color.FromRgb(0x2E, 0xA0, 0x43)
                : Color.FromRgb(0x9E, 0x9E, 0x9E));
            _statusText.Text = enabled ? "Enabled" : "Disabled";
            _detailText.Text = enabled
                ? $"Revit {revitVersion}{(port > 0 ? $" · port {port}" : "")} · AI agents can communicate with Revit"
                : "AI agents cannot communicate with Revit";
            _toggleButton.Content = enabled ? "Disable AI Mode" : "Enable AI Mode";
            _toggleButton.IsEnabled = true;

            RefreshSettings();
        }

        private void RefreshSettings()
        {
            var snapshot = CliBridgeConfigLoader.Snapshots.Current;
            if (snapshot is null)
                return;

            var filter = _search.Text.Trim();
            var waitingForRestart = 0;
            foreach (var row in _settingRows)
            {
                var definition = row.Definition;
                var source = definition.Scope == SettingScope.Live ? snapshot.Config : snapshot.FileConfig ?? snapshot.Config;
                var value = definition.Read(source);
                var overridden = snapshot.RuntimeOverrides.Contains(definition.Key);
                var waitingForRevit = definition.Scope == SettingScope.RevitRestart && snapshot.FileConfig is not null
                    && value != definition.Read(snapshot.Config);

                row.KeyLabel.Visibility = filter.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                row.Element.Visibility = filter.Length == 0 || Matches(definition, filter) ? Visibility.Visible : Visibility.Collapsed;

                var display = definition.IsSecret && value.Length > 0 ? SecretMask : value;
                if (!row.Control.IsKeyboardFocusWithin && display != row.Shown)
                    Show(row, display);

                var modified = value != definition.DefaultValue;
                row.ModifiedMark.Visibility = modified ? Visibility.Visible : Visibility.Collapsed;
                row.Reset.Visibility = modified ? Visibility.Visible : Visibility.Collapsed;

                if (overridden)
                {
                    row.Badge.Visibility = Visibility.Visible;
                    row.BadgeText.Text = "runtime override";
                    row.Badge.Background = WarnBackground;
                    row.BadgeText.Foreground = WarnInk;
                }
                else
                {
                    row.Badge.Background = BadgeBackground;
                    row.BadgeText.Foreground = Ink;
                    switch (definition.Scope)
                    {
                        case SettingScope.BridgeRestart:
                            row.Badge.Visibility = Visibility.Visible;
                            row.BadgeText.Text = "restart bridge";
                            break;
                        case SettingScope.RevitRestart:
                            row.Badge.Visibility = Visibility.Visible;
                            row.BadgeText.Text = "restart Revit";
                            break;
                        default:
                            row.Badge.Visibility = Visibility.Collapsed;
                            break;
                    }
                }

                if (waitingForRevit)
                    waitingForRestart++;
            }

            if (_lastSaveMessage.Length > 0 || _footer.Foreground == ErrorInk)
                return;

            var file = System.IO.Path.GetFileName(CliBridgeConfigLoader.ResolveConfigPath());
            _footer.Foreground = Muted;
            _footer.Text = waitingForRestart == 0
                ? $"Changes are written to {file} and applied within a second. Reset returns a key to its default."
                : $"{waitingForRestart} change{(waitingForRestart == 1 ? "" : "s")} written to {file} waiting for a restart.";
        }

        private static bool Matches(SettingDefinition definition, string filter) =>
            Has(definition.Title, filter) || Has(definition.Key, filter) || Has(definition.Description, filter);

        private static bool Has(string text, string filter) =>
            text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;

        private static void Show(SettingRow row, string value)
        {
            row.Shown = value;
            switch (row.Control)
            {
                case CheckBox check:
                    check.IsChecked = value == "true";
                    break;
                case ComboBox combo:
                    combo.SelectedItem = value;
                    break;
                case TextBox box:
                    box.Text = value;
                    break;
            }
        }
    }
}
