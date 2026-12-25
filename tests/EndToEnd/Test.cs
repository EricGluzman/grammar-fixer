// Runs the real watcher, checker, marks, mouse hook and typing against a real Notepad window.
// Only Windows UI Automation is replaced, by the classic edit-control messages, so this also runs under Wine.
// Usage: EndToEnd.exe http://127.0.0.1:<engine port> <folder with the Hebrew word lists>
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using GrammarFixer;
using GrammarFixer.Core;
using Interop.UIAutomationClient;

static class Test
{
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint SendMessageW(nint h, uint m, nint w, nint l);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern nint GetTextW(nint h, uint m, nint w, StringBuilder l);
    [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] public static extern nint SetTextW(nint h, uint m, nint w, string l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowExW(nint p, nint a, string c, string? t);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] public static extern bool ClientToScreen(nint h, ref Native.POINT p);
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern void mouse_event(uint f, int x, int y, uint d, nint e);

    public static nint Edit;
    public static bool ReadOnly, Password;
    static Mark[] _marks = [];
    static bool _ai = true;
    static GrammarService _grammar = null!;
    static readonly List<string> Failures = [];

    sealed class Hebrew : IHebrewModel { public Task<string?> CorrectAsync(string s, CancellationToken c) => Task.FromResult<string?>(s.Replace("הלך", "הלכה")); }

