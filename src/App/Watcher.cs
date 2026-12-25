using System.Collections.Concurrent;
using System.Diagnostics;
using GrammarFixer.Core;
using Interop.UIAutomationClient;

namespace GrammarFixer;

/// Reads the text box the user is typing in, asks for checks, and applies fixes.
/// Works through Windows UI Automation, the interface screen readers use, on its own thread.
sealed class Watcher : IDisposable
{
    const int WholeTextLimit = 8000, MaxMarks = 40, IdleMilliseconds = 900, RetryMilliseconds = 15000;
    const int ValuePatternId = 10002, TextPatternId = 10014, EditControl = 50004, DocumentControl = 50030, IsReadOnlyAttribute = 40015;
    const TextPatternRangeEndpoint StartPoint = TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start, EndPoint = TextPatternRangeEndpoint.TextPatternRangeEndpoint_End;

    sealed record Located(int Id, Sentence Sentence, Issue Issue, IUIAutomationTextRange Range);

    /// What is remembered about one text box while the program runs.
    sealed class Box
    {
        public readonly ChangeTracker Tracker = new();
        public string? Text;
        public long ChangedAt;
        public IUIAutomationTextRange? Region;
        public List<Sentence> Touched = [];
        public List<Located> Marks = [];
        public int KnownResults;
    }

    readonly GrammarService _grammar;
    readonly Settings _settings;
    readonly Action<Mark[]> _publish;
    readonly Thread _thread;
    readonly CancellationTokenSource _stop = new();
    readonly ConcurrentQueue<int> _fixes = new();
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentDictionary<string, long> _asked = new();
    readonly Dictionary<string, Box> _boxes = [];
    readonly Func<IUIAutomation> _createAutomation;
    IUIAutomation _automation = null!;
    string _currentKey = "";
    Box? _box;
    nint _window;
    int _nextId, _results;

    public volatile bool Paused;
    public AppInfo? LastApp { get; private set; }
    /// Why the last app is not being checked, if it is not.
    public OffReason Off { get; private set; }

