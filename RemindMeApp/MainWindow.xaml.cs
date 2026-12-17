using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace RemindMeApp
{
    public partial class MainWindow : Window
    {
        private readonly DatabaseHelper _database;
        private readonly List<ReminderTask> _tasks = new();
        private readonly HashSet<int> _shownTaskIds = new();

        private readonly Forms.NotifyIcon _trayIcon;
        private readonly DispatcherTimer _scheduler;
        private readonly DispatcherTimer _characterPreviewTimer;

        private bool _allowExit;
        private string _savedPersonName = string.Empty;
        private string _selectedCharacterSource = CharacterMediaHelper.DefaultCharacterSource;
        private readonly List<CharacterOption> _characters = new();

        public const int DailyIntervalMinutes = 1440;

        // ── 12-hour dropdown options ───────────────────────────────────────────
        private static readonly string[] Hours =
            { "12", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11" };

        private static readonly string[] Minutes =
            Enumerable.Range(0, 60).Select(m => m.ToString("D2")).ToArray();

        public MainWindow()
        {
            InitializeComponent();

            _database = new DatabaseHelper();

            TaskDatePicker.SelectedDate = DateTime.Today;

            // Populate hour / minute dropdowns for Start and End times
            PopulateTimePickers();

            // Default start time: 9:00 AM
            SetTimePicker(StartHourBox, StartMinuteBox, StartAmPmBox, 9, 0);

            // Default end time: 6:00 PM
            SetTimePicker(EndHourBox, EndMinuteBox, EndAmPmBox, 18, 0);

            // Create the system tray icon.
            var trayMenu = new Forms.ContextMenuStrip();

            trayMenu.Items.Add("Open RemindMe", null, (_, _) =>
            {
                ShowMainWindow();
            });

            trayMenu.Items.Add("Exit", null, (_, _) =>
            {
                ExitApplication();
            });

            _trayIcon = new Forms.NotifyIcon
            {
                Text = "RemindMe - Task Companion",
                Icon = Drawing.SystemIcons.Application,
                ContextMenuStrip = trayMenu,
                Visible = true
            };

            _trayIcon.DoubleClick += (_, _) =>
            {
                ShowMainWindow();
            };

            // Closing the window hides the app instead.
            Closing += MainWindow_Closing;

            // Load saved name into the field so the user doesn't have to retype it
            _savedPersonName = _database.GetSavedPersonName()?.Trim() ?? string.Empty;
            PersonNameBox.Text = _savedPersonName;

            // Load built-in + custom animated characters and restore selection
            LoadCharacters();

            // Load saved tasks and start the scheduler.
            LoadTasks();

            _scheduler = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };

            _scheduler.Tick += Scheduler_Tick;
            _scheduler.Start();

            _characterPreviewTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _characterPreviewTimer.Tick += CharacterPreviewTimer_Tick;
        }

        // ── Time picker helpers ────────────────────────────────────────────────

        private void PopulateTimePickers()
        {
            foreach (string h in Hours)
            {
                StartHourBox.Items.Add(h);
                EndHourBox.Items.Add(h);
            }

            foreach (string m in Minutes)
            {
                StartMinuteBox.Items.Add(m);
                EndMinuteBox.Items.Add(m);
            }
        }

        /// <summary>Sets hour/minute/ampm dropdowns from a 24-hour hour and minute.</summary>
        private static void SetTimePicker(ComboBox hourBox, ComboBox minuteBox, ComboBox amPmBox,
                                          int hour24, int minute)
        {
            bool isPm = hour24 >= 12;
            int hour12 = hour24 % 12;
            if (hour12 == 0) hour12 = 12;

            hourBox.SelectedItem = hour12.ToString();
            minuteBox.SelectedItem = Math.Clamp(minute, 0, 59).ToString("D2");
            amPmBox.SelectedIndex = isPm ? 1 : 0;
        }

        /// <summary>Reads a 12-hour time picker and returns a 24-hour TimeSpan, or null if incomplete.</summary>
        private static TimeSpan? ReadTimePicker(ComboBox hourBox, ComboBox minuteBox, ComboBox amPmBox)
        {
            if (hourBox.SelectedItem is not string hStr ||
                minuteBox.SelectedItem is not string mStr ||
                amPmBox.SelectedItem is not ComboBoxItem amPmItem)
            {
                return null;
            }

            if (!int.TryParse(hStr, out int hour12) ||
                !int.TryParse(mStr, out int minute))
            {
                return null;
            }

            bool isPm = amPmItem.Content?.ToString() == "PM";
            int hour24 = hour12 % 12 + (isPm ? 12 : 0);

            return new TimeSpan(hour24, minute, 0);
        }

        /// <summary>Formats a TimeSpan as a 12-hour display string for storage, e.g. "9:00 AM".</summary>
        private static string FormatTime12(TimeSpan t)
        {
            int h = t.Hours;
            bool pm = h >= 12;
            int h12 = h % 12;
            if (h12 == 0) h12 = 12;
            return $"{h12}:{t.Minutes:D2} {(pm ? "PM" : "AM")}";
        }

        // ── Validation & Inline Status Helpers ─────────────────────────────────

        private static void SetFieldError(TextBlock? errorLabel, string? message, params FrameworkElement?[] controls)
        {
            bool hasError = !string.IsNullOrEmpty(message);

            if (errorLabel != null)
            {
                errorLabel.Text = message ?? string.Empty;
                errorLabel.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;
            }

            foreach (var control in controls)
            {
                if (control != null)
                {
                    control.Tag = hasError ? "Error" : null;
                }
            }
        }

        private void ClearFormStatus()
        {
            if (FormStatusBorder != null)
            {
                FormStatusBorder.Visibility = Visibility.Collapsed;
            }
        }

        private void ShowFormStatus(string message, bool isError)
        {
            if (FormStatusBorder == null || FormStatusText == null) return;

            FormStatusText.Text = message;
            if (isError)
            {
                FormStatusBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(59, 24, 24));
                FormStatusBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 29, 29));
                FormStatusText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(252, 165, 165));
            }
            else
            {
                FormStatusBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(6, 78, 59));
                FormStatusBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(4, 120, 87));
                FormStatusText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(110, 231, 183));
            }

            FormStatusBorder.Visibility = Visibility.Visible;
        }

        private void ClearAllValidation()
        {
            SetFieldError(TitleErrorText, null, TaskTitleBox);
            SetFieldError(DateErrorText, null, TaskDatePicker);
            SetFieldError(StartTimeErrorText, null, StartHourBox, StartMinuteBox, StartAmPmBox);
            SetFieldError(EndTimeErrorText, null, EndHourBox, EndMinuteBox, EndAmPmBox);
            ClearFormStatus();
        }

        private void TaskTitleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            SetFieldError(TitleErrorText, null, TaskTitleBox);
            ClearFormStatus();
        }

        private void TaskDatePicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            SetFieldError(DateErrorText, null, TaskDatePicker);
            SetFieldError(StartTimeErrorText, null, StartHourBox, StartMinuteBox, StartAmPmBox);
            ClearFormStatus();
        }

        private void StartTimePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SetFieldError(StartTimeErrorText, null, StartHourBox, StartMinuteBox, StartAmPmBox);
            SetFieldError(EndTimeErrorText, null, EndHourBox, EndMinuteBox, EndAmPmBox);
            ClearFormStatus();
        }

        private void EndTimePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SetFieldError(EndTimeErrorText, null, EndHourBox, EndMinuteBox, EndAmPmBox);
            ClearFormStatus();
        }

        // ── Selection-changed handler ──────────────────────────────────────────

        private void RepeatIntervalComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EndTimePanel == null) return;

            SetFieldError(DateErrorText, null, TaskDatePicker);
            SetFieldError(StartTimeErrorText, null, StartHourBox, StartMinuteBox, StartAmPmBox);
            SetFieldError(EndTimeErrorText, null, EndHourBox, EndMinuteBox, EndAmPmBox);
            ClearFormStatus();

            int interval = GetSelectedIntervalMinutes();
            if (interval == 0)
            {
                StartTimeLabel.Text = "⏰ Reminder time";
                EndTimeLabel.Text = "⏳ End time (repeating only)";
                EndTimePanel.IsEnabled = false;
                EndTimePanel.Opacity = 0.45;
            }
            else if (interval == DailyIntervalMinutes)
            {
                StartTimeLabel.Text = "⏰ Daily reminder time";
                EndTimeLabel.Text = "⏳ End time (not needed for daily)";
                EndTimePanel.IsEnabled = false;
                EndTimePanel.Opacity = 0.45;
            }
            else
            {
                StartTimeLabel.Text = "⏰ Start time";
                EndTimeLabel.Text = "⏳ End time";
                EndTimePanel.IsEnabled = true;
                EndTimePanel.Opacity = 1.0;
            }
        }

        private int GetSelectedIntervalMinutes()
        {
            return RepeatIntervalComboBox.SelectedIndex switch
            {
                1 => 15,
                2 => 30,
                3 => 60,
                4 => 120,
                5 => DailyIntervalMinutes,
                _ => 0
            };
        }

        // ── Task list & Search ────────────────────────────────────────────────

        private void LoadTasks()
        {
            _tasks.Clear();
            _tasks.AddRange(_database.GetTasks());

            UpdateTaskCountBadge();
            ApplyFilter();
        }

        private void UpdateTaskCountBadge()
        {
            if (TaskCountBadge == null) return;

            int activeCount = _tasks.Count(t => !t.IsCompleted);
            TaskCountBadge.Text = activeCount == 1 ? "1 active" : $"{activeCount} active";
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            if (TasksListView == null || EmptyStatePanel == null) return;

            string query = SearchBox?.Text?.Trim() ?? string.Empty;
            var filtered = string.IsNullOrWhiteSpace(query)
                ? _tasks
                : _tasks.Where(t =>
                    (t.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.PersonName != null && t.PersonName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

            TasksListView.ItemsSource = null;
            TasksListView.ItemsSource = filtered;

            if (filtered.Count == 0)
            {
                TasksListView.Visibility = Visibility.Collapsed;
                EmptyStatePanel.Visibility = Visibility.Visible;

                if (string.IsNullOrWhiteSpace(query))
                {
                    EmptyStateTitle.Text = "No reminders yet";
                    EmptyStateSubtitle.Text = "Create a new task above to get started.";
                }
                else
                {
                    EmptyStateTitle.Text = "No matching tasks";
                    EmptyStateSubtitle.Text = $"No reminders match '{query}'.";
                }
            }
            else
            {
                TasksListView.Visibility = Visibility.Visible;
                EmptyStatePanel.Visibility = Visibility.Collapsed;
            }
        }

        // ── Save ───────────────────────────────────────────────────────────────

        private void SaveTaskButton_Click(object sender, RoutedEventArgs e)
        {
            ClearAllValidation();

            string title = TaskTitleBox.Text.Trim();
            string description = TaskDescriptionBox.Text.Trim();
            string personName = PersonNameBox.Text.Trim();

            int intervalMinutes = GetSelectedIntervalMinutes();
            DateTime now = DateTime.Now;
            System.Windows.Controls.Control? firstInvalidControl = null;
            bool hasErrors = false;

            if (string.IsNullOrWhiteSpace(title))
            {
                SetFieldError(TitleErrorText, "Please enter a task title.", TaskTitleBox);
                firstInvalidControl ??= TaskTitleBox;
                hasErrors = true;
            }

            DateTime selectedDate = default;
            bool hasValidDate = false;
            if (TaskDatePicker.SelectedDate is not DateTime date)
            {
                SetFieldError(DateErrorText, "Please select a reminder date.", TaskDatePicker);
                firstInvalidControl ??= TaskDatePicker;
                hasErrors = true;
            }
            else if (date.Date < now.Date)
            {
                SetFieldError(
                    DateErrorText,
                    intervalMinutes == 0 ? "Please select a future date." : "Please select today or a future date.",
                    TaskDatePicker);
                firstInvalidControl ??= TaskDatePicker;
                hasErrors = true;
            }
            else
            {
                selectedDate = date;
                hasValidDate = true;
            }

            TimeSpan startTime = TimeSpan.Zero;
            bool hasValidStartTime = false;
            TimeSpan? startTimeNullable = ReadTimePicker(StartHourBox, StartMinuteBox, StartAmPmBox);
            if (startTimeNullable is not TimeSpan parsedStartTime)
            {
                SetFieldError(StartTimeErrorText, "Please select a valid reminder time.", StartHourBox, StartMinuteBox, StartAmPmBox);
                firstInvalidControl ??= StartHourBox;
                hasErrors = true;
            }
            else
            {
                startTime = parsedStartTime;
                hasValidStartTime = true;
            }

            if (intervalMinutes == 0 && hasValidDate && hasValidStartTime && selectedDate.Date.Add(startTime) <= now)
            {
                SetFieldError(StartTimeErrorText, "Please select a future time for today.", StartHourBox, StartMinuteBox, StartAmPmBox);
                firstInvalidControl ??= StartHourBox;
                hasErrors = true;
            }

            TimeSpan endTime = TimeSpan.Zero;
            if (intervalMinutes > 0 && intervalMinutes != DailyIntervalMinutes)
            {
                TimeSpan? endTimeNullable = ReadTimePicker(EndHourBox, EndMinuteBox, EndAmPmBox);
                if (endTimeNullable is not TimeSpan et)
                {
                    SetFieldError(EndTimeErrorText, "Please select a valid end time.", EndHourBox, EndMinuteBox, EndAmPmBox);
                    firstInvalidControl ??= EndHourBox;
                    hasErrors = true;
                }
                else
                {
                    endTime = et;
                    if (hasValidStartTime && endTime <= startTime)
                    {
                        SetFieldError(EndTimeErrorText, "End time must be after start time.", EndHourBox, EndMinuteBox, EndAmPmBox);
                        firstInvalidControl ??= EndHourBox;
                        hasErrors = true;
                    }
                }
            }

            if (hasErrors)
            {
                firstInvalidControl?.Focus();
                return;
            }

            string? startTimeStr = intervalMinutes > 0 ? FormatTime12(startTime) : null;
            string? endTimeStr = intervalMinutes > 0 && intervalMinutes != DailyIntervalMinutes
                ? FormatTime12(endTime)
                : null;

            DateTime dueAt;
            if (intervalMinutes == 0)
            {
                dueAt = selectedDate.Date.Add(startTime);
            }
            else if (intervalMinutes == DailyIntervalMinutes)
            {
                dueAt = selectedDate.Date.Add(startTime);
                if (dueAt <= now)
                {
                    // Chosen time already passed today, so start tomorrow.
                    dueAt = dueAt.AddDays(1);
                }
            }
            else
            {
                DateTime startDateTime = selectedDate.Date.Add(startTime);
                DateTime endDateTime = selectedDate.Date.Add(endTime);

                if (selectedDate.Date > now.Date)
                {
                    dueAt = startDateTime;
                }
                else if (now < startDateTime)
                {
                    dueAt = startDateTime;
                }
                else if (now < endDateTime)
                {
                    // Inside active window: find next upcoming slot
                    DateTime slot = startDateTime;
                    while (slot <= now)
                    {
                        slot = slot.AddMinutes(intervalMinutes);
                    }

                    dueAt = slot <= endDateTime
                        ? slot
                        : selectedDate.Date.AddDays(1).Add(startTime); // past today's end
                }
                else
                {
                    // Past today's active window, schedule for tomorrow
                    dueAt = selectedDate.Date.AddDays(1).Add(startTime);
                }
            }

            var task = new ReminderTask
            {
                Title = title,
                Description = description,
                PersonName = string.IsNullOrWhiteSpace(personName) ? null : personName,
                DueAt = dueAt,
                IsCompleted = false,
                RepeatIntervalMinutes = intervalMinutes,
                StartTime = startTimeStr,
                EndTime = endTimeStr
            };

            try
            {
                _database.SaveTask(task);
                _savedPersonName = personName;
                _database.SavePersonName(_savedPersonName);
                LoadTasks();
                ClearForm();

                string msg = intervalMinutes == DailyIntervalMinutes
                    ? $"✅ Daily task saved! Triggers every day at {startTimeStr} (next: {dueAt:dd MMM, hh:mm tt})."
                    : intervalMinutes > 0
                        ? $"✅ Repeating task saved! Next reminder: {dueAt:dd MMM, hh:mm tt} until {endTimeStr}."
                        : $"✅ Task saved for {dueAt:dd MMM yyyy, hh:mm tt}!";

                ShowFormStatus(msg, isError: false);
            }
            catch (Exception ex)
            {
                ShowFormStatus($"⚠ Could not save task: {ex.Message}", isError: true);
            }
        }

        // ── Delete ─────────────────────────────────────────────────────────────

        private void DeleteTaskButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.Button btn && btn.Tag is int taskId)
            {
                var result = System.Windows.MessageBox.Show(
                    "Are you sure you want to delete this task?",
                    "Delete Task",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    _database.DeleteTask(taskId);
                    _shownTaskIds.Remove(taskId);
                    LoadTasks();
                }
            }
        }

        // ── Clear ──────────────────────────────────────────────────────────────

        private void ClearButton_Click(object sender, RoutedEventArgs e) => ClearForm();

        private void ClearForm()
        {
            TaskTitleBox.Clear();
            TaskDescriptionBox.Clear();
            PersonNameBox.Text = _savedPersonName;
            TaskDatePicker.SelectedDate = DateTime.Today;
            RepeatIntervalComboBox.SelectedIndex = 0;
            SetTimePicker(StartHourBox, StartMinuteBox, StartAmPmBox, 9, 0);
            SetTimePicker(EndHourBox, EndMinuteBox, EndAmPmBox, 18, 0);
            ClearAllValidation();
            TaskTitleBox.Focus();
        }

        // ── Scheduler ──────────────────────────────────────────────────────────

        // Check for due tasks every five seconds.
        private void Scheduler_Tick(object? sender, EventArgs e)
        {
            try
            {
                // Refresh from SQLite so the scheduler uses latest data
                _tasks.Clear();
                _tasks.AddRange(_database.GetTasks());

                DateTime now = DateTime.Now;

                foreach (var task in _tasks.ToList())
                {
                    if (task.IsCompleted)
                        continue;

                    // For repeating tasks: if outside active hours, rollover to tomorrow's start time
                    if (task.RepeatIntervalMinutes > 0 &&
                        !string.IsNullOrWhiteSpace(task.StartTime) &&
                        !string.IsNullOrWhiteSpace(task.EndTime))
                    {
                        if (TryParseTime12(task.StartTime, out var st) &&
                            TryParseTime12(task.EndTime, out var et))
                        {
                            if (now.TimeOfDay > et || now.TimeOfDay < st)
                            {
                                if (task.DueAt <= now)
                                {
                                    DateTime nextDue = CalculateNextDueTime(task, now);
                                    _database.UpdateTaskDueAt(task.Id, nextDue);
                                    _shownTaskIds.Remove(task.Id);
                                    continue;
                                }
                            }
                        }
                    }

                    if (task.DueAt > now)
                        continue;

                    if (!_shownTaskIds.Add(task.Id))
                        continue;

                    try
                    {
                        var reminder = new ReminderWindow(
                            task,
                            MarkTaskDone,
                            SnoozeTask,
                            DismissTask,
                            _selectedCharacterSource);

                        reminder.Show();
                    }
                    catch
                    {
                        _shownTaskIds.Remove(task.Id);
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                _scheduler.Stop();

                System.Windows.MessageBox.Show(
                    $"The reminder scheduler stopped:\n{ex.Message}\n\n" +
                    "Please restart RemindMe.",
                    "Reminder Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        // ── Next-due calculation ───────────────────────────────────────────────

        public static DateTime CalculateNextDueTime(ReminderTask task, DateTime? referenceTime = null)
        {
            DateTime now = referenceTime ?? DateTime.Now;

            if (task.RepeatIntervalMinutes <= 0)
            {
                return task.DueAt;
            }

            if (task.RepeatIntervalMinutes == DailyIntervalMinutes)
            {
                TimeSpan dailyTime = TryParseTime12(task.StartTime, out var parsedDaily)
                    ? parsedDaily
                    : task.DueAt.TimeOfDay;

                DateTime nextDayDue = now.Date.Add(dailyTime);
                if (nextDayDue <= now || nextDayDue <= task.DueAt)
                    nextDayDue = nextDayDue.AddDays(1);

                return nextDayDue;
            }

            TimeSpan startTime = TimeSpan.FromHours(9);
            TimeSpan endTime = TimeSpan.FromHours(18);

            if (TryParseTime12(task.StartTime, out var st)) startTime = st;
            if (TryParseTime12(task.EndTime, out var et)) endTime = et;

            DateTime candidate = task.DueAt.AddMinutes(task.RepeatIntervalMinutes);
            if (candidate <= now)
            {
                while (candidate <= now)
                    candidate = candidate.AddMinutes(task.RepeatIntervalMinutes);
            }

            DateTime candidateDayEnd = candidate.Date.Add(endTime);
            DateTime candidateDayStart = candidate.Date.Add(startTime);

            if (candidate > candidateDayEnd)
                candidate = candidate.Date.AddDays(1).Add(startTime);
            else if (candidate < candidateDayStart)
                candidate = candidateDayStart;

            return candidate;
        }

        /// <summary>
        /// Parses a 12-hour time string stored in the DB, e.g. "9:00 AM" or "6:00 PM".
        /// Also falls back to 24-hour format "HH:mm" so old records still work.
        /// </summary>
        private static bool TryParseTime12(string? value, out TimeSpan result)
        {
            result = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(value)) return false;

            // Try 12-hour format first ("h:mm tt")
            if (DateTime.TryParseExact(value,
                    new[] { "h:mm tt", "hh:mm tt", "h:mm TT", "hh:mm TT" },
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateTime dt12))
            {
                result = dt12.TimeOfDay;
                return true;
            }

            // Fallback: 24-hour "HH:mm"
            if (TimeSpan.TryParseExact(value,
                    new[] { @"hh\:mm", @"h\:mm" },
                    CultureInfo.InvariantCulture,
                    out TimeSpan ts))
            {
                result = ts;
                return true;
            }

            return false;
        }

        // ── Reminder callbacks ─────────────────────────────────────────────────

        private void MarkTaskDone(int taskId)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (task != null && task.RepeatIntervalMinutes > 0)
            {
                DateTime nextDue = CalculateNextDueTime(task);
                _database.UpdateTaskDueAt(taskId, nextDue);
                _shownTaskIds.Remove(taskId);
            }
            else
            {
                _database.MarkTaskCompleted(taskId);
            }

            LoadTasks();
        }

        private void SnoozeTask(int taskId)
        {
            DateTime newDueAt = DateTime.Now.AddMinutes(5);

            _database.UpdateTaskDueAt(taskId, newDueAt);

            // Allow this task to trigger again at its new time.
            _shownTaskIds.Remove(taskId);

            LoadTasks();
        }

        private void DismissTask(int taskId)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (task != null && task.RepeatIntervalMinutes > 0)
            {
                DateTime nextDue = CalculateNextDueTime(task);
                _database.UpdateTaskDueAt(taskId, nextDue);
                _shownTaskIds.Remove(taskId);
                LoadTasks();
            }
        }

        // ── Animated Character Selection (Tab 2) ───────────────────────────────

        private static string GetCustomCharactersFolder()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RemindMeApp",
                "Characters");
            Directory.CreateDirectory(folder);
            return folder;
        }

        private void LoadCharacters()
        {
            _characters.Clear();
            string? savedSource = _database.GetSelectedCharacter();
            var allowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif"
            };

            // 1. Discover built-in Assets\ character images/GIFs embedded as WPF resources
            var builtInUris = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var asm = Assembly.GetExecutingAssembly();
            string resourceName = asm.GetName().Name + ".g.resources";
            using (Stream? resStream = asm.GetManifestResourceStream(resourceName))
            {
                if (resStream != null)
                {
                    using var reader = new ResourceReader(resStream);
                    foreach (DictionaryEntry entry in reader)
                    {
                        if (entry.Key is not string key) continue;
                        if (!key.StartsWith("assets/", StringComparison.OrdinalIgnoreCase)) continue;

                        string ext = Path.GetExtension(key);
                        if (!allowedExtensions.Contains(ext)) continue;

                        string packUri = $"pack://application:,,,/{key}";
                        builtInUris.Add(packUri);
                    }
                }
            }

            if (builtInUris.Count == 0)
            {
                builtInUris.Add(CharacterMediaHelper.DefaultCharacterSource);
            }

            foreach (string packUri in builtInUris.OrderBy(u => u, StringComparer.OrdinalIgnoreCase))
            {
                string fileName = Path.GetFileNameWithoutExtension(packUri);
                string displayName = string.Equals(fileName, "friend", StringComparison.OrdinalIgnoreCase)
                    ? "Mohanlal"
                    : CultureInfo.CurrentCulture.TextInfo.ToTitleCase(fileName.Replace('-', ' ').Replace('_', ' '));

                _characters.Add(CreateCharacterOption(displayName, packUri, isCustom: false));
            }

            // 2. Discover user-added custom character images/GIFs stored in LocalAppData
            string customFolder = GetCustomCharactersFolder();
            foreach (string filePath in Directory.GetFiles(customFolder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (!allowedExtensions.Contains(Path.GetExtension(filePath))) continue;

                _characters.Add(CreateCharacterOption(
                    Path.GetFileNameWithoutExtension(filePath),
                    filePath,
                    isCustom: true));
            }

            // Resolve active selection (default to first built-in character if saved file no longer exists)
            CharacterOption? match = !string.IsNullOrWhiteSpace(savedSource)
                ? _characters.FirstOrDefault(c => string.Equals(c.Source, savedSource, StringComparison.OrdinalIgnoreCase))
                : null;
            match ??= _characters.FirstOrDefault();

            _selectedCharacterSource = match?.Source ?? CharacterMediaHelper.DefaultCharacterSource;
            RefreshCharacterGallery();
            UpdateCharacterPreviewAnimationState();
        }

        private static CharacterOption CreateCharacterOption(string displayName, string source, bool isCustom)
        {
            var mediaData = CharacterMediaHelper.Load(source);
            return new CharacterOption
            {
                DisplayName = displayName,
                Source = source,
                IsCustom = isCustom,
                MediaData = mediaData,
                PreviewImage = mediaData.FirstFrame
            };
        }

        private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!ReferenceEquals(e.OriginalSource, MainTabControl)) return;
            UpdateCharacterPreviewAnimationState();
        }

        private void UpdateCharacterPreviewAnimationState()
        {
            if (_characterPreviewTimer == null || MainTabControl == null || CharacterTab == null) return;

            bool shouldAnimate = IsVisible &&
                                 ReferenceEquals(MainTabControl.SelectedItem, CharacterTab) &&
                                 _characters.Any(c => c.MediaData?.IsAnimated == true);

            if (shouldAnimate)
            {
                if (!_characterPreviewTimer.IsEnabled)
                {
                    DateTime now = DateTime.UtcNow;
                    foreach (var c in _characters)
                    {
                        c.NextFrameAtUtc = now;
                    }
                    _characterPreviewTimer.Start();
                }
            }
            else
            {
                _characterPreviewTimer.Stop();
            }
        }

        private void CharacterPreviewTimer_Tick(object? sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            foreach (var c in _characters)
            {
                var media = c.MediaData;
                if (media == null || !media.IsAnimated) continue;
                if (now < c.NextFrameAtUtc) continue;

                c.CurrentFrameIndex = (c.CurrentFrameIndex + 1) % media.Frames.Count;
                c.PreviewImage = media.Frames[c.CurrentFrameIndex];
                c.NextFrameAtUtc = now.AddMilliseconds(media.DelaysMs[c.CurrentFrameIndex]);
            }
        }

        private void RefreshCharacterGallery()
        {
            foreach (var c in _characters)
            {
                c.IsSelected = string.Equals(c.Source, _selectedCharacterSource, StringComparison.OrdinalIgnoreCase);
            }

            CharactersItemsControl.ItemsSource = null;
            CharactersItemsControl.ItemsSource = _characters;
        }

        private void SelectCharacter(string source)
        {
            _selectedCharacterSource = source;
            _database.SaveSelectedCharacter(source);
            RefreshCharacterGallery();
        }

        private void CharacterCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is CharacterOption option)
            {
                SelectCharacter(option.Source);
            }
        }

        private void AddCustomCharacterButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Character Image or Animated GIF",
                Filter = "Images & GIFs (*.png;*.gif;*.jpg;*.jpeg;*.bmp;*.webp)|*.png;*.gif;*.jpg;*.jpeg;*.bmp;*.webp|Animated GIF (*.gif)|*.gif|PNG Images (*.png)|*.png"
            };

            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                string customFolder = GetCustomCharactersFolder();
                string fileName = Path.GetFileName(dialog.FileName);
                string destPath = Path.Combine(customFolder, fileName);

                // Avoid overwriting an existing different custom image by adding a suffix if needed
                if (File.Exists(destPath))
                {
                    string stem = Path.GetFileNameWithoutExtension(fileName);
                    string ext = Path.GetExtension(fileName);
                    int index = 2;
                    while (File.Exists(destPath))
                    {
                        destPath = Path.Combine(customFolder, $"{stem}_{index}{ext}");
                        index++;
                    }
                }

                File.Copy(dialog.FileName, destPath);
                _database.SaveSelectedCharacter(destPath);
                LoadCharacters();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Could not load image: {ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void RemoveCharacterButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;

            if (sender is not Button btn || btn.Tag is not string source)
                return;

            string characterName = _characters
                .FirstOrDefault(c => string.Equals(c.Source, source, StringComparison.OrdinalIgnoreCase))
                ?.DisplayName ?? Path.GetFileNameWithoutExtension(source);

            var result = System.Windows.MessageBox.Show(
                this,
                $"Are you sure you want to delete \"{characterName}\"?",
                "Delete Character",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                if (File.Exists(source))
                {
                    File.Delete(source);
                }
            }
            catch
            {
                // Ignore file deletion lock errors and still refresh list.
            }

            if (string.Equals(_selectedCharacterSource, source, StringComparison.OrdinalIgnoreCase))
            {
                _database.SaveSelectedCharacter(CharacterMediaHelper.DefaultCharacterSource);
            }

            LoadCharacters();
        }

        private void PreviewCharacterButton_Click(object sender, RoutedEventArgs e)
        {
            string previewName = string.IsNullOrWhiteSpace(PersonNameBox.Text)
                ? _savedPersonName
                : PersonNameBox.Text.Trim();

            var previewTask = new ReminderTask
            {
                Id = -1,
                Title = "Hey! This is how your reminder looks.",
                Description = "Slide-in preview from bottom-left corner",
                PersonName = string.IsNullOrWhiteSpace(previewName) ? null : previewName,
                DueAt = DateTime.Now,
                RepeatIntervalMinutes = 0
            };

            var preview = new ReminderWindow(
                previewTask,
                _ => { },
                _ => { },
                _ => { },
                _selectedCharacterSource);

            preview.Show();
        }

        // ── Window management ──────────────────────────────────────────────────

        // Clicking X hides the window without exiting the app.
        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (!_allowExit)
            {
                e.Cancel = true;
                Hide();
                UpdateCharacterPreviewAnimationState();
            }
        }

        private void ShowMainWindow()
        {
            Show();

            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;

            Activate();
            UpdateCharacterPreviewAnimationState();
        }

        private void ExitApplication()
        {
            _allowExit = true;

            _scheduler.Stop();
            _characterPreviewTimer.Stop();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();

            Close();
        }
    }

    // ── Data model ─────────────────────────────────────────────────────────────

    public class ReminderTask
    {
        public int Id { get; set; }

        public string Title { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        /// <summary>Optional name shown in the reminder greeting ("Hey {Name}!").</summary>
        public string? PersonName { get; set; }

        public DateTime DueAt { get; set; }

        public bool IsCompleted { get; set; }

        // 0 = One-time (does not repeat), 15 = 15m, 30 = 30m, 60 = 1h, 120 = 2h
        public int RepeatIntervalMinutes { get; set; } = 0;

        /// <summary>Start of the repeating active window, stored as "h:mm AM/PM".</summary>
        public string? StartTime { get; set; }

        /// <summary>End of the repeating active window, stored as "h:mm AM/PM".</summary>
        public string? EndTime { get; set; }

        public string IntervalDisplay => RepeatIntervalMinutes switch
        {
            15   => "⚡ Every 15m",
            30   => "⚡ Every 30m",
            60   => "🔄 Every 1h",
            120  => "🔄 Every 2h",
            MainWindow.DailyIntervalMinutes => "📅 Daily",
            _    => "One-time"
        };

        public string TimeWindowDisplay => RepeatIntervalMinutes == MainWindow.DailyIntervalMinutes
            ? (!string.IsNullOrWhiteSpace(StartTime) ? $"Every day @ {StartTime}" : $"Every day @ {DueAt:h:mm tt}")
            : (RepeatIntervalMinutes > 0 &&
               !string.IsNullOrWhiteSpace(StartTime) &&
               !string.IsNullOrWhiteSpace(EndTime)
                ? $"{StartTime} – {EndTime}"
                : "—");

        public string NextDueDisplay => DueAt.ToString("dd MMM yyyy, hh:mm tt");

        public string StatusDisplay => IsCompleted ? "✓ Done" : "● Active";

        public string StatusBgColor => IsCompleted ? "#1E293B" : "#064E3B";

        public string StatusFgColor => IsCompleted ? "#94A3B8" : "#34D399";

        /// <summary>Name shown in the list view, or em-dash if not set.</summary>
        public string PersonNameDisplay => string.IsNullOrWhiteSpace(PersonName) ? "—" : PersonName;

        public Visibility DescriptionVisibility => string.IsNullOrWhiteSpace(Description)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    public class CharacterOption : INotifyPropertyChanged
    {
        private BitmapSource? _previewImage;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string DisplayName { get; set; } = string.Empty;

        public string Source { get; set; } = string.Empty;

        public bool IsCustom { get; set; }

        public bool IsSelected { get; set; }

        public AnimatedCharacterData? MediaData { get; set; }

        public int CurrentFrameIndex { get; set; }

        public DateTime NextFrameAtUtc { get; set; }

        public BitmapSource? PreviewImage
        {
            get => _previewImage;
            set
            {
                if (!ReferenceEquals(_previewImage, value))
                {
                    _previewImage = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PreviewImage)));
                }
            }
        }

        public string CardBackground => IsSelected ? "#1A2238" : "#0F172A";

        public string CardBorderBrush => IsSelected ? "#6366F1" : "#26334D";

        public Visibility SelectedVisibility => IsSelected ? Visibility.Visible : Visibility.Collapsed;

        public Visibility CustomVisibility => IsCustom ? Visibility.Visible : Visibility.Collapsed;
    }
}