    public static string Text() { var b = new StringBuilder(20000); GetTextW(Edit, 0xD, b.Capacity, b); return b.ToString(); }

    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var ui = SynchronizationContext.Current!;
        var overlay = new Overlay();
        var local = HebrewOfflineChecker.Load(args[1]);
        var grammar = new GrammarService(new LanguageToolChecker(() => args[0], new WordLists(Path.Combine(args[1], "..", "words")).For), () => _ai ? new Hebrew() : null, () => local);
        _grammar = grammar;
        var watcher = new Watcher(grammar, new Settings(), m => ui.Post(_ => { _marks = m; overlay.Show(m); }, null), () => Fake<IUIAutomation>(new AutomationFake()));
        var hook = new MouseHook(p => { if (overlay.At(p) is not { Issue.Replacement: not null } m) return false; watcher.RequestFix(m.Id); return true; });
        var notepad = Process.Start("notepad.exe");
        _ = Task.Run(async () =>
        {
            try { await Run(notepad); } catch (Exception e) { Failures.Add(e.ToString()); }
            notepad.Kill();
            ui.Post(_ => Application.Exit(), null);
        });
        watcher.Start();
        Application.Run();
        hook.Dispose(); watcher.Dispose(); overlay.Dispose();
        foreach (string f in Failures) Console.WriteLine("FAILED " + f);
        Console.WriteLine(Failures.Count == 0 ? "ALL PASSED" : $"{Failures.Count} FAILED");
        return Failures.Count;
    }

    static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok     " : "FAIL   ") + what); if (!ok) Failures.Add(what + " | text: " + Text() + " | marks: " + string.Join(", ", _marks.Select(m => m.Issue))); }
    static async Task<bool> Until(Func<bool> f, int ms = 8000) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; await Task.Delay(50); } return f(); }
    static async Task Type(string s) { foreach (char c in s) { SendMessageW(Edit, 0x102, c, 0); await Task.Delay(5); } }
    static async Task Click(int x, int y, int times) { SetCursorPos(x, y); for (int i = 0; i < times; i++) { mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0); await Task.Delay(60); } }
    static Task DoubleClick(Mark m) { var a = m.Areas[0]; return Click(a.X + a.Width / 2, a.Y + a.Height / 2, 2); }
    static Mark? Find(string s) => _marks.FirstOrDefault(m => m.Issue.Original == s);

    static async Task Run(Process notepad)
    {
        await Until(() => notepad.MainWindowHandle != 0 && (Edit = FindWindowExW(notepad.MainWindowHandle, 0, "Edit", null)) != 0);
        SetForegroundWindow(notepad.MainWindowHandle);
        SetTextW(Edit, 0xC, 0, "An old sentence that have a mistake.\r\n");
        await Task.Delay(1000);
        SendMessageW(Edit, 0xB1, 9999, 9999);
        await Task.Delay(1800);
        Check(_marks.Length == 0, "text that was already there gets no marks");

        await Type("She dont like it. ");
        Check(await Until(() => Find("dont") != null), "typed mistake is marked");
        await Task.Delay(300);
        Check(Text().Contains("She dont like it."), "nothing changes before a double-click");
        if (Find("dont") is not { } mark) return;
        SetCursorPos(mark.Areas[0].X + 3, mark.Areas[0].Y + 5);
        await Task.Delay(1200);
        Console.WriteLine("SHOT hint"); await Task.Delay(2500);

        await Click(mark.Areas[0].X + 3, mark.Areas[0].Y + 5, 1); await Task.Delay(900);
        Check(Text().Contains("She dont like it."), "a single click changes nothing");
        await DoubleClick(mark);
        Check(await Until(() => Text().Contains("She don't like it.")), "double-click fixes the mistake");
        Check(Text().StartsWith("An old sentence that have a mistake."), "the rest is untouched");
        SendMessageW(Edit, 0x304, 0, 0); await Task.Delay(200);
        Check(!Text().Contains("don't"), "undo takes the fix back");

        SetTextW(Edit, 0xC, 0, ""); await Task.Delay(500);
        await Type("I go home and she go home.\r");
        Check(await Until(() => Find("go") != null), "the second 'go' is marked");
        if (Find("go") is { } go) { await DoubleClick(go); Check(await Until(() => Text().Contains("I go home and she goes home.")), "the right one of two equal words is fixed"); }

        await Type(""); SendMessageW(Edit, 0xB1, 9999, 9999);
        await Type("הילדה הלך לבית הספר אתמול.");
        Check(await Until(() => Find("הלך") != null), "Hebrew mistake is marked");
        if (Find("הלך") is { } he) { await DoubleClick(he); Check(await Until(() => Text().Contains("הילדה הלכה לבית")), "Hebrew mistake is fixed"); }
        SetTextW(Edit, 0xC, 0, ""); await Task.Delay(500);
        await Type("lets tri anoder example. ");
        Check(await Until(() => Find("tri")?.Issue.Replacement == "try" && Find("anoder")?.Issue.Replacement == "another"), "fixes fit the sentence");
        // After one fix the other marks stay, and can be fixed right away.
        if (Find("tri") is { } tri)
        {
            await DoubleClick(tri);
            await Until(() => Text().Contains("try anoder"));
            int gap = 0; var clock = Stopwatch.StartNew(); long last = 0;
            while (clock.ElapsedMilliseconds < 2500) { await Task.Delay(10); long now = clock.ElapsedMilliseconds; if (Find("anoder") == null) gap += (int)(now - last); last = now; }
            Console.WriteLine($"       other marks were gone for {gap} ms");
            Check(gap < 150, "the other marks stay after a fix");
            if (Find("anoder") is { } next) { await DoubleClick(next); Check(await Until(() => Text().Contains("try another example")), "and the next one can be fixed"); }
        }
        SetTextW(Edit, 0xC, 0, ""); await Task.Delay(500);
        await Type("I realy tink we shoud go tomorow. ");
        string[] wrong = ["realy", "tink", "shoud", "tomorow"];
        Check(await Until(() => wrong.All(w => Find(w) != null)), "four mistakes are marked");
        var quick = Stopwatch.StartNew();
        foreach (string w in wrong)
            if (Find(w) is { } m) { await DoubleClick(m); await Until(() => !Text().Contains(w + (w == "tomorow" ? "." : " ")), 1500); await Task.Delay(120); }
        Console.WriteLine($"       four fixes took {quick.ElapsedMilliseconds} ms");
        Check(Text().Contains("I really think we should go tomorrow."), "four fixes in a row work without waiting");
        SetTextW(Edit, 0xC, 0, ""); _ai = false; _grammar.Forget(); await Task.Delay(500);
        await Type("תודא רבה לכולם. ");
        Check(await Until(() => Find("תודא") != null), "Hebrew spelling is marked without AI");
        Console.WriteLine("SHOT hebrew"); await Task.Delay(1500);
        if (Find("תודא") is { } word) { await DoubleClick(word); Check(await Until(() => Text().Contains("תודה רבה לכולם.")), "and fixed"); }

        SetTextW(Edit, 0xC, 0, ""); await Task.Delay(500);
        Password = true; await Type("He dont know."); await Task.Delay(2500);
        Check(_marks.Length == 0, "password fields are never checked"); Password = false;
        ReadOnly = true; await Task.Delay(1500); await Type(" They dont."); await Task.Delay(2000);
        Check(_marks.Length == 0, "read-only text is never checked"); ReadOnly = false;
    }

    // ---- stand-ins for Windows UI Automation ----
    static T Fake<T>(object behaviour) where T : class { var p = DispatchProxy.Create<T, FakeProxy>(); ((FakeProxy)(object)p).Behaviour = behaviour; return p; }

    public class FakeProxy : DispatchProxy
    {
        public object Behaviour = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            string name = method!.Name.StartsWith("get_") ? method.Name[4..] : method.Name;
            var m = Behaviour.GetType().GetMethod(name) ?? throw new NotImplementedException(typeof(FakeProxy) + "." + method.Name);
            return m.Invoke(Behaviour, args);
        }
    }
    public class AutomationFake { public IUIAutomationElement GetFocusedElement() => Fake<IUIAutomationElement>(new ElementFake()); }
    public class ElementFake
    {
        public int CurrentIsPassword() => Password ? 1 : 0;
        public int CurrentIsEnabled() => 1;
        public int CurrentControlType() => 50004;
        public string CurrentClassName() => "Edit";
        public int[] GetRuntimeId() => [42, (int)Edit];
        public object? GetCurrentPattern(int id) => id == 10014 ? Fake<IUIAutomationTextPattern>(new PatternFake()) : id == 10002 ? Fake<IUIAutomationValuePattern>(new ValueFake()) : null;
        public tagRECT CurrentBoundingRectangle() { Native.GetWindowRect(Edit, out var r); return new tagRECT { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom }; }
    }
    public class ValueFake { public int CurrentIsReadOnly() => ReadOnly ? 1 : 0; }
    public class PatternFake
    {
        public IUIAutomationTextRange DocumentRange() => RangeFake.Make(0, Text().Length);
        public IUIAutomationTextRangeArray GetSelection() => Fake<IUIAutomationTextRangeArray>(new SelectionFake());
    }
    public class SelectionFake
    {
        readonly long _sel = SendMessageW(Edit, 0xB0, 0, 0);
        public int Length() => 1;
        public IUIAutomationTextRange GetElement(int i) => RangeFake.Make((int)(_sel & 0xFFFF), (int)(_sel >> 16 & 0xFFFF));
    }
    public class RangeFake
    {
        int _s, _e;
        public static IUIAutomationTextRange Make(int s, int e) => Fake<IUIAutomationTextRange>(new RangeFake { _s = s, _e = e });
        static RangeFake Of(IUIAutomationTextRange r) => (RangeFake)((FakeProxy)(object)r).Behaviour;
        public IUIAutomationTextRange Clone() => Make(_s, _e);
        public string GetText(int max) { string t = Text(); int e = Math.Min(_e, t.Length), s = Math.Min(_s, e); string r = t[s..e]; return max >= 0 && r.Length > max ? r[..max] : r; }
        public void MoveEndpointByRange(TextPatternRangeEndpoint a, IUIAutomationTextRange r, TextPatternRangeEndpoint b) => Set((int)a, (int)b == 0 ? Of(r)._s : Of(r)._e);
        public int MoveEndpointByUnit(TextPatternRangeEndpoint a, TextUnit u, int n) { Set((int)a, Math.Clamp(((int)a == 0 ? _s : _e) + n, 0, Text().Length)); return n; }
        void Set(int which, int v) { if (which == 0) { _s = v; _e = Math.Max(_e, v); } else { _e = v; _s = Math.Min(_s, v); } }
        public IUIAutomationTextRange? FindText(string t, int b, int c) { int i = GetText(-1).IndexOf(t, StringComparison.Ordinal); return i < 0 ? null : Make(_s + i, _s + i + t.Length); }
        public void Select() => SendMessageW(Edit, 0xB1, _s, _e);
        public double[] GetBoundingRectangles()
        {
            long a = SendMessageW(Edit, 0xD6, _s, 0), b = SendMessageW(Edit, 0xD6, _e, 0);
            int x1 = (short)(a & 0xFFFF), y = (short)(a >> 16 & 0xFFFF), x2 = (short)(b & 0xFFFF);
            var p = new Native.POINT { X = Math.Min(x1, x2), Y = y }; ClientToScreen(Edit, ref p);
            return [p.X, p.Y, Math.Max(8, Math.Abs(x2 - x1)), 16];
        }
    }
}
