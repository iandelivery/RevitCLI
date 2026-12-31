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
    /// Modeless WPF window: the bridge state on top, the settings below in
    /// two tabs in the shape of the VS Code settings panel. The Plugin tab
    /// holds the plugin file's rows, the defaults every Revit instance
    /// starts from; the Instance tab holds this running Revit instance's
    /// live values. Every row comes from <see cref="Settings"/>, every
    /// sentence from <see cref="UiText"/> in the language of
    /// <see cref="UiLanguage"/>, so a new key is a table row and a new
    /// language is a column. The toggle action is dispatched
    /// through ToggleBridgeEventHandler because a modeless window click
    /// handler is not a valid Revit API context, and Toggle() internally
    /// calls ExternalEvent.Create.
    /// </summary>
    public class BridgeStatusWindow : Window
    {
        private static BridgeStatusWindow? _current;

        private static readonly string FileVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "Unknown";

        private const string AuthorName = "CHEN YIN";

        private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
        private static readonly Brush Faint = new SolidColorBrush(Color.FromRgb(0x8C, 0x8C, 0x8C));
        private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x00, 0x6B, 0xB6));
        private static readonly Brush Rule = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
        private static readonly Brush BadgeBackground = new SolidColorBrush(Color.FromRgb(0xF1, 0xF1, 0xF1));
        private static readonly Brush WarnBackground = new SolidColorBrush(Color.FromRgb(0xFF, 0xF1, 0xD6));
        private static readonly Brush WarnInk = new SolidColorBrush(Color.FromRgb(0x8A, 0x4B, 0x00));
        private static readonly Brush ErrorInk = new SolidColorBrush(Color.FromRgb(0xB0, 0x1E, 0x1E));

        private readonly TextBlock _header;
        private readonly Ellipse _statusDot;
        private readonly TextBlock _statusText;
        private readonly TextBlock _detailText;
        private readonly Button _toggleButton;
        private readonly TextBox _search = new();
        private readonly TextBlock _searchHint = new();
        private readonly ComboBox _languageBox = new();
        private readonly TabControl _tabs = new();
        private readonly TabItem _pluginTab = new();
        private readonly TabItem _instanceTab = new();
        private readonly StackPanel _pluginPanel = new();
        private readonly StackPanel _instancePanel = new();
        private readonly TextBlock _footer = new();
        private readonly Button _resetButton = new();
        private readonly DispatcherTimer _timer;
        private readonly List<SettingRow> _settingRows = new();
        private IDisposable? _subscription;
        private bool _fillingLanguage;
        private FooterMode _footerMode;

        private enum FooterMode { Default, Saved, Error }

        private sealed class SettingRow
        {
            public SettingDefinition Definition = null!;
            public SettingLevel Tab = SettingLevel.Plugin;
            public FrameworkElement Element = null!;
            public Control Control = null!;
            public Border Badge = null!;
            public TextBlock BadgeText = null!;
            public string Shown = "";
            public SettingGroup Group = null!;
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
            _current = window;
            window.Show();
        }

        private BridgeStatusWindow()
        {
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

            _header = new TextBlock
            {
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            root.Children.Add(_header);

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

            var searchRow = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var searchHost = new Grid();
            _search.Height = 28;
            _search.Padding = new Thickness(8, 3, 8, 3);
            _search.VerticalContentAlignment = VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetAutomationId(_search, "setting:search");
            _searchHint.Text = "";
            _searchHint.FontSize = 12;
            _searchHint.Foreground = Faint;
            _searchHint.VerticalAlignment = VerticalAlignment.Center;
            _searchHint.Margin = new Thickness(9, 0, 0, 0);
            _searchHint.IsHitTestVisible = false;
            _search.TextChanged += (_, _) =>
            {
                _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                RefreshSettings();
            };
            searchHost.Children.Add(_search);
            searchHost.Children.Add(_searchHint);
            searchRow.Children.Add(searchHost);

            _languageBox.Width = 150;
            _languageBox.Height = 28;
            _languageBox.Margin = new Thickness(10, 0, 0, 0);
            _languageBox.VerticalContentAlignment = VerticalAlignment.Center;
            _languageBox.HorizontalContentAlignment = HorizontalAlignment.Right;
            System.Windows.Automation.AutomationProperties.SetAutomationId(_languageBox, "setting:language");
            _languageBox.SelectionChanged += (_, _) =>
            {
                if (_fillingLanguage || _languageBox.SelectedIndex < 0)
                    return;
                UiLanguage.Set(UiLanguage.All[_languageBox.SelectedIndex]);
                CliLogger.Info("ui_language_changed", ("language", UiLanguage.Current));
                ApplyTexts();
                BuildRows();
                Refresh();
            };
            Grid.SetColumn(_languageBox, 1);
            searchRow.Children.Add(_languageBox);
            Put(root, searchRow, 4);

            _tabs.Margin = new Thickness(0, 4, 0, 0);
            _tabs.SelectionChanged += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, _tabs))
                    UpdateResetLabel();
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(_pluginTab, "setting:tab.plugin");
            System.Windows.Automation.AutomationProperties.SetAutomationId(_instanceTab, "setting:tab.instance");
            _pluginTab.Content = WrapInScroll(_pluginPanel);
            _instanceTab.Content = WrapInScroll(_instancePanel);
            _tabs.Items.Add(_pluginTab);
            _tabs.Items.Add(_instanceTab);
            _tabs.SelectedIndex = 0;
            Put(root, _tabs, 5);

            var footerRow = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _footer.FontSize = 11;
            _footer.Foreground = Muted;
            _footer.TextWrapping = TextWrapping.Wrap;
            _footer.VerticalAlignment = VerticalAlignment.Center;
            footerRow.Children.Add(_footer);
            _resetButton.MinHeight = 26;
            _resetButton.Padding = new Thickness(12, 2, 12, 2);
            _resetButton.Margin = new Thickness(14, 0, 0, 0);
            _resetButton.Click += OnResetAll;
            Grid.SetColumn(_resetButton, 1);
            footerRow.Children.Add(_resetButton);
            var author = new TextBlock
            {
                Text = $"by {AuthorName}",
                FontSize = 10.5,
                Foreground = Faint,
                Margin = new Thickness(0, 6, 0, 0)
            };
            var footerPanel = new StackPanel();
            footerPanel.Children.Add(footerRow);
            footerPanel.Children.Add(author);
            Put(root, footerPanel, 6);

            Content = root;

            ApplyTexts();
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

        private static ScrollViewer WrapInScroll(StackPanel panel)
        {
            panel.Margin = new Thickness(0, 0, 4, 0);
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 4, 0, 0),
                Content = panel
            };
        }

        private SettingLevel ActiveLevel => _tabs.SelectedIndex == 0 ? SettingLevel.Plugin : SettingLevel.Instance;

        private void UpdateResetLabel() =>
            _resetButton.Content = UiText.Get(ActiveLevel == SettingLevel.Plugin ? "ui.resetAll" : "ui.instanceResetAll");

        private void ApplyTexts()
        {
            Title = $"{UiText.Get("ui.title")} v{FileVersion}";
            _header.Text = UiText.Get("ui.aiMode");
            _searchHint.Text = UiText.Get("ui.search");
            _pluginTab.Header = UiText.Get("ui.tab.plugin");
            _instanceTab.Header = UiText.Get("ui.tab.instance");
            UpdateResetLabel();
            _languageBox.ToolTip = UiText.Get("ui.language");
            _footerMode = FooterMode.Default;

            _fillingLanguage = true;
            _languageBox.ItemsSource = UiLanguage.All.Select(UiLanguage.Display).ToList();
            _languageBox.SelectedIndex = UiLanguage.Index(UiLanguage.Current);
            _fillingLanguage = false;
        }

        private void BuildRows()
        {
            _pluginPanel.Children.Clear();
            _instancePanel.Children.Clear();
            _settingRows.Clear();
            _groups.Clear();
            FillPanel(_pluginPanel, SettingLevel.Plugin);
            FillPanel(_instancePanel, SettingLevel.Instance);
        }

        /// <summary>
        /// Instance-level keys the Instance tab does not show. The port
        /// policy is chosen once in the plugin file, next to the port
        /// default it decides whether to use.
        /// </summary>
        private static readonly string[] InstanceTabHidden = { "auto_port" };

        private void FillPanel(StackPanel panel, SettingLevel level)
        {
            panel.Children.Add(new TextBlock
            {
                Text = UiText.Get(level == SettingLevel.Plugin ? "ui.tab.plugin.hint" : "ui.tab.instance.hint"),
                FontSize = 11.5,
                Foreground = Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
            IEnumerable<SettingDefinition> definitions = level == SettingLevel.Instance
                ? Settings.All.Where(definition => definition.Level == SettingLevel.Instance && !InstanceTabHidden.Contains(definition.Key))
                : Settings.All;
            foreach (var group in definitions.GroupBy(definition => definition.CategoryKey))
            {
                var header = new Button
                {
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 10, 0, 1),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Cursor = Cursors.Hand,
                    Focusable = false
                };
                var chevron = new TextBlock
                {
                    Text = "▾",
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0)
                };
                var headerLine = new StackPanel { Orientation = Orientation.Horizontal };
                headerLine.Children.Add(chevron);
                headerLine.Children.Add(new TextBlock
                {
                    Text = UiText.Get(group.Key),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Ink
                });
                header.Content = headerLine;
                var body = new StackPanel();
                var rule = new Border { Height = 1, Background = Rule, Margin = new Thickness(0, 0, 0, 4) };
                var setting = new SettingGroup { Header = header, Body = body, Rule = rule, CategoryKey = group.Key };
                header.Click += (_, _) => SetGroupExpanded(setting, !setting.Expanded);
                System.Windows.Automation.AutomationProperties.SetAutomationId(header, "setting:group." + group.Key);
                System.Windows.Automation.AutomationProperties.SetName(header, UiText.Get(group.Key));
                System.Windows.Automation.AutomationProperties.SetItemStatus(header, "expanded");
                _groups.Add(setting);
                panel.Children.Add(header);
                panel.Children.Add(rule);
                panel.Children.Add(body);
                foreach (var definition in group)
                    body.Children.Add(BuildRow(definition, level, setting));
            }
        }

        private sealed class SettingGroup
        {
            public Button Header = null!;
            public StackPanel Body = null!;
            public Border Rule = null!;
            public string CategoryKey = "";
            public bool Expanded = true;
        }

        private readonly List<SettingGroup> _groups = new();

        private static void SetGroupExpanded(SettingGroup group, bool expanded)
        {
            group.Expanded = expanded;
            group.Body.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)((StackPanel)group.Header.Content).Children[0]).Text = expanded ? "▾" : "▸";
            System.Windows.Automation.AutomationProperties.SetItemStatus(group.Header, expanded ? "expanded" : "collapsed");
        }

        private FrameworkElement BuildRow(SettingDefinition definition, SettingLevel tab, SettingGroup group)
        {
            var grid = new Grid { Margin = new Thickness(0, 7, 0, 7) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
            text.Children.Add(new TextBlock { Text = UiText.Title(definition), FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = UiText.Description(definition), FontSize = 11.5, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            Control control;
            var row = new SettingRow
            {
                Definition = definition,
                Tab = tab,
                Element = grid,
                Group = group
            };
            if (definition.Kind == SettingKind.Bool)
            {
                var check = new CheckBox { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0), IsThreeState = false };
                check.Click += (_, _) => Save(row, check.IsChecked == true ? "true" : "false");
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
                    var combo = new ComboBox { MinHeight = 26, HorizontalContentAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, ItemsSource = definition.Options };
                    combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string choice && row.Shown.Length > 0 && choice != row.Shown) Save(row, choice); };
                    combo.KeyDown += (_, e) =>
                    {
                        if (e.Key == Key.Enter || e.Key == Key.Space) { e.Handled = true; combo.IsDropDownOpen = !combo.IsDropDownOpen; }
                        else if (e.Key == Key.Escape && combo.IsDropDownOpen) { e.Handled = true; combo.IsDropDownOpen = false; }
                    };
                    combo.PreviewMouseLeftButtonDown += (_, e) =>
                    {
                        if (!combo.IsKeyboardFocusWithin) combo.Focus();
                        if (!combo.IsDropDownOpen) { e.Handled = true; combo.IsDropDownOpen = true; }
                    };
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
                    box.LostKeyboardFocus += (_, _) => { if (box.Text != row.Shown) Save(row, box.Text.Trim()); };
                    box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _search.Focus(); } };
                    control = box;
                }
            }

            System.Windows.Automation.AutomationProperties.SetAutomationId(control,
                (tab == SettingLevel.Plugin ? "setting:" : "instance:") + definition.Key);
            System.Windows.Automation.AutomationProperties.SetName(control, definition.Key);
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
                Child = badgeText,
                Visibility = Visibility.Collapsed
            };
            side.Children.Add(badge);
            Grid.SetColumn(side, 2);
            grid.Children.Add(side);

            row.Badge = badge;
            row.BadgeText = badgeText;
            _settingRows.Add(row);
            return grid;
        }

        private static JToken Token(SettingDefinition definition, string text) => definition.Kind switch
        {
            SettingKind.Bool => new JValue(bool.Parse(text)),
            SettingKind.Int => new JValue(int.Parse(text, CultureInfo.InvariantCulture)),
            SettingKind.Long => new JValue(long.Parse(text, CultureInfo.InvariantCulture)),
            SettingKind.StringList => text.Trim().Length == 0 ? JValue.CreateNull() : new JValue(text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToArray()),
            _ => new JValue(text)
        };

        /// <summary>
        /// Probes the text on a copy of the live values first, so a value the
        /// row cannot parse or that sits below its minimum is refused before
        /// anything is published or written. A row on the Plugin tab then
        /// goes to the plugin file; a row on the Instance tab is published in
        /// memory for this Revit instance only.
        /// </summary>
        private void Save(SettingRow row, string text)
        {
            var definition = row.Definition;
            var snapshot = CliBridgeConfigLoader.Snapshots.Current;
            if (snapshot is null)
                return;

            var probe = snapshot.Config.Clone();
            try
            {
                definition.Write(probe, text);
                CliBridgeConfigLoader.RefuseBelowMinimum(probe);
            }
            catch (ArgumentException)
            {
                FooterError(string.Format(UiText.Get("ui.errorNumber"), definition.Key));
                return;
            }
            catch (Exception)
            {
                FooterError(string.Format(UiText.Get(definition.Kind is SettingKind.Int or SettingKind.Long ? "ui.errorNumber" : "ui.errorValue"), definition.Key));
                return;
            }

            string savedKey;
            try
            {
                if (row.Tab == SettingLevel.Instance)
                {
                    CliBridgeConfigLoader.SetInstanceValue(definition, text);
                    CliLogger.Info("config_ui_instance_set", ("key", definition.Key));
                    savedKey = definition.Scope == SettingScope.BridgeRestart ? "ui.instanceSavedBridge" : "ui.instanceSavedLive";
                }
                else
                {
                    if (definition.Level == SettingLevel.Instance)
                        CliBridgeConfigLoader.ClearRuntimeOverride(definition.Key);
                    CliBridgeConfigLoader.WriteSettings(CliBridgeConfigLoader.ResolveConfigPath(),
                        new Dictionary<string, JToken?> { [definition.Key] = Token(definition, text) });
                    CliLogger.Info("config_ui_set", ("key", definition.Key));
                    savedKey = definition.Scope switch
                    {
                        SettingScope.BridgeRestart => "ui.savedBridge",
                        SettingScope.RevitRestart => "ui.savedRevit",
                        _ => "ui.savedLive"
                    };
                }
            }
            catch (Exception ex)
            {
                FooterError(string.Format(UiText.Get("ui.errorSave"), definition.Key, ex.Message));
                CliLogger.Warn("config_ui_write_failed", ("key", definition.Key), ("error", ex.Message));
                Refresh();
                return;
            }

            FooterSaved(string.Format(UiText.Get(savedKey), definition.Key));
        }

        /// <summary>
        /// The footer button acts on the active tab: on the Plugin tab it
        /// returns every row to its default in the plugin file and drops
        /// every instance value; on the Instance tab it returns only the
        /// instance values to the plugin defaults and leaves the file alone.
        /// </summary>
        private void OnResetAll(object sender, RoutedEventArgs e)
        {
            var snapshot = CliBridgeConfigLoader.Snapshots.Current;
            if (snapshot is null)
                return;

            if (ActiveLevel == SettingLevel.Instance)
            {
                ResetInstance(snapshot);
                return;
            }

            var rows = _settingRows.Where(row => row.Tab == SettingLevel.Plugin).ToList();
            var changed = rows
                .Where(row => row.Definition.Read(Source(row, snapshot)) != row.Definition.DefaultValue
                    || snapshot.RuntimeOverrides.Contains(row.Definition.Key))
                .Select(row => row.Definition.Key)
                .ToList();
            if (changed.Count == 0)
            {
                FooterError(UiText.Get("ui.resetNone"));
                Refresh();
                return;
            }

            var confirm = string.Format(UiText.Get("ui.resetConfirm"), changed.Count, rows.Count);
            if (!Confirm(this, UiText.Get("ui.resetAll"), confirm))
                return;

            try
            {
                var values = new Dictionary<string, JToken?>();
                foreach (var key in changed)
                    values[key] = null;
                foreach (var key in snapshot.RuntimeOverrides)
                    CliBridgeConfigLoader.ClearRuntimeOverride(key);
                CliBridgeConfigLoader.WriteSettings(CliBridgeConfigLoader.ResolveConfigPath(), values);
                CliLogger.Info("config_ui_reset", ("keys", string.Join(",", changed)));
                FooterSaved(UiText.Get("ui.resetDone"));
            }
            catch (Exception ex)
            {
                FooterError(string.Format(UiText.Get("ui.errorReset"), ex.Message));
                CliLogger.Warn("config_ui_reset_failed", ("error", ex.Message));
            }

            Refresh();
        }

        private void ResetInstance(ConfigSnapshot snapshot)
        {
            var rows = _settingRows.Where(row => row.Tab == SettingLevel.Instance).ToList();
            var changed = rows
                .Where(row => snapshot.RuntimeOverrides.Contains(row.Definition.Key))
                .Select(row => row.Definition.Key)
                .ToList();
            if (changed.Count == 0)
            {
                FooterError(UiText.Get("ui.resetNone"));
                Refresh();
                return;
            }

            var confirm = string.Format(UiText.Get("ui.instanceResetConfirm"), changed.Count, rows.Count);
            if (!Confirm(this, UiText.Get("ui.instanceResetAll"), confirm))
                return;

            try
            {
                foreach (var key in changed)
                    CliBridgeConfigLoader.ClearRuntimeOverride(key);
                CliLogger.Info("config_ui_instance_reset", ("keys", string.Join(",", changed)));
                FooterSaved(UiText.Get("ui.instanceResetDone"));
            }
            catch (Exception ex)
            {
                FooterError(string.Format(UiText.Get("ui.errorReset"), ex.Message));
                CliLogger.Warn("config_ui_instance_reset_failed", ("error", ex.Message));
            }

            Refresh();
        }

        private void FooterSaved(string message)
        {
            _footerMode = FooterMode.Saved;
            _footer.Foreground = Muted;
            _footer.Text = message;
        }

        private void FooterError(string message)
        {
            _footerMode = FooterMode.Error;
            _footer.Text = message;
            _footer.Foreground = ErrorInk;
        }

        /// <summary>
        /// A modal question with Yes and No in the window's language. The
        /// native message box is not used because its button labels follow
        /// the Windows UI language, not the chosen one.
        /// </summary>
        private static bool Confirm(Window owner, string title, string message)
        {
            var yes = new Button { Content = UiText.Get("ui.yes"), MinWidth = 84, MinHeight = 28, IsDefault = true };
            var no = new Button { Content = UiText.Get("ui.no"), MinWidth = 84, MinHeight = 28, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(yes);
            buttons.Children.Add(no);

            var dialog = new Window
            {
                Title = title,
                Owner = owner,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                SizeToContent = SizeToContent.WidthAndHeight,
                FontFamily = owner.FontFamily,
                Foreground = Ink
            };
            var panel = new Grid { Margin = new Thickness(18) };
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = Accent,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 14, 0),
                Child = new TextBlock { Text = "?", FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
            panel.Children.Add(icon);
            var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            panel.Children.Add(text);
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.Children.Add(panel);
            var buttonHost = new Grid { Margin = new Thickness(18, 0, 18, 18) };
            buttonHost.Children.Add(buttons);
            Grid.SetRow(buttonHost, 1);
            root.Children.Add(buttonHost);
            dialog.Content = root;

            var confirmed = false;
            yes.Click += (_, _) => { confirmed = true; dialog.DialogResult = true; };
            dialog.ShowDialog();
            return confirmed;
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
            _statusText.Text = UiText.Get(enabled ? "ui.enabled" : "ui.disabled");
            _detailText.Text = enabled
                ? string.Format(UiText.Get("ui.detailOn"), revitVersion, port)
                : UiText.Get("ui.detailOff");
            _toggleButton.Content = UiText.Get(enabled ? "ui.disable" : "ui.enable");
            _toggleButton.IsEnabled = true;

            RefreshSettings();
        }

        /// <summary>
        /// The values a row shows: an instance row reads the live values,
        /// instance value included; a plugin row reads the file's values.
        /// </summary>
        private static CliBridgeConfig Source(SettingRow row, ConfigSnapshot snapshot) =>
            row.Tab == SettingLevel.Instance ? snapshot.Config : snapshot.FileConfig ?? snapshot.Config;

        private void RefreshSettings()
        {
            var snapshot = CliBridgeConfigLoader.Snapshots.Current;
            if (snapshot is null)
                return;

            var filter = _search.Text.Trim();
            var waitingForRevit = 0;
            var groupsWithMatch = new HashSet<SettingGroup>();
            foreach (var row in _settingRows)
            {
                var definition = row.Definition;
                var value = definition.Read(Source(row, snapshot));
                var overridden = snapshot.RuntimeOverrides.Contains(definition.Key);

                var matches = filter.Length == 0 || Matches(definition, filter);
                row.Element.Visibility = matches ? Visibility.Visible : Visibility.Collapsed;
                if (matches && filter.Length > 0)
                {
                    groupsWithMatch.Add(row.Group);
                    if (!row.Group.Expanded)
                        SetGroupExpanded(row.Group, true);
                }

                if (!row.Control.IsKeyboardFocusWithin && value != row.Shown)
                    Show(row, value);

                row.Badge.Background = BadgeBackground;
                row.BadgeText.Foreground = Ink;
                if (overridden)
                {
                    row.Badge.Visibility = Visibility.Visible;
                    row.BadgeText.Text = UiText.Get("ui.badgeOverride");
                    row.Badge.Background = WarnBackground;
                    row.BadgeText.Foreground = WarnInk;
                }
                else
                {
                    switch (definition.Scope)
                    {
                        case SettingScope.BridgeRestart:
                            row.Badge.Visibility = Visibility.Visible;
                            row.BadgeText.Text = UiText.Get("ui.badgeBridge");
                            break;
                        case SettingScope.RevitRestart:
                            row.Badge.Visibility = Visibility.Visible;
                            row.BadgeText.Text = UiText.Get("ui.badgeRevit");
                            break;
                        default:
                            row.Badge.Visibility = Visibility.Collapsed;
                            break;
                    }
                }

                if (definition.Scope == SettingScope.RevitRestart && snapshot.FileConfig is not null
                    && value != definition.Read(snapshot.Config))
                    waitingForRevit++;
            }

            foreach (var group in _groups)
            {
                var show = filter.Length == 0 || groupsWithMatch.Contains(group);
                group.Header.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                group.Rule.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                group.Body.Visibility = show && group.Expanded ? Visibility.Visible : Visibility.Collapsed;
            }

            if (_footerMode != FooterMode.Default)
                return;

            _footer.Foreground = Muted;
            _footer.Text = waitingForRevit > 0
                ? string.Format(UiText.Get("ui.footerWaiting"), waitingForRevit)
                : "";
        }

        private static bool Matches(SettingDefinition definition, string filter) =>
            Has(UiText.Title(definition), filter) || Has(definition.Key, filter) || Has(UiText.Description(definition), filter);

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
