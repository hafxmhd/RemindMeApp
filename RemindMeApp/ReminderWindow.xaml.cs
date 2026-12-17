using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace RemindMeApp
{
    public partial class ReminderWindow : Window
    {
        private readonly ReminderTask _task;
        private readonly Action<int> _markDone;
        private readonly Action<int> _snooze;
        private readonly Action<int>? _dismiss;
        private readonly AnimatedCharacterData _characterData;
        private DispatcherTimer? _gifTimer;
        private int _gifFrameIndex;
        private bool _isClosing;

        public ReminderWindow(
            ReminderTask task,
            Action<int> markDone,
            Action<int> snooze,
            Action<int>? dismiss = null,
            string? characterSource = null)
        {
            InitializeComponent();

            _task = task;
            _markDone = markDone;
            _snooze = snooze;
            _dismiss = dismiss;

            _characterData = CharacterMediaHelper.Load(characterSource);
            CharacterImage.Source = _characterData.FirstFrame;
            Closed += (_, _) => _gifTimer?.Stop();

            // Set greeting — personalised with name when available
            string title = task.Title?.Trim() ?? string.Empty;
            string nameSegment = string.IsNullOrWhiteSpace(task.PersonName)
                ? string.Empty
                : $" {task.PersonName.Trim()}";

            GreetingText.Text = $"Hey{nameSegment}!";
            bool isWaterTask =
                title.Contains("water", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("drink", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("hydrate", StringComparison.OrdinalIgnoreCase);
            GreetingEmoji.Text = isWaterTask ? "💧" : "👋";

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
            StartGifAnimationIfNeeded();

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

            PlayBubbleEntranceAnimations();
            PlayEmojiWaveAnimation();
        }

        private void PlayBubbleEntranceAnimations()
        {
            var popAnim = new DoubleAnimation
            {
                From = 0.84,
                To = 1.0,
                BeginTime = TimeSpan.FromMilliseconds(140),
                Duration = TimeSpan.FromMilliseconds(450),
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 }
            };
            BubblePopScale.BeginAnimation(ScaleTransform.ScaleXProperty, popAnim);
            BubblePopScale.BeginAnimation(ScaleTransform.ScaleYProperty, popAnim);

            var floatAnim = new DoubleAnimation
            {
                From = 0,
                To = -3.5,
                Duration = TimeSpan.FromSeconds(2.1),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            BubbleFloatTransform.BeginAnimation(TranslateTransform.YProperty, floatAnim);
        }

        private void PlayEmojiWaveAnimation()
        {
            var waveAnim = new DoubleAnimation
            {
                From = -12,
                To = 16,
                Duration = TimeSpan.FromMilliseconds(220),
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            waveAnim.Completed += (_, _) =>
            {
                var settleAnim = new DoubleAnimation
                {
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(160)
                };
                EmojiRotate.BeginAnimation(RotateTransform.AngleProperty, settleAnim);
            };
            EmojiRotate.BeginAnimation(RotateTransform.AngleProperty, waveAnim);
        }

        private void BubbleContainer_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_isClosing) return;

            var scaleUp = new DoubleAnimation
            {
                To = 1.025,
                Duration = TimeSpan.FromMilliseconds(160),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BubbleHoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleUp);
            BubbleHoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleUp);

            BubbleShadow.BeginAnimation(
                System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty,
                new DoubleAnimation { To = 22, Duration = TimeSpan.FromMilliseconds(160) });
            BubbleShadow.BeginAnimation(
                System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
                new DoubleAnimation { To = 0.38, Duration = TimeSpan.FromMilliseconds(160) });

            PlayEmojiWaveAnimation();
        }

        private void BubbleContainer_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_isClosing) return;

            var scaleDown = new DoubleAnimation
            {
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BubbleHoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleDown);
            BubbleHoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleDown);

            BubbleShadow.BeginAnimation(
                System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty,
                new DoubleAnimation { To = 16, Duration = TimeSpan.FromMilliseconds(180) });
            BubbleShadow.BeginAnimation(
                System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
                new DoubleAnimation { To = 0.28, Duration = TimeSpan.FromMilliseconds(180) });
        }

        private void StartGifAnimationIfNeeded()
        {
            if (!_characterData.IsAnimated) return;

            _gifFrameIndex = 0;
            _gifTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(_characterData.DelaysMs[0])
            };
            _gifTimer.Tick += (_, _) =>
            {
                if (_isClosing)
                {
                    _gifTimer?.Stop();
                    return;
                }

                _gifFrameIndex = (_gifFrameIndex + 1) % _characterData.Frames.Count;
                CharacterImage.Source = _characterData.Frames[_gifFrameIndex];
                if (_gifTimer != null)
                {
                    _gifTimer.Interval = TimeSpan.FromMilliseconds(_characterData.DelaysMs[_gifFrameIndex]);
                }
            };
            _gifTimer.Start();
        }

        private void AnimateAndClose(Action? onCompleted = null)
        {
            if (_isClosing) return;
            _isClosing = true;
            _gifTimer?.Stop();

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
