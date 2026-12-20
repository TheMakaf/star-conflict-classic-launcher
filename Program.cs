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
[assembly: AssemblyDescription("Лаунчер Star Conflict Europe - Unofficial Server")]
[assembly: AssemblyCompany("Star Conflict Community")]
[assembly: AssemblyProduct("SC Launcher")]
[assembly: AssemblyVersion("1.1.5.0")]
[assembly: AssemblyFileVersion("1.1.5.0")]

namespace SCCommunitySetup
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // game tunnel: the Windows service itself, and its elevated install/uninstall
            if (args.Length == 1 && args[0] == GameTunnel.ServiceArg) { System.ServiceProcess.ServiceBase.Run(new TunnelService()); return 0; }
            if (args.Length == 1 && args[0] == GameTunnel.InstallArg) return GameTunnel.Install();
            if (args.Length == 1 && args[0] == GameTunnel.UninstallArg) return GameTunnel.Uninstall();
            LauncherSelfUpdate.CleanupOld();
            if (args.Length > 0)
                return LauncherMode.Run(args);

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
                Application.Run(new LauncherForm());
                GC.KeepAlive(single);
            }
            return 0;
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
        private const string WebsiteUrl = "https://star-conflict-eu-server.mak17.workers.dev";
        private const string DiscordUrl = "https://discord.gg/83YkbJbwxx";
        private const string SourceUrl = "https://github.com/TheMakaf/star-conflict-classic-launcher";
        private readonly Label status = new Label();
        private readonly Button play = new Button();
        private CheckBox tunnelBox;
        private DateTime tunnelNoGameSince = DateTime.UtcNow;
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

        internal LauncherForm()
        {
            Text = SetupForm.ServerName;
            ClientSize = new Size(1020, 775);
            MinimumSize = new Size(900, 725);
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
                Text = "EUROPE", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 20F), ForeColor = Color.FromArgb(226, 235, 242),
                Location = new Point(458, 39)
            };
            top.Controls.Add(title);
            Label subtitle = new Label {
                Text = "COMMUNITY LAUNCHER  •  UNOFFICIAL SERVER  •  v" + LauncherSelfUpdate.Current.ToString(3) + LauncherSelfUpdate.Mark + (GameTunnel.TestBuild ? "  •  RU TEST" : ""), AutoSize = true,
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
            controlsAddLink(links, UiText.T("НАСТРОЙКА", "SETTINGS"), null);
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
                Text = UiText.T("Отчёт для поддержки", "Support report"), AutoSize = true, Font = new Font("Segoe UI", 9F), Margin = new Padding(40, 9, 0, 0),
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
            newsTimer.Interval = 8000;
            newsTimer.Tick += delegate {
                if (newsItems.Count == 0) return;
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
            side.Controls.Add(new Label { Text = SetupForm.ServerName, Size = new Size(242, 58), Font = new Font("Segoe UI Semibold", 11F), ForeColor = Color.White, Location = new Point(18, 45) });
            status.Text = UiText.T("Проверка…", "Checking…");
            status.AutoSize = false;
            status.Size = new Size(240, 40);
            status.Location = new Point(18, 116);
            status.ForeColor = Color.FromArgb(150, 170, 190);
            side.Controls.Add(status);
            CheckBox longWait = MakeOptionBox(UiText.T("Дольше ждать игроков в PvP\n(до 5 мин)", "Wait longer for PvP players\n(up to 5 min)"),
                PvpFlags.LongWaitEnabled, 156, PvpFlags.LongWaitKey, UiText.T(
                "PvP-бой только из игроков с этой галкой добирается ботами через ~5 минут вместо 1.\nЕсли в бою есть игрок без галки, бой начинается как обычно.\nДействует со следующего запуска игры.",
                "A PvP game of players with this box only is filled with bots after ~5 minutes instead of 1.\nIf a player without it is in the game, it starts as usual.\nTakes effect from the next game start."));
            side.Controls.Add(longWait);
            CheckBox soloVsSquads = MakeOptionBox(UiText.T("Готов играть в соло\nпротив звеньев", "Ready to play solo\nagainst squads"),
                PvpFlags.SoloVsSquadsEnabled, 190, PvpFlags.SoloVsSquadsKey, UiText.T(
                "Если в PvP ждёт звено, а живых соперников для тебя нет, ты попадёшь в бой против этого звена (вместо ботов в его команде соперников), а не в отдельный бой с ботами.\nНапример, звено из 3 против тебя и 3 ботов.\nДействует со следующего запуска игры.",
                "If a squad is waiting in PvP and there are no live opponents for you, you join a battle against that squad (in place of its bot opponents) instead of a separate battle with bots.\nFor example, a squad of 3 against you and 3 bots.\nTakes effect from the next game start."));
            side.Controls.Add(soloVsSquads);
            // 1.1.4: "classic hangar": the normal station hangars instead of the New Year one (a line in gameplaywnd.lua,
            // see ClassicHangar); without this launcher nothing changes.
            CheckBox classicHangar = MakeOptionBox(UiText.T("Обычный ангар\n(без новогоднего)", "Normal hangar\n(no New Year one)"),
                ClassicHangar.Enabled, 224, ClassicHangar.SettingKey, UiText.T(
                "Вместо новогоднего ангара загружается обычный ангар твоей станции.\nДействует со следующего запуска игры через лаунчер.",
                "Loads the normal hangar of your station instead of the New Year one.\nTakes effect from the next game start from the launcher."));
            classicHangar.CheckedChanged += delegate {
                try { if (IsGameAvailable()) ClassicHangar.Ensure(Path.GetFullPath(gamePath.Text.Trim()), classicHangar.Checked); }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            side.Controls.Add(classicHangar);
            // 1.1: game tunnel block under the news and the server panel (only the game server's addresses go through it):
            // one UAC installs a service, then it is automatic. The hidden check box keeps the on/off logic of the test builds.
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
            if (UiText.IsEnglish && !tunnel.Checked) {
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
            tunnelPanel.Controls.Add(new Label {
                Text = UiText.T(
                    "Для игроков из России: если игра не подключается или вылетает при входе в бой или открытый мир, включите. Трафик игры пойдёт через наш туннель (Рига), остальной интернет, Discord и zapret не затрагиваются. Windows один раз спросит разрешение, дальше всё само.",
                    "For players in Russia: turn it on if the game does not connect or drops when entering a battle or the open world. The game traffic goes through our tunnel (Riga); the rest of the internet, Discord and zapret are not touched. Windows asks for permission once, then it is automatic."),
                Location = new Point(18, 33), Size = new Size(700, 54), ForeColor = Color.FromArgb(205, 220, 232), Font = new Font("Segoe UI", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            });
            // 1.1.5 (SC-287, a player's request): tunnel settings in a small window: server (auto / Riga / fallback) and protocol
            Button tunnelSettings = MakeButton(UiText.T("НАСТРОЙКИ ТУННЕЛЯ", "TUNNEL SETTINGS"), Color.FromArgb(32, 64, 87));
            tunnelSettings.Location = new Point(740, 42); tunnelSettings.Size = new Size(220, 26); tunnelSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tunnelSettings.Click += delegate { using (TunnelSettingsForm f = new TunnelSettingsForm()) f.ShowDialog(this); };
            tunnelPanel.Controls.Add(tunnelSettings);
            Button tunnelButton = MakeButton(UiText.T("ВКЛЮЧИТЬ", "TURN ON"), Color.FromArgb(32, 64, 87));
            tunnelButton.Location = new Point(740, 8); tunnelButton.Size = new Size(220, 30); tunnelButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            tunnelPanel.Controls.Add(tunnelButton);
            Label tunnelState = new Label { Location = new Point(740, 72), Size = new Size(240, 18), AutoEllipsis = true, Font = new Font("Segoe UI", 9F), Anchor = AnchorStyles.Top | AnchorStyles.Right };
            tunnelPanel.Controls.Add(tunnelState);
            Action refreshTunnel = () => {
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
                tunnelButton.Text = on ? UiText.T("ВЫКЛЮЧИТЬ", "TURN OFF") : UiText.T("ВКЛЮЧИТЬ", "TURN ON");
                tunnelState.Text = "\u25CF " + (on ? GameTunnel.Describe() : leftover ? UiText.T("выключится после игры", "stops after the game") : UiText.T("выключен", "off"));
                string st = leftover ? "stopping" : on && GameTunnel.Installed() ? GameTunnel.ReadState()[0] : "off";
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
            check.Location = new Point(18, 262); check.Size = new Size(242, 34);
            check.Click += async delegate { await CheckAndApplyAsync(true); };
            side.Controls.Add(check);
            play = MakeButton(UiText.T("ИГРАТЬ", "PLAY"), Color.FromArgb(184, 129, 39));
            play.Location = new Point(18, 300); play.Size = new Size(242, 40);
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
                Text = UiText.T("Запуск через Steam: строка для параметров запуска — в «Настройка»", "Launch from Steam: the launch options line is in Settings"), AutoSize = true,
                ForeColor = Color.FromArgb(110, 146, 168), Location = new Point(22, 739), Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            Controls.Add(steamHint);
            gameDetectionTimer.Interval = 5000;
            gameDetectionTimer.Tick += delegate { DetectInstalledGame(); };
            Activated += delegate { DetectInstalledGame(); };
            Shown += async delegate {
                RefreshGameState();
                gameDetectionTimer.Start();
                if (IsGameAvailable()) await Task.WhenAll(CheckAndApplyAsync(false), LoadNewsAsync());
                else await LoadNewsAsync();
            };
        }

        private async Task LoadNewsAsync()
        {
            try { newsItems = await Task.Run(() => NewsService.Load()); }
            catch { newsItems = NewsService.Fallback(); }
            if (newsItems == null || newsItems.Count == 0) newsItems = NewsService.Fallback();
            newsIndex = 0;
            ShowNewsItem();
            newsTimer.Start();
        }

        private void ShowNewsItem()
        {
            NewsItem item = newsItems[newsIndex];
            newsTitle.Text = item.Title ?? String.Empty;
            newsDate.Text = item.Date ?? String.Empty;
            newsBody.Text = item.Summary ?? String.Empty;
            newsLink.Visible = !String.IsNullOrWhiteSpace(item.Url);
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
            button.Size = new Size(140, 32);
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

        // SC-84 / SC-177 PvP options: saved in the launcher settings and written into the client's gameplaywnd.lua at once
        private CheckBox MakeOptionBox(string text, bool value, int top, string settingKey, string tip)
        {
            CheckBox box = new CheckBox {
                Text = text, Checked = value, AutoSize = false, Size = new Size(250, 38), Location = new Point(18, top), Font = new Font("Segoe UI", 9F),
                ForeColor = Color.FromArgb(190, 207, 222), Cursor = Cursors.Hand
            };
            new ToolTip { AutoPopDelay = 20000 }.SetToolTip(box, tip);
            box.CheckedChanged += delegate {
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
                if (GameTunnel.TestBuild) return null;   // RU test build: no self-update, isolated tests only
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
                Process.Start(new ProcessStartInfo(LauncherSelfUpdate.ExePath) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(LauncherSelfUpdate.ExePath) });
                Application.Exit();
                return true;
            }
            catch (Exception ex)
            {
                WriteLauncherCheckLog(ex);
                MessageBox.Show(this, UiText.T("Не удалось обновить лаунчер: ", "Could not update the launcher: ") + ex.Message,
                    UiText.T("Обновление лаунчера", "Launcher update"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        // Installs the tunnel service (one UAC) and lets it download the component; returns whether the box stays ticked.
        private bool EnableTunnel()
        {
            if (!GameTunnel.Installed())
            {
                if (MessageBox.Show(this, UiText.T(
                        "Будет установлена служба «SC Game Tunnel» и скачан компонент туннеля (~30 МБ).\nWindows один раз спросит разрешение. Дальше туннель включается сам вместе с игрой и выключается после неё.\n\nПродолжить?",
                        "The \"SC Game Tunnel\" service will be installed and the tunnel component (~30 MB) downloaded.\nWindows asks for permission once. After that the tunnel starts with the game and stops after it.\n\nContinue?"),
                        "SC Launcher", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return false;
                int code = GameTunnel.RunElevated(GameTunnel.InstallArg);
                if (code != 0 || !GameTunnel.Installed())
                {
                    MessageBox.Show(this, code == -1 ? UiText.T("Без разрешения Windows туннель не установить.", "The tunnel cannot be installed without Windows permission.")
                                                     : UiText.T("Не удалось установить службу туннеля (код " + code + ").", "Could not install the tunnel service (code " + code + ")."),
                        "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
            }
            LauncherSettings.Set(GameTunnel.SettingKey, "true");
            GameTunnel.StartService("prepare");   // downloads the component now; the status line shows the progress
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
            if (MessageBox.Show(this, UiText.T("Удалить службу туннеля с компьютера? (Windows спросит разрешение.) Если нет, туннель просто не будет включаться.",
                                               "Remove the tunnel service from this computer? (Windows asks for permission.) If not, the tunnel simply stays off."),
                    "SC Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                GameTunnel.RunElevated(GameTunnel.UninstallArg);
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
                if (!tunnelBox.Checked) return true;
            }
            if (GameTunnel.ServiceOutdated())
            {
                status.Text = UiText.T("Обновляем службу туннеля…", "Updating the tunnel service…");
                MessageBox.Show(this, UiText.T("Лаунчер обновился, службу туннеля нужно обновить. Windows спросит разрешение.",
                                               "The launcher was updated, the tunnel service needs an update. Windows asks for permission."),
                                "SC Launcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (GameTunnel.RunElevated(GameTunnel.InstallArg) == 0) GameTunnel.StartService("prepare");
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

    // 1.1.5: tunnel settings window (server and protocol); saved in launcher-config.ini, used at the next tunnel start
    internal sealed class TunnelSettingsForm : Form
    {
        internal TunnelSettingsForm()
        {
            Text = UiText.T("Настройки туннеля", "Tunnel settings");
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(440, 330);
            BackColor = Color.FromArgb(18, 40, 58); ForeColor = Color.FromArgb(205, 220, 232); Font = new Font("Segoe UI", 9.5F);
            string srv = GameTunnel.Choice(GameTunnel.ServerKey, GameTunnel.ServerChoices), pro = GameTunnel.Choice(GameTunnel.ProtoKey, GameTunnel.ProtoChoices);
            // two groups of radio buttons, each in its own panel so they switch independently
            Func<string, int, Label> head = (t, top) => new Label { Text = t, AutoSize = true, Location = new Point(16, top), ForeColor = Color.FromArgb(232, 170, 60), Font = new Font("Segoe UI Semibold", 10F) };
            Func<string, bool, int, RadioButton> opt = (t, on, top) => new RadioButton { Text = t, Checked = on, AutoSize = true, Location = new Point(26, top) };
            Controls.Add(head(UiText.T("Сервер туннеля", "Tunnel server"), 14));
            RadioButton sAuto = opt(UiText.T("Автоматически (первый доступный)", "Automatic (first one that answers)"), srv == "auto", 0);
            RadioButton sRiga = opt(UiText.T("Рига", "Riga"), srv == "riga", 26);
            RadioButton sFall = opt(UiText.T("Запасной сервер", "Fallback server"), srv == "contabo", 52);
            Panel p1 = new Panel { Location = new Point(0, 40), Size = new Size(440, 80) };
            p1.Controls.AddRange(new Control[] { sAuto, sRiga, sFall });
            Controls.Add(p1);
            Controls.Add(head(UiText.T("Протокол", "Protocol"), 130));
            RadioButton pAuto = opt(UiText.T("Hysteria2 (рекомендуется)", "Hysteria2 (recommended)"), pro == "auto", 0);
            RadioButton pVless = opt(UiText.T("Только VLESS", "VLESS only"), pro == "vless", 26);
            Panel p2 = new Panel { Location = new Point(0, 156), Size = new Size(440, 54) };
            p2.Controls.AddRange(new Control[] { pAuto, pVless });
            RadioButton pBbr = null, pSys = null, pSplit = null; int extra = 0;
#if LAUNCHER_TEST
            // SC-287 tests: Hysteria2 with BBR instead of the fixed 20 Mbit/s, and with the "system" network stack of the adapter
            pBbr = opt("TEST: Hysteria2 + BBR", pro == "hy2bbr", 52);
            pSys = opt("TEST: Hysteria2 + stack system", pro == "hy2sys", 78);
            pSplit = opt("TEST: TCP via VLESS + UDP via Hysteria2", pro == "hy2split", 104);
            p2.Controls.AddRange(new Control[] { pBbr, pSys, pSplit });
            extra = 78; p2.Height = 132; ClientSize = new Size(ClientSize.Width, ClientSize.Height + 78);
            foreach (Control c in Controls) if (c.Top >= 210 && c != p2) c.Top += 78;
#endif
            Controls.Add(p2);
            Controls.Add(new Label {
                Text = UiText.T("Если Hysteria2 недоступна, туннель сам перейдёт на VLESS. Если игра вылетает или лагает, попробуйте другой сервер или «Только VLESS». Применяется со следующего запуска игры.",
                                "If Hysteria2 is not available, the tunnel switches to VLESS by itself. If the game drops or lags, try another server or \"VLESS only\". Applies from the next game start."),
                Location = new Point(16, 218 + extra), Size = new Size(410, 52), ForeColor = Color.FromArgb(150, 170, 190), Font = new Font("Segoe UI", 8.5F)
            });
            Button ok = new Button { Text = UiText.T("Сохранить", "Save"), Location = new Point(220, 290 + extra), Size = new Size(100, 30), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(32, 64, 87) };
            Button cancel = new Button { Text = UiText.T("Отмена", "Cancel"), Location = new Point(326, 290 + extra), Size = new Size(100, 30), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(32, 64, 87), DialogResult = DialogResult.Cancel };
            ok.Click += delegate {
                LauncherSettings.Set(GameTunnel.ServerKey, sRiga.Checked ? "riga" : sFall.Checked ? "contabo" : "auto");
                LauncherSettings.Set(GameTunnel.ProtoKey, pVless.Checked ? "vless" : pBbr != null && pBbr.Checked ? "hy2bbr" : pSys != null && pSys.Checked ? "hy2sys" : pSplit != null && pSplit.Checked ? "hy2split" : "auto");
                LauncherMode.WriteLauncherLog("Tunnel: settings " + String.Join(", ", GameTunnel.ChoiceArgs()));
                // not in a game: restart the tunnel now so the next PLAY uses the new choice at once
                if (!GameTunnel.GameRunning() && GameTunnel.ServiceRunning()) GameTunnel.StopService();
                DialogResult = DialogResult.OK; Close();
            };
            Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        }
    }

    internal sealed class SetupForm : Form
    {
        internal const string ServerName = "Star Conflict Europe - Unofficial Server";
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
            Text = ServerName + UiText.T(" — настройки", " — settings");
            ClientSize = new Size(850, 647);
            MinimumSize = new Size(740, 612);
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

            log.Location = new Point(27, 482);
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

            // Fallback for portable Steam installations and systems with missing registry data.
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                AddCandidate(candidates, Path.Combine(drive.RootDirectory.FullName, @"SteamLibrary\steamapps\common\star conflict"));
            }

            foreach (string path in candidates)
                if (IsGameFolder(path)) return path;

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
                       (text.IndexOf(ServerName, StringComparison.Ordinal) >= 0 || text.IndexOf("Star Conflict Europe Unofficial server", StringComparison.Ordinal) >= 0);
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
            PvpFlags.Ensure(root, false, false);
            VersionTag.Ensure(root, false);
            ClassicHangar.Ensure(root, false);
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
            { "NewsFeedUrl", "https://star-conflict-eu-server.mak17.workers.dev/news.json https://sc.profit-cat.com/news.json" },
            // 1.0.2: the RU mirror (plain HTTP, accepted only with a valid signature) second, the Contabo mirror last
            { "ModManifestUrl", "https://star-conflict-eu-server.mak17.workers.dev/sc-mods/manifest.txt https://star-conflict.my1.ru/sc-mods/manifest.txt https://sc.profit-cat.com/sc-mods/manifest.txt" }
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
                    Url = "https://star-conflict-eu-server.mak17.workers.dev"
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
                return feed.Items.Select(Localize).Where(ValidItem).Take(10).ToList();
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
            request.Timeout = 5000;
            request.ReadWriteTimeout = 5000;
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
        private const string RelativePath = @"data\ui\scripts\windows\gameplaywnd.lua";
        private const string Prefix = "mmParams = { arcade = 1, ";
        private const string LongWait = "sc_long_wait = 1, ";
        private const string SoloVsSquads = "sc_solo_vs_squads = 1, ";
        private const string Suffix = "region";

        internal static bool LongWaitEnabled { get { return LauncherSettings.GetBoolean(LongWaitKey, false); } }
        internal static bool SoloVsSquadsEnabled { get { return LauncherSettings.GetBoolean(SoloVsSquadsKey, false); } }

        internal static bool Ensure(string gameRoot) { return Ensure(gameRoot, LongWaitEnabled, SoloVsSquadsEnabled); }

        // Returns false when the client file has an unknown structure (nothing is changed then).
        internal static bool Ensure(string gameRoot, bool longWait, bool soloVsSquads)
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
            string desired = any.Replace(text, wanted);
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
            foreach (string source in ModUpdater.Sources())
            {
                Uri uri;
                if (!Uri.TryCreate(source, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) continue;
                string manifest;
                bool signedHttp;
                try { manifest = ModUpdater.FetchManifest(uri, out signedHttp); }
                catch (WebException ex) { last = ex; continue; }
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

        private static Version Normalize(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }
    }

    internal sealed class ModNetworkException : Exception
    {
        internal ModNetworkException(Exception inner) : base(UiText.T(
            "Не удалось связаться ни с основным сайтом, ни с зеркалом. Похоже, соединение блокирует или замедляет провайдер: попробуйте включить VPN и нажать «Проверить обновления». Играть можно и так: уже установленные моды остаются.",
            "Could not reach the main site or the mirror. Your internet provider may be blocking or slowing the connection: try a VPN and press CHECK FOR UPDATES. You can still play: the mods installed earlier stay in place."), inner) { }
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
                using (WebClient client = NewClient()) return client.DownloadString(uri);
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
            for (int i = 0; i < sources.Length; i++)
            {
                string source = sources[i];
                if (onSource != null) onSource(i, sources.Length);
                try { string result = ApplyFrom(gameRoot, source); RememberSource(source); return result; }
                catch (WebException ex) { last = ex; }
                catch (IOException ex) { last = ex; if (!(ex.InnerException is System.Net.Sockets.SocketException)) allNetwork = false; }
                catch (InvalidDataException ex) { last = ex; allNetwork = false; }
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
                if (File.Exists(target) && (Sha256(target) == expectedHash || ClassicHangar.KeepsModFile(relative, target, expectedHash))) continue;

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
                updated++;
            }
            return updated == 0 ? UiText.T("МОДЫ АКТУАЛЬНЫ", "MODS ARE UP TO DATE") : UiText.T("УСТАНОВЛЕНО ФАЙЛОВ: ", "FILES INSTALLED: ") + updated;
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
                request.Timeout = 10000;   // 1.0.4 (SC-234): 15 -> 10 s before moving on to the next site
                HttpWebRequest http = request as HttpWebRequest;
                if (http != null) http.ReadWriteTimeout = 30000;
                return request;
            }
        }

        private static void ValidateRelativePath(string path)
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
    // ===== Game tunnel for players whose ISP breaks the connection to the server (branch launcher-ru-relay) =====
    // Design (owner 2026-12-02): built into the launcher, variant B = a Windows service installed once with UAC.
    // The service ("SCGameTunnel", LocalSystem) lives in C:\ProgramData\SC-Tunnel (admin/SYSTEM write only). It downloads
    // the signed server list tunnel.txt and the tunnel component (sing-box + libcronet.dll, SHA-256 from the signed list)
    // itself, picks a reachable server, starts a TUN adapter and routes ONLY the two game server addresses through it
    // (no auto_route, no DNS changes). The tunnel server's whitelist passes only the game ports. The launcher only
    // installs/uninstalls the service (one UAC), starts it before the game and stops it after; the service also stops
    // itself 3 minutes after the game is gone.
    internal static class GameTunnel
    {
        internal const bool TestBuild = false;
        internal const string SettingKey = "RuTunnel";
        internal const string DiagKey = "RuTunnelDiag";
        internal const string ServiceName = "SCGameTunnel";
        internal const string ServiceArg = "--tunnel-service";
        internal const string InstallArg = "--tunnel-install";
        internal const string UninstallArg = "--tunnel-uninstall";
        internal const string AdapterName = "sc-game-tunnel";
        internal static readonly string[] GameHosts = { "57.131.200.242", "146.59.99.98" };
#if LAUNCHER_TEST
        // SC-287: tester builds read their own signed list (tunnel-test.txt, with the HY2 line) so released launchers stay on VLESS
        internal const string ListName = "tunnel-test.txt";
#else
        internal const string ListName = "tunnel.txt";
#endif
        internal static readonly string[] ListSources = {
            "https://sc.profit-cat.com/tunnel/" + ListName,
            "https://star-conflict.my1.ru/tunnel/" + ListName
        };

        internal static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SC-Tunnel"); } }
        internal static string StateFile { get { return Path.Combine(Dir, "state.txt"); } }
        internal static string ServiceLog { get { return Path.Combine(Dir, "service.log"); } }
        internal static string TunnelLog { get { return Path.Combine(Dir, "tunnel.log"); } }

        // ---------- shared helpers ----------
        internal static void WriteState(string state, string detail)
        {
            try
            {
                string tmp = StateFile + ".tmp";
                File.WriteAllText(tmp, state + "\t" + (detail ?? "") + "\t" + DateTime.UtcNow.ToString("s") + "\t" + LauncherSelfUpdate.Current.ToString(3), new UTF8Encoding(false));
                if (File.Exists(StateFile)) File.Delete(StateFile);
                File.Move(tmp, StateFile);
            }
            catch { }
            Log("state " + state + " " + detail);
        }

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

        internal static void Log(string message)
        {
            try
            {
                FileInfo fi = new FileInfo(ServiceLog);
                if (fi.Exists && fi.Length > 1024 * 1024) fi.Delete();
                File.AppendAllText(ServiceLog, "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch { }
        }

        internal static int RunTool(string exe, string args)
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (Process proc = Process.Start(p))
                {
                    string o = proc.StandardOutput.ReadToEnd() + proc.StandardError.ReadToEnd();
                    proc.WaitForExit(30000);
                    Log(exe + " " + args + " -> " + proc.ExitCode + " " + o.Trim().Replace("\r", " ").Replace("\n", " "));
                    return proc.ExitCode;
                }
            }
            catch (Exception ex) { Log(exe + " failed: " + ex.Message); return -1; }
        }

        internal static bool AdapterUp()
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Any(n =>
                    n.Name == AdapterName && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up);
            }
            catch { return false; }
        }

        // ---------- install / uninstall (run elevated) ----------
        internal static bool Installed()
        {
            try { return System.ServiceProcess.ServiceController.GetServices().Any(s => s.ServiceName == ServiceName); }
            catch { return false; }
        }

        internal static int Install()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                // only SYSTEM and Administrators may write: a SYSTEM service must never run files a normal user can replace
                RunTool("icacls.exe", "\"" + Dir + "\" /inheritance:r /grant:r *S-1-5-18:(OI)(CI)F *S-1-5-32-544:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX");
                string exe = Path.Combine(Dir, "SC-Tunnel-Service.exe");
                if (Installed()) { RunTool("sc.exe", "stop " + ServiceName); System.Threading.Thread.Sleep(2000); }
                File.Copy(LauncherSelfUpdate.ExePath, exe, true);
                string bin = "\"\\\"" + exe + "\\\" " + ServiceArg + "\"";
                if (Installed()) RunTool("sc.exe", "config " + ServiceName + " binPath= " + bin + " start= demand");
                else RunTool("sc.exe", "create " + ServiceName + " binPath= " + bin + " start= demand DisplayName= \"SC Game Tunnel\"");
                RunTool("sc.exe", "description " + ServiceName + " \"Star Conflict EU: game-only tunnel (only the game server's traffic). Installed by SC Launcher.\"");
                // users may start/stop/query it, only admins may change it
                RunTool("sc.exe", "sdset " + ServiceName + " D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRCRPWP;;;AU)");
                WriteState("installed", "");
                return Installed() ? 0 : 2;
            }
            catch (Exception ex) { Log("install failed: " + ex); return 1; }
        }

        // The service runs its own copy of the launcher exe: after a launcher update it must be refreshed (one UAC).
        internal static bool ServiceOutdated()
        {
            try
            {
                string svc = Path.Combine(Dir, "SC-Tunnel-Service.exe");
                if (!File.Exists(svc)) return true;
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] a, b;
                    using (FileStream f = new FileStream(svc, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) a = sha.ComputeHash(f);
                    using (FileStream f = new FileStream(LauncherSelfUpdate.ExePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) b = sha.ComputeHash(f);
                    return !a.SequenceEqual(b);
                }
            }
            catch { return false; }
        }

        internal static int Uninstall()
        {
            try
            {
                if (Installed()) { RunTool("sc.exe", "stop " + ServiceName); System.Threading.Thread.Sleep(3000); }
                KillSingBox();
                if (Installed()) RunTool("sc.exe", "delete " + ServiceName);
                System.Threading.Thread.Sleep(1000);
                try { Directory.Delete(Dir, true); } catch { }
                return 0;
            }
            catch (Exception ex) { Log("uninstall failed: " + ex); return 1; }
        }

        // Diagnostics for the support report: sing-box's local Clash API (127.0.0.1 only, secret in client.json, readable by local users).
        internal const int DiagPort = 47802;
        internal static string NewSecret()
        {
            byte[] r = new byte[16];
            using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(r);
            return BitConverter.ToString(r).Replace("-", "").ToLowerInvariant();
        }

        private static string DiagSecret()
        {
            Match m = Regex.Match(File.ReadAllText(Path.Combine(Dir, "client.json")), "\"secret\": \"([0-9a-f]+)\"");
            return m.Success ? m.Groups[1].Value : "";
        }

        private static HttpWebRequest DiagRequest(string path, string secret, int timeout)
        {
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + DiagPort + path);
            q.Proxy = null; q.Timeout = timeout; q.ReadWriteTimeout = timeout;
            q.Headers["Authorization"] = "Bearer " + secret;
            return q;
        }

        // About 25 s: process counters, connections, routes and 20 s of debug log from the running tunnel. No restart, the game keeps playing.
        private static void AppendDiagnostics(StringBuilder b)
        {
            b.AppendLine("==== diagnostics");
            try
            {
                using (PerformanceCounter cpu = new PerformanceCounter("Process", "% Processor Time", "sing-box", true))
                {
                    cpu.NextValue(); System.Threading.Thread.Sleep(3000);
                    float v = cpu.NextValue();
                    Func<string, float> c = name => { using (PerformanceCounter pc = new PerformanceCounter("Process", name, "sing-box", true)) return pc.NextValue(); };
                    b.AppendLine(String.Format("sing-box: cpu {0:0.0}% of one core ({1:0.0}% of all {2}), private MB {3:0}, working set MB {4:0}, threads {5}, handles {6}",
                        v, v / Environment.ProcessorCount, Environment.ProcessorCount, c("Private Bytes") / 1048576, c("Working Set") / 1048576, c("Thread Count"), c("Handle Count")));
                }
            }
            catch (Exception ex) { b.AppendLine("sing-box counters: " + ex.Message); }
            string secret = "";
            try { secret = DiagSecret(); } catch (Exception ex) { b.AppendLine("secret: " + ex.Message); }
            try
            {
                using (WebResponse r = DiagRequest("/connections", secret, 5000).GetResponse())
                using (StreamReader rd = new StreamReader(r.GetResponseStream()))
                {
                    string j = rd.ReadToEnd();
                    b.AppendLine("connections json (" + j.Length + " chars): " + (j.Length > 12000 ? j.Substring(0, 12000) + " …" : j));
                }
            }
            catch (Exception ex) { b.AppendLine("connections: " + ex.Message); }
            try
            {
                string routes = RunCapture("route.exe", "print -4");
                foreach (string l in routes.Split('\n'))
                    if (Regex.IsMatch(l, "^\\s+(0\\.0\\.0\\.0|57\\.131\\.|146\\.59\\.|194\\.195\\.|155\\.133\\.|128\\.0\\.0\\.0)")) b.AppendLine("route: " + l.Trim());
            }
            catch (Exception ex) { b.AppendLine("routes: " + ex.Message); }
            b.AppendLine("==== tunnel debug log, 20 s");
            int lines = 0;
            try
            {   // raw socket: sing-box sends the response headers only with the first log line, a quiet tunnel must not look like an error
                using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                {
                    if (!c.ConnectAsync("127.0.0.1", DiagPort).Wait(3000)) throw new IOException("no answer on 127.0.0.1:" + DiagPort);
                    System.Net.Sockets.NetworkStream st = c.GetStream();
                    byte[] req = Encoding.ASCII.GetBytes("GET /logs?level=debug HTTP/1.1\r\nHost: 127.0.0.1\r\nAuthorization: Bearer " + secret + "\r\n\r\n");
                    st.Write(req, 0, req.Length);
                    StringBuilder acc = new StringBuilder();
                    byte[] buf = new byte[8192];
                    DateTime end = DateTime.UtcNow.AddSeconds(20);
                    while (DateTime.UtcNow < end)
                    {
                        if (!st.DataAvailable) { System.Threading.Thread.Sleep(100); continue; }
                        int n = st.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        acc.Append(Encoding.UTF8.GetString(buf, 0, n));
                    }
                    foreach (string l in acc.ToString().Split('\n'))
                        if (l.StartsWith("{") || l.StartsWith("HTTP/")) { if (lines++ < 600) b.AppendLine(l.TrimEnd('\r')); }
                }
            }
            catch (Exception ex) { b.AppendLine("debug log: " + ex.Message); }
            b.AppendLine("(" + lines + " log lines in 20 s)");
        }

        private static string RunCapture(string exe, string args)
        {
            ProcessStartInfo p = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (Process x = Process.Start(p)) { string o = x.StandardOutput.ReadToEnd(); x.WaitForExit(10000); return o; }
        }

        internal static void KillSingBox()
        {
            foreach (Process p in Process.GetProcessesByName("sing-box"))
            {
                try { if (p.MainModule.FileName.StartsWith(Dir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
                catch { }
            }
        }

        // ---------- launcher side ----------
        // Runs this exe elevated with one argument; returns its exit code, -1 when the UAC prompt was declined.
        internal static int RunElevated(string arg)
        {
            try
            {
                ProcessStartInfo p = new ProcessStartInfo(LauncherSelfUpdate.ExePath, arg) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                using (Process proc = Process.Start(p)) { proc.WaitForExit(); return proc.ExitCode; }
            }
            catch (System.ComponentModel.Win32Exception) { return -1; }
        }

        // 1.1.5: the player's choice in "Settings" (launcher-config.ini), handed to the service as start arguments
        internal const string ServerKey = "TunnelServer", ProtoKey = "TunnelProtocol";
        internal static readonly string[] ServerChoices = { "auto", "riga", "contabo" };
        internal static readonly string[] ProtoChoices = { "auto", "vless", "hy2bbr", "hy2sys", "hy2split" };   // the last three: SC-287 tests (tester builds only)
        internal static string Choice(string key, string[] allowed)
        {
            string v = (LauncherSettings.Get(key) ?? "").Trim().ToLowerInvariant();
            return allowed.Contains(v) ? v : "auto";
        }
        internal static string[] ChoiceArgs()
        {
            return new[] { "server=" + Choice(ServerKey, ServerChoices), "proto=" + Choice(ProtoKey, ProtoChoices) };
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
            catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: start failed: " + ex.Message); return false; }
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

        internal static string Describe()
        {
            if (!Installed()) return UiText.T("выключен", "off");
            string[] s = ReadState();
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
        // RU test build: reports at 3 and 10 minutes of the game, if the box is ticked and the tunnel is on
        internal static void StartAutoReports()
        {
            if (!TestBuild || !LauncherSettings.GetBoolean(DiagKey, false) || !LauncherSettings.GetBoolean(SettingKey, false)) return;
            new System.Threading.Thread(() => {
                foreach (int minute in new[] { 3, 10 })
                {
                    System.Threading.Thread.Sleep((minute == 3 ? 3 : 7) * 60000);
                    if (Process.GetProcessesByName("game").Length == 0) return;
                    try { LauncherMode.WriteLauncherLog("Tunnel: auto report " + WriteReport()); }
                    catch (Exception ex) { LauncherMode.WriteLauncherLog("Tunnel: auto report failed: " + ex.Message); }
                }
            }) { IsBackground = true }.Start();
        }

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
                if (!StartService(null)) { Warn(UiText.T("Не удалось запустить туннель. Игра стартует без него.", "Could not start the tunnel. The game starts without it.")); return; }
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
                foreach (string[] s in TunnelList.Load().Servers)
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

    // Signed list of tunnel servers and the component (tunnel.txt + tunnel.txt.sig, same RSA key as the mod manifest):
    //   SCTUN1
    //   COMPONENT<TAB>version<TAB>sha256<TAB>url<TAB>url...
    //   SERVER<TAB>name<TAB>host<TAB>port<TAB>uuid<TAB>publicKey<TAB>shortId<TAB>sni
    internal sealed class TunnelList
    {
        internal string Version, Sha256;
        internal List<string> Urls = new List<string>();
        internal List<string[]> Servers = new List<string[]>();
        internal Dictionary<string, string[]> Hy2 = new Dictionary<string, string[]>();   // server name -> HY2 line
        private static readonly Regex Safe = new Regex("^[A-Za-z0-9_.:\\-]+$");

        internal static TunnelList Load()
        {
            string cache = Path.Combine(GameTunnel.Dir, GameTunnel.ListName);
            foreach (string src in GameTunnel.ListSources)
            {
                try
                {
                    byte[] body, sig;
                    using (WebClient c = ModUpdater.NewClient())
                    {
                        body = c.DownloadData(src);
                        sig = Convert.FromBase64String(new UTF8Encoding(false).GetString(c.DownloadData(src + ".sig")).Trim());
                    }
                    if (!ModUpdater.SignatureOk(body, sig)) { GameTunnel.Log("tunnel list signature failed: " + src); continue; }
                    TunnelList list = Parse(new UTF8Encoding(false).GetString(body));
                    File.WriteAllBytes(cache, body);
                    File.WriteAllBytes(cache + ".sig", sig);
                    GameTunnel.Log("tunnel list from " + src);
                    return list;
                }
                catch (Exception ex) { GameTunnel.Log("tunnel list " + src + ": " + ex.Message); }
            }
            try
            {   // offline: the last verified copy (re-verified, the folder is admin-only anyway)
                byte[] body = File.ReadAllBytes(cache);
                byte[] sig = Convert.FromBase64String(File.ReadAllText(cache + ".sig").Trim());
                if (ModUpdater.SignatureOk(body, sig)) { GameTunnel.Log("tunnel list from cache"); return Parse(new UTF8Encoding(false).GetString(body)); }
            }
            catch { }
            throw new InvalidDataException(UiText.T("нет связи с сайтами туннеля", "cannot reach the tunnel sites"));
        }

        private static TunnelList Parse(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != "SCTUN1") throw new InvalidDataException("bad tunnel list");
            TunnelList t = new TunnelList();
            foreach (string raw in lines.Skip(1))
            {
                string[] f = raw.Trim().Split('\t');
                if (f[0] == "COMPONENT" && f.Length >= 4)
                {
                    t.Version = f[1]; t.Sha256 = f[2].ToUpperInvariant();
                    for (int i = 3; i < f.Length; i++) if (f[i].StartsWith("https://")) t.Urls.Add(f[i]);
                }
                else if (f[0] == "SERVER" && f.Length == 8 && f.Skip(1).All(x => Safe.IsMatch(x))) t.Servers.Add(f);
                // HY2<TAB>server name<TAB>udp port<TAB>password<TAB>obfs password<TAB>certificate public key SHA-256 (base64)
                else if (f[0] == "HY2" && f.Length == 6 && f.Skip(1).Take(4).All(x => Safe.IsMatch(x)) && Regex.IsMatch(f[5], "^[A-Za-z0-9+/=]+$")) t.Hy2[f[1]] = f;
            }
            if (t.Sha256 == null || !Regex.IsMatch(t.Sha256, "^[0-9A-F]{64}$") || t.Urls.Count == 0 || t.Servers.Count == 0) throw new InvalidDataException("incomplete tunnel list");
            return t;
        }
    }

    internal sealed class TunnelService : System.ServiceProcess.ServiceBase
    {
        private volatile bool stopping;
        private Process box;
        private string[] server;

        internal TunnelService() { ServiceName = GameTunnel.ServiceName; CanStop = true; AutoLog = false; }

        private string wantServer = "auto", wantProto = "auto";

        protected override void OnStart(string[] args)
        {
            bool prepareOnly = args != null && args.Length > 0 && args[0] == "prepare";
            foreach (string a in args ?? new string[0])
            {   // only known values; anything else stays "auto"
                if (a.StartsWith("server=") && GameTunnel.ServerChoices.Contains(a.Substring(7))) wantServer = a.Substring(7);
                if (a.StartsWith("proto=") && GameTunnel.ProtoChoices.Contains(a.Substring(6))) wantProto = a.Substring(6);
            }
            new System.Threading.Thread(() => Run(prepareOnly)) { IsBackground = true }.Start();
        }

        protected override void OnStop()
        {
            stopping = true;
            Cleanup();
            GameTunnel.WriteState("stopped", "");
        }

        private void Run(bool prepareOnly)
        {
            try
            {
                GameTunnel.WriteState("checking", "");
                TunnelList list = TunnelList.Load();
                EnsureComponent(list);
                GameTunnel.WriteState("starting", "");
                GameTunnel.Log("choice: server " + wantServer + ", protocol " + wantProto);
                server = PickServer(list, wantServer);
                if (server == null) throw new InvalidOperationException(UiText.T("серверы туннеля недоступны", "tunnel servers unreachable"));
                string[] hy2 = null;
                if (wantProto != "vless") list.Hy2.TryGetValue(server[1], out hy2);
                WriteConfig(server, hy2, wantProto);
                FileInfo tl = new FileInfo(GameTunnel.TunnelLog);
                if (tl.Exists && tl.Length > 5 * 1024 * 1024) tl.Delete();
                StartBox();
                string via = "vless";
                if (hy2 != null)
                {   // SC-287: all game traffic (TCP to the login server / Shard / chat and the battle UDP) goes through Hysteria2
                    // (UDP/QUIC: a lost packet does not stall the rest, a short cut on the route does not drop the connection) if it passes here
                    if (ProbeHy2()) via = "hy2";
                    else
                    {
                        GameTunnel.Log("hysteria2 probe failed, the game falls back to vless");
                        try { box.Kill(); box.WaitForExit(5000); } catch { }
                        WriteConfig(server, null, wantProto);
                        StartBox();
                    }
                }
                GameTunnel.Log("game via " + via);
                if (prepareOnly)
                {   // warm-up: the very first adapter creation installs the wintun driver and is slow; do it now, not at PLAY
                    Cleanup();
                    GameTunnel.WriteState("ready", "");
                    SelfStop();
                    return;
                }
                foreach (string h in GameTunnel.GameHosts)
                    GameTunnel.RunTool("netsh.exe", "interface ipv4 add route prefix=" + h + "/32 interface=\"" + GameTunnel.AdapterName + "\" nexthop=0.0.0.0 metric=1 store=active");
                GameTunnel.WriteState("up", server[1] + (via == "hy2" ? " (HY2)" : ""));
                DateTime lastGame = DateTime.UtcNow;
                while (!stopping)
                {
                    System.Threading.Thread.Sleep(3000);
                    if (box.HasExited) { GameTunnel.WriteState("error", "sing-box exited " + box.ExitCode); break; }
                    if (GameTunnel.GameRunning()) lastGame = DateTime.UtcNow;
                    else if ((DateTime.UtcNow - lastGame).TotalSeconds > 180) { GameTunnel.Log("no game for 3 min, stopping"); break; }
                }
            }
            catch (Exception ex) { GameTunnel.WriteState("error", ex.Message); }
            if (!stopping) { Cleanup(); SelfStop(); }
        }

        // sing-box with up to 3 attempts: the first adapter creation on a PC can take longer than sing-box waits
        private void StartBox()
        {
            for (int attempt = 1; attempt <= 3 && !stopping; attempt++)
            {
                GameTunnel.KillSingBox();
                ProcessStartInfo p = new ProcessStartInfo(Path.Combine(GameTunnel.Dir, "sing-box.exe"), "run -c client.json") { WorkingDirectory = GameTunnel.Dir, UseShellExecute = false, CreateNoWindow = true };
                box = Process.Start(p);
                for (int i = 0; i < 150 && !GameTunnel.AdapterUp() && !box.HasExited; i++) System.Threading.Thread.Sleep(400);
                if (GameTunnel.AdapterUp() && !box.HasExited) { GameTunnel.Log("adapter up, attempt " + attempt); return; }
                GameTunnel.Log("adapter not up, attempt " + attempt + (box.HasExited ? ", sing-box exited " + box.ExitCode : ""));
                try { if (!box.HasExited) { box.Kill(); box.WaitForExit(5000); } } catch { }
                System.Threading.Thread.Sleep(2000);
            }
            throw new InvalidOperationException(UiText.T("не создался адаптер туннеля", "the tunnel adapter was not created"));
        }

        private void SelfStop() { new System.Threading.Thread(() => { try { Stop(); } catch { } }) { IsBackground = true }.Start(); }

        private void Cleanup()
        {
            foreach (string h in GameTunnel.GameHosts)
                GameTunnel.RunTool("netsh.exe", "interface ipv4 delete route prefix=" + h + "/32 interface=\"" + GameTunnel.AdapterName + "\" store=active");
            try { if (box != null && !box.HasExited) { box.Kill(); box.WaitForExit(5000); } } catch { }
            GameTunnel.KillSingBox();
        }

        private static void EnsureComponent(TunnelList list)
        {
            string marker = Path.Combine(GameTunnel.Dir, "component.txt");
            string exe = Path.Combine(GameTunnel.Dir, "sing-box.exe");
            if (File.Exists(exe) && File.Exists(marker) && File.ReadAllText(marker).Trim() == list.Sha256) return;
            string zip = Path.Combine(GameTunnel.Dir, "component.zip");
            Exception last = null;
            foreach (string url in list.Urls)
            {
                try
                {
                    Download(url, zip);
                    string actual;
                    using (SHA256 sha = SHA256.Create()) using (FileStream fs = File.OpenRead(zip)) actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                    if (actual != list.Sha256) throw new InvalidDataException("component hash mismatch from " + url);
                    GameTunnel.KillSingBox();
                    using (System.IO.Compression.ZipArchive a = System.IO.Compression.ZipFile.OpenRead(zip))
                        foreach (System.IO.Compression.ZipArchiveEntry e in a.Entries)
                        {
                            string name = Path.GetFileName(e.FullName);
                            if (name != "sing-box.exe" && name != "libcronet.dll") continue;
                            System.IO.Compression.ZipFileExtensions.ExtractToFile(e, Path.Combine(GameTunnel.Dir, name), true);
                        }
                    File.Delete(zip);
                    File.WriteAllText(marker, list.Sha256);
                    GameTunnel.Log("component " + list.Version + " installed from " + url);
                    return;
                }
                catch (Exception ex) { last = ex; GameTunnel.Log("component " + url + ": " + ex.Message); }
            }
            throw new InvalidDataException(UiText.T("не удалось скачать компонент туннеля", "could not download the tunnel component") + (last != null ? " (" + last.Message + ")" : ""));
        }

        private static void Download(string url, string path)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "SC-Launcher/" + LauncherSelfUpdate.Current.ToString(3);
            req.Timeout = 20000; req.ReadWriteTimeout = 60000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (FileStream fs = File.Create(path))
            {
                long total = resp.ContentLength, done = 0; byte[] buf = new byte[65536]; int n, lastPct = -1;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, n); done += n;
                    int pct = total > 0 ? (int)(done * 100 / total) : 0;
                    if (pct != lastPct && pct % 5 == 0) { GameTunnel.WriteState("downloading", pct.ToString()); lastPct = pct; }
                }
            }
        }

        private const int Hy2ProbePort = 47801;

        // A TCP request to the login server through the Hysteria2 outbound (local probe inbound); true when it answers.
        private static bool ProbeHy2()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                    {
                        if (!c.ConnectAsync("127.0.0.1", Hy2ProbePort).Wait(5000) || !c.Connected) continue;
                        System.Net.Sockets.NetworkStream st = c.GetStream();
                        st.ReadTimeout = 6000;
                        byte[] probe = { 3, 0, 0, 19, 14, 224, 0, 0, 0, 0, 0, 1, 0, 8, 0, 3, 0, 0, 0 };
                        st.Write(probe, 0, probe.Length);
                        byte[] buf = new byte[64];
                        if (st.Read(buf, 0, buf.Length) > 0) return true;
                    }
                }
                catch { }
                System.Threading.Thread.Sleep(1000);
            }
            return false;
        }

        private static string[] PickServer(TunnelList list, string want)
        {   // a chosen server is the only one tried (a player whose ISP lets the handshake through but not the data needs that)
            foreach (string[] s in list.Servers.Where(x => want == "auto" || x[1] == want))
            {
                try
                {
                    using (System.Net.Sockets.TcpClient c = new System.Net.Sockets.TcpClient())
                        if (c.ConnectAsync(s[2], Int32.Parse(s[3])).Wait(4000) && c.Connected) { GameTunnel.Log("server " + s[1] + " reachable"); return s; }
                }
                catch { }
                GameTunnel.Log("server " + s[1] + " unreachable");
            }
            return null;
        }

        // Everything else that enters the adapter is dropped, never sent on: Steam's LAN discovery (UDP 27036 to the adapter's
        // own subnet) looped back into the tunnel and burned 5 cores (armolight 2026-12-03, 846k log lines in 20 s).
        private const string DropRest = "{\"ip_cidr\": [\"0.0.0.0/0\", \"::/0\"], \"action\": \"reject\", \"method\": \"drop\"}";

        private static void WriteConfig(string[] s, string[] hy, string proto)
        {
            string routes = String.Join(", ", GameTunnel.GameHosts.Select(h => "\"" + h + "/32\""));
            string hyOut = hy == null ? "" :
"    {\"type\": \"hysteria2\", \"tag\": \"game-udp\", \"server\": \"" + s[2] + "\", \"server_port\": " + Int32.Parse(hy[2]) + ", \"password\": \"" + hy[3] + "\"," + (proto == "hy2bbr" ? "" : " \"up_mbps\": 20, \"down_mbps\": 20,") + "\n" +
"     \"obfs\": {\"type\": \"salamander\", \"password\": \"" + hy[4] + "\"},\n" +
"     \"tls\": {\"enabled\": true, \"server_name\": \"" + s[7] + "\", \"alpn\": [\"h3\"], \"certificate_public_key_sha256\": [\"" + hy[5] + "\"]}},\n";
            string probeIn = hy == null ? "" : ",\n    {\"type\": \"direct\", \"tag\": \"probe-hy2\", \"listen\": \"127.0.0.1\", \"listen_port\": " + Hy2ProbePort + ", \"override_address\": \"" + GameTunnel.GameHosts[0] + "\", \"override_port\": 3801}";
            string rules = hy == null
                ? "{\"ip_cidr\": [" + routes + "], \"action\": \"route\", \"outbound\": \"game\"}"
                : "{\"inbound\": [\"probe-hy2\"], \"action\": \"route\", \"outbound\": \"game-udp\"}, " +
                  (proto == "hy2split"   // SC-287 test: TCP (login, hangar, chat) via VLESS, only the battle UDP via Hysteria2
                    ? "{\"ip_cidr\": [" + routes + "], \"network\": [\"udp\"], \"action\": \"route\", \"outbound\": \"game-udp\"}, " +
                      "{\"ip_cidr\": [" + routes + "], \"action\": \"route\", \"outbound\": \"game\"}"
                    : "{\"ip_cidr\": [" + routes + "], \"action\": \"route\", \"outbound\": \"game-udp\"}");   // SC-287: TCP and UDP
            string json =
"{\n" +
"  \"log\": {\"level\": \"warn\", \"timestamp\": true, \"output\": \"tunnel.log\"},\n" +
"  \"inbounds\": [\n    {\"type\": \"tun\", \"tag\": \"tun-in\", \"interface_name\": \"" + GameTunnel.AdapterName + "\", \"address\": [\"172.19.77.1/30\"], \"mtu\": 1400, \"auto_route\": false, \"stack\": \"" + (hy != null ? "system" : "gvisor") + "\"}" + probeIn + "\n  ],\n" +
"  \"outbounds\": [\n" +
"    {\"type\": \"vless\", \"tag\": \"game\", \"server\": \"" + s[2] + "\", \"server_port\": " + Int32.Parse(s[3]) + ", \"uuid\": \"" + s[4] + "\", \"flow\": \"xtls-rprx-vision\", \"packet_encoding\": \"xudp\",\n" +
"     \"tls\": {\"enabled\": true, \"server_name\": \"" + s[7] + "\", \"utls\": {\"enabled\": true, \"fingerprint\": \"chrome\"},\n" +
"             \"reality\": {\"enabled\": true, \"public_key\": \"" + s[5] + "\", \"short_id\": \"" + s[6] + "\"}}},\n" +
hyOut +
"    {\"type\": \"direct\", \"tag\": \"direct\"}\n" +
"  ],\n" +
"  \"route\": {\"rules\": [" + rules + ", " + DropRest + "], \"final\": \"direct\", \"auto_detect_interface\": true}\n" +
"}\n";
            File.WriteAllText(Path.Combine(GameTunnel.Dir, "client.json"), json, new UTF8Encoding(false));
        }
    }
}