    /// <param name="automation">Only for tests; normally Windows' own.</param>
    public Watcher(GrammarService grammar, Settings settings, Action<Mark[]> publish, Func<IUIAutomation>? automation = null)
    {
        _createAutomation = automation ?? (() => new CUIAutomation8());
        (_grammar, _settings, _publish) = (grammar, settings, publish);
        _thread = new Thread(Run) { IsBackground = true, Name = "Text watcher" };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    public void Start() => _thread.Start();
    public void RequestFix(int markId) { _fixes.Enqueue(markId); _wake.Set(); }

    void Run()
    {
        _automation = _createAutomation();
        // Give up quickly on programs that do not answer. Optional: not every Windows version allows setting it.
        try { if (_automation is IUIAutomation2 a) { a.ConnectionTimeout = 1000; a.TransactionTimeout = 1500; } }
        catch (Exception e) when (e is NotImplementedException or System.Runtime.InteropServices.COMException) { }
        var clock = new Stopwatch();
        while (!_stop.IsCancellationRequested)
        {
            clock.Restart();
            // Other programs can close, hang or answer nonsense at any moment. Then there is simply nothing to mark.
            try { Tick(clock); }
            catch (Exception e) { Debug.WriteLine(e); Clear(); }
            // A slow program is asked less often, so that it is never held up.
            _wake.WaitOne((int)Math.Clamp(clock.ElapsedMilliseconds * 3, 120, 2000));
        }
    }

    void Clear() { _box = null; _currentKey = ""; _publish([]); }

    void Tick(Stopwatch clock)
    {
        var app = ForegroundApp.Get(out nint window);
        if (app == null) { Clear(); return; }
        OffReason off;
        lock (_settings) off = AppRules.Check(app, _settings.OffApps, _settings.OnApps);
        if (!IsShell(app.ProcessName)) (LastApp, Off) = (app, off);
        if (Paused || off != OffReason.None) { _fixes.Clear(); Clear(); return; }

        bool justFixed = false;
        if (_fixes.TryDequeue(out int id) && _box is { } b && window == _window && b.Marks.Find(m => m.Id == id) is { } mark)
        {
            justFixed = Fix(b, mark);
            clock.Restart();        // waiting for the fix to be typed does not mean that the program is slow
        }
        _window = window;

        if (FindTextBox() is not var (element, pattern)) { Clear(); return; }
        string key = window + ":" + string.Join(".", element.GetRuntimeId().Cast<int>());
        bool arrived = key != _currentKey;
        if (arrived)
        {
            if (_boxes.Count > 50) _boxes.Clear();
            if (!_boxes.TryGetValue(key, out _box)) _boxes[key] = _box = new Box();
            _currentKey = key;
        }
        var box = _box!;

        var region = pattern.DocumentRange;
        string text = region.GetText(WholeTextLimit + 1) ?? "";
        bool whole = text.Length <= WholeTextLimit;
        if (!whole)
        {
            if (AroundCaret(pattern) is not { } part) { Clear(); return; }
            region = part;
            text = region.GetText(WholeTextLimit) ?? "";
        }

        if (arrived) box.Tracker.Rebase(text);
        bool changed = arrived || text != box.Text;
        if (changed)
        {
            box.Touched = box.Tracker.Update(text, whole);
            // After a fix nobody is in the middle of typing: check again at once.
            (box.Text, box.ChangedAt) = (text, Environment.TickCount64 - (justFixed ? IdleMilliseconds : 0));
        }
        if (Environment.TickCount64 - box.ChangedAt >= IdleMilliseconds) AskForChecks(box.Touched);
        if (changed || box.KnownResults != _results)
        {
            box.KnownResults = _results;
            box.Region = region;
            box.Marks = Locate(box);
        }
        Publish(box, element);
    }

    static bool IsShell(string process) => process.ToLowerInvariant() is "explorer" or "shellexperiencehost" or "startmenuexperiencehost" or "searchhost" or "";

    (IUIAutomationElement, IUIAutomationTextPattern)? FindTextBox()
    {
        var element = _automation.GetFocusedElement();
        for (int up = 0; element != null && up < 3; up++)
        {
            if (element.CurrentIsPassword != 0) return null;
            if (element.GetCurrentPattern(TextPatternId) is IUIAutomationTextPattern pattern)
                return IsEditable(element, pattern) ? (element, pattern) : null;
            element = _automation.ControlViewWalker.GetParentElement(element);
        }
        return null;
    }

    static bool IsEditable(IUIAutomationElement element, IUIAutomationTextPattern pattern)
    {
        if (element.CurrentIsEnabled == 0) return false;
        if (element.GetCurrentPattern(ValuePatternId) is IUIAutomationValuePattern value) return value.CurrentIsReadOnly == 0;
        if (pattern.DocumentRange.GetAttributeValue(IsReadOnlyAttribute) is bool readOnly) return !readOnly;
        string name = element.CurrentClassName ?? "";
        return element.CurrentControlType == EditControl
            || (element.CurrentControlType == DocumentControl && (name == "_WwG" || name.Contains("RichEdit", StringComparison.OrdinalIgnoreCase)));
    }

    /// In a long document only the paragraphs around the caret are read.
    static IUIAutomationTextRange? AroundCaret(IUIAutomationTextPattern pattern)
    {
        var selection = pattern.GetSelection();
        if (selection == null || selection.Length == 0) return null;
        var range = selection.GetElement(0).Clone();
        range.ExpandToEnclosingUnit(TextUnit.TextUnit_Paragraph);
        range.MoveEndpointByUnit(StartPoint, TextUnit.TextUnit_Paragraph, -2);
        range.MoveEndpointByUnit(EndPoint, TextUnit.TextUnit_Paragraph, 2);
        return range;
    }

    void AskForChecks(List<Sentence> sentences)
    {
        long now = Environment.TickCount64;
        int started = 0;
        foreach (var s in sentences)
        {
            if (_grammar.IsChecked(s.Text) || (_asked.TryGetValue(s.Text, out long at) && now - at < RetryMilliseconds)) continue;
            if (++started > 4) break;
            if (_asked.Count > 2000) _asked.Clear();
            _asked[s.Text] = now;
            _ = Task.Run(async () =>
            {
                await _grammar.CheckAsync(s.Text, _stop.Token);
                Interlocked.Increment(ref _results);
                _wake.Set();
            });
        }
    }

    List<Located> Locate(Box box)
    {
        var marks = new List<Located>();
        foreach (var s in box.Touched)
        {
            if (!_grammar.TryGet(s.Text, out var issues)) continue;
            foreach (var issue in issues)
            {
                if (marks.Count >= MaxMarks) return marks;
                if (RangeFinder.Find(box.Region!, box.Text!, s.Start + issue.Start, issue.Original) is { } range) 
                {
                    // The same mistake in the same place keeps its number, so a double-click still finds it.
                    var same = box.Marks.Find(m => m.Sentence.Start + m.Issue.Start == s.Start + issue.Start && m.Issue.Original == issue.Original && m.Issue.Replacement == issue.Replacement);
                    marks.Add(new Located(same?.Id ?? ++_nextId, s, issue, range));
                }
            }
        }
        return marks;
    }

    void Publish(Box box, IUIAutomationElement element)
    {
        if (box.Marks.Count == 0) { _publish([]); return; }
        var r = element.CurrentBoundingRectangle;
        var visible = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
        var marks = new List<Mark>();
        foreach (var m in box.Marks)
        {
            if (m.Range.GetBoundingRectangles() is not double[] v) continue;
            var areas = new List<Rectangle>();
            for (int i = 0; i + 3 < v.Length; i += 4)
            {
                var area = Rectangle.Round(new RectangleF((float)v[i], (float)v[i + 1], (float)v[i + 2], (float)v[i + 3]));
                if (visible.Width > 0 && visible.Height > 0) area.Intersect(visible);
                if (area.Width > 1 && area.Height > 1) areas.Add(area);
            }
            if (areas.Count > 0) marks.Add(new Mark(m.Id, areas.ToArray(), m.Issue));
        }
        _publish(marks.ToArray());
    }

    /// Replaces the mistake by selecting it and typing the fix, so that Ctrl+Z works as after normal typing.
    /// <returns>Whether the text was changed.</returns>
    bool Fix(Box box, Located mark)
    {
        if (mark.Issue.Replacement is not { } replacement || box.Region is not { } region) return false;
        // Only if the text is still exactly what was checked.
        if (RangeFinder.LineEnds(region.GetText(WholeTextLimit) ?? "") != RangeFinder.LineEnds(box.Text ?? "") || mark.Range.GetText(mark.Issue.Length + 4) != mark.Issue.Original) return false;
        mark.Range.Select();
        for (int i = 0; ; i++)
        {
            Thread.Sleep(25);
            if (Native.GetForegroundWindow() != _window) return false;
            if (SelectedText() == mark.Issue.Original && !ModifierHeld()) break;
            if (i == 20) return false;
        }
        _grammar.Fixing(mark.Sentence.Text, mark.Issue);
        TypeText(replacement);
        // The mistake is selected until the program has taken in the first typed letter; the rest follows at once.
        for (int i = 0; i < 25 && SelectedText() == mark.Issue.Original; i++) Thread.Sleep(20);
        Thread.Sleep(40);
        return true;
    }

    string? SelectedText()
    {
        if (FindTextBox() is not var (_, pattern)) return null;
        var selection = pattern.GetSelection();
        return selection is { Length: 1 } ? selection.GetElement(0).GetText(4000) : null;
    }

    static bool ModifierHeld() => new[] { 0x11, 0x12, 0x5B, 0x5C }.Any(k => Native.GetAsyncKeyState(k) < 0);   // Ctrl, Alt, Win

    static void TypeText(string text)
    {
        const uint up = 2, unicode = 4;
        var inputs = new List<Native.INPUT>();
        void Key(ushort vk, ushort scan, uint flags) => inputs.Add(new Native.INPUT { Type = 1, Data = new() { Key = new() { Vk = vk, Scan = scan, Flags = flags } } });
        if (text.Length == 0) { Key(0x2E, 0, 0); Key(0x2E, 0, up); }        // Delete
        foreach (char c in text) { Key(0, c, unicode); Key(0, c, unicode | up); }
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
    }

    public void Dispose() { _stop.Cancel(); _wake.Set(); }
}
