using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RealmChat
{
    // The control surface: one big Start/Stop, a status pill, the health
    // checklist with a single Fix button, and an activity log. Closing while
    // the chat runs minimizes to the tray so an accidental click can't
    // silence the bots.
    public class MainForm : TitleBarForm
    {
        private const int HeaderHeight = 60;

        private readonly AppConfig cfg;
        private readonly OllamaController ollama;

        private readonly PictureBox logo = new PictureBox();
        private readonly HeadingLabel lblTitle = new HeadingLabel();
        private readonly MutedLabel lblSubtitle = new MutedLabel();
        private readonly ThemedSegmented segTheme = new ThemedSegmented();
        private readonly CardPanel cardAction = new CardPanel();
        private readonly CardPanel cardHealth = new CardPanel();
        private readonly CardPanel cardActivity = new CardPanel();
        private readonly StatusPill pill = new StatusPill();
        private readonly ThemedButton btnToggle = new ThemedButton { Primary = true };
        private readonly BusyBar bar = new BusyBar();
        private readonly MutedLabel capHealth = new MutedLabel { Text = "Health" };
        private readonly Label[] healthRows;
        private readonly ThemedButton btnFix = new ThemedButton();
        private readonly ThemedButton btnSettings = new ThemedButton();
        private readonly ThemedButton btnCleanup = new ThemedButton();
        private readonly CheckBox chkFwWatch = new CheckBox { AutoSize = true };
        private readonly MutedLabel capActivity = new MutedLabel { Text = "Activity" };
        private readonly LogBox log = new LogBox();
        private readonly MutedLabel lblFooter = new MutedLabel { AutoSize = false, AutoEllipsis = true };
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly Timer poll = new Timer { Interval = 5000 };
        private readonly ToolTip tips = new ToolTip();

        private ChatState state = ChatState.Stopped;
        private List<HealthItem> health = new List<HealthItem>();
        private bool busy;
        private bool exiting;
        private bool resuming;         // --resume launch: start in the tray, start the chat
        private List<CleanupItem> cleanupItems = new List<CleanupItem>();
        private int pollTicks;
        private bool fwAlerted;        // one toast per firewall incident
        private bool fwCheckRunning;
        private bool reconcileRunning; // one probe in flight at a time
        private DateTime? fwPostStart; // schedules the just-after-start check
        private DateTime? pinCheckedUtc; // last pinned-Ollama check (null until the open sequence ran)
        private bool pinCheckRunning;

        public MainForm(AppConfig cfg, bool resume) : base(HeaderHeight)
        {
            this.cfg = cfg;
            resuming = resume;
            ollama = new OllamaController(cfg, Say);
            ollama.ServerExited += OnServerExited;

            Text = "Realm Chat";
            Icon = AppIcons.Neutral;
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 596);
            MinimumSize = Size;   // grow-only

            int W = ClientSize.Width, pad = 16, cardW = W - pad * 2;

            // --- header (the title bar; TitleBarForm draws its three buttons) --
            logo.Image = AppIcons.Brand.ToBitmap();
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Size = new Size(30, 30);
            logo.Location = new Point(pad, 16);
            logo.BackColor = Color.Transparent;

            lblTitle.Text = "Realm Chat";
            lblTitle.Location = new Point(pad + 38, 12);

            lblSubtitle.Location = new Point(pad + 39, 40);
            lblSubtitle.Text = "The WoW bots' chat brain · " + Program.Version;

            segTheme.Items = new[] { "Auto", "Light", "Dark" };
            segTheme.Size = new Size(174, 28);
            segTheme.Location = new Point(W - TitleBar.Buttons.Length * TitleBar.ButtonWidth - 12 - segTheme.Width, 6);
            segTheme.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            segTheme.AccessibleName = "Color theme";
            segTheme.SelectedChanged += OnThemeSelected;
            tips.SetToolTip(segTheme, "Auto follows Windows.");

            foreach (var c in new Control[] { logo, lblTitle, lblSubtitle }) MakePartOfBar(c);

            // --- card 1: status + the one big action --------------------------
            cardAction.Location = new Point(pad, HeaderHeight);
            cardAction.Size = new Size(cardW, 118);
            cardAction.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            pill.Location = new Point(14, 12);
            pill.SetStatus(StatusKind.Neutral, "Checking…");

            btnToggle.Text = "Start chat";
            btnToggle.Location = new Point(14, 50);
            btnToggle.Size = new Size(cardW - 28, 40);
            btnToggle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            btnToggle.Click += OnToggleClick;
            AcceptButton = btnToggle;

            bar.Location = new Point(14, 100);
            bar.Size = new Size(cardW - 28, 4);
            bar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            cardAction.Controls.AddRange(new Control[] { pill, btnToggle, bar });

            // --- card 2: health + management ----------------------------------
            cardHealth.Location = new Point(pad, 190);
            cardHealth.Size = new Size(cardW, 168);
            cardHealth.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            capHealth.Location = new Point(14, 12);
            healthRows = new Label[4];
            for (int i = 0; i < healthRows.Length; i++)
            {
                healthRows[i] = new Label
                {
                    AutoSize = false,
                    AutoEllipsis = true,
                    Location = new Point(14, 34 + i * 21),
                    Size = new Size(cardW - 172, 20),
                    Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                };
            }

            btnFix.Text = "Fix problems…";
            btnFix.Size = new Size(124, 29);
            btnFix.Location = new Point(cardW - 14 - btnFix.Width, 30);
            btnFix.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnFix.Visible = false;
            btnFix.Click += OnFixClick;

            btnSettings.Text = "Settings…";
            btnSettings.Size = new Size(124, 29);
            btnSettings.Location = new Point(cardW - 14 - btnSettings.Width, 65);
            btnSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnSettings.Click += OnSettingsClick;

            btnCleanup.Text = "Clean up…";
            btnCleanup.Size = new Size(124, 29);
            btnCleanup.Location = new Point(cardW - 14 - btnCleanup.Width, 100);
            btnCleanup.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnCleanup.Visible = false;
            btnCleanup.Click += OnCleanupClick;
            tips.SetToolTip(btnCleanup,
                "Frees disk space: old model folders and models the realm doesn't use.\n" +
                "Shows exactly what will be deleted and asks first.");

            // The Ollama app likes to (re)write firewall rules behind our back,
            // which silently cuts the game server off - so watch while running.
            chkFwWatch.Text = "Watch the firewall while the chat runs";
            chkFwWatch.Location = new Point(14, 138);
            chkFwWatch.Checked = !cfg.disable_firewall_watch;
            chkFwWatch.CheckedChanged += delegate
            {
                cfg.disable_firewall_watch = !chkFwWatch.Checked;
                cfg.Save();
                fwAlerted = false;
                Say(chkFwWatch.Checked ? "Firewall watch on." : "Firewall watch off.");
            };
            tips.SetToolTip(chkFwWatch,
                "Re-checks the firewall every minute while the chat runs and warns if an\n" +
                "Ollama-created rule breaks the game server's access to the model.");

            cardHealth.Controls.Add(capHealth);
            cardHealth.Controls.AddRange(healthRows);
            cardHealth.Controls.AddRange(new Control[] { btnFix, btnSettings, btnCleanup, chkFwWatch });

            // --- card 3: activity ---------------------------------------------
            cardActivity.Location = new Point(pad, 370);
            cardActivity.Size = new Size(cardW, ClientSize.Height - 370 - 34);
            cardActivity.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                                  AnchorStyles.Left | AnchorStyles.Right;

            capActivity.Location = new Point(14, 12);
            log.Location = new Point(14, 34);
            log.Size = new Size(cardW - 28, cardActivity.Height - 48);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                         AnchorStyles.Left | AnchorStyles.Right;
            log.PlaceholderText = "No activity yet — starts, stops, and updates are logged here.";

            cardActivity.Controls.AddRange(new Control[] { capActivity, log });

            lblFooter.Location = new Point(pad + 1, ClientSize.Height - 26);
            lblFooter.Size = new Size(cardW, 18);
            lblFooter.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            Controls.AddRange(new Control[] { logo, lblTitle, lblSubtitle, segTheme,
                cardAction, cardHealth, cardActivity, lblFooter });

            // Tray: state at a glance, restore on double-click, control menu.
            tray.Icon = AppIcons.Neutral;
            tray.Text = "Realm Chat";
            tray.Visible = true;
            tray.DoubleClick += delegate { Restore(); };
            var menu = new ContextMenuStrip();
            menu.Items.Add("Open Realm Chat", null, delegate { Restore(); });
            menu.Items.Add("Start / stop chat", null, delegate { Restore(); OnToggleClick(null, EventArgs.Empty); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit (stops the chat)", null, delegate { exiting = true; Close(); });
            tray.ContextMenuStrip = menu;

            poll.Tick += delegate
            {
                ReconcileState();
                pollTicks++;
                bool running = state == ChatState.Ready || state == ChatState.Warming;
                // Every minute while running - plus once shortly after start,
                // which is exactly when Windows/the Ollama app injects rules.
                if (running && (pollTicks % 12 == 0 ||
                    (fwPostStart.HasValue && (DateTime.UtcNow - fwPostStart.Value).TotalSeconds >= 10)))
                {
                    fwPostStart = null;
                    CheckFirewallAsync();
                }
                // Daily, because the scheduled check can't do it while this
                // instance holds the single-instance lock.
                if (!busy && pinCheckedUtc.HasValue &&
                    (DateTime.UtcNow - pinCheckedUtc.Value).TotalHours >= 24)
                    CheckOllamaPinAsync();
            };
            poll.Start();

            // A resume launch lives in the tray from the first moment: nobody
            // is at the keyboard right after a reboot.
            Shown += delegate { if (resuming) Hide(); OnOpened(); };
            FormClosing += OnClosingForm;

            // The firewall enumeration can take many seconds on rule-heavy
            // machines; say so instead of showing an empty health card.
            healthRows[0].Text = "Checking system health…";
            healthRows[0].Visible = true;

            RefreshFooter();
            ScaleToDpi();
        }

        protected override void OnThemeApplied(Palette p)
        {
            segTheme.SelectedIndex = Theme.Mode == ThemeMode.Light ? 1
                                   : Theme.Mode == ThemeMode.Dark ? 2 : 0;
            PaintHealth();
            OnInFrontChanged();
        }

        protected override void OnInFrontChanged()
        {
            lblTitle.ForeColor = InFront ? Theme.Current.TextHeading : Theme.Current.TextMuted;
        }

        private void OnThemeSelected(int index)
        {
            var next = index == 1 ? ThemeMode.Light
                     : index == 2 ? ThemeMode.Dark
                     : ThemeMode.Auto;
            cfg.theme = Theme.Serialize(next);
            cfg.Save();
            Theme.Set(next);
        }

        // --- logging / status -----------------------------------------------

        private void Say(string line)
        {
            Logger.Log(line);
            if (IsHandleCreated && InvokeRequired) BeginInvoke((Action)(() => log.Append(line)));
            else log.Append(line);
        }

        private void SetState(ChatState s)
        {
            state = s;
            // Persist the running state for auto-resume. Ready/Stopped are the
            // truth; Crashed deliberately keeps the last value, so a machine
            // that goes down with a crashed-but-wanted chat still resumes.
            bool? wasRunning = s == ChatState.Ready ? true
                             : s == ChatState.Stopped ? (bool?)false : null;
            if (wasRunning.HasValue && cfg.chat_was_running != wasRunning.Value)
            {
                cfg.chat_was_running = wasRunning.Value;
                cfg.Save();
            }
            switch (s)
            {
                case ChatState.Stopped:
                    pill.SetStatus(StatusKind.Neutral, "Chat stopped");
                    btnToggle.Text = "Start chat";
                    break;
                case ChatState.Starting:
                    pill.SetStatus(StatusKind.Busy, "Starting…");
                    break;
                case ChatState.Warming:
                    pill.SetStatus(StatusKind.Busy, "Warming the model…");
                    btnToggle.Text = "Stop chat";
                    break;
                case ChatState.Ready:
                    pill.SetStatus(StatusKind.Success, "Chat ready — the bots can talk");
                    btnToggle.Text = "Stop chat";
                    break;
                case ChatState.Crashed:
                    pill.SetStatus(StatusKind.Error, "Chat stopped unexpectedly");
                    btnToggle.Text = "Start chat";
                    break;
            }
            bool running = s == ChatState.Ready || s == ChatState.Warming || s == ChatState.Starting;
            tray.Icon = running ? AppIcons.Running : AppIcons.Neutral;
            Icon = tray.Icon;
            tray.Text = running ? "Realm Chat — running" : "Realm Chat — stopped";
        }

        private void RefreshFooter()
        {
            if (string.IsNullOrEmpty(cfg.last_result)) { lblFooter.Text = ""; return; }
            string ago = Ago(cfg.last_check_utc);
            lblFooter.Text = "Last update check: " + cfg.last_result + (ago == null ? "" : " · " + ago);
        }

        private static string Ago(string isoUtc)
        {
            DateTime t;
            if (!DateTime.TryParse(isoUtc, null, DateTimeStyles.RoundtripKind, out t)) return null;
            var span = DateTime.UtcNow - t.ToUniversalTime();
            if (span.TotalMinutes < 2) return "just now";
            if (span.TotalHours < 2) return (int)span.TotalMinutes + " minutes ago";
            if (span.TotalDays < 2) return (int)span.TotalHours + " hours ago";
            return (int)span.TotalDays + " days ago";
        }

        // --- open sequence -----------------------------------------------------

        private void OnOpened()
        {
            busy = true;
            bar.Active = true;
            Task.Run(delegate
            {
                // 1. Self-update (GUI opens are a natural update point).
                bool relaunch = false;
                try { relaunch = new SelfUpdater(cfg, Say).Run(); }
                catch (Exception ex) { Say("Update check failed: " + ex.Message); }

                // 2. Health + current server state + reclaimable leftovers.
                var h = HealthCheck.RunAll(cfg, ollama);
                var c = Cleanup.Scan(cfg, ollama);
                bool up = ollama.IsUp();
                bool loaded = up && ollama.ModelLoaded();

                BeginInvoke((Action)(delegate
                {
                    if (relaunch)
                    {
                        Say("Restarting after update…");
                        Process.Start(Program.InstalledExe, "--postupdate");
                        exiting = true;
                        Close();
                        return;
                    }
                    CheckOllamaPinAsync();
                    health = h;
                    cleanupItems = c;
                    PaintHealth();
                    // A row cuts a long detail short; the log wraps it.
                    for (int i = 0; i < healthRows.Length && i < h.Count; i++)
                        if (TextRenderer.MeasureText(healthRows[i].Text, healthRows[i].Font).Width > healthRows[i].Width)
                            Say(h[i].Name + " — " + h[i].Detail);
                    RefreshCleanupButton();
                    if (up)
                    {
                        Say("An Ollama server is already running — taking it over.");
                        SetState(loaded ? ChatState.Ready : ChatState.Warming);
                        if (!loaded) WarmAsync();
                        busy = false;
                        bar.Active = false;
                    }
                    else if (resuming)
                    {
                        Say("Resuming the chat after the reboot (auto-resume is on).");
                        tray.ShowBalloonTip(8000, "Realm Chat",
                            "Starting the chat again after the reboot — right-click the tray icon to stop it.",
                            ToolTipIcon.Info);
                        busy = false;
                        bar.Active = false;
                        StartChat();
                    }
                    else
                    {
                        SetState(ChatState.Stopped);
                        busy = false;
                        bar.Active = false;
                    }
                }));
            });
        }

        // --- health ------------------------------------------------------------

        private void PaintHealth()
        {
            if (health.Count == 0) return;   // not checked yet: keep saying so
            var p = Theme.Current;
            for (int i = 0; i < healthRows.Length; i++)
            {
                if (i < health.Count)
                {
                    var item = health[i];
                    healthRows[i].Text = (item.Ok ? "✓  " : "⚠  ") + item.Name + " — " + item.Detail;
                    healthRows[i].ForeColor = (item.Ok ? p.Success : p.Warning).Text;
                    healthRows[i].Visible = true;
                }
                else
                {
                    healthRows[i].Visible = false;
                }
            }
            btnFix.Visible = health.Any(x => !x.Ok && x.FixFlag != null);
        }

        // Firewall watcher: re-runs the deep firewall status while the chat is
        // running, updates the health row, and alerts once per incident. The
        // Ollama app rewriting rules is the #1 way the server silently loses
        // access to a perfectly healthy local model.
        private void CheckFirewallAsync()
        {
            if (fwCheckRunning || cfg.disable_firewall_watch) return;
            if (state != ChatState.Ready && state != ChatState.Warming) return;
            fwCheckRunning = true;
            Task.Run(delegate
            {
                string detail;
                bool ok;
                try { ok = HealthCheck.FirewallStatus(cfg, out detail); }
                catch (Exception ex) { ok = false; detail = "check failed: " + ex.Message; }
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        fwCheckRunning = false;
                        var row = health.FirstOrDefault(x => x.FixFlag == "firewall");
                        if (row != null) { row.Ok = ok; row.Detail = detail; PaintHealth(); }
                        if (!ok && !fwAlerted)
                        {
                            fwAlerted = true;
                            Say("FIREWALL: " + detail);
                            pill.SetStatus(StatusKind.Warning, "Chat running — firewall problem!");
                            Toast.ShowFromTray(tray, "Realm chat firewall problem",
                                detail + " Open Realm Chat and click Fix problems.", true);
                        }
                        else if (ok && fwAlerted)
                        {
                            fwAlerted = false;
                            Say("Firewall is healthy again.");
                            if (state == ChatState.Ready) SetState(ChatState.Ready);
                        }
                    }));
                }
                catch { fwCheckRunning = false; }
            });
        }

        // Pinned-Ollama mismatch notice (see OllamaPinNotice): on every open -
        // which includes the relaunch after a self-update, when the pin may
        // just have moved, and the in-tray --resume launch - and then once a
        // day for as long as the app stays up.
        private void CheckOllamaPinAsync()
        {
            if (pinCheckRunning) return;
            pinCheckRunning = true;
            pinCheckedUtc = DateTime.UtcNow;
            Task.Run(delegate
            {
                string installed = OllamaPinNotice.Probe(ollama, Say);
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        pinCheckRunning = false;
                        string note = OllamaPinNotice.Evaluate(cfg, installed, DateTime.Now, Say);
                        if (note == null) return;
                        try { cfg.Save(); } catch { }
                        Toast.ShowFromTray(tray, OllamaPinNotice.Title, note, true);
                    }));
                }
                catch { pinCheckRunning = false; }
            });
        }

        // Loads the model in the background after adopting a cold server.
        private void WarmAsync()
        {
            Say("Loading the model onto the GPU…");
            Task.Run(delegate
            {
                bool ok = ollama.Warm();
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        if (ok) Say("Chat is ready — the bots can talk now.");
                        else Say("Server is up; the model will load on the bots' first message.");
                        SetState(ChatState.Ready);
                    }));
                }
                catch { }
            });
        }

        private void RefreshHealthAsync(Action then)
        {
            Task.Run(delegate
            {
                var h = HealthCheck.RunAll(cfg, ollama);
                var c = Cleanup.Scan(cfg, ollama);
                BeginInvoke((Action)(delegate
                {
                    health = h;
                    cleanupItems = c;
                    PaintHealth();
                    RefreshCleanupButton();
                    if (then != null) then();
                }));
            });
        }

        private void RefreshCleanupButton()
        {
            long total = cleanupItems.Sum(i => i.Bytes);
            btnCleanup.Visible = cleanupItems.Count > 0;
            btnCleanup.Text = cleanupItems.Count > 0 ? "Clean up " + Cleanup.Gb(total) : "Clean up…";
        }

        private void OnCleanupClick(object sender, EventArgs e)
        {
            if (SayBusy() || cleanupItems.Count == 0) return;
            var lines = cleanupItems.Select(i => "  •  " + i.Describe()).ToArray();
            var answer = MessageBox.Show(this,
                "This permanently deletes:\r\n\r\n" + string.Join("\r\n", lines) +
                "\r\n\r\nThe realm's own model and settings are not touched. Continue?",
                "Realm Chat — clean up disk space",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            busy = true;
            bar.Active = true;
            var doomed = cleanupItems;
            Task.Run(delegate
            {
                var left = Cleanup.Delete(cfg, ollama, doomed, Say);
                BeginInvoke((Action)(delegate
                {
                    cleanupItems = left;
                    RefreshCleanupButton();
                    busy = false;
                    bar.Active = false;
                }));
            });
        }

        private void OnFixClick(object sender, EventArgs e)
        {
            if (SayBusy()) return;
            busy = true;
            bar.Active = true;
            var broken = health.Where(x => !x.Ok && x.FixFlag != null).ToList();
            Task.Run(delegate
            {
                try { ElevatedFix.Run(cfg, broken, Say); }
                catch (Exception ex) { Say("Fix failed: " + ex.Message); }
                BeginInvoke((Action)(delegate
                {
                    RefreshHealthAsync(delegate { busy = false; bar.Active = false; });
                }));
            });
        }

        private void OnSettingsClick(object sender, EventArgs e)
        {
            if (SayBusy()) return;
            using (var setup = new SetupForm(cfg))
            {
                if (setup.ShowDialog(this) == DialogResult.OK)
                {
                    setup.Result.Save();
                    Say("Settings saved.");
                    RefreshHealthAsync(null);
                }
            }
        }

        // --- start / stop --------------------------------------------------------

        private bool SayBusy()
        {
            if (busy) Say("Still working - try again when the blue bar stops.");
            return busy;
        }

        private void OnToggleClick(object sender, EventArgs e)
        {
            if (SayBusy()) return;
            if (state == ChatState.Ready || state == ChatState.Warming || state == ChatState.Starting)
                StopChat();
            else
                StartChat();
        }

        private void StartChat()
        {
            busy = true;
            bar.Active = true;
            SetState(ChatState.Starting);
            Say("Starting the chat brain…");
            Task.Run(delegate
            {
                try
                {
                    if (ollama.IsUp())
                    {
                        Say("Ollama was already running — using it.");
                    }
                    else
                    {
                        ollama.Start();
                        if (!ollama.WaitUntilUp(30))
                            throw new Exception("Ollama did not answer within 30 seconds");
                    }
                    bool present = ollama.ModelPresent();
                    if (!present)
                    {
                        Say("Chat model isn't downloaded yet — fetching " + Constants.Model);
                        Say("(about 5 GB, one-time; progress below)");
                        if (!ollama.Pull(Say))
                            throw new Exception("model download failed - see the log");
                    }
                    BeginInvoke((Action)(delegate { SetState(ChatState.Warming); }));
                    Say("Loading the model onto the GPU (first load ~30s)…");
                    bool warmed = ollama.Warm();
                    BeginInvoke((Action)(delegate
                    {
                        if (warmed) Say("Chat is ready — the bots can talk now.");
                        else Say("Server is up; the model will load on the bots' first message.");
                        SetState(ChatState.Ready);
                        fwPostStart = DateTime.UtcNow;   // firewall re-check shortly after start
                        busy = false;
                        bar.Active = false;
                    }));
                }
                catch (Exception ex)
                {
                    Say("FAILED to start: " + ex.Message);
                    try { ollama.Stop(); } catch { }
                    BeginInvoke((Action)(delegate
                    {
                        SetState(ChatState.Stopped);
                        busy = false;
                        bar.Active = false;
                    }));
                }
            });
        }

        private void StopChat()
        {
            busy = true;
            bar.Active = true;
            Task.Run(delegate
            {
                try { ollama.Stop(); }
                catch (Exception ex) { Say("Stop failed: " + ex.Message); }
                BeginInvoke((Action)(delegate
                {
                    SetState(ChatState.Stopped);
                    busy = false;
                    bar.Active = false;
                }));
            });
        }

        private void OnServerExited()
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)(delegate
                {
                    SetState(ChatState.Crashed);
                    Toast.ShowFromTray(tray, "Realm chat stopped",
                        "Ollama exited unexpectedly. Open Realm Chat to start it again.", true);
                }));
            }
            catch { }
        }

        // Reconciles the pill with reality every few seconds (covers adopted
        // servers stopping, or someone starting Ollama outside the app).
        private void ReconcileState()
        {
            if (busy || reconcileRunning) return;
            reconcileRunning = true;
            Task.Run(delegate
            {
                bool up = ollama.IsUp();
                try
                {
                    BeginInvoke((Action)(delegate
                    {
                        reconcileRunning = false;
                        if (busy) return;
                        if (up && state == ChatState.Stopped)
                        {
                            Say("Detected an Ollama server started outside this app.");
                            SetState(ChatState.Ready);
                        }
                        else if (!up && state == ChatState.Ready)
                        {
                            if (ollama.WeStartedIt) return;   // Exited event handles ours
                            SetState(ChatState.Stopped);
                            Say("The Ollama server has stopped.");
                        }
                    }));
                }
                catch { reconcileRunning = false; }
            });
        }

        // --- close / tray ---------------------------------------------------------

        private void Restore()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void OnClosingForm(object sender, FormClosingEventArgs e)
        {
            bool running = state == ChatState.Ready || state == ChatState.Warming || state == ChatState.Starting;
            if (!exiting && running && e.CloseReason == CloseReason.UserClosing)
            {
                // The whole point of the tray: closing must not silence the bots.
                e.Cancel = true;
                Hide();
                if (!cfg.tray_hint_shown)
                {
                    cfg.tray_hint_shown = true;
                    cfg.Save();
                    tray.ShowBalloonTip(8000, "Realm Chat is still running",
                        "The bots keep talking. Right-click the tray icon to stop the chat or exit.",
                        ToolTipIcon.Info);
                }
                return;
            }

            // Real exit: leaving Ollama running headless would be invisible state.
            if (running)
            {
                Say("Exiting — stopping the chat.");
                try { ollama.Stop(); } catch { }
                // A deliberate exit is a deliberate stop: don't auto-resume it.
                if (cfg.chat_was_running) { cfg.chat_was_running = false; cfg.Save(); }
            }
            poll.Stop();
            tray.Visible = false;
            tray.Dispose();
        }
    }
}
