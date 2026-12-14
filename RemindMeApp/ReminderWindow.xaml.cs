using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace RemindMeApp
{
    public partial class ReminderWindow : Window
    {
        private readonly ReminderTask _task;
        private readonly Action<int> _markDone;
        private readonly Action<int> _snooze;
        private readonly Action<int>? _dismiss;
        private bool _isClosing;

        public ReminderWindow(
            ReminderTask task,
            Action<int> markDone,
            Action<int> snooze,
            Action<int>? dismiss = null)
        {
            InitializeComponent();

            _task = task;
            _markDone = markDone;
            _snooze = snooze;
            _dismiss = dismiss;

            // Set greeting — personalised with name when available
            string title = task.Title?.Trim() ?? string.Empty;
            string nameSegment = string.IsNullOrWhiteSpace(task.PersonName)
                ? string.Empty
                : $" {task.PersonName.Trim()}";

            if (title.Contains("water", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("drink", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("hydrate", StringComparison.OrdinalIgnoreCase))
            {
                GreetingText.Text = $"Hey{nameSegment}! 💧";
            }
            else
            {
                GreetingText.Text = $"Hey{nameSegment}! 👋";
            }

            TaskTitleText.Text = string.IsNullOrWhiteSpace(title) ? "It's time for your task!" : title;

            if (string.IsNullOrWhiteSpace(task.Description))
            {
                if (task.RepeatIntervalMinutes == MainWindow.DailyIntervalMinutes)
                {
                    string timeText = string.IsNullOrWhiteSpace(task.StartTime)
                        ? task.DueAt.ToString("h:mm tt")
                        : task.StartTime;
                    TaskDescriptionText.Text = $"Repeats daily at {timeText}";
                    TaskDescriptionText.Visibility = Visibility.Visible;
                }
                else if (task.RepeatIntervalMinutes > 0 && !string.IsNullOrWhiteSpace(task.StartTime) && !string.IsNullOrWhiteSpace(task.EndTime))
                {
                    TaskDescriptionText.Text = $"Repeats {task.IntervalDisplay.ToLower()} ({task.StartTime} – {task.EndTime})";
                    TaskDescriptionText.Visibility = Visibility.Visible;
                }
                else
                {
                    TaskDescriptionText.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                TaskDescriptionText.Text = task.Description;
                TaskDescriptionText.Visibility = Visibility.Visible;
            }

            // Position window flush at bottom-left of work area (above taskbar, no extra margin)
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Left;        // flush to left edge
            Top = workArea.Bottom - Height; // flush to bottom of work area
        }

        private void ReminderWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Start off-screen to the left (-350px)
            var slide = new TranslateTransform(-350, 0);
            RootContainer.RenderTransform = slide;
            Opacity = 0;

            // Slide in smoothly from the left side
            var slideAnim = new DoubleAnimation
            {
                From = -350,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(550),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            var fadeAnim = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(450)
            };

            BeginAnimation(Window.OpacityProperty, fadeAnim);
            slide.BeginAnimation(TranslateTransform.XProperty, slideAnim);
        }

        private void AnimateAndClose(Action? onCompleted = null)
        {
            if (_isClosing) return;
            _isClosing = true;

            var slide = RootContainer.RenderTransform as TranslateTransform;
            if (slide == null)
            {
                slide = new TranslateTransform(0, 0);
                RootContainer.RenderTransform = slide;
            }

            // Slide back out to the left
            var slideOut = new DoubleAnimation
            {
                To = -350,
                Duration = TimeSpan.FromMilliseconds(350),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            var fadeOut = new DoubleAnimation
            {
                To = 0,
                Duration = TimeSpan.FromMilliseconds(300)
            };

            slideOut.Completed += (_, _) =>
            {
                try
                {
                    onCompleted?.Invoke();
                }
                finally
                {
                    Close();
                }
            };

            BeginAnimation(Window.OpacityProperty, fadeOut);
            slide.BeginAnimation(TranslateTransform.XProperty, slideOut);
        }

        private void DoneButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateAndClose(() => _markDone(_task.Id));
        }

        private void SnoozeButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateAndClose(() => _snooze(_task.Id));
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            AnimateAndClose(() => _dismiss?.Invoke(_task.Id));
        }
    }
}
