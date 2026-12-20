using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RustNightGamma
{
    internal sealed class AppConfig
    {
        // VK_OEM_6 is the physical key that types "ъ" in the Russian layout (and "]" in English).
        public int HotkeyVk = 0xDD;
        public string HotkeyName = "ъ";
        public uint Modifiers = 0;
        public double Gamma = 2.2;
        public string TargetProcess = "RustClient";
        public bool RestoreWhenInactive = true;

        public string HotkeyText
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                if ((Modifiers & 0x0002) != 0) sb.Append("Ctrl+");
                if ((Modifiers & 0x0001) != 0) sb.Append("Alt+");
                if ((Modifiers & 0x0004) != 0) sb.Append("Shift+");
                if ((Modifiers & 0x0008) != 0) sb.Append("Win+");
                sb.Append(HotkeyName);
                return sb.ToString();
            }
        }

        public static AppConfig Load(string path)
        {
            AppConfig cfg = new AppConfig();
            if (!File.Exists(path)) return cfg;

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string rawLine in lines)
                {
                    string line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    if (value.Length == 0) continue;

                    switch (key)
                    {
                        case "hotkey":
                            if (value == "ъ" || value == "Ъ" || value == "]" || value.Equals("VK_OEM_6", StringComparison.OrdinalIgnoreCase))
                            {
                                cfg.HotkeyVk = 0xDD;
                                cfg.HotkeyName = "ъ";
                            }
                            else
                            {
                                Keys parsedKey;
                                if (Enum.TryParse<Keys>(value, true, out parsedKey) && parsedKey != Keys.None)
                                {
                                    cfg.HotkeyVk = (int)parsedKey;
                                    cfg.HotkeyName = parsedKey.ToString();
                                }
                            }
                            break;

                        case "modifiers":
                            uint mods = 0;
                            string[] parts = value.Split(new char[] { '+', ',', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (string rawPart in parts)
                            {
                                string part = rawPart.Trim().ToLowerInvariant();
                                if (part == "alt") mods |= 0x0001;
                                else if (part == "ctrl" || part == "control") mods |= 0x0002;
                                else if (part == "shift") mods |= 0x0004;
                                else if (part == "win" || part == "windows") mods |= 0x0008;
                            }
                            cfg.Modifiers = mods;
                            break;

                        case "gamma":
                            double g;
                            if (double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out g))
                            {
                                if (g < 1.0) g = 1.0;
                                if (g > 4.0) g = 4.0;
                                cfg.Gamma = g;
                            }
                            break;

                        case "targetprocess":
                            string target = value.Trim();
                            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) target = target.Substring(0, target.Length - 4);
                            if (target.Length > 0) cfg.TargetProcess = target;
                            break;

                        case "restorewheninactive":
                            bool restore;
                            if (bool.TryParse(value, out restore)) cfg.RestoreWhenInactive = restore;
                            break;
                    }
                }
            }
            catch { }
            return cfg;
        }
    }

    internal static class Log
    {
        private static readonly object Sync = new object();
        private static string _path;

        public static void Init(string path) { _path = path; }

        public static void Write(string message)
        {
            if (String.IsNullOrEmpty(_path)) return;
            try
            {
                lock (Sync)
                {
                    if (File.Exists(_path) && new FileInfo(_path).Length > 262144)
                    {
                        string old = _path + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(_path, old);
                    }
                    File.AppendAllText(_path, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    internal sealed class GammaController : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private sealed class DisplayEntry
        {
            public IntPtr Hdc;
            public bool OwnedByCreateDc;
            public string Name;
            public ushort[] Original;
            public bool HasOriginal;
        }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateDC(string lpszDriver, string lpszDevice, string lpszOutput, IntPtr lpInitData);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] lpRamp);

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool SetDeviceGammaRamp(IntPtr hdc, [In] ushort[] lpRamp);

        private readonly List<DisplayEntry> _displays = new List<DisplayEntry>();
        private bool _modified;
        private bool _disposed;
        private ushort[] _lastBoostRamp;
        public string LastError = "";

        public GammaController()
        {
            Screen[] screens = Screen.AllScreens;
            bool any = false;
            foreach (Screen screen in screens)
            {
                IntPtr hdc = IntPtr.Zero;
                try { hdc = CreateDC("DISPLAY", screen.DeviceName, null, IntPtr.Zero); } catch { }
                if (hdc != IntPtr.Zero)
                {
                    AddDisplay(hdc, true, screen.DeviceName);
                    any = true;
                }
            }
            if (!any)
            {
                IntPtr hdc = GetDC(IntPtr.Zero);
                if (hdc != IntPtr.Zero) AddDisplay(hdc, false, "Primary");
            }
        }

        private void AddDisplay(IntPtr hdc, bool owned, string name)
        {
            DisplayEntry d = new DisplayEntry();
            d.Hdc = hdc;
            d.OwnedByCreateDc = owned;
            d.Name = name;
            d.Original = new ushort[768];
            d.HasOriginal = GetDeviceGammaRamp(hdc, d.Original);
            if (!d.HasOriginal) d.Original = null;
            _displays.Add(d);
        }

        public int DisplayCount { get { return _displays.Count; } }

        public static ushort[] BuildNeutralRamp()
        {
            ushort[] r = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                ushort v = (ushort)(i * 257);
                r[i] = r[256 + i] = r[512 + i] = v;
            }
            return r;
        }

        public static ushort[] BuildBoostRamp(double gamma)
        {
            ushort[] r = new ushort[768];
            double inv = 1.0 / gamma;
            for (int i = 0; i < 256; i++)
            {
                double v = Math.Pow(i / 255.0, inv);
                int n = (int)Math.Round(v * 65535.0, MidpointRounding.AwayFromZero);
                if (n < 0) n = 0;
                if (n > 65535) n = 65535;
                ushort u = (ushort)n;
                r[i] = r[256 + i] = r[512 + i] = u;
            }
            return r;
        }

        public bool Apply(double gamma)
        {
            if (_disposed) return false;
            ushort[] ramp = BuildBoostRamp(gamma);
            int ok = 0;
            int failed = 0;
            StringBuilder errors = new StringBuilder();
            foreach (DisplayEntry d in _displays)
            {
                bool result = SetDeviceGammaRamp(d.Hdc, ramp);
                if (result) { ok++; }
                else
                {
                    failed++;
                    errors.AppendFormat("{0}:SetDeviceGammaRamp err={1}; ", d.Name, Marshal.GetLastWin32Error());
                }
            }
            LastError = errors.ToString();
            if (ok == 0)
            {
                _modified = false;
                _lastBoostRamp = null;
                return false;
            }
            _modified = true;
            _lastBoostRamp = (ushort[])ramp.Clone();
            if (failed > 0)
            {
                // Do not leave a partially applied state.
                Restore();
                return false;
            }
            return true;
        }

        public bool Restore()
        {
            if (_disposed) return false;
            if (!_modified) return true;
            bool allOk = true;
            ushort[] fallback = BuildNeutralRamp();
            foreach (DisplayEntry d in _displays)
            {
                ushort[] target = d.HasOriginal ? d.Original : fallback;
                if (!SetDeviceGammaRamp(d.Hdc, target))
                {
                    allOk = false;
                    LastError += String.Format("{0}:restore err={1}; ", d.Name, Marshal.GetLastWin32Error());
                }
            }
            if (allOk)
            {
                _modified = false;
                _lastBoostRamp = null;
            }
            return allOk;
        }

        public bool IsModified { get { return _modified; } }

        // True when every managed display still holds the exact boosted ramp.
        // A fullscreen game or another colour tool may reset it; the watchdog
        // timer calls this to notice and put the boost back.
        public bool IsBoostIntact()
        {
            if (_disposed || !_modified || _lastBoostRamp == null || _displays.Count == 0) return false;
            foreach (DisplayEntry d in _displays)
            {
                ushort[] now = new ushort[768];
                if (!GetDeviceGammaRamp(d.Hdc, now)) return false;
                for (int i = 0; i < 768; i++)
                {
                    if (now[i] != _lastBoostRamp[i]) return false;
                }
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            try { if (_modified) Restore(); } catch { }
            _disposed = true;
            foreach (DisplayEntry d in _displays)
            {
                try
                {
                    if (d.OwnedByCreateDc) DeleteDC(d.Hdc);
                    else ReleaseDC(IntPtr.Zero, d.Hdc);
                }
                catch { }
            }
            _displays.Clear();
        }

        public static int RunSelfTest(double gamma, string reportPath)
        {
            StringBuilder report = new StringBuilder();
            int exitCode = 2;
            GammaController ctl = null;
            try
            {
                ctl = new GammaController();
                report.AppendLine("displays=" + ctl.DisplayCount);
                if (ctl.DisplayCount == 0)
                {
                    report.AppendLine("FAIL: no display device could be opened");
                    exitCode = 3;
                }
                else
                {
                    ushort[] expected = BuildBoostRamp(gamma);
                    bool applied = ctl.Apply(gamma);
                    report.AppendLine("apply=" + applied + " error=" + ctl.LastError);
                    Thread.Sleep(350);

                    bool changed = true;
                    bool matches = true;
                    foreach (DisplayEntry d in ctl._displays)
                    {
                        ushort[] now = new ushort[768];
                        bool got = GetDeviceGammaRamp(d.Hdc, now);
                        report.AppendLine("read_after_apply=" + got + " R[32]=" + now[32] + " R[128]=" + now[128] + " R[255]=" + now[255]);
                        if (!got || now[32] != expected[32] || now[128] != expected[128] || now[255] != expected[255]) matches = false;
                        if (!d.HasOriginal || now[32] == d.Original[32]) changed = false;
                    }

                    bool restored = ctl.Restore();
                    Thread.Sleep(150);
                    bool restoredExact = true;
                    foreach (DisplayEntry d in ctl._displays)
                    {
                        ushort[] now = new ushort[768];
                        bool got = GetDeviceGammaRamp(d.Hdc, now);
                        if (!got || !d.HasOriginal) { restoredExact = false; continue; }
                        for (int i = 0; i < 768; i++)
                        {
                            if (now[i] != d.Original[i]) { restoredExact = false; break; }
                        }
                        report.AppendLine("read_after_restore=" + got + " R[32]=" + now[32] + " R[128]=" + now[128] + " R[255]=" + now[255]);
                    }
                    report.AppendLine("changed_from_original=" + changed + " matches_expected=" + matches + " restored=" + restored + " restored_exact=" + restoredExact);
                    if (applied && changed && matches && restored && restoredExact) exitCode = 0;
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("EXCEPTION " + ex);
                exitCode = 2;
            }
            finally
            {
                if (ctl != null)
                {
                    try { ctl.Restore(); } catch { }
                    ctl.Dispose();
                }
                try { File.WriteAllText(reportPath, report.ToString(), Encoding.UTF8); } catch { }
            }
            return exitCode;
        }
    }

    internal static class ForegroundHelper
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private static bool IsAnyKeyDown(int[] keys)
        {
            foreach (int key in keys)
            {
                if ((GetAsyncKeyState(key) & 0x8000) != 0) return true;
            }
            return false;
        }

        public static uint GetCurrentModifiers()
        {
            uint mods = 0;
            if (IsAnyKeyDown(new int[] { 0x11, 0xA2, 0xA3 })) mods |= 0x0002; // Ctrl / LCtrl / RCtrl
            if (IsAnyKeyDown(new int[] { 0x12, 0xA4, 0xA5 })) mods |= 0x0001; // Alt / LAlt / RAlt
            if (IsAnyKeyDown(new int[] { 0x10, 0xA0, 0xA1 })) mods |= 0x0004; // Shift / LShift / RShift
            if (IsAnyKeyDown(new int[] { 0x5B, 0x5C })) mods |= 0x0008;       // LWin / RWin
            return mods;
        }

        public static bool IsForegroundProcess(string processName)
        {
            IntPtr processHandle = IntPtr.Zero;
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return false;

                // Query the executable name through Win32 rather than .NET's Process class:
                // the latter can fail to resolve game processes on some systems.
                processHandle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
                if (processHandle == IntPtr.Zero) return false;
                StringBuilder exePath = new StringBuilder(1024);
                uint capacity = (uint)exePath.Capacity;
                if (!QueryFullProcessImageName(processHandle, 0, exePath, ref capacity)) return false;
                string fileName = Path.GetFileName(exePath.ToString());
                string expected = processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? processName : processName + ".exe";
                return String.Equals(fileName, expected, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
            finally
            {
                if (processHandle != IntPtr.Zero) CloseHandle(processHandle);
            }
        }
    }

    internal sealed class KeyboardHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint VkCode;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        private readonly LowLevelKeyboardProc _proc;
        private IntPtr _hookId = IntPtr.Zero;
        private bool _keyDown;
        private bool _swallowed;
        private readonly uint _hotkeyVk;

        // Return true when this key-down belongs to us (for example Rust is the
        // foreground process and the configured modifiers are held). When true,
        // the key is consumed so it cannot also reach the game or its chat.
        public Func<uint, bool> ShouldHandle;
        public event EventHandler Pressed;
        public int LastWin32Error;

        public KeyboardHook(uint hotkeyVk)
        {
            _hotkeyVk = hotkeyVk;
            _proc = HookCallback;
        }

        public bool Install()
        {
            if (_hookId != IntPtr.Zero) return true;
            LastWin32Error = 0;
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
            if (_hookId == IntPtr.Zero) LastWin32Error = Marshal.GetLastWin32Error();
            return _hookId != IntPtr.Zero;
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                KBDLLHOOKSTRUCT info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                if (info.VkCode == _hotkeyVk)
                {
                    int msg = wParam.ToInt32();
                    bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                    bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);
                    if (isDown)
                    {
                        bool first = !_keyDown;
                        _keyDown = true;
                        if (!_swallowed)
                        {
                            bool should = false;
                            Func<uint, bool> check = ShouldHandle;
                            if (check != null) { try { should = check(info.VkCode); } catch { } }
                            if (should) _swallowed = true;
                        }
                        if (_swallowed)
                        {
                            if (first)
                            {
                                EventHandler handler = Pressed;
                                if (handler != null) { try { handler(this, EventArgs.Empty); } catch { } }
                            }
                            return (IntPtr)1;
                        }
                    }
                    else if (isUp)
                    {
                        _keyDown = false;
                        if (_swallowed)
                        {
                            _swallowed = false;
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hookId != IntPtr.Zero)
            {
                try { UnhookWindowsHookEx(_hookId); } catch { }
                _hookId = IntPtr.Zero;
            }
        }
    }

    internal sealed class TrayContext : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly string _settingsPath;
        private readonly GammaController _gamma;
        private readonly NotifyIcon _tray = new NotifyIcon();
        private readonly ContextMenuStrip _menu = new ContextMenuStrip();
        private readonly KeyboardHook _keyboardHook;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
        private Icon _trayIcon;

        private ToolStripMenuItem _toggleItem;
        private ToolStripMenuItem _statusItem;
        private bool _targetActive;
        private bool _desiredOn;
        private bool _applied;
        private int _ticksSinceRampCheck;

        public TrayContext(AppConfig config, string settingsPath, GammaController gamma)
        {
            _config = config;
            _settingsPath = settingsPath;
            _gamma = gamma;

            _statusItem = new ToolStripMenuItem("Ночной режим выключен");
            _statusItem.Enabled = false;

            _toggleItem = new ToolStripMenuItem("Ночной режим (" + _config.HotkeyText + ")");
            _toggleItem.Click += delegate { Toggle(); };

            ToolStripMenuItem settingsItem = new ToolStripMenuItem("Открыть настройки...");
            settingsItem.Click += delegate { OpenSettings(); };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += delegate { ExitApp(); };

            _menu.Items.Add(_statusItem);
            _menu.Items.Add(_toggleItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Настройки: RustNightGamma.ini") { Enabled = false });
            _menu.Items.Add(settingsItem);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(exitItem);
            _menu.Opening += delegate { UpdateUi(); };

            try
            {
                _trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                _tray.Icon = _trayIcon != null ? _trayIcon : SystemIcons.Application;
            }
            catch
            {
                _tray.Icon = SystemIcons.Application;
            }
            _tray.Text = "Rust Night Gamma";
            _tray.ContextMenuStrip = _menu;
            _tray.DoubleClick += delegate { if (_targetActive) Toggle(); };
            _tray.Visible = true;

            _keyboardHook = new KeyboardHook((uint)_config.HotkeyVk);
            _keyboardHook.ShouldHandle = delegate(uint vk)
            {
                bool fg = ForegroundHelper.IsForegroundProcess(_config.TargetProcess);
                uint mods = ForegroundHelper.GetCurrentModifiers();
                return fg && mods == _config.Modifiers;
            };
            _keyboardHook.Pressed += delegate { Toggle(); };
            if (_keyboardHook.Install())
            {
                Log.Write("KEYBOARD_HOOK_INSTALLED vk=" + _config.HotkeyVk + " hotkey=" + _config.HotkeyText + " modifiers=" + _config.Modifiers);
            }
            else
            {
                Log.Write("KEYBOARD_HOOK_FAILED err=" + _keyboardHook.LastWin32Error);
                try
                {
                    _tray.ShowBalloonTip(5000, "Rust Night Gamma",
                        "Не удалось установить перехват клавиши " + _config.HotkeyText + ". Перезапусти программу.", ToolTipIcon.Warning);
                }
                catch { }
            }

            _timer.Interval = 200;
            _timer.Tick += delegate { RefreshForeground(); };
            _timer.Start();

            RefreshForeground();
            Log.Write("STARTED gamma=" + _config.Gamma.ToString(CultureInfo.InvariantCulture) +
                      " hotkey=" + _config.HotkeyText + " target=" + _config.TargetProcess +
                      " restoreWhenInactive=" + _config.RestoreWhenInactive);
            try
            {
                _tray.ShowBalloonTip(2500, "Rust Night Gamma",
                    "Работает в трее. В Rust нажми " + _config.HotkeyText + " для ночного режима.",
                    ToolTipIcon.Info);
            }
            catch { }
        }

        private void RefreshForeground()
        {
            try
            {
                bool active = ForegroundHelper.IsForegroundProcess(_config.TargetProcess);
                if (active != _targetActive)
                {
                    _targetActive = active;
                    _ticksSinceRampCheck = 0;
                    Log.Write(active ? "TARGET_ACTIVE " + _config.TargetProcess : "TARGET_INACTIVE");

                    if (active)
                    {
                        if (_desiredOn && !_applied) ActivateBoost();
                    }
                    else
                    {
                        if (_config.RestoreWhenInactive && _applied)
                        {
                            bool restored = _gamma.Restore();
                            Log.Write("AUTO_RESTORE restored=" + restored + (_gamma.LastError == "" ? "" : " err=" + _gamma.LastError));
                            _applied = !restored;
                        }
                    }
                    UpdateUi();
                }
                else if (active && _applied && _desiredOn)
                {
                    // Some exclusive-fullscreen games reset the display ramp when
                    // they present a frame or change mode. Re-assert the boost if
                    // the display no longer holds our ramp.
                    _ticksSinceRampCheck++;
                    if (_ticksSinceRampCheck >= 10)
                    {
                        _ticksSinceRampCheck = 0;
                        if (!_gamma.IsBoostIntact())
                        {
                            bool ok = _gamma.Apply(_config.Gamma);
                            Log.Write("RAMP_REAPPLIED ok=" + ok + (_gamma.LastError == "" ? "" : " err=" + _gamma.LastError));
                            if (!ok)
                            {
                                _applied = false;
                                _desiredOn = false;
                                UpdateUi();
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Write("FOREGROUND_ERROR " + ex.Message);
            }
        }

        private void Toggle()
        {
            if (_desiredOn)
            {
                _desiredOn = false;
                if (_applied)
                {
                    bool restored = _gamma.Restore();
                    Log.Write("TOGGLE_OFF restored=" + restored + (_gamma.LastError == "" ? "" : " err=" + _gamma.LastError));
                    _applied = !restored;
                }
                UpdateUi();
                return;
            }

            _desiredOn = true;
            bool inGame = ForegroundHelper.IsForegroundProcess(_config.TargetProcess);
            if (inGame || !_config.RestoreWhenInactive)
            {
                ActivateBoost();
            }
            UpdateUi();
        }

        private void ActivateBoost()
        {
            bool ok = _gamma.Apply(_config.Gamma);
            Log.Write("TOGGLE_ON apply=" + ok + " gamma=" + _config.Gamma.ToString(CultureInfo.InvariantCulture) +
                      (_gamma.LastError == "" ? "" : " err=" + _gamma.LastError));
            if (ok)
            {
                _applied = true;
            }
            else
            {
                _applied = false;
                _desiredOn = false;
                try
                {
                    _tray.ShowBalloonTip(4000, "Rust Night Gamma",
                        "Не удалось изменить гамму дисплея. Драйвер отклонил запрос.", ToolTipIcon.Error);
                }
                catch { }
            }
        }

        private void UpdateUi()
        {
            _toggleItem.Checked = _desiredOn;
            _toggleItem.Text = "Ночной режим (" + _config.HotkeyText + ")";

            if (_applied)
            {
                _statusItem.Text = "Сейчас: ночной режим включён";
                _tray.Text = "Rust Night Gamma: ночь вкл";
            }
            else if (_desiredOn)
            {
                _statusItem.Text = "Сейчас: включится при возврате в Rust";
                _tray.Text = "Rust Night Gamma: ожидание Rust";
            }
            else
            {
                _statusItem.Text = _targetActive ? "Сейчас: обычная гамма (Rust активен)" : "Сейчас: обычная гамма (Rust не в фокусе)";
                _tray.Text = "Rust Night Gamma: выкл";
            }
        }

        private void OpenSettings()
        {
            try { Process.Start("notepad.exe", "\"" + _settingsPath + "\""); } catch { }
        }

        private void ExitApp()
        {
            _timer.Stop();
            _timer.Dispose();
            _keyboardHook.Dispose();
            bool restored = _gamma.Restore();
            Log.Write("EXIT restored=" + restored + (_gamma.LastError == "" ? "" : " err=" + _gamma.LastError));
            _tray.Visible = false;
            _tray.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            _menu.Dispose();
            ExitThread();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string configPath = Path.Combine(baseDir, "RustNightGamma.ini");
            Log.Init(Path.Combine(baseDir, "RustNightGamma.log"));

            AppConfig config = AppConfig.Load(configPath);
            bool selfTest = false;
            foreach (string a in args)
            {
                if (String.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase)) selfTest = true;
            }
            if (selfTest)
            {
                return GammaController.RunSelfTest(config.Gamma, Path.Combine(baseDir, "selftest.txt"));
            }

            bool createdNew;
            using (Mutex single = new Mutex(true, "Local\\RustNightGamma_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("Rust Night Gamma уже запущена. Иконка программы находится в трее.",
                        "Rust Night Gamma", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

                GammaController gamma = new GammaController();
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    try { gamma.Restore(); } catch { }
                    Log.Write("UNHANDLED " + e.Exception);
                    try { MessageBox.Show("Ошибка: " + e.Exception.Message, "Rust Night Gamma", MessageBoxButtons.OK, MessageBoxIcon.Error); } catch { }
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    try { gamma.Restore(); } catch { }
                    Log.Write("UNHANDLED " + e.ExceptionObject);
                };

                try
                {
                    if (gamma.DisplayCount == 0) Log.Write("WARNING no display devices opened");
                    Application.Run(new TrayContext(config, configPath, gamma));
                }
                finally
                {
                    try { gamma.Restore(); } catch { }
                    try { gamma.Dispose(); } catch { }
                }
            }
            return 0;
        }
    }
}
