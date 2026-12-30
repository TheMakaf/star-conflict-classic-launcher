using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using Microsoft.Win32;

[assembly: AssemblyTitle("SC Launcher")]
[assembly: AssemblyDescription("Launcher of Star Conflict Classic, an unofficial community server")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Star Conflict Community")]
[assembly: AssemblyCompany("Star Conflict Community")]
[assembly: AssemblyProduct("SC Launcher")]
[assembly: AssemblyVersion("1.3.4.0")]
[assembly: AssemblyFileVersion("1.3.4.0")]

namespace SCCommunitySetup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // 1.3.4 (SC-345): an error nobody caught is written to launcher.log and shown once, instead of a silent Windows crash
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e) { ReportError(e.ExceptionObject as Exception, args.Length == 0, true); };
            LauncherSelfUpdate.CleanupOld();
            if (args.Length > 0)
                return LauncherMode.Run(args);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e) { ReportError(e.Exception, true, false); };

            // 1.1.2: one launcher window. A second start (no arguments) brings the open window to the front instead of opening
            // another one. The game wrappers Steam starts (with arguments, above) are not affected: they must run alongside.
            bool firstWindow;
            using (System.Threading.Mutex single = new System.Threading.Mutex(true, @"Local\SCLauncherWindow", out firstWindow))
            {
                if (!firstWindow)
                {
                    // the self-update starts the new exe just before the old window exits: wait for it a little
                    bool got;
                    try { got = single.WaitOne(5000); }
                    catch (System.Threading.AbandonedMutexException) { got = true; }
                    if (!got)
                    {
                        ShowExistingWindow();
                        return 0;
                    }
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try { Application.Run(new LauncherForm()); }
                catch (Exception ex) { ReportError(ex, true, true); return 1; }
                GC.KeepAlive(single);
            }
            return 0;
        }

        private static bool errorShown;

        private static void ReportError(Exception ex, bool show, bool fatal)
        {
            LauncherMode.WriteLauncherLog((fatal ? "Fatal error: " : "Error: ") + ex);
            if (!show || errorShown) return;   // one window is enough: a timer could repeat the same error every second
            errorShown = true;
            string reason = ex == null ? "" : "\n\n" + ex.GetType().Name + ": " + ex.Message;
            try
            {
                MessageBox.Show(
                    (fatal ? UiText.T("Лаунчер не может продолжить работу из-за ошибки. Запустите его ещё раз. Если не поможет, напишите нам в Discord.",
                                      "The launcher has to close because of an error. Start it again. If that does not help, write to us on Discord.")
                           : UiText.T("В лаунчере произошла ошибка, но он продолжает работать. Если что-то не получается, перезапустите его или напишите нам в Discord.",
                                      "Something went wrong in the launcher, but it keeps running. If anything does not work, restart it or write to us on Discord.")) + reason,
                    "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private static void ShowExistingWindow()
        {
            try
            {
                using (Process me = Process.GetCurrentProcess())
                    foreach (Process p in Process.GetProcessesByName(me.ProcessName))
                    {
                        if (p.Id == me.Id || p.MainWindowHandle == IntPtr.Zero) continue;
                        if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9); // SW_RESTORE
                        SetForegroundWindow(p.MainWindowHandle);
                        return;
                    }
            }
            catch { }
        }
    }

    internal sealed class LauncherForm : Form
    {
        private const string WebsiteUrl = "https://star-conflict-classic.com";
        private const string DiscordUrl = "https://discord.gg/83YkbJbwxx";
        private const string SourceUrl = "https://github.com/TheMakaf/star-conflict-classic-launcher";
        private readonly Label status = new Label();
        private readonly Button play = new Button();
        private CheckBox tunnelBox;
        private DateTime tunnelNoGameSince = DateTime.UtcNow;
        private bool tunnelWaiting;   // SC-Tunnel's page was opened from here, the switch turns on once the service exists
        private bool tunnelBusy;
        private readonly TextBox gamePath = new TextBox();
        private readonly Label newsTitle = new Label();
        private readonly Label newsDate = new Label();
        private readonly Label newsBody = new Label();
        private readonly LinkLabel newsLink = new LinkLabel();
        private readonly Timer newsTimer = new Timer();
        private readonly Timer gameDetectionTimer = new Timer();
        private List<NewsItem> newsItems = new List<NewsItem>();
        private int newsIndex;
        // 1.3 (SC-317): the news can be turned by hand: arrows and one dot per item; the automatic turning then stops for a minute
        private readonly FlowLayoutPanel newsDots = new FlowLayoutPanel();
        private DateTime newsHoldUntil = DateTime.MinValue;
        internal const string CloseAfterStartKey = "CloseAfterStart";

        internal LauncherForm()
        {
            Text = SetupForm.ServerName;
            ClientSize = new Size(1020, 775);
            MinimumSize = new Size(1020, 725);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5F);
            BackColor = Color.FromArgb(5, 12, 20);
            ForeColor = Color.FromArgb(226, 235, 242);
            Icon = LoadIcon();

            Panel top = new Panel { Dock = DockStyle.Top, Height = 150, BackColor = Color.FromArgb(8, 20, 33) };
            Controls.Add(top);
            PictureBox logo = new PictureBox {
                Image = LoadLogo(), SizeMode = PictureBoxSizeMode.Zoom,
                Location = new Point(18, 7), Size = new Size(420, 136)
            };
            top.Controls.Add(logo);
            Label title = new Label {
                Text = "STAR CONFLICT CLASSIC", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 20F), ForeColor = Color.FromArgb(226, 235, 242),
                Location = new Point(458, 39)
            };
            top.Controls.Add(title);
            Label subtitle = new Label {
                Text = "COMMUNITY LAUNCHER  •  UNOFFICIAL SERVER  •  v" + LauncherSelfUpdate.Current.ToString(3) + LauncherSelfUpdate.Mark, AutoSize = true,
                Font = new Font("Segoe UI Semibold", 10F), ForeColor = Color.FromArgb(72, 202, 235),
                Location = new Point(461, 82)
            };
            top.Controls.Add(subtitle);
            // 1.1.2: a small link to the launcher's public source code (owner 2026-12-09)
            LinkLabel source = new LinkLabel {
                Text = UiText.T("Исходный код лаунчера", "Launcher source code"), AutoSize = true, Font = new Font("Segoe UI", 8.5F),
                Location = new Point(462, 110), LinkColor = Color.FromArgb(120, 140, 160), ActiveLinkColor = Color.White,
                VisitedLinkColor = Color.FromArgb(120, 140, 160), LinkBehavior = LinkBehavior.HoverUnderline
            };
            source.LinkClicked += delegate { Process.Start(new ProcessStartInfo(SourceUrl) { UseShellExecute = true }); };
            top.Controls.Add(source);
            string savedLanguage = GameLanguage.GetConfigured();
            top.Controls.Add(MakeFlagButton("RUSSIAN", "Русский", Flags.Russia(), new Point(900, 18), savedLanguage));
            top.Controls.Add(MakeFlagButton("ENGLISH", "English", Flags.UnitedKingdom(), new Point(952, 18), savedLanguage));

            FlowLayoutPanel links = new FlowLayoutPanel {
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false,
                Location = new Point(22, 162), Size = new Size(976, 38), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            controlsAddLink(links, UiText.T("САЙТ", "WEBSITE"), WebsiteUrl);
            controlsAddLink(links, "DISCORD", DiscordUrl);
            controlsAddLink(links, UiText.T("НАСТРОЙКИ ЛАУНЧЕРА", "LAUNCHER SETTINGS"), null);
            // 1.0.4: a permanent call for help with connecting (owner 2026-11-30)
            LinkLabel help = new LinkLabel {
                Text = UiText.T("Не получается подключиться? Поможем в Discord", "Can't connect? We'll help you on Discord"),
                AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5F), Margin = new Padding(24, 7, 0, 0),
                LinkColor = Color.FromArgb(232, 170, 60), ActiveLinkColor = Color.White, VisitedLinkColor = Color.FromArgb(232, 170, 60),
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            help.LinkClicked += delegate { Process.Start(new ProcessStartInfo(DiscordUrl) { UseShellExecute = true }); };
            links.Controls.Add(help);
            LinkLabel report = new LinkLabel {
                Text = UiText.T("Отчёт для поддержки", "Support report"), AutoSize = true, Font = new Font("Segoe UI", 9F), Margin = new Padding(20, 9, 0, 0),
                LinkColor = Color.FromArgb(150, 170, 190), ActiveLinkColor = Color.White, VisitedLinkColor = Color.FromArgb(150, 170, 190), LinkBehavior = LinkBehavior.HoverUnderline
            };
            new ToolTip().SetToolTip(report, UiText.T("Сохраняет логи лаунчера и туннеля в один файл на рабочем столе: пришлите его в Discord, канал connection-issues.",
                                                      "Saves the launcher and tunnel logs into one file on the desktop: send it on Discord, channel connection-issues."));
            report.LinkClicked += delegate {
                if (!report.Enabled) return;
                string label = report.Text;
                report.Enabled = false;
                report.Text = UiText.T("Собираю отчёт…", "Collecting the report…");
                Task.Run(() => {
                    string f = null; Exception err = null;
                    try { f = GameTunnel.WriteReport(); } catch (Exception ex) { err = ex; }
                    BeginInvoke((Action)(() => {
                        report.Text = label; report.Enabled = true;
                        if (f != null) Process.Start("explorer.exe", "/select,\"" + f + "\"");
                        else MessageBox.Show(this, err.Message, "SC Launcher");
                    }));
                });
            };
            links.Controls.Add(report);
            Controls.Add(links);

            Panel news = new Panel {
                Location = new Point(22, 210), Size = new Size(680, 305),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.FromArgb(10, 26, 40)
            };
            Controls.Add(news);
            news.Controls.Add(new Label {
                Text = UiText.T("ПОСЛЕДНИЕ НОВОСТИ", "LATEST NEWS"), AutoSize = true,
                Font = new Font("Segoe UI Semibold", 14F), ForeColor = Color.White,
                Location = new Point(20, 17)
            });
            newsTitle.Font = new Font("Segoe UI Emoji", 12F, FontStyle.Bold); // this font draws emoji (monochrome); plain Segoe UI shows boxes
            newsTitle.ForeColor = Color.FromArgb(225, 235, 243);
            newsTitle.Location = new Point(22, 60); newsTitle.Size = new Size(600, 27);
            newsTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            news.Controls.Add(newsTitle);
            newsDate.Font = new Font("Segoe UI", 9F);
            newsDate.ForeColor = Color.FromArgb(103, 151, 180);
            newsDate.Location = new Point(22, 89); newsDate.Size = new Size(600, 22);
            newsDate.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            news.Controls.Add(newsDate);
            newsBody.Font = new Font("Segoe UI Emoji", 10F);
            newsBody.ForeColor = Color.FromArgb(190, 207, 222);
            newsBody.Location = new Point(22, 116); newsBody.Size = new Size(636, 140);
            newsBody.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            news.Controls.Add(newsBody);
            newsLink.Text = UiText.T("ПОДРОБНЕЕ", "READ MORE");
            newsLink.LinkColor = Color.FromArgb(70, 188, 235);
            newsLink.ActiveLinkColor = Color.White;
            newsLink.Location = new Point(22, 260); newsLink.Size = new Size(150, 24);
            newsLink.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            newsLink.LinkClicked += delegate { OpenCurrentNews(); };
            news.Controls.Add(newsLink);
            Button newsPrev = MakeButton("\u2039", Color.FromArgb(32, 64, 87)), newsNext = MakeButton("\u203A", Color.FromArgb(32, 64, 87));
            newsPrev.Size = newsNext.Size = new Size(30, 26);
            newsPrev.Location = new Point(news.Width - 90, 258); newsNext.Location = new Point(news.Width - 52, 258);
            newsPrev.Anchor = newsNext.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            newsPrev.Click += delegate { TurnNews(newsIndex - 1); };
            newsNext.Click += delegate { TurnNews(newsIndex + 1); };
            news.Controls.Add(newsPrev); news.Controls.Add(newsNext);
            newsDots.Location = new Point(180, 262); newsDots.Size = new Size(Math.Max(100, news.Width - 180 - 96), 22);
            newsDots.WrapContents = false; newsDots.BackColor = Color.Transparent;
            newsDots.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            news.Controls.Add(newsDots);
            newsTimer.Interval = 8000;
            newsTimer.Tick += delegate {
                if (newsItems.Count == 0 || DateTime.Now < newsHoldUntil) return;
                newsIndex = (newsIndex + 1) % newsItems.Count;
                ShowNewsItem();
            };

            Panel side = new Panel {
                Location = new Point(720, 205), Size = new Size(278, 342),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right,
                BackColor = Color.FromArgb(10, 26, 40)
            };
            Controls.Add(side);
            side.Controls.Add(new Label { Text = UiText.T("СЕРВЕР", "SERVER"), AutoSize = true, ForeColor = Color.FromArgb(70, 188, 235), Location = new Point(18, 18) });
            side.Controls.Add(new Label { Text = SetupForm.ServerName, Size = new Size(242, 46), Font = new Font("Segoe UI Semibold", 11F), ForeColor = Color.White, Location = new Point(18, 42) });
            status.Text = UiText.T("Проверка…", "Checking…");
            status.AutoSize = false;
            status.Size = new Size(240, 40);
            status.Location = new Point(18, 90);
            status.ForeColor = Color.FromArgb(150, 170, 190);
            side.Controls.Add(status);
            // 1.3: every option of the game (queue boxes, visual mods) lives in its own window
            Button options = MakeButton(UiText.T("НАСТРОЙКИ ИГРЫ", "GAME OPTIONS"), Color.FromArgb(32, 64, 87));
            options.Location = new Point(18, 224); options.Size = new Size(242, 34); options.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;   // the panel shrinks with the window
            options.Click += delegate { ShowGameOptions(); };
            side.Controls.Add(options);
            // game tunnel block under the news and the server panel (only the game server's addresses go through it). 1.2: the
            // tunnel is installed by its own program SC-Tunnel; here it is only switched on and off. The hidden check box keeps the state.
            GameTunnel.MoveOldChoice();
            CheckBox tunnel = new CheckBox { Checked = LauncherSettings.GetBoolean(GameTunnel.SettingKey, false) && GameTunnel.Installed(), Visible = false };
            tunnelBox = tunnel;
            Panel tunnelPanel = new Panel {
                Location = new Point(22, 557), Size = new Size(976, 92), BackColor = Color.FromArgb(18, 40, 58),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            // highlighted: orange frame and a thick orange bar on the left, like the "help on Discord" link
            tunnelPanel.Paint += (o, e) => {
                using (Pen pen = new Pen(Color.FromArgb(232, 170, 60), 1))
                    e.Graphics.DrawRectangle(pen, 0, 0, tunnelPanel.Width - 1, tunnelPanel.Height - 1);
                using (SolidBrush bar = new SolidBrush(Color.FromArgb(232, 170, 60)))
                    e.Graphics.FillRectangle(bar, 0, 0, 5, tunnelPanel.Height);
            };
            tunnelPanel.Resize += delegate { tunnelPanel.Invalidate(); };
            Controls.Add(tunnelPanel);
            // only in the Russian UI (the language switch restarts the launcher); in English only while the tunnel is on, so it can be turned off
            if (UiText.IsEnglish && !tunnel.Checked && !GameTunnel.Installed()) {
                tunnelPanel.Visible = false;
                // 1.1.1: never shrink the window here: the news and server panels are anchored to the bottom, so a smaller
                // window cut off CHECK and PLAY (1.1.0, English UI). Give the hidden block's place to both panels instead.
                news.Height += 102;
                side.Height += 102;
            }
            tunnelPanel.Controls.Add(tunnel);
            tunnelPanel.Controls.Add(new Label {
                Text = UiText.T("РОССИЯ: ОБХОД БЛОКИРОВОК ДЛЯ ИГРЫ (ТЕСТ)", "RUSSIA: GAME CONNECTION FIX (TEST)"), AutoSize = true,
                ForeColor = Color.FromArgb(232, 170, 60), Font = new Font("Segoe UI Semibold", 10.5F), Location = new Point(18, 8)
            });
            Label tunnelText = new Label {
                Location = new Point(18, 33), Size = new Size(700, 54), ForeColor = Color.FromArgb(205, 220, 232), Font = new Font("Segoe UI", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            tunnelPanel.Controls.Add(tunnelText);
            // 1.2: server and protocol are chosen in SC-Tunnel itself; an older service has no window of its own, so offer the update
            Button tunnelSettings = MakeButton("", Color.FromArgb(32, 64, 87));
            tunnelSettings.Location = new Point(740, 42); tunnelSettings.Size = new Size(220, 26); tunnelSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tunnelSettings.Click += delegate { if (GameTunnel.HasWindow() && !GameTunnel.Broken()) GameTunnel.OpenWindow(); else GameTunnel.OpenPage(); };
            tunnelPanel.Controls.Add(tunnelSettings);
            Button tunnelButton = MakeButton(UiText.T("ВКЛЮЧИТЬ", "TURN ON"), Color.FromArgb(32, 64, 87));
            tunnelButton.Location = new Point(740, 8); tunnelButton.Size = new Size(220, 30); tunnelButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tunnelPanel.Controls.Add(tunnelButton);
            Label tunnelState = new Label { Location = new Point(740, 72), Size = new Size(240, 18), AutoEllipsis = true, Font = new Font("Segoe UI", 9F), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            tunnelPanel.Controls.Add(tunnelState);
            LinkLabel tunnelPage = new LinkLabel {
                Text = UiText.T("Что это и как установить?", "What is this and how to install it?"), Font = new Font("Segoe UI", 9F),
                Location = new Point(740, 44), Size = new Size(220, 20), TextAlign = ContentAlignment.MiddleCenter, Anchor = AnchorStyles.Top | AnchorStyles.Right,
                LinkColor = Color.FromArgb(70, 188, 235), ActiveLinkColor = Color.White, LinkBehavior = LinkBehavior.HoverUnderline
            };
            tunnelPage.LinkClicked += delegate { GameTunnel.OpenPage(); };
            tunnelPanel.Controls.Add(tunnelPage);
            Action refreshTunnel = () => {
                // SC-Tunnel has just been installed after the player pressed TURN ON here: finish turning it on
                if (tunnelWaiting && GameTunnel.Installed()) { tunnelWaiting = false; tunnel.Checked = true; }
                // removed outside the launcher (SC-Tunnel, Windows settings): the switch goes off with it
                if (!tunnelBusy && tunnel.Checked && !GameTunnel.Installed()) { tunnelBusy = true; tunnel.Checked = false; tunnelBusy = false; }
                bool on = tunnel.Checked;
                // 1.1.3: switched off while a game still uses it: say so and stop it 15 s after the game is gone
                bool leftover = !on && GameTunnel.IsUp();
                if (!leftover || GameTunnel.GameRunning()) tunnelNoGameSince = DateTime.UtcNow;
                else if ((DateTime.UtcNow - tunnelNoGameSince).TotalSeconds > 15)
                {
                    tunnelNoGameSince = DateTime.UtcNow;
                    GameTunnel.StopService();
                    LauncherMode.WriteLauncherLog("Tunnel: switched off, stopped after the game");
                }
                bool have = GameTunnel.Installed();   // nothing to switch or set up without SC-Tunnel: only INSTALL
                tunnelSettings.Visible = have;
                tunnelSettings.Text = GameTunnel.Broken() ? UiText.T("ПЕРЕУСТАНОВИТЬ", "REINSTALL") : !have || GameTunnel.HasWindow() ? UiText.T("ОТКРЫТЬ SC-TUNNEL", "OPEN SC-TUNNEL") : UiText.T("ОБНОВИТЬ SC-TUNNEL", "UPDATE SC-TUNNEL");
                tunnelPage.Visible = !have;
                tunnelText.Text = !have
                    ? UiText.T("Игра не подключается или вылетает при входе в бой или открытый мир? Возможно, мешает провайдер. Поможет SC-Tunnel, бесплатная отдельная программа: ставится один раз, дальше всё само. Если игра и так работает, она не нужна.",
                               "The game does not connect or drops when entering a battle or the open world? Your provider may be in the way. SC-Tunnel, a free separate program, helps: install it once, then it is automatic. If the game works, you do not need it.")
                    : on
                    ? UiText.T("Включено: туннель сам запускается вместе с игрой и выключается после неё. Через него идёт только игра, остальной интернет, Discord и zapret не затрагиваются.",
                               "On: the tunnel starts together with the game and stops after it. Only the game goes through it; the rest of the internet, Discord and zapret are not touched.")
                    : UiText.T("Выключено: игра подключается напрямую. Если она не подключается или вылетает при входе в бой или открытый мир, включите.",
                               "Off: the game connects directly. If it does not connect or drops when entering a battle or the open world, turn it on.");
                tunnelButton.Text = !have ? UiText.T("УСТАНОВИТЬ", "INSTALL") : on ? UiText.T("ВЫКЛЮЧИТЬ", "TURN OFF") : UiText.T("ВКЛЮЧИТЬ", "TURN ON");
                tunnelState.Text = "\u25CF " + (tunnelWaiting ? UiText.T("ждём установку SC-Tunnel", "waiting for SC-Tunnel") : on ? GameTunnel.Describe() : leftover ? UiText.T("выключится после игры", "stops after the game") : !have ? UiText.T("не установлен", "not installed") : UiText.T("выключен", "off"));
                string st = leftover ? "stopping" : on && GameTunnel.Installed() ? (GameTunnel.Broken() ? "error" : GameTunnel.ReadState()[0]) : "off";
                tunnelState.ForeColor = st == "off" ? Color.FromArgb(150, 170, 190)
                                      : st == "error" ? Color.FromArgb(235, 95, 85)
                                      : (st == "up" || st == "ready" || st == "installed" || st == "stopped") ? Color.FromArgb(110, 205, 125)
                                      : Color.FromArgb(235, 190, 110);
            };
            refreshTunnel();
            Timer tunnelTimer = new Timer { Interval = 1000 };
            tunnelTimer.Tick += delegate { refreshTunnel(); };
            tunnelTimer.Start();
            tunnel.CheckedChanged += delegate {
                if (tunnelBusy) return;
                tunnelBusy = true;
                try { if (tunnel.Checked) tunnel.Checked = EnableTunnel(); else DisableTunnel(); }
                finally { tunnelBusy = false; refreshTunnel(); }
            };
            tunnelButton.Click += delegate { if (!tunnelBusy) tunnel.Checked = !tunnel.Checked; };
            Button check = MakeButton(UiText.T("ПРОВЕРИТЬ ОБНОВЛЕНИЯ", "CHECK FOR UPDATES"), Color.FromArgb(32, 64, 87));
            check.Location = new Point(18, 262); check.Size = new Size(242, 34); check.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            check.Click += async delegate { await CheckAndApplyAsync(true); };
            side.Controls.Add(check);
            play = MakeButton(UiText.T("ИГРАТЬ", "PLAY"), Color.FromArgb(184, 129, 39));
            play.Location = new Point(18, 300); play.Size = new Size(242, 40); play.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            play.Click += async delegate { await PlayAsync(); };
            side.Controls.Add(play);

            Label pathCaption = new Label { Text = UiText.T("Папка установленной игры", "Installed game folder"), AutoSize = true, ForeColor = Color.FromArgb(160, 180, 198), Location = new Point(22, 660), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
            Controls.Add(pathCaption);
            // 1.0.1: a folder picked or typed once is remembered (GamePath in launcher-config.ini), so a copy outside
            // the Steam libraries is found again on the next start; otherwise the Steam libraries are searched.
            string savedPath = LauncherSettings.Get("GamePath");
            gamePath.Text = !String.IsNullOrWhiteSpace(savedPath) && SetupForm.IsGameFolder(savedPath) ? savedPath : SetupForm.FindGamePath();
            gamePath.Location = new Point(25, 684); gamePath.Size = new Size(793, 28);
            gamePath.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            gamePath.BackColor = Color.FromArgb(22, 36, 50); gamePath.ForeColor = Color.White; gamePath.BorderStyle = BorderStyle.FixedSingle;
            gamePath.TextChanged += delegate {
                RefreshGameState();
                try { if (IsGameAvailable()) LauncherSettings.Set("GamePath", Path.GetFullPath(gamePath.Text.Trim())); } catch { }
            };
            Controls.Add(gamePath);
            Button browse = MakeButton(UiText.T("ОБЗОР…", "BROWSE…"), Color.FromArgb(32, 64, 87));
            browse.Location = new Point(834, 682); browse.Size = new Size(164, 32); browse.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            browse.Click += delegate { Browse(); };
            Controls.Add(browse);
            Label steamHint = new Label {
                Text = UiText.T("Запуск через Steam: строка для параметров запуска — в «Настройки лаунчера»", "Launch from Steam: the launch options line is in Launcher settings"), AutoSize = true,
                ForeColor = Color.FromArgb(110, 146, 168), Location = new Point(22, 739), Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            Controls.Add(steamHint);
            gameDetectionTimer.Interval = 5000;
            gameDetectionTimer.Tick += delegate { DetectInstalledGame(); };
            Activated += delegate { DetectInstalledGame(); };
            Shown += async delegate {
                RefreshGameState();
                gameDetectionTimer.Start();
                if (IsGameAvailable())
                {
                    bool slow = ModUpdater.Slow;
                    await Task.WhenAll(CheckAndApplyAsync(false), LoadNewsAsync());
                    if (!slow && ModUpdater.Slow) await LoadNewsAsync();   // 1.3.2: the 5 s of the first try were not enough
                }
                else await LoadNewsAsync();
            };
        }

        private async Task LoadNewsAsync()
        {
            try { newsItems = await Task.Run(() => NewsService.Load()); }
            catch { newsItems = NewsService.Fallback(); }
            if (newsItems == null || newsItems.Count == 0) newsItems = NewsService.Fallback();
            newsIndex = 0;
            BuildNewsDots();
            ShowNewsItem();
            newsTimer.Start();
        }

        private void BuildNewsDots()
        {
            foreach (Control old in newsDots.Controls.Cast<Control>().ToList()) old.Dispose();
            newsDots.Controls.Clear();
            for (int i = 0; i < newsItems.Count; i++)
            {
                int index = i;
                Label dot = new Label {
                    Text = "\u25CF", AutoSize = false, Size = new Size(16, 20), Margin = new Padding(0), TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 9F), Cursor = Cursors.Hand
                };
                dot.Click += delegate { TurnNews(index); };
                newsDots.Controls.Add(dot);
            }
        }

        private void TurnNews(int index)
        {
            if (newsItems.Count == 0) return;
            newsIndex = ((index % newsItems.Count) + newsItems.Count) % newsItems.Count;
            newsHoldUntil = DateTime.Now.AddSeconds(60);
            ShowNewsItem();
        }

        private void ShowNewsItem()
        {
            NewsItem item = newsItems[newsIndex];
            newsTitle.Text = item.Title ?? String.Empty;
            newsDate.Text = item.Date ?? String.Empty;
            newsBody.Text = item.Summary ?? String.Empty;
            newsLink.Visible = !String.IsNullOrWhiteSpace(item.Url);
            for (int i = 0; i < newsDots.Controls.Count; i++)
                newsDots.Controls[i].ForeColor = i == newsIndex ? Color.FromArgb(70, 188, 235) : Color.FromArgb(52, 82, 104);
        }

        private void OpenCurrentNews()
        {
            if (newsItems.Count == 0) return;
            Uri uri;
            if (Uri.TryCreate(newsItems[newsIndex].Url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps)
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }

        private void controlsAddLink(FlowLayoutPanel panel, string text, string url)
        {
            Button button = MakeButton(text, Color.FromArgb(10, 26, 40));
            button.Size = new Size(url == null ? 176 : 122, 32);
            if (url == null) button.Click += delegate { using (SetupForm setup = new SetupForm()) setup.ShowDialog(this); };
            else button.Click += delegate { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); };
            panel.Controls.Add(button);
        }

        private Button MakeFlagButton(string value, string name, Image flag, Point location, string current)
        {
            bool selected = value == current;
            Button button = new Button {
                Image = flag, Location = location, Size = new Size(46, 32), FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(8, 20, 33), Cursor = selected ? Cursors.Default : Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right, TabStop = false
            };
            button.FlatAppearance.BorderSize = 2;
            button.FlatAppearance.BorderColor = selected ? Color.FromArgb(72, 202, 235) : Color.FromArgb(8, 20, 33);
            new ToolTip().SetToolTip(button, name);
            if (!selected)
                button.Click += delegate {
                    LauncherSettings.Set("Language", value);
                    BeginInvoke(new Action(delegate { Application.Restart(); }));
                };
            return button;
        }

        // 1.3: options of the game. Queue boxes (SC-84, SC-177, SC-272) are saved in the launcher settings and written into the
        // client's gameplaywnd.lua at once; visual mods (SC-329) only change how the client looks, their list comes with the mod manifest.
        private void ShowGameOptions()
        {
            using (Form window = new Form {
                Text = UiText.T("Настройки игры", "Game options"), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, BackColor = Color.FromArgb(10, 26, 40), ForeColor = Color.White, Icon = Icon
            })
            {
                int top = 16;
                AddSection(window, ref top, UiText.T("БОИ", "BATTLES"));
                AddOption(window, ref top, UiText.T("Дольше ждать игроков в PvP (до 5 мин)", "Wait longer for PvP players (up to 5 min)"), PvpFlags.LongWaitEnabled, PvpFlags.LongWaitKey, UiText.T(
                    "PvP-бой только из игроков с этой галкой добирается ботами через ~5 минут вместо 1. Если в бою есть игрок без галки, бой начинается как обычно.",
                    "A PvP game of players with this box only is filled with bots after ~5 minutes instead of 1. If a player without it is in the game, it starts as usual."));
                AddOption(window, ref top, UiText.T("Готов играть в соло против звеньев", "Ready to play solo against squads"), PvpFlags.SoloVsSquadsEnabled, PvpFlags.SoloVsSquadsKey, UiText.T(
                    "Если в PvP ждёт звено, а живых соперников для тебя нет, ты попадёшь в бой против этого звена (вместо ботов в его команде соперников), а не в отдельный бой с ботами. Например, звено из 3 против тебя и 3 ботов.",
                    "If a squad is waiting in PvP and there are no live opponents for you, you join a battle against that squad (in place of its bot opponents) instead of a separate battle with bots. For example, a squad of 3 against you and 3 bots."));
                AddOption(window, ref top, UiText.T("Быстрый вылет в PvE (не ждать напарников)", "Quick start in PvE (no wait for teammates)"), PvpFlags.PveFastEnabled, PvpFlags.PveFastKey, UiText.T(
                    "Без галки PvE-миссия ждёт других игроков до минуты и стартует раньше, если набралось четверо или к группе присоединился игрок с быстрым вылетом. С галкой миссия стартует сразу.",
                    "Without the box a PvE mission waits for other players for up to a minute and starts earlier with four players or when a player with quick start joins. With the box the mission starts at once."));
                AddSection(window, ref top, UiText.T("ВИД", "LOOKS"));
                CheckBox classicHangar = AddOption(window, ref top, UiText.T("Обычный ангар (без новогоднего)", "Normal hangar (no New Year one)"),
                    ClassicHangar.Enabled, ClassicHangar.SettingKey, UiText.T(
                    "Вместо новогоднего ангара загружается обычный ангар твоей станции.",
                    "Loads the normal hangar of your station instead of the New Year one."));
                classicHangar.CheckedChanged += delegate {
                    try { if (IsGameAvailable()) ClassicHangar.Ensure(Path.GetFullPath(gamePath.Text.Trim()), classicHangar.Checked); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                foreach (VisualMod item in VisualMods.Known())
                {
                    VisualMod mod = item;
                    CheckBox box = AddOption(window, ref top, UiText.T(mod.NameRu, mod.NameEn), VisualMods.IsOn(mod.Id), null, UiText.T(mod.AboutRu, mod.AboutEn));
                    box.CheckedChanged += delegate { VisualMods.Switch(mod.Id, box.Checked); lastCheckOk = DateTime.MinValue; };
                }
                Label note = new Label {
                    Text = UiText.T("Всё действует со следующего запуска игры из лаунчера.", "Everything applies from the next game start from the launcher."),
                    Location = new Point(18, top + 4), MaximumSize = new Size(480, 0), AutoSize = true, Font = new Font("Segoe UI", 9F), ForeColor = Color.FromArgb(103, 151, 180)
                };
                window.Controls.Add(note);
                window.ClientSize = new Size(516, top + 4 + note.PreferredHeight + 18);
                window.ShowDialog(this);
            }
        }

        private static void AddSection(Form window, ref int top, string text)
        {
            window.Controls.Add(new Label { Text = text, Location = new Point(18, top), AutoSize = true, Font = new Font("Segoe UI", 9F), ForeColor = Color.FromArgb(70, 188, 235) });
            top += 26;
        }

        // One box with its description under it. settingKey: a queue / hangar option saved at once; null: the caller saves it.
        private CheckBox AddOption(Form window, ref int top, string text, bool value, string settingKey, string description)
        {
            CheckBox box = new CheckBox {
                Text = text, Checked = value, Location = new Point(18, top), Size = new Size(480, 24),
                Font = new Font("Segoe UI Semibold", 9.5F), ForeColor = Color.White, Cursor = Cursors.Hand
            };
            Label about = new Label {
                Text = description, Location = new Point(36, top + 26), MaximumSize = new Size(460, 0), AutoSize = true,
                Font = new Font("Segoe UI", 9F), ForeColor = Color.FromArgb(190, 207, 222)
            };
            window.Controls.Add(box); window.Controls.Add(about);
            top += 26 + about.PreferredHeight + 14;
            if (settingKey != null) box.CheckedChanged += delegate {
                LauncherSettings.Set(settingKey, box.Checked ? "true" : "false");
                try
                {
                    if (IsGameAvailable() && !PvpFlags.Ensure(Path.GetFullPath(gamePath.Text.Trim())))
                        status.Text = UiText.T("Файл игры не распознан, галка не применена", "Game file not recognised, the option is not applied");
                }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            return box;
        }

        private static Button MakeButton(string text, Color color)
        {
            Button button = new Button { Text = text, BackColor = color, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(35, 83, 108);
            button.Font = new Font("Segoe UI Semibold", 9F);
            return button;
        }

        private void Browse()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = UiText.T("Выберите папку Star Conflict", "Select the Star Conflict folder");
                dialog.SelectedPath = gamePath.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    gamePath.Text = dialog.SelectedPath;
                    RefreshGameState();
                }
            }
        }

        private bool IsGameAvailable()
        {
            try
            {
                string root = Path.GetFullPath(gamePath.Text.Trim());
                return SetupForm.IsGameFolder(root) && File.Exists(Path.Combine(root, @"win64\game.exe"));
            }
            catch { return false; }
        }

        private void RefreshGameState()
        {
            bool available = IsGameAvailable();
            play.Text = available ? UiText.T("ИГРАТЬ", "PLAY") : UiText.T("УСТАНОВИТЬ ИГРУ", "INSTALL GAME");
            if (!available)
            {
                status.ForeColor = Color.FromArgb(231, 177, 92);
                status.Text = UiText.T("ИГРА НЕ УСТАНОВЛЕНА", "GAME IS NOT INSTALLED");
            }
        }

        private void DetectInstalledGame()
        {
            if (IsGameAvailable())
            {
                RefreshGameState();
                return;
            }

            string detected = SetupForm.FindGamePath();
            if (SetupForm.IsGameFolder(detected) && File.Exists(Path.Combine(detected, @"win64\game.exe")))
                gamePath.Text = detected;
            RefreshGameState();
        }

        private void InstallGameThroughSteam()
        {
            try
            {
                Process.Start(new ProcessStartInfo("steam://install/212070") { UseShellExecute = true });
                status.ForeColor = Color.FromArgb(70, 188, 235);
                status.Text = UiText.T("ОТКРЫТ STEAM. ПОДТВЕРДИТЕ УСТАНОВКУ", "STEAM OPENED. CONFIRM INSTALLATION");
                MessageBox.Show(this,
                    UiText.T("В Steam открыто окно установки Star Conflict. Подтвердите установку. Лаунчер автоматически обнаружит игру после загрузки.", "Steam has opened the Star Conflict installation dialog. Confirm installation. The launcher will detect the game automatically when the download is complete."),
                    UiText.T("Установка Star Conflict", "Install Star Conflict"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, UiText.T("Не удалось открыть Steam", "Could not open Steam"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 1.0.4 (SC-234): the start-up check is not repeated by PLAY within 10 minutes for the same game folder
        private DateTime lastCheckOk = DateTime.MinValue;
        private string lastCheckRoot;

        private async Task CheckAndApplyAsync(bool showResult) { await CheckAndApplyAsync(showResult, false); }

        private bool gameRunning;   // 1.1.2: a game started from this window is still running

        private async Task CheckAndApplyAsync(bool showResult, bool fromPlay)
        {
            if (gameRunning)   // never swap game files under a running game
            {
                if (showResult) MessageBox.Show(this, UiText.T("Сначала закройте игру.", "Close the game first."), "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!IsGameAvailable())
            {
                RefreshGameState();
                if (showResult)
                    MessageBox.Show(this, UiText.T("Star Conflict не установлен. Нажмите «Установить игру».", "Star Conflict is not installed. Click INSTALL GAME."), UiText.T("Игра не найдена", "Game not found"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (fromPlay && lastCheckRoot != null && (DateTime.UtcNow - lastCheckOk).TotalMinutes < 10 &&
                String.Equals(lastCheckRoot, Path.GetFullPath(gamePath.Text.Trim()), StringComparison.OrdinalIgnoreCase))
                return;
            play.Enabled = false;
            status.Text = UiText.T("Проверяем версию лаунчера…", "Checking launcher version…");
            LauncherRelease release = await Task.Run(() => {
                try { return LauncherSelfUpdate.FindNewer(); }
                catch (Exception ex) { WriteLauncherCheckLog(ex); return null; }
            });
            if (release != null && await OfferSelfUpdateAsync(release)) return;
            status.Text = UiText.T("Проверяем пресет и моды…", "Checking preset and mods…");
            try
            {
                string root = Path.GetFullPath(gamePath.Text.Trim());
                string updateResult = await Task.Run(() => {
                    // Mods first: loginwnd.lua is one of them, the preset then sets the configured address in it.
                    try { return ModUpdater.ApplyConfigured(root, (i, n) => ShowSourceStatus(i, n)); }
                    finally { LauncherMode.EnsurePreset(root); PvpFlags.Ensure(root); VersionTag.Ensure(root, true); ClassicHangar.Ensure(root, ClassicHangar.Enabled); }
                });
                lastCheckOk = DateTime.UtcNow; lastCheckRoot = root;
                status.ForeColor = Color.FromArgb(89, 205, 124);
                status.Text = String.IsNullOrEmpty(updateResult) ? UiText.T("ГОТОВО К ЗАПУСКУ", "READY TO PLAY") : updateResult;
                if (showResult) MessageBox.Show(this, status.Text, UiText.T("Проверка завершена", "Check complete"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                status.ForeColor = Color.FromArgb(231, 119, 105);
                status.Text = ex is ModNetworkException
                    ? UiText.T("НЕТ СВЯЗИ С САЙТОМ МОДОВ: ПОПРОБУЙТЕ VPN", "NO CONNECTION TO THE MOD SITE: TRY A VPN")
                    : UiText.T("ТРЕБУЕТСЯ ВНИМАНИЕ", "ATTENTION REQUIRED");
                if (showResult) MessageBox.Show(this, ex.Message, UiText.T("Ошибка проверки", "Check failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { play.Enabled = true; }
        }

        // 1.0.2: which site the mod check is on, so a slow or blocked main site is visible
        private void ShowSourceStatus(int index, int count)
        {
            // 1.0.4: the sources start with the one that worked last time, so show the site itself
            string[] all = ModUpdater.Sources();
            Uri u;
            string host = index < all.Length && Uri.TryCreate(all[index], UriKind.Absolute, out u) ? u.Host : "?";
            string text = index == 0
                ? UiText.T("Проверяем пресет и моды: " + host + "…", "Checking preset and mods: " + host + "…")
                : UiText.T("Предыдущий сайт не ответил, пробуем " + host + " (" + (index + 1) + " из " + count + ")…",
                           "The previous site did not answer, trying " + host + " (" + (index + 1) + " of " + count + ")…");
            try { BeginInvoke((Action)delegate { status.Text = text; }); } catch (InvalidOperationException) { }
        }

        private static void WriteLauncherCheckLog(Exception ex)
        {
            try { LauncherMode.WriteLauncherLog("Launcher update check failed: " + ex.Message); } catch { }
        }

        // Returns true when the launcher is being replaced and restarted (the caller stops).
        private async Task<bool> OfferSelfUpdateAsync(LauncherRelease release)
        {
            string version = release.Version.ToString(3);
            if (!LauncherSelfUpdate.CanReplaceSelf())
            {
                DialogResult open = MessageBox.Show(this,
                    UiText.T("Доступна новая версия лаунчера " + version + ". Папка лаунчера защищена от записи, поэтому обновить его автоматически нельзя. Открыть сайт, чтобы скачать вручную?",
                             "Launcher version " + version + " is available. The launcher folder is write-protected, so it cannot update itself. Open the website to download it?"),
                    UiText.T("Обновление лаунчера", "Launcher update"), MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (open == DialogResult.Yes) Process.Start(new ProcessStartInfo(WebsiteUrl) { UseShellExecute = true });
                return false;
            }
            DialogResult answer = MessageBox.Show(this,
                UiText.T("Доступна новая версия лаунчера " + version + " (у вас " + LauncherSelfUpdate.Current.ToString(3) + "). Обновить сейчас? Лаунчер перезапустится.",
                         "Launcher version " + version + " is available (you have " + LauncherSelfUpdate.Current.ToString(3) + "). Update now? The launcher will restart."),
                UiText.T("Обновление лаунчера", "Launcher update"), MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return false;
            status.Text = UiText.T("Обновляем лаунчер…", "Updating launcher…");
            try
            {
                await Task.Run(() => LauncherSelfUpdate.Install(release));
                try { Process.Start(new ProcessStartInfo(LauncherSelfUpdate.ExePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(LauncherSelfUpdate.ExePath) }); }
                catch { LauncherSelfUpdate.Rollback(); throw; }   // 1.3.4: the new file does not start (removed by an antivirus): keep the old launcher
                Application.Exit();
                return true;
            }
            catch (Exception ex)
            {
                WriteLauncherCheckLog(ex);
                if (LauncherSelfUpdate.BlockedByAntivirus(ex))
                {
                    if (MessageBox.Show(this,
                        UiText.T("Обновиться не дал антивирус: новый файл показался ему подозрительным. Скорее всего, это ложное срабатывание, у лаунчера пока нет цифровой подписи.\n\nИграть можно на текущей версии. Отключать антивирус не нужно: напишите нам в Discord, какой антивирус сработал.\n\nОткрыть Discord?",
                                 "Your antivirus blocked the update: the new file looked suspicious to it. This is most likely a false alarm, the launcher has no digital signature yet.\n\nYou can play on the current version. Do not turn your antivirus off: tell us on Discord which antivirus it was.\n\nOpen Discord?"),
                        UiText.T("Обновление лаунчера", "Launcher update"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        try { Process.Start(new ProcessStartInfo(DiscordUrl) { UseShellExecute = true }); } catch { }
                    return false;
                }
                MessageBox.Show(this, UiText.T("Не удалось обновить лаунчер: ", "Could not update the launcher: ") + ex.Message,
                    UiText.T("Обновление лаунчера", "Launcher update"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        // Turns the tunnel on; without the installed service it opens the page of SC-Tunnel and waits for it. Returns whether it is on.
        private bool EnableTunnel()
        {
            if (!GameTunnel.Installed())
            {
                if (MessageBox.Show(this, UiText.T(
                        "Обход блокировок теперь отдельная программа, SC-Tunnel. Сейчас откроется её страница.\n\n1. Скачайте архив и распакуйте его.\n2. Запустите SC-Tunnel.exe и нажмите «Установить».\n3. Вернитесь сюда: обход включится сам.",
                        "The connection fix is now a separate program, SC-Tunnel. Its page opens now.\n\n1. Download the archive and unpack it.\n2. Start SC-Tunnel.exe and press Install.\n3. Come back here: the fix turns on by itself."),
                        "SC Launcher", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) { tunnelWaiting = false; return false; }
                tunnelWaiting = true;
                GameTunnel.OpenPage();
                return false;
            }
            tunnelWaiting = false;
            LauncherSettings.Set(GameTunnel.SettingKey, "true");
            if (GameTunnel.ServiceOld() && MessageBox.Show(this, UiText.T(
                    "Установлена старая версия обхода. Она работает, но новая надёжнее. Открыть страницу SC-Tunnel, чтобы обновить?",
                    "An old version of the connection fix is installed. It works, but the new one is more reliable. Open the SC-Tunnel page to update?"),
                    "SC Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) GameTunnel.OpenPage();
            GameTunnel.StartService("prepare");   // the very first adapter creation is slow: do it now, not at PLAY
            return true;
        }

        private void DisableTunnel()
        {
            LauncherSettings.Set(GameTunnel.SettingKey, "false");
            if (!GameTunnel.Installed()) return;
            // 1.1.3 (fire.warrior 2026-12-17): switching off only saved the setting, a running tunnel stayed up and the next games
            // still went through it. Without a game it stops at once; during a game it stops when the game closes (timer / wrapper).
            if (GameTunnel.IsUp())
            {
                if (GameTunnel.GameRunning())
                {
                    MessageBox.Show(this, UiText.T("Игра сейчас идёт через туннель. Он выключится сам, когда ты закроешь игру.",
                                                   "The game is using the tunnel right now. It switches off when you close the game."),
                        "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                GameTunnel.StopService();
                LauncherMode.WriteLauncherLog("Tunnel: switched off, stopped");
            }
        }

        // Before PLAY: offer the tunnel when the server looks blocked; when it is on, wait until its component is ready.
        private async Task<bool> PrepareTunnelAsync()
        {
            if (!(LauncherSettings.GetBoolean(GameTunnel.SettingKey, false) && GameTunnel.Installed()))
            {
                if (LauncherSettings.GetBoolean("TunnelNoSuggest", false)) return true;
                status.Text = UiText.T("Проверяем связь с сервером…", "Checking the connection to the server…");
                bool blocked = await Task.Run(() => GameTunnel.LooksBlocked());
                if (!blocked) return true;
                // 1.1.2 (owner 2026-12-14, hurh54 saw the tunnel offer during a restart): a server that is down is not a blocked provider.
                // The site's /api/status (pushed by the server every 2 min) says whether the server is up; if it is down or the
                // status is stale, say so instead of offering the tunnel. If the site cannot be reached, keep the old behaviour.
                int server = await Task.Run(() => ServerStatus());
                if (server == 0)
                {
                    DialogResult d = MessageBox.Show(this, UiText.T(
                        "Сервер сейчас недоступен: идёт рестарт или обслуживание. Обычно это занимает несколько минут.\n\nЗапустить игру всё равно?",
                        "The server is unavailable right now: a restart or maintenance is under way. It usually takes a few minutes.\n\nStart the game anyway?"),
                        "SC Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (d != DialogResult.Yes)
                    {
                        status.Text = UiText.T("Сервер недоступен, попробуйте через несколько минут.", "The server is unavailable, try again in a few minutes.");
                        return false;
                    }
                    return true;
                }
                DialogResult r = MessageBox.Show(this, UiText.T(
                    "Похоже, провайдер мешает подключению к серверу игры.\nВключить обход блокировок для игры? (Через туннель пойдёт только игра.)\n\n«Нет» — играть как есть, «Отмена» — больше не спрашивать.",
                    "It looks like your provider is blocking the connection to the game server.\nTurn on the game connection fix? (Only the game goes through the tunnel.)\n\nNo = play as is, Cancel = don't ask again."),
                    "SC Launcher", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { LauncherSettings.Set("TunnelNoSuggest", "true"); return true; }
                if (r != DialogResult.Yes) return true;
                tunnelBox.Checked = true;
                if (tunnelWaiting)
                {
                    status.Text = UiText.T("Установите SC-Tunnel и нажмите «Играть» ещё раз.", "Install SC-Tunnel and press PLAY again.");
                    return false;
                }
                if (!tunnelBox.Checked) return true;
            }
            DateTime t0 = DateTime.UtcNow;
            while ((DateTime.UtcNow - t0).TotalMinutes < 10)
            {
                string st = GameTunnel.ReadState()[0];
                // done when a running tunnel is up, or the service (e.g. its first-time preparation) has finished
                if (st == "up" || (!GameTunnel.ServiceRunning() && (st == "ready" || st == "stopped" || st == "installed"))) return true;
                if (st == "error")
                {
                    MessageBox.Show(this, UiText.T("Туннель: ", "Tunnel: ") + GameTunnel.Describe() + UiText.T("\nИгра запустится без него.", "\nThe game starts without it."), "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return true;
                }
                status.Text = UiText.T("Туннель: ", "Tunnel: ") + GameTunnel.Describe();
                await Task.Delay(500);
            }
            return true;
        }

        // 1 = the server is up, 0 = down (status says so, or no push for 5 minutes), -1 = the site cannot be reached.
        private static int ServerStatus()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(WebsiteUrl + "/api/status");
                request.Timeout = 6000; request.ReadWriteTimeout = 6000;
                request.UserAgent = "SC-Launcher/" + LauncherSelfUpdate.Current.ToString(3);
                string body; DateTime now = DateTime.UtcNow;
                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (StreamReader reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    body = reader.ReadToEnd();
                    DateTime date;
                    if (DateTime.TryParse(response.Headers["Date"], System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out date)) now = date;
                }
                Match up = Regex.Match(body, "\"up\"\\s*:\\s*(true|false)");
                if (!up.Success) return -1;
                LauncherMode.WriteLauncherLog("Server status: up " + up.Groups[1].Value);
                if (up.Groups[1].Value == "false") return 0;
                Match at = Regex.Match(body, "\"updatedAt\"\\s*:\\s*\"([^\"]+)\"");
                DateTime updated;
                if (at.Success && DateTime.TryParse(at.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out updated)
                    && (now - updated).TotalMinutes > 5) return 0;
                return 1;
            }
            catch { return -1; }
        }

        // 1.1.2 (owner 2026-12-14): while the game runs, PLAY says so in grey, so it is obvious that it does not work.
        private void SetPlayRunning(bool running)
        {
            play.Enabled = !running;
            play.Text = running ? UiText.T("ИГРА ЗАПУЩЕНА", "GAME RUNNING") : UiText.T("ИГРАТЬ", "PLAY");
            play.BackColor = running ? Color.FromArgb(70, 74, 80) : Color.FromArgb(184, 129, 39);
        }

        private async Task PlayAsync()
        {
            if (!IsGameAvailable())
            {
                InstallGameThroughSteam();
                return;
            }
            await CheckAndApplyAsync(false, true);
            play.Enabled = false;
            bool go;
            try { go = await PrepareTunnelAsync(); } finally { play.Enabled = true; }
            if (!go) return;
            try
            {
                string root = Path.GetFullPath(gamePath.Text.Trim());
                string gameExecutable = Path.Combine(root, @"win64\game.exe");
                if (!File.Exists(gameExecutable))
                    throw new FileNotFoundException(UiText.T("Не найден исполняемый файл Star Conflict", "Star Conflict executable was not found"), gameExecutable);
                ProcessStartInfo wrapper = new ProcessStartInfo();
                wrapper.FileName = LauncherSelfUpdate.ExePath;
                wrapper.Arguments = LauncherMode.QuoteArgument(gameExecutable);
                wrapper.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                wrapper.UseShellExecute = false;
                // 1.1.2 (owner 2026-12-05): the launcher stays open (behind the game, not minimized) while the game runs, so the tunnel state
                // and "Report for support" are at hand during the game; PLAY is locked until the game is closed.
                Process running = Process.Start(wrapper);
                if (running == null) { Close(); return; }
                if (LauncherSettings.GetBoolean(CloseAfterStartKey, false)) { running.Dispose(); Close(); return; }   // the wrapper process stays with the game
                SetPlayRunning(true); gameRunning = true;
                status.Text = UiText.T("Игра запущена. Лаунчер можно закрыть, игра продолжит работать.",
                                       "The game is running. You can close the launcher, the game keeps running.");
                await Task.Run(() => { try { running.WaitForExit(); } catch { } });
                running.Dispose();
                gameRunning = false;
                if (IsDisposed) return;
                SetPlayRunning(false);
                status.Text = UiText.T("Игра закрыта.", "The game was closed.");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, UiText.T("Не удалось запустить игру", "Could not start the game"), MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private static Image LoadLogo()
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SCLogo.png");
            if (stream == null) return null;
            using (stream) using (Image image = Image.FromStream(stream)) return new Bitmap(image);
        }

        private static Icon LoadIcon()
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SCAppIcon.ico");
            if (stream == null) return SystemIcons.Application;
            using (stream) using (Icon icon = new Icon(stream)) return (Icon)icon.Clone();
        }
    }

    internal sealed class SetupForm : Form
    {
        internal const string ServerName = "Star Conflict Classic - Unofficial Server";
        private const string OldServerName = "Star Conflict Europe - Unofficial Server";   // up to 1.3.3: replaced in the game's server list
        // launcher-config.ini "ServerAddress=127.0.0.1:3801" points a test copy at a local server.
        internal static string ServerAddress
        {
            get
            {
                string value = LauncherSettings.Get("ServerAddress");
                return String.IsNullOrWhiteSpace(value) ? "57.131.200.242:3801" : value;
            }
        }
        internal const string Marker = "-- SC Community Server Preset v0.6.5";

        private readonly TextBox gamePath = new TextBox();
        private readonly TextBox log = new TextBox();
        private readonly Button primaryAction = new Button();

        public SetupForm()
        {
            Text = UiText.T("Настройки лаунчера", "Launcher settings");
            ClientSize = new Size(850, 681);
            MinimumSize = new Size(740, 646);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5F);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(12, 18, 27);
            ForeColor = Color.FromArgb(225, 232, 240);
            Icon = LoadAppIcon();

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 112;
            header.BackColor = Color.FromArgb(18, 29, 43);
            Controls.Add(header);

            PictureBox logo = new PictureBox();
            logo.Image = LoadLogo();
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.Location = new Point(24, 14);
            logo.Size = new Size(285, 84);
            header.Controls.Add(logo);

            Label heading = new Label();
            heading.Text = "COMMUNITY EDITION";
            heading.Font = new Font("Segoe UI Semibold", 18F);
            heading.ForeColor = Color.White;
            heading.AutoSize = true;
            heading.Location = new Point(333, 28);
            header.Controls.Add(heading);

            Label subtitle = new Label();
            subtitle.Text = UiText.T("Подключение к серверу сообщества", "Community server connection");
            subtitle.Font = new Font("Segoe UI", 10.5F);
            subtitle.ForeColor = Color.FromArgb(143, 165, 188);
            subtitle.AutoSize = true;
            subtitle.Location = new Point(336, 67);
            header.Controls.Add(subtitle);

            Panel serverCard = new Panel();
            serverCard.Location = new Point(24, 134);
            serverCard.Size = new Size(802, 74);
            serverCard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            serverCard.BackColor = Color.FromArgb(22, 34, 48);
            Controls.Add(serverCard);

            Label serverCaption = new Label();
            serverCaption.Text = UiText.T("СЕРВЕР", "SERVER");
            serverCaption.Font = new Font("Segoe UI Semibold", 8F);
            serverCaption.ForeColor = Color.FromArgb(88, 191, 235);
            serverCaption.AutoSize = true;
            serverCaption.Location = new Point(18, 12);
            serverCard.Controls.Add(serverCaption);

            Label server = new Label();
            server.Text = ServerName;
            server.Font = new Font("Segoe UI Semibold", 12F);
            server.ForeColor = Color.White;
            server.AutoSize = true;
            server.Location = new Point(17, 34);
            serverCard.Controls.Add(server);

            Label address = new Label();
            address.Text = ServerAddress;
            address.Font = new Font("Consolas", 11F);
            address.ForeColor = Color.FromArgb(151, 213, 238);
            address.AutoSize = true;
            address.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            address.Location = new Point(610, 37);
            serverCard.Controls.Add(address);

            Label pathLabel = new Label();
            pathLabel.Text = UiText.T("Папка установленной игры", "Installed game folder");
            pathLabel.ForeColor = Color.FromArgb(185, 199, 213);
            pathLabel.AutoSize = true;
            pathLabel.Location = new Point(24, 226);
            Controls.Add(pathLabel);

            gamePath.Text = FindGamePath();
            gamePath.Location = new Point(27, 250);
            gamePath.Size = new Size(680, 29);
            gamePath.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            gamePath.BackColor = Color.FromArgb(27, 41, 56);
            gamePath.ForeColor = Color.White;
            gamePath.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(gamePath);

            Button browse = new Button();
            browse.Text = UiText.T("Обзор…", "Browse…");
            browse.Location = new Point(719, 248);
            browse.Size = new Size(107, 33);
            browse.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            StyleSecondaryButton(browse);
            browse.Click += delegate { Browse(); };
            Controls.Add(browse);

            primaryAction.Location = new Point(27, 304);
            primaryAction.Size = new Size(240, 42);
            primaryAction.FlatStyle = FlatStyle.Flat;
            primaryAction.FlatAppearance.BorderSize = 0;
            primaryAction.ForeColor = Color.White;
            primaryAction.Font = new Font("Segoe UI Semibold", 9.5F);
            primaryAction.Cursor = Cursors.Hand;
            primaryAction.Click += delegate { RunAction(!IsInstalled()); };
            Controls.Add(primaryAction);

            Label note = new Label();
            note.Text = UiText.T("Перед установкой полностью закройте игру. Утилита изменяет только адрес сервера и не запрашивает данные учётной записи.", "Close the game before installation. This utility only changes the server address and never requests account credentials.");
            note.ForeColor = Color.FromArgb(143, 165, 188);
            note.Location = new Point(290, 304);
            note.Size = new Size(536, 45);
            note.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(note);

            // SC-317: off by default; the tunnel is a separate program since 1.2, so nothing needs the open launcher
            CheckBox closeAfterStart = new CheckBox {
                Text = UiText.T("Закрывать лаунчер после запуска игры", "Close the launcher after the game starts"),
                Checked = LauncherSettings.GetBoolean(LauncherForm.CloseAfterStartKey, false), AutoSize = true, Location = new Point(27, 480), Cursor = Cursors.Hand
            };
            closeAfterStart.CheckedChanged += delegate { LauncherSettings.Set(LauncherForm.CloseAfterStartKey, closeAfterStart.Checked ? "true" : "false"); };
            Controls.Add(closeAfterStart);

            log.Multiline = true;
            log.ReadOnly = true;
            log.ScrollBars = ScrollBars.Vertical;
            log.BackColor = Color.FromArgb(8, 14, 22);
            log.ForeColor = Color.FromArgb(166, 214, 232);
            log.BorderStyle = BorderStyle.FixedSingle;
            log.Font = new Font("Consolas", 9F);
            Label steamCaption = new Label();
            steamCaption.Text = UiText.T("ЗАПУСК ЧЕРЕЗ STEAM", "LAUNCH FROM STEAM");
            steamCaption.Font = new Font("Segoe UI Semibold", 8F);
            steamCaption.ForeColor = Color.FromArgb(88, 191, 235);
            steamCaption.AutoSize = true;
            steamCaption.Location = new Point(24, 366);
            Controls.Add(steamCaption);

            Label steamHelp = new Label();
            steamHelp.Text = UiText.T("Steam → Библиотека → Star Conflict → Свойства → Общие → Параметры запуска: вставьте эту строку. Тогда кнопка «Играть» в Steam запускает игру через лаунчер. Если переместите лаунчер, скопируйте строку заново.",
                                      "Steam → Library → Star Conflict → Properties → General → Launch options: paste this line. Steam's Play button then starts the game through the launcher. If you move the launcher, copy the line again.");
            steamHelp.ForeColor = Color.FromArgb(143, 165, 188);
            steamHelp.Location = new Point(24, 388);
            steamHelp.Size = new Size(802, 40);
            steamHelp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(steamHelp);

            TextBox steamCommand = new TextBox();
            steamCommand.Text = LauncherMode.QuoteArgument(LauncherSelfUpdate.ExePath) + " %command%";
            steamCommand.ReadOnly = true;
            steamCommand.Font = new Font("Consolas", 9.5F);
            steamCommand.Location = new Point(27, 434);
            steamCommand.Size = new Size(680, 29);
            steamCommand.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            steamCommand.BackColor = Color.FromArgb(27, 41, 56);
            steamCommand.ForeColor = Color.White;
            steamCommand.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(steamCommand);

            Button copySteam = new Button();
            copySteam.Text = UiText.T("Копировать", "Copy");
            copySteam.Location = new Point(719, 432);
            copySteam.Size = new Size(107, 33);
            copySteam.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            StyleSecondaryButton(copySteam);
            copySteam.Click += delegate {
                Clipboard.SetText(steamCommand.Text);
                copySteam.Text = UiText.T("Скопировано", "Copied");
                WriteLog(UiText.T("Строка для Steam скопирована: ", "Steam line copied: ") + steamCommand.Text);
            };
            Controls.Add(copySteam);

            log.Location = new Point(27, 516);
            log.Size = new Size(799, 137);
            log.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(log);

            RefreshState();
            WriteLog(UiText.T("Готово к установке. Адрес и порт уже заполнены.", "Ready to install. The address and port are already filled in."));
        }

        private static void StyleSecondaryButton(Button button)
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Color.FromArgb(65, 89, 111);
            button.FlatAppearance.BorderSize = 1;
            button.BackColor = Color.FromArgb(26, 40, 55);
            button.ForeColor = Color.FromArgb(220, 229, 237);
            button.Cursor = Cursors.Hand;
        }

        private static Image LoadLogo()
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SCLogo.png");
            if (stream == null) return null;
            using (stream)
            using (Image image = Image.FromStream(stream))
                return new Bitmap(image);
        }

        private static Icon LoadAppIcon()
        {
            Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SCAppIcon.ico");
            if (stream == null) return SystemIcons.Application;
            using (stream)
            using (Icon icon = new Icon(stream))
                return (Icon)icon.Clone();
        }

        internal static string FindGamePath()
        {
            List<string> candidates = new List<string>();

            // Steam may be installed anywhere, and every library can live on another drive.
            foreach (string steamRoot in FindSteamRoots())
            {
                AddCandidate(candidates, FindGameFromManifest(Path.Combine(steamRoot, "steamapps")));
                AddCandidate(candidates, Path.Combine(steamRoot, @"steamapps\common\star conflict"));

                string librariesFile = Path.Combine(steamRoot, @"steamapps\libraryfolders.vdf");
                if (!File.Exists(librariesFile)) continue;
                try
                {
                    string vdf = File.ReadAllText(librariesFile);
                    foreach (Match match in Regex.Matches(vdf, "\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase))
                    {
                        string library = match.Groups[1].Value.Replace(@"\\", @"\");
                        AddCandidate(candidates, FindGameFromManifest(Path.Combine(library, "steamapps")));
                        AddCandidate(candidates, Path.Combine(library, @"steamapps\common\star conflict"));
                    }
                }
                catch { }
            }

            foreach (string path in candidates)
                if (IsGameFolder(path)) return path;

            // Fallback for portable Steam installations and systems with missing registry data. 1.3.4 (SC-345): only when Steam
            // did not lead to the game, and only the usual letters: listing every drive looks like malware to antivirus sandboxes.
            for (char letter = 'C'; letter <= 'H'; letter++)
            {
                string path = letter + @":\SteamLibrary\steamapps\common\star conflict";
                if (IsGameFolder(path)) return path;
            }

            return candidates.Count > 0 ? candidates[0] : @"C:\Program Files (x86)\Steam\steamapps\common\star conflict";
        }

        private static IEnumerable<string> FindSteamRoots()
        {
            List<string> roots = new List<string>();
            string[] keys = {
                @"HKEY_CURRENT_USER\Software\Valve\Steam",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam",
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam"
            };
            foreach (string key in keys)
            {
                AddCandidate(roots, Convert.ToString(Registry.GetValue(key, "SteamPath", null)));
                AddCandidate(roots, Convert.ToString(Registry.GetValue(key, "InstallPath", null)));
                string exe = Convert.ToString(Registry.GetValue(key, "SteamExe", null));
                if (!String.IsNullOrWhiteSpace(exe)) AddCandidate(roots, Path.GetDirectoryName(exe));
            }
            AddCandidate(roots, @"C:\Program Files (x86)\Steam");
            AddCandidate(roots, @"C:\Program Files\Steam");
            return roots;
        }

        private static string FindGameFromManifest(string steamApps)
        {
            if (!Directory.Exists(steamApps)) return null;
            try
            {
                foreach (string manifest in Directory.GetFiles(steamApps, "appmanifest_*.acf"))
                {
                    string text = File.ReadAllText(manifest);
                    Match appId = Regex.Match(text, "\"appid\"\\s*\"212070\"", RegexOptions.IgnoreCase);
                    Match installDir = Regex.Match(text, "\"installdir\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
                    if (appId.Success && installDir.Success)
                        return Path.Combine(steamApps, "common", installDir.Groups[1].Value);
                }
            }
            catch { }
            return null;
        }

        private static void AddCandidate(List<string> paths, string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return;
            try
            {
                path = Path.GetFullPath(path.Trim().Trim('"'));
                if (!paths.Exists(p => String.Equals(p, path, StringComparison.OrdinalIgnoreCase))) paths.Add(path);
            }
            catch { }
        }

        internal static bool IsGameFolder(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
            return File.Exists(Path.Combine(path, @"data\ui\scripts\windows\loginwnd.lua")) &&
                   (File.Exists(Path.Combine(path, "files.list")) || Directory.Exists(Path.Combine(path, "win64")));
        }

        private void Browse()
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = UiText.T("Выберите папку Star Conflict", "Select the Star Conflict folder");
                dialog.SelectedPath = gamePath.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    gamePath.Text = dialog.SelectedPath;
                    RefreshState();
                }
            }
        }

        private bool IsInstalled()
        {
            try
            {
                string loginFile = Path.Combine(Path.GetFullPath(gamePath.Text.Trim()), @"data\ui\scripts\windows\loginwnd.lua");
                if (!File.Exists(loginFile)) return false;
                string text = File.ReadAllText(loginFile, Encoding.UTF8);
                return text.IndexOf(ServerAddress, StringComparison.Ordinal) >= 0 &&
                       (text.IndexOf(ServerName, StringComparison.Ordinal) >= 0 || text.IndexOf(OldServerName, StringComparison.Ordinal) >= 0 || text.IndexOf("Star Conflict Europe Unofficial server", StringComparison.Ordinal) >= 0);
            }
            catch { return false; }
        }

        private void RefreshState()
        {
            bool installed = IsInstalled();
            primaryAction.Text = installed ? UiText.T("УДАЛИТЬ МОДИФИКАЦИЮ", "REMOVE MODIFICATION") : UiText.T("УСТАНОВИТЬ", "INSTALL");
            primaryAction.BackColor = installed ? Color.FromArgb(158, 62, 65) : Color.FromArgb(21, 139, 188);
        }

        private void RunAction(bool installing)
        {
            try
            {
                if (IsGameRunning())
                    throw new InvalidOperationException(UiText.T("Сначала полностью закройте Star Conflict.", "Close Star Conflict first."));

                string root = Path.GetFullPath(gamePath.Text.Trim());
                string loginFile = Path.Combine(root, @"data\ui\scripts\windows\loginwnd.lua");
                if (!File.Exists(loginFile))
                    throw new FileNotFoundException(UiText.T("Не найден файл игры", "Game file was not found"), loginFile);

                if (installing) Install(loginFile);
                else Uninstall(root, loginFile);
                RefreshState();
            }
            catch (Exception ex)
            {
                WriteLog(UiText.T("ОШИБКА: ", "ERROR: ") + ex.Message);
                MessageBox.Show(this, ex.Message, UiText.T("Операция не выполнена", "Operation failed"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void Install(string loginFile)
        {
            string text = File.ReadAllText(loginFile, Encoding.UTF8);
            if (!Regex.IsMatch(text, @"(?m)^[ \t]*lw\.defaultServers\s*=\s*\r?\n[ \t]*\{\s*\r?\n"))
                throw new InvalidDataException(UiText.T("Структура loginwnd.lua не распознана. Возможно, версия клиента изменилась.", "The loginwnd.lua structure is not supported. The client version may have changed."));

            string backupRoot = CreateBackup(loginFile);
            text = ApplyPreset(text);
            WriteUtf8(loginFile, text);

            RemoveLegacyServerAddress();
            WriteLog(UiText.T("Установлено: ", "Installed: ") + ServerName + " (" + ServerAddress + ").");
            WriteLog(UiText.T("Резервная копия: ", "Backup: ") + backupRoot);
            MessageBox.Show(this, UiText.T("Настройка установлена. При следующем запуске сервер будет выбран автоматически.", "The preset is installed. The server will be selected automatically on the next launch."), UiText.T("Готово", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void Uninstall(string root, string loginFile)
        {
            // Mod files first: loginwnd.lua may be one of them, and the preset cleanup below then runs on the stock file.
            int restoredFiles = ModUpdater.RestoreOriginals(root);
            PvpFlags.Ensure(root, false, false, false);
            VersionTag.Ensure(root, false);
            ClassicHangar.Ensure(root, false);
            VisualMods.Forget();
            WriteLog(UiText.T("Возвращено исходных файлов игры: ", "Game files restored: ") + restoredFiles + ".");
            string text = File.ReadAllText(loginFile, Encoding.UTF8);
            string cleaned = RestoreBuiltInServers(RemovePreset(text));
            if (cleaned != text) WriteUtf8(loginFile, cleaned);
            RemoveLegacyServerAddress();
            WriteLog(UiText.T("Настройка сервера удалена.", "Server preset removed."));
            MessageBox.Show(this, UiText.T("Запись Community Server удалена.", "The Community Server entry has been removed."), UiText.T("Готово", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        internal static string RemovePreset(string text)
        {
            text = Regex.Replace(text, @"(?m)^[ \t]*-- SC Community Server Preset v[^\r\n]*\r?\n", "");
            string[] names = {
                ServerName,
                OldServerName,
                "Star Conflict Community Edition",
                "Star Conflict Europe Unofficial server"
            };
            foreach (string name in names)
            {
                // Any address: an entry written by a test copy (ServerAddress override) is replaced too.
                string escapedName = Regex.Escape(name);
                text = Regex.Replace(text, "(?m)^[ \\t]*\\{[ \\t]*name[ \\t]*=[ \\t]*\\\"" + escapedName + "\\\"[ \\t]*,[ \\t]*address[ \\t]*=[ \\t]*\\\"[^\\\"\\r\\n]*\\\"[ \\t]*\\},[ \\t]*\\r?\\n", "");
            }
            return text;
        }

        // The mod's loginwnd.lua carries the old server name for launchers up to 1.3.3 and the preset writes the new one: a file
        // that differs from the mod only by that name is up to date, otherwise it would be installed again on every start.
        internal static bool IsRenamedLoginFile(string relative, string target, string expectedHash)
        {
            if (!relative.Replace('\\', '/').EndsWith("/windows/loginwnd.lua", StringComparison.OrdinalIgnoreCase)) return false;
            Encoding bytes = Encoding.GetEncoding(28591);   // one byte = one character
            string text = File.ReadAllText(target, bytes);
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes.GetBytes(text.Replace("\"" + ServerName + "\"", "\"" + OldServerName + "\"")))).Replace("-", "") == expectedHash;
        }

        internal static string ApplyPreset(string text)
        {
            text = RemovePreset(text);
            text = Regex.Replace(text, @"(?m)^[ \t]*\{[ \t]*name[ \t]*=[ \t]*""(localhost|server)""[ \t]*,[ \t]*address[ \t]*=[ \t]*""(localhost)?""[ \t]*\},[ \t]*\r?\n", "");
            string entry = "\t" + Marker + "\r\n\t{ name = \"" + ServerName + "\", address = \"" + ServerAddress + "\" },\r\n";
            Regex listStart = new Regex(@"(?m)^([ \t]*lw\.defaultServers\s*=\s*\r?\n[ \t]*\{\s*\r?\n)");
            if (!listStart.IsMatch(text)) throw new InvalidDataException("Unsupported loginwnd.lua structure");
            return listStart.Replace(text, "$1" + entry, 1);
        }

        internal static string RestoreBuiltInServers(string text)
        {
            text = Regex.Replace(text, @"(?m)^[ \t]*\{[ \t]*name[ \t]*=[ \t]*""(localhost|server)""[ \t]*,[ \t]*address[ \t]*=[ \t]*""(localhost)?""[ \t]*\},[ \t]*\r?\n", "");
            string entries = "\t{ name = \"localhost\", address = \"localhost\" },\r\n\t{ name = \"server\", address = \"\" },\r\n";
            Regex listStart = new Regex(@"(?m)^([ \t]*lw\.defaultServers\s*=\s*\r?\n[ \t]*\{\s*\r?\n)");
            return listStart.Replace(text, "$1" + entries, 1);
        }

        internal static string CreateBackup(string loginFile)
        {
            string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Targem\StarConflict\community-server-preset");
            string backup = Path.Combine(state, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(backup);
            File.Copy(loginFile, Path.Combine(backup, "loginwnd.lua"), true);
            return backup;
        }

        // The server address comes from loginwnd.lua only: the game drops net_masterServerAddress from
        // user_config.xml on exit. This removes the entry older launcher versions wrote (our address or empty).
        internal static int RemoveLegacyServerAddress()
        {
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] paths = {
                Path.Combine(local, @"Targem\StarConflict\user_config.xml"),
                Path.Combine(documents, @"My Games\StarConflict\user_config.xml")
            };
            Regex legacy = new Regex("(?m)^[ \\t]*<net_masterServerAddress\\s+val=\\\"(" + Regex.Escape(ServerAddress) + ")?\\\"\\s*/>[ \\t]*\\r?\\n");
            int changed = 0;
            foreach (string path in paths)
            {
                if (!File.Exists(path)) continue;
                string text = File.ReadAllText(path, Encoding.UTF8);
                string updated = legacy.Replace(text, "");
                if (updated != text)
                {
                    WriteUtf8(path, updated);
                    changed++;
                }
            }
            return changed;
        }

        internal static void WriteUtf8(string path, string text)
        {
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static bool IsGameRunning()
        {
            return System.Diagnostics.Process.GetProcessesByName("game").Length > 0 ||
                   System.Diagnostics.Process.GetProcessesByName("StarConflict").Length > 0;
        }

        private void WriteLog(string message)
        {
            log.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
        }
    }

    internal static class LauncherMode
    {
        internal static int Run(string[] args)
        {
            LocalServerGuard localServerGuard = null;
            WriteLauncherLog("Launch arguments: " + String.Join(" | ", args));
            try
            {
                string executable = Path.GetFullPath(args[0].Trim('"'));
                if (!File.Exists(executable))
                    throw new FileNotFoundException("Steam game command was not found", executable);

                string gameRoot = FindGameRoot(executable) ?? SetupForm.FindGamePath();
                if (LauncherSettings.GetBoolean("SuppressLocalServer", true))
                    localServerGuard = LocalServerGuard.Disable(gameRoot);
                // Mods first: loginwnd.lua is one of them, the preset then sets the configured address in it.
                // 1.0.1: a network failure no longer blocks the game: the mods installed earlier stay in place.
                try { ModUpdater.ApplyConfigured(gameRoot); }
                catch (Exception ex) { WriteLauncherLog("Mod update failed, starting the game anyway: " + ex.Message); }
                finally { EnsurePreset(gameRoot); PvpFlags.Ensure(gameRoot); VersionTag.Ensure(gameRoot, true); ClassicHangar.Ensure(gameRoot, ClassicHangar.Enabled); }

                GameTunnel.StartForGame();   // RU test: no-op unless the box is ticked
                ProcessStartInfo start = new ProcessStartInfo();
                start.FileName = executable;
                start.Arguments = JoinGameArguments(args, 1);
                start.WorkingDirectory = Path.GetDirectoryName(executable);
                start.UseShellExecute = false;
                start.EnvironmentVariables["SteamAppId"] = "212070";
                start.EnvironmentVariables["SteamGameId"] = "212070";

                using (Process game = Process.Start(start))
                {
                    if (game == null) return 4;
                    game.WaitForExit();
                    return game.ExitCode;
                }
            }
            catch (Exception ex)
            {
                WriteLauncherLog(ex.ToString());
                // A preset update failure must not prevent the player from
                // starting the game through Steam.
                try
                {
                    ProcessStartInfo fallback = new ProcessStartInfo();
                    fallback.FileName = args[0];
                    fallback.Arguments = JoinGameArguments(args, 1);
                    fallback.WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(args[0]));
                    fallback.UseShellExecute = false;
                    fallback.EnvironmentVariables["SteamAppId"] = "212070";
                    fallback.EnvironmentVariables["SteamGameId"] = "212070";
                    using (Process game = Process.Start(fallback))
                    {
                        if (game == null) return 5;
                        game.WaitForExit();
                        return game.ExitCode;
                    }
                }
                catch (Exception launchError)
                {
                    WriteLauncherLog(launchError.ToString());
                    return 6;
                }
            }
            finally
            {
                GameTunnel.StopAfterGame();
                if (localServerGuard != null) localServerGuard.Dispose();
            }
        }

        private static string FindGameRoot(string executable)
        {
            DirectoryInfo directory = new FileInfo(executable).Directory;
            while (directory != null)
            {
                if (SetupForm.IsGameFolder(directory.FullName)) return directory.FullName;
                directory = directory.Parent;
            }
            return null;
        }

        internal static void EnsurePreset(string gameRoot)
        {
            string loginFile = Path.Combine(gameRoot, @"data\ui\scripts\windows\loginwnd.lua");
            if (!File.Exists(loginFile))
                throw new FileNotFoundException("Star Conflict login configuration was not found", loginFile);

            string text = File.ReadAllText(loginFile, Encoding.UTF8);
            string desired = SetupForm.ApplyPreset(text);
            SetupForm.RemoveLegacyServerAddress();
            if (desired == text) return;

            SetupForm.CreateBackup(loginFile);
            SetupForm.WriteUtf8(loginFile, desired);
            WriteLauncherLog("Preset refreshed for " + gameRoot);
        }

        private static string JoinArguments(string[] args, int start)
        {
            StringBuilder result = new StringBuilder();
            for (int i = start; i < args.Length; i++)
            {
                if (result.Length > 0) result.Append(' ');
                result.Append(QuoteArgument(args[i]));
            }
            return result.ToString();
        }

        private static string JoinGameArguments(string[] args, int start)
        {
            if (!LauncherSettings.GetBoolean("SuppressLocalServer", true))
                return JoinArguments(args, start);
            List<string> filtered = new List<string>();
            for (int i = start; i < args.Length; i++)
            {
                if (String.Equals(args[i].Trim(), "-launchLocalServer", StringComparison.OrdinalIgnoreCase))
                    continue;
                filtered.Add(args[i]);
            }
            return JoinArguments(filtered.ToArray(), 0);
        }

        internal static string QuoteArgument(string value)
        {
            if (value.Length > 0 && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;
            StringBuilder result = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in value)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    result.Append('\\', slashes * 2 + 1);
                    result.Append('"');
                    slashes = 0;
                    continue;
                }
                result.Append('\\', slashes);
                slashes = 0;
                result.Append(c);
            }
            result.Append('\\', slashes * 2);
            result.Append('"');
            return result.ToString();
        }

        internal static void WriteLauncherLog(string message)
        {
            try
            {
                string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                            @"Targem\StarConflict\community-server-preset");
                Directory.CreateDirectory(state);
                File.AppendAllText(Path.Combine(state, "launcher.log"),
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }
    }

    internal static class LauncherSettings
    {
        // Built-in values, so the exe works alone; a key in launcher-config.ini overrides them (an empty value disables).
        private static readonly Dictionary<string, string> Defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "NewsFeedUrl", "https://star-conflict-classic.com/news.json https://star-conflict-eu-server.mak17.workers.dev/news.json https://sc.profit-cat.com/news.json https://star-conflict.my1.ru/news.json" },
            // 1.0.2: the RU mirror (plain HTTP, accepted only with a valid signature) second, the Contabo mirror last
            { "ModManifestUrl", "https://star-conflict-classic.com/sc-mods/manifest.txt https://star-conflict-eu-server.mak17.workers.dev/sc-mods/manifest.txt https://star-conflict.my1.ru/sc-mods/manifest.txt https://sc.profit-cat.com/sc-mods/manifest.txt" }
        };

        internal static string Get(string key)
        {
            string config = ConfigPath();
            if (File.Exists(config))
            {
                foreach (string raw in File.ReadAllLines(config, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                        return line.Substring(line.IndexOf('=') + 1).Trim();
                }
            }
            string value;
            return Defaults.TryGetValue(key, out value) ? value : String.Empty;
        }

        internal static bool GetBoolean(string key, bool fallback)
        {
            string value = Get(key);
            if (String.IsNullOrWhiteSpace(value)) return fallback;
            bool parsed;
            if (value.Trim() == "1") return true;
            if (value.Trim() == "0") return false;
            return Boolean.TryParse(value, out parsed) ? parsed : fallback;
        }

        internal static void Set(string key, string value)
        {
            string config = ConfigPath();
            List<string> lines = File.Exists(config)
                ? File.ReadAllLines(config, Encoding.UTF8).ToList()
                : new List<string>();
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].Trim();
                if (!trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase)) continue;
                lines[i] = key + "=" + value;
                found = true;
                break;
            }
            if (!found) lines.Add(key + "=" + value);
            File.WriteAllLines(config, lines.ToArray(), new UTF8Encoding(false));
        }

        internal static string ConfigPath()
        {
            return Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "launcher-config.ini");
        }
    }

    // Language flags drawn in code (36x24), so the switch needs no text and no image files.
    internal static class Flags
    {
        private const int W = 36, H = 24;

        internal static Image Russia()
        {
            Bitmap bitmap = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.FillRectangle(Brushes.White, 0, 0, W, H / 3);
                using (SolidBrush blue = new SolidBrush(Color.FromArgb(0, 57, 166))) g.FillRectangle(blue, 0, H / 3, W, H / 3);
                using (SolidBrush red = new SolidBrush(Color.FromArgb(213, 43, 30))) g.FillRectangle(red, 0, 2 * H / 3, W, H - 2 * H / 3);
            }
            return bitmap;
        }

        internal static Image UnitedKingdom()
        {
            Bitmap bitmap = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bitmap))
            using (SolidBrush blue = new SolidBrush(Color.FromArgb(1, 33, 105)))
            using (Pen whiteDiagonal = new Pen(Color.White, 5))
            using (Pen redDiagonal = new Pen(Color.FromArgb(200, 16, 46), 2))
            using (SolidBrush red = new SolidBrush(Color.FromArgb(200, 16, 46)))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.FillRectangle(blue, 0, 0, W, H);
                g.DrawLine(whiteDiagonal, 0, 0, W, H);
                g.DrawLine(whiteDiagonal, W, 0, 0, H);
                g.DrawLine(redDiagonal, 0, 0, W, H);
                g.DrawLine(redDiagonal, W, 0, 0, H);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                g.FillRectangle(Brushes.White, W / 2 - 4, 0, 8, H);
                g.FillRectangle(Brushes.White, 0, H / 2 - 4, W, 8);
                g.FillRectangle(red, W / 2 - 2, 0, 4, H);
                g.FillRectangle(red, 0, H / 2 - 2, W, 4);
            }
            return bitmap;
        }
    }

    internal static class UiText
    {
        internal static bool IsEnglish
        {
            get { return String.Equals(LauncherSettings.Get("Language"), "ENGLISH", StringComparison.OrdinalIgnoreCase); }
        }

        internal static string T(string russian, string english)
        {
            return IsEnglish ? english : russian;
        }
    }

    internal static class GameLanguage
    {
        internal static string GetConfigured()
        {
            string value = LauncherSettings.Get("Language").Trim().ToUpperInvariant();
            if (value == "ENGLISH" || value == "RUSSIAN") return value;
            foreach (string path in ConfigPaths())
            {
                if (!File.Exists(path)) continue;
                Match match = Regex.Match(File.ReadAllText(path, Encoding.UTF8), "<cl_language\\s+val=\\\"(RUSSIAN|ENGLISH)\\\"\\s*/>", RegexOptions.IgnoreCase);
                if (match.Success) return match.Groups[1].Value.ToUpperInvariant();
            }
            return "RUSSIAN";
        }

        private static string[] ConfigPaths()
        {
            return new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Targem\StarConflict\user_config.xml"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), @"My Games\StarConflict\user_config.xml")
            };
        }
    }

    internal sealed class LocalServerGuard : IDisposable
    {
        private const string Marker = "@rem SC-Launcher: local server suppressed";
        private readonly string script;
        private readonly string backup;
        private bool active;

        private LocalServerGuard(string scriptPath)
        {
            script = scriptPath;
            backup = scriptPath + ".sc-launcher-backup";
        }

        internal static LocalServerGuard Disable(string gameRoot)
        {
            LocalServerGuard guard = new LocalServerGuard(Path.Combine(gameRoot, @"win64\launch_server_and_db.bat"));
            guard.Apply();
            return guard;
        }

        private void Apply()
        {
            if (File.Exists(backup) && IsStub(script))
            {
                File.Delete(script);
                File.Move(backup, script);
            }
            if (!File.Exists(script)) return;
            if (File.Exists(backup))
                throw new IOException("Local-server backup already exists: " + backup);

            File.Move(script, backup);
            try
            {
                File.WriteAllText(script, "@echo off\r\n" + Marker + "\r\nexit /b 0\r\n", Encoding.ASCII);
                active = true;
            }
            catch
            {
                if (!File.Exists(script) && File.Exists(backup)) File.Move(backup, script);
                throw;
            }
        }

        public void Dispose()
        {
            if (!active) return;
            try
            {
                if (IsStub(script) && File.Exists(backup))
                {
                    File.Delete(script);
                    File.Move(backup, script);
                }
            }
            catch { }
            active = false;
        }

        private static bool IsStub(string path)
        {
            if (!File.Exists(path)) return false;
            try { return File.ReadAllText(path, Encoding.ASCII).IndexOf(Marker, StringComparison.Ordinal) >= 0; }
            catch { return false; }
        }
    }

    [DataContract]
    internal sealed class NewsFeed
    {
        [DataMember(Name = "version")]
        public int Version { get; set; }

        [DataMember(Name = "items")]
        public List<NewsItem> Items { get; set; }
    }

    [DataContract]
    internal sealed class NewsItem
    {
        [DataMember(Name = "id")]
        public string Id { get; set; }

        [DataMember(Name = "title")]
        public string Title { get; set; }

        [DataMember(Name = "date")]
        public string Date { get; set; }

        [DataMember(Name = "summary")]
        public string Summary { get; set; }

        [DataMember(Name = "url")]
        public string Url { get; set; }

        // news.json v2: per-language texts and an ISO date ("2026-10-21"); title/summary/date above stay for v1 feeds.
        [DataMember(Name = "ru")]
        public NewsText Ru { get; set; }

        [DataMember(Name = "en")]
        public NewsText En { get; set; }
    }

    [DataContract]
    internal sealed class NewsText
    {
        [DataMember(Name = "title")]
        public string Title { get; set; }

        [DataMember(Name = "summary")]
        public string Summary { get; set; }

        // Optional per-language link (e.g. the /ru/ page); the item's url is the fallback.
        [DataMember(Name = "url")]
        public string Url { get; set; }
    }

    internal static class NewsService
    {
        private const int MaxFeedBytes = 262144;

        internal static List<NewsItem> Load()
        {
            // Like ModManifestUrl: several feeds separated by spaces or '|', tried in order.
            string[] urls = LauncherSettings.Get("NewsFeedUrl").Split(new[] { ' ', '|', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (urls.Length == 0) return Fallback();
            foreach (string url in urls)
            {
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps) continue;
                try
                {
                    byte[] json = Download(uri);
                    List<NewsItem> items = Parse(json);
                    string cache = CachePath();
                    Directory.CreateDirectory(Path.GetDirectoryName(cache));
                    File.WriteAllBytes(cache, json);
                    return items;
                }
                catch { }
            }
            return LoadCacheOrFallback();
        }

        internal static List<NewsItem> Fallback()
        {
            return new List<NewsItem> {
                new NewsItem {
                    Id = "detonation-bots-update",
                    Title = UiText.T("Обновление ботов и режима «Детонация»", "Bots and Detonation mode update"),
                    Date = UiText.T("14 ОКТЯБРЯ 2026", "14 OCTOBER 2026"),
                    Summary = UiText.T("Боты снова подбирают и доставляют бомбу, устанавливают заряд, защищают союзного носителя и атакуют вражеского. Бои против ИИ рассчитаны на восемь игроков и снова выдают стандартные награды. Также боты точнее стреляют, используют модули и ракеты, уклоняются от огня и летают на кораблях соответствующего уровня.", "Bots once again pick up and deliver bombs, plant charges, protect allied carriers and attack enemy carriers. Battles against AI support eight players and award standard rewards again. Bots also aim more accurately, use modules and missiles, evade fire and fly ships appropriate for their tier."),
                    Url = "https://star-conflict-classic.com"
                }
            };
        }

        private static List<NewsItem> LoadCacheOrFallback()
        {
            try
            {
                string cache = CachePath();
                if (File.Exists(cache) && new FileInfo(cache).Length <= MaxFeedBytes)
                    return Parse(File.ReadAllBytes(cache));
            }
            catch { }
            return Fallback();
        }

        private static List<NewsItem> Parse(byte[] json)
        {
            using (MemoryStream stream = new MemoryStream(json))
            {
                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(NewsFeed));
                NewsFeed feed = serializer.ReadObject(stream) as NewsFeed;
                if (feed == null || feed.Items == null || feed.Items.Count == 0)
                    throw new InvalidDataException("News feed is empty");
                return feed.Items.Select(Localize).Where(ValidItem).Take(5).ToList();
            }
        }

        private static readonly string[] MonthsRu = { "ЯНВАРЯ", "ФЕВРАЛЯ", "МАРТА", "АПРЕЛЯ", "МАЯ", "ИЮНЯ", "ИЮЛЯ", "АВГУСТА", "СЕНТЯБРЯ", "ОКТЯБРЯ", "НОЯБРЯ", "ДЕКАБРЯ" };
        private static readonly string[] MonthsEn = { "JANUARY", "FEBRUARY", "MARCH", "APRIL", "MAY", "JUNE", "JULY", "AUGUST", "SEPTEMBER", "OCTOBER", "NOVEMBER", "DECEMBER" };

        private static NewsItem Localize(NewsItem item)
        {
            if (item == null) return null;
            NewsText text = UiText.IsEnglish ? (item.En ?? item.Ru) : (item.Ru ?? item.En);
            if (text != null)
            {
                item.Title = text.Title;
                item.Summary = text.Summary;
                if (!String.IsNullOrWhiteSpace(text.Url)) item.Url = text.Url;
            }
            DateTime date;
            if (DateTime.TryParseExact(item.Date ?? String.Empty, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date))
                item.Date = date.Day + " " + (UiText.IsEnglish ? MonthsEn : MonthsRu)[date.Month - 1] + " " + date.Year;
            return item;
        }

        private static bool ValidItem(NewsItem item)
        {
            if (item == null || String.IsNullOrWhiteSpace(item.Title) || String.IsNullOrWhiteSpace(item.Summary)) return false;
            if (item.Title.Length > 120 || item.Summary.Length > 1000 || (item.Date ?? String.Empty).Length > 40) return false;
            if (String.IsNullOrWhiteSpace(item.Url)) return true;
            Uri uri;
            return Uri.TryCreate(item.Url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps;
        }

        private static byte[] Download(Uri uri)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.Timeout = request.ReadWriteTimeout = ModUpdater.Slow ? 60000 : 5000;
            request.UserAgent = "SC-Launcher/" + LauncherSelfUpdate.Current.ToString(3);
            using (WebResponse response = request.GetResponse())
            using (Stream input = response.GetResponseStream())
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + read > MaxFeedBytes) throw new InvalidDataException("News feed is too large");
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
        }

        private static string CachePath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Targem\StarConflict\community-server-preset\news-cache.json");
        }
    }

    // SC-84: "wait longer for live players in PvP". The checkbox adds sc_long_wait = 1 to the PvP request in the
    // client's gameplaywnd.lua (UI.GameplayWnd:PrepareAndStartArcade); Shard passes it on in enqParams, and the
    // server's MatchMaker gives such a player extra time before bots fill the game (mm_scLongWaitExtra).
    // SC-177: "ready to play solo against squads". The second checkbox adds sc_solo_vs_squads = 1 to the same request;
    // the MatchMaker lets such a single join a squad's game against bots in team 2 instead of a solo game with bots.
    // The file is not a mod file: the change is reversible text, removed on "Remove modification".
    internal static class PvpFlags
    {
        internal const string LongWaitKey = "LongPvpWait";
        internal const string SoloVsSquadsKey = "SoloVsSquads";
        internal const string PveFastKey = "PveFast";
        private const string RelativePath = @"data\ui\scripts\windows\gameplaywnd.lua";
        private const string Prefix = "mmParams = { arcade = 1, ";
        private const string LongWait = "sc_long_wait = 1, ";
        private const string SoloVsSquads = "sc_solo_vs_squads = 1, ";
        private const string Suffix = "region";

        internal static bool LongWaitEnabled { get { return LauncherSettings.GetBoolean(LongWaitKey, false); } }
        internal static bool SoloVsSquadsEnabled { get { return LauncherSettings.GetBoolean(SoloVsSquadsKey, false); } }

        // SC-272: "quick start in PvE". Every PvE request (random, chosen, from a quest) goes through SetGameplay; with the
        // box on it carries sc_pve_fast = 1 and the server's MatchMaker does not let the player wait for others (scPveGatherTime).
        private static readonly Regex SetGameplay = new Regex("(function UI\\.GameplayWnd:SetGameplay\\( gameplayInfo \\)(\\r?\\n))(\\t[^\\r\\n]*-- SC-Launcher PvE\\r?\\n)?");
        private const string PveFast = "\tif gameplayInfo and gameplayInfo.mmParams and gameplayInfo.mmParams.pve then gameplayInfo.mmParams.sc_pve_fast = 1 end -- SC-Launcher PvE";
        internal static bool PveFastEnabled { get { return LauncherSettings.GetBoolean(PveFastKey, false); } }

        internal static bool Ensure(string gameRoot) { return Ensure(gameRoot, LongWaitEnabled, SoloVsSquadsEnabled, PveFastEnabled); }

        // Returns false when the client file has an unknown structure (nothing is changed then).
        internal static bool Ensure(string gameRoot, bool longWait, bool soloVsSquads, bool pveFast)
        {
            string file = Path.Combine(gameRoot, RelativePath);
            if (!File.Exists(file)) return false;
            byte[] bytes = File.ReadAllBytes(file);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            // any earlier state (stock, either flag, both) back to stock, then the wanted flags
            Regex any = new Regex(Regex.Escape(Prefix) + "(" + Regex.Escape(LongWait) + ")?(" + Regex.Escape(SoloVsSquads) + ")?" + Regex.Escape(Suffix));
            if (!any.IsMatch(text)) return false;
            string wanted = Prefix + (longWait ? LongWait : "") + (soloVsSquads ? SoloVsSquads : "") + Suffix;
            if (!SetGameplay.IsMatch(text)) return false;
            string desired = any.Replace(text, wanted);
            desired = SetGameplay.Replace(desired, m => m.Groups[1].Value + (pveFast ? PveFast + m.Groups[2].Value : ""));
            if (desired == text) return true;
            File.WriteAllText(file, desired, new UTF8Encoding(bom));
            return true;
        }
    }

    // 1.0.3: the launcher's own version for the server-side launcher mark (loginwnd.lua reads the global SC_LAUNCHER_EXE,
    // accounts.userdata.scLauncher = "u49/1.0.3"). Written as the first line of gameplaywnd.lua, which is not a mod file (no
    // hash mismatch, nothing re-downloaded) and which the launcher already edits for the PvP boxes; removed on
    // "Remove modification". Never throws: a locked file only means no version in the mark.
    internal static class VersionTag
    {
        private const string RelativePath = @"data\ui\scripts\windows\gameplaywnd.lua";
        private static readonly Regex Line = new Regex("^SC_LAUNCHER_EXE = \"[0-9.]*\" -- SC-Launcher\r?\n");

        internal static void Ensure(string gameRoot, bool on)
        {
            try
            {
                string file = Path.Combine(gameRoot, RelativePath);
                if (!File.Exists(file)) return;
                byte[] bytes = File.ReadAllBytes(file);
                bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                string text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
                string desired = Line.Replace(text, "", 1);
                if (on) desired = "SC_LAUNCHER_EXE = \"" + LauncherSelfUpdate.Current.ToString(3) + "\" -- SC-Launcher\r\n" + desired;
                if (desired != text) File.WriteAllText(file, desired, new UTF8Encoding(bom));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    // 1.1.4: "classic hangar". The New Year mod sets hangar_level_name = "mainmenu_christmas" for the 4 home stations in
    // zones.lua. With the box ticked the launcher deletes those 4 lines after the mod update, so the client is exactly as
    // without the New Year hangar (a Lua override of the hangar choice left a stray destroyer in the hangar: test build 1-2).
    // zones.lua is a mod file: the launcher remembers which manifest hash it stripped and the hash of the result
    // (classic-hangar.txt in the state folder), so the stripped file is not downloaded again while the box is on. With the
    // box off the hash no longer matches and the next mod update (at every game start) puts the New Year file back.
    // Outside the New Year the manifest file has no such lines and nothing is changed. Never throws.
    internal static class ClassicHangar
    {
        internal const string SettingKey = "ClassicHangar";
        private const string ZonesRelative = @"data\gamedata\def\ex\zones.lua";
        private static readonly Regex Christmas = new Regex(
            "(?m)^SpaceZone\\.(Empire_HomeWorld|Federation_HomeWorld|Jericho_HomeWorld|Precursor_Zona3)\\.hangar_level_name=\"mainmenu_christmas\"[ \\t]*\\r?\\n");
        // test builds 1-2 of 1.1.4 appended a Lua line to gameplaywnd.lua: removed on every run
        private const string OldRelativePath = @"data\ui\scripts\windows\gameplaywnd.lua";
        private static readonly Regex OldLine = new Regex("(?m)^[^\\r\\n]*-- SC-Launcher classic hangar\\r?\\n?");

        internal static bool Enabled { get { return LauncherSettings.GetBoolean(SettingKey, false); } }

        private static string RecordPath() { return Path.Combine(ModUpdater.StateRoot(), "classic-hangar.txt"); }

        // ModUpdater: keep the stripped zones.lua instead of downloading the manifest file again.
        internal static bool KeepsModFile(string relative, string target, string expectedHash)
        {
            try
            {
                if (!Enabled || !String.Equals(relative, ZonesRelative, StringComparison.OrdinalIgnoreCase)) return false;
                string record = RecordPath();
                if (!File.Exists(record)) return false;
                string[] f = File.ReadAllText(record).Trim().Split('\t');
                return f.Length == 2 && f[0] == expectedHash && f[1] == ModUpdater.Sha256(target);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Ensure(string gameRoot, bool on)
        {
            try
            {
                string old = Path.Combine(gameRoot, OldRelativePath);
                if (File.Exists(old))
                {
                    byte[] raw = File.ReadAllBytes(old);
                    bool bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                    string text = new UTF8Encoding(false).GetString(raw, bom ? 3 : 0, raw.Length - (bom ? 3 : 0));
                    string cleaned = OldLine.Replace(text, "");
                    if (cleaned != text) File.WriteAllText(old, cleaned, new UTF8Encoding(bom));
                }
                string record = RecordPath();
                if (!on) { if (File.Exists(record)) File.Delete(record); return; }
                string zones = Path.Combine(gameRoot, ZonesRelative);
                if (!File.Exists(zones)) return;
                Encoding bytes = Encoding.GetEncoding(28591);   // byte-safe: zones.lua is cp1251
                string content = File.ReadAllText(zones, bytes);
                if (!Christmas.IsMatch(content)) return;   // already stripped (record kept) or no New Year hangar
                string sourceHash = ModUpdater.Sha256(zones);
                File.WriteAllText(zones, Christmas.Replace(content, ""), bytes);
                File.WriteAllText(record, sourceHash + "\t" + ModUpdater.Sha256(zones));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal sealed class VisualMod
    {
        internal string Id, NameRu, NameEn, AboutRu, AboutEn;
        internal readonly List<string[]> Files = new List<string[]>();      // relative path, SHA-256, URL
        internal readonly List<string[]> Replaces = new List<string[]>();   // relative path, text to find, new text
    }

    // 1.3 (SC-329): optional visual mods, all off by default. They come as '#' lines of the mod manifest (older launchers skip them):
    //   #VMOD id name_ru name_en about_ru about_en | #VFILE id path sha256 url | #VLINE id path find replacement   (tab separated)
    // Files are installed like the common mod files. Text replacements go into files of the common set AFTER it was updated, so a
    // visual mod never ships its own copy of a shared file. visual-mods.txt in the state folder remembers what was done:
    //   F path   |   P path manifest-hash result-hash replacements-hash
    // A patched file is kept as long as all three match; otherwise the updater downloads the common file and it is patched again.
    internal static class VisualMods
    {
        private const string SettingKey = "VisualMods";
        private static readonly Encoding Raw = Encoding.GetEncoding(28591);   // byte-safe: the game's Lua files are cp1251
        private static List<VisualMod> mods = new List<VisualMod>();
        private static bool allowHttp;

        private static string RecordPath() { return Path.Combine(ModUpdater.StateRoot(), "visual-mods.txt"); }
        private static string ListPath() { return Path.Combine(ModUpdater.StateRoot(), "visual-mods-list.txt"); }

        private static List<string> OnIds()
        {
            return LauncherSettings.Get(SettingKey).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToList();
        }

        internal static bool IsOn(string id) { return OnIds().Contains(id); }

        internal static void Switch(string id, bool on)
        {
            List<string> ids = OnIds();
            ids.RemoveAll(x => x == id);
            if (on) ids.Add(id);
            LauncherSettings.Set(SettingKey, String.Join(",", ids.ToArray()));
        }

        // The list of the last successful check, for the window (also without a connection).
        internal static List<VisualMod> Known()
        {
            try { return File.Exists(ListPath()) ? Parse(File.ReadAllLines(ListPath(), Encoding.UTF8)) : new List<VisualMod>(); }
            catch (IOException) { return new List<VisualMod>(); }
        }

        private static List<VisualMod> Parse(IEnumerable<string> lines)
        {
            List<VisualMod> list = new List<VisualMod>();
            foreach (string raw in lines)
            {
                string[] f = raw.TrimEnd('\r', '\n').Split('\t');
                if (f[0] == "#VMOD" && f.Length == 6)
                {
                    list.Add(new VisualMod { Id = f[1], NameRu = f[2], NameEn = f[3], AboutRu = f[4], AboutEn = f[5] });
                    continue;
                }
                if ((f[0] != "#VFILE" && f[0] != "#VLINE") || f.Length != 5) continue;
                VisualMod mod = list.Find(x => x.Id == f[1]);
                if (mod == null) continue;
                string relative = f[2].Replace('/', '\\');
                ModUpdater.ValidateRelativePath(relative);
                if (!relative.StartsWith("data\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Visual mod outside data: " + relative);
                (f[0] == "#VFILE" ? mod.Files : mod.Replaces).Add(new[] { relative, f[3], f[4] });
            }
            return list;
        }

        internal static void Read(string[] manifestLines, bool signedHttp)
        {
            allowHttp = signedHttp;
            mods = Parse(manifestLines);
            File.WriteAllLines(ListPath(), manifestLines.Where(l => l.StartsWith("#V")).ToArray(), new UTF8Encoding(false));
        }

        private static List<VisualMod> Active()
        {
            List<string> ids = OnIds();
            return mods.Where(m => ids.Contains(m.Id)).ToList();
        }

        private static string[] ReplacesFor(string relative)
        {
            return Active().SelectMany(m => m.Replaces).Where(r => String.Equals(r[0], relative, StringComparison.OrdinalIgnoreCase))
                .Select(r => r[1] + "\t" + r[2]).ToArray();
        }

        private static string HashOf(string[] replaces)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(String.Join("\n", replaces)))).Replace("-", "");
        }

        private static List<string[]> Record()
        {
            return File.Exists(RecordPath())
                ? File.ReadAllLines(RecordPath(), Encoding.UTF8).Select(l => l.Split('\t')).Where(f => f.Length > 1).ToList()
                : new List<string[]>();
        }

        // ModUpdater: this file differs from the manifest only because of our replacements, do not download it again.
        internal static bool KeepsModFile(string relative, string target, string expectedHash)
        {
            string[] replaces = ReplacesFor(relative);
            if (replaces.Length == 0) return false;
            string[] p = Record().Find(f => f[0] == "P" && f.Length == 5 && String.Equals(f[1], relative, StringComparison.OrdinalIgnoreCase));
            return p != null && p[2] == expectedHash && p[4] == HashOf(replaces) && p[3] == ModUpdater.Sha256(target);
        }

        // After the common files: install the files of the mods that are on, remove those of the others, then patch the shared files.
        internal static int Apply(string gameRoot)
        {
            int changed = 0;
            string rootPrefix = Path.GetFullPath(gameRoot).TrimEnd('\\') + "\\";
            List<string[]> old = Record(), now = new List<string[]>();
            List<VisualMod> active = Active();
            HashSet<string> wanted = new HashSet<string>(active.SelectMany(m => m.Files).Select(f => f[0]), StringComparer.OrdinalIgnoreCase);
            foreach (string[] f in active.SelectMany(m => m.Files))
            {
                Uri uri;
                if (!Regex.IsMatch(f[1], "^[0-9A-F]{64}$") || !Uri.TryCreate(f[2], UriKind.Absolute, out uri) ||
                    !(uri.Scheme == Uri.UriSchemeHttps || (allowHttp && uri.Scheme == Uri.UriSchemeHttp)))
                    throw new InvalidDataException("Invalid visual mod line: " + f[0]);
                string target = Path.GetFullPath(Path.Combine(gameRoot, f[0]));
                if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Update path escapes the game directory: " + f[0]);
                if (!old.Any(o => o[0] == "F" && String.Equals(o[1], f[0], StringComparison.OrdinalIgnoreCase)))
                {
                    old.Add(new[] { "F", f[0] });
                    Save(old);   // before the download: an interrupted install can still be removed
                }
                now.Add(new[] { "F", f[0] });
                if (File.Exists(target) && ModUpdater.Sha256(target) == f[1]) continue;
                ModUpdater.Install(f[0], target, f[1], uri);
                changed++;
            }
            foreach (string[] o in old.Where(o => o[0] == "F" && !wanted.Contains(o[1])))
            {
                ModUpdater.Uninstall(gameRoot, o[1]);
                changed++;
            }
            foreach (string relative in active.SelectMany(m => m.Replaces).Select(r => r[0]).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string target = Path.Combine(gameRoot, relative);
                if (!File.Exists(target)) continue;
                string[] replaces = ReplacesFor(relative);
                string before = ModUpdater.Sha256(target);
                string[] kept = old.Find(o => o[0] == "P" && o.Length == 5 && String.Equals(o[1], relative, StringComparison.OrdinalIgnoreCase));
                if (kept != null && kept[3] == before && kept[4] == HashOf(replaces)) { now.Add(kept); continue; }
                string text = File.ReadAllText(target, Raw), result = text;
                foreach (string r in replaces)
                {
                    string[] pair = r.Split('\t');
                    result = result.Replace(pair[0], pair[1]);
                }
                if (result == text) continue;
                File.WriteAllText(target, result, Raw);
                now.Add(new[] { "P", relative, before, ModUpdater.Sha256(target), HashOf(replaces) });
                changed++;
            }
            Save(now);
            return changed;
        }

        private static void Save(List<string[]> record)
        {
            if (record.Count == 0) { if (File.Exists(RecordPath())) File.Delete(RecordPath()); return; }
            File.WriteAllLines(RecordPath(), record.Select(f => String.Join("\t", f)).ToArray(), new UTF8Encoding(false));
        }

        // "Remove modification" has put every file back already.
        internal static void Forget()
        {
            if (File.Exists(RecordPath())) File.Delete(RecordPath());
            LauncherSettings.Set(SettingKey, "");
        }
    }

    internal sealed class LauncherRelease
    {
        internal Version Version;
        internal string Sha256;
        internal Uri Url;
    }

    // SC-190: the launcher updates itself. The mod manifest carries one comment line
    //   #LAUNCHER<TAB><version><TAB><SHA-256><TAB><https url of SC-Launcher.exe>
    // (launchers up to 0.7.4 skip '#' lines, so the line does not break them). A newer version is offered
    // in the launcher window only (never in the Steam launch mode): download to a temp file, check the
    // SHA-256, rename the running exe to <name>.old.exe (Windows allows renaming a running exe), put the
    // new one in its place and restart; the next start deletes the .old.exe.
    internal static class LauncherSelfUpdate
    {
        internal static Version Current
        {
            get { return Normalize(Assembly.GetExecutingAssembly().GetName().Version); }
        }

        // 1.0.2: the running process's own file. Application.ExecutablePath goes through a file URI and breaks on folder
        // names with '#' or '%' (Eisidisi 2026-11-21: PLAY said "file not found")
        internal static string ExePath { get { using (Process self = Process.GetCurrentProcess()) return Path.GetFullPath(self.MainModule.FileName); } }

        private static string OldPath
        {
            get { return Path.Combine(Path.GetDirectoryName(ExePath), Path.GetFileNameWithoutExtension(ExePath) + ".old.exe"); }
        }

        // Right after an update the previous process may still be closing and hold its exe, so retry for a while.
        internal static void CleanupOld()
        {
            string old = OldPath;
            if (!File.Exists(old)) return;
            Task.Run(() => {
                for (int attempt = 0; attempt < 30 && File.Exists(old); attempt++)
                {
                    try { File.Delete(old); }
                    catch { System.Threading.Thread.Sleep(500); }
                }
            });
        }

        // 1.1.3: builds for testers (csc /define:LAUNCHER_TEST) say TEST in the header and in the support report and update
        // themselves to the released build of the same version; the release build never carries the mark.
#if LAUNCHER_TEST
        internal static readonly string Mark = " TEST";
#else
        internal static readonly string Mark = "";
#endif

        internal static LauncherRelease FindNewer()
        {
            Exception last = null;
            bool timeout = false;
            foreach (string source in ModUpdater.Sources())
            {
                Uri uri;
                if (!Uri.TryCreate(source, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) continue;
                string manifest;
                bool signedHttp;
                try { manifest = ModUpdater.FetchManifest(uri, out signedHttp); }
                catch (WebException ex) { last = ex; timeout |= ex.Status == WebExceptionStatus.Timeout; continue; }
                catch (InvalidDataException ex) { last = ex; continue; }
                foreach (string raw in manifest.Replace("\r\n", "\n").Split('\n'))
                {
                    string[] f = raw.Trim().Split('\t');
                    if (f.Length != 4 || f[0] != "#LAUNCHER") continue;
                    Version version;
                    Uri url;
                    string hash = f[2].Trim().ToUpperInvariant();
                    if (!Version.TryParse(f[1].Trim(), out version) || !Regex.IsMatch(hash, "^[0-9A-F]{64}$") ||
                        !Uri.TryCreate(f[3].Trim(), UriKind.Absolute, out url) ||
                        !(url.Scheme == Uri.UriSchemeHttps || (signedHttp && url.Scheme == Uri.UriSchemeHttp)))
                        throw new InvalidDataException("Invalid #LAUNCHER line in the mod manifest");
                    version = Normalize(version);
                    return version > Current || (Mark != "" && version == Current) ? new LauncherRelease { Version = version, Sha256 = hash, Url = url } : null;
                }
                return null;   // reachable manifest without a launcher line
            }
            if (timeout) ModUpdater.Slow = true;   // the mod check right after this waits longer from the start
            if (last != null) throw last;
            return null;
        }

        internal static bool CanReplaceSelf()
        {
            try
            {
                string probe = Path.Combine(Path.GetDirectoryName(ExePath), ".sc-launcher-write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        internal static void Install(LauncherRelease release)
        {
            string exe = ExePath;
            string temp = exe + ".download.tmp";
            if (File.Exists(temp)) File.Delete(temp);
            using (WebClient client = ModUpdater.NewClient()) client.DownloadFile(release.Url, temp);
            string actual;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(temp))
                actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (actual != release.Sha256)
            {
                File.Delete(temp);
                throw new InvalidDataException(UiText.T("контрольная сумма скачанного файла не совпала", "the downloaded file failed the SHA-256 check"));
            }
            if (File.Exists(OldPath)) File.Delete(OldPath);
            File.Move(exe, OldPath);
            try { File.Move(temp, exe); }
            catch
            {
                File.Move(OldPath, exe);
                throw;
            }
        }

        // 1.3.4: the running launcher (renamed to .old.exe by Install) back under its own name
        internal static void Rollback()
        {
            try
            {
                string exe = ExePath;
                if (!File.Exists(OldPath)) return;
                if (File.Exists(exe)) File.Delete(exe);
                File.Move(OldPath, exe);
            }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Launcher update: rollback failed: " + ex.Message); }
        }

        // 1.3.4: Windows errors 225 / 226 = "the file contains a virus" / "was deleted because of a virus"
        internal static bool BlockedByAntivirus(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                System.ComponentModel.Win32Exception win = e as System.ComponentModel.Win32Exception;
                int code = win != null ? win.NativeErrorCode : unchecked((uint)e.HResult) >> 16 == 0x8007 ? e.HResult & 0xFFFF : 0;
                if (code == 225 || code == 226) return true;
            }
            return false;
        }

        private static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }
    }

    internal sealed class ModNetworkException : Exception
    {
        internal ModNetworkException(Exception inner) : base(UiText.T(
            "Не удалось связаться ни с основным сайтом, ни с зеркалом. Похоже, соединение блокирует или замедляет провайдер: попробуйте включить VPN и нажать «Проверить обновления». Играть можно и так: уже установленные моды остаются.",
            "Could not reach the main site or the mirror. Your internet provider may be blocking or slowing the connection: try a VPN and press CHECK FOR UPDATES. You can still play: the mods installed earlier stay in place.") +
            UiText.T("\n\nПричина: ", "\n\nReason: ") + ModUpdater.Reason(inner), inner) { }
    }

    internal static class ModUpdater
    {
        // 1.0.2: manifest signature (RSA-3072, PKCS#1 v1.5, SHA-256; the private key stays on the owner's PC). An HTTPS
        // manifest is used as before; an HTTP manifest (the RU mirror, a free host without TLS) is accepted only with a valid
        // <manifest>.sig (base64), and only then may its file and launcher URLs be HTTP: every file is checked against the
        // SHA-256 in the signed manifest, so nothing on the way can swap a file.
        private const string ManifestPublicKey = "<RSAKeyValue><Modulus>q/fLgwRxE5CzHA1zmay1mTuJgA5DychZymcIllm56dk6l7Z7yhPhokCs066tzOSAtf8LWnWREVjGtFPqrahEmHb84Gs9c0aeeoKxfOBoyGz2PQ6kyWr0+hUkym+yNDqCen2GP94zE7GEpOLwzMoA19Y/RI5/2POKN8ahrXZPZLV2ZQ8tJrQ9uUSn/DSawlZ1C1NciwRmJ3+gWUyZifdbbn6WfLMph9/G19kLVnwz9ioHR/mjHsLPjShkjNI128/ThZFv5fNt3qwba5S7uKjlzZrRwzW63Gu1ikX0xzxkn7fqTfZl7L6ls860kC6okDIdctYAEUaAa0GI4WDDxhUYVTr99xrdssq7eWj8LYd8M5Yu3lCKX+MxcPEZuBTJEyvmbMpOZC+ZVp+VVQPzCVroMepSjmvQZ7AkXDvpjJtjazmnfmA9QfYn2imkAseJz4ESkqHqxosVD+XnSS2fj65eIOGdkGF6z2GOZBSvhMKTt6rlQ9Xhi8oEKef0cMOV46On</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        internal static bool SignatureOk(byte[] body, byte[] signature)
        {
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(ManifestPublicKey);
                return rsa.VerifyData(body, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
        }

        internal static string FetchManifest(Uri uri, out bool signedHttp)
        {
            signedHttp = false;
            if (uri.Scheme == Uri.UriSchemeHttps)
                using (WebClient client = NewClient()) return Encoding.UTF8.GetString(client.DownloadData(uri));   // not the PC's own code page (names of visual mods)
            if (uri.Scheme != Uri.UriSchemeHttp) throw new InvalidDataException("Unsupported manifest URL: " + uri);
            byte[] body, signature;
            using (WebClient client = NewClient())
            {
                body = client.DownloadData(uri);
                string sig = client.DownloadString(new Uri(uri.AbsoluteUri + ".sig"));
                try { signature = Convert.FromBase64String(sig.Trim()); }
                catch (FormatException) { throw new InvalidDataException("Manifest signature is not valid base64: " + uri); }
            }
            bool ok;
            using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider())
            {
                rsa.PersistKeyInCsp = false;
                rsa.FromXmlString(ManifestPublicKey);
                ok = rsa.VerifyData(body, CryptoConfig.MapNameToOID("SHA256"), signature);
            }
            if (!ok) throw new InvalidDataException("Manifest signature check failed: " + uri);
            signedHttp = true;
            return new UTF8Encoding(false).GetString(body);
        }

        // 1.0.4 (SC-234): the source that worked last time is tried first (LastModSource in launcher-config.ini), so a player
        // whose ISP blocks the main site does not wait for it on every check
        internal static string[] Sources()
        {
            List<string> list = LauncherSettings.Get("ModManifestUrl").Split(new[] { ' ', '|', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            string last = LauncherSettings.Get("LastModSource");
            if (!String.IsNullOrEmpty(last) && list.Remove(last)) list.Insert(0, last);
            return list.ToArray();
        }

        // 1.3.2: on an old PC or a slow line (seen on Windows 7) a site can need more than 10 s to answer. When every site
        // fails and at least one of them by timeout, they are tried again with 60 s; if that helps, SlowConnection=1 in
        // launcher-config.ini keeps the long limit for the next starts (and for the news).
        private static bool? slow;
        internal static bool Slow
        {
            get { if (slow == null) slow = LauncherSettings.GetBoolean("SlowConnection", false); return slow.Value; }
            set { slow = value; }
        }

        private static void RememberSlow()
        {
            try { if (!LauncherSettings.GetBoolean("SlowConnection", false)) LauncherSettings.Set("SlowConnection", "1"); }
            catch (Exception) { }
        }

        // WebClient.DownloadFile wraps a failed write (no rights, disk full) in a WebException: that is not a network failure
        private static Exception LocalFailure(Exception ex)
        {
            WebException web = ex as WebException;
            if (web == null || web.Status != WebExceptionStatus.UnknownError) return null;
            for (Exception e = ex.InnerException; e != null; e = e.InnerException)
            {
                if (e is System.Net.Sockets.SocketException) return null;
                if (e is UnauthorizedAccessException || (e is IOException && e.InnerException == null)) return e;
            }
            return null;
        }

        // The real reason for the message: "Timeout", "TrustFailure: ..."
        internal static string Reason(Exception ex)
        {
            WebException web = ex as WebException;
            Exception e = ex;
            while (e != null && e.InnerException != null) e = e.InnerException;
            return (web != null ? web.Status + ": " : "") + (e != null ? e.Message : "?");
        }

        private static void RememberSource(string source)
        {
            try { if (LauncherSettings.Get("LastModSource") != source) LauncherSettings.Set("LastModSource", source); }
            catch (Exception) { }   // a read-only folder must not fail the check
        }

        // ModManifestUrl may list several manifests separated by spaces or '|': the main site first, then
        // mirrors. A network failure (e.g. an ISP resetting *.workers.dev) moves on to the next source;
        // files already installed from the previous one pass the hash check and are not downloaded again.
        internal static string ApplyConfigured(string gameRoot) { return ApplyConfigured(gameRoot, null); }

        // onSource(index, count) is called before each source is tried (1.0.2: the window shows which site it checks)
        internal static string ApplyConfigured(string gameRoot, Action<int, int> onSource)
        {
            string[] sources = Sources();
            if (sources.Length == 0) return String.Empty;
            Exception last = null;
            bool allNetwork = true;
            while (true)
            {
                bool timeout = false;
                for (int i = 0; i < sources.Length; i++)
                {
                    string source = sources[i];
                    if (onSource != null) onSource(i, sources.Length);
                    try
                    {
                        string result = ApplyFrom(gameRoot, source);
                        RememberSource(source);
                        if (Slow) RememberSlow();
                        return result;
                    }
                    catch (WebException ex)
                    {
                        last = ex;
                        if (LocalFailure(ex) != null) throw new IOException(LocalFailure(ex).Message, ex);   // the disk, not the network
                        timeout |= ex.Status == WebExceptionStatus.Timeout;
                    }
                    catch (IOException ex) { last = ex; if (!(ex.InnerException is System.Net.Sockets.SocketException)) allNetwork = false; }
                    catch (InvalidDataException ex) { last = ex; allNetwork = false; }
                }
                if (Slow || !timeout) break;
                Slow = true;   // no site answered in 10 s: once more, up to 60 s for each
            }
            // 1.0.1: the main site and every mirror failed on the network: say so plainly (owner 2026-11-21)
            if (allNetwork) throw new ModNetworkException(last);
            throw last;
        }

        private static string ApplyFrom(string gameRoot, string manifestUrl)
        {
            Uri manifestUri;
            if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out manifestUri))
                throw new InvalidDataException("Invalid ModManifestUrl");
            bool signedHttp;
            string manifest = FetchManifest(manifestUri, out signedHttp);
            string[] lines = manifest.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != "SCMOD1")
                throw new InvalidDataException("Unsupported mod manifest format");

            VisualMods.Read(lines, signedHttp);
            int updated = 0;
            for (int index = 1; index < lines.Length; index++)
            {
                string line = lines[index].Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] fields = line.Split('\t');
                if (fields.Length != 3) throw new InvalidDataException("Invalid mod manifest line " + (index + 1));
                string relative = fields[0].Replace('/', '\\');
                ValidateRelativePath(relative);
                string expectedHash = fields[1].Trim().ToUpperInvariant();
                if (!Regex.IsMatch(expectedHash, "^[0-9A-F]{64}$"))
                    throw new InvalidDataException("Invalid SHA-256 for " + relative);
                Uri fileUri;
                if (!Uri.TryCreate(fields[2].Trim(), UriKind.Absolute, out fileUri) ||
                    !(fileUri.Scheme == Uri.UriSchemeHttps || (signedHttp && fileUri.Scheme == Uri.UriSchemeHttp)))
                    throw new InvalidDataException("Update URL must use HTTPS for " + relative);

                string target = Path.GetFullPath(Path.Combine(gameRoot, relative));
                string rootPrefix = Path.GetFullPath(gameRoot).TrimEnd('\\') + "\\";
                if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Update path escapes the game directory: " + relative);
                if (File.Exists(target) && (Sha256(target) == expectedHash || SetupForm.IsRenamedLoginFile(relative, target, expectedHash) || ClassicHangar.KeepsModFile(relative, target, expectedHash) ||
                    VisualMods.KeepsModFile(relative, target, expectedHash))) continue;

                Install(relative, target, expectedHash, fileUri);
                updated++;
            }
            updated += VisualMods.Apply(gameRoot);
            return updated == 0 ? UiText.T("МОДЫ АКТУАЛЬНЫ", "MODS ARE UP TO DATE") : UiText.T("УСТАНОВЛЕНО ФАЙЛОВ: ", "FILES INSTALLED: ") + updated;
        }

        // Downloads one file, checks its hash and puts it in place; the game's own file is kept for "Remove modification".
        internal static void Install(string relative, string target, string expectedHash, Uri fileUri)
        {
            string temp = target + ".scupdate.tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using (WebClient client = NewClient()) client.DownloadFile(fileUri, temp);
            if (Sha256(temp) != expectedHash)
            {
                File.Delete(temp);
                throw new InvalidDataException("Downloaded SHA-256 mismatch for " + relative);
            }
            if (File.Exists(target))
            {
                // The first replaced version is the game's own file: keep it for "Remove modification".
                string original = Path.Combine(OriginalsRoot(), relative);
                if (!File.Exists(original) && !IsListedAsAdded(relative))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(original));
                    File.Copy(target, original, false);
                }
                string backupRoot = Path.Combine(StateRoot(), "mod-backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
                string backup = Path.Combine(backupRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.Copy(target, backup, true);
                File.Replace(temp, target, null);
            }
            else
            {
                if (!File.Exists(Path.Combine(OriginalsRoot(), relative)) && !IsListedAsAdded(relative))
                    File.AppendAllText(AddedListPath(), relative + Environment.NewLine, new UTF8Encoding(false));
                File.Move(temp, target);
            }
        }

        // Undoes Install for one file: the game's own file back, or no file if there was none.
        internal static void Uninstall(string gameRoot, string relative)
        {
            ValidateRelativePath(relative);
            string target = Path.GetFullPath(Path.Combine(gameRoot, relative)), original = Path.Combine(OriginalsRoot(), relative);
            if (File.Exists(original)) { File.Copy(original, target, true); File.Delete(original); return; }
            if (!IsListedAsAdded(relative)) return;
            if (File.Exists(target)) File.Delete(target);
            File.WriteAllLines(AddedListPath(), File.ReadAllLines(AddedListPath(), Encoding.UTF8)
                .Where(l => !String.Equals(l.Trim(), relative, StringComparison.OrdinalIgnoreCase)).ToArray(), new UTF8Encoding(false));
        }

        // Puts back every game file the updater replaced and deletes the files it added. Returns the number of files touched.
        internal static int RestoreOriginals(string gameRoot)
        {
            int restored = 0;
            string rootPrefix = Path.GetFullPath(gameRoot).TrimEnd('\\') + "\\";
            string originals = OriginalsRoot();
            if (Directory.Exists(originals))
            {
                string originalsPrefix = Path.GetFullPath(originals).TrimEnd('\\') + "\\";
                foreach (string original in Directory.GetFiles(originals, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetFullPath(original).Substring(originalsPrefix.Length);
                    string target = Path.GetFullPath(Path.Combine(gameRoot, relative));
                    if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(original, target, true);
                    restored++;
                }
                Directory.Delete(originals, true);
            }
            string added = AddedListPath();
            if (File.Exists(added))
            {
                foreach (string line in File.ReadAllLines(added, Encoding.UTF8))
                {
                    string relative = line.Trim();
                    if (relative.Length == 0) continue;
                    ValidateRelativePath(relative);
                    string target = Path.GetFullPath(Path.Combine(gameRoot, relative));
                    if (!target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(target)) { File.Delete(target); restored++; }
                }
                File.Delete(added);
            }
            return restored;
        }

        private static bool IsListedAsAdded(string relative)
        {
            string added = AddedListPath();
            if (!File.Exists(added)) return false;
            foreach (string line in File.ReadAllLines(added, Encoding.UTF8))
                if (String.Equals(line.Trim(), relative, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static string StateRoot()
        {
            string state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Targem\StarConflict\community-server-preset");
#if LAUNCHER_TEST
            string test = Environment.GetEnvironmentVariable("SC_LAUNCHER_STATE");   // automatic tests must not touch the real state
            if (!String.IsNullOrEmpty(test)) state = test;
            string own = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "state");   // a test copy with its own client
            if (String.IsNullOrEmpty(test) && Directory.Exists(own)) state = own;
#endif
            Directory.CreateDirectory(state);
            return state;
        }

        private static string OriginalsRoot() { return Path.Combine(StateRoot(), "mod-originals"); }

        private static string AddedListPath() { return Path.Combine(StateRoot(), "mod-added.txt"); }

        internal static WebClient NewClient()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            WebClient client = new TimeoutWebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "SC-Launcher/" + LauncherSelfUpdate.Current.ToString(3);
            return client;
        }

        // 1.0.1: the stock WebClient waits 100 s for a response and 300 s for a stalled transfer, per file; an ISP that
        // freezes the connection instead of resetting it (seen from Russia) made the check run for an hour. Short limits
        // move on to the mirror or give up quickly; a manifest and every mod file are small.
        private sealed class TimeoutWebClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest request = base.GetWebRequest(address);
                request.Timeout = Slow ? 60000 : 10000;   // 1.0.4 (SC-234): 15 -> 10 s before moving on to the next site; 1.3.2: see Slow
                HttpWebRequest http = request as HttpWebRequest;
                if (http != null) http.ReadWriteTimeout = Slow ? 60000 : 30000;
                return request;
            }
        }

        internal static void ValidateRelativePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ||
                path.Split('\\').Contains("..") || path.IndexOf(':') >= 0)
                throw new InvalidDataException("Unsafe update path: " + path);
        }

        internal static string Sha256(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
    // ===== Game tunnel for players whose ISP breaks the connection to the server: the launcher's side =====
    // The tunnel itself (service "SCGameTunnel", sing-box) is the separate program SC-Tunnel since 1.2. Interface between the
    // two: the service may be started / stopped by users; start arguments "prepare", "server=", "proto="; its state is in
    // C:\ProgramData\SC-Tunnel\state.txt (state, detail, UTC time, version). Services installed by launchers 1.1.x speak the same.
    internal static class GameTunnel
    {
        internal const string SettingKey = "RuTunnel";
        internal const string ServiceName = "SCGameTunnel";
        internal static readonly string[] GameHosts = { "57.131.200.242", "146.59.99.98" };

        // 1.2: the tunnel is a program of its own (SC-Tunnel, launcher/tunnel). The launcher downloads and installs nothing of it:
        // it opens the program's page and starts / stops the installed service. The page for Russian players is on the mirror
        // inside Russia, the main site (Cloudflare) is often blocked for them.
        internal static string PageUrl
        {
#if LAUNCHER_TEST
            get { return !Directory.Exists(Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "state"))   // a tester's PC
                ? (UiText.IsEnglish ? "https://star-conflict-classic.com/tunnel/" : "https://star-conflict.my1.ru/ru/tunnel/")
                : UiText.IsEnglish ? "http://127.0.0.1:8790/tunnel/" : "http://127.0.0.1:8790/ru/tunnel/"; }   // the local site copy
#else
            get { return UiText.IsEnglish ? "https://star-conflict-classic.com/tunnel/" : "https://star-conflict.my1.ru/ru/tunnel/"; }
#endif
        }
        internal static void OpenPage()
        {
            try { Process.Start(new ProcessStartInfo(PageUrl) { UseShellExecute = true }); }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: page: " + ex.Message); }
        }

        // The installed service writes its version as the 4th field of state.txt (services of launchers 1.1.x: the launcher's
        // version). 1.1.5 is the first one with Hysteria2; an older one still works, but should be replaced by SC-Tunnel.
        private static readonly Version FirstGoodService = new Version(1, 1, 5);
        internal static bool ServiceOld()
        {
            string[] s = ReadState();
            Version v;
            return Installed() && s.Length > 3 && Version.TryParse(s[3], out v) && v < FirstGoodService;
        }

        internal static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SC-Tunnel"); } }
        internal static string StateFile { get { return Path.Combine(Dir, "state.txt"); } }
        internal static string ServiceLog { get { return Path.Combine(Dir, "service.log"); } }
        internal static string TunnelLog { get { return Path.Combine(Dir, "tunnel.log"); } }

        internal static string[] ReadState()
        {
            try
            {
                using (FileStream fs = new FileStream(StateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader r = new StreamReader(fs, Encoding.UTF8))
                {
                    string[] f = r.ReadToEnd().Trim().Split('\t');
                    return f.Length >= 2 ? f : new[] { f[0], "" };
                }
            }
            catch { return new[] { "none", "" }; }
        }

        // the service exists (installed by SC-Tunnel or by a launcher 1.1.x)
        internal static bool Installed()
        {
            try { return System.ServiceProcess.ServiceController.GetServices().Any(s => s.ServiceName == ServiceName); }
            catch { return false; }
        }

        // 1.1.5: the player's choice in "Settings" (launcher-config.ini), handed to the service as start arguments
        // The choice is made in the SC-Tunnel window and kept per Windows user; whoever starts the service passes it on.
        private const string ChoiceRegKey = @"Software\SC-Tunnel";
        private static string Choice(string name, string[] allowed)
        {
            string v = null;
            try { using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChoiceRegKey)) if (k != null) v = k.GetValue(name) as string; } catch { }
            return allowed.Contains(v) ? v : "auto";
        }
        internal static string[] ChoiceArgs()
        {
            return new[] { "server=" + Choice("Server", new[] { "auto", "riga", "contabo" }), "proto=" + Choice("Protocol", new[] { "auto", "vless" }) };
        }

        // Launcher 1.1.5 kept the choice in launcher-config.ini: hand it over once.
        internal static void MoveOldChoice()
        {
            try
            {
                string server = LauncherSettings.Get("TunnelServer"), proto = LauncherSettings.Get("TunnelProtocol");
                if (String.IsNullOrWhiteSpace(server) && String.IsNullOrWhiteSpace(proto)) return;
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ChoiceRegKey))
                {
                    if (!String.IsNullOrWhiteSpace(server) && k.GetValue("Server") == null) k.SetValue("Server", server.Trim().ToLowerInvariant());
                    if (!String.IsNullOrWhiteSpace(proto) && k.GetValue("Protocol") == null) k.SetValue("Protocol", proto.Trim().ToLowerInvariant());
                }
            }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: old settings: " + ex.Message); }
        }

        // services of launchers 1.1.x are a copy of the launcher, they have no tunnel window
        internal static bool HasWindow()
        {
            string[] s = ReadState();
            Version v;
            return s.Length > 3 && Version.TryParse(s[3], out v) && v >= new Version(1, 2, 0);
        }
        internal static void OpenWindow()
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(Dir, "SC-Tunnel-Service.exe")) { UseShellExecute = false }); }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: window: " + ex.Message); OpenPage(); }
        }

        internal static bool StartService(string arg)
        {
            try
            {
                using (System.ServiceProcess.ServiceController sc = new System.ServiceProcess.ServiceController(ServiceName))
                {
                    if (sc.Status == System.ServiceProcess.ServiceControllerStatus.Running) return true;
                    if (sc.Status == System.ServiceProcess.ServiceControllerStatus.StopPending) sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    List<string> a = new List<string>();
                    if (arg != null) a.Add(arg);
                    a.AddRange(ChoiceArgs());
                    if (a.Count == 0) sc.Start(); else sc.Start(a.ToArray());
                    return true;
                }
            }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: start failed: " + ex.Message + (ex.InnerException == null ? "" : " " + ex.InnerException.Message)); return false; }
        }

        internal static bool ServiceRunning()
        {
            try
            {
                using (System.ServiceProcess.ServiceController sc = new System.ServiceProcess.ServiceController(ServiceName))
                    return sc.Status != System.ServiceProcess.ServiceControllerStatus.Stopped;
            }
            catch { return false; }
        }

        internal static void StopService()
        {
            try
            {
                using (System.ServiceProcess.ServiceController sc = new System.ServiceProcess.ServiceController(ServiceName))
                    if (sc.Status == System.ServiceProcess.ServiceControllerStatus.Running) sc.Stop();
            }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: stop failed: " + ex.Message); }
        }

        // The tunnel itself is up (not just the service preparing its component).
        internal static bool IsUp()
        {
            try { return Installed() && ServiceRunning() && ReadState()[0] == "up"; }
            catch { return false; }
        }

        private static void WaitStopped()
        {
            try
            {
                using (System.ServiceProcess.ServiceController sc = new System.ServiceProcess.ServiceController(ServiceName))
                    sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
            }
            catch { }
        }

        // the service exists, but its exe is gone: usually removed by an antivirus (a player's report 2026-12-21)
        internal static bool Broken() { return Installed() && !File.Exists(Path.Combine(Dir, "SC-Tunnel-Service.exe")); }

        internal static string Describe()
        {
            if (Broken()) return UiText.T("файл удалён антивирусом?", "file removed by antivirus?");
            if (!Installed()) return UiText.T("выключен", "off");
            string[] s = ReadState();
            if (ServiceOld() && !ServiceRunning()) return UiText.T("старая версия, обновите", "old version, please update");
            switch (s[0])
            {
                case "installed": case "stopped": case "ready": return UiText.T("готов", "ready");
                case "checking": return UiText.T("проверка…", "checking…");
                case "downloading": return UiText.T("скачиваем " + s[1] + " %", "downloading " + s[1] + " %");
                case "starting": return UiText.T("запуск…", "starting…");
                case "up": return UiText.T("работает (" + s[1] + ")", "running (" + s[1] + ")");
                case "error": return UiText.T("ошибка: ", "error: ") + s[1];
                default: return UiText.T("готов", "ready");
            }
        }

        // Called by the wrapper before the game: starts the service and waits for the tunnel (up to 90 s). Never throws.
        internal static bool startedForGame;

        internal static void StartForGame()
        {
            try
            {
                if (!Installed()) return;
                if (!LauncherSettings.GetBoolean(SettingKey, false))
                {
                    // 1.1.3: switched off, but a tunnel from an earlier game is still up: this game must go directly
                    if (IsUp() && !GameRunning()) { StopService(); WaitStopped(); LauncherMode.WriteLauncherLog("Tunnel: switched off, leftover stopped before the game"); }
                    return;
                }
                // 1.1.2: a tunnel that is already up (another wrapper copy, or the game restarted within the 15 s before the
                // service stops) writes no new state, so the freshness check below warned "did not come up" while it was up
                // (support report 2026-12-08). Accept a running service in state "up" at once.
                if (ServiceRunning())
                {
                    string[] cur = ReadState();
                    if (cur.Length > 1 && cur[0] == "up")
                    {
                        startedForGame = true;
                        LauncherMode.WriteLauncherLog("Tunnel: already up via " + cur[1]);
                        return;
                    }
                }
                DateTime t0 = DateTime.UtcNow;
                MoveOldChoice();
                if (!StartService(null)) { Warn(Broken()
                    ? UiText.T("Файл туннеля пропал, скорее всего его удалил антивирус. Игра стартует без него.\nВерните файл из карантина и переустановите SC-Tunnel.", "The tunnel's file is gone, most likely an antivirus removed it. The game starts without it.\nRestore it from quarantine and reinstall SC-Tunnel.")
                    : UiText.T("Не удалось запустить туннель. Игра стартует без него.", "Could not start the tunnel. The game starts without it.")); return; }
                startedForGame = true;
                DateTime lastStart = DateTime.UtcNow;
                while ((DateTime.UtcNow - t0).TotalSeconds < 90)
                {
                    // the service may just have been stopped by a closing copy of the launcher: start it again
                    if (!ServiceRunning() && (DateTime.UtcNow - lastStart).TotalSeconds > 3) { StartService(null); lastStart = DateTime.UtcNow; t0 = t0 > DateTime.UtcNow.AddSeconds(-60) ? t0 : DateTime.UtcNow.AddSeconds(-60); }
                    string[] s = ReadState();
                    DateTime at;
                    bool fresh = s.Length > 2 && DateTime.TryParse(s[2], null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out at) && at >= t0.AddSeconds(-2);
                    if (fresh && s[0] == "up") { LauncherMode.WriteLauncherLog("Tunnel: up via " + s[1]); return; }
                    if (fresh && s[0] == "error") { Warn(UiText.T("Туннель не запустился: ", "The tunnel did not start: ") + s[1] + UiText.T("\nИгра стартует без него.", "\nThe game starts without it.")); return; }
                    System.Threading.Thread.Sleep(500);
                }
                Warn(UiText.T("Туннель не поднялся за 90 секунд. Игра стартует без него.", "The tunnel did not come up in 90 seconds. The game starts without it."));
            }
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: " + ex.Message); }
        }

        // Star Conflict's game.exe only (its path ends in \win64\game.exe): any other program called game.exe kept the tunnel and
        // its 3-minute watchdog alive (SC-281). A process whose path cannot be read counts as the game (safe side).
        internal static bool GameRunning()
        {
            foreach (Process p in Process.GetProcessesByName("game"))
                using (p)
                {
                    try { if (p.MainModule.FileName.EndsWith(@"\win64\game.exe", StringComparison.OrdinalIgnoreCase)) return true; }
                    catch { return true; }
                }
            return false;
        }

        // The game often restarts itself through Steam (the first game.exe exits at once and Steam starts it again through
        // the launcher): stop the tunnel only when no game process is seen for 15 s; the service also stops itself 3 min later.
        internal static void StopAfterGame()
        {
            // 1.1.2 (SC-281): also when this wrapper did not start the tunnel itself but it is on and running (a wrapper that
            // returned early from StartForGame left it up for good)
            // 1.1.3: and when it was switched off during the game (IsUp: a component download of a fresh install is left alone)
            if (!startedForGame && !(LauncherSettings.GetBoolean(SettingKey, false) && ServiceRunning()) && !IsUp()) return;
            if (OtherLauncherRunning()) { LauncherMode.WriteLauncherLog("Tunnel: another launcher copy is running, tunnel stays on"); return; }
            for (int i = 0; i < 30; i++)
            {
                if (GameRunning()) { LauncherMode.WriteLauncherLog("Tunnel: a game is still running, tunnel stays on"); return; }
                System.Threading.Thread.Sleep(500);
            }
            StopService();
            LauncherMode.WriteLauncherLog("Tunnel: stopped after the game");
        }

        // Another copy of this launcher (e.g. the wrapper Steam starts when the game restarts itself) still needs the tunnel.
        private static bool OtherLauncherRunning()
        {
            try
            {
                using (Process me = Process.GetCurrentProcess())
                    // 1.1.2 (SC-281): the launcher window stays open behind the game, so it was always seen as "another copy" and the
                    // tunnel never stopped after the game; only windowless copies (the wrappers Steam starts) count
                    return Process.GetProcessesByName(me.ProcessName).Any(p => p.Id != me.Id && p.MainWindowHandle == IntPtr.Zero);
            }
            catch { return false; }
        }

        private static void Warn(string text)
        {
            LauncherMode.WriteLauncherLog("Tunnel: " + text.Replace("\n", " "));
            MessageBox.Show(text, "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // Auto-suggest: true when the login server does not answer (connect fails or no reply in 6 s).
        internal static bool LooksBlocked()
        {
            try
            {
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    if (!c.ConnectAsync(GameHosts[0], 3801).Wait(6000) || !c.Connected) return true;
                    System.Net.Sockets.NetworkStream s = c.GetStream();
                    s.ReadTimeout = 6000;
                    byte[] probe = { 3, 0, 0, 19, 14, 224, 0, 0, 0, 0, 0, 1, 0, 8, 0, 3, 0, 0, 0 };
                    s.Write(probe, 0, probe.Length);
                    byte[] buf = new byte[64];
                    return s.Read(buf, 0, buf.Length) <= 0;
                }
            }
            catch { return true; }
        }

        // Runs a timed probe 8 times (0.3 s apart); a probe returns milliseconds or -1 on failure.
        private static string Times(Func<double> probe)
        {
            List<double> ok = new List<double>();
            int failed = 0;
            for (int i = 0; i < 8; i++)
            {
                double ms;
                try { ms = probe(); } catch { ms = -1; }
                if (ms >= 0) ok.Add(ms); else failed++;
                System.Threading.Thread.Sleep(300);
            }
            if (ok.Count == 0) return "all " + failed + " failed";
            return String.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0} / {1:0} / {2:0}, failed {3}", ok.Min(), ok.Average(), ok.Max(), failed);
        }

        internal static string WriteReport()
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("SC Launcher support report " + DateTime.Now.ToString("s") + ", launcher " + LauncherSelfUpdate.Current.ToString(3) + LauncherSelfUpdate.Mark + ", " + Environment.OSVersion);
            b.AppendLine("tunnel setting: " + LauncherSettings.GetBoolean(SettingKey, false) + ", " + String.Join(", ", ChoiceArgs()) + ", service installed: " + Installed() + ", state: " + String.Join(" | ", ReadState()));
            try
            {
                foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    b.AppendLine("adapter: " + n.Name + " | " + n.Description + " | " + n.OperationalStatus);
            }
            catch { }
            Action<string, string, int> tail = (title, path, lines) => {
                b.AppendLine("==== " + title + " (" + path + ")");
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader r = new StreamReader(fs))
                    {
                        string[] all = r.ReadToEnd().Replace("\r\n", "\n").Split('\n');
                        foreach (string l in all.Skip(Math.Max(0, all.Length - lines))) b.AppendLine(l);
                    }
                }
                catch (Exception ex) { b.AppendLine("(" + ex.Message + ")"); }
            };
            // 1.1.2: round-trip times (owner 2026-12-09), to see on which leg the ping grows. Tunnel servers: TCP connect time
            // (never routed into the tunnel). Login server: time from the 19-byte login probe to the first reply byte; a plain connect
            // would be answered locally by the tunnel adapter while the tunnel is on, the reply always crosses the whole path.
            b.AppendLine("==== round trips, 8 tries each (ms: min / avg / max, failed)");
            try
            {
                foreach (string[] s in File.ReadAllLines(Path.Combine(Dir, "tunnel.txt")).Select(l => l.Split('\t')).Where(f => f.Length == 8 && f[0] == "SERVER"))
                    b.AppendLine("tunnel server " + s[1] + " (TCP connect): " + Times(() => {
                        using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                        {
                            Stopwatch w = Stopwatch.StartNew();
                            if (!c.ConnectAsync(s[2], Int32.Parse(s[3])).Wait(4000) || !c.Connected) return -1;
                            return w.Elapsed.TotalMilliseconds;
                        }
                    }));
            }
            catch (Exception ex) { b.AppendLine("tunnel servers: " + ex.Message); }
            b.AppendLine("login server " + GameHosts[0] + ":3801 (login probe reply, via the tunnel when it is up): " + Times(() => {
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    if (!c.ConnectAsync(GameHosts[0], 3801).Wait(6000) || !c.Connected) return -1;
                    System.Net.Sockets.NetworkStream st = c.GetStream();
                    st.ReadTimeout = 6000;
                    byte[] probe = { 3, 0, 0, 19, 14, 224, 0, 0, 0, 0, 0, 1, 0, 8, 0, 3, 0, 0, 0 };
                    byte[] buf = new byte[64];
                    Stopwatch w = Stopwatch.StartNew();
                    st.Write(probe, 0, probe.Length);
                    return st.Read(buf, 0, buf.Length) > 0 ? w.Elapsed.TotalMilliseconds : -1;
                }
            }));
            tail("launcher.log", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Targem\StarConflict\community-server-preset\launcher.log"), 80);
            tail("service.log", ServiceLog, 120);
            tail("tunnel.log", TunnelLog, 120);
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SC-report-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt");
            File.WriteAllText(file, b.ToString(), new UTF8Encoding(false));
            return file;
        }
    }

}
