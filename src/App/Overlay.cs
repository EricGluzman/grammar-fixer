using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using GrammarFixer.Core;

namespace GrammarFixer;

/// A picture that floats above other windows. Clicks go straight through and it never takes focus.
class GlassWindow : NativeWindow, IDisposable
{
    Rectangle _shown;

    public GlassWindow()
    {
        const int popup = unchecked((int)0x80000000), layered = 0x80000, transparent = 0x20, noActivate = 0x8000000, tool = 0x80, topmost = 8;
        CreateHandle(new CreateParams { Caption = "Grammar Fixer marks", Style = popup, ExStyle = layered | transparent | noActivate | tool | topmost });
    }

    public void Show(Bitmap picture, Point at)
    {
        nint screen = Native.GetDC(0), memory = Native.CreateCompatibleDC(screen), bitmap = picture.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(memory, bitmap);
        var pos = new Native.POINT { X = at.X, Y = at.Y }; var zero = new Native.POINT();
        var size = new Native.SIZE { W = picture.Width, H = picture.Height };
        var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
        Native.UpdateLayeredWindow(Handle, screen, ref pos, ref size, memory, ref zero, 0, ref blend, 2);
        Native.SelectObject(memory, old); Native.DeleteObject(bitmap); Native.DeleteDC(memory); Native.ReleaseDC(0, screen);
        _shown = new Rectangle(at, picture.Size);
        Native.SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 | 0x40);  // topmost, keep place, no focus, show
    }

    public void Hide()
    {
        if (_shown.IsEmpty) return;
        _shown = default;
        Native.SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x80);
    }

    public void Dispose() => DestroyHandle();
}

/// One mistake on the screen.
sealed record Mark(int Id, Rectangle[] Areas, Issue Issue)
{
    public bool Contains(Point p) => Areas.Any(a => Rectangle.Inflate(a, 1, 3).Contains(p));
}

/// Draws the underlines and the small hint with the suggested fix. Used from the UI thread only.
sealed class Overlay : IDisposable
{
    static readonly Color Red = Color.FromArgb(229, 57, 53);
    readonly GlassWindow _marksWindow = new(), _hintWindow = new();
    readonly System.Windows.Forms.Timer _hover = new() { Interval = 100 };
    Mark[] _marks = [];
    string _drawn = "";
    int _hintFor = -1, _candidate = -1, _hoverTicks;

    public Overlay() { _hover.Tick += (_, _) => UpdateHint(); }

    public Mark? At(Point p) => Array.Find(_marks, m => m.Contains(p));

    public void Show(Mark[] marks)
    {
        _marks = marks;
        string key = string.Join(";", marks.SelectMany(m => m.Areas).Select(a => $"{a.X},{a.Y},{a.Width},{a.Height}"));
        if (key == _drawn) return;
        _drawn = key;
        _hover.Enabled = marks.Length > 0;
        if (marks.Length == 0) { _marksWindow.Hide(); HideHint(); return; }

        var all = marks.SelectMany(m => m.Areas).Aggregate(Rectangle.Union);
        all.Inflate(4, 6);
        using var picture = new Bitmap(all.Width, all.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            using var fill = new SolidBrush(Color.FromArgb(38, Red));
            using var line = new SolidBrush(Red);
            foreach (var a in marks.SelectMany(m => m.Areas))
            {
                int thick = Math.Max(2, a.Height / 11);
                var r = new Rectangle(a.X - all.X, a.Y - all.Y, a.Width, a.Height);
                g.FillRectangle(fill, r);
                g.FillRectangle(line, r.X, r.Bottom - thick / 2, r.Width, thick);
            }
        }
        _marksWindow.Show(picture, all.Location);
    }

    void UpdateHint()
    {
        var mark = At(Cursor.Position);
        if (mark == null) { HideHint(); return; }
        if (mark.Id != _candidate) { _candidate = mark.Id; _hoverTicks = 0; if (_hintFor != -1) { _hintWindow.Hide(); _hintFor = -1; } }
        if (_hintFor == mark.Id || ++_hoverTicks < 3) return;
        _hintFor = mark.Id;

        string title = mark.Issue.Replacement is { } fix ? (fix.Trim().Length == 0 ? "Remove this" : fix) : "No automatic fix";
        string detail = mark.Issue.Message.Replace("<suggestion>", "“").Replace("</suggestion>", "”");
        if (mark.Issue.Replacement != null) detail += "\nDouble-click to fix";
        var area = mark.Areas[0];
        var screen = System.Windows.Forms.Screen.FromRectangle(area);
        float scale = Math.Clamp(area.Height / 20f, 1f, 2f);
        using var picture = DrawHint(title, detail, scale);
        int x = Math.Clamp(area.X, screen.WorkingArea.Left, Math.Max(screen.WorkingArea.Left, screen.WorkingArea.Right - picture.Width));
        int y = area.Bottom + 8 + picture.Height <= screen.WorkingArea.Bottom ? area.Bottom + 8 : area.Top - picture.Height - 6;
        _hintWindow.Show(picture, new Point(x, y));
    }

    static Bitmap DrawHint(string title, string detail, float scale)
    {
        using var titleFont = new Font("Segoe UI Semibold", 15 * scale, GraphicsUnit.Pixel);
        using var detailFont = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
        using var titleFormat = Format(title); using var detailFormat = Format(detail);
        int max = (int)(320 * scale), pad = (int)(10 * scale);
        SizeF t, d;
        using (var probe = new Bitmap(1, 1)) using (var g = Graphics.FromImage(probe)) { t = g.MeasureString(title, titleFont, max, titleFormat); d = g.MeasureString(detail, detailFont, max, detailFormat); }
        // Some slack, so that drawing never wraps differently from measuring.
        int width = (int)Math.Ceiling(Math.Max(t.Width, d.Width) + 10 * scale), height = (int)Math.Ceiling(t.Height + d.Height) + 4;
        var picture = new Bitmap(width + pad * 2, height + pad * 2, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var shape = new GraphicsPath();
            int w = picture.Width - 1, h = picture.Height - 1, c = (int)(12 * scale);
            shape.AddArc(0, 0, c, c, 180, 90); shape.AddArc(w - c, 0, c, c, 270, 90); shape.AddArc(w - c, h - c, c, c, 0, 90); shape.AddArc(0, h - c, c, c, 90, 90); shape.CloseFigure();
            using var back = new SolidBrush(Color.FromArgb(32, 33, 36)); using var soft = new SolidBrush(Color.FromArgb(200, 203, 208));
            g.FillPath(back, shape);
            g.DrawString(title, titleFont, Brushes.White, new RectangleF(pad, pad, width, t.Height), titleFormat);
            g.DrawString(detail, detailFont, soft, new RectangleF(pad, pad + t.Height, width, d.Height + 4), detailFormat);
        }
        return picture;
    }

    static StringFormat Format(string s) => new() { FormatFlags = s.FirstOrDefault(char.IsLetter) is var c && LanguageDetector.IsHebrew(c) ? StringFormatFlags.DirectionRightToLeft : 0 };

    void HideHint() { _hintWindow.Hide(); _hintFor = _candidate = -1; }

    public void Dispose() { _hover.Dispose(); _marksWindow.Dispose(); _hintWindow.Dispose(); }
}
