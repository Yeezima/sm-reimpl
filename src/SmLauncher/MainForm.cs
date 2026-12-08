using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SmLauncher.Core;

namespace SmLauncher;

/// <summary>
/// The launcher window. Top: the installed build and the update line (Update / Resume update). Middle: "What's new" of the newest build, as plain
/// text. Then the progress (percent, MB, speed, time left, Cancel) while an update runs, the Play / Host / Join buttons, and the links: Check files,
/// Roll back, the release page, Report an issue, the install folder, Clear caches. The first run shows a set-up panel instead (install folder,
/// use the unpacked build the launcher came in, or download the newest).
/// </summary>
sealed class MainForm : Form
{
    static readonly Color Accent = Color.FromArgb(0x7A, 0x5A, 0x1E);        // the Update button (dark amber; the links use Theme.Accent)
    static readonly Color PlayGreen = Theme.Green;
    static readonly Color Good = Theme.GoodText;
    static readonly Color Warn = Theme.WarnText;
    static readonly Color Bad = Theme.BadText;
    static readonly Color Muted = Theme.Muted;

    readonly Args _args;
    readonly SafeHttp _http = new(NetPolicy.GitHub);
    readonly ReleaseSource _source;
    readonly string? _adoptCandidate;
    readonly VersionFile? _adoptVersion;
    InstallLayout? _layout;
    RootLock? _lock;
    Updater? _updater;
    AppLog? _log;
    ReleaseInfo? _newest;
    string? _checkProblem;

    CancellationTokenSource? _cts;
    bool _busy;
    UpdatePhase? _busyPhase;
    bool _firstRun;
    bool _closingAfterCancel;
    bool _playable;
    string? _newerLauncher;
    bool _handedOver;

