using System;
using System.Diagnostics;
using System.Drawing;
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
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]
[assembly: AssemblyInformationalVersion("0.2.0")]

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
            menu = new ContextMenuStrip();
            statusItem = new ToolStripMenuItem("状态：初始化中…") { Enabled = false };
            pauseItem = new ToolStripMenuItem("暂停自动切换") { CheckOnClick = true };

            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("立即切换为日间主题", null, delegate { ManualApply(true); });
            menu.Items.Add("立即切换为夜间主题", null, delegate { ManualApply(false); });
            menu.Items.Add("修复半色显示（重刷当前主题）", null, delegate { RepairCurrentTheme(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(pauseItem);
            menu.Items.Add("设置…", null, delegate { ShowSettings(); });
            menu.Items.Add("退出", null, delegate { Quit(); });

            pauseItem.CheckedChanged += delegate { OnPauseToggled(pauseItem.Checked); };
            menu.Opening += delegate { RefreshStatusUi(null); };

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
            using (SettingsForm form = new SettingsForm(current, icon))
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

    internal sealed class SettingsForm : Form
    {
        private const int DwmwaUseImmersiveDarkMode = 20;
        private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly RadioButton fixedMode = new RadioButton { Text = "按自定义时间", AutoSize = true };
        private readonly RadioButton sunMode = new RadioButton { Text = "跟随日出 / 日落", AutoSize = true };
        private readonly TextBox dayTime = new TextBox();
        private readonly TextBox nightTime = new TextBox();
        private readonly TextBox latitude = new TextBox();
        private readonly TextBox longitude = new TextBox();
        private readonly Label sunPreview = new Label { AutoSize = true, ForeColor = SystemColors.GrayText };
        private readonly CheckBox startup = new CheckBox { Text = "开机时自动启动（当前用户）", AutoSize = true };

        internal Settings Value { get; private set; }

        internal SettingsForm(Settings source, Icon formIcon)
        {
            SuspendLayout();
            try
            {
                Text = "Auto Color 设置";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                if (formIcon != null) Icon = formIcon;
                else ShowIcon = false;
                AutoScaleMode = AutoScaleMode.Font;
                AutoScaleDimensions = new SizeF(6f, 13f);
                Font = SystemFonts.MessageBoxFont;
                StartPosition = FormStartPosition.CenterScreen;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;

                fixedMode.Checked = !source.FollowSun;
                sunMode.Checked = source.FollowSun;
                startup.Checked = source.StartWithWindows;
                dayTime.Text = source.DayTime;
                nightTime.Text = source.NightTime;
                latitude.Text = source.Latitude.ToString(CultureInfo.InvariantCulture);
                longitude.Text = source.Longitude.ToString(CultureInfo.InvariantCulture);

                foreach (TextBox tb in new[] { dayTime, nightTime, latitude, longitude })
                {
                    tb.Width = 120;
                    tb.Anchor = AnchorStyles.Left;
                    tb.Margin = new Padding(0, 3, 0, 3);
                }

                TableLayoutPanel root = new TableLayoutPanel
                {
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 2,
                    Dock = DockStyle.Fill,
                    Padding = new Padding(16),
                    GrowStyle = TableLayoutPanelGrowStyle.AddRows
                };
                root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

                AddSpanRow(root, fixedMode, new Padding(0, 0, 0, 4));
                AddFieldRow(root, "日间主题开始（HH:mm）", dayTime);
                AddFieldRow(root, "夜间主题开始（HH:mm）", nightTime);
                AddSpanRow(root, sunMode, new Padding(0, 10, 0, 4));
                AddFieldRow(root, "纬度（北纬为正）", latitude);
                AddFieldRow(root, "经度（东经为正）", longitude);
                AddSpanRow(root, sunPreview, new Padding(18, 2, 0, 4));
                AddSpanRow(root, startup, new Padding(0, 10, 0, 0));

                FlowLayoutPanel buttons = new FlowLayoutPanel
                {
                    AutoSize = true,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    Anchor = AnchorStyles.Right,
                    Padding = new Padding(0, 12, 0, 0)
                };
                Button ok = new Button { Text = "保存", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(88, 30) };
                Button cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(88, 30) };
                buttons.Controls.Add(cancel);
                buttons.Controls.Add(ok);
                AddSpanRow(root, buttons, new Padding(0));

                Controls.Add(root);
                AcceptButton = ok;
                CancelButton = cancel;
                ok.Click += delegate { Save(); };
                fixedMode.CheckedChanged += delegate { UpdateMode(); };
                sunMode.CheckedChanged += delegate { UpdateMode(); };
                latitude.TextChanged += delegate { UpdateSunPreview(); };
                longitude.TextChanged += delegate { UpdateSunPreview(); };

                UpdateMode();
                UpdateSunPreview();
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                if (Theme.GetEffectiveLight(true)) return;
                int dark = 1;
                if (DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
                }
            }
            catch { /* unsupported OS or DWM unavailable */ }
        }

        private static void AddSpanRow(TableLayoutPanel table, Control control, Padding margin)
        {
            int row = table.RowCount++;
            control.Margin = margin;
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 2);
        }

        private static void AddFieldRow(TableLayoutPanel table, string labelText, Control field)
        {
            int row = table.RowCount++;
            Label label = new Label
            {
                Text = labelText,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(18, 6, 16, 4)
            };
            table.Controls.Add(label, 0, row);
            table.Controls.Add(field, 1, row);
        }

        private void UpdateMode()
        {
            dayTime.Enabled = nightTime.Enabled = fixedMode.Checked;
            latitude.Enabled = longitude.Enabled = sunMode.Checked;
            sunPreview.Enabled = sunMode.Checked;
        }

        private void UpdateSunPreview()
        {
            double lat;
            double lng;
            if (!Settings.TryParseCoordinate(latitude.Text, -90.0, 90.0, out lat)
                || !Settings.TryParseCoordinate(longitude.Text, -180.0, 180.0, out lng))
            {
                sunPreview.Text = "请输入有效经纬度（纬度 -90–90，经度 -180–180）";
                return;
            }

            DailySchedule daily = SunTimes.GetDailySchedule(DateTime.Today, lat, lng, TimeZoneInfo.Local);
            if (daily.IsPolarDay)
            {
                sunPreview.Text = "今日预计：极昼（全天日间）";
            }
            else if (daily.IsPolarNight)
            {
                sunPreview.Text = "今日预计：极夜（全天夜间）";
            }
            else
            {
                sunPreview.Text = String.Format(
                    CultureInfo.InvariantCulture,
                    "今日日出 {0} / 日落 {1}",
                    Settings.FormatClock(daily.Day.TimeOfDay),
                    Settings.FormatClock(daily.Night.TimeOfDay));
            }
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

            bool timesOk = Settings.TryParseClock(dayTime.Text, out parsedDay)
                && Settings.TryParseClock(nightTime.Text, out parsedNight);
            bool geoOk = Settings.TryParseCoordinate(latitude.Text, -90.0, 90.0, out parsedLat)
                && Settings.TryParseCoordinate(longitude.Text, -180.0, 180.0, out parsedLng);

            if (fixedMode.Checked)
            {
                if (!timesOk)
                {
                    MessageBox.Show("请填写有效时间（HH:mm，00:00–23:59）。", "Auto Color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                    return;
                }
                if (parsedDay == parsedNight)
                {
                    MessageBox.Show("日间与夜间开始时间不能相同。", "Auto Color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    DialogResult = DialogResult.None;
                    return;
                }
            }

            if (sunMode.Checked && !geoOk)
            {
                MessageBox.Show("请填写有效经纬度（纬度 -90–90，经度 -180–180）。", "Auto Color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                return;
            }

            if (timesOk && parsedDay != parsedNight)
            {
                day = parsedDay;
                night = parsedNight;
            }
            if (geoOk)
            {
                lat = parsedLat;
                lng = parsedLng;
            }

            Value = new Settings(
                sunMode.Checked,
                Settings.FormatClock(day),
                Settings.FormatClock(night),
                lat,
                lng,
                startup.Checked);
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
