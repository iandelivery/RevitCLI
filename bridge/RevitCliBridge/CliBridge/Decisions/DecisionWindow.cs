using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RevitCliBridge.Decisions
{
    /// <summary>
    /// The modeless decision window on the Revit thread: the question, the
    /// allowed choices as buttons, and the time left. A click is one answer
    /// through <see cref="DecisionRegistry.Decide"/> on channel revit. The
    /// window is not the only way to answer: once the record is no longer
    /// pending the window says who answered and closes by itself. Closing
    /// the window is not an answer, so a close is refused while the record
    /// is pending; the decision expires on its own and the window then
    /// closes. The window is never a dialog to the host probe.
    /// </summary>
    public sealed class DecisionWindow : Window
    {
        /// <summary>The title of every decision window.</summary>
        public const string TitleText = "Revit CLI Bridge Decision";

        private const double WindowWidth = 540;
        private const double QuestionMaxHeight = 220;

        private readonly string _decisionId;
        private readonly DecisionRegistry _registry;
        private readonly Func<DecisionOption, DecisionGrant> _grantOf;
        private readonly Action<DecisionRecord>? _answered;
        private readonly DispatcherTimer _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        private readonly TextBlock _countdown;
        private readonly TextBlock _status;
        private bool _done;

        /// <param name="record">The pending decision the window is about.</param>
        /// <param name="registry">The registry the buttons answer through.</param>
        /// <param name="grantOf">The grant each option gives with the answer.</param>
        /// <param name="answered">Called on the UI thread with the settled
        /// record after a click, whatever the outcome.</param>
        public DecisionWindow(DecisionRecord record, DecisionRegistry registry,
            Func<DecisionOption, DecisionGrant> grantOf, Action<DecisionRecord>? answered = null)
        {
            _decisionId = record.DecisionId;
            _registry = registry;
            _grantOf = grantOf;
            _answered = answered;

            Title = TitleText;
            Width = WindowWidth;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = false;
            Topmost = true;
            SnapsToDevicePixels = true;
            Background = Brushes.White;

            int language = UiLanguage.Index(UiLanguage.Current);
            var head = new TextBlock
            {
                Text = Headline(record, language),
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap
            };
            var question = new TextBox
            {
                Text = record.Question,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(0, 8, 0, 12),
                MaxHeight = QuestionMaxHeight,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            var buttons = new WrapPanel();
            foreach (var option in record.Options)
            {
                var button = new Button
                {
                    Content = option.Label,
                    Padding = new Thickness(14, 6, 14, 6),
                    Margin = new Thickness(0, 0, 8, 8),
                    IsDefault = !option.Destructive && option == record.Options[0]
                };
                button.Click += (_, _) => Choose(option);
                buttons.Children.Add(button);
            }
            _countdown = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Foreground = Brush("#616161") };
            _status = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel();
            panel.Children.Add(head);
            panel.Children.Add(question);
            panel.Children.Add(buttons);
            panel.Children.Add(_countdown);
            panel.Children.Add(_status);
            var border = new Border { Child = panel, Padding = new Thickness(18) };
            Content = border;

            Closing += OnClosing;
            Closed += (_, _) => _timer.Stop();
            _timer.Tick += (_, _) => Refresh();
            Refresh();
            _timer.Start();
        }

        private static SolidColorBrush Brush(string hex) =>
            new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        private static string Headline(DecisionRecord record, int language) =>
            record.TaskId is null
                ? UiText.Get("decision.headline." + record.Kind.ToWire(), language)
                : UiText.Format("decision.headline.task." + record.Kind.ToWire(), record.TaskId);

        private void Choose(DecisionOption option)
        {
            var outcome = _registry.Decide(_decisionId, option.Id, null, DecidedBy.Human, Channel.Revit, _grantOf(option));
            var record = _registry.Get(_decisionId);
            if (outcome == DecideOutcome.Decided)
            {
                _status.Text = UiText.Format("decision.answered", option.Label);
                _answered?.Invoke(record!);
            }
            else if (record is not null && record.State == DecisionState.Decided)
            {
                _status.Text = UiText.Format("decision.answeredElsewhere", record.Choice ?? string.Empty);
                _answered?.Invoke(record);
            }
            else
            {
                _status.Text = UiText.Format("decision.refused", DecisionHttp.ErrorCodeOf(outcome));
            }
            Refresh();
        }

        private void Refresh()
        {
            var record = _registry.Get(_decisionId);
            if (record is null || record.State != DecisionState.Pending)
            {
                if (!_done && record is { State: DecisionState.Decided } && _status.Text.Length == 0)
                    _status.Text = UiText.Format("decision.answeredElsewhere", record.Choice ?? string.Empty);
                ForceClose();
                return;
            }
            var left = record.ExpiresAt - DateTimeOffset.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                _registry.Expire();
                ForceClose();
                return;
            }
            _countdown.Text = UiText.Format("decision.expiresIn", (int)left.TotalSeconds);
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (_done) return;
            e.Cancel = true;
            _status.Text = UiText.Get("decision.closeRefused");
        }

        /// <summary>
        /// Closes the window whatever the record's state, for a bridge that
        /// stops. The closing guard is lifted first.
        /// </summary>
        public void ForceClose()
        {
            _done = true;
            _timer.Stop();
            Close();
        }
    }
}
