using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Auto Color")]
[assembly: AssemblyDescription("Windows 自动明暗主题切换器")]
[assembly: AssemblyProduct("Auto Color")]
[assembly: AssemblyVersion("0.3.0.0")]
[assembly: AssemblyFileVersion("0.3.0.0")]
[assembly: AssemblyInformationalVersion("0.3.0")]

namespace AutoColor
{
    internal static class Program
    {
        private const string InstanceMutexName = "Local\\AutoColor.Win11.ThemeSwitcher";
        private const string ShowSettingsEventName = "Local\\AutoColor.Win11.ShowSettingsEvent";

        [STAThread]
        private static void Main()
        {
            bool created;
            using (Mutex instance = new Mutex(true, InstanceMutexName, out created))
            {
                if (!created)
                {
                    SignalRunningInstance();
                    return;
                }

                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (EventWaitHandle activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName))
                    using (TrayApplication app = new TrayApplication(activateEvent))
                    {
                        Application.Run(app);
                    }
                }
                finally
                {
                    try { instance.ReleaseMutex(); }
                    catch (ApplicationException) { }
                }
            }
        }

        private static void SignalRunningInstance()
        {
            try
            {
                using (EventWaitHandle existing = EventWaitHandle.OpenExisting(ShowSettingsEventName))
                {
                    existing.Set();
                }
            }
            catch { /* existing instance is starting up or shutting down */ }
        }
    }

    internal sealed class Settings
    {
        internal const double DefaultLatitude = 31.2304;
        internal const double DefaultLongitude = 121.4737;
        internal static readonly TimeSpan DefaultDay = new TimeSpan(7, 0, 0);
        internal static readonly TimeSpan DefaultNight = new TimeSpan(19, 0, 0);

        private static readonly string FileName = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AutoColor",
            "settings.ini");
        private static readonly string[] ClockFormats = { @"h\:mm", @"hh\:mm", @"h\:mm\:ss", @"hh\:mm\:ss" };

        internal readonly bool FollowSun;
        internal readonly bool StartWithWindows;
        internal readonly string DayTime;
        internal readonly string NightTime;
        internal readonly double Latitude;
        internal readonly double Longitude;

        internal Settings()
            : this(false, FormatClock(DefaultDay), FormatClock(DefaultNight), DefaultLatitude, DefaultLongitude, false)
        {
        }

        internal Settings(bool followSun, string dayTime, string nightTime, double latitude, double longitude, bool startWithWindows)
        {
            TimeSpan parsedDay;
            TimeSpan parsedNight;
            if (!TryParseClock(dayTime, out parsedDay)) parsedDay = DefaultDay;
            if (!TryParseClock(nightTime, out parsedNight)) parsedNight = DefaultNight;
            if (parsedDay == parsedNight)
            {
                parsedDay = DefaultDay;
                parsedNight = DefaultNight;
            }

            FollowSun = followSun;
            DayTime = FormatClock(parsedDay);
            NightTime = FormatClock(parsedNight);
            Latitude = IsValidCoordinate(latitude, -90.0, 90.0) ? latitude : DefaultLatitude;
            Longitude = IsValidCoordinate(longitude, -180.0, 180.0) ? longitude : DefaultLongitude;
            StartWithWindows = startWithWindows;
        }

        internal Settings WithStartWithWindows(bool enabled)
        {
            if (StartWithWindows == enabled) return this;
            return new Settings(FollowSun, DayTime, NightTime, Latitude, Longitude, enabled);
        }

        internal bool HasSameSchedule(Settings other)
        {
            if (other == null) return false;
            return FollowSun == other.FollowSun
                && DayTime == other.DayTime
                && NightTime == other.NightTime
                && Latitude.Equals(other.Latitude)
                && Longitude.Equals(other.Longitude);
        }

        internal static bool TryParseClock(string text, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            if (String.IsNullOrEmpty(text)) return false;
            TimeSpan parsed;
            if (!TimeSpan.TryParseExact(text.Trim(), ClockFormats, CultureInfo.InvariantCulture, out parsed)) return false;
            if (parsed < TimeSpan.Zero || parsed >= TimeSpan.FromHours(24)) return false;
            time = new TimeSpan(parsed.Hours, parsed.Minutes, 0);
            return true;
        }

        internal static bool TryParseCoordinate(string text, double min, double max, out double value)
        {
            value = 0.0;
            if (String.IsNullOrEmpty(text)) return false;
            double parsed;
            if (!Double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)) return false;
            if (!IsValidCoordinate(parsed, min, max)) return false;
            value = parsed;
            return true;
        }

        internal static bool IsValidCoordinate(double value, double min, double max)
        {
            return !Double.IsNaN(value) && !Double.IsInfinity(value) && value >= min && value <= max;
        }

        internal static string FormatClock(TimeSpan time)
        {
            return time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        }

        internal static Settings Parse(string[] lines)
        {
            bool followSun = false;
            bool startWithWindows = false;
            string dayTime = FormatClock(DefaultDay);
            string nightTime = FormatClock(DefaultNight);
            double latitude = DefaultLatitude;
            double longitude = DefaultLongitude;

            if (lines != null)
            {
                foreach (string rawLine in lines)
                {
                    if (String.IsNullOrEmpty(rawLine)) continue;
                    int eq = rawLine.IndexOf('=');
                    if (eq < 1) continue;
                    string k = rawLine.Substring(0, eq).Trim();
                    string v = rawLine.Substring(eq + 1).Trim();

                    bool b;
                    double d;
                    TimeSpan ts;
                    if (k == "FollowSun" && Boolean.TryParse(v, out b)) followSun = b;
                    else if (k == "StartWithWindows" && Boolean.TryParse(v, out b)) startWithWindows = b;
                    else if (k == "DayTime" && TryParseClock(v, out ts)) dayTime = FormatClock(ts);
                    else if (k == "NightTime" && TryParseClock(v, out ts)) nightTime = FormatClock(ts);
                    else if (k == "Latitude" && TryParseCoordinate(v, -90.0, 90.0, out d)) latitude = d;
                    else if (k == "Longitude" && TryParseCoordinate(v, -180.0, 180.0, out d)) longitude = d;
                }
            }

            return new Settings(followSun, dayTime, nightTime, latitude, longitude, startWithWindows);
        }

        internal static Settings Load()
        {
            return LoadFrom(FileName);
        }

        internal static Settings LoadFrom(string path)
        {
            try
            {
                if (!File.Exists(path)) return new Settings();
                return Parse(File.ReadAllLines(path));
            }
            catch
            {
                return new Settings();
            }
        }

        internal void Save()
        {
            SaveTo(FileName);
        }

        internal void SaveTo(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string[] lines = new[]
            {
                "FollowSun=" + FollowSun,
                "DayTime=" + DayTime,
                "NightTime=" + NightTime,
                "Latitude=" + Latitude.ToString(CultureInfo.InvariantCulture),
                "Longitude=" + Longitude.ToString(CultureInfo.InvariantCulture),
                "StartWithWindows=" + StartWithWindows
            };

            try
            {
                File.WriteAllLines(tempPath, lines, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null, true);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch { /* best-effort temp cleanup */ }
            }
        }
    }

    internal sealed class DailySchedule
    {
        internal readonly DateTime Day;
        internal readonly DateTime Night;
        internal readonly bool IsPolarDay;
        internal readonly bool IsPolarNight;

        internal DailySchedule(DateTime day, DateTime night, bool isPolarDay, bool isPolarNight)
        {
            Day = day;
            Night = night;
            IsPolarDay = isPolarDay;
            IsPolarNight = isPolarNight;
        }
    }

    internal static class Schedule
    {
        internal static DailySchedule GetDailySchedule(DateTime date, Settings settings, TimeZoneInfo tz)
        {
            DateTime dayDate = date.Date;
            Settings s = settings ?? new Settings();
            if (s.FollowSun)
            {
                return SunTimes.GetDailySchedule(dayDate, s.Latitude, s.Longitude, tz);
            }

            TimeSpan daySpan;
            TimeSpan nightSpan;
            if (!Settings.TryParseClock(s.DayTime, out daySpan)) daySpan = Settings.DefaultDay;
            if (!Settings.TryParseClock(s.NightTime, out nightSpan)) nightSpan = Settings.DefaultNight;
            if (daySpan == nightSpan)
            {
                daySpan = Settings.DefaultDay;
                nightSpan = Settings.DefaultNight;
            }
            return new DailySchedule(dayDate.Add(daySpan), dayDate.Add(nightSpan), false, false);
        }

        internal static bool IsDaytime(DateTime now, DateTime day, DateTime night)
        {
            return day <= night ? (now >= day && now < night) : (now >= day || now < night);
        }

        internal static bool IsDaytime(DateTime now, DailySchedule daily)
        {
            if (daily.IsPolarDay) return true;
            if (daily.IsPolarNight) return false;
            return IsDaytime(now, daily.Day, daily.Night);
        }

        internal static DateTime GetNextTransition(DateTime now, Settings settings, TimeZoneInfo tz, out bool nextIsLight)
        {
            DailySchedule today = GetDailySchedule(now.Date, settings, tz);
            DateTime candidate;
            bool candidateLight;
            if (TryPickEarliestAfter(now, today, out candidate, out candidateLight))
            {
                nextIsLight = candidateLight;
                return candidate;
            }

            DateTime tomorrowDate = now.Date.AddDays(1);
            DailySchedule tomorrow = GetDailySchedule(tomorrowDate, settings, tz);
            if (TryPickEarliestAfter(now, tomorrow, out candidate, out candidateLight))
            {
                nextIsLight = candidateLight;
                return candidate;
            }

            nextIsLight = IsDaytime(tomorrowDate, tomorrow);
            return tomorrowDate;
        }

        private static bool TryPickEarliestAfter(DateTime now, DailySchedule daily, out DateTime next, out bool nextIsLight)
        {
            next = DateTime.MaxValue;
            nextIsLight = true;
            if (daily.IsPolarDay || daily.IsPolarNight)
            {
                return false;
            }

            bool found = false;
            if (daily.Day > now && daily.Day < next)
            {
                next = daily.Day;
                nextIsLight = true;
                found = true;
            }
            if (daily.Night > now && daily.Night < next)
            {
                next = daily.Night;
                nextIsLight = false;
                found = true;
            }
            return found;
        }

        internal static TimeSpan ComputeDueDelay(DateTimeOffset now, DateTime nextLocal, TimeZoneInfo tz)
        {
            TimeZoneInfo zone = tz ?? TimeZoneInfo.Local;
            DateTime unspecified = DateTime.SpecifyKind(nextLocal, DateTimeKind.Unspecified);
            TimeSpan offset = zone.GetUtcOffset(unspecified);
            DateTimeOffset nextOffset = new DateTimeOffset(unspecified, offset);
            TimeSpan due = (nextOffset - now) + TimeSpan.FromSeconds(1);

            TimeSpan min = TimeSpan.FromSeconds(1);
            TimeSpan max = TimeSpan.FromHours(24);
            if (due < min) return min;
            if (due > max) return max;
            return due;
        }
    }

    internal sealed class TrayApplication : ApplicationContext
    {
        private const int ResumeGraceMs = 2500;
        private const int UnlockGraceMs = 500;
        private const int MaxTooltipLength = 63;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, IntPtr[] phiconLarge, IntPtr[] phiconSmall, uint nIcons);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr hInst, IntPtr lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly object stateLock = new object();
        private readonly Control uiDispatcher;
        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu;
        private readonly FluentMenuRenderer menuRenderer;
        private readonly Font menuFont;
        private readonly ToolStripMenuItem statusItem;
        private readonly ToolStripMenuItem pauseItem;
        private readonly System.Threading.Timer timer;
        private readonly Icon icon;
        private readonly ManualResetEvent shutdownEvent;
        private readonly EventWaitHandle activateEvent;
        private readonly Thread activationThread;

        private volatile Settings settings;
        private volatile bool quitting;
        private volatile bool paused;

        private bool? lastScheduledLight;
        private DateTime lastNextTransitionLocal;
        private long resumeGraceUntilTimestamp;
        private SettingsForm openSettingsForm;
        private int disposed;

        internal TrayApplication(EventWaitHandle activateEvent)
        {
            this.activateEvent = activateEvent;
            shutdownEvent = new ManualResetEvent(false);

            uiDispatcher = new Control();
            GC.KeepAlive(uiDispatcher.Handle);

            Settings loaded = Settings.Load();
            bool regEnabled = Startup.IsEnabled();
            if (regEnabled)
            {
                Startup.SyncPathIfEnabled();
            }
            if (loaded.StartWithWindows != regEnabled)
            {
                loaded = loaded.WithStartWithWindows(regEnabled);
            }
            settings = loaded;

            icon = LoadTrayIcon();
            menuFont = UiFonts.CreateFont(9f, FontStyle.Regular);
            menuRenderer = new FluentMenuRenderer(Theme.ReadIsLight() ? UiTheme.Light : UiTheme.Dark);
            menu = new ContextMenuStrip
            {
                Renderer = menuRenderer,
                Font = menuFont,
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Padding = new Padding(0, 5, 0, 5)
            };
            statusItem = new ToolStripMenuItem("状态：初始化中…")
            {
                Enabled = false,
                Padding = new Padding(4, 4, 16, 4)
            };
            pauseItem = new ToolStripMenuItem("暂停自动切换")
            {
                CheckOnClick = true,
                Padding = new Padding(4, 5, 16, 5)
            };

            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(CreateMenuItem("立即切换为日间主题", delegate { ManualApply(true); }));
            menu.Items.Add(CreateMenuItem("立即切换为夜间主题", delegate { ManualApply(false); }));
            menu.Items.Add(CreateMenuItem("修复半色显示（重刷当前主题）", delegate { RepairCurrentTheme(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(pauseItem);
            menu.Items.Add(CreateMenuItem("设置…", delegate { ShowSettings(); }));
            menu.Items.Add(CreateMenuItem("退出", delegate { Quit(); }));

            pauseItem.CheckedChanged += delegate { OnPauseToggled(pauseItem.Checked); };
            menu.HandleCreated += delegate { ApplyMenuTheme(); };
            menu.Opening += delegate
            {
                ApplyMenuTheme();
                RefreshStatusUi(null);
            };
            ApplyMenuTheme();

            tray = new NotifyIcon
            {
                Icon = icon,
                Text = "Auto Color",
                ContextMenuStrip = menu,
                Visible = true
            };
            tray.DoubleClick += delegate { ShowSettings(); };

            timer = new System.Threading.Timer(delegate { OnTimer(); }, null, Timeout.Infinite, Timeout.Infinite);
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.TimeChanged += OnTimeChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
            Theme.StateChanged += OnThemeStateChanged;

            if (this.activateEvent != null)
            {
                activationThread = new Thread(ActivationLoop) { IsBackground = true, Name = "AutoColor.ActivationListener" };
                activationThread.Start();
            }

            ApplyForNow(0, false);
            Reschedule();
            RefreshStatusUi(null);
        }

        private void ActivationLoop()
        {
            WaitHandle[] handles = new WaitHandle[] { shutdownEvent, activateEvent };
            while (!quitting)
            {
                int signaled;
                try
                {
                    signaled = WaitHandle.WaitAny(handles);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                if (signaled == 0 || quitting) return;
                BeginInvokeOnUi(delegate { ShowSettings(); });
            }
        }

        private void BeginInvokeOnUi(MethodInvoker action)
        {
            if (quitting) return;
            try
            {
                if (!uiDispatcher.IsDisposed && uiDispatcher.IsHandleCreated)
                {
                    uiDispatcher.BeginInvoke(action);
                }
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void ManualApply(bool light)
        {
            Theme.RequestApply(light, true, 0);
            if (!paused) Reschedule();
            RefreshStatusUi(light);
        }

        private void OnPauseToggled(bool isPaused)
        {
            paused = isPaused;
            if (isPaused)
            {
                try { timer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch (ObjectDisposedException) { }
                RefreshStatusUi(null);
            }
            else
            {
                ApplyForNow(0, false);
                Reschedule();
                RefreshStatusUi(null);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume || quitting) return;
            SetGraceWindow(ResumeGraceMs);
            try
            {
                if (!paused) ApplyOnWakeOrUnlock(ResumeGraceMs);
            }
            finally
            {
                SafeReschedule();
                BeginInvokeOnUi(delegate { RefreshStatusUi(null); });
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason != SessionSwitchReason.SessionUnlock || quitting) return;
            SetGraceWindow(UnlockGraceMs);
            try
            {
                if (!paused)
                {
                    int delay = Math.Max(UnlockGraceMs, GetRemainingGraceDelayMs());
                    ApplyOnWakeOrUnlock(delay);
                }
            }
            finally
            {
                SafeReschedule();
                BeginInvokeOnUi(delegate { RefreshStatusUi(null); });
            }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            quitting = true;
            Theme.Shutdown();
        }

        private void OnThemeStateChanged()
        {
            BeginInvokeOnUi(delegate { RefreshStatusUi(null); });
        }

        private void OnTimeChanged(object sender, EventArgs e)
        {
            if (quitting) return;
            try
            {
                if (!paused)
                {
                    int delay = GetRemainingGraceDelayMs();
                    ApplyOnWakeOrUnlock(delay);
                }
            }
            finally
            {
                SafeReschedule();
                BeginInvokeOnUi(delegate { RefreshStatusUi(null); });
            }
        }

        private void OnTimer()
        {
            if (quitting) return;
            try
            {
                if (!paused)
                {
                    int delay = GetRemainingGraceDelayMs();
                    ApplyOnWakeOrUnlock(delay);
                }
            }
            finally
            {
                SafeReschedule();
                BeginInvokeOnUi(delegate { RefreshStatusUi(null); });
            }
        }

        private void SetGraceWindow(int delayMs)
        {
            long targetTs = Stopwatch.GetTimestamp() + (long)delayMs * Stopwatch.Frequency / 1000L;
            lock (stateLock)
            {
                if (targetTs > resumeGraceUntilTimestamp)
                {
                    resumeGraceUntilTimestamp = targetTs;
                }
            }
        }

        private int GetRemainingGraceDelayMs()
        {
            long nowTs = Stopwatch.GetTimestamp();
            long remainingTicks;
            lock (stateLock)
            {
                remainingTicks = resumeGraceUntilTimestamp - nowTs;
            }
            if (remainingTicks <= 0) return 0;
            int ms = (int)(remainingTicks * 1000L / Stopwatch.Frequency);
            return ms > 0 ? ms : 0;
        }

        private void SafeReschedule()
        {
            try { Reschedule(); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private bool GetScheduledLight(DateTime now, Settings s)
        {
            DailySchedule daily = Schedule.GetDailySchedule(now.Date, s, TimeZoneInfo.Local);
            return Schedule.IsDaytime(now, daily);
        }

        private void ApplyForNow(int delayMs, bool force)
        {
            try
            {
                Settings s = settings;
                DateTime now = DateTime.Now;
                bool targetLight = GetScheduledLight(now, s);
                lock (stateLock)
                {
                    lastScheduledLight = targetLight;
                }
                Theme.RequestApply(targetLight, force, delayMs);
            }
            catch { /* registry or schedule failure: keep running */ }
        }

        private void ApplyOnWakeOrUnlock(int delayMs)
        {
            try
            {
                Settings s = settings;
                DateTime now = DateTime.Now;
                bool targetLight = GetScheduledLight(now, s);
                bool boundaryCrossed;
                lock (stateLock)
                {
                    boundaryCrossed = !lastScheduledLight.HasValue
                        || lastScheduledLight.Value != targetLight
                        || (lastNextTransitionLocal != DateTime.MinValue && now >= lastNextTransitionLocal);
                    lastScheduledLight = targetLight;
                }

                if (boundaryCrossed)
                {
                    Theme.RequestApply(targetLight, false, delayMs);
                }
                else if (Theme.IsDesynced())
                {
                    Theme.RequestApply(targetLight, true, delayMs);
                }
            }
            catch { /* registry or schedule failure: keep running */ }
        }

        private void RepairCurrentTheme()
        {
            bool fallbackLight = true;
            try
            {
                fallbackLight = GetScheduledLight(DateTime.Now, settings);
            }
            catch { /* schedule failure: fall back to light */ }
            bool targetLight = Theme.GetEffectiveLight(fallbackLight);
            Theme.RequestRepair(targetLight);
            RefreshStatusUi(targetLight);
        }

        private void Reschedule()
        {
            if (quitting) return;
            if (paused)
            {
                timer.Change(Timeout.Infinite, Timeout.Infinite);
                return;
            }

            Settings s = settings;
            DateTimeOffset nowOffset = DateTimeOffset.Now;
            DateTime now = nowOffset.LocalDateTime;
            bool nextIsLight;
            DateTime next = Schedule.GetNextTransition(now, s, TimeZoneInfo.Local, out nextIsLight);
            lock (stateLock)
            {
                lastNextTransitionLocal = next;
            }
            TimeSpan due = Schedule.ComputeDueDelay(nowOffset, next, TimeZoneInfo.Local);
            timer.Change(due, Timeout.InfiniteTimeSpan);
        }

        private void RefreshStatusUi(bool? knownCurrentLight)
        {
            if (quitting) return;
            try
            {
                Settings s = settings;
                DateTime now = DateTime.Now;
                DailySchedule daily = Schedule.GetDailySchedule(now.Date, s, TimeZoneInfo.Local);
                bool scheduledLight = Schedule.IsDaytime(now, daily);
                bool currentLight = knownCurrentLight.HasValue
                    ? knownCurrentLight.Value
                    : Theme.GetEffectiveLight(scheduledLight);
                string currentName = currentLight ? "日间" : "夜间";

                bool nextIsLight;
                DateTime next = Schedule.GetNextTransition(now, s, TimeZoneInfo.Local, out nextIsLight);
                string nextClock = Settings.FormatClock(next.TimeOfDay);
                string nextName = nextIsLight ? "日间" : "夜间";

                string tooltip;
                string menuStatus;
                if (paused)
                {
                    tooltip = "Auto Color (已暂停)\n当前：" + currentName;
                    menuStatus = "状态：已暂停自动切换（当前：" + currentName + "）";
                }
                else if (daily.IsPolarDay)
                {
                    tooltip = "Auto Color\n当前：" + currentName + "（今日极昼）";
                    menuStatus = "今日极昼（日间）· 当前：" + currentName;
                }
                else if (daily.IsPolarNight)
                {
                    tooltip = "Auto Color\n当前：" + currentName + "（今日极夜）";
                    menuStatus = "今日极夜（夜间）· 当前：" + currentName;
                }
                else
                {
                    tooltip = "Auto Color\n当前：" + currentName + " | 下次：" + nextClock + " " + nextName;
                    if (s.FollowSun)
                    {
                        menuStatus = "日出 " + Settings.FormatClock(daily.Day.TimeOfDay)
                            + " / 日落 " + Settings.FormatClock(daily.Night.TimeOfDay)
                            + " · 下次 " + nextClock + " " + nextName;
                    }
                    else
                    {
                        menuStatus = "下次切换：" + nextClock + " " + nextName + "（当前：" + currentName + "）";
                    }
                }

                tray.Text = TruncateTooltip(tooltip);
                statusItem.Text = menuStatus;
            }
            catch { /* keep existing tooltip/status on transient failure */ }
        }

        internal static string TruncateTooltip(string text)
        {
            if (String.IsNullOrEmpty(text)) return "Auto Color";
            return text.Length <= MaxTooltipLength ? text : text.Substring(0, MaxTooltipLength);
        }

        private static ToolStripMenuItem CreateMenuItem(string text, EventHandler onClick)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text, null, onClick);
            item.Padding = new Padding(4, 5, 16, 5);
            return item;
        }

        private void ApplyMenuTheme()
        {
            if (quitting || menu.IsDisposed) return;
            UiTheme theme = Theme.ReadIsLight() ? UiTheme.Light : UiTheme.Dark;
            menuRenderer.Theme = theme;
            menu.BackColor = theme.MenuSurface;
            menu.ForeColor = theme.TextPrimary;
            if (menu.IsHandleCreated)
            {
                NativeDwm.ApplyMenuWindowStyle(menu.Handle, theme.IsDark);
            }
        }

        private void ShowSettings()
        {
            if (quitting) return;
            if (openSettingsForm != null && !openSettingsForm.IsDisposed)
            {
                if (openSettingsForm.WindowState == FormWindowState.Minimized)
                {
                    openSettingsForm.WindowState = FormWindowState.Normal;
                }
                openSettingsForm.Activate();
                return;
            }

            Settings current = settings;
            using (SettingsForm form = new SettingsForm(current, icon, null, paused))
            {
                openSettingsForm = form;
                DialogResult result;
                try
                {
                    result = form.ShowDialog();
                }
                finally
                {
                    openSettingsForm = null;
                }

                if (quitting || result != DialogResult.OK || form.Value == null) return;

                Settings updated = form.Value;
                bool startupChanged = updated.StartWithWindows != current.StartWithWindows;
                if (startupChanged)
                {
                    try
                    {
                        Startup.SetEnabled(updated.StartWithWindows);
                    }
                    catch (Exception ex)
                    {
                        updated = updated.WithStartWithWindows(current.StartWithWindows);
                        MessageBox.Show("开机启动设置更新失败，已保留原开机启动状态。\r\n\r\n" + ex.Message,
                            "Auto Color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                else if (updated.StartWithWindows)
                {
                    Startup.SyncPathIfEnabled();
                }

                bool scheduleChanged = !current.HasSameSchedule(updated);
                settings = updated;

                try
                {
                    updated.Save();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("设置已应用于当前会话，但保存到文件失败；重启程序后将无法保留这些设置。\r\n\r\n" + ex.Message,
                        "Auto Color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                if (scheduleChanged && !paused)
                {
                    ApplyForNow(0, false);
                }
                Reschedule();
                RefreshStatusUi(null);
            }
        }

        private void Quit()
        {
            Dispose();
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref disposed, 1) == 0)
            {
                quitting = true;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                SystemEvents.TimeChanged -= OnTimeChanged;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.SessionEnding -= OnSessionEnding;
                Theme.StateChanged -= OnThemeStateChanged;

                try { shutdownEvent.Set(); }
                catch (ObjectDisposedException) { }

                if (openSettingsForm != null && !openSettingsForm.IsDisposed)
                {
                    try { openSettingsForm.Close(); }
                    catch { }
                }

                try { timer.Change(Timeout.Infinite, Timeout.Infinite); }
                catch (ObjectDisposedException) { }
                try { timer.Dispose(); }
                catch (ObjectDisposedException) { }

                Theme.Shutdown();

                if (activationThread != null && activationThread.IsAlive)
                {
                    try { activationThread.Join(500); }
                    catch { }
                }

                try { tray.Visible = false; }
                catch { }
                tray.Dispose();
                menu.Dispose();
                menuFont.Dispose();
                icon.Dispose();
                uiDispatcher.Dispose();
                shutdownEvent.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Icon LoadTrayIcon()
        {
            Size small = SystemInformation.SmallIconSize;
            IntPtr hIcon = IntPtr.Zero;
            try
            {
                IntPtr hMod = GetModuleHandle(null);
                if (hMod != IntPtr.Zero)
                {
                    hIcon = LoadImage(hMod, new IntPtr(32512), 1, small.Width, small.Height, 0);
                }
                if (hIcon == IntPtr.Zero)
                {
                    IntPtr[] smallIcons = new IntPtr[1];
                    if (ExtractIconEx(Application.ExecutablePath, 0, null, smallIcons, 1) > 0)
                    {
                        hIcon = smallIcons[0];
                    }
                }
                if (hIcon != IntPtr.Zero)
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
            }
            catch { /* fall back to ExtractAssociatedIcon */ }
            finally
            {
                if (hIcon != IntPtr.Zero) DestroyIcon(hIcon);
            }

            Icon extracted = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            return extracted != null ? extracted : (Icon)SystemIcons.Application.Clone();
        }
    }

    internal static class NativeDwm
    {
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaWindowCornerPreference = 33;
        private const int DwmwaCaptionColor = 35;
        private const int DwmwaTextColor = 36;
        private const int DwmwcpRound = 2;
        private const int DwmwcpRoundSmall = 3;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        internal static void ApplyFormWindowStyle(IntPtr hwnd, UiTheme theme)
        {
            if (hwnd == IntPtr.Zero || theme == null) return;
            try
            {
                int dark = theme.IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
                }

                int corner = DwmwcpRound;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));

                int captionColor = ToColorRef(theme.Canvas);
                DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));

                int textColor = ToColorRef(theme.TextPrimary);
                DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, sizeof(int));
            }
            catch { /* unsupported OS or DWM unavailable */ }
        }

        internal static void ApplyMenuWindowStyle(IntPtr hwnd, bool isDark)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int dark = isDark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
                }

                int corner = DwmwcpRoundSmall;
                DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
            }
            catch { /* unsupported OS or DWM unavailable */ }
        }

        private static int ToColorRef(Color color)
        {
            return color.R | (color.G << 8) | (color.B << 16);
        }
    }

    internal sealed class UiTheme
    {
        internal readonly bool IsDark;
        internal readonly Color Canvas;
        internal readonly Color Card;
        internal readonly Color CardBorder;
        internal readonly Color ControlFill;
        internal readonly Color ControlFillHover;
        internal readonly Color ControlFillPressed;
        internal readonly Color ControlBorder;
        internal readonly Color ControlBorderBottom;
        internal readonly Color InputFill;
        internal readonly Color InputFocusFill;
        internal readonly Color SegmentTrack;
        internal readonly Color SegmentActive;
        internal readonly Color SegmentActiveBorder;
        internal readonly Color TextPrimary;
        internal readonly Color TextSecondary;
        internal readonly Color TextMuted;
        internal readonly Color Accent;
        internal readonly Color AccentHover;
        internal readonly Color AccentPressed;
        internal readonly Color AccentText;
        internal readonly Color AccentSubtleFill;
        internal readonly Color AccentSubtleBorder;
        internal readonly Color AccentSubtleText;
        internal readonly Color BadgeNeutralFill;
        internal readonly Color BadgeNeutralBorder;
        internal readonly Color BadgeNeutralText;
        internal readonly Color BadgeNeutralDot;
        internal readonly Color ToggleOffTrack;
        internal readonly Color ToggleOffTrackHover;
        internal readonly Color ToggleOffBorder;
        internal readonly Color ToggleOffThumb;
        internal readonly Color ToggleOnThumb;
        internal readonly Color ErrorFill;
        internal readonly Color ErrorBorder;
        internal readonly Color ErrorText;
        internal readonly Color MenuSurface;
        internal readonly Color MenuBorder;
        internal readonly Color MenuHover;
        internal readonly Color MenuSeparator;

        private UiTheme(
            bool isDark,
            Color canvas,
            Color card,
            Color cardBorder,
            Color controlFill,
            Color controlFillHover,
            Color controlFillPressed,
            Color controlBorder,
            Color controlBorderBottom,
            Color inputFill,
            Color inputFocusFill,
            Color segmentTrack,
            Color segmentActive,
            Color segmentActiveBorder,
            Color textPrimary,
            Color textSecondary,
            Color textMuted,
            Color accent,
            Color accentHover,
            Color accentPressed,
            Color accentText,
            Color accentSubtleFill,
            Color accentSubtleBorder,
            Color accentSubtleText,
            Color badgeNeutralFill,
            Color badgeNeutralBorder,
            Color badgeNeutralText,
            Color badgeNeutralDot,
            Color toggleOffTrack,
            Color toggleOffTrackHover,
            Color toggleOffBorder,
            Color toggleOffThumb,
            Color toggleOnThumb,
            Color errorFill,
            Color errorBorder,
            Color errorText,
            Color menuSurface,
            Color menuBorder,
            Color menuHover,
            Color menuSeparator)
        {
            IsDark = isDark;
            Canvas = canvas;
            Card = card;
            CardBorder = cardBorder;
            ControlFill = controlFill;
            ControlFillHover = controlFillHover;
            ControlFillPressed = controlFillPressed;
            ControlBorder = controlBorder;
            ControlBorderBottom = controlBorderBottom;
            InputFill = inputFill;
            InputFocusFill = inputFocusFill;
            SegmentTrack = segmentTrack;
            SegmentActive = segmentActive;
            SegmentActiveBorder = segmentActiveBorder;
            TextPrimary = textPrimary;
            TextSecondary = textSecondary;
            TextMuted = textMuted;
            Accent = accent;
            AccentHover = accentHover;
            AccentPressed = accentPressed;
            AccentText = accentText;
            AccentSubtleFill = accentSubtleFill;
            AccentSubtleBorder = accentSubtleBorder;
            AccentSubtleText = accentSubtleText;
            BadgeNeutralFill = badgeNeutralFill;
            BadgeNeutralBorder = badgeNeutralBorder;
            BadgeNeutralText = badgeNeutralText;
            BadgeNeutralDot = badgeNeutralDot;
            ToggleOffTrack = toggleOffTrack;
            ToggleOffTrackHover = toggleOffTrackHover;
            ToggleOffBorder = toggleOffBorder;
            ToggleOffThumb = toggleOffThumb;
            ToggleOnThumb = toggleOnThumb;
            ErrorFill = errorFill;
            ErrorBorder = errorBorder;
            ErrorText = errorText;
            MenuSurface = menuSurface;
            MenuBorder = menuBorder;
            MenuHover = menuHover;
            MenuSeparator = menuSeparator;
        }

        internal static readonly UiTheme Light = new UiTheme(
            false,
            Color.FromArgb(0xF3, 0xF3, 0xF3),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xE2, 0xE2, 0xE2),
            Color.FromArgb(0xFB, 0xFB, 0xFB),
            Color.FromArgb(0xF3, 0xF3, 0xF3),
            Color.FromArgb(0xE9, 0xE9, 0xE9),
            Color.FromArgb(0xD5, 0xD5, 0xD5),
            Color.FromArgb(0x8C, 0x8C, 0x8C),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xEE, 0xEE, 0xEE),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xDC, 0xDC, 0xDC),
            Color.FromArgb(0x1A, 0x1A, 0x1A),
            Color.FromArgb(0x5C, 0x5C, 0x5C),
            Color.FromArgb(0x75, 0x75, 0x75),
            Color.FromArgb(0x00, 0x67, 0xC0),
            Color.FromArgb(0x19, 0x75, 0xC5),
            Color.FromArgb(0x00, 0x54, 0x9E),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xEC, 0xF4, 0xFC),
            Color.FromArgb(0xCF, 0xE2, 0xF7),
            Color.FromArgb(0x00, 0x4E, 0x93),
            Color.FromArgb(0xEB, 0xEB, 0xEB),
            Color.FromArgb(0xD8, 0xD8, 0xD8),
            Color.FromArgb(0x4A, 0x4A, 0x4A),
            Color.FromArgb(0x8A, 0x8A, 0x8A),
            Color.FromArgb(0xF6, 0xF6, 0xF6),
            Color.FromArgb(0xED, 0xED, 0xED),
            Color.FromArgb(0x85, 0x85, 0x85),
            Color.FromArgb(0x5C, 0x5C, 0x5C),
            Color.FromArgb(0xFF, 0xFF, 0xFF),
            Color.FromArgb(0xFD, 0xED, 0xEB),
            Color.FromArgb(0xF3, 0xC1, 0xBC),
            Color.FromArgb(0xC4, 0x2B, 0x1C),
            Color.FromArgb(0xF9, 0xF9, 0xF9),
            Color.FromArgb(0xDC, 0xDC, 0xDC),
            Color.FromArgb(0xEC, 0xEC, 0xEC),
            Color.FromArgb(0xE5, 0xE5, 0xE5));

        internal static readonly UiTheme Dark = new UiTheme(
            true,
            Color.FromArgb(0x20, 0x20, 0x20),
            Color.FromArgb(0x2B, 0x2B, 0x2B),
            Color.FromArgb(0x3D, 0x3D, 0x3D),
            Color.FromArgb(0x36, 0x36, 0x36),
            Color.FromArgb(0x40, 0x40, 0x40),
            Color.FromArgb(0x30, 0x30, 0x30),
            Color.FromArgb(0x4D, 0x4D, 0x4D),
            Color.FromArgb(0x70, 0x70, 0x70),
            Color.FromArgb(0x23, 0x23, 0x23),
            Color.FromArgb(0x1E, 0x1E, 0x1E),
            Color.FromArgb(0x1F, 0x1F, 0x1F),
            Color.FromArgb(0x36, 0x36, 0x36),
            Color.FromArgb(0x4E, 0x4E, 0x4E),
            Color.FromArgb(0xF3, 0xF3, 0xF3),
            Color.FromArgb(0xA6, 0xA6, 0xA6),
            Color.FromArgb(0x8C, 0x8C, 0x8C),
            Color.FromArgb(0x60, 0xCD, 0xFF),
            Color.FromArgb(0x76, 0xD4, 0xFF),
            Color.FromArgb(0x4C, 0xBA, 0xEC),
            Color.FromArgb(0x11, 0x11, 0x11),
            Color.FromArgb(0x24, 0x34, 0x42),
            Color.FromArgb(0x34, 0x4F, 0x66),
            Color.FromArgb(0x88, 0xDB, 0xFF),
            Color.FromArgb(0x35, 0x35, 0x35),
            Color.FromArgb(0x48, 0x48, 0x48),
            Color.FromArgb(0xC6, 0xC6, 0xC6),
            Color.FromArgb(0x9E, 0x9E, 0x9E),
            Color.FromArgb(0x26, 0x26, 0x26),
            Color.FromArgb(0x31, 0x31, 0x31),
            Color.FromArgb(0x9A, 0x9A, 0x9A),
            Color.FromArgb(0xCE, 0xCE, 0xCE),
            Color.FromArgb(0x11, 0x11, 0x11),
            Color.FromArgb(0x3E, 0x24, 0x22),
            Color.FromArgb(0x6E, 0x38, 0x33),
            Color.FromArgb(0xFF, 0x99, 0xA4),
            Color.FromArgb(0x2C, 0x2C, 0x2C),
            Color.FromArgb(0x45, 0x45, 0x45),
            Color.FromArgb(0x3A, 0x3A, 0x3A),
            Color.FromArgb(0x42, 0x42, 0x42));
    }

    internal static class UiFonts
    {
        private static readonly string PreferredFamily = ResolvePreferredFamily();

        private static string ResolvePreferredFamily()
        {
            string[] candidates = new[] { "Microsoft YaHei UI", "Segoe UI" };
            foreach (string name in candidates)
            {
                try
                {
                    using (FontFamily family = new FontFamily(name))
                    {
                        return family.Name;
                    }
                }
                catch { }
            }
            return SystemFonts.MessageBoxFont.FontFamily.Name;
        }

        internal static Font CreateFont(float sizeInPoints, FontStyle style)
        {
            return new Font(PreferredFamily, sizeInPoints, style, GraphicsUnit.Point);
        }

        internal sealed class FontSet : IDisposable
        {
            internal readonly Font Title;
            internal readonly Font Section;
            internal readonly Font Body;
            internal readonly Font BodyBold;
            internal readonly Font Caption;

            internal FontSet()
            {
                Title = CreateFont(13.5f, FontStyle.Bold);
                Section = CreateFont(9.5f, FontStyle.Bold);
                Body = CreateFont(9.5f, FontStyle.Regular);
                BodyBold = CreateFont(9.5f, FontStyle.Bold);
                Caption = CreateFont(8.5f, FontStyle.Regular);
            }

            public void Dispose()
            {
                Title.Dispose();
                Section.Dispose();
                Body.Dispose();
                BodyBold.Dispose();
                Caption.Dispose();
            }
        }
    }

    internal static class UiScale
    {
        internal static float GetDpiScale(Control control)
        {
            try
            {
                if (control != null && !control.IsDisposed)
                {
                    using (Graphics g = control.CreateGraphics())
                    {
                        if (g.DpiX > 0f) return Math.Max(1f, g.DpiX / 96f);
                    }
                }
            }
            catch { }
            return 1f;
        }

        internal static int Px(int logicalPixels, float dpiScale)
        {
            return (int)Math.Round(logicalPixels * dpiScale);
        }

        internal static float PxF(float logicalPixels, float dpiScale)
        {
            return logicalPixels * dpiScale;
        }
    }

    internal static class FluentDraw
    {
        internal static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0f || rect.Height <= 0f) return path;

            float maxRadius = Math.Min(rect.Width, rect.Height) / 2f;
            float r = Math.Min(radius, maxRadius);
            if (r <= 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }

            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        internal static void FillRoundedRect(Graphics g, Color color, RectangleF rect, float radius)
        {
            using (GraphicsPath path = CreateRoundedRect(rect, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        internal static void DrawRoundedRect(Graphics g, Color color, float penWidth, RectangleF rect, float radius)
        {
            using (GraphicsPath path = CreateRoundedRect(rect, radius))
            using (Pen pen = new Pen(color, penWidth))
            {
                g.DrawPath(pen, path);
            }
        }

        internal static void DrawFocusRing(Graphics g, Color color, RectangleF rect, float radius, float dpiScale)
        {
            float width = Math.Max(1.5f, UiScale.PxF(1.5f, dpiScale));
            using (GraphicsPath path = CreateRoundedRect(rect, radius))
            using (Pen pen = new Pen(color, width))
            {
                g.DrawPath(pen, path);
            }
        }
    }

    internal sealed class FluentMenuRenderer : ToolStripRenderer
    {
        internal UiTheme Theme;

        internal FluentMenuRenderer(UiTheme initialTheme)
        {
            Theme = initialTheme ?? UiTheme.Light;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush brush = new SolidBrush(Theme.MenuSurface))
            {
                e.Graphics.FillRectangle(brush, e.AffectedBounds);
            }
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle rect = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (Pen pen = new Pen(Theme.MenuBorder, 1f))
            {
                e.Graphics.DrawRectangle(pen, rect);
            }
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            // No legacy left image gutter.
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled) return;
            if (!e.Item.Selected && !e.Item.Pressed) return;

            float scale = Math.Max(1f, e.Graphics.DpiX / 96f);
            float padX = UiScale.PxF(5f, scale);
            float padY = UiScale.PxF(1f, scale);
            float radius = UiScale.PxF(4f, scale);

            int stripW = e.ToolStrip != null ? e.ToolStrip.ClientRectangle.Width : e.Item.Width;
            int itemX = e.Item.Bounds.X;
            float left = Math.Max(0f, padX - itemX);
            float right = Math.Max(left + 1f, (stripW - itemX) - padX);
            RectangleF pill = new RectangleF(
                left,
                padY,
                Math.Max(1f, right - left),
                Math.Max(1f, e.Item.Height - padY * 2f));

            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            FluentDraw.FillRoundedRect(e.Graphics, Theme.MenuHover, pill, radius);
            e.Graphics.SmoothingMode = prev;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            float scale = Math.Max(1f, e.Graphics.DpiX / 96f);
            int inset = UiScale.Px(10, scale);
            int stripW = e.ToolStrip != null ? e.ToolStrip.ClientRectangle.Width : e.Item.Width;
            int itemX = e.Item.Bounds.X;
            int left = Math.Max(0, inset - itemX);
            int right = Math.Max(left, (stripW - itemX) - inset);
            int y = e.Item.Height / 2;
            using (Pen pen = new Pen(Theme.MenuSeparator, 1f))
            {
                e.Graphics.DrawLine(pen, left, y, right, y);
            }
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            float scale = Math.Max(1f, e.Graphics.DpiX / 96f);
            Rectangle r = e.ImageRectangle;
            float cx = r.X + r.Width / 2f + UiScale.PxF(2f, scale);
            float cy = r.Y + r.Height / 2f;
            float s = UiScale.PxF(4.2f, scale);

            SmoothingMode prev = e.Graphics.SmoothingMode;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Theme.Accent, UiScale.PxF(1.8f, scale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                PointF[] pts = new PointF[]
                {
                    new PointF(cx - s, cy + s * 0.05f),
                    new PointF(cx - s * 0.25f, cy + s * 0.78f),
                    new PointF(cx + s * 1.05f, cy - s * 0.68f)
                };
                e.Graphics.DrawLines(pen, pts);
            }
            e.Graphics.SmoothingMode = prev;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Color color = e.Item.Enabled ? Theme.TextPrimary : Theme.TextMuted;
            TextFormatFlags flags = TextFormatFlags.Left
                | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix
                | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, color, flags);
        }
    }

    internal sealed class FluentCard : Panel
    {
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;

        internal FluentCard()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
        }

        internal void ApplyTheme(UiTheme newTheme, float scale)
        {
            theme = newTheme;
            dpiScale = scale;
            BackColor = theme.Canvas;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float radius = UiScale.PxF(8f, dpiScale);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            FluentDraw.FillRoundedRect(g, theme.Card, rect, radius);
            FluentDraw.DrawRoundedRect(g, theme.CardBorder, 1f, rect, radius);
        }
    }

    internal sealed class FluentBadge : Control
    {
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;
        private bool isNeutral;

        internal FluentBadge()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
        }

        internal void UpdateBadge(string text, bool neutral, UiTheme newTheme, Font font, float scale)
        {
            Text = text ?? String.Empty;
            isNeutral = neutral;
            theme = newTheme;
            Font = font;
            dpiScale = scale;
            BackColor = theme.Canvas;
            Size = ComputePreferredSize();
            Invalidate();
        }

        internal Size ComputePreferredSize()
        {
            Size textSize = TextRenderer.MeasureText(
                Text,
                Font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int padLeft = UiScale.Px(10, dpiScale);
            int dotSize = UiScale.Px(6, dpiScale);
            int dotGap = UiScale.Px(6, dpiScale);
            int padRight = UiScale.Px(11, dpiScale);
            int width = padLeft + dotSize + dotGap + textSize.Width + padRight;
            int height = Math.Max(UiScale.Px(24, dpiScale), textSize.Height + UiScale.Px(8, dpiScale));
            return new Size(width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill = isNeutral ? theme.BadgeNeutralFill : theme.AccentSubtleFill;
            Color border = isNeutral ? theme.BadgeNeutralBorder : theme.AccentSubtleBorder;
            Color textColor = isNeutral ? theme.BadgeNeutralText : theme.AccentSubtleText;
            Color dotColor = isNeutral ? theme.BadgeNeutralDot : theme.Accent;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = rect.Height / 2f;
            FluentDraw.FillRoundedRect(g, fill, rect, radius);
            FluentDraw.DrawRoundedRect(g, border, 1f, rect, radius);

            float dotDiameter = UiScale.PxF(6f, dpiScale);
            float dotX = UiScale.PxF(10f, dpiScale);
            float dotY = (Height - dotDiameter) / 2f;
            using (SolidBrush dotBrush = new SolidBrush(dotColor))
            {
                g.FillEllipse(dotBrush, dotX, dotY, dotDiameter, dotDiameter);
            }

            int textX = (int)Math.Round(dotX + dotDiameter + UiScale.PxF(6f, dpiScale));
            Rectangle textRect = new Rectangle(textX, 0, Math.Max(1, Width - textX - UiScale.Px(8, dpiScale)), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                textColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class FluentSegmentedControl : Control
    {
        private readonly string[] options;
        private UiTheme theme = UiTheme.Light;
        private Font regularFont;
        private Font activeFont;
        private float dpiScale = 1f;
        private int selectedIndex;
        private int hoverIndex = -1;

        internal event EventHandler SelectedIndexChanged;

        internal FluentSegmentedControl(string firstOption, string secondOption)
        {
            options = new[] { firstOption, secondOption };
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable,
                true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        internal int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                int clamped = value <= 0 ? 0 : 1;
                if (selectedIndex == clamped) return;
                selectedIndex = clamped;
                Invalidate();
                EventHandler handler = SelectedIndexChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        internal void ApplyTheme(UiTheme newTheme, Font bodyFont, Font bodyBoldFont, float scale)
        {
            theme = newTheme;
            regularFont = bodyFont;
            activeFont = bodyBoldFont;
            Font = bodyFont;
            dpiScale = scale;
            BackColor = theme.Card;
            Invalidate();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down)
            {
                return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up)
            {
                SelectedIndex = 0;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down)
            {
                SelectedIndex = 1;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                SelectedIndex = selectedIndex == 0 ? 1 : 0;
                e.Handled = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitTest(e.X);
            if (idx != hoverIndex)
            {
                hoverIndex = idx;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1)
            {
                hoverIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int idx = HitTest(e.X);
            if (idx >= 0) SelectedIndex = idx;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        private int HitTest(int x)
        {
            if (Width <= 0) return -1;
            return x < Width / 2 ? 0 : 1;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float focusInset = UiScale.PxF(1f, dpiScale);
            RectangleF trackRect = new RectangleF(
                focusInset,
                focusInset,
                Width - focusInset * 2f - 1f,
                Height - focusInset * 2f - 1f);
            float trackRadius = UiScale.PxF(6f, dpiScale);

            FluentDraw.FillRoundedRect(g, theme.SegmentTrack, trackRect, trackRadius);
            FluentDraw.DrawRoundedRect(g, theme.CardBorder, 1f, trackRect, trackRadius);

            float inset = UiScale.PxF(3f, dpiScale);
            float innerW = (trackRect.Width - inset * 2f) / 2f;
            float innerH = trackRect.Height - inset * 2f;
            float pillRadius = UiScale.PxF(4.5f, dpiScale);

            for (int i = 0; i < 2; i++)
            {
                RectangleF segRect = new RectangleF(
                    trackRect.X + inset + i * innerW,
                    trackRect.Y + inset,
                    innerW,
                    innerH);

                bool isSelected = i == selectedIndex;
                bool isHovered = i == hoverIndex;

                if (isSelected)
                {
                    FluentDraw.FillRoundedRect(g, theme.SegmentActive, segRect, pillRadius);
                    FluentDraw.DrawRoundedRect(g, theme.SegmentActiveBorder, 1f, segRect, pillRadius);

                    float barW = Math.Min(UiScale.PxF(26f, dpiScale), segRect.Width * 0.28f);
                    float barH = UiScale.PxF(2.5f, dpiScale);
                    RectangleF barRect = new RectangleF(
                        segRect.X + (segRect.Width - barW) / 2f,
                        segRect.Bottom - barH - UiScale.PxF(2.5f, dpiScale),
                        barW,
                        barH);
                    FluentDraw.FillRoundedRect(g, theme.Accent, barRect, barH / 2f);
                }
                else if (isHovered)
                {
                    FluentDraw.FillRoundedRect(g, theme.ControlFillHover, segRect, pillRadius);
                }

                Rectangle textRect = new Rectangle(
                    (int)Math.Round(segRect.X),
                    (int)Math.Round(segRect.Y) - (isSelected ? UiScale.Px(2, dpiScale) : 0),
                    (int)Math.Round(segRect.Width),
                    (int)Math.Round(segRect.Height));

                Font f = isSelected ? (activeFont ?? Font) : (regularFont ?? Font);
                Color tc = isSelected ? theme.TextPrimary : (isHovered ? theme.TextPrimary : theme.TextSecondary);
                TextRenderer.DrawText(
                    g,
                    options[i],
                    f,
                    textRect,
                    tc,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            if (Focused && ShowFocusCues)
            {
                FluentDraw.DrawFocusRing(g, theme.Accent, trackRect, trackRadius, dpiScale);
            }
        }
    }

    internal sealed class FluentTextBox : Control
    {
        private readonly TextBox inner;
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;
        private bool isFocused;
        private bool isHovered;
        private bool hasError;

        internal event EventHandler InputTextChanged;

        internal FluentTextBox()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;

            inner = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Margin = Padding.Empty
            };
            inner.GotFocus += delegate
            {
                isFocused = true;
                UpdateInnerColors();
                Invalidate();
            };
            inner.LostFocus += delegate
            {
                isFocused = false;
                UpdateInnerColors();
                Invalidate();
            };
            inner.MouseEnter += delegate
            {
                isHovered = true;
                Invalidate();
            };
            inner.MouseLeave += delegate
            {
                isHovered = false;
                Invalidate();
            };
            inner.TextChanged += delegate
            {
                EventHandler handler = InputTextChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            Controls.Add(inner);
            Cursor = Cursors.IBeam;
        }

        public override string Text
        {
            get { return inner.Text; }
            set { inner.Text = value ?? String.Empty; }
        }

        internal bool HasError
        {
            get { return hasError; }
            set
            {
                if (hasError == value) return;
                hasError = value;
                Invalidate();
            }
        }

        internal void FocusInput()
        {
            inner.Focus();
            inner.SelectAll();
        }

        internal void ApplyTheme(UiTheme newTheme, Font font, float scale)
        {
            theme = newTheme;
            dpiScale = scale;
            BackColor = theme.Card;
            Font = font;
            inner.Font = font;
            UpdateInnerColors();
            PositionInner();
            Invalidate();
        }

        private void UpdateInnerColors()
        {
            Color fill = isFocused ? theme.InputFocusFill : theme.InputFill;
            inner.BackColor = fill;
            inner.ForeColor = theme.TextPrimary;
        }

        private void PositionInner()
        {
            int padX = UiScale.Px(10, dpiScale);
            int innerHeight = inner.PreferredHeight;
            int y = Math.Max(UiScale.Px(3, dpiScale), (Height - innerHeight) / 2 - UiScale.Px(1, dpiScale));
            inner.Location = new Point(padX, y);
            inner.Width = Math.Max(16, Width - padX * 2);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PositionInner();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            isHovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            inner.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = UiScale.PxF(4f, dpiScale);

            Color fill = isFocused ? theme.InputFocusFill : theme.InputFill;
            Color border = hasError
                ? theme.ErrorText
                : (isFocused ? theme.ControlBorder : (isHovered ? theme.ControlBorderBottom : theme.ControlBorder));

            FluentDraw.FillRoundedRect(g, fill, rect, radius);
            FluentDraw.DrawRoundedRect(g, border, 1f, rect, radius);

            float barThickness = (isFocused || hasError) ? UiScale.PxF(2f, dpiScale) : 1f;
            Color barColor = hasError
                ? theme.ErrorText
                : (isFocused ? theme.Accent : theme.ControlBorderBottom);

            float clipInset = UiScale.PxF(3f, dpiScale);
            using (Pen barPen = new Pen(barColor, barThickness))
            {
                float y = rect.Bottom - barThickness / 2f;
                g.DrawLine(barPen, rect.X + clipInset, y, rect.Right - clipInset, y);
            }
        }
    }

    internal enum BannerKind
    {
        Sun,
        Clock,
        Error
    }

    internal sealed class FluentInfoBanner : Control
    {
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;
        private BannerKind kind = BannerKind.Sun;

        internal FluentInfoBanner()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);
            TabStop = false;
        }

        internal void UpdateBanner(string text, BannerKind bannerKind, UiTheme newTheme, Font font, float scale)
        {
            Text = text ?? String.Empty;
            kind = bannerKind;
            theme = newTheme;
            Font = font;
            dpiScale = scale;
            BackColor = theme.Card;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool isError = kind == BannerKind.Error;
            Color fill = isError ? theme.ErrorFill : theme.AccentSubtleFill;
            Color border = isError ? theme.ErrorBorder : theme.AccentSubtleBorder;
            Color fg = isError ? theme.ErrorText : theme.AccentSubtleText;

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = UiScale.PxF(6f, dpiScale);
            FluentDraw.FillRoundedRect(g, fill, rect, radius);
            FluentDraw.DrawRoundedRect(g, border, 1f, rect, radius);

            float iconSize = UiScale.PxF(13f, dpiScale);
            float iconX = UiScale.PxF(11f, dpiScale);
            float iconY = (Height - iconSize) / 2f;
            DrawGlyph(g, fg, iconX, iconY, iconSize);

            int textX = (int)Math.Round(iconX + iconSize + UiScale.PxF(8f, dpiScale));
            Rectangle textRect = new Rectangle(textX, 0, Math.Max(1, Width - textX - UiScale.Px(10, dpiScale)), Height);
            TextRenderer.DrawText(
                g,
                Text,
                Font,
                textRect,
                fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void DrawGlyph(Graphics g, Color color, float x, float y, float size)
        {
            float cx = x + size / 2f;
            float cy = y + size / 2f;
            float stroke = Math.Max(1.2f, UiScale.PxF(1.3f, dpiScale));

            if (kind == BannerKind.Sun)
            {
                float coreR = size * 0.23f;
                using (Pen pen = new Pen(color, stroke))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawEllipse(pen, cx - coreR, cy - coreR, coreR * 2f, coreR * 2f);
                    float r1 = size * 0.37f;
                    float r2 = size * 0.49f;
                    for (int i = 0; i < 8; i++)
                    {
                        double rad = i * Math.PI / 4.0;
                        float cos = (float)Math.Cos(rad);
                        float sin = (float)Math.Sin(rad);
                        g.DrawLine(pen, cx + cos * r1, cy + sin * r1, cx + cos * r2, cy + sin * r2);
                    }
                }
            }
            else if (kind == BannerKind.Clock)
            {
                float r = size * 0.44f;
                using (Pen pen = new Pen(color, stroke))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
                    g.DrawLine(pen, cx, cy, cx, cy - r * 0.56f);
                    g.DrawLine(pen, cx, cy, cx + r * 0.48f, cy + r * 0.12f);
                }
            }
            else
            {
                float r = size * 0.44f;
                using (Pen pen = new Pen(color, stroke))
                using (SolidBrush brush = new SolidBrush(color))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2f, r * 2f);
                    g.DrawLine(pen, cx, cy - r * 0.46f, cx, cy + r * 0.12f);
                    float dotR = Math.Max(0.9f, stroke * 0.65f);
                    g.FillEllipse(brush, cx - dotR, cy + r * 0.36f - dotR, dotR * 2f, dotR * 2f);
                }
            }
        }
    }

    internal sealed class FluentToggleSwitch : Control
    {
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;
        private bool isChecked;
        private bool isHovered;
        private bool isPressed;

        internal event EventHandler CheckedChanged;

        internal FluentToggleSwitch()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable,
                true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        internal bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                EventHandler handler = CheckedChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        internal void ApplyTheme(UiTheme newTheme, float scale)
        {
            theme = newTheme;
            dpiScale = scale;
            BackColor = theme.Card;
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                Checked = !Checked;
                e.Handled = true;
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            isHovered = false;
            isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            isPressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!isPressed) return;
            isPressed = false;
            if (ClientRectangle.Contains(e.Location))
            {
                Checked = !Checked;
            }
            else
            {
                Invalidate();
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            isPressed = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float pad = UiScale.PxF(3f, dpiScale);
            RectangleF track = new RectangleF(pad, pad, Width - pad * 2f - 0.5f, Height - pad * 2f - 0.5f);
            float radius = track.Height / 2f;

            if (isChecked)
            {
                Color fill = isPressed ? theme.AccentPressed : (isHovered ? theme.AccentHover : theme.Accent);
                FluentDraw.FillRoundedRect(g, fill, track, radius);
            }
            else
            {
                Color fill = isHovered ? theme.ToggleOffTrackHover : theme.ToggleOffTrack;
                FluentDraw.FillRoundedRect(g, fill, track, radius);
                FluentDraw.DrawRoundedRect(g, theme.ToggleOffBorder, UiScale.PxF(1.25f, dpiScale), track, radius);
            }

            float thumbSize = (isHovered || isPressed)
                ? UiScale.PxF(13.5f, dpiScale)
                : UiScale.PxF(12f, dpiScale);
            float thumbInset = (track.Height - thumbSize) / 2f;
            float thumbX = isChecked
                ? (track.Right - thumbInset - thumbSize)
                : (track.X + thumbInset);
            float thumbY = track.Y + thumbInset;

            Color thumbColor = isChecked ? theme.ToggleOnThumb : theme.ToggleOffThumb;
            using (SolidBrush brush = new SolidBrush(thumbColor))
            {
                g.FillEllipse(brush, thumbX, thumbY, thumbSize, thumbSize);
            }

            if (Focused && ShowFocusCues)
            {
                RectangleF focusRect = new RectangleF(0.75f, 0.75f, Width - 2f, Height - 2f);
                FluentDraw.DrawFocusRing(g, theme.Accent, focusRect, focusRect.Height / 2f, dpiScale);
            }
        }
    }

    internal sealed class FluentButton : Control, IButtonControl
    {
        private UiTheme theme = UiTheme.Light;
        private float dpiScale = 1f;
        private bool isPrimary;
        private bool isHovered;
        private bool isPressed;
        private bool isDefault;
        private DialogResult dialogResult = DialogResult.None;

        internal FluentButton(string text, bool primary)
        {
            Text = text;
            isPrimary = primary;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw
                | ControlStyles.Selectable,
                true);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public DialogResult DialogResult
        {
            get { return dialogResult; }
            set { dialogResult = value; }
        }

        public void NotifyDefault(bool value)
        {
            if (isDefault == value) return;
            isDefault = value;
            Invalidate();
        }

        public void PerformClick()
        {
            if (CanSelect)
            {
                OnClick(EventArgs.Empty);
            }
        }

        internal void ApplyTheme(UiTheme newTheme, Font font, float scale)
        {
            theme = newTheme;
            Font = font;
            dpiScale = scale;
            BackColor = theme.Canvas;
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            Form form = FindForm();
            if (form != null && dialogResult != DialogResult.None)
            {
                form.DialogResult = dialogResult;
            }
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                isPressed = true;
                Invalidate();
                e.Handled = true;
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (isPressed && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                isPressed = false;
                Invalidate();
                PerformClick();
                e.Handled = true;
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            isHovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            isHovered = false;
            isPressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            isPressed = true;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!isPressed) return;
            isPressed = false;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            isPressed = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float pad = UiScale.PxF(1f, dpiScale);
            RectangleF rect = new RectangleF(pad, pad, Width - pad * 2f - 1f, Height - pad * 2f - 1f);
            float radius = UiScale.PxF(5f, dpiScale);

            Color fill;
            Color textColor;
            if (isPrimary)
            {
                fill = isPressed ? theme.AccentPressed : (isHovered ? theme.AccentHover : theme.Accent);
                textColor = theme.AccentText;
                FluentDraw.FillRoundedRect(g, fill, rect, radius);
            }
            else
            {
                fill = isPressed ? theme.ControlFillPressed : (isHovered ? theme.ControlFillHover : theme.ControlFill);
                textColor = theme.TextPrimary;
                FluentDraw.FillRoundedRect(g, fill, rect, radius);
                FluentDraw.DrawRoundedRect(g, theme.ControlBorder, 1f, rect, radius);
                using (Pen bottomPen = new Pen(theme.ControlBorderBottom, 1f))
                {
                    float inset = UiScale.PxF(4.5f, dpiScale);
                    g.DrawLine(bottomPen, rect.X + inset, rect.Bottom, rect.Right - inset, rect.Bottom);
                }
            }

            if (Focused && ShowFocusCues)
            {
                Color ringColor = isPrimary ? theme.TextPrimary : theme.Accent;
                RectangleF ringRect = new RectangleF(0.75f, 0.75f, Width - 2f, Height - 2f);
                FluentDraw.DrawFocusRing(g, ringColor, ringRect, radius + 1f, dpiScale);
            }

            TextRenderer.DrawText(
                g,
                Text,
                Font,
                ClientRectangle,
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class SettingsForm : Form
    {
        private const int WmDpiChanged = 0x02E0;

        private readonly bool? darkModeOverride;
        private readonly bool isPaused;
        private readonly UiFonts.FontSet fonts;

        private readonly Label titleLabel;
        private readonly FluentBadge statusBadge;

        private readonly FluentCard modeCard;
        private readonly Label modeHeaderLabel;
        private readonly FluentSegmentedControl modeSegment;

        private readonly FluentCard configCard;
        private readonly Label configHeaderLabel;
        private readonly Label configHintLabel;
        private readonly Label dayLabel;
        private readonly Label nightLabel;
        private readonly FluentTextBox dayTime;
        private readonly FluentTextBox nightTime;
        private readonly Label latLabel;
        private readonly Label lngLabel;
        private readonly FluentTextBox latitude;
        private readonly FluentTextBox longitude;
        private readonly FluentInfoBanner previewBanner;
        private readonly FluentInfoBanner errorBanner;

        private readonly FluentCard generalCard;
        private readonly Label startupTitleLabel;
        private readonly Label startupDescLabel;
        private readonly FluentToggleSwitch startupToggle;

        private readonly Label versionLabel;
        private readonly FluentButton cancelButton;
        private readonly FluentButton okButton;

        private UiTheme currentTheme;
        private float dpiScale = 1f;
        private string errorMessage;

        internal Settings Value { get; private set; }

        internal SettingsForm(Settings source, Icon formIcon)
            : this(source, formIcon, null, false)
        {
        }

        internal SettingsForm(Settings source, Icon formIcon, bool? darkModeOverride)
            : this(source, formIcon, darkModeOverride, false)
        {
        }

        internal SettingsForm(Settings source, Icon formIcon, bool? darkModeOverride, bool isPaused)
        {
            Settings initial = source ?? new Settings();
            this.darkModeOverride = darkModeOverride;
            this.isPaused = isPaused;

            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);

            fonts = new UiFonts.FontSet();
            bool isDark = darkModeOverride.HasValue ? darkModeOverride.Value : !Theme.ReadIsLight();
            currentTheme = isDark ? UiTheme.Dark : UiTheme.Light;

            SuspendLayout();
            try
            {
                Text = "Auto Color";
                FormBorderStyle = FormBorderStyle.FixedSingle;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                if (formIcon != null)
                {
                    Icon = formIcon;
                    ShowIcon = true;
                }
                else
                {
                    ShowIcon = false;
                }
                StartPosition = FormStartPosition.CenterScreen;
                Font = fonts.Body;

                dpiScale = UiScale.GetDpiScale(this);
                AutoScaleMode = AutoScaleMode.Dpi;
                AutoScaleDimensions = new SizeF(96f * dpiScale, 96f * dpiScale);

                titleLabel = new Label { Text = "Auto Color 设置", AutoSize = false };
                statusBadge = new FluentBadge();

                modeCard = new FluentCard();
                modeHeaderLabel = new Label { Text = "切换模式", AutoSize = false };
                modeSegment = new FluentSegmentedControl("跟随日出日落", "固定时间");
                modeCard.Controls.Add(modeHeaderLabel);
                modeCard.Controls.Add(modeSegment);

                configCard = new FluentCard();
                configHeaderLabel = new Label { Text = "参数配置", AutoSize = false };
                configHintLabel = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleRight };
                dayLabel = new Label { Text = "日间开始", AutoSize = false };
                nightLabel = new Label { Text = "夜间开始", AutoSize = false };
                dayTime = new FluentTextBox { Text = initial.DayTime };
                nightTime = new FluentTextBox { Text = initial.NightTime };
                latLabel = new Label { Text = "纬度（-90 ~ 90）", AutoSize = false };
                lngLabel = new Label { Text = "经度（-180 ~ 180）", AutoSize = false };
                latitude = new FluentTextBox { Text = initial.Latitude.ToString(CultureInfo.InvariantCulture) };
                longitude = new FluentTextBox { Text = initial.Longitude.ToString(CultureInfo.InvariantCulture) };
                previewBanner = new FluentInfoBanner();
                errorBanner = new FluentInfoBanner { Visible = false };

                configCard.Controls.Add(configHeaderLabel);
                configCard.Controls.Add(configHintLabel);
                configCard.Controls.Add(dayLabel);
                configCard.Controls.Add(nightLabel);
                configCard.Controls.Add(dayTime);
                configCard.Controls.Add(nightTime);
                configCard.Controls.Add(latLabel);
                configCard.Controls.Add(lngLabel);
                configCard.Controls.Add(latitude);
                configCard.Controls.Add(longitude);
                configCard.Controls.Add(previewBanner);
                configCard.Controls.Add(errorBanner);

                generalCard = new FluentCard();
                startupTitleLabel = new Label { Text = "开机自动启动", AutoSize = false };
                startupDescLabel = new Label { Text = "登录 Windows 时在后台自动运行（当前用户）", AutoSize = false };
                startupToggle = new FluentToggleSwitch { Checked = initial.StartWithWindows };
                generalCard.Controls.Add(startupTitleLabel);
                generalCard.Controls.Add(startupDescLabel);
                generalCard.Controls.Add(startupToggle);

                versionLabel = new Label
                {
                    Text = "Auto Color v" + ReadAppVersion(),
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleLeft
                };
                cancelButton = new FluentButton("取消", false) { DialogResult = DialogResult.Cancel };
                okButton = new FluentButton("保存", true) { DialogResult = DialogResult.OK };

                Controls.Add(titleLabel);
                Controls.Add(statusBadge);
                Controls.Add(modeCard);
                Controls.Add(configCard);
                Controls.Add(generalCard);
                Controls.Add(versionLabel);
                Controls.Add(cancelButton);
                Controls.Add(okButton);

                AcceptButton = okButton;
                CancelButton = cancelButton;

                modeSegment.SelectedIndex = initial.FollowSun ? 0 : 1;

                okButton.Click += delegate { Save(); };
                modeSegment.SelectedIndexChanged += delegate
                {
                    ClearError();
                    UpdateModeView();
                };
                dayTime.InputTextChanged += delegate { OnInputEdited(); };
                nightTime.InputTextChanged += delegate { OnInputEdited(); };
                latitude.InputTextChanged += delegate { OnInputEdited(); };
                longitude.InputTextChanged += delegate { OnInputEdited(); };

                if (!darkModeOverride.HasValue)
                {
                    Theme.StateChanged += OnSystemThemeChanged;
                }

                ApplyTheme(currentTheme);
                UpdateModeView();
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private bool IsSunMode
        {
            get { return modeSegment.SelectedIndex == 0; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeDwm.ApplyFormWindowStyle(Handle, currentTheme);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WmDpiChanged)
            {
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (newDpi >= 96)
                {
                    float nextScale = newDpi / 96f;
                    if (Math.Abs(nextScale - dpiScale) > 0.01f)
                    {
                        dpiScale = nextScale;
                        ApplyTheme(currentTheme);
                        LayoutControls();
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Theme.StateChanged -= OnSystemThemeChanged;
            }
            try
            {
                base.Dispose(disposing);
            }
            finally
            {
                if (disposing)
                {
                    fonts.Dispose();
                }
            }
        }

        private void OnSystemThemeChanged()
        {
            if (darkModeOverride.HasValue || IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    UiTheme next = Theme.ReadIsLight() ? UiTheme.Light : UiTheme.Dark;
                    ApplyTheme(next);
                });
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void ApplyTheme(UiTheme theme)
        {
            currentTheme = theme;
            BackColor = theme.Canvas;
            ForeColor = theme.TextPrimary;

            titleLabel.Font = fonts.Title;
            titleLabel.BackColor = theme.Canvas;
            titleLabel.ForeColor = theme.TextPrimary;

            string statusText = isPaused ? "已暂停" : (theme.IsDark ? "当前深色" : "当前浅色");
            statusBadge.UpdateBadge(statusText, isPaused, theme, fonts.Caption, dpiScale);

            modeCard.ApplyTheme(theme, dpiScale);
            modeHeaderLabel.Font = fonts.Section;
            modeHeaderLabel.BackColor = theme.Card;
            modeHeaderLabel.ForeColor = theme.TextPrimary;
            modeSegment.ApplyTheme(theme, fonts.Body, fonts.BodyBold, dpiScale);

            configCard.ApplyTheme(theme, dpiScale);
            configHeaderLabel.Font = fonts.Section;
            configHeaderLabel.BackColor = theme.Card;
            configHeaderLabel.ForeColor = theme.TextPrimary;
            configHintLabel.Font = fonts.Caption;
            configHintLabel.BackColor = theme.Card;
            configHintLabel.ForeColor = theme.TextSecondary;

            foreach (Label lbl in new[] { dayLabel, nightLabel, latLabel, lngLabel })
            {
                lbl.Font = fonts.Caption;
                lbl.BackColor = theme.Card;
                lbl.ForeColor = theme.TextSecondary;
            }
            foreach (FluentTextBox box in new[] { dayTime, nightTime, latitude, longitude })
            {
                box.ApplyTheme(theme, fonts.Body, dpiScale);
            }

            generalCard.ApplyTheme(theme, dpiScale);
            startupTitleLabel.Font = fonts.Body;
            startupTitleLabel.BackColor = theme.Card;
            startupTitleLabel.ForeColor = theme.TextPrimary;
            startupDescLabel.Font = fonts.Caption;
            startupDescLabel.BackColor = theme.Card;
            startupDescLabel.ForeColor = theme.TextSecondary;
            startupToggle.ApplyTheme(theme, dpiScale);

            versionLabel.Font = fonts.Caption;
            versionLabel.BackColor = theme.Canvas;
            versionLabel.ForeColor = theme.TextMuted;

            cancelButton.ApplyTheme(theme, fonts.Body, dpiScale);
            okButton.ApplyTheme(theme, fonts.Body, dpiScale);

            UpdatePreview();
            if (IsHandleCreated)
            {
                NativeDwm.ApplyFormWindowStyle(Handle, theme);
            }
            LayoutControls();
            Invalidate(true);
        }

        private void UpdateModeView()
        {
            bool sun = IsSunMode;
            dayLabel.Visible = !sun;
            nightLabel.Visible = !sun;
            dayTime.Visible = !sun;
            nightTime.Visible = !sun;

            latLabel.Visible = sun;
            lngLabel.Visible = sun;
            latitude.Visible = sun;
            longitude.Visible = sun;

            configHintLabel.Text = sun ? "北纬 / 东经为正" : "24 小时制 (HH:mm)";
            UpdatePreview();
            LayoutControls();
        }

        private void OnInputEdited()
        {
            dayTime.HasError = false;
            nightTime.HasError = false;
            latitude.HasError = false;
            longitude.HasError = false;
            if (!String.IsNullOrEmpty(errorMessage))
            {
                errorMessage = null;
                errorBanner.Visible = false;
                previewBanner.Visible = true;
            }
            UpdatePreview();
            LayoutControls();
        }

        private void ClearError()
        {
            dayTime.HasError = false;
            nightTime.HasError = false;
            latitude.HasError = false;
            longitude.HasError = false;
            errorMessage = null;
            errorBanner.Visible = false;
            previewBanner.Visible = true;
        }

        private void ShowError(string message)
        {
            errorMessage = message;
            previewBanner.Visible = false;
            errorBanner.Visible = true;
            errorBanner.UpdateBanner(message, BannerKind.Error, currentTheme, fonts.Caption, dpiScale);
            LayoutControls();
        }

        private void UpdatePreview()
        {
            if (!String.IsNullOrEmpty(errorMessage))
            {
                previewBanner.Visible = false;
                errorBanner.Visible = true;
                errorBanner.UpdateBanner(errorMessage, BannerKind.Error, currentTheme, fonts.Caption, dpiScale);
                return;
            }

            errorBanner.Visible = false;
            previewBanner.Visible = true;

            if (IsSunMode)
            {
                double lat;
                double lng;
                if (!Settings.TryParseCoordinate(latitude.Text, -90.0, 90.0, out lat)
                    || !Settings.TryParseCoordinate(longitude.Text, -180.0, 180.0, out lng))
                {
                    previewBanner.UpdateBanner(
                        "请输入有效经纬度（纬度 -90～90，经度 -180～180）",
                        BannerKind.Error,
                        currentTheme,
                        fonts.Caption,
                        dpiScale);
                    return;
                }

                DailySchedule daily = SunTimes.GetDailySchedule(DateTime.Today, lat, lng, TimeZoneInfo.Local);
                if (daily.IsPolarDay)
                {
                    previewBanner.UpdateBanner("今日极昼（全天保持浅色）", BannerKind.Sun, currentTheme, fonts.Caption, dpiScale);
                }
                else if (daily.IsPolarNight)
                {
                    previewBanner.UpdateBanner("今日极夜（全天保持深色）", BannerKind.Sun, currentTheme, fonts.Caption, dpiScale);
                }
                else
                {
                    string text = String.Format(
                        CultureInfo.InvariantCulture,
                        "今日日出 {0} · 日落 {1}",
                        Settings.FormatClock(daily.Day.TimeOfDay),
                        Settings.FormatClock(daily.Night.TimeOfDay));
                    previewBanner.UpdateBanner(text, BannerKind.Sun, currentTheme, fonts.Caption, dpiScale);
                }
            }
            else
            {
                TimeSpan daySpan;
                TimeSpan nightSpan;
                if (!Settings.TryParseClock(dayTime.Text, out daySpan)
                    || !Settings.TryParseClock(nightTime.Text, out nightSpan))
                {
                    previewBanner.UpdateBanner(
                        "请按 HH:mm 格式输入时间（00:00–23:59）",
                        BannerKind.Error,
                        currentTheme,
                        fonts.Caption,
                        dpiScale);
                    return;
                }
                if (daySpan == nightSpan)
                {
                    previewBanner.UpdateBanner(
                        "日间与夜间开始时间不能相同",
                        BannerKind.Error,
                        currentTheme,
                        fonts.Caption,
                        dpiScale);
                    return;
                }

                string dayStr = Settings.FormatClock(daySpan);
                string nightStr = Settings.FormatClock(nightSpan);
                string text = daySpan < nightSpan
                    ? String.Format(CultureInfo.InvariantCulture, "浅色 {0} – {1} · 深色 {1} – 次日 {0}", dayStr, nightStr)
                    : String.Format(CultureInfo.InvariantCulture, "浅色 {0} – 次日 {1} · 深色 {1} – {0}", dayStr, nightStr);
                previewBanner.UpdateBanner(text, BannerKind.Clock, currentTheme, fonts.Caption, dpiScale);
            }
        }

        private void LayoutControls()
        {
            float s = dpiScale;
            int marginX = UiScale.Px(20, s);
            int marginTop = UiScale.Px(12, s);
            int marginBottom = UiScale.Px(18, s);
            int cardGap = UiScale.Px(12, s);
            int cardPadX = UiScale.Px(16, s);
            int cardPadY = UiScale.Px(14, s);

            int contentW = UiScale.Px(404, s);
            int formW = contentW + marginX * 2;
            int innerW = contentW - cardPadX * 2;

            int titleH = Math.Max(UiScale.Px(28, s), MeasureLineHeight(fonts.Title) + UiScale.Px(4, s));
            int sectionH = Math.Max(UiScale.Px(20, s), MeasureLineHeight(fonts.Section) + UiScale.Px(2, s));
            int bodyH = Math.Max(UiScale.Px(20, s), MeasureLineHeight(fonts.Body) + UiScale.Px(2, s));
            int captionH = Math.Max(UiScale.Px(18, s), MeasureLineHeight(fonts.Caption) + UiScale.Px(2, s));

            int y = marginTop;

            // Header row: title on left, status pill on right.
            Size badgeSize = statusBadge.ComputePreferredSize();
            statusBadge.Size = badgeSize;
            int headerH = Math.Max(titleH, badgeSize.Height);
            titleLabel.SetBounds(marginX, y + (headerH - titleH) / 2, contentW - badgeSize.Width - UiScale.Px(12, s), titleH);
            statusBadge.Location = new Point(marginX + contentW - badgeSize.Width, y + (headerH - badgeSize.Height) / 2);
            y += headerH + UiScale.Px(14, s);

            // Card 1: Mode switcher.
            int segH = Math.Max(UiScale.Px(40, s), bodyH + UiScale.Px(18, s));
            int modeCardH = cardPadY + sectionH + UiScale.Px(10, s) + segH + cardPadY;
            modeCard.SetBounds(marginX, y, contentW, modeCardH);
            modeHeaderLabel.SetBounds(cardPadX, cardPadY, innerW, sectionH);
            modeSegment.SetBounds(cardPadX, cardPadY + sectionH + UiScale.Px(10, s), innerW, segH);
            y += modeCardH + cardGap;

            // Card 2: Configuration parameters.
            int colGap = UiScale.Px(14, s);
            int colW = (innerW - colGap) / 2;
            int inputH = Math.Max(UiScale.Px(34, s), bodyH + UiScale.Px(12, s));
            int bannerH = Math.Max(UiScale.Px(32, s), captionH + UiScale.Px(12, s));

            int cy = cardPadY;
            int hintW = UiScale.Px(160, s);
            configHeaderLabel.SetBounds(cardPadX, cy, innerW - hintW - UiScale.Px(8, s), sectionH);
            configHintLabel.SetBounds(cardPadX + innerW - hintW, cy + (sectionH - captionH) / 2, hintW, captionH);
            cy += sectionH + UiScale.Px(12, s);

            int fieldLabelY = cy;
            int fieldBoxY = fieldLabelY + captionH + UiScale.Px(5, s);

            dayLabel.SetBounds(cardPadX, fieldLabelY, colW, captionH);
            nightLabel.SetBounds(cardPadX + colW + colGap, fieldLabelY, innerW - colW - colGap, captionH);
            dayTime.SetBounds(cardPadX, fieldBoxY, colW, inputH);
            nightTime.SetBounds(cardPadX + colW + colGap, fieldBoxY, innerW - colW - colGap, inputH);

            latLabel.SetBounds(cardPadX, fieldLabelY, colW, captionH);
            lngLabel.SetBounds(cardPadX + colW + colGap, fieldLabelY, innerW - colW - colGap, captionH);
            latitude.SetBounds(cardPadX, fieldBoxY, colW, inputH);
            longitude.SetBounds(cardPadX + colW + colGap, fieldBoxY, innerW - colW - colGap, inputH);

            cy = fieldBoxY + inputH + UiScale.Px(12, s);
            previewBanner.SetBounds(cardPadX, cy, innerW, bannerH);
            errorBanner.SetBounds(cardPadX, cy, innerW, bannerH);
            cy += bannerH;

            int configCardH = cy + cardPadY;
            configCard.SetBounds(marginX, y, contentW, configCardH);
            y += configCardH + cardGap;

            // Card 3: General (Startup toggle).
            int toggleW = UiScale.Px(50, s);
            int toggleH = UiScale.Px(28, s);
            int textColW = innerW - toggleW - UiScale.Px(14, s);
            int descGap = UiScale.Px(3, s);
            int textBlockH = bodyH + descGap + captionH;
            int generalContentH = Math.Max(textBlockH, toggleH);
            int generalCardH = cardPadY + generalContentH + cardPadY;

            generalCard.SetBounds(marginX, y, contentW, generalCardH);
            int textStartY = cardPadY + (generalContentH - textBlockH) / 2;
            startupTitleLabel.SetBounds(cardPadX, textStartY, textColW, bodyH);
            startupDescLabel.SetBounds(cardPadX, textStartY + bodyH + descGap, textColW, captionH);
            startupToggle.SetBounds(
                cardPadX + innerW - toggleW,
                cardPadY + (generalContentH - toggleH) / 2,
                toggleW,
                toggleH);
            y += generalCardH + UiScale.Px(16, s);

            // Footer: version on left, Cancel + Save on right.
            int btnW = UiScale.Px(88, s);
            int btnH = Math.Max(UiScale.Px(34, s), bodyH + UiScale.Px(12, s));
            int btnGap = UiScale.Px(10, s);

            okButton.SetBounds(marginX + contentW - btnW, y, btnW, btnH);
            cancelButton.SetBounds(okButton.Left - btnGap - btnW, y, btnW, btnH);
            versionLabel.SetBounds(marginX, y + (btnH - captionH) / 2, Math.Max(40, cancelButton.Left - marginX - UiScale.Px(12, s)), captionH);

            int formH = y + btnH + marginBottom;
            if (ClientSize.Width != formW || ClientSize.Height != formH)
            {
                ClientSize = new Size(formW, formH);
            }
        }

        private static int MeasureLineHeight(Font font)
        {
            Size sz = TextRenderer.MeasureText(
                "汉Ag",
                font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            return sz.Height;
        }

        private static string ReadAppVersion()
        {
            try
            {
                object[] attrs = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attrs != null && attrs.Length > 0)
                {
                    AssemblyInformationalVersionAttribute info = attrs[0] as AssemblyInformationalVersionAttribute;
                    if (info != null && !String.IsNullOrEmpty(info.InformationalVersion))
                    {
                        return info.InformationalVersion;
                    }
                }
            }
            catch { }
            return "0.2.0";
        }

        private void Save()
        {
            TimeSpan day = Settings.DefaultDay;
            TimeSpan night = Settings.DefaultNight;
            double lat = Settings.DefaultLatitude;
            double lng = Settings.DefaultLongitude;

            TimeSpan parsedDay = default(TimeSpan);
            TimeSpan parsedNight = default(TimeSpan);
            double parsedLat = 0.0;
            double parsedLng = 0.0;

            bool dayOk = Settings.TryParseClock(dayTime.Text, out parsedDay);
            bool nightOk = Settings.TryParseClock(nightTime.Text, out parsedNight);
            bool latOk = Settings.TryParseCoordinate(latitude.Text, -90.0, 90.0, out parsedLat);
            bool lngOk = Settings.TryParseCoordinate(longitude.Text, -180.0, 180.0, out parsedLng);

            if (!IsSunMode)
            {
                if (!dayOk || !nightOk)
                {
                    dayTime.HasError = !dayOk;
                    nightTime.HasError = !nightOk;
                    ShowError("请填写有效时间（HH:mm，00:00–23:59）");
                    if (!dayOk) dayTime.FocusInput();
                    else nightTime.FocusInput();
                    DialogResult = DialogResult.None;
                    return;
                }
                if (parsedDay == parsedNight)
                {
                    dayTime.HasError = true;
                    nightTime.HasError = true;
                    ShowError("日间与夜间开始时间不能相同");
                    nightTime.FocusInput();
                    DialogResult = DialogResult.None;
                    return;
                }
            }
            else if (!latOk || !lngOk)
            {
                latitude.HasError = !latOk;
                longitude.HasError = !lngOk;
                ShowError("请填写有效经纬度（纬度 -90～90，经度 -180～180）");
                if (!latOk) latitude.FocusInput();
                else longitude.FocusInput();
                DialogResult = DialogResult.None;
                return;
            }

            if (dayOk && nightOk && parsedDay != parsedNight)
            {
                day = parsedDay;
                night = parsedNight;
            }
            if (latOk && lngOk)
            {
                lat = parsedLat;
                lng = parsedLng;
            }

            Value = new Settings(
                IsSunMode,
                Settings.FormatClock(day),
                Settings.FormatClock(night),
                lat,
                lng,
                startupToggle.Checked);
        }
    }

    internal static class Startup
    {
        private const string RunKeyPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string ValueName = "AutoColor";

        private static string ExpectedCommand
        {
            get { return "\"" + Application.ExecutablePath + "\""; }
        }

        internal static bool IsEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    string current = key.GetValue(ValueName) as string;
                    return !String.IsNullOrEmpty(current);
                }
            }
            catch
            {
                return false;
            }
        }

        internal static void SetEnabled(bool enabled)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new IOException("无法打开注册表启动项。");
                if (enabled) key.SetValue(ValueName, ExpectedCommand, RegistryValueKind.String);
                else key.DeleteValue(ValueName, false);
            }
        }

        internal static void SyncPathIfEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    string current = key.GetValue(ValueName) as string;
                    if (String.IsNullOrEmpty(current)) return;
                    if (!String.Equals(current, ExpectedCommand, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(ValueName, ExpectedCommand, RegistryValueKind.String);
                    }
                }
            }
            catch { /* best-effort path sync */ }
        }
    }

    internal static class Theme
    {
        private const string PersonalizeKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";
        private const uint WmSettingChange = 0x001A;
        private const uint SmtoAbortIfHung = 0x0002;
        private static readonly IntPtr HwndBroadcast = new IntPtr(0xffff);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

        private sealed class Request
        {
            internal bool Light;
            internal bool Force;
            internal bool Repair;
            internal int DelayMs;
        }

        private static readonly object Sync = new object();
        private static Thread worker;
        private static Request pending;
        private static int generation;
        private static bool shuttingDown;

        internal static event Action StateChanged;

        internal static bool ReadIsLight()
        {
            try
            {
                int apps;
                int system;
                if (TryReadState(out apps, out system))
                {
                    if (apps == 0 || apps == 1) return apps == 1;
                    if (system == 0 || system == 1) return system == 1;
                }
            }
            catch { /* registry read failure: default to light */ }
            return true;
        }

        internal static bool GetEffectiveLight(bool fallbackLight)
        {
            try
            {
                int apps;
                int system;
                if (TryReadState(out apps, out system) && (apps == 0 || apps == 1) && apps == system)
                {
                    return apps == 1;
                }
            }
            catch { /* registry read failure: fall back to schedule */ }
            return fallbackLight;
        }

        internal static bool IsDesynced()
        {
            try
            {
                int apps;
                int system;
                return TryReadState(out apps, out system) && apps != system;
            }
            catch
            {
                return false;
            }
        }

        internal static void RequestApply(bool light, bool force, int delayMs)
        {
            Enqueue(new Request { Light = light, Force = force, Repair = false, DelayMs = delayMs });
        }

        internal static void RequestRepair(bool light)
        {
            Enqueue(new Request { Light = light, Force = true, Repair = true, DelayMs = 0 });
        }

        internal static void Shutdown()
        {
            Thread toJoin;
            lock (Sync)
            {
                shuttingDown = true;
                pending = null;
                generation++;
                toJoin = worker;
                Monitor.PulseAll(Sync);
            }
            if (toJoin != null && toJoin != Thread.CurrentThread)
            {
                try { toJoin.Join(1000); }
                catch { }
            }
        }

        private static void Enqueue(Request req)
        {
            lock (Sync)
            {
                if (shuttingDown) return;
                if (worker == null)
                {
                    worker = new Thread(WorkerLoop) { IsBackground = true, Name = "AutoColor.ThemeWorker" };
                    worker.Start();
                }
                pending = req;
                generation++;
                Monitor.PulseAll(Sync);
            }
        }

        private static void WorkerLoop()
        {
            while (true)
            {
                Request req;
                int myGen;
                lock (Sync)
                {
                    while (!shuttingDown && pending == null)
                    {
                        Monitor.Wait(Sync);
                    }
                    if (shuttingDown) return;
                    req = pending;
                    pending = null;
                    myGen = generation;
                }

                try
                {
                    if (req.DelayMs > 0 && WaitInterrupted(req.DelayMs, myGen)) continue;
                    Execute(req, myGen);
                }
                catch { /* registry or broadcast failure: keep worker alive */ }
            }
        }

        private static bool WaitInterrupted(int ms, int myGen)
        {
            if (ms <= 0) return IsCancelled(myGen);
            uint start = unchecked((uint)Environment.TickCount);
            uint duration = (uint)ms;
            lock (Sync)
            {
                while (!shuttingDown && generation == myGen)
                {
                    uint elapsed = unchecked((uint)Environment.TickCount - start);
                    if (elapsed >= duration) return false;
                    int remaining = (int)(duration - elapsed);
                    Monitor.Wait(Sync, remaining);
                }
                return true;
            }
        }

        private static bool IsCancelled(int myGen)
        {
            lock (Sync) { return shuttingDown || generation != myGen; }
        }

        private static bool IsShuttingDown()
        {
            lock (Sync) { return shuttingDown; }
        }

        private static void Execute(Request req, int myGen)
        {
            int target = req.Light ? 1 : 0;

            if (req.Repair)
            {
                int opposite = req.Light ? 0 : 1;
                WriteBoth(opposite);
                BroadcastImmersiveColorSet();
                if (WaitInterrupted(450, myGen))
                {
                    if (IsShuttingDown())
                    {
                        WriteBoth(target);
                    }
                    return;
                }
            }
            else if (!req.Force && IsInSync(req.Light))
            {
                return;
            }

            // Staged update avoids the Win11 explorer/XAML Islands race caused by
            // changing both Personalize keys with a single broadcast.
            WriteValue("SystemUsesLightTheme", target);
            BroadcastImmersiveColorSet();
            if (WaitInterrupted(180, myGen))
            {
                // Never leave SystemUsesLightTheme and AppsUseLightTheme mismatched on shutdown.
                if (IsShuttingDown())
                {
                    WriteValue("AppsUseLightTheme", target);
                }
                return;
            }

            WriteValue("AppsUseLightTheme", target);
            BroadcastImmersiveColorSet();
            NotifyStateChanged();
            if (WaitInterrupted(200, myGen)) return;

            if (!IsCancelled(myGen)) BroadcastImmersiveColorSet();
        }

        private static void NotifyStateChanged()
        {
            Action handler = StateChanged;
            if (handler == null) return;
            try { handler(); }
            catch { }
        }

        private static bool IsInSync(bool light)
        {
            int target = light ? 1 : 0;
            int apps;
            int system;
            return TryReadState(out apps, out system) && apps == target && system == target;
        }

        internal static bool TryReadState(out int apps, out int system)
        {
            apps = -1;
            system = -1;
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, false))
            {
                if (key == null) return false;
                object a = key.GetValue("AppsUseLightTheme");
                object s = key.GetValue("SystemUsesLightTheme");
                if (a is int) apps = (int)a;
                if (s is int) system = (int)s;
            }
            return apps != -1 && system != -1;
        }

        private static void WriteBoth(int value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(PersonalizeKey))
            {
                if (key == null) return;
                key.SetValue("SystemUsesLightTheme", value, RegistryValueKind.DWord);
                key.SetValue("AppsUseLightTheme", value, RegistryValueKind.DWord);
            }
        }

        private static void WriteValue(string name, int value)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(PersonalizeKey))
            {
                if (key == null) return;
                key.SetValue(name, value, RegistryValueKind.DWord);
            }
        }

        private static void BroadcastImmersiveColorSet()
        {
            UIntPtr result;
            SendMessageTimeout(HwndBroadcast, WmSettingChange, UIntPtr.Zero, "ImmersiveColorSet", SmtoAbortIfHung, 2000, out result);
        }
    }

    internal static class SunTimes
    {
        internal static DateTime GetSunrise(DateTime d, double lat, double lng)
        {
            return Calculate(d, lat, lng, true, TimeZoneInfo.Local);
        }

        internal static DateTime GetSunset(DateTime d, double lat, double lng)
        {
            return Calculate(d, lat, lng, false, TimeZoneInfo.Local);
        }

        internal static DailySchedule GetDailySchedule(DateTime date, double latitude, double longitude, TimeZoneInfo tz)
        {
            DateTime dayDate = date.Date;
            bool risePolarDay;
            bool risePolarNight;
            DateTime rise = CalculateCore(dayDate, latitude, longitude, true, tz, out risePolarDay, out risePolarNight);

            bool setPolarDay;
            bool setPolarNight;
            DateTime set = CalculateCore(dayDate, latitude, longitude, false, tz, out setPolarDay, out setPolarNight);

            bool anyPolarDay = risePolarDay || setPolarDay;
            bool anyPolarNight = risePolarNight || setPolarNight;
            if (anyPolarDay && !anyPolarNight)
            {
                return new DailySchedule(dayDate, dayDate.AddDays(1), true, false);
            }
            if (anyPolarNight && !anyPolarDay)
            {
                return new DailySchedule(dayDate, dayDate, false, true);
            }
            if (anyPolarDay && anyPolarNight)
            {
                if (setPolarDay)
                {
                    return new DailySchedule(dayDate, dayDate.AddDays(1), true, false);
                }
                return new DailySchedule(dayDate, dayDate, false, true);
            }
            return new DailySchedule(rise, set, false, false);
        }

        internal static DateTime Calculate(DateTime date, double latitude, double longitude, bool sunrise, TimeZoneInfo tz)
        {
            bool polarDay;
            bool polarNight;
            return CalculateCore(date.Date, latitude, longitude, sunrise, tz, out polarDay, out polarNight);
        }

        private static DateTime CalculateCore(
            DateTime date,
            double latitude,
            double longitude,
            bool sunrise,
            TimeZoneInfo tz,
            out bool isPolarDay,
            out bool isPolarNight)
        {
            isPolarDay = false;
            isPolarNight = false;

            if (!Settings.IsValidCoordinate(latitude, -90.0, 90.0) || !Settings.IsValidCoordinate(longitude, -180.0, 180.0))
            {
                return date.Add(sunrise ? Settings.DefaultDay : Settings.DefaultNight);
            }

            TimeZoneInfo zone = tz ?? TimeZoneInfo.Local;
            int n = date.DayOfYear;
            double lngHour = longitude / 15.0;
            double t = n + ((sunrise ? 6.0 : 18.0) - lngHour) / 24.0;
            double m = 0.9856 * t - 3.289;
            double l = Normalize(m + 1.916 * Math.Sin(Rad(m)) + 0.020 * Math.Sin(2.0 * Rad(m)) + 282.634, 360.0);
            double ra = Normalize(Deg(Math.Atan(0.91764 * Math.Tan(Rad(l)))), 360.0);
            double lq = Math.Floor(l / 90.0) * 90.0;
            double raq = Math.Floor(ra / 90.0) * 90.0;
            ra = (ra + lq - raq) / 15.0;

            double sinDec = 0.39782 * Math.Sin(Rad(l));
            double cosDec = Math.Cos(Math.Asin(sinDec));
            double denom = cosDec * Math.Cos(Rad(latitude));
            double cosH = Math.Abs(denom) < 1e-12
                ? Double.NaN
                : (Math.Cos(Rad(90.833)) - sinDec * Math.Sin(Rad(latitude))) / denom;

            if (Double.IsNaN(cosH) || Double.IsInfinity(cosH) || cosH > 1.0 || cosH < -1.0)
            {
                // No rise/set event: distinguish midnight sun (polar day) from polar night
                // by whether the sun stays above the horizon at local midnight.
                double sinAltMidnight = sinDec * Math.Sin(Rad(latitude)) - cosDec * Math.Cos(Rad(latitude));
                if (sinAltMidnight > Math.Sin(Rad(-0.833)))
                {
                    isPolarDay = true;
                    return sunrise ? date : date.AddDays(1);
                }
                isPolarNight = true;
                return date;
            }

            double h = sunrise ? 360.0 - Deg(Math.Acos(cosH)) : Deg(Math.Acos(cosH));
            h /= 15.0;
            double ut = Normalize(h + ra - 0.06571 * t - 6.622 - lngHour, 24.0);

            // Use a provisional noon offset, then refine with the offset at the event itself (DST).
            DateTime noon = DateTime.SpecifyKind(date.AddHours(12.0), DateTimeKind.Unspecified);
            double localHours = Normalize(ut + zone.GetUtcOffset(noon).TotalHours, 24.0);
            DateTime approx = DateTime.SpecifyKind(date.AddHours(localHours), DateTimeKind.Unspecified);
            double refinedHours = Normalize(ut + zone.GetUtcOffset(approx).TotalHours, 24.0);
            return date.AddHours(refinedHours);
        }

        private static double Rad(double v) { return v * Math.PI / 180.0; }
        private static double Deg(double v) { return v * 180.0 / Math.PI; }

        private static double Normalize(double v, double max)
        {
            v %= max;
            return v < 0.0 ? v + max : v;
        }
    }
}
