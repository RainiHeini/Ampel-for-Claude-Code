// Ampel for Claude Code - taskbar helper.
//
// Shows one status pill per Claude Code session embedded in the Windows taskbar (falls back to
// notification area icons), flashes the taskbar button of a session's VS Code window and plays an
// optional sound when a session waits for input or finishes, and offers a settings window.
//
// Reads only the files the VS Code extension writes to <state dir>\windows. No network, no open
// ports. Exits on its own once no VS Code window reports anymore.
//
// Compiled at start by Windows PowerShell's Add-Type with the C# compiler that ships with
// .NET Framework 4.x (C# 5), so no executable is shipped or written to disk. Keep this file ASCII.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using W = System.Windows;
using WC = System.Windows.Controls;

namespace AmpelForClaudeCode
{
    public static class Program
    {
        public static void Run(string stateDir, string version)
        {
            Native.MakeDpiAware();
            bool createdNew;
            using (var mutex = new Mutex(true, "Local\\AmpelForClaudeCodeTray", out createdNew))
            {
                if (!createdNew) return;
                Application.EnableVisualStyles();
                var app = new App(stateDir, version);
                Application.ThreadException += (s, e) => app.Log("unhandled: " + e.Exception);
                app.Start();
                Application.Run();
            }
        }
    }

