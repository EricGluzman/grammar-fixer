using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

public enum Screen { Normal, FullScreen, Direct3DExclusive }
public enum OffReason { None, Game, PasswordApp, Banking, Code, UserChoice }
public sealed record AppInfo(string ProcessName, string Path, string WindowTitle, Screen Screen);

/// Decides whether the program in front should be checked at all.
public static partial class AppRules
{
    static readonly string[] PasswordApps = ["1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane", "nordpass", "protonpass", "proton pass", "enpass", "roboform", "keeper", "keeperpasswordmanager"];
    static readonly string[] CodeApps = ["windowsterminal", "cmd", "powershell", "pwsh", "conhost", "openconsole", "putty", "mintty", "devenv", "code", "cursor", "idea64", "pycharm64", "webstorm64", "rider64", "sublime_text"];
    static readonly string[] WritingApps = ["chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "arc", "winword", "powerpnt", "outlook", "olk", "onenote", "excel", "notepad", "notion", "obsidian"];

    public static OffReason Check(AppInfo app, IReadOnlyCollection<string> userOff, IReadOnlyCollection<string> userOn)
    {
        if (Has(userOff, app.ProcessName)) return OffReason.UserChoice;
        if (app.Screen == Screen.Direct3DExclusive || GameFolder().IsMatch(app.Path)) return OffReason.Game;
        if (app.Screen == Screen.FullScreen && !Has(WritingApps, app.ProcessName)) return OffReason.Game;
        if (!Has(userOn, app.ProcessName))
        {
            if (Has(PasswordApps, app.ProcessName)) return OffReason.PasswordApp;
            if (Has(CodeApps, app.ProcessName)) return OffReason.Code;
        }
        return BankTitle().IsMatch(app.WindowTitle) ? OffReason.Banking : OffReason.None;
    }

    static bool Has(IEnumerable<string> list, string name) => list.Contains(name, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\\(steamapps\\common|Epic Games|Riot Games|XboxGames|GOG Galaxy\\Games|GOG Games|Ubisoft Game Launcher\\games|EA Games|Origin Games|Battle\.net|Rockstar Games)\\", RegexOptions.IgnoreCase)]
    private static partial Regex GameFolder();
    [GeneratedRegex(@"\b(bank|banking|banque|bancaire|paypal|revolut|wise)\b|банк|בנק", RegexOptions.IgnoreCase)]
    private static partial Regex BankTitle();
}

/// Recognises a double-click from raw mouse presses. Times are Windows tick counts, which wrap around.
public sealed class DoubleClickDetector(int maxMilliseconds, int maxX, int maxY)
{
    bool _armed; int _x, _y; uint _time;

    public bool Down(int x, int y, uint time)
    {
        bool isDouble = _armed && unchecked(time - _time) <= maxMilliseconds && Math.Abs(x - _x) <= maxX && Math.Abs(y - _y) <= maxY;
        (_armed, _x, _y, _time) = (!isDouble, x, y, time);
        return isDouble;
    }
}