    // controls
    readonly TilePanel _main = new() { Dock = DockStyle.Fill };
    readonly TilePanel _setup = new() { Dock = DockStyle.Fill, Visible = false };
    readonly DarkLabel _installed = new() { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
    readonly DarkLabel _installedSub = new() { AutoSize = true, ForeColor = Muted };
    readonly DarkLabel _notice = new() { AutoSize = true, ForeColor = Warn, Visible = false };
    readonly DarkLabel _update = new() { AutoSize = true, Font = new Font("Segoe UI", 10f) };
    readonly Button _btnUpdate = new() { Text = "Update", AutoSize = true, Visible = false };
    readonly DarkLabel _notesTitle = new() { AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Text = "What's new" };
    readonly TextBox _notes = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = Theme.Input, BorderStyle = BorderStyle.FixedSingle };
    readonly TileTable _progressPanel = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Visible = false, Padding = new Padding(16, 4, 16, 4) };
    readonly DarkProgress _progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Height = 22, MinimumSize = new Size(40, 22), Margin = new Padding(0, 3, 8, 3) };
    readonly DarkLabel _progressText = new() { AutoSize = true };
    readonly Button _btnCancel = new() { Text = "Cancel", AutoSize = true };
    readonly Button _btnPlay = new() { Text = "PLAY", AutoSize = false, Size = new Size(150, 44), Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
    readonly Button _btnMapmaker = new() { Text = "MAPMAKER", AutoSize = false, Size = new Size(150, 44), Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
    readonly Button _btnPlaytest = new() { Text = "PLAY TEST MAP", AutoSize = false, Size = new Size(150, 44), Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
    readonly ToolTip _tips = new() { InitialDelay = 300, AutoPopDelay = 15000 };
    string? _playtestProblem = "No build is installed yet.";     // why PLAY TEST MAP is off (RefreshInstalled), null when the build can play a map
    System.Diagnostics.Process? _playtest;                         // the hidden PowerShell of the play test this launcher started
    System.Windows.Forms.Timer? _playtestPoll;
    MapPlaytestWatch? _playtestWatch;
    readonly DarkCheckBox _cbSafeMode = new() { AutoSize = true, Text = "Old GPU / safe mode (simpler graphics for old graphics cards)", Margin = new Padding(0, 10, 3, 3) };
    readonly LinkLabel _lnkCheck = Link("Check files");
    readonly LinkLabel _lnkRollback = Link("Roll back to the previous version");
    readonly LinkLabel _lnkRelease = Link("Open the release page");
    readonly LinkLabel _lnkIssues = Link("Report an issue");
    readonly LinkLabel _lnkFolder = Link("Open the install folder");
    readonly LinkLabel _lnkCaches = Link("Repair: clear caches");
    readonly LinkLabel _lnkSelfUpdate = Link("A newer launcher came with this build: update the launcher");
    readonly DarkLabel _folder = new() { AutoSize = false, Ellipsize = true, ForeColor = Muted, Padding = new Padding(16, 2, 16, 8) };
    // set-up (first run)
    readonly TextBox _setupFolder = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 8, 3) };
    readonly Button _btnBrowse = new() { Text = "Browse...", AutoSize = true };
    readonly DarkRadioButton _rbAdopt = new() { AutoSize = true };
    readonly DarkRadioButton _rbDownload = new() { AutoSize = true, Text = "Download the newest build (looking it up...)" };
    readonly DarkCheckBox _cbShortcuts = new() { AutoSize = true, Checked = true, Text = "Create shortcuts on the desktop and in the Start menu" };
    readonly Button _btnInstall = new() { Text = "Install", AutoSize = false, Size = new Size(150, 40), Font = new Font("Segoe UI", 11f, FontStyle.Bold) };
    readonly DarkLabel _setupStatus = new() { AutoSize = true, Margin = new Padding(3, 10, 3, 3) };

    public MainForm(Args args)
    {
        _args = args;
        _source = new ReleaseSource(_http);
        _adoptCandidate = RootFinder.AdoptCandidate();
        _adoptVersion = _adoptCandidate is null ? null : PackageLayout.ReadVersion(_adoptCandidate);
        // Layout stays suspended until every size and control is in place: setting AutoScaleMode on a form whose layout is not suspended scales it at once,
        // while it is still empty, and the pixel sizes set afterwards (window, buttons, paddings) then stayed at their 96-dpi values on a 125 % or larger
        // display, with only the fonts growing. Now the whole window is scaled once, by Windows Forms, when the layout resumes at the end.
        SuspendLayout();
        // --ui-scale is the display scale to show (1 = 100 %, 1.5 = 150 %) whatever this PC's own is: the simulation makes up the difference
        double sim = _args["ui-scale"] is { } us && double.TryParse(us, System.Globalization.CultureInfo.InvariantCulture, out double s0) && s0 is > 0.5 and < 4 ? s0 * 96.0 / DeviceDpi : 1.0;
        if (Math.Abs(sim - 1.0) < 0.001) sim = 1.0;
        Theme.SimScale = sim;
        Text = "SM Reimpl Launcher";
        Font = new Font("Segoe UI", 9.5f);
        // sizes are in pixels at 96 dpi and scale with the display (fonts are in points); the simulated scale (--ui-scale, the layout checks) goes the same way
        AutoScaleDimensions = new SizeF((float)(96 / sim), (float)(96 / sim));
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(780, 680);
        MinimumSize = new Size(660, 620);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Base;
        try { Icon = Icon.ExtractAssociatedIcon(LauncherInfo.ExePath ?? ""); } catch (Exception) { }
        if (_args.Has("screenshot"))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-4000, -4000);       // off-screen, never on the owner's desktop
            ShowInTaskbar = false;
        }
        BuildLayout();
        Theme.Apply(this);
        WireEvents();
        if (_args["ui-workarea"] is { } wk && wk.Split('x') is [var ww, var wh] && int.TryParse(ww, out int wwi) && int.TryParse(wh, out int whi)) _simWork = new Rectangle(0, 0, wwi, whi);
        if (sim != 1.0) SimulateFonts(sim);
        ResumeLayout(false);
        PerformLayout();
    }

    Rectangle? _simWork;

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); FitToWorkArea(); }

    /// <summary>Keeps the window inside the screen's work area (above the taskbar) after DPI scaling and centres it there; the notes box takes the lost height, and a
    /// work area too small for the content makes the panels scroll instead of cutting the controls off.</summary>
    internal void FitToWorkArea()
    {
        var wa = _simWork ?? Screen.FromControl(this).WorkingArea;
        int w = Math.Min(Width, wa.Width), h = Math.Min(Height, wa.Height);
        MinimumSize = new Size(Math.Min(MinimumSize.Width, w), Math.Min(MinimumSize.Height, h));
        Size = new Size(w, h);
        if (!_args.Has("screenshot"))
        {
            StartPosition = FormStartPosition.Manual;
            Location = new Point(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2);
        }
        _main.AutoScroll = true;          // the scroll heights follow the rows (KeepRowsApart)
        _setup.AutoScroll = true;
        _lastScreen = Screen.FromControl(this).DeviceName;
    }

    /// <summary>After a move to a display with another scale (Windows Forms has scaled the window by then) or to another monitor: the window is kept inside that
    /// display's work area, shrunk if it is larger (the panels scroll), and moved in if it hangs over the edge. Not centred again: the user put it there.</summary>
    void ClampToWorkArea()
    {
        if (IsDisposed || WindowState != FormWindowState.Normal || _args.Has("screenshot")) return;
        var wa = Screen.FromControl(this).WorkingArea;
        int w = Math.Min(Width, wa.Width), h = Math.Min(Height, wa.Height);
        MinimumSize = new Size(Math.Min(MinimumSize.Width, w), Math.Min(MinimumSize.Height, h));
        var b = new Rectangle(Math.Clamp(Left, wa.Left, wa.Right - w), Math.Clamp(Top, wa.Top, wa.Bottom - h), w, h);
        if (b != Bounds) Bounds = b;
        _lastScreen = Screen.FromControl(this).DeviceName;
    }

    string? _lastScreen;

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (IsHandleCreated) BeginInvoke(ClampToWorkArea);       // once the scaling of the new display is done
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (Screen.FromControl(this).DeviceName != _lastScreen) ClampToWorkArea();      // dragged to another monitor (same scale: no DPI change)
    }

    protected override bool ShowWithoutActivation => _args.Has("screenshot");

    /// <summary>
    /// Lets a label, check box or radio button in a table cell wrap its text to the cell's width: an AutoSize control anchored left and right is measured by
    /// the table at the column's width. (A maximum width set from the host's Resize event, the earlier way, changed the label while a parent was still
    /// laying out, and could leave it 0 px tall: the update line vanished in a small window at 175 %.)
    /// </summary>
    static void Wrap(Control c)
    {
        c.AutoSize = true;
        c.MaximumSize = Size.Empty;
        c.Anchor = c is ButtonBase ? AnchorStyles.Left : AnchorStyles.Left | AnchorStyles.Right;       // a check box stays as wide as its text (its click area); it wraps by its own measure (DarkGlyph.Preferred)
    }

    /// <summary>
    /// A one-column table that fills a scrolling panel can be given less height than its rows need (a small window, wrapped lines at a large text size, a
    /// notice): Windows Forms then lays the rows over each other (the notes box over the PLAY row). After every layout the panel's scroll height is set to
    /// what the rows really need, with the stretching row (<paramref name="flexible"/>) at its minimum, so the table is never shorter than its rows: the
    /// panel scrolls instead.
    /// </summary>
    static void KeepRowsApart(TileTable table, Control? flexible, ScrollableControl panel)
    {
        bool queued = false;
        int changes = 0;            // changes in a row without settling: a scroll bar that comes and goes changes the wrapping, and the height could flip forever
        int Need()
        {
            // what each row asks for at the table's width, not the height it got: a table already too short squeezes its last rows (to 0 at worst)
            int width = table.ClientSize.Width - table.Padding.Horizontal, need = table.Padding.Vertical;
            foreach (Control c in table.Controls)
                if (c.Visible)
                    need += (c == flexible ? c.MinimumSize.Height : Math.Max(c.Height, c.GetPreferredSize(new Size(Math.Max(1, width - c.Margin.Horizontal), 0)).Height)) + c.Margin.Vertical;
            return need;
        }
        // Applied after the table's layout has finished, never inside it: resizing the table from within its own layout (the panel's new scroll height docks it
        // again, the wrapped rows get new widths) left wrapped rows at a height of 0 at large text sizes.
        panel.SizeChanged += (_, _) => changes = 0;          // a new window size starts afresh
        table.Laid += (_, _) =>
        {
            if (queued || !table.IsHandleCreated) return;
            if (panel.AutoScrollMinSize.Height == Need()) { changes = 0; return; }        // settled
            queued = true;
            table.BeginInvoke(() =>
            {
                queued = false;
                if (table.IsDisposed) return;
                int need = Need(), now = panel.AutoScrollMinSize.Height;
                if (now == need) { changes = 0; return; }                    // settled
                if (++changes > 4 && need < now) { changes = 0; return; }  // flipping back and forth: keep the larger height for now; the count starts again,
                                                                              // so the next change (a new state, a resize) can still shrink it
                panel.AutoScroll = true;
                panel.AutoScrollMinSize = new Size(0, need);
            });
        };
    }

    static LinkLabel Link(string text) => new DarkLink { Text = text, AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentHover, Margin = new Padding(0, 2, 18, 2) };

    static void Accentuate(Button b, Color c)
    {
        b.BackColor = c;
        b.ForeColor = Color.White;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.UseVisualStyleBackColor = false;
    }

    void BuildLayout()
    {
        // Nothing here uses transparent controls, fixed pixel positions or fixed wrap widths: every label paints its own background (DarkLabel), every
        // container is a table or flow that sizes to its content, and wrapping labels take the width of the cell they are in.
        var header = new TileTable { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2, Solid = Theme.Header, Padding = new Padding(16, 8, 16, 10) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title = new DarkLabel { Text = "SM REIMPL", ForeColor = Theme.Text, Font = new Font("Segoe UI", 18f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0) };
        var subtitle = new DarkLabel { Text = "Space Marine (2011) multiplayer playtest launcher", ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(3, 0, 0, 0) };
        var version = new DarkLabel { Text = "launcher " + LauncherInfo.VersionText, ForeColor = Theme.Muted, AutoSize = true, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, Margin = new Padding(12, 0, 0, 0) };
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(subtitle, 0, 1);
        header.Controls.Add(version, 1, 1);

        // the main view
        var grid = new TileTable { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16, 12, 16, 4) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var updateRow = new TileTable { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top, Margin = new Padding(0, 8, 0, 6) };
        updateRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        updateRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        updateRow.Controls.Add(_update, 0, 0);
        updateRow.Controls.Add(_btnUpdate, 1, 0);
        Wrap(_update);
        _btnUpdate.Anchor = AnchorStyles.Right;
        _btnUpdate.Margin = new Padding(12, 3, 0, 3);
        Accentuate(_btnUpdate, Accent);
        _btnUpdate.Padding = new Padding(14, 4, 14, 4);
        _btnUpdate.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
        var buttons = new TileFlow { AutoSize = true, Dock = DockStyle.Top, WrapContents = true, Margin = new Padding(0, 10, 0, 0) };
        Accentuate(_btnPlay, PlayGreen);
        buttons.Controls.Add(_btnPlay);
        buttons.Controls.Add(_btnMapmaker);       // next to PLAY, the theme's plain raised button (PLAY alone is green)
        buttons.Controls.Add(_btnPlaytest);       // a saved map with bots, without the Mapmaker open (owner, 2026-11-28)
        // a disabled button gets no mouse messages, so its tooltip (why it is off) is shown from the row it sits in
        Control? tipOver = null;
        buttons.MouseMove += (_, e) =>
        {
            var hit = buttons.GetChildAtPoint(e.Location);
            if (hit == tipOver) return;
            tipOver = hit;
            if (hit is Button { Enabled: false } b && _tips.GetToolTip(b) is { Length: > 0 } tip) _tips.Show(tip, buttons, e.Location.X + 12, e.Location.Y + 18, 8000);
            else _tips.Hide(buttons);
        };
        buttons.MouseLeave += (_, _) => { tipOver = null; _tips.Hide(buttons); };
        for (int i = 0; i < 5; i++) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _notes.MinimumSize = new Size(100, 90);
        _notes.Margin = new Padding(3, 3, 3, 6);
        grid.Controls.Add(_installed, 0, 0);
        grid.Controls.Add(_installedSub, 0, 1);
        grid.Controls.Add(_notice, 0, 2);
        grid.Controls.Add(updateRow, 0, 3);
        grid.Controls.Add(_notesTitle, 0, 4);
        grid.Controls.Add(_notes, 0, 5);
        grid.Controls.Add(buttons, 0, 6);
        grid.Controls.Add(_cbSafeMode, 0, 7);
        Wrap(_installedSub);
        Wrap(_notice);
        Wrap(_cbSafeMode);          // the check box's text wraps inside its row instead of running past the window's edge (narrow window, large text)
        KeepRowsApart(grid, _notes, _main);
        buttons.TabIndex = 0; _cbSafeMode.TabIndex = 1; updateRow.TabIndex = 2; _notes.TabIndex = 3;      // tab order: PLAY first, then safe mode, Update, the notes
        _btnPlay.TabIndex = 0; _btnMapmaker.TabIndex = 1; _btnPlaytest.TabIndex = 2;
        _main.Controls.Add(grid);

        // the set-up panel (first run)
        var s = new TileTable { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(16, 12, 16, 4) };
        s.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var welcome = new DarkLabel { AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), Text = "Welcome! Let's install the playtest build." };
        var explain = new DarkLabel
        {
            AutoSize = true, ForeColor = Muted,
            Text = "The launcher keeps the build up to date and starts it. It needs no administrator rights. Your profile and settings stay in " +
                   "%APPDATA%\\sm-reimpl and are never changed by an update. You need your own Space Marine (2011) installed through Steam.",
        };
        var folderTitle = new DarkLabel { AutoSize = true, Text = "Install folder:", Margin = new Padding(3, 14, 3, 2) };
        var folderRow = new TileTable { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _setupFolder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        folderRow.Controls.Add(_setupFolder, 0, 0);
        folderRow.Controls.Add(_btnBrowse, 1, 0);
        var choiceTitle = new DarkLabel { AutoSize = true, Text = "What to install:", Margin = new Padding(3, 14, 3, 2) };
        Accentuate(_btnInstall, PlayGreen);
        foreach (var c in new Control[] { welcome, explain, folderTitle, folderRow, choiceTitle, _rbAdopt, _rbDownload, _cbShortcuts, _btnInstall, _setupStatus })
        {
            s.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            s.Controls.Add(c);
        }
        _cbShortcuts.Margin = new Padding(3, 12, 3, 8);
        foreach (var c in new Control[] { explain, _setupStatus, _rbAdopt, _rbDownload, _cbShortcuts }) Wrap(c);
        KeepRowsApart(s, null, _setup);
        _setup.Controls.Add(s);

        // progress, links, folder
        _progressPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _progressPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _progressPanel.Controls.Add(_progress, 0, 0);
        _progressPanel.Controls.Add(_btnCancel, 1, 0);
        _progressPanel.Controls.Add(_progressText, 0, 1);
        _progressPanel.SetColumnSpan(_progressText, 2);
        _progress.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _btnCancel.Anchor = AnchorStyles.Right;
        Wrap(_progressText);
        var links = new TileFlow { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(16, 6, 16, 4), WrapContents = true };
        links.Controls.AddRange([_lnkCheck, _lnkRollback, _lnkRelease, _lnkIssues, _lnkFolder, _lnkCaches, _lnkSelfUpdate]);
        _lnkSelfUpdate.Visible = false;
        _folder.Dock = DockStyle.Bottom;

        var content = new TilePanel { Dock = DockStyle.Fill };
        content.Controls.Add(_main);
        content.Controls.Add(_setup);
        Controls.Add(content);
        Controls.Add(_progressPanel);
        Controls.Add(links);
        Controls.Add(_folder);
        Controls.Add(header);
        // docking (last added docks first): the header at the top; from the bottom edge up the folder line, the links, the progress; the content fills the rest
        _progressPanel.Dock = DockStyle.Bottom;
        content.TabIndex = 0; _progressPanel.TabIndex = 1; links.TabIndex = 2; _folder.TabStop = false; header.TabStop = false;
    }

    void WireEvents()
    {
        Shown += async (_, _) =>
        {
            if (_args["ui-state"] is { } state)         // test aid: a fixed state of the window without install folder or network (layout check)
            {
                ApplyDemoState(state);
                if (_args["screenshot"] is { } shot) { await Task.Delay(300); CaptureTo(shot); }
            }
            else await StartAsync();
        };
        FormClosing += OnClosing;
        _btnUpdate.Click += async (_, _) => await UpdateAsync();
        _btnCancel.Click += (_, _) => { _cts?.Cancel(); _btnCancel.Enabled = false; };
        _btnPlay.Click += (_, _) => PlayGame();
        _btnMapmaker.Click += async (_, _) => await OpenMapmakerAsync();
        _btnPlaytest.Click += (_, _) => PlayTestMap();
        _cbSafeMode.CheckedChanged += (_, _) => SaveSafeMode();
        _lnkCheck.LinkClicked += async (_, _) => await CheckFilesAsync();
        _lnkRollback.LinkClicked += (_, _) => Rollback();
        _lnkRelease.LinkClicked += (_, _) => GameStart.OpenUrl(ReleasePage());
        _lnkIssues.LinkClicked += (_, _) => GameStart.OpenUrl(ReleaseSource.IssuesUrl);
        _lnkFolder.LinkClicked += (_, _) => { if (_layout is not null) GameStart.OpenFolder(_updater?.CurrentDir() ?? _layout.Root); };
        _lnkCaches.LinkClicked += async (_, _) => await ClearCachesAsync();
        _lnkSelfUpdate.LinkClicked += (_, _) => OfferLauncherUpdate(ask: false);
        _btnBrowse.Click += (_, _) => Browse();
        _btnInstall.Click += async (_, _) => await FirstInstallAsync();
    }

    // ---- start-up ------------------------------------------------------------------------------------------------------------

    async Task StartAsync()
    {
        if (_args["screenshot"] is { } shot && double.TryParse(_args["screenshot-after"], System.Globalization.CultureInfo.InvariantCulture, out double after))
        {
            var timer = new System.Windows.Forms.Timer { Interval = 100 };
            var due = DateTime.UtcNow.AddSeconds(Math.Max(0, after));
            timer.Tick += (_, _) => { if (DateTime.UtcNow >= due) { timer.Stop(); CaptureTo(shot); } };
            timer.Start();
        }
        string? root = RootFinder.Find(_args);
        if (root is not null && await OpenRootAsync(root) && _updater!.CurrentDir() is not null)
        {
            _firstRun = false;
            ShowMain();
        }
        else
        {
            if (_lock is null && root is not null && _layout is not null) { Close(); return; }      // another launcher holds it
            _firstRun = true;
            ShowSetup(root ?? InstallLayout.DefaultRoot);
        }
        await CheckForUpdatesAsync();
        // A launcher that replaced itself keeps its old copy until the new one got this far (its first update check, done or failed).
        if (_args.Has("self-updated")) SelfUpdate.ConfirmStarted(_args["self-updated"]);
        else SelfUpdate.CleanOld();
        var pending = _updater?.ReadState();
        if (!_firstRun && pending is { IsDownload: true, Phase: >= UpdatePhase.Verifying } && (_newest is null || _newest.Tag == pending.Tag))
            await UpdateAsync();                                       // an interrupted update with nothing left to download: finish it now
        else if (_args.Has("auto-update") && !_firstRun && _btnUpdate.Visible) await UpdateAsync();
        if (_args.Has("auto-update-launcher") && !_firstRun) { OfferLauncherUpdate(ask: false); if (IsDisposed || _handedOver) return; }
        if (_args.Has("launcher-update-failed"))
        {
            _notice.Text = (string.IsNullOrEmpty(_notice.Text) ? "" : _notice.Text + Environment.NewLine) + "The new launcher did not start, so the previous one was kept. Please report it (Report an issue).";
            _notice.Visible = true;
        }
        if (_args["screenshot"] is { } png && !_args.Has("screenshot-after")) CaptureTo(png);
    }

    /// <summary>Takes the install folder: its lock (one launcher per folder), the recovery after an interrupted update, the installed state.</summary>
    async Task<bool> OpenRootAsync(string root)
    {
        if (_layout is not null && string.Equals(_layout.Root, Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && _lock is not null) return true;
        _lock?.Dispose();
        _lock = null;
        _layout = new InstallLayout(root);
        LoadSafeMode();
        _log = new AppLog(_layout);
        var layout = _layout;
        _lock = await Task.Run(() => RootLock.TryAcquire(layout, TimeSpan.FromSeconds(10)));
        if (_lock is null)
        {
            DarkBox.Show(this, $"Another SM Reimpl Launcher is already open for {layout.Root}.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        _log.Write($"launcher {LauncherInfo.VersionText} started from {LauncherInfo.ExePath}");
        _updater = new Updater(layout, new Downloader(_http), _log.Write);
        var updater = _updater;
        var report = await Task.Run(() => updater.Recover());
        _notice.Text = string.Join(Environment.NewLine, report.Notes);
        _notice.Visible = report.Notes.Count > 0;
        _folder.Text = "Install folder: " + layout.Root;
        return true;
    }

    void ShowMain()
    {
        _setup.Visible = false;
        _main.Visible = true;
        RefreshInstalled();
    }

    void ShowSetup(string folder)
    {
        _main.Visible = false;
        _setup.Visible = true;
        _setupFolder.Text = folder;
        _folder.Text = "";
        if (_adoptCandidate is not null && _adoptVersion?.Tag is { } tag)
        {
            _rbAdopt.Text = $"Use the build in this folder: {tag} (copied, no download)";
            _rbAdopt.Visible = true;
            _rbAdopt.Checked = true;
        }
        else { _rbAdopt.Visible = false; _rbDownload.Checked = true; }
        if (_args.Has("no-shortcuts")) { _cbShortcuts.Checked = false; _cbShortcuts.Enabled = false; }
        UpdateLinks();
    }

    // ---- the installed build, the update line ----------------------------------------------------------------------------------

    void RefreshInstalled()
    {
        if (IsDisposed) return;
        if (_updater is null) return;
        var p = _updater.ReadPointer();
        _playable = p.Current is { } t0 && _updater.IsUsable(t0);
        _newerLauncher = _layout is null ? null : SelfUpdate.NewerBundled(_updater.CurrentDir(), _layout.LauncherExe);
        _playtestProblem = MapPlaytest.Unavailable(_playable ? _updater.CurrentDir() : null);
        if (p.Current is { } tag && _updater.IsUsable(tag))
        {
            var meta = p.Versions.GetValueOrDefault(tag);
            _installed.Text = $"Installed: {tag}";
            var bits = new List<string>();
            if (meta?.PublishedAt is { } pub) bits.Add($"published {pub.LocalDateTime:d MMM yyyy}");
            else if (meta?.Built is { } built) bits.Add($"built {built}");
            if (meta is not null) bits.Add($"installed {meta.InstalledAt.LocalDateTime:d MMM yyyy HH:mm}");
            if (p.Previous is not null) bits.Add($"previous: {p.Previous}");
            _installedSub.Text = string.Join(" · ", bits);
        }
        else
        {
            _installed.Text = "Nothing installed yet";
            _installedSub.Text = "";
        }
        _lnkRollback.Text = p.Previous is not null ? $"Roll back to {p.Previous}" : "Roll back to the previous version";
        ShowNotes();
        UpdateLinks();
        UpdateButtons();
    }

    void ShowNotes()
    {
        if (IsDisposed) return;
        if (_updater is null) return;
        var p = _updater.ReadPointer();
        if (_newest is not null && _newest.Tag != p.Current)
        {
            _notesTitle.Text = $"What's new in {_newest.Tag}";
            _notes.Text = Lines(_newest.WhatsNew is { Length: > 0 } w ? w : "(The release page lists no changes for this build.)");
        }
        else
        {
            var meta = p.Current is null ? null : p.Versions.GetValueOrDefault(p.Current);
            _notesTitle.Text = p.Current is null ? "What's new" : $"What's new in {p.Current}";
            _notes.Text = Lines(meta?.WhatsNew is { Length: > 0 } w ? w : (_newest?.Tag == p.Current && _newest?.WhatsNew is { Length: > 0 } n ? n : "(No notes for this build.)"));
        }
    }

    static string Lines(string s) => s.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);

    async Task CheckForUpdatesAsync()
    {
        SetLine("Looking for updates...", Muted);
        _btnUpdate.Visible = false;
        if (_args.Has("offline")) { _newest = null; _checkProblem = "The update check was skipped (--offline)."; }
        else
        {
            try { _newest = await _source.GetNewestAsync(CancellationToken.None); _checkProblem = null; }
            catch (ReleaseCheckException e) { _newest = null; _checkProblem = e.Message; }
            catch (NetPolicyException e) { _newest = null; _checkProblem = e.Message; }
            catch (Exception e) { _newest = null; _checkProblem = "The update check failed: " + e.Message; }
        }
        _log?.Write(_newest is not null ? $"check: newest {_newest.Tag}" : $"check: {_checkProblem ?? "nothing published"}");
        if (_source.LastSkipped.Count > 0 && !_args.Has("offline"))
        {
            foreach (var s in _source.LastSkipped) _log?.Write("check: not offered: " + s);
            string note = "A newer release could not be offered: " + _source.LastSkipped[0] + ".";
            _notice.Text = string.IsNullOrEmpty(_notice.Text) ? note : _notice.Text + Environment.NewLine + note;
            _notice.Visible = true;
        }
        ShowUpdateLine();
        if (_firstRun) UpdateSetupChoices();
        else ShowNotes();
    }

    void ShowUpdateLine()
    {
        if (IsDisposed) return;
        if (_firstRun || _updater is null) return;
        var p = _updater.ReadPointer();
        var pending = _updater.ReadState();
        _btnUpdate.Visible = false;
        if (_checkProblem is not null)
        {
            string text = (p.Current is not null ? "Offline: the installed build can be played. " : "") + _checkProblem;
            if (pending is { IsDownload: true }) { text += " An unfinished update is kept and continues when GitHub is reachable."; }
            SetLine(text, Warn);
            return;
        }
        if (_newest is null) { SetLine("No playtest build is published right now. The installed build can be played.", Muted); return; }
        if (p.Current == _newest.Tag) { SetLine($"You have the newest build (published {_newest.PublishedAt.LocalDateTime:d MMM yyyy}).", Good); return; }
        bool resume = pending is { IsDownload: true } && pending.Tag == _newest.Tag;
        string size = _updater.IsUsable(_newest.Tag) ? "installed already, no download"
            : resume && pending!.AssetName is { } a && File.Exists(_updater.Layout.PartFile(a))
            ? (_newest.Asset is { } z && pending.Source == "download" ? $"{Format.Mb(new FileInfo(_updater.Layout.PartFile(a)).Length)} of {Format.Mb(z.Size)} downloaded" : "partly downloaded")
            : Format.Offer(_newest);
        bool older = UpdateOffer.Classify(p.Current, p.Current is null ? null : p.Versions.GetValueOrDefault(p.Current), _newest) == OfferKind.Older;
        SetLine(older
            ? $"The current playtest build is {_newest.Tag}, published {_newest.PublishedAt.LocalDateTime:d MMM yyyy} ({size}); yours is newer. Everyone in a match needs the same build."
            : $"A new build is available: {_newest.Tag}, published {_newest.PublishedAt.LocalDateTime:d MMM yyyy} ({size}).", Theme.Accent);
        _btnUpdate.Text = resume ? "Resume update" : older ? "Switch to it" : "Update";
        _btnUpdate.Visible = !_busy;
    }

    void SetLine(string text, Color color)
    {
        if (IsDisposed) return;
        _update.Text = text;
        _update.ForeColor = color;
        _setupStatus.Text = _firstRun ? text : _setupStatus.Text;
        _setupStatus.ForeColor = color;
    }

    void UpdateSetupChoices()
    {
        if (_newest is not null) _rbDownload.Text = $"Download the newest build: {_newest.Tag} ({Format.Offer(_newest)})";
        else _rbDownload.Text = "Download the newest build (GitHub cannot be reached right now)";
        _rbDownload.Enabled = _newest is not null;
        if (_newest is null && !_rbAdopt.Visible) _rbDownload.Checked = true;
        if (_checkProblem is not null) SetLine(_checkProblem, Warn);
        else SetLine("", Muted);
    }

    void UpdateButtons()
    {
        bool playable = _playable;                     // cached by RefreshInstalled: this runs on every progress report
        bool locked = _busy && _busyPhase is not null and not UpdatePhase.Downloading;
        foreach (var b in new[] { _btnPlay, _btnMapmaker }) b.Enabled = playable && !locked;
        // PLAY TEST MAP: as MAPMAKER, and only when the active build has the play test script, the server and the game (cached by RefreshInstalled)
        _btnPlaytest.Enabled = playable && !locked && _playtestProblem is null;
        string tip = !playable ? "Install a build first." : locked ? "Wait until the update has finished." : _playtestProblem ?? "Play a saved map with bots on this PC, without the Mapmaker open.";
        if (_tips.GetToolTip(_btnPlaytest) != tip) _tips.SetToolTip(_btnPlaytest, tip);
        _btnInstall.Enabled = !_busy;
        _btnBrowse.Enabled = !_busy;
    }

    void UpdateLinks()
    {
        bool have = _updater?.CurrentDir() is not null;
        var p = _updater?.ReadPointer();
        _lnkCheck.Enabled = have && !_busy;
        _lnkRollback.Enabled = !_busy && p?.Previous is not null && _updater!.IsUsable(p.Previous);
        _lnkCaches.Enabled = !_busy;
        _lnkFolder.Enabled = _layout is not null && Directory.Exists(_layout.Root);
        _lnkSelfUpdate.Visible = !_busy && _layout is not null && _newerLauncher is not null;       // found by RefreshInstalled (it hashes the file)
    }

    string ReleasePage()
    {
        var p = _updater?.ReadPointer();
        if (_newest is not null && (p?.Current is null || _newest.Tag != p.Current)) return _newest.HtmlUrl;
        if (p?.Current is { } t && p.Versions.GetValueOrDefault(t)?.HtmlUrl is { Length: > 0 } url) return url;
        return _newest?.HtmlUrl ?? ReleaseSource.ReleasesUrl;
    }

    // ---- update ----------------------------------------------------------------------------------------------------------------

    async Task UpdateAsync()
    {
        if (_updater is null || _busy) return;
        var pending = _updater.ReadState();
        if (_newest is null && pending is null) return;
        BeginBusy(UpdatePhase.Downloading);
        _cts = new CancellationTokenSource();
        var progress = new Progress<UpdateStatus>(OnProgress);
        string? done = null;
        try
        {
            done = _newest is not null                                  // the newest release (a different pending update is dropped)
                ? await _updater.InstallAsync(_newest, progress, _cts.Token)
                : await _updater.ResumeAsync(progress, _cts.Token);     // offline: finish what update.json records
            EndBusy();
            if (done is not null)
            {
                RefreshInstalled();
                SetLine($"Updated to {done}. Press PLAY.", Good);
                OfferLauncherUpdate(ask: true);
            }
        }
        catch (OperationCanceledException)
        {
            EndBusy();
            SetLine(_closingAfterCancel ? "" : "The update is paused. Press Resume update to continue; what was downloaded is kept.", Warn);
            _btnUpdate.Text = "Resume update";
            _btnUpdate.Visible = _newest is not null;
        }
        catch (Exception e) when (e is not OutOfMemoryException)       // whatever it was, the window must leave the busy state
        {
            EndBusy();
            _log?.Write($"update failed: {e.GetType().Name}: {e.Message}");
            SetLine(e.Message, e is VerificationException ? Bad : Warn);
            _btnUpdate.Text = "Try again";
            _btnUpdate.Visible = _newest is not null;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (_closingAfterCancel) BeginInvoke(Close);
        }
    }

    void OnProgress(UpdateStatus s)
    {
        if (IsDisposed) return;
        _busyPhase = s.Phase;
        UpdateButtons();
        string step = s.Phase switch
        {
            UpdatePhase.Downloading => "Downloading",
            UpdatePhase.Verifying => "Checking",
            UpdatePhase.Extracting => "Unpacking",
            UpdatePhase.Switching => "Switching",
            _ => "",
        };
        _btnCancel.Visible = s.Phase is UpdatePhase.Downloading or UpdatePhase.Verifying or UpdatePhase.Extracting;
        if (s.Download is { } d)
        {
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Value = (int)(d.Fraction * 1000);
            _progressText.Text = $"{step}: {Format.Download(d)}";
            _progressText.ForeColor = d.Note is null ? Theme.Text : Warn;
            return;
        }
        if (s.Fraction is { } f)
        {
            _progress.Style = ProgressBarStyle.Continuous;
            _progress.Value = (int)(Math.Clamp(f, 0, 1) * 1000);
            _progressText.Text = $"{(s.Message.StartsWith(step, StringComparison.Ordinal) ? s.Message : step + ": " + s.Message)} · {f:P0}";
        }
        else
        {
            _progress.Style = ProgressBarStyle.Marquee;
            _progressText.Text = s.Message;
        }
        _progressText.ForeColor = Theme.Text;
    }

    void BeginBusy(UpdatePhase phase)
    {
        _busy = true;
        _busyPhase = phase;
        _progressPanel.Visible = true;
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;
        _progressText.Text = "Starting...";
        _btnCancel.Enabled = true;
        _btnCancel.Visible = true;
        _btnUpdate.Visible = false;
        UpdateButtons();
        UpdateLinks();
    }

    void EndBusy()
    {
        if (IsDisposed) return;
        _busy = false;
        _busyPhase = null;
        _progressPanel.Visible = false;
        UpdateButtons();
        UpdateLinks();
    }

    // ---- first run ---------------------------------------------------------------------------------------------------------

    void Browse()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose the folder for the playtest build (a new, empty folder is best)", UseDescriptionForTitle = true, ShowNewFolderButton = true };
        if (Directory.Exists(_setupFolder.Text)) dialog.InitialDirectory = _setupFolder.Text;
        if (dialog.ShowDialog(this) == DialogResult.OK) _setupFolder.Text = dialog.SelectedPath;
    }

    async Task FirstInstallAsync()
    {
        string root;
        try { root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_setupFolder.Text.Trim())); }
        catch (Exception) { SetLine("That is not a folder path.", Bad); return; }
        if (_adoptCandidate is not null && (Updater.IsInsideFolder(root, _adoptCandidate) || Updater.IsInsideFolder(_adoptCandidate, root)))
        { SetLine("Choose an install folder outside the unpacked zip folder (the default is fine).", Bad); return; }
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any() && !InstallLayout.LooksLikeRoot(root))
        { SetLine("That folder is not empty. Choose an empty or new folder (the default is fine).", Bad); return; }
        try { Directory.CreateDirectory(root); }
        catch (Exception e) { SetLine($"The folder cannot be created: {e.Message}", Bad); return; }
        if (!await OpenRootAsync(root)) return;
        bool adopt = _rbAdopt.Visible && _rbAdopt.Checked && _adoptCandidate is not null;
        if (!adopt && _newest is null) { SetLine("GitHub cannot be reached, so nothing can be downloaded right now. Try again later.", Warn); return; }
        BeginBusy(adopt ? UpdatePhase.Extracting : UpdatePhase.Downloading);
        _cts = new CancellationTokenSource();
        var progress = new Progress<UpdateStatus>(OnProgress);
        try
        {
            string tag = adopt ? await _updater!.AdoptAsync(_adoptCandidate!, progress, _cts.Token) : await _updater!.InstallAsync(_newest!, progress, _cts.Token);
            EndBusy();
            FinishFirstRun(tag);
        }
        catch (OperationCanceledException) { EndBusy(); SetLine("Cancelled. Press Install to continue; what was downloaded is kept.", Warn); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            EndBusy();
            _log?.Write("first install failed: " + e.Message);
            SetLine(e.Message, e is VerificationException ? Bad : Warn);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            if (_closingAfterCancel) BeginInvoke(Close);
        }
    }

    /// <summary>The launcher moves in: a copy in the install folder (the build's own when it is newer), the remembered folder, shortcuts if wanted.</summary>
    void FinishFirstRun(string tag)
    {
        var layout = _layout!;
        string home = layout.LauncherExe;
        string message = $"Installed {tag}. Press PLAY.";
        try
        {
            if (!string.Equals(Path.GetFullPath(LauncherInfo.ExePath ?? ""), home, StringComparison.OrdinalIgnoreCase))
            {
                // The build's own launcher when it is verified and newer than this one, else this one; never over a newer launcher already there.
                string source = LauncherVersions.NewerBundled(_updater!.CurrentDir(), LauncherInfo.Version) ?? LauncherInfo.ExePath!;
                if (SelfUpdate.Install(source, home) == SelfUpdate.Outcome.NotNewer) _log?.Write($"first run: kept the launcher in {home} (as new or newer)");
                if (!_args.Has("root")) RootFinder.Remember(layout.Root);
                if (_cbShortcuts.Checked && _cbShortcuts.Enabled) { Shortcuts.Create(home); message += " From now on start \"SM Reimpl Launcher\" from the desktop or the Start menu."; }
                else message += $" From now on start the launcher in {layout.Root}.";
            }
        }
        catch (Exception e) { _log?.Write("first run: " + e.Message); message += $" (The launcher could not be copied to {home}: {e.Message})"; }
        _firstRun = false;
        ShowMain();
        _folder.Text = "Install folder: " + layout.Root;
        ShowUpdateLine();
        SetLine(message, Good);
    }

    // ---- launcher self-update ------------------------------------------------------------------------------------------------

    void OfferLauncherUpdate(bool ask)
    {
        if (_layout is null || _updater is null) return;
        // Compared with the launcher in the install folder (not only this one), and only a copy that matches the build's file list.
        string? newer = SelfUpdate.NewerBundled(_updater.CurrentDir(), _layout.LauncherExe);
        _newerLauncher = newer;
        UpdateLinks();
        if (newer is null) { RelaunchInstalledIfNewer(); return; }          // nothing to install: but this copy may still be older than the installed launcher
        if (ask && _args.Has("screenshot")) return;     // no modal question in a screenshot run
        var v = SelfUpdate.FileVersionOf(newer);
        if (ask && DarkBox.Show(this, $"This build comes with a newer launcher ({v?.ToString(3)}). Update the launcher now? It restarts by itself.", Text,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            var outcome = SelfUpdate.Install(newer, _layout.LauncherExe);
            _log?.Write($"launcher: {outcome} {v} for {_layout.LauncherExe}");
            if (outcome == SelfUpdate.Outcome.NeedsHelper)
            {
                // This launcher is the one to replace. The verified new one does it as a helper once this process has exited: it keeps this one as
                // .old until the new window has finished its first update check, and puts it back (and starts it) if the new one fails.
                var forward = new List<string>();                          // test aids reach the new launcher too (off-screen, no network)
                if (_args.Has("offline")) forward.Add("--offline");
                if (_args.Has("no-shortcuts")) forward.Add("--no-shortcuts");
                if (_args["screenshot"] is { } png) { forward.Add("--screenshot"); forward.Add(Path.ChangeExtension(png, ".after-update.png")); }
                SelfUpdate.StartHelper(newer, _layout.LauncherExe, _layout.Root, window: true, forwardRoot: _args.Has("root"), forward);
                _log?.Write("launcher: handed over to the new launcher; closing");
                _lock?.Dispose();
                _lock = null;
                _handedOver = true;
                Close();
                return;
            }
            if (outcome == SelfUpdate.Outcome.Installed) SetLine($"The launcher in {_layout.Root} was updated to {v?.ToString(3)}.", Good);
            if (RelaunchInstalledIfNewer()) return;
        }
        catch (Exception e)
        {
            _log?.Write($"launcher: the update failed: {e.GetType().Name}: {e.Message}");
            SetLine("The launcher could not be updated: " + e.Message, Warn);
        }
        _newerLauncher = SelfUpdate.NewerBundled(_updater.CurrentDir(), _layout.LauncherExe);
        UpdateLinks();
    }

    /// <summary>
    /// This process is an older copy outside the install folder (an unpacked zip) and the install folder now holds a newer launcher: start that one
    /// with this run's arguments and close, instead of carrying on with the old window.
    /// </summary>
    bool RelaunchInstalledIfNewer()
    {
        if (_layout is null || _args.Has("handed-off") || LauncherHandoff.IsTestOrHelperRun(_args.Values.Keys.Where(k => k != "handed-off" && k != "root"))) return false;
        string installed = _layout.LauncherExe;
        string? target = LauncherHandoff.Decide(LauncherInfo.ExePath, LauncherInfo.Version, false, installed, LauncherVersions.Of(installed), null, null);
        if (target is null) return false;
        var forward = Environment.GetCommandLineArgs().Skip(1).ToList();
        if (!_args.Has("root")) { forward.Add("--root"); forward.Add(_layout.Root); }
        // The lock is let go for the new launcher and taken back when the start fails or throws: this window never carries on without it.
        var outcome = LockedHandOver.Run(ref _lock, _layout, () => SelfUpdate.StartInstalled(target, forward), TimeSpan.FromSeconds(3), _log is null ? null : _log.Write);
        if (outcome == HandOverOutcome.StayedLocked) return false;
        _handedOver = true;
        if (outcome == HandOverOutcome.LockLost)
        {
            _log?.Write("launcher: hand-over failed and the install folder is now held by another launcher; closing");
            if (!_args.Has("screenshot")) DarkBox.Show(this, $"Another SM Reimpl Launcher is already open for {_layout.Root}.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else _log?.Write("launcher: this copy is older than the installed launcher; started " + target + " and closing");
        Close();
        return true;
    }

    // ---- play ----------------------------------------------------------------------------------------------------------------

    void Start(Action<string> how, string message)
    {
        string? dir = _updater?.CurrentDir();
        if (dir is null) return;
        try { how(dir); SetLine(message, Muted); }
        catch (Exception e) { SetLine(e.Message, Bad); }
    }

    bool _loadingSafeMode;

    /// <summary>Shows the saved choice of the "Old GPU / safe mode" box (without saving it again).</summary>
    void LoadSafeMode()
    {
        if (_layout is null) return;
        _loadingSafeMode = true;
        try { _cbSafeMode.Checked = Store.ReadSettings(_layout).SafeMode; } finally { _loadingSafeMode = false; }
    }

    void SaveSafeMode()
    {
        if (_loadingSafeMode || _layout is null) return;
        try { var s = Store.ReadSettings(_layout); s.SafeMode = _cbSafeMode.Checked; Store.WriteSettings(_layout, s); }
        catch (Exception e) { _log?.Write("safe mode: could not save the setting: " + e.Message); }
    }

    /// <summary>PLAY: starts the game (in safe mode when the box is ticked) and, for a game that fails at once, turns safe mode on and tries once more (SafeModePolicy).</summary>
    void PlayGame()
    {
        string? dir = _updater?.CurrentDir();
        if (dir is null) return;
        bool safe = _cbSafeMode.Checked;
        try
        {
            var launched = DateTime.UtcNow;
            GameStart.Play(dir, safe);
            SetLine(safe ? "Starting the game in Old GPU / safe mode..." : "Starting the game...", Muted);
            _ = WatchPlayAsync(dir, safe, retried: false, launched);
        }
        catch (Exception e) { SetLine(e.Message, Bad); }
    }

    async Task WatchPlayAsync(string dir, bool safe, bool retried, DateTime launched)
    {
        try
        {
            var result = await GameStart.WatchEarlyExitAsync(dir, launched, CancellationToken.None);
            if (result is not { } r || IsDisposed) return;
            _log?.Write($"game exited with code {r.ExitCode} after {r.RanFor.TotalSeconds:0.0} s (safe mode {(safe ? "on" : "off")})");
            if (r.ExitCode == 0) return;
            if (SafeModePolicy.ShouldRetryInSafeMode(safe, retried, r.ExitCode, r.RanFor))
            {
                _cbSafeMode.Checked = true;      // saved by CheckedChanged
                SetLine(SafeModePolicy.AutoOnMessage, Warn);
                var again = DateTime.UtcNow;
                GameStart.Play(dir, safeMode: true);
                _ = WatchPlayAsync(dir, true, retried: true, again);
            }
            else if (safe || retried) SetLine(SafeModePolicy.StillFailsMessage, Bad);
        }
        catch (Exception e) { _log?.Write("watching the game: " + e.Message); }
    }

    /// <summary>
    /// MAPMAKER: opens the Godot editor on the Mapmaker project that came with the build (docs/releasing.md "The Mapmaker"). The first press downloads the
    /// editor (and a .NET runtime if the PC has none) after asking, with progress and Cancel; every press copies the build's project into the install
    /// folder, does the first-time import with no window (a progress note, not a frozen window), then opens the editor in a visible window.
    /// </summary>
    async Task OpenMapmakerAsync()
    {
        string? dir = _updater?.CurrentDir();
        if (dir is null || _layout is null || _busy) return;
        var setup = new MapmakerSetup(_layout) { Log = s => _log?.Write(s) };
        var plan = setup.Plan(dir);
        _log?.Write($"mapmaker: button pressed for {Path.GetFileName(dir)}: shipped ok {plan.ShippedOk}, need editor {plan.NeedGodot}, need runtime {plan.NeedDotNet}, need sync {plan.NeedSync}, need import {plan.NeedImport}");
        if (!plan.ShippedOk) { _log?.Write("mapmaker: " + plan.ShippedProblem); SetLine(plan.ShippedProblem!, Bad); return; }
        if (plan.NeedsDownload)
        {
            string what = plan.NeedGodot && plan.NeedDotNet ? "the free Godot editor and the .NET runtime it needs" : plan.NeedGodot ? "the free Godot editor" : "the .NET runtime the Godot editor needs";
            string ask = $"The Mapmaker opens in {what}, which is not on this PC yet.\n\nDownload it now ({Format.Mb(plan.DownloadBytes)}, once)? It comes from the official godotengine release on GitHub" +
                         (plan.NeedDotNet ? " and from Microsoft's download site" : "") + ", is checked against its published SHA-512 and is kept in the install folder (no administrator rights).";
            if (DarkBox.Show(this, ask, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        }
        bool safe = _cbSafeMode.Checked;
        BeginBusy(UpdatePhase.Downloading);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var progress = new Progress<UpdateStatus>(OnProgress);
        try
        {
            if (plan.NeedsDownload)
            {
                using var http = new SafeHttp(NetPolicy.Tools);
                await setup.EnsureToolsAsync(plan, http, progress, ct);
            }
            ((IProgress<UpdateStatus>)progress).Report(new UpdateStatus(UpdatePhase.Downloading, "Preparing the Mapmaker project...", null));
            int copied = await Task.Run(() => setup.SyncProject(dir), ct);
            _log?.Write($"mapmaker: project of {Path.GetFileName(dir)} synced ({copied} files copied)");
            if (setup.Plan(dir).NeedImport)
            {
                ((IProgress<UpdateStatus>)progress).Report(new UpdateStatus(UpdatePhase.Downloading, "Preparing the Mapmaker for its first start (about a minute, once)...", null));
                int code = await MapmakerStart.RunHiddenAsync(setup.EditorCommand(headlessImport: true), TimeSpan.FromMinutes(3), ct);
                _log?.Write($"mapmaker: first-time import finished with code {code}");
                if (code == 0) setup.MarkImported();       // only a finished import counts: the next press tries again, twice at most
                else setup.NoteImportFailed(code == -1 ? "it ran over 3 minutes and was stopped" : $"exit code {code}");
            }
            EndBusy();
            var launch = setup.EditorCommand(safe, versionDir: dir);
            _log?.Write("mapmaker: starting the editor: " + launch.Describe());
            var launched = DateTime.UtcNow;
            var editor = MapmakerStart.StartEditor(launch);
            SetLine("Opening the Mapmaker (the editor window takes a few seconds)...", Muted);
            _ = WatchMapmakerAsync(editor, launched);
        }
        catch (OperationCanceledException)
        {
            EndBusy();
            SetLine("The Mapmaker was not opened. Press MAPMAKER to continue; what was downloaded is kept.", Warn);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            EndBusy();
            _log?.Write($"mapmaker failed: {e.GetType().Name}: {e.Message}");
            SetLine("The Mapmaker could not be opened: " + e.Message, e is VerificationException ? Bad : Warn);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
        }
    }

    async Task WatchMapmakerAsync(System.Diagnostics.Process editor, DateTime launched)
    {
        try
        {
            using (editor)
            {
                using var window = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                try { await editor.WaitForExitAsync(window.Token); }
                catch (OperationCanceledException) { if (!IsDisposed) SetLine("The Mapmaker is open.", Good); return; }
                if (editor.ExitCode != 0 && !IsDisposed)
                {
                    _log?.Write($"mapmaker: the editor ended with code {editor.ExitCode} after {(DateTime.UtcNow - launched).TotalSeconds:0.0} s");
                    SetLine("The Mapmaker editor closed right away. Tick Old GPU / safe mode and press MAPMAKER again, or use Report an issue.", Bad);
                }
            }
        }
        catch (Exception e) { _log?.Write("watching the Mapmaker: " + e.Message); }
    }

    /// <summary>
    /// PLAY TEST MAP (owner, 2026-11-28: play test a saved map without the Mapmaker open; the editor beside the game, its server and its bots ran PCs out of memory):
    /// asks for a saved map, the mode, the bots a side and the side (remembered), then runs the active build's <c>mapmaker\playtest.ps1</c> in a hidden PowerShell
    /// (<see cref="MapPlaytest.StartCommand"/>). The status line follows the script's status.txt; a run that is still going (this launcher's, or the Mapmaker's
    /// own Play test) is never doubled: the button offers to stop it instead (the script's -Stop, which ends only what that run recorded).
    /// </summary>
    void PlayTestMap()
    {
        string? dir = _updater?.CurrentDir();
        if (dir is null || _layout is null) return;
        // a download leaves the active build alone (PLAY works meanwhile too); checking, unpacking or switching it does not (the button is off then)
        if (_busy && _busyPhase is not UpdatePhase.Downloading) { SetLine("Wait until the update has finished, then press PLAY TEST MAP again.", Warn); return; }
        if (MapPlaytest.Unavailable(dir) is { } why) { SetLine(why, Bad); return; }
        string state, mapsDir;
        try { state = MapPlaytest.StateDir(); mapsDir = MapPlaytest.MapsDir(); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            SetLine($"The play test cannot start: {CacheRepair.DataDirEnvVar} (or {MapPlaytest.StateDirVariable}) is not a usable folder path: {e.Message}", Bad);
            return;
        }
        bool mine = OwnPlaytestAlive();
        if (mine || MapPlaytest.RecordedRunAlive(state))
        {
            _log?.Write($"play test map: a play test is already running (started here: {mine}); offering Stop");
            if (DarkBox.Show(this, "A play test is already running (its game, server or bots are still open). Only one runs at a time.\n\n" +
                    "Stop it now? This ends only the server, the bots and the game of that play test. (Closing its game window ends it too.)", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _ = StopPlaytestAsync(dir, state);
            return;
        }
        var settings = Store.ReadSettings(_layout);
        MapPlaytestChoice choice;
        using (var dialog = new PlaytestDialog(MapPlaytest.FromSettings(settings), mapsDir))
        {
            if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Choice is not { } c) return;
            choice = c;
        }
        try { settings = Store.ReadSettings(_layout); MapPlaytest.Remember(settings, choice); Store.WriteSettings(_layout, settings); }
        catch (Exception e) { _log?.Write("play test map: could not save the choices: " + e.Message); }
        // batch 8 (lead 50 follow-up): the Mapmaker's low-memory check before the play test (MapPlaytest.MemoryWarning); it starts only on "Play test anyway"
        var (freePhysical, freeCommit) = FreeMemory();
        if (MapPlaytest.MemoryWarning(freePhysical, freeCommit, choice.Bots) is { } low)
        {
            _log?.Write($"play test map: low memory ({freePhysical / (1024 * 1024)} MB available, {freeCommit / (1024 * 1024)} MB to commit; {choice.Bots} bot(s) a side): asking");
            if (DarkBox.Show(this, low + "\n\nPlay test anyway?", "Low memory for a play test", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                SetLine("Play test not started: not enough free memory. Close other programs or choose fewer bots a side, then press PLAY TEST MAP again.", Warn);
                return;
            }
        }
        StartPlaytest(dir, choice, state, _cbSafeMode.Checked);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>The RAM available and the memory still committable (the Mapmaker's own reading, MapmakerPlugin.FreeMemory); (-1, -1) when Windows does not say.</summary>
    static (long Physical, long Commit) FreeMemory()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref s) ? ((long)s.AvailPhys, (long)s.AvailPageFile) : (-1, -1);
    }

    bool OwnPlaytestAlive()
    {
        try { return _playtest is { HasExited: false }; } catch (InvalidOperationException) { return false; }
    }

    void StartPlaytest(string dir, MapPlaytestChoice choice, string state, bool safeMode)
    {
        // the run's tag in run.json: after the script ended, processes still recorded under it are this run's leftovers (another button's run has its own)
        string tag = $"launcher-{Environment.ProcessId}-{DateTime.UtcNow.Ticks}";
        var launch = MapPlaytest.StartCommand(dir, choice, safeMode, tag);
        var watch = new MapPlaytestWatch(DateTime.UtcNow);
        MapPlaytest.WriteStarting(state);
        _log?.Write("play test map: starting " + MapPlaytest.CommandLine(launch));
        System.Diagnostics.Process proc;
        try { proc = MapmakerStart.StartHidden(launch); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _log?.Write("play test map: PowerShell did not start: " + e.Message);
            SetLine("The play test could not be started (PowerShell did not start): " + e.Message, Bad);
            return;
        }
        _playtest?.Dispose();
        _playtest = proc;
        _playtestWatch = watch;
        SetLine($"Play test of {Path.GetFileName(choice.MapFile)}: starting...", Muted);
        _playtestPoll?.Dispose();
        _playtestPoll = new System.Windows.Forms.Timer { Interval = 1000 };
        _playtestPoll.Tick += (_, _) => PollPlaytest(proc, dir, state, watch, tag);
        _playtestPoll.Start();
    }

    /// <summary>Once a second while the script runs: its status line on the launcher's when it changes (<see cref="MapPlaytestWatch"/>); when it has ended, how it ended.</summary>
    void PollPlaytest(System.Diagnostics.Process proc, string dir, string state, MapPlaytestWatch watch, string tag)
    {
        if (IsDisposed || proc != _playtest || watch.Finished) return;
        bool exited;
        try { exited = proc.HasExited; } catch (InvalidOperationException) { exited = true; }
        int code = -1;
        if (exited) { try { code = proc.ExitCode; } catch (InvalidOperationException) { } }
        var (line, bad) = watch.Tick(MapPlaytest.ReadStatus(state), exited, code);
        if (line is not null) SetLine(line, bad ? Bad : Muted);
        if (!watch.Finished) return;
        _playtestPoll?.Stop();
        _log?.Write($"play test map: the script ended with code {code}: {line}");
        // The script stops what it started on its way out; if its PowerShell died first, what it recorded under this run's tag is still running: -Stop -RunTag
        // (by recorded id and start time only; the script itself skips a run recorded under another tag). The line just shown stays, with a note appended.
        if (!watch.StopAsked && MapPlaytest.RecordedTag(state) == tag && MapPlaytest.RecordedRunAlive(state))
        {
            _log?.Write("play test map: the script ended but processes of its run are still running; stopping them");
            _ = CleanLeftoversAsync(dir, state, tag, line ?? "", bad);
        }
    }

    /// <summary>Runs the script's <c>-Stop</c> (with <paramref name="runTag"/>: only that run) and waits for it. Null when it finished, else what went wrong.</summary>
    async Task<string?> RunStopAsync(string dir, string? runTag)
    {
        try
        {
            using var stop = MapmakerStart.StartHidden(MapPlaytest.StopCommand(dir, runTag));
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await stop.WaitForExitAsync(limit.Token); return stop.ExitCode == 0 ? null : $"-Stop ended with code {stop.ExitCode}"; }
            catch (OperationCanceledException) { return "-Stop did not finish within 30 s"; }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { return e.Message; }
    }

    /// <summary>Leftovers of this launcher's own finished run: stopped by its tag; the run's own outcome line stays and gets a note.</summary>
    async Task CleanLeftoversAsync(string dir, string state, string tag, string line, bool bad)
    {
        string? problem = await RunStopAsync(dir, tag);
        if (IsDisposed) return;
        bool still = MapPlaytest.RecordedTag(state) == tag && MapPlaytest.RecordedRunAlive(state);
        _log?.Write($"play test map: leftovers of {tag}: {problem ?? "-Stop ok"}; still running: {still}");
        SetLine(line + (still ? " (its leftover server or bots are still running: close them, or press PLAY TEST MAP to stop them)" : " (leftover server and bots were stopped)"), bad || still ? Bad : Muted);
    }

    /// <summary>
    /// Stop: the script's <c>-Stop</c> (a stop marker that a run still starting checks between its steps, then the recorded processes by id and start time),
    /// awaited. This launcher's own PowerShell that has not ended a few seconds later is ended by its handle, with what it started (never by name).
    /// </summary>
    async Task StopPlaytestAsync(string dir, string state)
    {
        bool mine = OwnPlaytestAlive();
        var proc = _playtest;
        if (mine && _playtestWatch is { } w) w.StopAsked = true;
        SetLine("Stopping the play test (its server, bots and game)...", Muted);
        string? problem = await RunStopAsync(dir, null);
        if (mine && proc is not null)
        {
            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await proc.WaitForExitAsync(grace.Token); }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                    _log?.Write("play test map: ended its own PowerShell (by handle) after Stop");
                    using var after = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    try { await proc.WaitForExitAsync(after.Token); } catch (OperationCanceledException) { }
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or AggregateException) { _log?.Write("play test map: " + e.Message); }
            }
        }
        if (IsDisposed) return;
        bool still = OwnPlaytestAlive() || MapPlaytest.RecordedRunAlive(state);
        _log?.Write($"play test map: Stop finished ({problem ?? "ok"}; still running: {still})");
        // this launcher's own run is judged on what is still running alone (a -Stop that hiccuped but whose run the kill ended is a stop); its poll then shows "Play test stopped"
        bool failed = mine ? still : problem is not null || still;
        if (failed)
            SetLine("The play test could not be stopped" + (problem is null ? "" : $" ({problem})") + ". Close its game window, or press PLAY TEST MAP again to retry.", Bad);
        else if (!mine) SetLine(MapPlaytest.StoppedText, Muted);
    }

    // ---- check files, rollback, caches ----------------------------------------------------------------------------------------

    async Task CheckFilesAsync()
    {
        if (_updater is null || _busy) return;
        var p = _updater.ReadPointer();
        if (p.Current is not { } tag) return;
        BeginBusy(UpdatePhase.Verifying);
        _btnCancel.Visible = false;
        var progress = new Progress<(int Done, int Total)>(x => OnProgress(new UpdateStatus(UpdatePhase.Verifying, $"Checking the files of {tag} ({x.Done} of {x.Total})", (double)x.Done / Math.Max(1, x.Total))));
        var updater = _updater;
        ManifestReport report;
        MapmakerReport? mm = null;
        var mapSetup = new MapmakerSetup(_layout!) { Log = s => _log?.Write(s) };
        string? versionDir = updater.CurrentDir();
        try
        {
            report = await Task.Run(() => updater.CheckFiles(tag, progress));
            // The Mapmaker's data (project copy, editor assemblies, tools) is checked too, when the Mapmaker has been used on this PC.
            if (versionDir is not null) mm = await Task.Run(() => mapSetup.Verify(versionDir));
        }
        finally { EndBusy(); }
        _log?.Write($"check files {tag}: {report.Describe()}; mapmaker: {mm?.Describe() ?? "not checked"}");
        if (report.Ok)
        {
            string note = mm is { InUse: true, Ok: true } ? $"\nThe Mapmaker's {mm.Checked} files and tools are intact too." : "";
            if (mm is { InUse: true, Ok: false }) { await RepairMapmakerAsync(mapSetup, mm, versionDir!, tag, $"All {report.Checked} files of {tag} are intact, but the Mapmaker has problems: "); return; }
            DarkBox.Show(this, $"All {report.Checked} files of {tag} are intact.{note}", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return;
        }
        string problem = $"{tag} is damaged: {report.Describe()}." + (mm is { InUse: true, Ok: false } ? $"\nThe Mapmaker also has problems ({mm.Describe()}); use Check files again after this is repaired." : "");
        if (_newest?.Tag == tag)
        {
            if (DarkBox.Show(this, problem + "\n\nDownload this build again? Your profile and settings are kept.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                await RepairAsync();
        }
        else if (_newest is not null)
            DarkBox.Show(this, problem + "\n\nUpdate to the newest build to replace it" + (p.Previous is not null ? ", or roll back to " + p.Previous : "") + ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else
            DarkBox.Show(this, problem + "\n\nConnect to the internet and use Check files again to download it anew" + (p.Previous is not null ? ", or roll back to " + p.Previous : "") + ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    /// <summary>Check files found Mapmaker problems: asks, then copies the project again and downloads the tools that are missing or damaged. The tester's own maps are never touched.</summary>
    async Task RepairMapmakerAsync(MapmakerSetup setup, MapmakerReport mm, string versionDir, string tag, string lead)
    {
        string ask = lead + mm.Describe() + ".\n\nRepair the Mapmaker now?" + (mm.NeedsDownload ? " This downloads the missing editor files (once). " : " ") + "Your own maps are not touched. Close the Mapmaker (Godot) window first.";
        if (DarkBox.Show(this, ask, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        BeginBusy(UpdatePhase.Downloading);
        _cts = new CancellationTokenSource();
        var progress = new Progress<UpdateStatus>(OnProgress);
        try
        {
            if (mm.NeedsDownload)
            {
                using var http = new SafeHttp(NetPolicy.Tools);
                await setup.EnsureToolsAsync(setup.Plan(versionDir), http, progress, _cts.Token);
            }
            int changed = await Task.Run(() => setup.Repair(versionDir));
            var after = await Task.Run(() => setup.Verify(versionDir));
            _log?.Write($"mapmaker repair for {tag}: {changed} files changed; now: {after.Describe()}");
            EndBusy();
            SetLine(after.Ok ? "The Mapmaker was repaired." : "The Mapmaker still has problems: " + after.Describe(), after.Ok ? Good : Warn);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            EndBusy();
            _log?.Write($"mapmaker repair failed: {e.GetType().Name}: {e.Message}");
            SetLine(e is OperationCanceledException ? "The Mapmaker repair is paused." : "The Mapmaker repair failed: " + e.Message, Warn);
        }
        finally { _cts?.Dispose(); _cts = null; }
    }

    async Task RepairAsync()
    {
        if (_updater is null || _newest is null) return;
        BeginBusy(UpdatePhase.Downloading);
        _cts = new CancellationTokenSource();
        try
        {
            string tag = await _updater.InstallAsync(_newest, new Progress<UpdateStatus>(OnProgress), _cts.Token, repair: true);
            EndBusy();
            RefreshInstalled();
            SetLine($"{tag} was installed again.", Good);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            EndBusy();
            SetLine(e is OperationCanceledException ? "The repair is paused." : e.Message, Warn);
        }
        finally { _cts?.Dispose(); _cts = null; }
    }

    void Rollback()
    {
        if (_updater is null || _busy) return;
        var p = _updater.ReadPointer();
        if (p.Previous is null) return;
        if (DarkBox.Show(this, $"Go back to {p.Previous}? {p.Current} stays installed, so you can switch back with Update.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            string tag = _updater.Rollback();
            RefreshInstalled();
            ShowUpdateLine();
            SetLine($"Rolled back to {tag}. Everyone in a match must use the same build.", Good);
        }
        catch (Exception e) { SetLine(e.Message, Bad); }
    }

    async Task ClearCachesAsync()
    {
        var (target, refusal) = CacheRepair.Target(Environment.GetEnvironmentVariable(CacheRepair.DataDirEnvVar),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (target is null) { DarkBox.Show(this, refusal, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        string cache = target;
        if (!Directory.Exists(cache)) { DarkBox.Show(this, "There are no caches to clear.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (_layout is not null && GameStart.AnythingRunning(_layout.Root)) { DarkBox.Show(this, "Close the game and any server first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (DarkBox.Show(this, $"Clear the caches the game built from your Space Marine install?\n\n{cache}\n\nThe game rebuilds them on the next start (the first join is slow again). " +
                "Your profile, custom classes and settings (%APPDATA%\\sm-reimpl) are not touched, nor is the Space Marine install.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            await Task.Run(() => Updater.DeleteDir(cache));
            _log?.Write("repair: cleared " + cache);
            SetLine("The caches were cleared.", Good);
        }
        catch (Exception e) { SetLine("Some cache files could not be deleted (in use?): " + e.Message, Warn); }
    }

    // ---- closing, screenshots ------------------------------------------------------------------------------------------------

    void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_busy && _cts is not null && !_closingAfterCancel)
        {
            if (_args.Has("screenshot") || DarkBox.Show(this, "Stop the update? It continues where it stopped the next time.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                _closingAfterCancel = true;
                _cts.Cancel();
            }
            e.Cancel = true;        // closes once the update has stopped
            return;
        }
        if (_busy && !_closingAfterCancel && _busyPhase is UpdatePhase.Switching) { e.Cancel = true; return; }
        _lock?.Dispose();
        _lock = null;
    }

    /// <summary>The window as it is drawn now (the layout check and --screenshot use it).</summary>
    internal Bitmap Snapshot()
    {
        var bmp = new Bitmap(Width, Height);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        return bmp;
    }

    void CaptureTo(string png)
    {
        try
        {
            using var bmp = Snapshot();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(png))!);
            bmp.Save(png, ImageFormat.Png);
            if (_args.Has("ui-check") && LayoutCheck.Problems(this) is { Count: > 0 } bad) { foreach (var line in bad) _log?.Write("layout: " + line); File.WriteAllLines(Path.ChangeExtension(png, ".layout.txt"), bad); Environment.ExitCode = 2; }
        }
        catch (Exception e) { _log?.Write("screenshot: " + e.Message); }
        Close();
    }

    // ---- test aids: simulated display scale and fixed states (--ui-scale, --ui-state; used by --layout-check) ------------------------

    /// <summary>Simulates a display at <paramref name="f"/> times the real one: the fonts grow here (a real display draws points larger by itself), the pixel
    /// sizes through the form's own DPI scaling (AutoScaleDimensions = 96 / f, set in the constructor), the same code path a real 125 / 150 / 175 % display takes.</summary>
    void SimulateFonts(double f)
    {
        var fonts = new List<(Control, Font)>();
        void Collect(Control c) { fonts.Add((c, c.Font)); foreach (Control k in c.Controls) Collect(k); }
        Collect(this);
        foreach (var (c, font) in fonts) c.Font = new Font(font.FontFamily, font.Size * (float)f, font.Style);
    }

    // test aids of the repaint check (RowCheck)
    internal Rectangle SafeModeRowBounds() => RectangleToClient(_cbSafeMode.Parent!.RectangleToScreen(_cbSafeMode.Bounds));
    internal void ToggleSafeModeForTest() => _cbSafeMode.Checked = !_cbSafeMode.Checked;
    internal void FocusSafeModeForTest(bool on) { if (on) _cbSafeMode.Focus(); else _btnPlay.Focus(); }
    /// <summary>The real download path (BeginBusy, progress ticks, EndBusy) without a network: step 0 starts it, 1 a progress tick, 2 a tick with a long retry note, 3 ends it.</summary>
    internal void BusyForTest(int step)
    {
        switch (step)
        {
            case 0: BeginBusy(UpdatePhase.Downloading); break;
            case 1: OnProgress(new UpdateStatus(UpdatePhase.Downloading, "", 0.52, new DownloadProgress(81_000_000, 156_900_000, 1_400_000, TimeSpan.FromSeconds(54), 0, null))); break;
            case 2: OnProgress(new UpdateStatus(UpdatePhase.Downloading, "", 0.6, new DownloadProgress(94_000_000, 156_900_000, 0, null, 2, "retrying after a short pause (the connection was reset)"))); break;
            default: EndBusy(); break;
        }
    }
    internal Size PlayButtonSize() => _btnPlay.Size;
    internal void HoverForTest(bool on)
    {
        var m = typeof(Control).GetMethod(on ? "OnMouseEnter" : "OnMouseLeave", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        m.Invoke(_btnPlay, [EventArgs.Empty]);
    }

    internal static readonly string[] DemoStates = ["idle", "checking", "offered", "downloading", "error", "setup"];

    /// <summary>Puts the window into one of its states with realistic (long) texts and no install folder behind it: idle, checking, offered (an update line
    /// as long as it gets), downloading, error (with a notice and the launcher-update link) and setup.</summary>
    internal void ApplyDemoState(string state)
    {
        if (state == "owner")       // the owner's screenshot of 2026-10-31: a released build installed, the one before it kept for a roll-back
        {
            ApplyDemoState("idle");
            _installed.Text = "Installed: tester-2026-10-31-a873bcc";
            _installedSub.Text = "published 31 Oct 2026 · installed 31 Oct 2026 11:23 · previous: tester-2026-10-31-0aafd85";
            _notesTitle.Text = "What's new in tester-2026-10-31-a873bcc";
            _notes.Text = "• Bolter-type shots look closer to the original: the bullet streaks are thin and soft instead of blocky, and a shot that hits an armoured marine throws a white-gold flash with a fan of long thin sparks.";
            _lnkRollback.Text = "Roll back to tester-2026-10-31-0aafd85";
            _folder.Text = @"Install folder: D:\Games\SM Reimpl";
            SetLine("You have the newest build (published 31 Oct 2026).", Good);
            return;
        }
        const string tag = "tester-2026-10-30-3abb29b";
        string notes = string.Join(Environment.NewLine, Enumerable.Range(1, 24).Select(i => $"- Playtest change {i}: the sound hunt, a very long line about melee interactions and the charge that has to wrap inside the box instead of running past its edge ({i})."));
        _firstRun = state == "setup";
        _main.Visible = !_firstRun;
        _setup.Visible = _firstRun;
        _folder.Text = _firstRun ? "" : @"Install folder: D:\Games\A Rather Long Library Folder Name\SM Reimpl\a\very\deep\folder\structure\for\the\playtest";
        _installed.Text = $"Installed: {tag}";
        _installedSub.Text = "published 30 Oct 2026 · installed 31 Oct 2026 09:41 · previous: tester-2026-10-30-7cd91e2";
        _notesTitle.Text = $"What's new in {tag}";
        _notes.Text = Lines(notes);
        _notice.Visible = false;
        _btnUpdate.Visible = false;
        _progressPanel.Visible = false;
        _lnkSelfUpdate.Visible = false;
        foreach (var b in new[] { _btnPlay, _btnMapmaker, _btnPlaytest }) b.Enabled = true;
        foreach (var l in new[] { _lnkCheck, _lnkRollback, _lnkRelease, _lnkIssues, _lnkFolder, _lnkCaches }) l.Enabled = true;
        _cbSafeMode.Checked = true;
        switch (state)
        {
            case "idle": SetLine("You have the newest build (published 30 Oct 2026).", Good); break;
            case "checking": SetLine("Looking for updates...", Muted); break;
            case "offered":
                SetLine("The current playtest build is tester-2026-10-29-aaaaaaa, published 29 Oct 2026 (1,020.4 MB download); yours is newer. Everyone in a match needs the same build.", Theme.Accent);
                _btnUpdate.Text = "Switch to it";
                _btnUpdate.Visible = true;
                break;
            case "downloading":
                SetLine("A new build is available: tester-2026-10-31-bbbbbbb, published 31 Oct 2026 (1,020.4 MB download).", Theme.Accent);
                _progressPanel.Visible = true;
                _progress.Value = 430;
                _progressText.Text = "Downloading: 438.8 MB of 1,020.4 MB (43 %) · 18.4 MB/s · about 32 s left · retrying after a short pause (the connection was reset)";
                foreach (var b in new[] { _btnPlay, _btnMapmaker, _btnPlaytest }) b.Enabled = false;
                break;
            case "error":
                SetLine("Offline: the installed build can be played. The update check failed: The remote name could not be resolved: 'api.github.com'. An unfinished update is kept and continues when GitHub is reachable.", Warn);
                _notice.Text = "A newer release could not be offered: it has two playtest zips." + Environment.NewLine + "The new launcher did not start, so the previous one was kept. Please report it (Report an issue).";
                _notice.Visible = true;
                _btnUpdate.Text = "Try again";
                _btnUpdate.Visible = true;
                _lnkSelfUpdate.Visible = true;
                break;
            case "setup":
                _setupFolder.Text = @"D:\Games\A Rather Long Library Folder Name\SM Reimpl";
                _rbAdopt.Text = $"Use the build in this folder: {tag} (copied, no download)";
                _rbAdopt.Visible = true;
                _rbAdopt.Checked = true;
                _rbDownload.Text = "Download the newest build: tester-2026-10-31-bbbbbbb (1,020.4 MB)";
                SetLine("The update check failed: The remote name could not be resolved: 'api.github.com'. Choose the build in this folder or try again later.", Warn);
                break;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _lock?.Dispose(); _http.Dispose(); _cts?.Dispose(); _tips.Dispose(); _playtestPoll?.Dispose(); _playtest?.Dispose(); }
        base.Dispose(disposing);
    }
}