    // ---- Win32 ------------------------------------------------------------------------------

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO f);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string w);
        [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

        // Per-monitor DPI awareness: physical pixels on every monitor. The scaling factor is taken
        // from the taskbar itself, because a changed scaling only reaches the process-wide DPI after
        // signing out and in again.
        public static void MakeDpiAware()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; }   // PER_MONITOR_AWARE_V2
            catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        public static uint DpiOf(IntPtr h)
        {
            try { return GetDpiForWindow(h); }
            catch (EntryPointNotFoundException) { return 0; }
        }

        // Visible VS Code windows whose title contains the workspace name
        // (titles look like "file - <workspace> - Visual Studio Code")
        public static List<IntPtr> FindVsCodeWindows(string name)
        {
            var found = new List<IntPtr>();
            if (string.IsNullOrEmpty(name)) return found;
            var pids = new HashSet<uint>();
            foreach (var p in Process.GetProcessesByName("Code")) { pids.Add((uint)p.Id); p.Dispose(); }
            if (pids.Count == 0) return found;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!IsWindowVisible(h) || !pids.Contains(pid)) return true;
                var sb = new StringBuilder(512);
                GetWindowText(h, sb, 512);
                var t = sb.ToString();
                if (t.Contains(" - " + name + " - ") || t.StartsWith(name + " - ")) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static bool IsForeground(IntPtr h) { return GetForegroundWindow() == h; }

        // Bring a window to the front; Windows allows this because the user just clicked our bar
        public static bool Activate(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);   // SW_RESTORE
            return SetForegroundWindow(h);
        }

        // Flash count times; afterwards the button stays highlighted until the window is activated
        public static void Flash(IntPtr h, uint count) { CallFlash(h, 2, count); }   // FLASHW_TRAY
        public static void StopFlash(IntPtr h) { CallFlash(h, 0, 0); }               // FLASHW_STOP

        static void CallFlash(IntPtr h, uint flags, uint count)
        {
            var f = new FLASHWINFO();
            f.cbSize = (uint)Marshal.SizeOf(f);
            f.hwnd = h;
            f.dwFlags = flags;
            f.uCount = count;
            FlashWindowEx(ref f);
        }
    }

    // ---- Sound -------------------------------------------------------------------------------

    static class Sound
    {
        // Copy of a 16-bit PCM WAV with the samples scaled so the peak reaches targetPeak (0..1);
        // the Windows notification sounds are mastered very quietly. Other formats are returned unchanged.
        public static byte[] Normalize(byte[] wav, double targetPeak, double maxGain)
        {
            if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE") return wav;
            int pos = 12, tag = 0, bits = 0, dataPos = -1, dataLen = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = Encoding.ASCII.GetString(wav, pos, 4);
                int len = BitConverter.ToInt32(wav, pos + 4);
                if (len < 0) return wav;
                if (id == "fmt ") { tag = BitConverter.ToUInt16(wav, pos + 8); bits = BitConverter.ToUInt16(wav, pos + 22); }
                else if (id == "data") { dataPos = pos + 8; dataLen = Math.Min(len, wav.Length - dataPos); break; }
                pos += 8 + len + (len & 1);
            }
            if ((tag != 1 && tag != 0xFFFE) || bits != 16 || dataPos < 0) return wav;
            int peak = 1;
            for (int i = dataPos; i + 1 < dataPos + dataLen; i += 2)
            {
                int s = Math.Abs((int)BitConverter.ToInt16(wav, i));
                if (s > peak) peak = s;
            }
            double gain = Math.Min(maxGain, targetPeak * 32767.0 / peak);
            if (Math.Abs(gain - 1) < 0.01) return wav;
            var result = (byte[])wav.Clone();
            for (int i = dataPos; i + 1 < dataPos + dataLen; i += 2)
            {
                int s = (int)Math.Round(BitConverter.ToInt16(wav, i) * gain);
                if (s > 32767) s = 32767; else if (s < -32768) s = -32768;
                result[i] = (byte)(s & 0xFF);
                result[i + 1] = (byte)((s >> 8) & 0xFF);
            }
            return result;
        }

        public static string MediaDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media"); } }

        // Defaults: a noticeable sound for "waiting for you", a subtle one for "finished"
        public static string DefaultFile(string kind)
        {
            return Path.Combine(MediaDir, kind == "waiting" ? "Windows Notify Messaging.wav" : "Windows Notify System Generic.wav");
        }
    }

    // ---- Windows notifications ------------------------------------------------------------------

    // Windows toast notifications through the PowerShell this helper runs in (the WinRT projection of
    // Windows PowerShell), so no extra assemblies are needed. They show "Windows PowerShell" as sender.
    static class Toast
    {
        const string AppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";
        const string Script = @"param($xml, $appId)
[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
$doc = New-Object Windows.Data.Xml.Dom.XmlDocument
$doc.LoadXml($xml)
[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show([Windows.UI.Notifications.ToastNotification]::new($doc))";

        static string Esc(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }

        public static void Show(string title, IEnumerable<string> lines, Action<string> log)
        {
            var xml = "<toast><visual><binding template=\"ToastGeneric\"><text>" + Esc(title) + "</text>"
                + string.Concat(lines.Take(2).Select(l => "<text>" + Esc(l) + "</text>")) + "</binding></visual></toast>";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (var ps = System.Management.Automation.PowerShell.Create())
                    {
                        ps.AddScript(Script).AddArgument(xml).AddArgument(AppId);
                        ps.Invoke();
                        if (ps.HadErrors) log("notification failed: " + ps.Streams.Error[0]);
                    }
                }
                catch (Exception ex) { log("notification failed: " + ex.Message); }
            });
        }
    }

    // ---- Data --------------------------------------------------------------------------------

    class Session
    {
        public string Key, Host, Short, Cwd, Status;
        public string Name;    // name the user gave the session (/rename), "" if none
        public string Title;   // Claude's name for the conversation, also a generated one
        public long Since;
        public long DataAt;   // when the status was read (older for remote sessions of a sleeping window)
    }

    class WindowInfo
    {
        public string Title;
        public HashSet<string> Own;
    }

    class Settings
    {
        // Names on the bar
        public const int NamesAutomatic = 0;          // the session's own name, otherwise the window name
        public const int NamesWindow = 1;             // always the window name
        public const int NamesWindowAndSession = 2;   // window name, then the session's own name
        public const int NamesTitle = 3;              // the conversation title, otherwise the window name

        public int Rows;                    // 0 = automatic, otherwise 1-3
        public int Width;                   // 0 = automatic, otherwise maximum width in px
        public int Names;                   // NamesAutomatic, NamesWindow, NamesWindowAndSession, NamesTitle
        public bool FlashWaiting = true;    // flash the window's taskbar button when a session waits for input
        public bool FlashDone = true;       // ... when a session finishes
        public bool SoundWaiting;           // play a sound when a session waits for input
        public bool SoundDone;              // ... when a session finishes
        public bool SoundInFront;           // also when the session's window is in front
        public bool NotifyWaiting;          // Windows notification when a session waits for input
        public bool NotifyDone;             // ... when a session finishes
        public bool NotifyInFront;          // also when the session's window is in front
        public bool PulseUnseen = true;     // pulse finished sessions until their window was opened
        public bool PulseInFront;           // also pulse briefly when the window is in front
        public int PulseInFrontSeconds = 10;
        public int VolumeWaiting = 100;     // 0-100 % of the normalized level
        public int VolumeDone = 100;
        public string SoundFileWaiting = "";   // "" = default sound
        public string SoundFileDone = "";
        public List<string> Muted = new List<string>();   // sessions ("host|name") without alerts

        static bool B(Dictionary<string, object> d, string k, bool def) { object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : def; }
        static int I(Dictionary<string, object> d, string k, int def) { object v; return d.TryGetValue(k, out v) && v is int ? (int)v : def; }
        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v is string ? (string)v : ""; }

        public static Settings Load(string path)
        {
            var s = new Settings();
            try
            {
                var d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
                if (d == null) return s;
                s.Rows = I(d, "rows", 0);
                s.Width = I(d, "width", 0);
                s.Names = Math.Max(0, Math.Min(3, I(d, "names", 0)));
                s.FlashWaiting = B(d, "flashWaiting", true);
                s.FlashDone = B(d, "flashDone", true);
                s.SoundWaiting = B(d, "soundWaiting", false);
                s.SoundDone = B(d, "soundDone", false);
                s.SoundInFront = B(d, "soundInFront", false);
                s.NotifyWaiting = B(d, "notifyWaiting", false);
                s.NotifyDone = B(d, "notifyDone", false);
                s.NotifyInFront = B(d, "notifyInFront", false);
                s.PulseUnseen = B(d, "pulseUnseen", true);
                s.PulseInFront = B(d, "pulseInFront", false);
                s.PulseInFrontSeconds = Math.Max(1, Math.Min(300, I(d, "pulseInFrontSeconds", 10)));
                s.VolumeWaiting = Math.Max(0, Math.Min(100, I(d, "volumeWaiting", 100)));
                s.VolumeDone = Math.Max(0, Math.Min(100, I(d, "volumeDone", 100)));
                s.SoundFileWaiting = S(d, "soundFileWaiting");
                s.SoundFileDone = S(d, "soundFileDone");
                object m;
                if (d.TryGetValue("muted", out m) && m is object[]) s.Muted = ((object[])m).Select(x => Convert.ToString(x)).ToList();
            }
            catch { }
            return s;
        }

        public void Save(string path)
        {
            var d = new Dictionary<string, object>();
            d["rows"] = Rows; d["width"] = Width; d["names"] = Names;
            d["flashWaiting"] = FlashWaiting; d["flashDone"] = FlashDone;
            d["soundWaiting"] = SoundWaiting; d["soundDone"] = SoundDone; d["soundInFront"] = SoundInFront; d["notifyWaiting"] = NotifyWaiting; d["notifyDone"] = NotifyDone; d["notifyInFront"] = NotifyInFront; d["pulseUnseen"] = PulseUnseen; d["pulseInFront"] = PulseInFront; d["pulseInFrontSeconds"] = PulseInFrontSeconds;
            d["volumeWaiting"] = VolumeWaiting; d["volumeDone"] = VolumeDone;
            d["soundFileWaiting"] = SoundFileWaiting; d["soundFileDone"] = SoundFileDone;
            d["muted"] = Muted;
            try { File.WriteAllText(path, new JavaScriptSerializer().Serialize(d)); } catch { }
        }
    }

    // ---- UI building blocks ----------------------------------------------------------------------

    // The bar: a borderless window that gets embedded into the taskbar
    class BarForm : Form
    {
        public BarForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // Double buffering, otherwise the bar flickers on every change
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }
    }

    // Menu renderer that draws check marks and submenu arrows in the current scaling; the built-in
    // ones are sized for the DPI at sign-in and look tiny after the scaling was changed
    class MenuRenderer : ToolStripProfessionalRenderer
    {
        public float Scale = 1f;

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ArrowRectangle;
            float s = 3.5f * Scale, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (var b = new SolidBrush(e.ArrowColor))
                g.FillPolygon(b, new[] { new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s) });
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using (var bg = new SolidBrush(ProfessionalColors.CheckBackground)) g.FillRectangle(bg, r);
            using (var pen = new Pen(Color.Black, 1.6f * Scale))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {
                    new PointF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.52f),
                    new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.70f),
                    new PointF(r.X + r.Width * 0.76f, r.Y + r.Height * 0.32f) });
            }
        }
    }

    class Slot { public NotifyIcon Icon; public string Key, Look, Tip; }
    class Entry { public string Full, Status, Key, Id; }
    class Cell { public string Id, Key, Status, Text; public Rectangle Chip, Square; public PointF TextAt; }

    class Grid
    {
        public int Rows, Cols, RowH, Sq, Pad, Gap, Width, Height, M;
        public int[] ColW;
        public Font Font;
        public float TextH;
        public string[] Texts;
        public bool Full;
    }

    // ---- The helper ----------------------------------------------------------------------------

    class App
    {
        const int FreshMs = 10000;    // a window file counts as current
        const int GraceMs = 6000;     // a session missing from all window files is kept this long (remote read hiccups)
        const int StaleMs = 300000;   // a window file gets cleaned up
        const int IdleExitSec = 30;   // seconds without a current window -> exit
        const int MaxSlots = 8;       // fixed icon slots; Windows remembers visibility per slot

        static readonly Dictionary<string, int> Rank = new Dictionary<string, int> { { "waiting", 3 }, { "busy", 2 }, { "idle", 1 } };
        static readonly Dictionary<string, string> Label = new Dictionary<string, string> { { "waiting", "waiting" }, { "busy", "working" }, { "idle", "idle" } };
        static readonly Dictionary<string, Color> Colors = new Dictionary<string, Color> {
            { "waiting", Color.FromArgb(245, 180, 0) }, { "busy", Color.FromArgb(224, 64, 64) },
            { "idle", Color.FromArgb(48, 176, 80) }, { "none", Color.FromArgb(140, 140, 140) },
            { "dim", Color.FromArgb(24, 88, 40) } };

        // Size of one row (at 100 % scaling) depending on the number of rows; the taskbar is 48 px high
        static readonly int[] RowH = { 0, 30, 20, 14 };
        static readonly double[] RowFont = { 0, 9.0, 8.0, 6.5 };
        static readonly int[] RowSq = { 0, 11, 9, 7 };
        static readonly int[] RowPad = { 0, 10, 7, 5 };
        static readonly int[] RowGap = { 0, 6, 5, 4 };

        readonly string stateDir, windowsDir, pidFile, versionFile, pausedFile, orderFile, settingsFile, openSettingsFile, version;
        readonly string logFile = Environment.GetEnvironmentVariable("AMPEL_LOG");
        readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public Settings Settings;
        List<string> order = new List<string>();

        // Sessions
        public List<Session> Sessions = new List<Session>();
        List<WindowInfo> windows = new List<WindowInfo>();
        Dictionary<string, Session> lastByKey = new Dictionary<string, Session>();
        readonly Dictionary<string, long> seenAt = new Dictionary<string, long>();
        // Window files that reported a session in the previous tick
        Dictionary<string, List<string>> reportedBy = new Dictionary<string, List<string>>();
        // Last known window name per session, so the label does not fall back to the folder
        // name while its window is closing or not reporting
        readonly Dictionary<string, string> knownNames = new Dictionary<string, string>();
        readonly Dictionary<string, Dictionary<string, object>> fileCache = new Dictionary<string, Dictionary<string, object>>();
        Dictionary<string, string> prev;
        DateTime lastSeen = DateTime.Now;
        readonly DateTime started = DateTime.Now;

        // UI
        System.Windows.Forms.Timer timer;
        BarForm bar;
        ToolTip barToolTip;
        ContextMenuStrip menu;
        readonly MenuRenderer renderer = new MenuRenderer();
        readonly List<Slot> slots = new List<Slot>();
        readonly Dictionary<string, Icon> iconCache = new Dictionary<string, Icon>();
        readonly Dictionary<double, Font> fonts = new Dictionary<double, Font>();
        readonly Dictionary<string, SoundPlayer> players = new Dictionary<string, SoundPlayer>();
        SettingsWindow settingsWindow;
        // Finished sessions whose square pulses: until their window is opened (DateTime.MaxValue) or,
        // if they finished while their window was in front, until the given time
        readonly Dictionary<string, DateTime> unseen = new Dictionary<string, DateTime>();
        System.Windows.Forms.Timer pulseTimer;

        bool useBar, barShown;
        IntPtr barTray = IntPtr.Zero;
        List<Cell> barItems = new List<Cell>();
        Grid barGrid;
        string barTip, barLook;
        int zTick;
        public double UiScale = 1.0;
        volatile int appsRight;
        string dragId; Point dragStart; bool dragActive;
        int resizeRight = -1;
        string menuTarget;

        // Theme colors of the bar
        Color keyColor, chipColor, lineColor, textColor;

        public App(string stateDir, string version)
        {
            this.stateDir = stateDir;
            this.version = version;
            windowsDir = Path.Combine(stateDir, "windows");
            pidFile = Path.Combine(stateDir, "helper.pid");
            versionFile = Path.Combine(stateDir, "helper.version");
            pausedFile = Path.Combine(stateDir, "paused");
            orderFile = Path.Combine(stateDir, "order.json");
            settingsFile = Path.Combine(stateDir, "settings.json");
            openSettingsFile = Path.Combine(stateDir, "open-settings");
        }

        public void Log(string msg)
        {
            if (string.IsNullOrEmpty(logFile)) return;
            try { File.AppendAllText(logFile, DateTime.Now.ToString("HH:mm:ss") + " " + msg + Environment.NewLine); } catch { }
        }

        public void Start()
        {
            Directory.CreateDirectory(windowsDir);
            File.WriteAllText(versionFile, version);
            File.WriteAllText(pidFile, Process.GetCurrentProcess().Id.ToString());
            Settings = Settings.Load(settingsFile);
            LoadOrder();

            bool light = false;
            try { light = Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0)) == 1; } catch { }
            keyColor = light ? Color.FromArgb(238, 238, 237) : Color.FromArgb(33, 33, 31);
            chipColor = light ? Color.FromArgb(218, 218, 218) : Color.FromArgb(58, 58, 58);
            lineColor = light ? Color.FromArgb(190, 190, 190) : Color.FromArgb(85, 85, 85);
            textColor = light ? Color.Black : Color.White;

            menu = new ContextMenuStrip();
            menu.Renderer = renderer;
            menu.Opening += (s, e) => BuildMenu(e);
            CreateSlots();
            CreateBar();
            StartAppsWatcher();
            useBar = ConnectBar();

            // Repaints the bar about 20 times per second while a session pulses
            pulseTimer = new System.Windows.Forms.Timer();
            pulseTimer.Interval = 50;
            pulseTimer.Tick += (s, e) => { if (barShown) bar.Invalidate(); };

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1000;
            timer.Tick += (s, e) => Tick();
            timer.Start();
            Log("started " + version + (useBar ? " (taskbar bar)" : " (icons)"));
        }

        void Stop()
        {
            timer.Stop();
            pulseTimer.Stop();
            foreach (var slot in slots) { slot.Icon.Visible = false; slot.Icon.Dispose(); }
            bar.Dispose();
            if (settingsWindow != null) settingsWindow.Close();
            TryDelete(pidFile);
            Application.ExitThread();
        }

        static void TryDelete(string path) { try { File.Delete(path); } catch { } }

        // ---- Settings and order --------------------------------------------------------------

        void LoadOrder()
        {
            try
            {
                var arr = json.DeserializeObject(File.ReadAllText(orderFile)) as object[];
                if (arr != null)
                    order = arr.Select(x => Regex.Replace(Convert.ToString(x), @"^lokal\|", "local|"))
                               .Where(x => x.Split('|').Length == 2).Distinct().ToList();
            }
            catch { }
        }

        void SaveOrder()
        {
            order = order.Distinct().ToList();
            if (order.Count > 200) order = order.Skip(order.Count - 200).ToList();
            try { File.WriteAllText(orderFile, json.Serialize(order)); } catch { }
        }

        // Called by the settings window after every change
        public void SettingsChanged()
        {
            Settings.Save(settingsFile);
            players.Clear();
            barLook = null;
            UpdateBar(Sessions);
        }

        // Sessions for the settings window: current ones plus muted ones that are not running
        public List<KeyValuePair<string, string>> KnownSessions()
        {
            var list = new List<KeyValuePair<string, string>>();
            var seen = new HashSet<string>();
            foreach (var s in Sessions.OrderBy(x => order.IndexOf(OrderId(x))))
            {
                var id = OrderId(s);
                if (seen.Add(id)) list.Add(new KeyValuePair<string, string>(id, FullName(s) + " (" + s.Host + ")"));
            }
            foreach (var id in Settings.Muted)
            {
                if (!seen.Add(id)) continue;
                var p = id.Split(new[] { '|' }, 2);
                list.Add(new KeyValuePair<string, string>(id, (p.Length == 2 ? p[1] + " (" + p[0] + ")" : id) + " - not running"));
            }
            return list;
        }

        public void ResetWidth() { Settings.Width = 0; SettingsChanged(); }

        // ---- Reading the window files ------------------------------------------------------------

        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds; }

        // Extension versions before 0.7.0 called the local machine "lokal"
        static string CurrentKey(string key) { return Regex.Replace(key ?? "", @"^lokal\|", "local|"); }

        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
        static long Num(Dictionary<string, object> d, string k) { object v; try { return d.TryGetValue(k, out v) && v != null ? Convert.ToInt64(v) : 0; } catch { return 0; } }

        List<Session> ReadSessions()
        {
            long now = Now();
            var byKey = new Dictionary<string, Session>();
            var reporters = new Dictionary<string, List<string>>();
            var wins = new List<WindowInfo>();
            string[] files;
            try { files = Directory.GetFiles(windowsDir, "*.json"); } catch { files = new string[0]; }
            foreach (var f in files)
            {
                try
                {
                    var parsed = json.DeserializeObject(File.ReadAllText(f)) as Dictionary<string, object>;
                    if (parsed != null) fileCache[f] = parsed;
                }
                catch { }   // being written - use the last valid content
                Dictionary<string, object> w;
                if (!fileCache.TryGetValue(f, out w)) continue;
                long age = now - Num(w, "updated");
                if (age > StaleMs) { TryDelete(f); fileCache.Remove(f); continue; }
                if (age > FreshMs) continue;
                lastSeen = DateTime.Now;

                var title = Str(w, "title");
                object ownObj;
                if (title != "")
                {
                    var own = new HashSet<string>();
                    if (w.TryGetValue("own", out ownObj) && ownObj is object[])
                        foreach (var k in (object[])ownObj) own.Add(CurrentKey(Convert.ToString(k)));
                    wins.Add(new WindowInfo { Title = title, Own = own });
                }
                // Remote sessions of this window were read at remoteAt (0 = local window or not yet read)
                long remoteAt = Num(w, "remoteAt");
                object sessObj;
                if (!w.TryGetValue("sessions", out sessObj) || !(sessObj is object[])) continue;
                foreach (var o in (object[])sessObj)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null || Str(d, "key") == "") continue;
                    var s = new Session
                    {
                        Key = CurrentKey(Str(d, "key")), Host = Str(d, "host"), Short = Str(d, "short"),
                        Name = Str(d, "name"), Cwd = Str(d, "cwd"), Status = Str(d, "status"), Since = Num(d, "since")
                    };
                    // Extensions before 0.21.0 send no title
                    s.Title = d.ContainsKey("title") ? Str(d, "title") : s.Name;
                    if (s.Host == "lokal") s.Host = "local";
                    s.DataAt = s.Host != "local" && remoteAt > 0 ? remoteAt : now;
                    List<string> reportingFiles;
                    if (!reporters.TryGetValue(s.Key, out reportingFiles)) reporters[s.Key] = reportingFiles = new List<string>();
                    reportingFiles.Add(f);
                    Session old;
                    if (byKey.TryGetValue(s.Key, out old)) s.DataAt = Math.Max(s.DataAt, old.DataAt);
                    if (old == null || s.Since > old.Since || (s.Since == old.Since && s.DataAt >= old.DataAt)) byKey[s.Key] = s;
                }
            }
            windows = wins;

            // Keep sessions that vanished only briefly (e.g. a file was being written), but not those
            // whose window was closed: then the window file that reported them is gone
            foreach (var k in byKey.Keys) seenAt[k] = now;
            foreach (var kv in lastByKey)
            {
                long t;
                List<string> lastFiles;
                bool windowGone = reportedBy.TryGetValue(kv.Key, out lastFiles) && !lastFiles.Any(File.Exists);
                if (!byKey.ContainsKey(kv.Key) && !windowGone && seenAt.TryGetValue(kv.Key, out t) && now - t < GraceMs) byKey[kv.Key] = kv.Value;
            }
            reportedBy = reporters;
            foreach (var k in seenAt.Keys.ToList()) if (now - seenAt[k] >= GraceMs) seenAt.Remove(k);
            lastByKey = byKey;
            return byKey.Values.ToList();
        }

        // Name on the bar, depending on the "Names" setting
        public string DisplayName(Session s)
        {
            var window = WindowName(s);
            var own = SessionName(s);
            if (own == "" || own == window) return window;
            switch (Settings.Names)
            {
                case Settings.NamesWindow: return window;
                case Settings.NamesWindowAndSession: return window + " \u00B7 " + own;
                default: return own;
            }
        }

        // Window and session name, for tooltips, the menu, notifications and the settings window
        public string FullName(Session s)
        {
            var window = WindowName(s);
            var own = SessionName(s);
            return own == "" || own == window ? window : window + " \u00B7 " + own;
        }

        // The session's own name: the one the user gave it, or with "Conversation title" also the
        // title Claude generated
        string SessionName(Session s)
        {
            if (Settings.Names == Settings.NamesTitle && !string.IsNullOrEmpty(s.Title)) return s.Title;
            return s.Name ?? "";
        }

        // The workspace name of the session's VS Code window
        // ("project (Workspace) [SSH: server]" -> "project"), otherwise its folder name
        public string WindowName(Session s)
        {
            foreach (var w in windows)
                if (w.Own.Contains(s.Key))
                    return knownNames[s.Key] = Regex.Replace(Regex.Replace(w.Title, @"\s*\[[^\]]*\]$", ""), @"\s*\(Workspace\)$", "");
            string known;
            if (knownNames.TryGetValue(s.Key, out known)) return known;
            var leaf = Leaf(s.Cwd);
            return leaf != "" ? leaf : s.Host;
        }

        static string Leaf(string path)
        {
            var parts = (path ?? "").Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[parts.Length - 1] : "";
        }

        // Order and alert settings are remembered per "host|window name", plus the name the user gave
        // the session (survives Claude restarts). Not per displayed name: that changes with the
        // "Names" setting and with generated conversation titles.
        public string OrderId(Session s)
        {
            return s.Host + "|" + WindowName(s) + (string.IsNullOrEmpty(s.Name) ? "" : " \u00B7 " + s.Name);
        }

        // ---- Formatting ----------------------------------------------------------------------

        static int RankOf(string status) { int r; return status != null && Rank.TryGetValue(status, out r) ? r : 0; }
        static string LabelOf(string status) { string l; return status != null && Label.TryGetValue(status, out l) ? l : status; }
        static Color ColorOf(string status) { Color c; return status != null && Colors.TryGetValue(status, out c) ? c : Colors["none"]; }

        static string FormatAge(long since)
        {
            long min = (Now() - since) / 60000;
            if (min < 1) return "just now";
            if (min < 60) return "for " + min + " min";
            return "for " + (min / 60) + " h " + (min % 60) + " min";
        }

        // " (status from 5 min ago, window inactive)" when a remote status could not be read for a while
        static string StaleNote(Session s)
        {
            long age = Now() - s.DataAt;
            if (s.DataAt <= 0 || age < 60000) return "";
            return " (status from " + (age / 60000) + " min ago, window inactive)";
        }

        // Shorten to max characters with an ellipsis; 0 = no text, only the colored square
        static string LimitText(string text, int max)
        {
            if (max < 1) return "";
            if (text.Length <= max) return text;
            return text.Substring(0, Math.Max(1, max - 1)) + "\u2026";
        }

        // Fonts in pixels (points already multiplied by the scaling factor), independent of the process DPI
        public Font BarFont(double points)
        {
            double key = Math.Round(points, 2);
            Font f;
            if (!fonts.TryGetValue(key, out f))
            {
                f = new Font("Segoe UI", (float)(points * 96 / 72), FontStyle.Regular, GraphicsUnit.Pixel);
                fonts[key] = f;
            }
            return f;
        }

        static GraphicsPath RoundedRect(Rectangle r, int d)
        {
            d = Math.Max(2, Math.Min(d, Math.Min(r.Width, r.Height)));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---- Fallback: icons in the notification area ---------------------------------------

        // Colored rounded square with a host abbreviation (1-3 characters)
        Icon IconOf(string status, string shortText)
        {
            if (status == null || !Colors.ContainsKey(status)) status = "none";
            string id = status + "|" + shortText;
            Icon icon;
            if (iconCache.TryGetValue(id, out icon)) return icon;
            var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (var b = new SolidBrush(Colors[status])) g.FillPath(b, RoundedRect(new Rectangle(0, 0, 31, 31), 8));
                if (!string.IsNullOrEmpty(shortText))
                {
                    float size = shortText.Length == 1 ? 28 : shortText.Length == 2 ? 21 : 15;
                    using (var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var tb = new SolidBrush(status == "waiting" ? Color.Black : Color.White))
                    using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(shortText, font, tb, new RectangleF(-2, 1, 36, 32), fmt);
                }
            }
            icon = Icon.FromHandle(bmp.GetHicon());
            iconCache[id] = icon;
            return icon;
        }

        void CreateSlots()
        {
            var showMenu = typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            for (int i = 0; i < MaxSlots; i++)
            {
                var icon = new NotifyIcon { Icon = IconOf("none", ""), Text = "Ampel for Claude Code", ContextMenuStrip = menu };
                // Left click shows the same menu as right click
                icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left && showMenu != null) showMenu.Invoke(s, null); };
                slots.Add(new Slot { Icon = icon });
            }
        }

        // Icon tooltip, max. 63 characters: "debian: idle, for 5 min" + line break + folder
        string IconTip(Session s)
        {
            string line = DisplayName(s) + ": " + LabelOf(s.Status) + ", " + FormatAge(s.Since);
            if (line.Length > 63) return line.Substring(0, 63);
            int room = 63 - line.Length - 1;
            string cwd = s.Host + ":" + s.Cwd;
            if (room < 8) return line;
            if (cwd.Length > room) cwd = "..." + cwd.Substring(cwd.Length - (room - 3));
            return line + "\n" + cwd;
        }

        // Each session keeps its slot while it runs; new sessions take the first free one.
        // The icons are only visible while the taskbar bar is not shown.
        void UpdateSlots(List<Session> list)
        {
            var byKey = list.ToDictionary(s => s.Key);
            foreach (var slot in slots) if (slot.Key != null && !byKey.ContainsKey(slot.Key)) slot.Key = null;
            foreach (var s in list.OrderBy(x => x.Host).ThenBy(x => x.Cwd))
            {
                if (slots.Any(x => x.Key == s.Key)) continue;
                var free = slots.FirstOrDefault(x => x.Key == null);
                if (free != null) free.Key = s.Key;
            }
            bool any = false;
            foreach (var slot in slots)
            {
                if (slot.Key == null) continue;
                var s = byKey[slot.Key];
                bool blinkOff = unseen.ContainsKey(s.Key) && DateTime.Now.Second % 2 == 0;
                SetSlot(slot, blinkOff ? "dim" : s.Status, s.Short, IconTip(s));
                any = true;
            }
            // Without sessions, slot 1 stays visible in gray so the menu and "Quit" remain reachable
            if (!any) SetSlot(slots[0], "none", "", "Ampel: no Claude Code session");
            foreach (var slot in slots)
            {
                bool visible = !barShown && (slot.Key != null || (!any && slot == slots[0]));
                if (slot.Icon.Visible != visible) slot.Icon.Visible = visible;
            }
        }

        void SetSlot(Slot slot, string status, string shortText, string tip)
        {
            string look = status + "|" + shortText;
            if (slot.Look != look) { slot.Icon.Icon = IconOf(status, shortText); slot.Look = look; }
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            if (slot.Tip != tip) { slot.Icon.Text = tip; slot.Tip = tip; }
        }

        // ---- Bar embedded in the taskbar ------------------------------------------------------
        // Like TrafficMonitor: a child window of the taskbar. On Windows 11 it must be layered
        // (WS_EX_LAYERED), otherwise the taskbar's XAML surface covers it. Transparent pixels then do
        // not show the taskbar's acrylic surface but the plain background beneath it, so the window is
        // exactly as large as the pill with the sessions; only its rounded corners are color-keyed.
        //
        // Layout: a grid filled row by row in the user's order, 1-3 rows, columns as wide as their
        // widest cell. It must fit between the last app button and the notification area (and into
        // the width the user dragged it to); names are shortened until it does. If not even the
        // colored squares fit, the bar shows one count per status; if that does not fit either, the
        // notification area icons are used.

        void CreateBar()
        {
            bar = new BarForm();
            bar.BackColor = keyColor;
            barToolTip = new ToolTip { ShowAlways = true };
            bar.Paint += (s, e) => PaintBar(e.Graphics);
            bar.MouseDown += (s, e) => BarMouseDown(e);
            bar.MouseMove += (s, e) => BarMouseMove(e);
            bar.MouseUp += (s, e) => BarMouseUp(e);
        }

        bool ConnectBar()
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPEL_ICONS"))) return false;   // force icons
            var tray = Native.FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero) return false;
            var h = bar.Handle;
            int style = Native.GetWindowLong(h, -16);
            Native.SetWindowLong(h, -16, (style | 0x40000000) & ~unchecked((int)0x80000000));   // WS_CHILD instead of WS_POPUP
            Native.SetParent(h, tray);
            if (Native.GetParent(h) != tray) return false;
            Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x80000);              // WS_EX_LAYERED
            uint key = (uint)(keyColor.R | (keyColor.G << 8) | (keyColor.B << 16));
            if (!Native.SetLayeredWindowAttributes(h, key, 0, 1)) return false;                  // LWA_COLORKEY
            barTray = tray;
            Log("bar embedded in the taskbar");
            return true;
        }

        // Right edge of the last app button on the taskbar, so the bar does not cover it. Queried via
        // UI Automation on a background thread: the bar itself is part of the taskbar's automation
        // tree, and querying from the UI thread could block on our own window.
        void StartAppsWatcher()
        {
            var t = new Thread(() =>
            {
                var trayCond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "Shell_TrayWnd");
                var buttonCond = new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer");
                while (true)
                {
                    try
                    {
                        var tray = System.Windows.Automation.AutomationElement.RootElement.FindFirst(System.Windows.Automation.TreeScope.Children, trayCond);
                        int max = 0;
                        if (tray != null)
                            foreach (System.Windows.Automation.AutomationElement b in tray.FindAll(System.Windows.Automation.TreeScope.Descendants, buttonCond))
                            {
                                double r = b.Current.BoundingRectangle.Right;
                                if (r > max && r < 100000) max = (int)r;
                            }
                        appsRight = max;
                    }
                    catch { }
                    Thread.Sleep(3000);
                }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        double GetUiScale()
        {
            uint dpi = barTray != IntPtr.Zero ? Native.DpiOf(barTray) : 0;
            if (dpi == 0) dpi = (uint)bar.DeviceDpi;
            return Math.Max(1.0, dpi / 96.0);
        }

        // Grid with the given number of rows that fits into budget; names are shortened until it fits.
        // Returns null if not even the colored squares fit.
        Grid GridLayout(List<Entry> entries, int rows, int budget, Graphics g, double scale, bool tight)
        {
            var font = BarFont(RowFont[rows] * scale);
            int rowH = (int)(RowH[rows] * scale), sq = (int)(RowSq[rows] * scale), pad = (int)(RowPad[rows] * scale), gap = (int)(RowGap[rows] * scale);
            if (tight) { pad /= 2; gap /= 2; }
            int n = entries.Count;
            int cols = (int)Math.Ceiling(n / (double)rows);
            rows = (int)Math.Ceiling(n / (double)cols);
            int maxLen = entries.Max(e => e.Full.Length);
            for (int m = maxLen; m >= 0; m--)
            {
                var colW = new int[cols];
                var texts = new string[n];
                for (int i = 0; i < n; i++)
                {
                    texts[i] = LimitText(entries[i].Full, m);
                    int w = texts[i] != "" ? pad + sq + gap + (int)Math.Ceiling(g.MeasureString(texts[i], font).Width) + pad : pad + sq + pad;
                    if (w > colW[i % cols]) colW[i % cols] = w;
                }
                int total = colW.Sum();
                if (total <= budget)
                    return new Grid
                    {
                        Rows = rows, Cols = cols, ColW = colW, RowH = rowH, Sq = sq, Pad = pad, Gap = gap, Font = font,
                        TextH = g.MeasureString("Ag", font).Height, Texts = texts, Width = total, Height = rows * rowH,
                        M = m, Full = m == maxLen
                    };
            }
            return null;
        }

        void HideBar()
        {
            if (barShown || barLook != null) Native.SetWindowPos(bar.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x80 | 0x3);   // SWP_HIDEWINDOW|NOSIZE|NOMOVE
            barShown = false;
            barLook = null;
        }

        void UpdateBar(List<Session> list)
        {
            if (!useBar) { barShown = false; return; }
            var h = bar.Handle;
            if (!Native.IsWindow(barTray) || Native.GetParent(h) != barTray)
            {
                // Explorer was restarted: embed again, otherwise switch to icons
                if (!ConnectBar()) { Log("embedding failed - showing notification area icons"); useBar = false; barShown = false; return; }
            }

            Native.RECT tr, nr;
            Native.GetWindowRect(barTray, out tr);
            if (!Native.GetWindowRect(Native.FindWindowEx(barTray, IntPtr.Zero, "TrayNotifyWnd", null), out nr)) nr.L = tr.R;
            int barH = tr.B - tr.T;
            double scale = GetUiScale();
            UiScale = scale;
            int margin = (int)(6 * scale);

            // Space between the last app button and the notification area, limited by the dragged width
            int budget = int.MaxValue;
            if (appsRight > 0) budget = (nr.L - appsRight) - 3 * margin;
            if (Settings.Width > 0) budget = Math.Min(budget, Settings.Width);

            Grid grid = null;
            var entries = new List<Entry>();
            var tip = new List<string>();
            if (list.Count > 0)
            {
                var names = new Dictionary<string, string>();
                var perName = new Dictionary<string, int>();
                var ids = new Dictionary<string, string>();
                bool newIds = false;
                foreach (var s in list)
                {
                    var n = DisplayName(s);
                    names[s.Key] = n;
                    perName[n] = (perName.ContainsKey(n) ? perName[n] : 0) + 1;
                    ids[s.Key] = OrderId(s);
                    if (!order.Contains(ids[s.Key])) { order.Add(ids[s.Key]); newIds = true; }
                }
                if (newIds) SaveOrder();
                foreach (var s in list.OrderBy(x => order.IndexOf(ids[x.Key])).ThenBy(x => x.Cwd))
                {
                    // Name per setting; if two sessions share it (same name on different hosts), add the host
                    string text = names[s.Key];
                    if (perName[text] > 1) text += " \u00B7 " + s.Host;
                    entries.Add(new Entry { Full = text, Status = s.Status, Key = s.Key, Id = ids[s.Key] });
                    tip.Add(FullName(s) + ": " + LabelOf(s.Status) + (unseen.ContainsKey(s.Key) ? " (not opened yet)" : "") + ", " + FormatAge(s.Since) + StaleNote(s) + "  -  " + s.Host + ":" + s.Cwd);
                }

                using (var g = bar.CreateGraphics())
                {
                    if (Settings.Rows > 0) grid = GridLayout(entries, Math.Min(Settings.Rows, entries.Count), budget, g, scale, false);
                    else
                    {
                        // Automatic: the row count that shows the most readable text, i.e. visible
                        // characters weighted by font size (3 rows only win when 2 rows would cut the
                        // names down a lot); fewer rows on a tie, stop as soon as all names fit
                        double best = -1;
                        for (int r = 1; r <= Math.Min(3, entries.Count); r++)
                        {
                            var cand = GridLayout(entries, r, budget, g, scale, false);
                            if (cand == null) continue;
                            double score = cand.M * RowFont[r] / 9.0;
                            if (score > best) { grid = cand; best = score; }
                            if (cand.Full) break;
                        }
                    }
                    if (grid == null)
                    {
                        // Not even the squares fit: one count per status; clicking it opens a session with that status
                        var summary = new List<Entry>();
                        foreach (var st in new[] { "waiting", "busy", "idle" })
                        {
                            var of = list.Where(x => x.Status == st).ToList();
                            if (of.Count > 0) summary.Add(new Entry { Full = of.Count.ToString(), Status = st, Key = of[0].Key, Id = null });
                        }
                        grid = GridLayout(summary, 1, budget, g, scale, true);
                        if (grid != null) entries = summary;
                    }
                }
            }

            if (grid == null)
            {
                // No session, or no room at all: hide the bar (the notification area icons take over if needed)
                if ((barShown || barLook != null) && list.Count > 0) Log("no room in the taskbar - showing notification area icons");
                HideBar();
                return;
            }

            var colX = new int[grid.Cols];
            for (int c = 1; c < grid.Cols; c++) colX[c] = colX[c - 1] + grid.ColW[c - 1];
            // An incomplete last row would leave an empty gap in the pill; spread its cells over the full width
            int lastRowStart = (grid.Rows - 1) * grid.Cols, lastCount = entries.Count - lastRowStart, extra = 0;
            if (lastCount < grid.Cols)
            {
                int used = 0;
                for (int c = 0; c < lastCount; c++) used += grid.ColW[c];
                extra = (grid.Width - used) / lastCount;
            }
            var items = new List<Cell>();
            for (int i = 0; i < entries.Count; i++)
            {
                int c = i % grid.Cols, y = (i / grid.Cols) * grid.RowH, x = colX[c], w = grid.ColW[c];
                if (i >= lastRowStart && extra > 0)
                {
                    x += c * extra;
                    w += extra;
                    if (i == entries.Count - 1) w = grid.Width - x;   // absorb rounding
                }
                items.Add(new Cell
                {
                    Id = entries[i].Id, Key = entries[i].Key, Status = entries[i].Status, Text = grid.Texts[i],
                    Chip = new Rectangle(x, y, w, grid.RowH),
                    Square = new Rectangle(x + grid.Pad, y + (grid.RowH - grid.Sq) / 2, grid.Sq, grid.Sq),
                    TextAt = new PointF(x + grid.Pad + grid.Sq + grid.Gap, y + (grid.RowH - grid.TextH) / 2)
                });
            }

            int left = (nr.L - tr.L) - grid.Width - margin;
            int top = (barH - grid.Height) / 2;
            tip.Add("");
            tip.Add("Click: bring window to front  |  Drag: reorder  |  Drag left edge: width  |  Right-click: menu");
            var tipText = string.Join("\n", tip);
            if (barTip != tipText) { barToolTip.SetToolTip(bar, tipText); barTip = tipText; }

            // Only move and repaint on changes (otherwise it flickers)
            var look = left + "|" + top + "|" + grid.Width + "|" + grid.Height + "|" + grid.Rows + "|" + string.Join("|", items.Select(x => x.Status + ":" + x.Text));
            if (look != barLook)
            {
                barItems = items;
                barGrid = grid;
                barLook = look;
                Native.SetWindowPos(h, IntPtr.Zero, left, top, grid.Width, grid.Height, 0x40);   // HWND_TOP + SWP_SHOWWINDOW
                bar.Invalidate();
            }
            else if (++zTick % 5 == 0)
            {
                // Every 5 s make sure the bar is still above the taskbar surface (without repainting)
                Native.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x3 | 0x10);   // NOSIZE|NOMOVE|NOACTIVATE
            }
            barShown = true;
        }

        void PaintBar(Graphics g)
        {
            var grid = barGrid;
            if (grid == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Grayscale instead of ClearType: colored edge pixels would stand out against the color key
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var chip = new SolidBrush(chipColor))
                g.FillPath(chip, RoundedRect(new Rectangle(0, 0, bar.ClientSize.Width - 1, bar.ClientSize.Height - 1), (int)(10 * UiScale)));
            int inset = grid.RowH / 4;
            using (var line = new Pen(lineColor, 1))
            using (var text = new SolidBrush(textColor))
                foreach (var it in barItems)
                {
                    var c = it.Chip;
                    if (c.X > 0) g.DrawLine(line, c.X, c.Y + inset, c.X, c.Bottom - inset);
                    if (c.Y > 0) g.DrawLine(line, c.X + inset, c.Y, c.Right - inset, c.Y);
                    var color = ColorOf(it.Status);
                    if (it.Key != null && unseen.ContainsKey(it.Key)) color = Pulse(color);
                    using (var sq = new SolidBrush(color)) g.FillPath(sq, RoundedRect(it.Square, Math.Max(2, it.Square.Width / 3)));
                    if (it.Text != "") g.DrawString(it.Text, grid.Font, text, it.TextAt);
                }
        }

        // Slow breathing between the full color and almost the bar background (1.6 s period)
        Color Pulse(Color c)
        {
            double phase = (Environment.TickCount & int.MaxValue) % 1600 / 1600.0;
            double b = 0.08 + 0.92 * (0.5 + 0.5 * Math.Cos(2 * Math.PI * phase));
            return Color.FromArgb((int)(chipColor.R + (c.R - chipColor.R) * b), (int)(chipColor.G + (c.G - chipColor.G) * b), (int)(chipColor.B + (c.B - chipColor.B) * b));
        }

        int Grip() { return (int)(5 * UiScale); }

        Cell CellAt(Point p) { return barItems.FirstOrDefault(c => c.Chip.Contains(p)); }

        // Left edge: drag to change the width. Elsewhere: drag a session to reorder (live), click to
        // bring its VS Code window to the front.
        void BarMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.X < Grip())
            {
                Native.RECT r;
                Native.GetWindowRect(bar.Handle, out r);
                resizeRight = r.R;
                return;
            }
            var hit = CellAt(e.Location);
            if (hit != null && hit.Id != null) { dragId = hit.Id; dragStart = e.Location; dragActive = false; }
        }

        void BarMouseMove(MouseEventArgs e)
        {
            if (resizeRight >= 0)
            {
                Settings.Width = Math.Max((int)(40 * UiScale), resizeRight - Cursor.Position.X);
                barLook = null;
                UpdateBar(Sessions);
                return;
            }
            if (dragId == null)
            {
                bar.Cursor = e.X < Grip() ? Cursors.SizeWE : Cursors.Default;
                return;
            }
            if (!dragActive)
            {
                if (Math.Abs(e.X - dragStart.X) + Math.Abs(e.Y - dragStart.Y) < 6) return;
                dragActive = true;
                bar.Cursor = Cursors.SizeAll;
            }
            if (MovePill(dragId, e.Location)) { barLook = null; UpdateBar(Sessions); }
        }

        void BarMouseUp(MouseEventArgs e)
        {
            if (resizeRight >= 0) { resizeRight = -1; Settings.Save(settingsFile); return; }
            if (dragId != null && dragActive)
            {
                dragId = null;
                bar.Cursor = Cursors.Default;
                SaveOrder();
                return;
            }
            dragId = null;
            var hit = CellAt(e.Location);
            if (e.Button == MouseButtons.Left && hit != null && hit.Key != null && ActivateSession(hit.Key)) return;
            menuTarget = hit != null ? hit.Id : null;
            menu.Show(Cursor.Position);
        }

        bool ActivateSession(string key)
        {
            if (unseen.Remove(key)) Log("pulse stopped: " + key + " (opened from the bar)");
            var h = WindowHandlesOf(key).FirstOrDefault();
            if (h == IntPtr.Zero) return false;
            if (!Native.Activate(h)) Log("could not bring window " + h + " to the front");
            return true;
        }

        // Move the dragged session to the cell under the mouse (or the nearest one)
        bool MovePill(string id, Point pt)
        {
            var cells = barItems.Where(c => c.Id != null).ToList();
            if (cells.Count < 2) return false;
            int target = -1;
            double best = double.MaxValue;
            for (int i = 0; i < cells.Count; i++)
            {
                var r = cells[i].Chip;
                if (r.Contains(pt)) { target = i; break; }
                double d = Math.Pow(r.X + r.Width / 2.0 - pt.X, 2) + Math.Pow(r.Y + r.Height / 2.0 - pt.Y, 2);
                if (d < best) { best = d; target = i; }
            }
            var ids = cells.Select(c => c.Id).ToList();
            int from = ids.IndexOf(id);
            if (from < 0 || from == target) return false;
            ids.RemoveAt(from);
            ids.Insert(target, id);
            order = ids.Concat(order.Where(x => !ids.Contains(x))).ToList();
            return true;
        }

        // ---- Context menu ------------------------------------------------------------------------

        void BuildMenu(System.ComponentModel.CancelEventArgs e)
        {
            menu.Items.Clear();
            // Scale the menu with the taskbar (WinForms only knows the DPI from sign-in)
            renderer.Scale = (float)UiScale;
            menu.Font = BarFont(9 * UiScale);
            menu.ImageScalingSize = new Size((int)(16 * UiScale), (int)(16 * UiScale));

            // Opened on a session in the bar: switch alerts (flashing and sound) off/on for that session
            if (menuTarget != null)
            {
                var id = menuTarget;
                var parts = id.Split(new[] { '|' }, 2);
                var own = new ToolStripMenuItem("Alerts for " + parts[1] + " (" + parts[0] + ")") { Checked = !Settings.Muted.Contains(id) };
                own.Click += (o, a) =>
                {
                    if (Settings.Muted.Contains(id)) Settings.Muted.Remove(id); else Settings.Muted.Add(id);
                    Settings.Save(settingsFile);
                };
                menu.Items.Add(own);
                menu.Items.Add(new ToolStripSeparator());
            }

            if (Sessions.Count == 0) menu.Items.Add(new ToolStripMenuItem("No Claude session") { Enabled = false });
            foreach (var s in Sessions.OrderByDescending(x => RankOf(x.Status)).ThenBy(x => x.Host).ThenBy(x => FullName(x)))
            {
                var key = s.Key;
                var item = new ToolStripMenuItem(FullName(s) + ": " + LabelOf(s.Status) + (unseen.ContainsKey(s.Key) ? " (not opened yet)" : "") + ", " + FormatAge(s.Since) + StaleNote(s) + "  |  " + s.Host + ":" + s.Cwd);
                item.Image = IconOf(s.Status, s.Short).ToBitmap();
                item.Click += (o, a) => ActivateSession(key);   // bring its window to the front
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            var settingsItem = new ToolStripMenuItem("Settings...");
            settingsItem.Click += (o, a) => ShowSettings();
            menu.Items.Add(settingsItem);
            var quit = new ToolStripMenuItem("Quit Ampel");
            quit.Click += (o, a) => { try { File.WriteAllText(pausedFile, ""); } catch { } Stop(); };
            menu.Items.Add(quit);
            menuTarget = null;
            e.Cancel = false;
        }

        public void ShowSettings()
        {
            if (settingsWindow != null) { settingsWindow.Activate(); return; }
            settingsWindow = new SettingsWindow(this, IconOf("idle", ""));
            settingsWindow.Closed += (s, e) => settingsWindow = null;
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(settingsWindow);
            settingsWindow.Show();
            settingsWindow.Activate();
        }

        // ---- Flashing and sound ---------------------------------------------------------------------

        List<IntPtr> WindowHandlesOf(string key)
        {
            var handles = new List<IntPtr>();
            foreach (var w in windows)
            {
                if (!w.Own.Contains(key)) continue;
                var found = Native.FindVsCodeWindows(w.Title);
                // Remote names like "project (Workspace) [SSH: server]" appear without the suffix in the window title
                var plain = Regex.Replace(w.Title, @"\s*\[[^\]]*\]$", "");
                if (found.Count == 0 && plain != w.Title) found = Native.FindVsCodeWindows(plain);
                if (found.Count == 0) Log("no window with title '" + w.Title + "' found");
                handles.AddRange(found);
            }
            // No window claims the session (e.g. the extension is not running in it, but another window
            // on the same host sees the session): look for a window titled with the session's window name
            Session s;
            if (handles.Count == 0 && lastByKey.TryGetValue(key, out s))
            {
                var name = WindowName(s);
                handles = Native.FindVsCodeWindows(name + " (Workspace)");
                if (handles.Count == 0) handles = Native.FindVsCodeWindows(name);
            }
            return handles.Distinct().ToList();
        }

        // on:  flash 3 times, then stay highlighted until clicked (not if the window is in front already)
        // off: remove the highlight, e.g. when Claude continues working
        void SetAttention(string key, bool on)
        {
            foreach (var h in WindowHandlesOf(key))
            {
                if (!on) Native.StopFlash(h);
                else if (!Native.IsForeground(h)) Native.Flash(h, 3);
            }
        }

        bool InFront(string key) { return WindowHandlesOf(key).Any(Native.IsForeground); }

        // Plays the configured sound of an event ("waiting" or "done"), amplified to a 90 % peak and
        // scaled by the configured volume; falls back to the Windows sound scheme
        public void PlaySound(string kind)
        {
            string file = kind == "waiting" ? Settings.SoundFileWaiting : Settings.SoundFileDone;
            int volume = kind == "waiting" ? Settings.VolumeWaiting : Settings.VolumeDone;
            if (string.IsNullOrEmpty(file)) file = Sound.DefaultFile(kind);
            string cacheKey = kind + "|" + file + "|" + volume;
            try
            {
                SoundPlayer player;
                if (!players.TryGetValue(cacheKey, out player))
                {
                    if (!File.Exists(file)) throw new FileNotFoundException(file);
                    var wav = Sound.Normalize(File.ReadAllBytes(file), 0.9 * volume / 100.0, 6.0);
                    player = new SoundPlayer(new MemoryStream(wav));
                    player.Load();
                    players[cacheKey] = player;   // keep it referenced, otherwise playback can stop on garbage collection
                }
                if (volume > 0) player.Play();
                Log("sound: " + kind);
            }
            catch (Exception ex)
            {
                Log("sound failed: " + ex.Message);
                if (kind == "waiting") SystemSounds.Exclamation.Play(); else SystemSounds.Asterisk.Play();
            }
        }

        public void Notify(string title, List<string> lines)
        {
            if (lines.Count > 2) lines = new List<string> { lines[0], "and " + (lines.Count - 1) + " more" };
            Toast.Show(title, lines, Log);
            Log("notification: " + title);
        }

        // ---- Main loop -----------------------------------------------------------------------------

        void Tick()
        {
            try
            {
                if (File.Exists(openSettingsFile)) { TryDelete(openSettingsFile); ShowSettings(); }
                var list = ReadSessions();
                Sessions = list;
                if (dragId == null && resizeRight < 0) UpdateBar(list);
                UpdateSlots(list);

                var cur = new Dictionary<string, string>();
                string sound = null;
                var waitingNotes = new List<string>();
                var doneNotes = new List<string>();
                foreach (var s in list)
                {
                    cur[s.Key] = s.Status;
                    if (prev == null) continue;
                    string before;
                    prev.TryGetValue(s.Key, out before);
                    bool muted = Settings.Muted.Contains(OrderId(s));
                    if (s.Status == "waiting" && before != "waiting")
                    {
                        if (muted) continue;
                        if (Settings.FlashWaiting) SetAttention(s.Key, true);
                        bool front = InFront(s.Key);
                        if (Settings.SoundWaiting && (Settings.SoundInFront || !front)) sound = "waiting";
                        if (Settings.NotifyWaiting && (Settings.NotifyInFront || !front)) waitingNotes.Add(FullName(s) + " (" + s.Host + ")");
                    }
                    else if (s.Status == "idle" && before == "busy")
                    {
                        // Finished while you were looking elsewhere: pulse until its window is opened
                        if (Settings.PulseUnseen)
                        {
                            if (!InFront(s.Key)) { unseen[s.Key] = DateTime.MaxValue; Log("pulse: " + OrderId(s) + " finished, not opened yet"); }
                            else if (Settings.PulseInFront) { unseen[s.Key] = DateTime.Now.AddSeconds(Settings.PulseInFrontSeconds); Log("pulse: " + OrderId(s) + " finished in front, " + Settings.PulseInFrontSeconds + " s"); }
                        }
                        if (muted) continue;
                        if (Settings.FlashDone) SetAttention(s.Key, true);
                        bool front = InFront(s.Key);
                        if (Settings.SoundDone && sound == null && (Settings.SoundInFront || !front)) sound = "done";
                        if (Settings.NotifyDone && (Settings.NotifyInFront || !front)) doneNotes.Add(FullName(s) + " (" + s.Host + ")");
                    }
                    else if (s.Status == "busy" && before != null && before != "busy")
                    {
                        SetAttention(s.Key, false);
                    }
                }
                prev = cur;
                // Stop pulsing once the window is in front or Claude works there again
                if (!Settings.PulseUnseen) unseen.Clear();
                foreach (var kv in unseen.ToList())
                {
                    string key = kv.Key, status;
                    bool timed = kv.Value != DateTime.MaxValue;
                    string why = !cur.TryGetValue(key, out status) ? "session gone" : status != "idle" ? "status " + status
                        : timed ? (DateTime.Now >= kv.Value ? "time up" : null) : InFront(key) ? "window in front" : null;
                    if (why != null) { unseen.Remove(key); Log("pulse stopped: " + key + " (" + why + ")"); }
                }
                bool pulse = unseen.Count > 0 && barShown;
                if (pulse != pulseTimer.Enabled) { pulseTimer.Enabled = pulse; bar.Invalidate(); }
                // At most one sound per tick; "waiting" wins over "finished"
                if (sound != null) PlaySound(sound);
                // One notification per kind and tick, listing the sessions
                if (waitingNotes.Count > 0) Notify(waitingNotes.Count == 1 ? "Claude is waiting for you" : "Claude: " + waitingNotes.Count + " sessions are waiting for you", waitingNotes);
                if (doneNotes.Count > 0) Notify(doneNotes.Count == 1 ? "Claude finished" : "Claude: " + doneNotes.Count + " sessions finished", doneNotes);

                if ((DateTime.Now - lastSeen).TotalSeconds > IdleExitSec && (DateTime.Now - started).TotalSeconds > IdleExitSec)
                {
                    Log("no VS Code window left - exiting");
                    Stop();
                }
            }
            catch (Exception ex) { Log("tick: " + ex); }
        }
    }

    // ---- Settings window (WPF) --------------------------------------------------------------------

    class SettingsWindow : W.Window
    {
        readonly App app;
        readonly WC.StackPanel root;

        public SettingsWindow(App app, Icon icon)
        {
            this.app = app;
            Title = "Ampel for Claude Code - Settings";
            // Own icon instead of the PowerShell one of the host process
            Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, W.Int32Rect.Empty, W.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            SizeToContent = W.SizeToContent.WidthAndHeight;
            ResizeMode = W.ResizeMode.CanMinimize;
            WindowStartupLocation = W.WindowStartupLocation.CenterScreen;
            FontFamily = new W.Media.FontFamily("Segoe UI");
            FontSize = 13;

            // Two columns, so the window stays lower than the screen even at high scaling
            var left = new WC.StackPanel { MinWidth = 440, Margin = new W.Thickness(0, 0, 14, 0) };
            left.Children.Add(Group("Taskbar bar", BarSection()));
            left.Children.Add(Group("Flash taskbar button", FlashSection()));
            left.Children.Add(Group("Notifications", NotifySection()));
            var right = new WC.StackPanel { MinWidth = 440 };
            right.Children.Add(Group("Sound", SoundSection()));
            right.Children.Add(Group("Sessions", SessionsSection()));
            var columns = new WC.Grid();
            columns.ColumnDefinitions.Add(new WC.ColumnDefinition());
            columns.ColumnDefinitions.Add(new WC.ColumnDefinition());
            WC.Grid.SetColumn(right, 1);
            columns.Children.Add(left);
            columns.Children.Add(right);
            // Scrolls only if it still does not fit (e.g. a long session list)
            scroll = new WC.ScrollViewer { Content = columns, VerticalScrollBarVisibility = WC.ScrollBarVisibility.Auto };

            root = new WC.StackPanel { Margin = new W.Thickness(18) };
            root.Children.Add(scroll);
            var close = new WC.Button { Content = "Close", Padding = new W.Thickness(18, 4, 18, 4), HorizontalAlignment = W.HorizontalAlignment.Right, Margin = new W.Thickness(0, 6, 0, 0), IsCancel = true };
            close.Click += (s, e) => Close();
            root.Children.Add(close);
            Content = root;
            SourceInitialized += (s, e) => ScaleToTaskbar();
        }

        readonly WC.ScrollViewer scroll;

        // WPF scales with the DPI from sign-in; scale the content to the taskbar's current scaling and
        // keep the window within the screen height
        void ScaleToTaskbar()
        {
            var source = W.PresentationSource.FromVisual(this);
            double wpfScale = source != null && source.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M11 : 1.0;
            double factor = app.UiScale / wpfScale;
            if (Math.Abs(factor - 1) > 0.05) root.LayoutTransform = new W.Media.ScaleTransform(factor, factor);
            scroll.MaxHeight = W.SystemParameters.WorkArea.Height * 0.8 / factor;
        }

        static WC.GroupBox Group(string header, W.UIElement content)
        {
            return new WC.GroupBox { Header = header, Content = content, Padding = new W.Thickness(10, 6, 10, 8), Margin = new W.Thickness(0, 0, 0, 12) };
        }

        static WC.TextBlock Note(string text)
        {
            return new WC.TextBlock { Text = text, Foreground = W.Media.Brushes.Gray, TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0, 2, 0, 6), MaxWidth = 420 };
        }

        WC.CheckBox Check(string text, bool value, Action<bool> changed)
        {
            var c = new WC.CheckBox { Content = text, IsChecked = value, Margin = new W.Thickness(0, 3, 0, 3) };
            c.Click += (s, e) => { changed(c.IsChecked == true); app.SettingsChanged(); };
            return c;
        }

        W.UIElement BarSection()
        {
            var p = new WC.StackPanel();
            var row = new WC.StackPanel { Orientation = WC.Orientation.Horizontal, Margin = new W.Thickness(0, 2, 0, 6) };
            row.Children.Add(new WC.TextBlock { Text = "Rows:", VerticalAlignment = W.VerticalAlignment.Center, Width = 60 });
            var rows = new WC.ComboBox { Width = 140 };
            foreach (var r in new[] { "Automatic", "1", "2", "3" }) rows.Items.Add(r);
            rows.SelectedIndex = Math.Max(0, Math.Min(3, app.Settings.Rows));
            rows.SelectionChanged += (s, e) => { app.Settings.Rows = rows.SelectedIndex; app.SettingsChanged(); };
            row.Children.Add(rows);
            p.Children.Add(row);
            p.Children.Add(NamesRow());

            var widthRow = new WC.StackPanel { Orientation = WC.Orientation.Horizontal };
            var widthText = new WC.TextBlock { VerticalAlignment = W.VerticalAlignment.Center, Width = 300 };
            var reset = new WC.Button { Content = "Reset width", Padding = new W.Thickness(10, 2, 10, 2) };
            Action refresh = () =>
            {
                widthText.Text = app.Settings.Width > 0 ? "Width: limited to " + app.Settings.Width + " px" : "Width: automatic";
                reset.IsEnabled = app.Settings.Width > 0;
            };
            reset.Click += (s, e) => { app.ResetWidth(); refresh(); };
            refresh();
            widthRow.Children.Add(widthText);
            widthRow.Children.Add(reset);
            p.Children.Add(widthRow);
            p.Children.Add(Check("Pulse finished sessions until you open their window", app.Settings.PulseUnseen, v => app.Settings.PulseUnseen = v));
            p.Children.Add(PulseInFrontRow());
            p.Children.Add(Note("Drag the bar's left edge to limit its width. Drag a session to reorder; click it to bring its window to the front."));
            return p;
        }

        // Which name the pills show, with a note explaining the current choice
        W.UIElement NamesRow()
        {
            var options = new[] { "Automatic", "Window name", "Window name \u00B7 session name", "Conversation title" };
            var notes = new[] {
                "A name you gave the session (/rename), otherwise its window name.",
                "Always the window name. Session names show in the tooltip.",
                "The window name, plus the session's name if you gave it one (/rename).",
                "The title Claude gives the conversation, which can change as it goes on. Otherwise the window name.",
            };
            var p = new WC.StackPanel();
            var row = new WC.StackPanel { Orientation = WC.Orientation.Horizontal };
            row.Children.Add(new WC.TextBlock { Text = "Names:", VerticalAlignment = W.VerticalAlignment.Center, Width = 60 });
            var names = new WC.ComboBox { Width = 200 };
            foreach (var o in options) names.Items.Add(o);
            names.SelectedIndex = Math.Max(0, Math.Min(options.Length - 1, app.Settings.Names));
            row.Children.Add(names);
            p.Children.Add(row);
            var note = Note(notes[names.SelectedIndex]);
            note.Margin = new W.Thickness(60, 2, 0, 6);
            note.MaxWidth = 360;
            p.Children.Add(note);
            names.SelectionChanged += (s, e) =>
            {
                app.Settings.Names = names.SelectedIndex;
                note.Text = notes[names.SelectedIndex];
                app.SettingsChanged();
            };
            return p;
        }

        // "Also when its window is in front, for N seconds"
        W.UIElement PulseInFrontRow()
        {
            var row = new WC.StackPanel { Orientation = WC.Orientation.Horizontal, Margin = new W.Thickness(22, 0, 0, 4) };
            row.Children.Add(Check("Also when its window is in front, for", app.Settings.PulseInFront, v => app.Settings.PulseInFront = v));
            var secs = new WC.ComboBox { Width = 64, Margin = new W.Thickness(6, 0, 6, 0), VerticalAlignment = W.VerticalAlignment.Center };
            var options = new[] { 5, 10, 20, 30 };
            foreach (var o in options) secs.Items.Add(o.ToString());
            int idx = Array.IndexOf(options, app.Settings.PulseInFrontSeconds);
            secs.SelectedIndex = idx >= 0 ? idx : 1;
            secs.SelectionChanged += (s, e) => { app.Settings.PulseInFrontSeconds = options[secs.SelectedIndex]; app.SettingsChanged(); };
            row.Children.Add(secs);
            row.Children.Add(new WC.TextBlock { Text = "seconds", VerticalAlignment = W.VerticalAlignment.Center });
            return row;
        }

        W.UIElement FlashSection()
        {
            var p = new WC.StackPanel();
            p.Children.Add(Check("When waiting for input", app.Settings.FlashWaiting, v => app.Settings.FlashWaiting = v));
            p.Children.Add(Check("When finished", app.Settings.FlashDone, v => app.Settings.FlashDone = v));
            p.Children.Add(Note("The VS Code window's taskbar button flashes and stays highlighted until you click it. Not if that window is already in front."));
            return p;
        }

        W.UIElement SoundSection()
        {
            var p = new WC.StackPanel();
            p.Children.Add(SoundRow("waiting", "When waiting for input"));
            p.Children.Add(SoundRow("done", "When finished"));
            p.Children.Add(Check("Also when its window is in front", app.Settings.SoundInFront, v => app.Settings.SoundInFront = v));
            p.Children.Add(Note("Custom sounds must be WAV files. The volume applies to 16-bit PCM WAV files."));
            return p;
        }

        // One event: on/off, sound choice (default, Windows sounds, custom file), volume, preview
        W.UIElement SoundRow(string kind, string label)
        {
            bool waiting = kind == "waiting";
            var s = app.Settings;
            var p = new WC.StackPanel { Margin = new W.Thickness(0, 2, 0, 8) };
            p.Children.Add(Check(label, waiting ? s.SoundWaiting : s.SoundDone, v => { if (waiting) s.SoundWaiting = v; else s.SoundDone = v; }));

            var details = new WC.StackPanel { Margin = new W.Thickness(22, 2, 0, 0) };

            // Sound choice
            var choiceRow = new WC.StackPanel { Orientation = WC.Orientation.Horizontal, Margin = new W.Thickness(0, 0, 0, 4) };
            choiceRow.Children.Add(new WC.TextBlock { Text = "Sound:", Width = 60, VerticalAlignment = W.VerticalAlignment.Center });
            var combo = new WC.ComboBox { Width = 310 };
            var paths = new List<string>();
            Action<string, string> add = (text, path) => { combo.Items.Add(text); paths.Add(path); };
            add("Default (" + Path.GetFileNameWithoutExtension(Sound.DefaultFile(kind)) + ")", "");
            try
            {
                foreach (var f in Directory.GetFiles(Sound.MediaDir, "*.wav").OrderBy(x => x))
                    add(Path.GetFileNameWithoutExtension(f), f);
            }
            catch { }
            string current = waiting ? s.SoundFileWaiting : s.SoundFileDone;
            if (!string.IsNullOrEmpty(current) && !paths.Contains(current)) add(Path.GetFileName(current) + " (custom)", current);
            add("Custom file...", null);
            combo.SelectedIndex = Math.Max(0, paths.IndexOf(current ?? ""));
            int lastIndex = combo.SelectedIndex;
            bool updating = false;   // selection changes made by this handler itself
            combo.SelectionChanged += (o, e) =>
            {
                int i = combo.SelectedIndex;
                if (updating || i < 0) return;
                string path = paths[i];
                updating = true;
                try
                {
                    if (path == null)
                    {
                        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "WAV files (*.wav)|*.wav", Title = "Choose a sound" };
                        if (dlg.ShowDialog(this) != true) { combo.SelectedIndex = lastIndex; return; }
                        path = dlg.FileName;
                        combo.Items.Insert(combo.Items.Count - 1, Path.GetFileName(path) + " (custom)");
                        paths.Insert(paths.Count - 1, path);
                        combo.SelectedIndex = paths.Count - 2;
                    }
                }
                finally { updating = false; }
                lastIndex = combo.SelectedIndex;
                if (waiting) s.SoundFileWaiting = path; else s.SoundFileDone = path;
                app.SettingsChanged();
                app.PlaySound(kind);
            };
            choiceRow.Children.Add(combo);
            details.Children.Add(choiceRow);

            // Volume and preview
            var volumeRow = new WC.StackPanel { Orientation = WC.Orientation.Horizontal };
            volumeRow.Children.Add(new WC.TextBlock { Text = "Volume:", Width = 60, VerticalAlignment = W.VerticalAlignment.Center });
            var slider = new WC.Slider { Minimum = 0, Maximum = 100, Width = 220, Value = waiting ? s.VolumeWaiting : s.VolumeDone, IsSnapToTickEnabled = true, TickFrequency = 5, VerticalAlignment = W.VerticalAlignment.Center };
            var percent = new WC.TextBlock { Width = 42, VerticalAlignment = W.VerticalAlignment.Center, TextAlignment = W.TextAlignment.Right };
            percent.Text = (int)slider.Value + " %";
            slider.ValueChanged += (o, e) => { percent.Text = (int)slider.Value + " %"; if (waiting) s.VolumeWaiting = (int)slider.Value; else s.VolumeDone = (int)slider.Value; };
            // Save and play once the user lets go of the slider
            slider.PreviewMouseUp += (o, e) => { app.SettingsChanged(); app.PlaySound(kind); };
            slider.KeyUp += (o, e) => { app.SettingsChanged(); app.PlaySound(kind); };
            var play = new WC.Button { Content = "\u25B6 Play", Margin = new W.Thickness(10, 0, 0, 0), Padding = new W.Thickness(8, 1, 8, 1) };
            play.Click += (o, e) => app.PlaySound(kind);
            volumeRow.Children.Add(slider);
            volumeRow.Children.Add(percent);
            volumeRow.Children.Add(play);
            details.Children.Add(volumeRow);

            p.Children.Add(details);
            return p;
        }

        W.UIElement NotifySection()
        {
            var p = new WC.StackPanel();
            p.Children.Add(Check("When waiting for input", app.Settings.NotifyWaiting, v => app.Settings.NotifyWaiting = v));
            p.Children.Add(Check("When finished", app.Settings.NotifyDone, v => app.Settings.NotifyDone = v));
            p.Children.Add(Check("Also when its window is in front", app.Settings.NotifyInFront, v => app.Settings.NotifyInFront = v));
            var test = new WC.Button { Content = "Send test notification", HorizontalAlignment = W.HorizontalAlignment.Left, Padding = new W.Thickness(10, 2, 10, 2), Margin = new W.Thickness(0, 4, 0, 0) };
            test.Click += (s, e) => app.Notify("Claude finished", new List<string> { "example (local)" });
            p.Children.Add(test);
            p.Children.Add(Note("Windows notifications show only the session name and host. They appear with \"Windows PowerShell\" as sender and follow the Windows notification settings (e.g. Do not disturb)."));
            return p;
        }

        W.UIElement SessionsSection()
        {
            var p = new WC.StackPanel();
            var known = app.KnownSessions();
            if (known.Count == 0) p.Children.Add(Note("No sessions yet."));
            foreach (var kv in known)
            {
                var id = kv.Key;
                p.Children.Add(Check("Alerts for " + kv.Value, !app.Settings.Muted.Contains(id), v =>
                {
                    if (v) app.Settings.Muted.Remove(id);
                    else if (!app.Settings.Muted.Contains(id)) app.Settings.Muted.Add(id);
                }));
            }
            p.Children.Add(Note("Without alerts a session does not flash its window, play a sound or show a notification. Also available by right-clicking the session in the bar."));
            return p;
        }
    }
}
