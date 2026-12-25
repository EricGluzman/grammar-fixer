using System.Diagnostics;
using GrammarFixer.Core;

namespace GrammarFixer;

sealed class SettingsForm : Form
{
    static readonly (string Label, string Id)[] Models = [("Best quality (Claude Opus)", ClaudeHebrewModel.DefaultModel), ("Cheapest (Claude Haiku)", "claude-haiku-5-5")];
    const string KeyPage = "https://platform.claude.com/settings/keys";

    readonly Settings _settings;
    readonly RadioButton _withoutAi = new() { Text = "Without AI", AutoSize = true }, _withAi = new() { Text = "With AI", AutoSize = true };
    readonly TextBox _key = new() { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
    readonly ComboBox _model = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    readonly CheckBox _startup = new() { Text = "Start with Windows", AutoSize = true };
    readonly ListBox _off = new() { Dock = DockStyle.Fill, Height = 90 };
    readonly Label _testResult = new() { AutoSize = true, MaximumSize = new Size(420, 0) };

    public SettingsForm(Settings settings, Icon icon)
    {
        _settings = settings;
        Text = "Grammar Fixer settings"; Icon = icon;
        Font = new Font("Segoe UI", 9.75f); AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Padding = new Padding(16);

        var table = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Width = 440, Location = new Point(Padding.Left, Padding.Top) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 440));
        void Row(Control c, int top = 0) { c.Margin = new Padding(0, top, 0, 4); table.Controls.Add(c); }
        Label Text_(string s, bool bold = false) => new() { Text = s, AutoSize = true, MaximumSize = new Size(430, 0), Font = bold ? new Font(Font, FontStyle.Bold) : Font };

        Row(Text_("Hebrew", true));
        Row(_withoutAi);
        Row(Text_("Checked on this PC, nothing is sent. Finds spelling mistakes and a few common grammar mistakes."));
        Row(_withAi, 6);
        Row(Text_("Also finds other grammar mistakes, such as a wrong gender. Hebrew sentences are sent to Claude, an online AI, and you need your own key."));
        (settings.UsesHebrewAi ? _withAi : _withoutAi).Checked = true;
        var link = new LinkLabel { Text = "Get a key", AutoSize = true };
        link.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(KeyPage) { UseShellExecute = true });
        Row(link);
        _key.Text = settings.GetKey() ?? "";
        _key.PlaceholderText = "Paste your Claude API key";
        Row(_key);
        foreach (var m in Models) _model.Items.Add(m.Label);
        _model.SelectedIndex = Math.Max(0, Array.FindIndex(Models, m => m.Id == settings.HebrewModel));
        Row(_model);
        var test = new Button { Text = "Test Hebrew", AutoSize = true };
        test.Click += async (_, _) => await Test(test);
        Row(test); Row(_testResult);
        void ShowAiChoices() { foreach (Control c in new Control[] { link, _key, _model, test, _testResult }) c.Enabled = _withAi.Checked; }
        _withAi.CheckedChanged += (_, _) => ShowAiChoices();
        ShowAiChoices();

        Row(Text_("Turned off in these apps", true), 12);
        foreach (string a in settings.OffApps) _off.Items.Add(a);
        Row(_off);
        var remove = new Button { Text = "Turn back on", AutoSize = true };
        remove.Click += (_, _) => { if (_off.SelectedItem is { } i) _off.Items.Remove(i); };
        Row(remove);
        Row(Text_("Games and banking pages are always left alone. Password managers, code editors and terminals are off unless you turn them on from the icon's menu."));

        _startup.Checked = Settings.StartsWithWindows;
        Row(_startup, 12);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        save.Click += (_, _) =>
        {
            if (_withAi.Checked && string.IsNullOrWhiteSpace(_key.Text)) { _testResult.Text = "Paste a key, or choose \"Without AI\"."; DialogResult = DialogResult.None; }
            else SaveChoices();
        };
        buttons.Controls.Add(cancel); buttons.Controls.Add(save);
        Row(buttons, 12);
        AcceptButton = save; CancelButton = cancel;
        Controls.Add(table);
    }

    async Task Test(Button button)
    {
        if (string.IsNullOrWhiteSpace(_key.Text)) { _testResult.Text = "Paste a key first."; return; }
        button.Enabled = false; _testResult.Text = "Checking…";
        var model = new ClaudeHebrewModel(_key.Text.Trim(), Models[_model.SelectedIndex].Id);
        var service = new GrammarService(new LanguageToolChecker(() => null), () => model);
        var issues = await service.CheckAsync("הילדה הלך לבית הספר אתמול בבוקר.", default);
        if (IsDisposed) return;
        _testResult.Text = service.Hebrew switch
        {
            HebrewStatus.KeyRejected => "The key was not accepted. Copy it again from the key page.",
            HebrewStatus.Unavailable => "Could not check. Look at your internet connection and that the account has credit.",
            _ when issues.Count > 0 => $"Working. Test sentence: {issues[0].Original} → {issues[0].Replacement}",
            _ => "Claude answered, but did not mark the mistake in the test sentence.",
        };
        button.Enabled = true;
    }

    void SaveChoices()
    {
        lock (_settings)
        {
            _settings.SetKey(_key.Text);
            _settings.HebrewAi = _withAi.Checked;
            _settings.HebrewModel = Models[_model.SelectedIndex].Id;
            var off = _off.Items.Cast<string>().ToList();
            _settings.OnApps = [.. _settings.OnApps, .. _settings.OffApps.Except(off).Except(_settings.OnApps)];
            _settings.OffApps = off;
            _settings.Save();
        }
        Settings.StartsWithWindows = _startup.Checked;
    }
}
