// Test runner for RealmChat (see Tests.csproj: the app sources compile in, so
// internals are directly reachable). Four layers:
//   unit      - pure logic: sums parsing/verification, the pinned release key
//               (against fixtures signed by the real private key), subnet and
//               config helpers, the Scheduled Task XML, the pinned-Ollama
//               mismatch notice decision, the contrast of every theme color
//               pair, the parts of the title bar at every scaling.
//   window    - a real window with that title bar, on a hidden desktop: its
//               size after restoring, a click that is given up, a place left
//               of and above the main screen.
//   updater   - SelfUpdater against a local HttpListener serving the fixtures,
//               including the tampered-manifest and older-release refusals.
//   e2e       - OllamaController against tools/OllamaStub (start, pull, warm,
//               model list/rm, crash detection, stop).
// Env: REALMCHAT_TEST_STUB   = path to ollama-stub.exe   (default out\ollama-stub.exe)
//      REALMCHAT_TEST_FIXTURES = fixtures dir            (default tools\Tests\fixtures)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace RealmChat.Tests
{
    internal static class TestProgram
    {
        private static int failed;
        private static int passed;

        private static int Main()
        {
            // Before ANY app type is touched: point the app at a throwaway
            // home so nothing reads or writes %LOCALAPPDATA%\RealmChat.
            string home = Path.Combine(Path.GetTempPath(), "realmchat-tests-" + Guid.NewGuid().ToString("N"));
            Environment.SetEnvironmentVariable("REALMCHAT_HOME", home);
            Directory.CreateDirectory(home);

            string fixtures = Environment.GetEnvironmentVariable("REALMCHAT_TEST_FIXTURES");
            if (string.IsNullOrEmpty(fixtures)) fixtures = Path.Combine("tools", "Tests", "fixtures");
            string stub = Environment.GetEnvironmentVariable("REALMCHAT_TEST_STUB");
            if (string.IsNullOrEmpty(stub)) stub = Path.Combine("out", "ollama-stub.exe");

            try
            {
                ParseSumsTests();
                VerifyBytesTests();
                ReleaseKeyTests(fixtures);
                SubnetTests();
                AppConfigTests();
                AutoResumeTests();
                OllamaPinNoticeTests();
                ScheduledTaskXmlTests();
                ThemeContrastTests();
                TitleBarTests();
                OnHiddenDesktop(TitleBarWindowTests);
                UpdaterFetchTests(fixtures);
                ReleaseFloorTests(fixtures);
                StubE2ETests(stub);
            }
            catch (Exception ex)
            {
                Fail("unhandled: " + ex);
            }
            finally
            {
                try { Directory.Delete(home, true); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine(failed == 0
                ? "ALL TESTS PASSED (" + passed + ")"
                : "FAILED: " + failed + " of " + (passed + failed));
            return failed == 0 ? 0 : 1;
        }

        private static void Check(bool ok, string name)
        {
            if (ok) { passed++; Console.WriteLine("  ok  " + name); }
            else Fail(name);
        }

        private static void Fail(string name)
        {
            failed++;
            Console.WriteLine("FAIL  " + name);
        }

        private static void Throws(Action a, string fragment, string name)
        {
            try { a(); Fail(name + " (no exception)"); }
            catch (Exception ex)
            {
                Check(ex.Message.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0,
                      name + " [" + ex.Message + "]");
            }
        }

        // --- unit: SHA256SUMS parsing + hash checks ---------------------------

        private static void ParseSumsTests()
        {
            Console.WriteLine("ParseSums:");
            string hexA = new string('a', 64), hexB = new string('b', 64);
            var sums = SelfUpdater.ParseSums(
                hexA + "  RealmChat.exe\n" +
                hexB + " *manifest.json\r\n" +          // binary-mode marker
                "not a sums line\n" +
                new string('c', 63) + "  short-hash-ignored\n" +
                "\n");
            Check(sums.Count == 2, "parses exactly the two valid lines");
            Check(sums["RealmChat.exe"] == hexA, "plain entry");
            Check(sums["manifest.json"] == hexB, "binary-mode '*' is stripped");
            Check(sums["REALMCHAT.EXE"] == hexA, "name lookup is case-insensitive");
        }

        private static void VerifyBytesTests()
        {
            Console.WriteLine("VerifyBytes:");
            byte[] data = Encoding.UTF8.GetBytes("payload");
            string hex;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                hex = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();

            var sums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                { { "payload.bin", hex } };
            SelfUpdater.VerifyBytes(data, "payload.bin", sums);
            Check(true, "matching hash passes");
            Throws(() => SelfUpdater.VerifyBytes(Encoding.UTF8.GetBytes("tampered"), "payload.bin", sums),
                   "checksum mismatch", "tampered bytes are refused");
            Throws(() => SelfUpdater.VerifyBytes(data, "missing.bin", sums),
                   "no entry", "unlisted asset is refused");
        }

        // --- unit: the pinned release key vs real signed fixtures --------------

        private static void ReleaseKeyTests(string fixtures)
        {
            Console.WriteLine("ReleaseKey (fixtures: " + fixtures + "):");
            byte[] sums = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS"));
            byte[] sig = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS.sig"));

            Check(ReleaseKey.Verify(sums, sig), "real signature verifies against the pinned key");

            byte[] tampered = (byte[])sums.Clone();
            tampered[0] ^= 0xff;
            Check(!ReleaseKey.Verify(tampered, sig), "one flipped byte fails verification");

            Check(!ReleaseKey.Verify(sums, new byte[] { 1, 2, 3 }), "garbage signature fails, no throw");
        }

        // --- unit: helpers ------------------------------------------------------

        private static void SubnetTests()
        {
            Console.WriteLine("SubnetHelper:");
            Check(SubnetHelper.LooksLikeCidr("10.0.0.0/24"), "plain CIDR accepted");
            Check(SubnetHelper.LooksLikeCidr("192.168.1.0/32"), "/32 accepted");
            Check(!SubnetHelper.LooksLikeCidr("10.0.0.0"), "bare IP rejected");
            Check(!SubnetHelper.LooksLikeCidr("10.0.0.0/33"), "prefix > 32 rejected");
            Check(!SubnetHelper.LooksLikeCidr("10.0.0.0/7"), "prefix < 8 rejected");
            Check(!SubnetHelper.LooksLikeCidr("fd00::/64"), "IPv6 rejected");
            Check(!SubnetHelper.LooksLikeCidr("wat/24"), "junk rejected");
        }

        private static void AppConfigTests()
        {
            Console.WriteLine("AppConfig:");
            var cfg = new AppConfig();
            Check(cfg.GetBaseUrl() == "https://github.com/materia-ops/wow-realmchat/releases/latest/download/",
                  "default base url points at the releases repo");
            cfg.base_url = "http://127.0.0.1:9/custom";
            Check(cfg.GetBaseUrl() == "http://127.0.0.1:9/custom/", "override gains a trailing slash");
            Check(cfg.GetPort() == Constants.DefaultPort, "default port");
            cfg.port = 12345;
            Check(cfg.GetPort() == 12345, "port override");
            cfg.server_subnets = " 10.0.0.0/24 ,, 192.168.1.0/24 ";
            var subnets = cfg.GetServerSubnets();
            Check(subnets.Count == 2 && subnets[0] == "10.0.0.0/24" && subnets[1] == "192.168.1.0/24",
                  "subnet list parsing trims and skips empties");
            cfg.AddOldModelsDir(@"C:\a");
            cfg.AddOldModelsDir(@"c:\A");
            Check(cfg.GetOldModelsDirs().Count == 1, "old model dirs dedupe case-insensitively");
            cfg.RemoveOldModelsDir(@"C:\a");
            Check(cfg.GetOldModelsDirs().Count == 0, "old model dir removal");
        }

        private static void AutoResumeTests()
        {
            Console.WriteLine("Program.ShouldAutoResume:");
            const uint min = 60 * 1000;
            var cfg = new AppConfig { auto_resume = true, chat_was_running = true };
            Check(Program.ShouldAutoResume(cfg, 2 * min), "resumes shortly after boot");
            Check(!Program.ShouldAutoResume(cfg, 16 * min), "daily check outside the boot window never resumes");
            Check(!Program.ShouldAutoResume(new AppConfig { chat_was_running = true }, 2 * min),
                  "opt-out (default) never resumes");
            Check(!Program.ShouldAutoResume(new AppConfig { auto_resume = true }, 2 * min),
                  "chat that was stopped stays stopped");
        }

        private static void OllamaPinNoticeTests()
        {
            Console.WriteLine("OllamaPinNotice:");
            var noon = new DateTime(2026, 3, 10, 12, 0, 0);
            string today = OllamaPinNotice.Day(noon);
            Check(today == "2026-03-10", "day key is the local calendar date");

            Check(!OllamaPinNotice.ShouldNotify("1.2.3", "1.2.3", null, null, noon),
                  "installed == pinned never notifies");
            Check(OllamaPinNotice.ShouldNotify("1.2.2", "1.2.3", null, null, noon),
                  "first mismatch notifies");
            Check(OllamaPinNotice.ShouldNotify("1.2.4", "1.2.3", null, null, noon),
                  "a NEWER install is a mismatch too (exact pin)");
            Check(!OllamaPinNotice.ShouldNotify("1.2.2", "1.2.3", "1.2.3", today, noon),
                  "same pin already notified today stays quiet");
            Check(!OllamaPinNotice.ShouldNotify("1.2.2", "1.2.3", "1.2.3", today, noon.AddHours(11)),
                  "still quiet later the same day");
            Check(OllamaPinNotice.ShouldNotify("1.2.2", "1.2.3", "1.2.3", today, noon.AddDays(1)),
                  "same pin notifies again the next day");
            Check(OllamaPinNotice.ShouldNotify("1.2.2", "1.2.4", "1.2.3", today, noon),
                  "a NEW pin notifies even though the old one was notified today");
            Check(!OllamaPinNotice.ShouldNotify(null, "1.2.3", null, null, noon),
                  "unknown installed version (not installed / unreadable) never notifies");
            Check(!HealthCheck.IsPinnedVersion(null, "1.2.3"), "no version is not the pinned version");

            string msg = OllamaPinNotice.Message("1.2.2", "1.2.3");
            Check(msg.Contains("1.2.2") && msg.Contains("1.2.3") && msg.Contains("Fix problems"),
                  "message names installed, pinned and the fix");
            // Balloon limits: 63 chars of title, 255 of text - including the
            // "Now running version <12 hex>. " prefix of the post-update toast.
            Check(OllamaPinNotice.Title.Length <= 63 &&
                  ("Now running version 0123456789ab. " +
                   OllamaPinNotice.Message("100.200.300", "100.200.301")).Length <= 255,
                  "toast fits the balloon limits");

            // Evaluate: logs EVERY mismatch, toasts once, records the state.
            var cfg = new AppConfig();
            var lines = new List<string>();
            string stale = "0.0.1";     // never the pin
            string note = OllamaPinNotice.Evaluate(cfg, stale, noon, lines.Add);
            Check(note != null && note.Contains(stale) && note.Contains(Constants.OllamaVersion),
                  "Evaluate returns the toast text on a first mismatch");
            Check(cfg.ollama_notice_pin == Constants.OllamaVersion && cfg.ollama_notice_day == today,
                  "Evaluate records pin + day");
            Check(OllamaPinNotice.Evaluate(cfg, stale, noon.AddHours(1), lines.Add) == null,
                  "Evaluate stays quiet the second time that day");
            Check(lines.Count == 2 && lines[1].Contains("mismatch") && lines[1].Contains(stale),
                  "the mismatch is logged on every check, toast or not");
            Check(OllamaPinNotice.Evaluate(cfg, stale, noon.AddDays(1), lines.Add) != null &&
                  cfg.ollama_notice_day == OllamaPinNotice.Day(noon.AddDays(1)),
                  "Evaluate notifies again the next day");

            var clean = new AppConfig();
            lines.Clear();
            Check(OllamaPinNotice.Evaluate(clean, Constants.OllamaVersion, noon, lines.Add) == null &&
                  OllamaPinNotice.Evaluate(clean, null, noon, lines.Add) == null &&
                  lines.Count == 0 && clean.ollama_notice_pin == null,
                  "match / unknown: no toast, no log line, no state");
            Check(OllamaPinNotice.Evaluate(null, stale, noon, delegate { throw new Exception("boom"); }) == null,
                  "Evaluate swallows its own failures (null config, throwing logger)");
        }

        private static void ScheduledTaskXmlTests()
        {
            Console.WriteLine("ScheduledTask.BuildXml:");
            string xml = ScheduledTask.BuildXml(@"PC\user & co", "2026-01-01T12:00:00",
                                                @"C:\Tools & Games\RealmChat.exe");
            Check(xml.Contains("PC\\user &amp; co"), "user is XML-escaped");
            Check(xml.Contains(@"C:\Tools &amp; Games\RealmChat.exe"), "exe path is XML-escaped");
            Check(xml.Contains("<LogonTrigger>") && xml.Contains("<CalendarTrigger>"),
                  "logon + daily triggers present");
            Check(xml.Contains("<Arguments>--silent</Arguments>"), "task runs --silent");
        }

        // --- unit: theme contrast ---------------------------------------------

        private static void ThemeContrastTests()
        {
            Console.WriteLine("Theme contrast:");
            foreach (var p in new[] { Theme.Dark, Theme.Light })
            {
                string t = p.Dark ? "dark " : "light ";
                // 4.5 for words
                Contrast(4.5, p.OnAccent, p.Accent, t + "main button");
                Contrast(4.5, p.OnAccent, p.AccentHover, t + "main button, hovered");
                Contrast(4.5, p.Text, p.Surface, t + "plain button");
                Contrast(4.5, p.Text, p.Hover, t + "plain button, hovered");
                Contrast(4.5, p.Text, p.Background, t + "text on the window");
                Contrast(4.5, p.TextHeading, p.Background, t + "title");
                Contrast(4.5, p.TextMuted, p.Background, t + "caption on the window");
                Contrast(4.5, p.TextMuted, p.Surface, t + "caption on a card");
                Contrast(4.5, p.TextMuted, p.Hover, t + "theme switch, hovered");
                Contrast(4.5, p.Text, p.Sunken, t + "log line");
                Contrast(4.5, p.TextMuted, p.Sunken, t + "empty log");
                Contrast(4.5, p.Danger.Text, p.Sunken, t + "log line, failed");
                Contrast(4.5, p.Success.Text, p.Sunken, t + "log line, good");
                Contrast(4.5, p.Success.Text, p.Surface, t + "health row, good");
                Contrast(4.5, p.Warning.Text, p.Surface, t + "health row, problem");
                foreach (var tone in new[] { p.Success, p.Warning, p.Danger, p.Info })
                {
                    Contrast(4.5, tone.Text, tone.Back, t + "status words");
                    Contrast(3, tone.Mark, tone.Back, t + "status dot");
                }
                // 3 for edges and bars
                Contrast(3, p.ControlBorder, p.Surface, t + "button edge");
                Contrast(3, p.Focus, p.Surface, t + "focus ring on a card");
                Contrast(3, p.Focus, p.Background, t + "focus ring on the window");
                Contrast(3, p.Accent, p.Surface, t + "main button and busy bar on a card");
                foreach (var b in new[] { BarPart.Minimize, BarPart.Close })
                {
                    string n = t + b.ToString().ToLowerInvariant() + " button, ";
                    BarButtonContrast(p, b, false, false, true, n + "window in front");
                    BarButtonContrast(p, b, false, false, false, n + "window behind");
                    BarButtonContrast(p, b, true, false, true, n + "hovered");
                    BarButtonContrast(p, b, true, true, true, n + "held down");
                }
            }
        }

        private static void BarButtonContrast(Palette p, BarPart b, bool hot, bool pressed, bool inFront, string name)
        {
            Color back, sign;
            TitleBar.ButtonColors(p, b, hot, pressed, inFront, false, out back, out sign);
            Contrast(4.5, sign, back, name);
        }

        private static void Contrast(double least, Color a, Color b, string name)
        {
            double x = Luminance(a), y = Luminance(b);
            double ratio = (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
            Check(ratio >= least, name + " " + ratio.ToString("0.0") + " (at least " + least + ")");
        }

        // WCAG 2 relative luminance.
        private static double Luminance(Color c)
        {
            Func<byte, double> lin = v =>
            {
                double s = v / 255.0;
                return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            };
            return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
        }

        // --- unit: title bar ----------------------------------------------------

        private static void TitleBarTests()
        {
            Console.WriteLine("Title bar:");
            foreach (float scaling in new[] { 1f, 1.25f, 1.5f, 2f })
            {
                string at = " at " + (int)(scaling * 100) + "%";
                Func<int, int> px = v => (int)Math.Round(v * scaling);
                int width = px(600), bar = 60;
                Func<int, int, bool, BarPart> part = (x, y, max) =>
                    TitleBar.PartAt(new Point(x, y), width, bar, max, scaling);

                int edge = px(8);
                Check(part(px(60), edge, false) == BarPart.Bar && part(px(60), px(bar) - 1, false) == BarPart.Bar,
                      "the header moves the window" + at);
                Check(part(px(60), px(bar), false) == BarPart.Content, "the cards below it do not" + at);
                Check(part(px(60), 0, false) == BarPart.Top && part(px(60), edge - 1, false) == BarPart.Top,
                      "the top edge resizes" + at);
                Check(part(0, 0, false) == BarPart.TopLeft && part(width - 1, 0, false) == BarPart.TopRight,
                      "both top corners resize" + at);

                int left = width - 3 * px(46), y0 = px(20);
                Check(part(left - 1, y0, false) == BarPart.Bar, "the bar reaches up to the buttons" + at);
                foreach (var b in new[] { BarPart.Minimize, BarPart.Maximize, BarPart.Close })
                {
                    Check(part(left, y0, false) == b && part(left + px(46) - 1, y0, false) == b,
                          "first and last column of " + b + at);
                    Check(part(left, 0, true) == b && part(left, px(40) - 1, true) == b && part(left, px(40), true) == BarPart.Bar,
                          "maximized, " + b + " reaches the top of the screen" + at);
                    left += px(46);
                }
                Check(left == width && part(width - 1, 0, true) == BarPart.Close,
                      "maximized, the outermost corner closes" + at);
                Check(part(0, 0, true) == BarPart.Bar, "maximized, no edge resizes" + at);
            }

            var window = new Rectangle(100, 100, 616, 635);
            var screen = new Rectangle(0, 0, 3440, 1440);
            Check(TitleBar.ClientArea(window, new Rectangle(108, 131, 600, 596), screen, false, Padding.Empty)
                  == new Rectangle(108, 100, 600, 627), "the strip on top goes to the app, the other edges stay");
            window = Rectangle.FromLTRB(-8, -8, 3448, 1400);
            Check(TitleBar.ClientArea(window, Rectangle.FromLTRB(0, 23, 3440, 1392), screen, true, Padding.Empty)
                  == Rectangle.FromLTRB(0, 0, 3440, 1392), "maximized, nothing is cut off and the taskbar stays free");
            window = Rectangle.FromLTRB(-3851, -11, 11, 2099);
            Check(TitleBar.ClientArea(window, Rectangle.FromLTRB(-3840, 34, 0, 2088), new Rectangle(-3840, 0, 3840, 2160), true, Padding.Empty)
                  == Rectangle.FromLTRB(-3840, 0, 0, 2088), "the same on a screen to the left with wider edges");
            window = Rectangle.FromLTRB(-8, -8, 3448, 1448);
            var whole = Rectangle.FromLTRB(0, 23, 3440, 1440);
            Check(TitleBar.ClientArea(window, whole, screen, true, Padding.Empty) == screen,
                  "maximized, the whole screen is used without a taskbar");
            Func<int, int, int, int, Rectangle> beside = (l, t, r, b) =>
                TitleBar.ClientArea(window, whole, screen, true, new Padding(l, t, r, b));
            Check(beside(2, 0, 0, 0) == Rectangle.FromLTRB(2, 0, 3440, 1440) &&
                  beside(0, 2, 0, 0) == Rectangle.FromLTRB(0, 2, 3440, 1440) &&
                  beside(0, 0, 2, 0) == Rectangle.FromLTRB(0, 0, 3438, 1440) &&
                  beside(0, 0, 0, 2) == Rectangle.FromLTRB(0, 0, 3440, 1438),
                  "a taskbar that hides itself keeps its line, on whichever edge it is");
            Check(TitleBar.ClientArea(new Rectangle(100, 100, 616, 635), new Rectangle(108, 131, 600, 596), screen, false,
                                      new Padding(2)) == new Rectangle(108, 100, 600, 627), "only a maximized window leaves that line free");

            Check(TitleBar.ClientArea(Rectangle.FromLTRB(-6008, -8, -2552, 1448), Rectangle.FromLTRB(-6000, 23, -2560, 1440),
                                      screen, true, Padding.Empty) == Rectangle.FromLTRB(-6000, 0, -2560, 1440),
                  "maximized and pushed off the screen, it keeps its size");

            using (var form = new BarWindow())
                Check(form.RepaintsOnResize, "a new width repaints the buttons, not only what it uncovers");

            Color back, sign;
            TitleBar.ButtonColors(Theme.Dark, BarPart.Close, false, false, true, true, out back, out sign);
            Check(back == SystemColors.Control && sign == SystemColors.ControlText, "high contrast uses the user's own colors");
            TitleBar.ButtonColors(Theme.Dark, BarPart.Close, true, false, true, true, out back, out sign);
            Check(back == SystemColors.Highlight && sign == SystemColors.HighlightText, "high contrast, hovered");
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr devmode, int flags, int access,
                                                   IntPtr security);
        [DllImport("user32.dll")]
        private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll")]
        private static extern bool CloseDesktop(IntPtr desktop);

        // Nobody sees the windows of these tests there, and they take no focus
        // from whoever works on this PC. A thread changes its desktop only
        // before its first window, hence one of its own.
        private static void OnHiddenDesktop(Action tests)
        {
            const int all = 0x01FF;
            IntPtr desktop = CreateDesktop("realmchat-tests", IntPtr.Zero, IntPtr.Zero, 0, all, IntPtr.Zero);
            var thread = new Thread(() =>
            {
                // Or an error while painting waits for an answer to a box that
                // nobody can see there.
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, true);
                SetThreadDesktop(desktop);
                try { tests(); }
                catch (Exception ex) { Fail("unhandled: " + ex); }
            });
            thread.Start();
            thread.Join();
            CloseDesktop(desktop);
        }

        private static void TitleBarWindowTests()
        {
            Console.WriteLine("Title bar, in a window:");
            using (var form = new BarWindow())
            {
                form.Show();
                var start = new Rectangle(100, 100, 616, 500);
                Action<string, Action, Action> stays = (name, away, back) =>
                {
                    form.Bounds = start;
                    for (int i = 0; i < 5; i++)
                    {
                        away();
                        Application.DoEvents();
                        back();
                        Application.DoEvents();
                    }
                    Check(form.Bounds == start, "five times " + name + ": " + form.Bounds + " (was " + start + ")");
                };
                Action restore = () => form.WindowState = FormWindowState.Normal;
                stays("maximized and restored", () => form.WindowState = FormWindowState.Maximized, restore);
                stays("minimized and restored", () => form.WindowState = FormWindowState.Minimized, restore);
                stays("hidden in the tray and shown", form.Hide, form.Show);

                const int move = 0xA0, down = 0xA1, up = 0xA2, leave = 0x2A2, close = 0xF060;
                form.Mouse(down, BarPart.Close);
                form.Mouse(up, BarPart.Close);
                Check(form.TakeCommands() == close.ToString("X"), "a click on Close closes");
                form.Mouse(down, BarPart.Close);
                form.Mouse(leave, BarPart.Content);
                form.Mouse(up, BarPart.Close);
                Check(form.TakeCommands() == "", "leaving the bar gives up the click");
                form.Mouse(down, BarPart.Close);
                form.Mouse(move, BarPart.Close);
                form.Mouse(up, BarPart.Close);
                Check(form.TakeCommands() == "", "so does a button let go unseen, outside the window");

                form.Location = new Point(-2000, -1000);
                Check(form.PartUnder(new Point(60, 20)) == BarPart.Bar &&
                      form.PartUnder(new Point(form.ClientSize.Width - 5, 20)) == BarPart.Close,
                      "the parts are found on a screen left of and above the main one");
            }
        }

        private sealed class BarWindow : TitleBarForm
        {
            private string commands = "";

            public BarWindow() : base(60) { }

            public bool RepaintsOnResize { get { return ResizeRedraw; } }

            public void Mouse(int message, BarPart part) { Send(message, (int)part, Point.Empty); }

            public BarPart PartUnder(Point p) { return (BarPart)Send(0x84, 0, PointToScreen(p)); }

            // The window commands since the last call, which are not carried out.
            public string TakeCommands()
            {
                Application.DoEvents();
                string taken = commands;
                commands = "";
                return taken;
            }

            private int Send(int message, int wParam, Point at)
            {
                var m = Message.Create(Handle, message, (IntPtr)wParam, (IntPtr)((at.Y << 16) | (at.X & 0xFFFF)));
                WndProc(ref m);
                return (int)m.Result;
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x112) commands += ((int)m.WParam).ToString("X");
                else base.WndProc(ref m);
            }
        }

        // --- updater: Fetch() against a local server ---------------------------

        private static void UpdaterFetchTests(string fixtures)
        {
            Console.WriteLine("SelfUpdater.Fetch:");
            byte[] sums = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS"));
            byte[] sig = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS.sig"));
            byte[] manifest = File.ReadAllBytes(Path.Combine(fixtures, "manifest.json"));

            using (var server = new FixtureServer(sums, sig, manifest))
            {
                var cfg = new AppConfig { base_url = server.BaseUrl };
                var release = new SelfUpdater(cfg, null).Fetch();
                Check(release.Manifest.tag == "v9.9.9", "manifest tag round-trips");
                Check(release.Manifest.updaterVersion == "fixture0000", "updaterVersion round-trips");
                Check(release.Sums.ContainsKey("RealmChat.exe"), "exe entry present in verified sums");

                server.TamperManifest = true;
                Throws(() => new SelfUpdater(cfg, null).Fetch(),
                       "checksum mismatch", "tampered manifest is refused");
                server.TamperManifest = false;

                server.TamperSums = true;
                Throws(() => new SelfUpdater(cfg, null).Fetch(),
                       "signature is invalid", "tampered SHA256SUMS is refused outright");
            }
        }

        // Run() against the signed v9.9.9 fixture. The server has no exe, so an
        // update that is let through ends in "HTTP 404" instead of a swap.
        private static void ReleaseFloorTests(string fixtures)
        {
            Console.WriteLine("SelfUpdater release floor:");
            Check(SelfUpdater.IsOlderRelease("v0.2.9", "v0.2.10"), "tags are ordered by number, not by text");
            Check(!SelfUpdater.IsOlderRelease("v0.2.10", "v0.2.10"), "the same tag is not older");
            Check(!SelfUpdater.IsOlderRelease("v1.0.0", "v0.9.9"), "a higher tag is not older");
            Check(!SelfUpdater.IsOlderRelease("v1.0.0", null), "no accepted release yet: nothing is older");
            Check(!SelfUpdater.IsOlderRelease("nightly", "v1.0.0") && !SelfUpdater.IsOlderRelease("v1.0.0", "junk"),
                  "a tag that is not a version has no order");

            byte[] sums = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS"));
            byte[] sig = File.ReadAllBytes(Path.Combine(fixtures, "SHA256SUMS.sig"));
            byte[] manifest = File.ReadAllBytes(Path.Combine(fixtures, "manifest.json"));
            using (var server = new FixtureServer(sums, sig, manifest))
            {
                var newer = new AppConfig { base_url = server.BaseUrl, highest_release = "v9.9.10" };
                Throws(() => new SelfUpdater(newer, null).Run(),
                       "older than v9.9.10", "an older signed release is refused");
                Check(!server.ExeRequested, "a refused release is not downloaded");
                Check(newer.highest_release == "v9.9.10", "a refused release does not lower the floor");

                var older = new AppConfig { base_url = server.BaseUrl, highest_release = "v9.9.8" };
                Throws(() => new SelfUpdater(older, null).Run(), "HTTP 404", "a newer release is let through");
                Check(older.highest_release == "v9.9.8", "a failed update does not raise the floor");

                var current = new AppConfig { base_url = server.BaseUrl };
                Check(!new SelfUpdater(current, null).Run("fixture0000"), "the same version is up to date");
                Check(current.highest_release == "v9.9.9" && AppConfig.Load().highest_release == "v9.9.9",
                      "the first check records the current release");

                var ahead = new AppConfig { base_url = server.BaseUrl, highest_release = "v9.9.10" };
                Check(!new SelfUpdater(ahead, null).Run("fixture0000") && ahead.highest_release == "v9.9.10",
                      "an older tag with the same version is up to date and keeps the floor");

                // The signed fixture has no matching exe, so these two hand
                // Install() a release of their own.
                byte[] exe = System.Text.Encoding.ASCII.GetBytes("not a real exe");
                server.Exe = exe;
                var release = new VerifiedRelease
                {
                    Manifest = new Manifest { tag = "v9.9.10", updaterVersion = "next" },
                    Sums = new Dictionary<string, string> { { Program.ExeName, Sha256Hex(exe) } },
                };
                new SelfUpdater(current, null).Install(release);
                Check(File.ReadAllText(Program.InstalledExe) == "not a real exe" &&
                      AppConfig.Load().highest_release == "v9.9.10", "an installed update raises the floor");

                string config = Path.Combine(Program.InstallDir, "config.json");
                File.Delete(Program.InstalledExe);
                File.SetAttributes(config, FileAttributes.ReadOnly);
                try
                {
                    var locked = new AppConfig { base_url = server.BaseUrl };
                    Check(!new SelfUpdater(locked, null).Run("fixture0000"), "an unwritable config does not fail the check");
                    new SelfUpdater(locked, null).Install(release);
                    Check(File.Exists(Program.InstalledExe), "an unwritable config does not fail the update");
                }
                finally
                {
                    File.SetAttributes(config, FileAttributes.Normal);
                    File.Delete(Program.InstalledExe);
                }
            }
        }

        private static string Sha256Hex(byte[] data)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        private sealed class FixtureServer : IDisposable
        {
            private readonly HttpListener listener = new HttpListener();
            private readonly byte[] sums, sig, manifest;
            public volatile bool TamperManifest;
            public volatile bool TamperSums;
            public volatile bool ExeRequested;
            public volatile byte[] Exe;
            public string BaseUrl { get; private set; }

            public FixtureServer(byte[] sums, byte[] sig, byte[] manifest)
            {
                this.sums = sums; this.sig = sig; this.manifest = manifest;
                int port = FreePort();
                // localhost, not 127.0.0.1: non-admin HttpListener may listen
                // on the former without a URL ACL.
                BaseUrl = "http://localhost:" + port + "/";
                listener.Prefixes.Add(BaseUrl);
                listener.Start();
                var t = new Thread(Serve) { IsBackground = true };
                t.Start();
            }

            private void Serve()
            {
                try
                {
                    while (listener.IsListening)
                    {
                        var ctx = listener.GetContext();
                        string name = ctx.Request.Url.AbsolutePath.TrimStart('/');
                        if (name == Program.ExeName) ExeRequested = true;
                        byte[] body =
                            name == "SHA256SUMS" ? (TamperSums ? Tamper(sums) : sums) :
                            name == "SHA256SUMS.sig" ? sig :
                            name == "manifest.json" ? (TamperManifest ? Tamper(manifest) : manifest) :
                            name == Program.ExeName ? Exe :
                            null;
                        if (body == null) ctx.Response.StatusCode = 404;
                        else ctx.Response.OutputStream.Write(body, 0, body.Length);
                        ctx.Response.Close();
                    }
                }
                catch { }
            }

            private static byte[] Tamper(byte[] b)
            {
                var t = (byte[])b.Clone();
                t[t.Length - 2] ^= 0xff;
                return t;
            }

            public void Dispose()
            {
                try { listener.Stop(); listener.Close(); } catch { }
            }
        }

        private static int FreePort()
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        // --- e2e: OllamaController against the stub -----------------------------

        private static bool StubProcessesGone()
        {
            for (int i = 0; i < 50; i++)
            {
                var alive = System.Diagnostics.Process.GetProcessesByName("ollama-stub");
                foreach (var p in alive) p.Dispose();
                if (alive.Length == 0) return true;
                Thread.Sleep(100);
            }
            return false;
        }

        private static void KillStubProcesses()
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("ollama-stub"))
                using (p) { try { p.Kill(); } catch { } }
        }

        // Stands in for an Ollama someone else started: the stub under the real process
        // name, hung, so the run can show that it leaves such a process alone. It ends
        // by itself after ten minutes, so an aborted run leaves nothing behind for long.
        private static System.Diagnostics.Process StartForeignOllama(string stub, string dir)
        {
            string exe = Path.Combine(dir, "ollama.exe");
            File.Copy(stub, exe, true);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, "-v")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            psi.EnvironmentVariables["STUB_HANG"] = "1";
            psi.EnvironmentVariables["STUB_HANG_SECONDS"] = "600";
            return System.Diagnostics.Process.Start(psi);
        }

        private static void StubE2ETests(string stub)
        {
            Console.WriteLine("OllamaController vs stub (" + stub + "):");
            if (!File.Exists(stub))
            {
                Fail("stub not found - compile tools/OllamaStub first (see ci.yml)");
                return;
            }

            string models = Path.Combine(Path.GetTempPath(), "realmchat-stub-models-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(models);
            Environment.SetEnvironmentVariable("STUB_VERSION", Constants.OllamaVersion);

            var cfg = new AppConfig
            {
                ollama_exe = Path.GetFullPath(stub),
                port = FreePort(),
                models_dir = models,
            };
            var log = new List<string>();
            var ollama = new OllamaController(cfg, log.Add);
            var foreign = StartForeignOllama(stub, models);

            try
            {
                Check(ollama.InstalledVersion() == Constants.OllamaVersion,
                      "InstalledVersion parses the stub's -v output");

                // The mismatch notice end to end, as the silent run calls it.
                try
                {
                    int before = log.Count;
                    Check(OllamaPinNotice.Check(cfg, log.Add) == null && log.Count == before &&
                          cfg.ollama_notice_pin == null,
                          "pin notice: pinned version installed - silent");

                    Environment.SetEnvironmentVariable("STUB_VERSION", "0.0.1");
                    string note = OllamaPinNotice.Check(cfg, log.Add);
                    Check(note != null && note.Contains("0.0.1") && note.Contains(Constants.OllamaVersion),
                          "pin notice: other version installed - toast text names both");
                    Check(cfg.ollama_notice_pin == Constants.OllamaVersion,
                          "pin notice: state recorded for the caller to save");
                    before = log.Count;
                    Check(OllamaPinNotice.Check(cfg, log.Add) == null && log.Count == before + 1,
                          "pin notice: second check the same day only logs");

                    Environment.SetEnvironmentVariable("STUB_VERSION", "unknown build");
                    var fresh = new AppConfig { ollama_exe = cfg.ollama_exe };
                    before = log.Count;
                    Check(OllamaPinNotice.Check(fresh, log.Add) == null && fresh.ollama_notice_pin == null &&
                          log.Count == before + 1 && log[before].Contains("couldn't read"),
                          "pin notice: unparseable -v output - logged, no toast, no state");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("STUB_VERSION", Constants.OllamaVersion);
                }

                // A hung `ollama -v` (no server is running yet, so every stub
                // process alive here is a probe child).
                try
                {
                    bool timedOut;
                    Check(ollama.InstalledVersion(20000, out timedOut) == Constants.OllamaVersion && !timedOut,
                          "timeout probe: same answer as InstalledVersion when the child exits");

                    Environment.SetEnvironmentVariable("STUB_HANG", "1");
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Check(ollama.InstalledVersion(1500, out timedOut) == null && timedOut,
                          "timeout probe: a hung child reports a timeout, not a version");
                    Check(clock.ElapsedMilliseconds < 15000, "timeout probe: returns near the timeout");
                    Check(StubProcessesGone(), "timeout probe: the hung child was killed");

                    var hung = new AppConfig { ollama_exe = cfg.ollama_exe };
                    int before = log.Count;
                    Check(OllamaPinNotice.Evaluate(hung, OllamaPinNotice.Probe(ollama, log.Add, 1500),
                                                   DateTime.Now, log.Add) == null &&
                          hung.ollama_notice_pin == null &&
                          log.Count == before + 1 && log[before].Contains("did not answer"),
                          "pin notice: hung -v - logged, no toast, no state");
                    Check(StubProcessesGone(), "pin notice: no child process left behind");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("STUB_HANG", null);
                }

                ollama.Start();
                Check(ollama.WaitUntilUp(20), "server answers /api/version after Start");
                Check(!ollama.ModelPresent(), "model absent before pull");
                Check(ollama.Pull(null), "pull succeeds");
                Check(ollama.ModelPresent(), "model present after pull");
                Check(!ollama.ModelLoaded(), "model not loaded before warm");
                Check(ollama.Warm(), "warm-up generate succeeds");
                Check(ollama.ModelLoaded(), "model loaded after warm");

                File.WriteAllText(Path.Combine(models, "extra.present"), "junk:latest");
                Check(ollama.ListModels().Count == 2, "extra model shows in the list");
                Check(ollama.RemoveModel("junk:latest"), "ollama rm removes the extra model");
                Check(ollama.ListModels().Count == 1, "only the realm's model remains");

                // Crash detection: kill the stub out from under the controller.
                var exited = new ManualResetEvent(false);
                ollama.ServerExited += () => exited.Set();
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("ollama-stub"))
                    using (p) p.Kill();
                Check(exited.WaitOne(10000), "ServerExited fires when the server dies");

                ollama.Start();
                Check(ollama.WaitUntilUp(20), "restart after crash works");
                // Only with a live child: without one Stop() ends every Ollama on the machine.
                if (ollama.WeStartedIt) ollama.Stop();
                Thread.Sleep(500);
                Check(!ollama.IsUp(), "server is down after Stop");
            }
            finally
            {
                // Not ollama.Stop(): with no child of its own it ends every Ollama on the machine.
                KillStubProcesses();
                Check(!foreign.HasExited, "an Ollama the tests did not start is still running after them");
                try { foreign.Kill(); foreign.WaitForExit(5000); } catch { }
                foreign.Dispose();
                try { Directory.Delete(models, true); } catch { }
            }
        }
    }
}
