using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OpenSSTP.Windows;

public sealed class MainForm : Form
{
    TextBox host = new() { PlaceholderText = "VPN Gate hostname or IP[:port]", Width = 280 };
    TextBox user = new() { PlaceholderText = "Username (VPN Gate: vpn)", Width = 280 };
    TextBox pass = new() { PlaceholderText = "Password (VPN Gate often blank)", Width = 280, UseSystemPasswordChar = true };
    CheckBox rememberMe = new() { Text = "Remember me  |  مرا به خاطر بسپار", AutoSize = true, MinimumSize = new Size(0, 28), ForeColor = Color.FromArgb(220, 228, 240), BackColor = Color.Transparent, Margin = new Padding(0, 8, 0, 4) };
    Label state = new() { Text = "NOT CONNECTED", AutoSize = true, ForeColor = Color.FromArgb(255, 190, 90), Font = new Font("Segoe UI", 10, FontStyle.Bold) };
    Label rx = new() { Text = "↓ 0 KB/s", AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 17) };
    Label tx = new() { Text = "↑ 0 KB/s", AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 17) };
    Label note = new() { AutoSize = false, Height = 52, Dock = DockStyle.Bottom, ForeColor = Color.FromArgb(255, 205, 130), TextAlign = ContentAlignment.MiddleLeft };
    TrafficChart chart = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(19, 25, 36) };
    System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    Button connectButton = new() { Text = "Connect", Width = 170, Height = 42, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(46, 119, 235), ForeColor = Color.White, Margin = new Padding(0, 14, 0, 0) };
    SoftEtherClientEngine? engine;
    bool connected;
    bool connecting;
    bool polling;
    DateTime lastStatusPoll = DateTime.MinValue;
    string? lastAdapterId;
    long lastIn, lastOut;
    readonly NotifyIcon trayIcon = new();
    readonly ContextMenuStrip trayMenu = new();
    readonly ToolStripMenuItem trayStatusItem = new("Open-SSTP — Not connected") { Enabled = false };
    readonly ToolStripMenuItem trayConnectionItem = new("Connect VPN");
    readonly ToolStripMenuItem trayAutoStartItem = new("Start with Windows");
    Icon? trayIconIdle, trayIconBusy, trayIconOn;
    EventWaitHandle? showEvent;
    RegisteredWaitHandle? showEventWait;
    bool startHidden;
    bool exitRequested;
    bool exiting;
    bool trayReady;
    bool trayHintShown;
    bool darkTheme = true;
    Panel? scrollHost;
    FlowLayoutPanel? page;
    PowerOrbControl? powerOrb;
    RoundedPanel? statusPill;
    Label? statusDot;
    Button? themeButton;
    Button? menuButton;
    RoundedPanel? downloadCard;
    RoundedPanel? uploadCard;
    RoundedPanel? connectionCard;
    RoundedPanel? chartCard;
    MiniTrafficSparkline? downloadSpark;
    MiniTrafficSparkline? uploadSpark;
    Panel? headerPanel;
    TableLayoutPanel? speedCards;
    Label? hintLabel;
    ToolStripMenuItem? startupMenuItem;

    const string AutoStartKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AutoStartValue = "OpenSSTP";

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr handle);

    public MainForm(bool startInTray = false)
    {
        startHidden = startInTray;
        try
        {
            using var themeKey = Registry.CurrentUser.CreateSubKey(@"Software\OpenSSTP");
            darkTheme = Convert.ToInt32(themeKey?.GetValue("DarkTheme", 1) ?? 1) != 0;
        }
        catch { darkTheme = true; }
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        Text = "Open-SSTP";
        MinimumSize = new Size(520, 760);
        Size = new Size(590, 980);
        BackColor = Color.FromArgb(6, 10, 19);
        ForeColor = Color.FromArgb(242, 245, 251);
        Font = new Font("Segoe UI", 9.5f);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        scrollHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = BackColor };
        page = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(20, 18, 20, 28),
            BackColor = BackColor,
            Margin = Padding.Empty
        };
        scrollHost.Controls.Add(page);
        Controls.Add(scrollHost);

        // Android-inspired header: app mark, title, theme switch and hamburger menu.
        headerPanel = new Panel { Height = 54, BackColor = BackColor, Margin = new Padding(0, 0, 0, 8), Tag = "full" };
        var logo = new AndroidLogoControl { Size = new Size(42, 42), Location = new Point(0, 5) };
        var title = new Label
        {
            Text = "Open-SSTP",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 19f, FontStyle.Bold),
            ForeColor = Color.FromArgb(242, 245, 251),
            Location = new Point(54, 2),
            Tag = "primary"
        };
        var subtitle = new Label
        {
            Text = "SOFTETHER VPN FOR WINDOWS",
            AutoSize = true,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            ForeColor = Color.FromArgb(95, 110, 138),
            Location = new Point(56, 32),
            Tag = "muted"
        };
        themeButton = MakeHeaderButton("☼", "theme");
        menuButton = MakeHeaderButton("☰", "menu");
        themeButton.Resize += (_, _) => SetRoundedButtonRegion(themeButton, 13);
        menuButton.Resize += (_, _) => SetRoundedButtonRegion(menuButton, 13);
        headerPanel.Controls.AddRange(new Control[] { logo, title, subtitle, themeButton, menuButton });
        themeButton.Text = darkTheme ? "☼" : "☾";
        themeButton.Click += (_, _) =>
        {
            darkTheme = !darkTheme;
            themeButton.Text = darkTheme ? "☼" : "☾";
            try { using var key = Registry.CurrentUser.CreateSubKey(@"Software\OpenSSTP"); key?.SetValue("DarkTheme", darkTheme ? 1 : 0); } catch { }
            ApplyTheme();
        };

        var appMenu = new ContextMenuStrip { BackColor = Color.FromArgb(17, 26, 44), ForeColor = Color.FromArgb(242, 245, 251), ShowImageMargin = false };
        startupMenuItem = new ToolStripMenuItem("Start with Windows") { CheckOnClick = false };
        startupMenuItem.Click += (_, _) => { ToggleAutoStart(); startupMenuItem.Checked = IsAutoStartEnabled(); };
        appMenu.Items.Add(startupMenuItem);
        appMenu.Items.Add("VPN Gate server directory", null, (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.vpngate.net/en/") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("Could not open the VPN Gate website.\n\n" + ex.Message, "Open-SSTP", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        });
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add("About Open-SSTP", null, (_, _) => MessageBox.Show(
            "Open-SSTP for Windows\nSoftEther VPN client with an Android-inspired interface.\n\nThe VPN engine and connection logic are provided by the bundled SoftEther runtime.",
            "About Open-SSTP", MessageBoxButtons.OK, MessageBoxIcon.Information));
        appMenu.Items.Add("Exit", null, async (_, _) => await ExitApplicationAsync());
        appMenu.Opening += (_, _) => { if (startupMenuItem is not null) startupMenuItem.Checked = IsAutoStartEnabled(); };
        menuButton.Click += (_, _) => appMenu.Show(menuButton, new Point(0, menuButton.Height));
        page.Controls.Add(headerPanel);

        // Large central connection orb, matching the Android home screen.
        var orbHost = new Panel { Height = 208, BackColor = BackColor, Margin = new Padding(0, 0, 0, 0), Tag = "full" };
        powerOrb = new PowerOrbControl { Size = new Size(208, 208), Location = new Point(0, 0), Cursor = Cursors.Hand };
        powerOrb.Click += (_, _) => connectButton.PerformClick();
        orbHost.Controls.Add(powerOrb);
        page.Controls.Add(orbHost);

        // Status pill.
        var statusHost = new Panel { Height = 43, BackColor = BackColor, Margin = new Padding(0, 0, 0, 2), Tag = "full" };
        statusPill = new RoundedPanel
        {
            Size = new Size(220, 36), Radius = 18,
            FillColor = Color.FromArgb(28, 107, 127, 163),
            BorderColor = Color.FromArgb(70, 107, 127, 163),
            Location = new Point(0, 2)
        };
        statusDot = new Label { Text = "●", AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = Color.FromArgb(107, 127, 163), Location = new Point(17, 9), Tag = "statusDot" };
        state.AutoSize = true;
        state.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        state.TextAlign = ContentAlignment.MiddleCenter;
        state.Location = new Point(35, 8);
        state.ForeColor = Color.FromArgb(147, 161, 188);
        state.Tag = "status";
        statusPill.Controls.Add(statusDot);
        statusPill.Controls.Add(state);
        statusHost.Controls.Add(statusPill);
        page.Controls.Add(statusHost);

        hintLabel = new Label
        {
            Text = "Tap the orb or button below to connect",
            Height = 24,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9f),
            ForeColor = Color.FromArgb(95, 110, 138),
            Margin = new Padding(0, 1, 0, 10),
            Tag = "full"
        };
        page.Controls.Add(hintLabel);

        // Two separate live traffic cards, like the Android download / upload tiles.
        speedCards = new TableLayoutPanel
        {
            Height = 104, ColumnCount = 2, RowCount = 1,
            BackColor = BackColor, Margin = new Padding(0, 0, 0, 14),
            Tag = "full"
        };
        speedCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        speedCards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        downloadCard = MakeSpeedCard("↓", "DOWNLOAD", rx, Color.FromArgb(46, 230, 166));
        uploadCard = MakeSpeedCard("↑", "UPLOAD", tx, Color.FromArgb(127, 176, 255));
        downloadCard.Dock = DockStyle.Fill;
        uploadCard.Dock = DockStyle.Fill;
        downloadCard.Margin = new Padding(0, 0, 5, 0);
        uploadCard.Margin = new Padding(5, 0, 0, 0);
        speedCards.Controls.Add(downloadCard, 0, 0);
        speedCards.Controls.Add(uploadCard, 1, 0);
        page.Controls.Add(speedCards);

        // Engine identity card. It intentionally does not pretend that the Windows build has
        // the Android in-app relay browser; the directory entry is available from the menu.
        var engineCard = new RoundedPanel
        {
            Height = 66, Padding = new Padding(14, 8, 14, 8), Radius = 18,
            FillColor = Color.FromArgb(17, 26, 44), BorderColor = Color.FromArgb(31, 43, 70),
            Margin = new Padding(0, 0, 0, 14), Tag = "full"
        };
        var engineBadge = new Label { Text = "◎", Font = new Font("Segoe UI Symbol", 20f), ForeColor = Color.FromArgb(77, 208, 255), AutoSize = true, Location = new Point(12, 13), Tag = "cyan" };
        var engineTitle = new Label { Text = "SOFTETHER VPN ENGINE", Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = Color.FromArgb(242, 245, 251), AutoSize = true, Location = new Point(52, 13), Tag = "primary" };
        var engineSubtitle = new Label { Text = "Built-in Windows connection runtime", Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(147, 161, 188), AutoSize = true, Location = new Point(52, 34), Tag = "secondary" };
        engineCard.Controls.AddRange(new Control[] { engineBadge, engineTitle, engineSubtitle });
        page.Controls.Add(engineCard);

        // Connection fields card.
        connectionCard = new RoundedPanel
        {
            Height = 300, Radius = 20, Padding = new Padding(15),
            FillColor = Color.FromArgb(17, 26, 44), BorderColor = Color.FromArgb(31, 43, 70),
            Margin = new Padding(0, 0, 0, 14), Tag = "full"
        };
        var formTitle = new Label
        {
            Text = "CONNECTION INFO",
            AutoSize = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(147, 161, 188),
            Location = new Point(16, 13),
            Tag = "secondary"
        };
        var fields = new FlowLayoutPanel
        {
            Location = new Point(15, 40),
            Size = new Size(420, 238),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.FromArgb(17, 26, 44),
            Margin = Padding.Empty,
            Tag = "formFields"
        };
        fields.Controls.Add(MakeField("SERVER / HOST", host));
        fields.Controls.Add(MakeField("USERNAME", user));
        fields.Controls.Add(MakeField("PASSWORD", pass));
        rememberMe.Text = "Remember me  |  مرا به خاطر بسپار";
        rememberMe.AutoSize = true;
        rememberMe.ForeColor = Color.FromArgb(220, 228, 240);
        rememberMe.BackColor = Color.FromArgb(17, 26, 44);
        rememberMe.Margin = new Padding(0, 7, 0, 0);
        rememberMe.Tag = "secondary";
        fields.Controls.Add(rememberMe);
        connectionCard.Controls.Add(formTitle);
        connectionCard.Controls.Add(fields);
        page.Controls.Add(connectionCard);

        connectButton.Text = "Connect";
        connectButton.Height = 54;
        connectButton.FlatStyle = FlatStyle.Flat;
        connectButton.FlatAppearance.BorderSize = 0;
        connectButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(72, 140, 250);
        connectButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(36, 105, 220);
        connectButton.BackColor = Color.FromArgb(59, 130, 246);
        connectButton.ForeColor = Color.White;
        connectButton.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        connectButton.Margin = new Padding(0, 0, 0, 14);
        connectButton.Tag = "full";
        connectButton.Resize += (_, _) => SetRoundedButtonRegion(connectButton, 16);
        connectButton.Click += async (_, _) => await ToggleConnectionAsync();
        page.Controls.Add(connectButton);

        // Existing live traffic chart remains available below the Android-style cards.
        chartCard = new RoundedPanel
        {
            Height = 178, Radius = 18, Padding = new Padding(10),
            FillColor = Color.FromArgb(17, 26, 44), BorderColor = Color.FromArgb(31, 43, 70),
            Margin = new Padding(0, 0, 0, 8), Tag = "full"
        };
        chart.Dock = DockStyle.Fill;
        chart.BackColor = Color.FromArgb(17, 26, 44);
        chart.Margin = Padding.Empty;
        chartCard.Controls.Add(chart);
        page.Controls.Add(chartCard);

        note.Dock = DockStyle.None;
        note.AutoSize = false;
        note.Height = 58;
        note.TextAlign = ContentAlignment.MiddleCenter;
        note.Font = new Font("Segoe UI", 8f);
        note.ForeColor = Color.FromArgb(95, 110, 138);
        note.Margin = new Padding(0, 2, 0, 0);
        note.Tag = "full";
        note.Text = "The first connection may ask for Administrator permission to register the SoftEther service and VPN adapter. Traffic is measured from the Windows VPN adapter.";
        page.Controls.Add(note);

        void UpdateLayout()
        {
            if (scrollHost is null || page is null) return;
            int pageWidth = Math.Max(520, scrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            page.Width = pageWidth;
            int full = Math.Max(440, page.ClientSize.Width - page.Padding.Horizontal);
            foreach (Control c in page.Controls)
                if (Equals(c.Tag, "full")) c.Width = full;
            if (headerPanel is not null)
            {
                if (themeButton is not null) themeButton.Location = new Point(full - 92, 7);
                if (menuButton is not null) menuButton.Location = new Point(full - 44, 7);
            }
            if (powerOrb is not null) powerOrb.Location = new Point((full - powerOrb.Width) / 2, 0);
            if (statusPill is not null) statusPill.Location = new Point((full - statusPill.Width) / 2, 2);
            if (state is not null) state.Location = new Point(35, 8);
            if (fields is not null)
            {
                fields.Width = Math.Max(360, full - 32);
                foreach (Control field in fields.Controls)
                {
                    field.Width = fields.ClientSize.Width;
                    if (field is FlowLayoutPanel fieldPanel && fieldPanel.Controls.Count > 1 && fieldPanel.Controls[1] is TextBox edit)
                        edit.Width = Math.Max(300, fields.ClientSize.Width - 2);
                }
            }
        }
        scrollHost.Resize += (_, _) => UpdateLayout();
        page.SizeChanged += (_, _) => UpdateLayout();
        UpdateLayout();

        timer.Tick += async (_, _) => await OnTimerTickAsync();
        timer.Start();
        LoadRememberedData();
        rememberMe.CheckedChanged += (_, _) => { if (!rememberMe.Checked) RememberMeStore.Clear(); };

        // Notification-area (system tray) icon.
        BuildTrayIcons();
        trayConnectionItem.Click += async (_, _) => await ToggleConnectionAsync();
        trayAutoStartItem.Click += (_, _) => ToggleAutoStart();
        trayMenu.Items.Add(trayStatusItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(trayConnectionItem);
        trayMenu.Items.Add("Open Open-SSTP", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(trayAutoStartItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, async (_, _) => await ExitApplicationAsync());
        trayMenu.Opening += (_, _) => { RefreshTrayMenu(); trayAutoStartItem.Checked = IsAutoStartEnabled(); };
        trayConnectionItem.Font = new Font(trayConnectionItem.Font, FontStyle.Bold);
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.Icon = trayIconIdle ?? SystemIcons.Application;
        trayIcon.Text = "Open-SSTP — Not connected";
        trayIcon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        trayIcon.BalloonTipClicked += (_, _) => RestoreFromTray();
        trayIcon.Visible = true;
        trayReady = true;
        RefreshTrayMenu();

        // A second launch of the exe (or Start-menu shortcut) brings this instance back from the tray.
        try
        {
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
            showEventWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
            {
                try { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(RestoreFromTray)); } catch { }
            }, null, Timeout.Infinite, false);
        }
        catch { }

        if (startHidden) ShowInTaskbar = false;
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) HideToTray(); };
        FormClosing += (_, e) =>
        {
            SaveRememberedData();
            bool systemClosing = e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing or CloseReason.ApplicationExitCall;
            if (!exitRequested && !systemClosing && trayReady)
            {
                e.Cancel = true;
                HideToTray();
                if (!trayHintShown)
                {
                    trayHintShown = true;
                    trayIcon.ShowBalloonTip(3000, "Open-SSTP", "Still running in the system tray. Right-click the icon to connect, disconnect or exit.", ToolTipIcon.Info);
                }
            }
            else
            {
                timer.Stop();
                showEventWait?.Unregister(null);
                showEvent?.Dispose();
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayMenu.Dispose();
                trayIconIdle?.Dispose(); trayIconBusy?.Dispose(); trayIconOn?.Dispose();
                appMenu.Dispose();
            }
        };
        ApplyTheme();
    }

    Button MakeHeaderButton(string text, string role)
    {
        var button = new Button
        {
            Text = text,
            Size = new Size(40, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(22, 33, 58),
            ForeColor = Color.FromArgb(127, 176, 255),
            Font = new Font("Segoe UI Symbol", 16f),
            Tag = "iconButton",
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(31, 43, 70);
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(31, 46, 76);
        return button;
    }

    RoundedPanel MakeSpeedCard(string symbol, string caption, Label value, Color accent)
    {
        var card = new RoundedPanel
        {
            Radius = 18,
            FillColor = Color.FromArgb(17, 26, 44),
            BorderColor = Color.FromArgb(31, 43, 70),
            Padding = new Padding(13, 9, 12, 8)
        };
        var glyph = new Label { Text = symbol, AutoSize = true, Font = new Font("Segoe UI", 15f, FontStyle.Bold), ForeColor = accent, Location = new Point(12, 7), Tag = caption == "DOWNLOAD" ? "green" : "blue" };
        var title = new Label { Text = caption, AutoSize = true, Font = new Font("Segoe UI", 8f, FontStyle.Bold), ForeColor = Color.FromArgb(95, 110, 138), Location = new Point(38, 13), Tag = "muted" };
        value.AutoSize = true;
        value.Font = new Font("Segoe UI Semibold", 16f, FontStyle.Bold);
        value.ForeColor = Color.FromArgb(242, 245, 251);
        value.Location = new Point(13, 47);
        value.Tag = caption == "DOWNLOAD" ? "green" : "blue";
        var spark = new MiniTrafficSparkline { Location = new Point(13, 75), Size = new Size(180, 18), Accent = accent, BackColor = card.FillColor };
        if (caption == "DOWNLOAD") downloadSpark = spark; else uploadSpark = spark;
        card.Controls.AddRange(new Control[] { glyph, title, value, spark });
        return card;
    }

    static void SetRoundedButtonRegion(Button button, int radius)
    {
        if (button.Width <= 0 || button.Height <= 0) return;
        int d = Math.Min(radius * 2, Math.Min(button.Width, button.Height));
        using var path = new GraphicsPath();
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(button.Width - d - 1, 0, d, d, 270, 90);
        path.AddArc(button.Width - d - 1, button.Height - d - 1, d, d, 0, 90);
        path.AddArc(0, button.Height - d - 1, d, d, 90, 90);
        path.CloseFigure();
        var old = button.Region;
        button.Region = new Region(path);
        old?.Dispose();
    }

    void ApplyTheme()
    {
        Color bg = darkTheme ? Color.FromArgb(6, 10, 19) : Color.FromArgb(246, 248, 252);
        Color card = darkTheme ? Color.FromArgb(17, 26, 44) : Color.White;
        Color field = darkTheme ? Color.FromArgb(14, 22, 38) : Color.FromArgb(241, 245, 250);
        Color stroke = darkTheme ? Color.FromArgb(31, 43, 70) : Color.FromArgb(216, 224, 236);
        Color textColor = darkTheme ? Color.FromArgb(242, 245, 251) : Color.FromArgb(15, 27, 45);
        Color secondary = darkTheme ? Color.FromArgb(147, 161, 188) : Color.FromArgb(81, 98, 122);
        Color muted = darkTheme ? Color.FromArgb(95, 110, 138) : Color.FromArgb(94, 109, 132);
        BackColor = bg;
        ForeColor = textColor;
        if (scrollHost is not null) scrollHost.BackColor = bg;
        if (page is not null) page.BackColor = bg;
        if (headerPanel is not null) headerPanel.BackColor = bg;
        if (statusPill is not null)
        {
            statusPill.FillColor = darkTheme ? Color.FromArgb(30, 107, 127, 163) : Color.FromArgb(235, 239, 246);
            statusPill.BackColor = statusPill.FillColor;
            statusPill.BorderColor = darkTheme ? Color.FromArgb(80, 107, 127, 163) : stroke;
            statusPill.Invalidate();
        }
        foreach (Control c in AllControls(this))
        {
            if (c is RoundedPanel rp)
            {
                if (!ReferenceEquals(rp, statusPill)) rp.FillColor = Equals(rp.Tag, "fieldCard") ? field : card;
                rp.BackColor = rp.FillColor;
                rp.BorderColor = stroke;
                rp.Invalidate();
            }
            if (c is Panel panel && c is not RoundedPanel && !ReferenceEquals(panel, scrollHost) && !ReferenceEquals(panel, page))
                panel.BackColor = Equals(panel.Tag, "full") ? bg : card;
            if (c is FlowLayoutPanel flow && !ReferenceEquals(flow, page)) flow.BackColor = card;
            if (c is TableLayoutPanel table) table.BackColor = bg;
            if (c is TextBox tb) { tb.BackColor = field; tb.ForeColor = textColor; }
            if (c is MiniTrafficSparkline spark) spark.BackColor = card;
            if (c is Label label)
            {
                string role = label.Tag as string ?? "primary";
                label.ForeColor = role switch
                {
                    "muted" or "full" => muted,
                    "secondary" => secondary,
                    "green" => Color.FromArgb(46, 190, 145),
                    "statusDot" => connected ? Color.FromArgb(46, 190, 145) : connecting ? Color.FromArgb(45, 160, 205) : muted,
                    "blue" or "cyan" => darkTheme ? Color.FromArgb(127, 176, 255) : Color.FromArgb(45, 105, 195),
                    "amber" => darkTheme ? Color.FromArgb(255, 190, 90) : Color.FromArgb(160, 100, 20),
                    "status" => state.Text.Contains("CONNECTED", StringComparison.OrdinalIgnoreCase) && !state.Text.Contains("NOT", StringComparison.OrdinalIgnoreCase)
                        ? Color.FromArgb(46, 190, 145) : secondary,
                    _ => textColor
                };
            }
            if (c is CheckBox cb) { cb.ForeColor = secondary; cb.BackColor = card; }
            if (c is Button b && Equals(b.Tag, "iconButton"))
            {
                b.BackColor = darkTheme ? Color.FromArgb(22, 33, 58) : Color.White;
                b.ForeColor = darkTheme ? Color.FromArgb(127, 176, 255) : Color.FromArgb(54, 105, 190);
                b.FlatAppearance.BorderColor = stroke;
            }
        }
        if (connectButton is not null)
        {
            connectButton.BackColor = Color.FromArgb(59, 130, 246);
            connectButton.ForeColor = Color.White;
        }
        if (chart is not null) chart.BackColor = card;
        if (powerOrb is not null) { powerOrb.DarkTheme = darkTheme; powerOrb.Invalidate(); }
        UpdateStatusPill();
    }

    static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in AllControls(child)) yield return nested;
        }
    }

    // When started with --tray (e.g. from "Start with Windows") the window stays hidden until the tray icon is used.
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
        trayIcon.Visible = true;
        RefreshTrayMenu();
    }

    void RestoreFromTray()
    {
        startHidden = false;
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        // Briefly toggling TopMost reliably brings the window forward even when Windows blocks plain Activate().
        TopMost = true; TopMost = false;
        Activate();
    }

    async Task ExitApplicationAsync()
    {
        if (exiting) return;
        exiting = true;
        try
        {
            // Leaving the app should not leave a VPN session running with no UI to stop it.
            if (connected && engine is not null)
            {
                trayIcon.Text = "Open-SSTP — Disconnecting…";
                try { await engine.DisconnectAsync(); } catch { }
                connected = false;
            }
        }
        finally
        {
            exitRequested = true;
            trayReady = false;
            Close();
        }
    }

    void BuildTrayIcons()
    {
        Icon baseIcon = Icon ?? SystemIcons.Application;
        trayIconIdle = MakeStatusIcon(baseIcon, null);
        trayIconBusy = MakeStatusIcon(baseIcon, Color.FromArgb(255, 190, 60));
        trayIconOn = MakeStatusIcon(baseIcon, Color.FromArgb(46, 204, 113));
    }

    // Draws the app icon with a small coloured status dot (none = idle, amber = busy, green = connected).
    static Icon MakeStatusIcon(Icon baseIcon, Color? dot)
    {
        if (dot is null) return (Icon)baseIcon.Clone();
        try
        {
            const int size = 32;
            using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);
                g.DrawImage(baseIcon.ToBitmap(), new Rectangle(0, 0, size, size));
                var r = new Rectangle(size - 15, size - 15, 14, 14);
                using var ring = new SolidBrush(Color.White);
                using var fill = new SolidBrush(dot.Value);
                g.FillEllipse(ring, r);
                g.FillEllipse(fill, Rectangle.Inflate(r, -2, -2));
            }
            IntPtr h = bmp.GetHicon();
            try { return (Icon)System.Drawing.Icon.FromHandle(h).Clone(); }
            finally { DestroyIcon(h); }
        }
        catch { return (Icon)baseIcon.Clone(); }
    }

    static bool IsAutoStartEnabled()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(AutoStartKey); return k?.GetValue(AutoStartValue) is string v && v.Length > 0; }
        catch { return false; }
    }

    void ToggleAutoStart()
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(AutoStartKey);
            if (IsAutoStartEnabled()) k.DeleteValue(AutoStartValue, false);
            else k.SetValue(AutoStartValue, "\"" + Application.ExecutablePath + "\" --tray");
            trayAutoStartItem.Checked = IsAutoStartEnabled();
        }
        catch (Exception ex) { MessageBox.Show("Could not change the Start with Windows setting.\n\n" + ex.Message, "Open-SSTP", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void RefreshTrayMenu()
    {
        if (!trayReady) return;
        string status = connected ? "Connected" : connecting ? "Working…" : "Not connected";
        trayStatusItem.Text = "Open-SSTP — " + status;
        trayConnectionItem.Text = connected ? "Disconnect VPN" : connecting ? "Please wait…" : "Connect VPN";
        trayConnectionItem.Enabled = !connecting;
        trayIcon.Text = "Open-SSTP — " + status;
        trayIcon.Icon = connected ? (trayIconOn ?? trayIconIdle ?? SystemIcons.Application)
                      : connecting ? (trayIconBusy ?? trayIconIdle ?? SystemIcons.Application)
                      : (trayIconIdle ?? SystemIcons.Application);
        powerOrb?.SetState(connected ? "connected" : connecting ? "connecting" : state.Text.Contains("FAILED", StringComparison.OrdinalIgnoreCase) ? "error" : "disconnected");
        if (statusDot is not null) statusDot.ForeColor = connected ? Color.FromArgb(46, 230, 166) : connecting ? Color.FromArgb(77, 208, 255) : Color.FromArgb(107, 127, 163);
        UpdateStatusPill();
    }

    void UpdateStatusPill()
    {
        if (statusDot is not null) statusDot.ForeColor = connected ? Color.FromArgb(46, 230, 166) : connecting ? Color.FromArgb(77, 208, 255) : Color.FromArgb(107, 127, 163);
        if (statusPill is not null)
        {
            statusPill.FillColor = connected ? Color.FromArgb(34, 46, 230, 166) : connecting ? Color.FromArgb(30, 77, 208, 255) : darkTheme ? Color.FromArgb(30, 107, 127, 163) : Color.FromArgb(235, 239, 246);
            statusPill.BackColor = statusPill.FillColor;
            statusPill.BorderColor = connected ? Color.FromArgb(90, 46, 230, 166) : connecting ? Color.FromArgb(85, 77, 208, 255) : darkTheme ? Color.FromArgb(80, 107, 127, 163) : Color.FromArgb(216, 224, 236);
            statusPill.Invalidate();
        }
    }

    void NotifyTray(string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        // Balloons are only useful when the window is out of sight.
        if (!Visible) trayIcon.ShowBalloonTip(2500, "Open-SSTP", message, icon);
    }

    async Task ToggleConnectionAsync()
    {
        if (connecting) return;
        if (connected)
        {
            connecting = true; connectButton.Enabled = false; state.Text = "DISCONNECTING..."; RefreshTrayMenu();
            try
            {
                engine ??= new SoftEtherClientEngine();
                await engine.DisconnectAsync();
                connected = false; ResetTraffic();
                state.Text = "NOT CONNECTED"; state.ForeColor = Color.FromArgb(255, 190, 90);
                note.Text = "Disconnected. VPN traffic graph is paused.";
                NotifyTray("Disconnected");
            }
            catch (Exception ex) { MessageBox.Show(DescribeError(ex), "Disconnect failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { connecting = false; connectButton.Enabled = true; connectButton.Text = connected ? "Disconnect" : "Connect"; RefreshTrayMenu(); }
            return;
        }

        if (string.IsNullOrWhiteSpace(host.Text))
        {
            // Nothing to connect to yet (e.g. clicked "Connect" in the tray on first run): ask for the server.
            RestoreFromTray(); host.Focus();
            note.Text = "Enter a VPN Gate server first, then press Connect.";
            return;
        }
        connecting = true; connectButton.Enabled = false; state.Text = "CONNECTING..."; state.ForeColor = Color.FromArgb(255, 205, 130);
        RefreshTrayMenu();
        note.Text = "Preparing the bundled SoftEther engine, then connecting to hub VPNGATE...";
        try
        {
            engine ??= new SoftEtherClientEngine();
            await engine.ConnectAsync(host.Text, user.Text, pass.Text);
            lastStatusPoll = DateTime.MinValue;
            note.Text = "Connection request sent. Waiting for SoftEther to confirm the session...";
            await PollConnectionStateAsync();
        }
        catch (Exception ex)
        {
            connected = false; ResetTraffic(); state.Text = "CONNECTION FAILED"; state.ForeColor = Color.FromArgb(255, 115, 115);
            note.Text = "SoftEther connection failed. See the error message.";
            NotifyTray("Connection failed", ToolTipIcon.Error);
            MessageBox.Show(DescribeError(ex), "VPN connection failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { connecting = false; connectButton.Enabled = true; connectButton.Text = connected ? "Disconnect" : "Connect"; RefreshTrayMenu(); }
    }

    async Task OnTimerTickAsync()
    {
        if (IsDisposed || connecting) return;
        if (DateTime.UtcNow - lastStatusPoll >= TimeSpan.FromSeconds(4)) await PollConnectionStateAsync();
        UpdateVpnTraffic();
    }

    async Task PollConnectionStateAsync()
    {
        if (polling || engine is null) return;
        polling = true; lastStatusPoll = DateTime.UtcNow;
        try
        {
            bool nowConnected = await engine.IsConnectedAsync();
            if (nowConnected != connected)
            {
                connected = nowConnected;
                if (connected)
                {
                    state.Text = "CONNECTED"; state.ForeColor = Color.FromArgb(63, 220, 164);
                    note.Text = "Connected through SoftEther. Speed graph reads counters from the VPN adapter.";
                    connectButton.Text = "Disconnect";
                    ResetTraffic();
                    NotifyTray("Connected");
                }
                else
                {
                    state.Text = "NOT CONNECTED"; state.ForeColor = Color.FromArgb(255, 190, 90);
                    note.Text = "SoftEther reports no active session. VPN speed is shown as zero.";
                    connectButton.Text = "Connect";
                    ResetTraffic();
                }
            }
        }
        catch
        {
            // A temporary status-query failure must not fabricate a connected state or traffic.
            connected = false; state.Text = "STATUS UNAVAILABLE"; state.ForeColor = Color.FromArgb(255, 190, 90);
            connectButton.Text = "Connect"; ResetTraffic();
        }
        finally { polling = false; RefreshTrayMenu(); }
    }

    void UpdateVpnTraffic()
    {
        if (!connected) { rx.Text = "↓ 0 KB/s"; tx.Text = "↑ 0 KB/s"; downloadSpark?.AddSample(0); uploadSpark?.AddSample(0); chart.Caption = "VPN traffic (idle until SoftEther reports connected)"; chart.Add(0, 0); return; }
        var nic = SoftEtherClientEngine.FindVpnInterface();
        if (nic is null)
        {
            rx.Text = "↓ 0 KB/s"; tx.Text = "↑ 0 KB/s"; downloadSpark?.AddSample(0); uploadSpark?.AddSample(0); chart.Caption = "Connected session reported; VPN adapter counters unavailable"; chart.Add(0, 0); return;
        }
        try
        {
            var stats = nic.GetIPStatistics();
            if (!string.Equals(lastAdapterId, nic.Id, StringComparison.Ordinal))
            {
                lastAdapterId = nic.Id; lastIn = stats.BytesReceived; lastOut = stats.BytesSent;
                rx.Text = "↓ 0 KB/s"; tx.Text = "↑ 0 KB/s"; downloadSpark?.AddSample(0); uploadSpark?.AddSample(0); chart.Add(0, 0); return;
            }
            long inNow = stats.BytesReceived, outNow = stats.BytesSent;
            long down = Math.Max(0, inNow - lastIn), up = Math.Max(0, outNow - lastOut);
            lastIn = inNow; lastOut = outNow;
            rx.Text = "↓ " + Fmt(down); tx.Text = "↑ " + Fmt(up); downloadSpark?.AddSample(down); uploadSpark?.AddSample(up); chart.Caption = "Measured SoftEther VPN adapter traffic (bytes per second)"; chart.Add(down, up);
        }
        catch { rx.Text = "↓ 0 KB/s"; tx.Text = "↑ 0 KB/s"; downloadSpark?.AddSample(0); uploadSpark?.AddSample(0); chart.Add(0, 0); }
    }

    void ResetTraffic()
    {
        lastAdapterId = null; lastIn = 0; lastOut = 0; rx.Text = "↓ 0 KB/s"; tx.Text = "↑ 0 KB/s"; downloadSpark?.ClearSamples(); uploadSpark?.ClearSamples(); chart.ClearSamples();
    }

    void LoadRememberedData()
    {
        try
        {
            var saved = RememberMeStore.Load();
            if (saved is null) return;
            host.Text = saved.Host; user.Text = saved.UserName; pass.Text = saved.Password; rememberMe.Checked = true;
        }
        catch (Exception ex) { MessageBox.Show("Saved login information could not be read. You can enter it again.\n\n" + ex.Message, "Remember me", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void SaveRememberedData()
    {
        try { if (rememberMe.Checked) RememberMeStore.Save(host.Text.Trim(), user.Text, pass.Text); else RememberMeStore.Clear(); }
        catch (Exception ex) { MessageBox.Show("Could not save the login information securely. The password was not saved.\n\n" + ex.Message, "Remember me", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    Control MakeField(string caption, TextBox box)
    {
        var panel = new FlowLayoutPanel { Width = 420, Height = 61, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 3), BackColor = Color.FromArgb(17, 26, 44) };
        panel.Controls.Add(new Label { Text = caption, AutoSize = true, ForeColor = Color.FromArgb(147, 161, 188), Font = new Font("Segoe UI", 8, FontStyle.Bold), Tag = "secondary" });
        box.Width = 415; box.Height = 30; box.BackColor = Color.FromArgb(14, 22, 38); box.ForeColor = Color.FromArgb(242, 245, 251); box.BorderStyle = BorderStyle.FixedSingle; box.Font = new Font("Segoe UI", 9.5f); panel.Controls.Add(box); return panel;
    }

    // Builds a full, never-empty error text (type + message + inner errors + location) and saves it to
    // %LocalAppData%\OpenSSTP\last-error.log so it can be copied or sent for diagnosis.
    static string DescribeError(Exception ex)
    {
        var sb = new System.Text.StringBuilder();
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            sb.AppendLine(e.GetType().FullName + (string.IsNullOrWhiteSpace(e.Message) ? " (no message)" : ": " + e.Message.Trim()));
            if (e is System.ComponentModel.Win32Exception w) sb.AppendLine("Win32 error code: " + w.NativeErrorCode);
        }
        var stack = (ex.StackTrace ?? string.Empty).Split('\n').Take(6);
        sb.AppendLine().AppendLine("Where:").AppendLine(string.Join("\n", stack).Trim());
        var text = sb.ToString().Trim();
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenSSTP");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "last-error.log"), DateTime.Now.ToString("u") + Environment.NewLine + text);
            text += "\n\n(Saved to: " + Path.Combine(dir, "last-error.log") + ")";
        }
        catch { }
        return text;
    }

    static string Fmt(long bytesPerSecond) => bytesPerSecond >= 1024 * 1024 ? $"{bytesPerSecond / 1024d / 1024:0.00} MB/s" : $"{bytesPerSecond / 1024d:0.0} KB/s";
}

public sealed class RoundedPanel : Panel
{
    public int Radius { get; set; } = 18;
    public Color FillColor { get; set; } = Color.FromArgb(17, 26, 44);
    public Color BorderColor { get; set; } = Color.FromArgb(31, 43, 70);

    public RoundedPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = FillColor;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent?.BackColor ?? SystemColors.Control);
        var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var path = RoundedPath(rect, Radius);
        using var brush = new SolidBrush(FillColor);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
        using var path = RoundedPath(rect, Radius);
        using var pen = new Pen(BorderColor, 1f);
        e.Graphics.DrawPath(pen, path);
    }

    static GraphicsPath RoundedPath(Rectangle r, int radius)
    {
        int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

public sealed class AndroidLogoControl : Control
{
    public AndroidLogoControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = new GraphicsPath();
        const int radius = 12;
        path.AddArc(r.X, r.Y, radius * 2, radius * 2, 180, 90);
        path.AddArc(r.Right - radius * 2, r.Y, radius * 2, radius * 2, 270, 90);
        path.AddArc(r.Right - radius * 2, r.Bottom - radius * 2, radius * 2, radius * 2, 0, 90);
        path.AddArc(r.X, r.Bottom - radius * 2, radius * 2, radius * 2, 90, 90);
        path.CloseFigure();
        using (var brush = new LinearGradientBrush(r, Color.FromArgb(59, 130, 246), Color.FromArgb(124, 92, 255), 35f)) e.Graphics.FillPath(brush, path);
        using var shield = new GraphicsPath();
        shield.AddPolygon(new[] { new Point(21, 8), new Point(32, 12), new Point(31, 24), new Point(21, 34), new Point(11, 24), new Point(10, 12) });
        using var pen = new Pen(Color.White, 2.2f) { LineJoin = LineJoin.Round };
        e.Graphics.DrawPath(pen, shield);
        using var check = new Pen(Color.White, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        e.Graphics.DrawLines(check, new[] { new Point(16, 21), new Point(20, 25), new Point(27, 17) });
    }
}

public sealed class PowerOrbControl : Control
{
    string state = "disconnected";
    public bool DarkTheme { get; set; } = true;

    public PowerOrbControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }

    public void SetState(string value) { state = value; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.FromArgb(6, 10, 19));
        float cx = Width / 2f, cy = Height / 2f;
        bool live = state == "connected" || state == "connecting";
        Color accent = state == "connected" ? Color.FromArgb(46, 230, 166)
            : state == "connecting" ? Color.FromArgb(77, 208, 255)
            : state == "error" ? Color.FromArgb(255, 107, 122)
            : Color.FromArgb(107, 127, 163);
        float unit = Math.Min(Width, Height) / 220f;
        float glow = 102f * unit;
        for (int i = 5; i >= 0; i--)
        {
            float size = glow * (1.0f + i * 0.08f);
            int alpha = (live ? 18 : 6) + (5 - i) * (live ? 5 : 2);
            using var b = new SolidBrush(Color.FromArgb(Math.Min(90, alpha), accent));
            g.FillEllipse(b, cx - size, cy - size, size * 2, size * 2);
        }
        float ring = 76f * unit;
        using (var ringPen = new Pen(Color.FromArgb(live ? 185 : 85, accent), 2f * unit))
            g.DrawEllipse(ringPen, cx - ring, cy - ring, ring * 2, ring * 2);
        float core = 64f * unit;
        var coreRect = new RectangleF(cx - core, cy - core, core * 2, core * 2);
        using (var brush = new LinearGradientBrush(coreRect,
            DarkTheme ? Color.FromArgb(30, 43, 73) : Color.FromArgb(226, 235, 248),
            DarkTheme ? Color.FromArgb(14, 22, 38) : Color.FromArgb(194, 210, 233), 90f))
            g.FillEllipse(brush, coreRect);
        using (var border = new Pen(Color.FromArgb(live ? 230 : 140, accent), 2f * unit)) g.DrawEllipse(border, coreRect);

        // Power glyph: circular arc with a short vertical stem.
        Color glyphColor = state == "disconnected" ? (DarkTheme ? Color.FromArgb(147, 161, 188) : Color.FromArgb(81, 98, 122)) : accent;
        using var glyphPen = new Pen(glyphColor, 5f * unit) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float gr = 22f * unit;
        g.DrawArc(glyphPen, cx - gr, cy - gr, gr * 2, gr * 2, -55f, 290f);
        g.DrawLine(glyphPen, cx, cy - 30f * unit, cx, cy - 7f * unit);
    }
}

public sealed class MiniTrafficSparkline : Control
{
    readonly Queue<double> samples = new();
    public Color Accent { get; set; } = Color.FromArgb(46, 230, 166);

    public MiniTrafficSparkline()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public void AddSample(long bytesPerSecond)
    {
        samples.Enqueue(Math.Max(0, bytesPerSecond));
        while (samples.Count > 28) samples.Dequeue();
        Invalidate();
    }

    public void ClearSamples() { samples.Clear(); AddSample(0); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(BackColor);
        var values = samples.ToArray();
        if (values.Length < 2 || Width < 4 || Height < 4) return;
        double max = Math.Max(1024, values.Max()) * 1.15;
        var points = values.Select((v, i) => new PointF(
            1 + i * (Width - 3f) / (values.Length - 1),
            Height - 2 - (float)(v / max * (Height - 5)))).ToArray();
        using var pen = new Pen(Color.FromArgb(215, Accent), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.DrawLines(pen, points);
    }
}

public sealed class TrafficChart : Control
{
    readonly Queue<double> incoming = new(), outgoing = new();
    public string Caption { get; set; } = "Measured VPN adapter traffic";
    public TrafficChart() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw, true); }
    public void Add(long rx, long tx) { incoming.Enqueue(rx / 1024d); outgoing.Enqueue(tx / 1024d); while (incoming.Count > 90) incoming.Dequeue(); while (outgoing.Count > 90) outgoing.Dequeue(); Invalidate(); }
    public void ClearSamples() { incoming.Clear(); outgoing.Clear(); Add(0, 0); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.Clear(BackColor);
        using var grid = new Pen(Color.FromArgb(42, 55, 73)); for (int i = 1; i < 5; i++) e.Graphics.DrawLine(grid, 0, Height * i / 5, Width, Height * i / 5);
        Draw(incoming, Color.FromArgb(72, 170, 255), e.Graphics); Draw(outgoing, Color.FromArgb(63, 220, 164), e.Graphics);
        using var font = new Font("Segoe UI", 8); using var brush = new SolidBrush(Color.FromArgb(155, 170, 190)); e.Graphics.DrawString(Caption, font, brush, 8, 8);
    }
    void Draw(IEnumerable<double> vals, Color color, Graphics g)
    {
        var a = vals.ToArray(); if (a.Length < 2) return; double max = Math.Max(10, a.Max()) * 1.15;
        var pts = a.Select((v, i) => new PointF(i * (Width - 2f) / Math.Max(1, a.Length - 1), Height - 8 - (float)(v / max * (Height - 24)))).ToArray();
        using var pen = new Pen(color, 2.2f); g.DrawLines(pen, pts);
    }
}
