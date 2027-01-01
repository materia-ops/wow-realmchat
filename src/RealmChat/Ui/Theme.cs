using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RealmChat
{
    public enum ThemeMode { Auto, Light, Dark }

    // One theme's design tokens, each a color of the Materia palette (its name
    // there is in the comment). Every color the UI paints comes from here so
    // light and dark stay in lockstep; no form or control hardcodes a color.
    public sealed class Palette
    {
        public bool Dark;
        public Color Background;     // bg-page: form surface
        public Color Surface;        // bg-raised: cards, inputs, plain buttons
        public Color Sunken;         // bg-sunken: the activity log
        public Color Hover;          // bg-hover: plain button under the pointer
        public Color TextHeading;    // text-heading: titles and bold words
        public Color Text;           // text-body
        public Color TextMuted;      // text-muted: captions, secondary copy
        public Color Border;         // border-line: edges that only separate
        public Color ControlBorder;  // border-control: edges of what you click
        public Color Focus;          // focus: ring around the focused control
        public Color Accent;         // accent-fill: main action, progress
        public Color AccentHover;    // accent-fill-hover
        public Color OnAccent;       // on-accent: text on Accent
        public Color DangerFill;     // danger-fill: close button under the pointer
        public Color DangerFillHover; // danger-fill-hover: close button held down
        public Color OnDanger;       // on-danger: sign on DangerFill
        public Tone Success;
        public Tone Warning;
        public Tone Danger;
        public Tone Info;
    }

    // One state's colors: a box's fill (-bg), its edge and dot (-mark), and
    // words that name the state (-text).
    public sealed class Tone
    {
        public Color Back, Mark, Text;
    }

    // App-wide theme state: a resolved Palette plus the user's chosen mode
    // (Auto follows the Windows "app mode" setting live). Forms subscribe to
    // Changed and restyle in place - no restart required.
    public static class Theme
    {
        public static readonly Palette Light = new Palette
        {
            Dark = false,
            Background = Rgb(0xF7F8FA),
            Surface = Rgb(0xFFFFFF),
            Sunken = Rgb(0xEEF1F5),
            Hover = Rgb(0xEFF2F6),
            TextHeading = Rgb(0x0B0E14),
            Text = Rgb(0x39414B),
            TextMuted = Rgb(0x5A6472),
            Border = Rgb(0xD3D8DE),
            ControlBorder = Rgb(0x8290A3),
            Focus = Rgb(0x8B53DC),
            Accent = Rgb(0x2266ED),
            AccentHover = Rgb(0x0D53D9),
            OnAccent = Rgb(0xFFFFFF),
            DangerFill = Rgb(0xCE3538),
            DangerFillHover = Rgb(0xB32228),
            OnDanger = Rgb(0xFFFFFF),
            Success = new Tone { Back = Rgb(0xE0F7E9), Mark = Rgb(0x24986E), Text = Rgb(0x00704E) },
            Warning = new Tone { Back = Rgb(0xFFECCA), Mark = Rgb(0xB6780B), Text = Rgb(0x865600) },
            Danger = new Tone { Back = Rgb(0xFFDDDD), Mark = Rgb(0xC51A2B), Text = Rgb(0xB11D29) },
            Info = new Tone { Back = Rgb(0xDFF4FC), Mark = Rgb(0x096C91), Text = Rgb(0x1B688A) },
        };

        public static readonly Palette Dark = new Palette
        {
            Dark = true,
            Background = Rgb(0x101820),
            Surface = Rgb(0x18232E),
            Sunken = Rgb(0x0B1219),
            Hover = Rgb(0x1F2C39),
            TextHeading = Rgb(0xF1F4F8),
            Text = Rgb(0xBFC8D3),
            TextMuted = Rgb(0x8A99A8),
            Border = Rgb(0x2A3745),
            ControlBorder = Rgb(0x697B8D),
            Focus = Rgb(0xCAB3F9),
            Accent = Rgb(0x286CF4),
            AccentHover = Rgb(0x195DE4),
            OnAccent = Rgb(0xFFFFFF),
            DangerFill = Rgb(0xD73341),
            DangerFillHover = Rgb(0xC02435),
            OnDanger = Rgb(0xFFFFFF),
            Success = new Tone { Back = Rgb(0x152B1F), Mark = Rgb(0x65D1A0), Text = Rgb(0x65D1A0) },
            Warning = new Tone { Back = Rgb(0x3B270C), Mark = Rgb(0xEBAF37), Text = Rgb(0xEBAF37) },
            Danger = new Tone { Back = Rgb(0x4D121B), Mark = Rgb(0xED4851), Text = Rgb(0xF88280) },
            Info = new Tone { Back = Rgb(0x0F2931), Mark = Rgb(0x4CAAD3), Text = Rgb(0x6EADCA) },
        };

        public static ThemeMode Mode { get; private set; }
        public static Palette Current { get; private set; }
        public static event Action Changed;

        static Theme()
        {
            Mode = ThemeMode.Auto;
            Current = Resolve();
        }

        // Called once at startup with the persisted config value (null = Auto).
        public static void Init(string configured)
        {
            Mode = Parse(configured);
            Current = Resolve();
        }

        public static void Set(ThemeMode mode)
        {
            Mode = mode;
            Current = Resolve();
            Raise();
        }

        // WM_SETTINGCHANGE("ImmersiveColorSet") hook: only matters in Auto mode.
        public static void SystemChanged()
        {
            if (Mode != ThemeMode.Auto) return;
            var p = Resolve();
            if (p == Current) return;
            Current = p;
            Raise();
        }

        public static ThemeMode Parse(string s)
        {
            if (string.Equals(s, "dark", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Dark;
            if (string.Equals(s, "light", StringComparison.OrdinalIgnoreCase)) return ThemeMode.Light;
            return ThemeMode.Auto;
        }

        public static string Serialize(ThemeMode m)
        {
            return m == ThemeMode.Dark ? "dark" : m == ThemeMode.Light ? "light" : "auto";
        }

        private static Color Rgb(int rgb)
        {
            return Color.FromArgb(255, Color.FromArgb(rgb));
        }

        private static Palette Resolve()
        {
            bool dark = Mode == ThemeMode.Dark || (Mode == ThemeMode.Auto && SystemPrefersDark());
            return dark ? Dark : Light;
        }

        private static bool SystemPrefersDark()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }   // no key (older Windows) -> light
        }

        private static void Raise()
        {
            var h = Changed;
            if (h != null) h();
        }
    }

    // Shared drawing helpers for the custom-painted controls.
    internal static class Ui
    {
        // From the screen, not Control.DeviceDpi: that stays 96 unless a config
        // file beside the exe says otherwise, and the app ships as one exe.
        public static readonly float Scaling = ScreenScaling();

        private static float ScreenScaling()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
            catch { return 1f; }   // thrown here, it would keep every window shut
        }

        public static int Dpi(int logical)
        {
            return (int)Math.Round(logical * Scaling);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // The OS integrations the look needs: a sharp window on scaled displays, a
    // dark title bar (DWM), dark scrollbars and text boxes (uxtheme). All are
    // best-effort - on Windows versions without them the window simply keeps
    // the stock chrome.
    internal static class Native
    {
        private const int DWMWA_CAPTION_COLOR = 35, DWMWA_COLOR_DEFAULT = -1;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        // Without this Windows enlarges a picture of the window at 125% and up,
        // which blurs it. A call and not a manifest: a call that fails leaves
        // the old blur, a manifest Windows rejects leaves no app.
        public static void DeclareDpiAware()
        {
            try { SetProcessDPIAware(); }
            catch { }
        }

        public static void DarkTitleBar(IntPtr hwnd, bool dark)
        {
            if (hwnd == IntPtr.Zero) return;
            int v = dark ? 1 : 0;
            try
            {
                // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE (Win10 1903+); 19 on 1809.
                if (DwmSetWindowAttribute(hwnd, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref v, 4);
            }
            catch { }
        }

        // Windows 11 only. In high contrast the bar keeps the user's own colors.
        public static void TitleBarColor(IntPtr hwnd, Color c)
        {
            if (hwnd == IntPtr.Zero) return;
            int v = SystemInformation.HighContrast ? DWMWA_COLOR_DEFAULT : ColorTranslator.ToWin32(c);
            try { DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref v, 4); }
            catch { }
        }

        public static void ThemeTextBox(Control c, bool dark)
        {
            try { SetWindowTheme(c.Handle, dark ? "DarkMode_CFD" : "Explorer", null); }
            catch { }
        }

        public static void ThemeScrollbars(Control c, bool dark)
        {
            try { SetWindowTheme(c.Handle, dark ? "DarkMode_Explorer" : "Explorer", null); }
            catch { }
        }
    }
}

