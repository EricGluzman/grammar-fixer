using System.Drawing.Drawing2D;
using GrammarFixer.Core;

namespace GrammarFixer;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var single = new Mutex(true, "GrammarFixer.SingleInstance", out bool first);
        if (!first) { MessageBox.Show("Grammar Fixer is already running. Look for its icon near the clock.", "Grammar Fixer"); return; }
        ApplicationConfiguration.Initialize();
        using var tray = new Tray();
        Application.Run(tray);
    }
}

/// The icon near the clock. Connects all the parts.
sealed class Tray : ApplicationContext
{
    readonly Settings _settings = Settings.Load();
    readonly EngineProcess _engine = new();
    readonly GrammarService _grammar;
    readonly Overlay _overlay = new();
    readonly Watcher _watcher;
    readonly MouseHook _mouse;
    readonly NotifyIcon _icon;
    readonly Icon _picture = DrawIcon();
    readonly ToolStripMenuItem _status = new() { Enabled = false }, _pause = new("Pause"), _thisApp = new();
    readonly SynchronizationContext _ui;
    IHebrewModel? _hebrew;      // null when Hebrew is checked without AI
    readonly WordLists _words = new(Path.Combine(AppContext.BaseDirectory, "engine", "words"));
    readonly Lazy<HebrewOfflineChecker?> _hebrewOffline = new(() =>
    {
        try { return HebrewOfflineChecker.Load(Path.Combine(AppContext.BaseDirectory, "engine", "hebrew")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    });
    SettingsForm? _form;

    public Tray()
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        LoadHebrew();
        _grammar = new GrammarService(new LanguageToolChecker(() => _engine.Url, _words.For), () => _hebrew, () => _hebrewOffline.Value);
        _watcher = new Watcher(_grammar, _settings, marks => _ui.Post(_ => _overlay.Show(marks), null));
        _mouse = new MouseHook(p =>
        {
            if (_overlay.At(p) is not { Issue.Replacement: not null } mark) return false;
            _watcher.RequestFix(mark.Id);
            return true;
        });

        _pause.Click += (_, _) => { _watcher.Paused = !_watcher.Paused; _pause.Checked = _watcher.Paused; };
        _thisApp.Click += (_, _) => ToggleApp();
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([_status, new ToolStripSeparator(), _pause, _thisApp, new ToolStripMenuItem("Settings…", null, (_, _) => OpenSettings()), new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => ExitThread())]);
        menu.Opening += (_, _) => RefreshMenu();
        _icon = new NotifyIcon { Icon = _picture, Text = "Grammar Fixer", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => OpenSettings();

        _engine.Start();
        _ = Task.Run(WarmUp);
        _watcher.Start();
        if (!_settings.FirstRunDone)
        {
            Settings.StartsWithWindows = true;
            _settings.FirstRunDone = true;
            _settings.Save();
            _ui.Post(_ => OpenSettings(), null);
        }
    }

    void LoadHebrew() => _hebrew = _settings.UsesHebrewAi && _settings.GetKey() is { } key ? new ClaudeHebrewModel(key, _settings.HebrewModel) : null;

    /// The first check in each language is slow, so it is done before the user needs it.
    async Task WarmUp()
    {
        var checker = new LanguageToolChecker(() => _engine.Url);
        foreach (var language in new[] { Language.English, Language.French, Language.Russian })
            for (int i = 0; i < 60; i++)
                try { await checker.CheckAsync("Ok.", language, default); break; }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { await Task.Delay(1000); }
    }

    void RefreshMenu()
    {
        _status.Text = _watcher.Paused ? "Paused"
            : _engine.FilesMissing ? "Files are missing: unzip the whole folder again"
            : _engine.Url == null ? "The offline checker is not running"
            : _watcher.Off switch
            {
                OffReason.Game => "Off while you play",
                OffReason.PasswordApp or OffReason.Banking => "Off here, for privacy",
                OffReason.Code => "Off in code editors and terminals",
                OffReason.UserChoice => "Turned off in this app",
                _ => _grammar.Hebrew switch
                {
                    HebrewStatus.KeyRejected => "Working. Hebrew: the key was not accepted",
                    HebrewStatus.Unavailable => "Working. Hebrew: could not reach Claude",
                    HebrewStatus.NoKey => "Hebrew files are missing: unzip the whole folder again",
                    _ => _hebrew == null ? "Working. Hebrew without AI" : "Working. Hebrew with AI",
                },
            };
        string? app = _watcher.LastApp?.ProcessName;
        _thisApp.Visible = app != null;
        if (app != null) _thisApp.Text = IsOff(app) ? $"Turn on in {app}" : $"Turn off in {app}";
    }

    bool IsOff(string app) => _settings.OffApps.Contains(app, StringComparer.OrdinalIgnoreCase)
        || (_watcher.Off is OffReason.PasswordApp or OffReason.Code && !_settings.OnApps.Contains(app, StringComparer.OrdinalIgnoreCase));

    void ToggleApp()
    {
        if (_watcher.LastApp?.ProcessName is not { } app) return;
        lock (_settings)
        {
            // New lists, because the watcher may be reading the old ones.
            List<string> Without(List<string> list) => list.Where(a => !a.Equals(app, StringComparison.OrdinalIgnoreCase)).ToList();
            bool turnOn = IsOff(app);
            _settings.OffApps = turnOn ? Without(_settings.OffApps) : [.. Without(_settings.OffApps), app];
            _settings.OnApps = turnOn ? [.. Without(_settings.OnApps), app] : Without(_settings.OnApps);
            _settings.Save();
        }
    }

    void OpenSettings()
    {
        if (_form != null) { _form.Activate(); return; }
        using (_form = new SettingsForm(_settings, _picture))
            if (_form.ShowDialog() == DialogResult.OK) { LoadHebrew(); _grammar.Forget(); }
        _form = null;
    }

    static Icon DrawIcon()
    {
        using var picture = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(Brushes.RoyalBlue, 1, 1, 30, 30);
            using var tick = new Pen(Color.White, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(tick, [new Point(9, 15), new Point(14, 20), new Point(23, 10)]);
        }
        return Icon.FromHandle(picture.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        _icon.Visible = false;
        _mouse.Dispose(); _watcher.Dispose(); _overlay.Dispose(); _engine.Dispose();
        base.ExitThreadCore();
    }
}
