using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace RealmChat
{
    // The parts at the top of a TitleBarForm, by the numbers Windows uses for
    // them in WM_NCHITTEST.
    internal enum BarPart
    {
        Content = 1,
        Bar = 2,
        Minimize = 8,
        Maximize = 9,
        Top = 12,
        TopLeft = 13,
        TopRight = 14,
        Close = 20,
    }

    // Where the parts of the title bar are and how its buttons look. Sizes are
    // pixels at 100% scaling; positions are client coordinates.
    internal static class TitleBar
    {
        public const int ButtonWidth = 46;
        public const int ButtonHeight = 40;
        private const int Edge = 8;       // as deep as the top resize edge of other windows
        private const int Corner = 11;
        public const int TaskbarGap = 2;

        public static readonly BarPart[] Buttons = { BarPart.Minimize, BarPart.Maximize, BarPart.Close };

        public static bool IsButton(BarPart part)
        {
            return Array.IndexOf(Buttons, part) >= 0;
        }

        public static Rectangle ButtonBounds(BarPart button, int clientWidth, float scaling)
        {
            int w = Px(ButtonWidth, scaling);
            int fromRight = Buttons.Length - Array.IndexOf(Buttons, button);
            return new Rectangle(clientWidth - fromRight * w, 0, w, Px(ButtonHeight, scaling));
        }

        public static BarPart PartAt(Point p, int clientWidth, int barHeight, bool maximized, float scaling)
        {
            if (!maximized && p.Y < Px(Edge, scaling))
                return p.X < Px(Corner, scaling) ? BarPart.TopLeft
                     : p.X >= clientWidth - Px(Corner, scaling) ? BarPart.TopRight
                     : BarPart.Top;
            foreach (var b in Buttons)
                if (ButtonBounds(b, clientWidth, scaling).Contains(p)) return b;
            return p.Y < Px(barHeight, scaling) ? BarPart.Bar : BarPart.Content;
        }

        // The client area of a window without the Windows title bar. `stock` is
        // the one Windows would give it; its other three sides stay, because
        // they hold the resize edges and the shadow. `taskbars`: a gap on each
        // edge of the screen where a taskbar hides itself.
        public static Rectangle ClientArea(Rectangle window, Rectangle stock, Rectangle screen,
                                           bool maximized, Padding taskbars)
        {
            if (!maximized) return Rectangle.FromLTRB(stock.Left, window.Top, stock.Right, stock.Bottom);

            // A maximized window reaches past the screen on all sides, by as
            // much as its side edge is wide.
            int top = window.Top + (stock.Left - window.Left);
            // Windows takes a client area that fills the whole screen for a full
            // screen program, and then a taskbar that hides itself stays away.
            return Rectangle.FromLTRB(
                taskbars.Left > 0 ? Math.Max(stock.Left, screen.Left + taskbars.Left) : stock.Left,
                taskbars.Top > 0 ? Math.Max(top, screen.Top + taskbars.Top) : top,
                taskbars.Right > 0 ? Math.Min(stock.Right, screen.Right - taskbars.Right) : stock.Right,
                taskbars.Bottom > 0 ? Math.Min(stock.Bottom, screen.Bottom - taskbars.Bottom) : stock.Bottom);
        }

        public static void ButtonColors(Palette p, BarPart button, bool hot, bool pressed, bool inFront,
                                        bool highContrast, out Color back, out Color sign)
        {
            if (highContrast)
            {
                back = hot ? SystemColors.Highlight : SystemColors.Control;
                sign = hot ? SystemColors.HighlightText : SystemColors.ControlText;
            }
            else if (hot && button == BarPart.Close)
            {
                back = pressed ? p.DangerFillHover : p.DangerFill;
                sign = p.OnDanger;
            }
            else
            {
                back = !hot ? p.Background : pressed ? p.Border : p.Hover;
                sign = hot ? p.TextHeading : inFront ? p.Text : p.TextMuted;
            }
        }

        public static void DrawButton(Graphics g, BarPart button, Rectangle r, Color back, Color sign,
                                      bool maximized, float scaling)
        {
            using (var b = new SolidBrush(back)) g.FillRectangle(b, r);

            int size = Px(10, scaling), line = Math.Max(1, (int)scaling);
            var s = new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size - 1, size - 1);
            // Smoothing thins a slanted line, so the cross gets a little more.
            using (var pen = new Pen(sign, button == BarPart.Close ? line * 1.25f : line))
            {
                g.SmoothingMode = button == BarPart.Close ? SmoothingMode.AntiAlias : SmoothingMode.None;
                if (button == BarPart.Close)
                {
                    g.DrawLine(pen, s.Left, s.Top, s.Right, s.Bottom);
                    g.DrawLine(pen, s.Left, s.Bottom, s.Right, s.Top);
                }
                else if (button == BarPart.Minimize)
                {
                    int y = s.Top + s.Height / 2;
                    g.DrawLine(pen, s.Left, y, s.Right, y);
                }
                else if (!maximized) g.DrawRectangle(pen, s);
                else
                {
                    int step = Px(2, scaling);
                    g.DrawRectangle(pen, s.Left, s.Top + step, s.Width - step, s.Height - step);
                    g.DrawLines(pen, new[]
                    {
                        new Point(s.Left + step, s.Top + step), new Point(s.Left + step, s.Top),
                        new Point(s.Right, s.Top), new Point(s.Right, s.Bottom - step),
                        new Point(s.Right - step, s.Bottom - step),
                    });
                }
            }
        }

        private static int Px(int at100, float scaling)
        {
            return (int)Math.Round(at100 * scaling);
        }
    }

    // A window whose own header is its title bar. Windows still owns the frame,
    // so the shadow, resizing, snapping and the window menu stay as they are in
    // every other window; only the strip with the caption is gone.
    public class TitleBarForm : ThemedForm
    {
        private const int WM_WINDOWPOSCHANGED = 0x0047, WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084,
                          WM_NCACTIVATE = 0x0086;
        private const int WM_NCMOUSEMOVE = 0x00A0, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2,
                          WM_NCLBUTTONDBLCLK = 0x00A3, WM_NCRBUTTONUP = 0x00A5, WM_NCMOUSEHOVER = 0x02A0,
                          WM_NCMOUSELEAVE = 0x02A2;
        private const int WM_SYSCOMMAND = 0x0112, WM_GETTITLEBARINFOEX = 0x033F;
        private const int SC_MOVE = 0xF010, SC_MINIMIZE = 0xF020, SC_MAXIMIZE = 0xF030, SC_CLOSE = 0xF060,
                          SC_RESTORE = 0xF120;
        private const int HTTRANSPARENT = -1;

        private readonly int barHeight;
        private BarPart hot = BarPart.Content;
        private BarPart pressed = BarPart.Content;
        private bool placing;
        private readonly ToolTip tip = new ToolTip();

        protected bool InFront { get; private set; }

        // barHeight: how far down the window can be dragged, at 100% scaling.
        protected TitleBarForm(int barHeight)
        {
            this.barHeight = barHeight;
            InFront = true;
            ResizeRedraw = true;   // or the buttons stay where the right edge was
        }

        // Lets the mouse through a control that only shows something, so the
        // window can be dragged by it.
        protected static void MakePartOfBar(Control c)
        {
            new ClickThrough(c);
        }

        // Called when the window comes to the front or loses it.
        protected virtual void OnInFrontChanged() { }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            bool max = IsZoomed(Handle);
            foreach (var b in TitleBar.Buttons)
            {
                var r = TitleBar.ButtonBounds(b, ClientSize.Width, Ui.Scaling);
                if (!r.IntersectsWith(e.ClipRectangle)) continue;
                Color back, sign;
                TitleBar.ButtonColors(Theme.Current, b, hot == b, pressed == b, InFront,
                                      SystemInformation.HighContrast, out back, out sign);
                TitleBar.DrawButton(e.Graphics, b, r, back, sign, max, Ui.Scaling);
            }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_WINDOWPOSCHANGED:
                    placing = true;
                    try { base.WndProc(ref m); }
                    finally { placing = false; }
                    return;

                case WM_NCCALCSIZE:
                    CalcClientArea(ref m);
                    return;

                case WM_NCHITTEST:
                    base.WndProc(ref m);
                    if (m.Result == (IntPtr)BarPart.Content) m.Result = (IntPtr)PartAt(m.LParam);
                    return;

                case WM_NCACTIVATE:
                    base.WndProc(ref m);
                    InFront = m.WParam != IntPtr.Zero;
                    OnInFrontChanged();
                    InvalidateButtons();
                    return;

                case WM_NCMOUSEMOVE:
                    if ((MouseButtons & MouseButtons.Left) == 0) pressed = BarPart.Content;
                    PointAt((BarPart)(int)m.WParam);
                    break;

                // Ends the press too: letting go outside the bar is not
                // reported, and a later drag onto Close must not close.
                case WM_NCMOUSELEAVE:
                    pressed = BarPart.Content;
                    PointAt(BarPart.Content);
                    break;

                case WM_NCMOUSEHOVER:
                    ShowName((BarPart)(int)m.WParam);
                    break;

                // Windows must not see these on a button: it would draw its own
                // button over ours and wait there for the mouse.
                case WM_NCLBUTTONDOWN:
                case WM_NCLBUTTONDBLCLK:
                    if (!TitleBar.IsButton((BarPart)(int)m.WParam)) break;
                    pressed = (BarPart)(int)m.WParam;
                    PointAt(pressed);
                    InvalidateButtons();
                    return;

                case WM_NCLBUTTONUP:
                    if (!TitleBar.IsButton((BarPart)(int)m.WParam)) break;
                    if (pressed == (BarPart)(int)m.WParam) Press(pressed, m.LParam);
                    return;

                case WM_NCRBUTTONUP:
                    if ((BarPart)(int)m.WParam != BarPart.Bar) break;
                    ShowWindowMenu(FromLParam(m.LParam));
                    return;

                case WM_GETTITLEBARINFOEX:
                    base.WndProc(ref m);
                    TellWhereBarIs(m.LParam);
                    return;
            }
            base.WndProc(ref m);
        }

        // WinForms answers a restored window by setting its old size once more,
        // worked out with a title bar on top, so it would grow each time.
        // Windows has already put it back where it was.
        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            if (!placing) base.SetBoundsCore(x, y, width, height, specified);
        }

        private void CalcClientArea(ref Message m)
        {
            // Both forms of this message start with the same rectangle.
            var window = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
            base.WndProc(ref m);
            if (IsIconic(m.HWnd)) return;
            var stock = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
            bool maximized = IsZoomed(m.HWnd);
            var screen = Screen.FromRectangle(window.ToRectangle()).Bounds;
            var area = TitleBar.ClientArea(window.ToRectangle(), stock.ToRectangle(), screen, maximized,
                                           maximized ? HidingTaskbars(screen) : Padding.Empty);
            Marshal.StructureToPtr(new RECT(area), m.LParam, false);
        }

        private static Padding HidingTaskbars(Rectangle screen)
        {
            Func<int, int> gap = edge =>
            {
                var d = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), uEdge = edge, rc = new RECT(screen) };
                return SHAppBarMessage(ABM_GETAUTOHIDEBAREX, ref d) == IntPtr.Zero ? 0 : TitleBar.TaskbarGap;
            };
            return new Padding(gap(ABE_LEFT), gap(ABE_TOP), gap(ABE_RIGHT), gap(ABE_BOTTOM));
        }

        private BarPart PartAt(IntPtr lParam)
        {
            return TitleBar.PartAt(PointToClient(FromLParam(lParam)), ClientSize.Width, barHeight,
                                   IsZoomed(Handle), Ui.Scaling);
        }

        // Signed: a screen left of or above the main one has negative positions.
        private static Point FromLParam(IntPtr lParam)
        {
            long l = lParam.ToInt64();
            return new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF));
        }

        // Windows names the three buttons for screen readers itself, in the
        // language of the PC, but takes their places from a caption that is gone.
        private void TellWhereBarIs(IntPtr titleBarInfo)
        {
            const int bar = 4, buttons = 44, rect = 16;
            Action<int, Rectangle> put = (offset, r) =>
                Marshal.StructureToPtr(new RECT(RectangleToScreen(r)), IntPtr.Add(titleBarInfo, offset), false);
            int w = ClientSize.Width;
            put(bar, new Rectangle(0, 0, w, Ui.Dpi(barHeight)));
            put(buttons + 2 * rect, TitleBar.ButtonBounds(BarPart.Minimize, w, Ui.Scaling));
            put(buttons + 3 * rect, TitleBar.ButtonBounds(BarPart.Maximize, w, Ui.Scaling));
            put(buttons + 5 * rect, TitleBar.ButtonBounds(BarPart.Close, w, Ui.Scaling));
        }

        // Windows opens this menu by itself only over its own caption.
        private void ShowWindowMenu(Point at)
        {
            var menu = GetSystemMenu(Handle, false);
            EnableMenuItem(menu, SC_MOVE, IsZoomed(Handle) ? MF_GRAYED : 0);
            SetMenuDefaultItem(menu, SC_CLOSE, 0);
            int command = TrackPopupMenuEx(menu, TPM_RETURNCMD, at.X, at.Y, Handle, IntPtr.Zero);
            if (command != 0) PostMessage(Handle, WM_SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
        }

        private void PointAt(BarPart part)
        {
            if (!TitleBar.IsButton(part)) part = BarPart.Content;
            if (part == hot) return;
            hot = part;
            InvalidateButtons();
            tip.Hide(this);
            if (part == BarPart.Content) return;
            var t = new TRACKMOUSEEVENT
            {
                cbSize = Marshal.SizeOf(typeof(TRACKMOUSEEVENT)),
                dwFlags = TME_HOVER | TME_LEAVE | TME_NONCLIENT,
                hwndTrack = Handle,
                dwHoverTime = HOVER_DEFAULT,
            };
            TrackMouseEvent(ref t);
        }

        // Not for Maximize: Windows 11 shows its window layouts there.
        private void ShowName(BarPart button)
        {
            if (button != hot || (button != BarPart.Minimize && button != BarPart.Close)) return;
            // Windows' own word, in the language of the PC: "Mi&nimize", "&Close\tAlt+F4".
            var word = new StringBuilder(80);
            GetMenuString(GetSystemMenu(Handle, false), button == BarPart.Close ? SC_CLOSE : SC_MINIMIZE,
                          word, word.Capacity, 0);
            var r = TitleBar.ButtonBounds(button, ClientSize.Width, Ui.Scaling);
            tip.Show(word.ToString().Split('\t')[0].Replace("&", ""), this, r.Left, r.Bottom + Ui.Dpi(4), 5000);
        }

        private void Press(BarPart button, IntPtr lParam)
        {
            int command = button == BarPart.Minimize ? SC_MINIMIZE
                        : button == BarPart.Close ? SC_CLOSE
                        : IsZoomed(Handle) ? SC_RESTORE : SC_MAXIMIZE;
            pressed = BarPart.Content;
            PointAt(BarPart.Content);
            PostMessage(Handle, WM_SYSCOMMAND, (IntPtr)command, lParam);
        }

        private void InvalidateButtons()
        {
            foreach (var b in TitleBar.Buttons)
                Invalidate(TitleBar.ButtonBounds(b, ClientSize.Width, Ui.Scaling), false);
        }

        private sealed class ClickThrough : NativeWindow
        {
            public ClickThrough(Control c)
            {
                c.HandleCreated += delegate { AssignHandle(c.Handle); };
                c.HandleDestroyed += delegate { ReleaseHandle(); };
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_NCHITTEST) m.Result = (IntPtr)HTTRANSPARENT;
                else base.WndProc(ref m);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public RECT(Rectangle r) { Left = r.Left; Top = r.Top; Right = r.Right; Bottom = r.Bottom; }
            public Rectangle ToRectangle() { return Rectangle.FromLTRB(Left, Top, Right, Bottom); }
        }

        private const int TME_HOVER = 1, TME_LEAVE = 2, TME_NONCLIENT = 0x10, HOVER_DEFAULT = -1;
        private const int ABM_GETAUTOHIDEBAREX = 11, ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;
        private const int MF_GRAYED = 1, TPM_RETURNCMD = 0x100;

        [StructLayout(LayoutKind.Sequential)]
        private struct TRACKMOUSEEVENT { public int cbSize, dwFlags; public IntPtr hwndTrack; public int dwHoverTime; }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uCallbackMessage, uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")]
        private static extern IntPtr SHAppBarMessage(int msg, ref APPBARDATA data);
        [DllImport("user32.dll")]
        private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT t);
        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr hwnd, bool revert);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetMenuString(IntPtr menu, int item, StringBuilder text, int max, int flags);
        [DllImport("user32.dll")]
        private static extern int EnableMenuItem(IntPtr menu, int item, int enable);
        [DllImport("user32.dll")]
        private static extern bool SetMenuDefaultItem(IntPtr menu, int item, int byPosition);
        [DllImport("user32.dll")]
        private static extern int TrackPopupMenuEx(IntPtr menu, int flags, int x, int y, IntPtr hwnd, IntPtr area);
        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
