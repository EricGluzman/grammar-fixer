using GrammarFixer.Core;
using Xunit;

public class RulesTests
{
    static OffReason R(string name, string path = @"C:\Program Files\x\x.exe", string title = "", Screen s = Screen.Normal, string[]? off = null, string[]? on = null)
        => AppRules.Check(new AppInfo(name, path, title, s), off ?? [], on ?? []);

    [Fact] public void Normal_apps_are_on() { Assert.Equal(OffReason.None, R("notepad")); Assert.Equal(OffReason.None, R("WINWORD")); Assert.Equal(OffReason.None, R("chrome", title: "Gmail")); }
    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Dota 2\dota2.exe")]
    [InlineData(@"C:\Riot Games\VALORANT\live\VALORANT.exe")]
    [InlineData(@"C:\Program Files\Epic Games\Fortnite\Fortnite.exe")]
    [InlineData(@"C:\XboxGames\Halo\Content\halo.exe")]
    public void Games_are_off_even_in_a_window(string path) => Assert.Equal(OffReason.Game, R("g", path));
    [Fact] public void Full_screen_apps_are_games_except_browsers_and_office()
    {
        Assert.Equal(OffReason.Game, R("somegame", s: Screen.FullScreen));
        Assert.Equal(OffReason.None, R("chrome", s: Screen.FullScreen));
        Assert.Equal(OffReason.None, R("winword", s: Screen.FullScreen));
        Assert.Equal(OffReason.Game, R("chrome", s: Screen.Direct3DExclusive));
    }
    [Theory]
    [InlineData("Bitwarden")] [InlineData("KeePassXC")] [InlineData("1Password")]
    public void Password_apps_are_off(string n) => Assert.Equal(OffReason.PasswordApp, R(n));
    [Theory]
    [InlineData("Bank Leumi - Google Chrome", true)] [InlineData("בנק הפועלים", true)] [InlineData("Сбербанк Онлайн", true)]
    [InlineData("Ma banque - BNP", true)] [InlineData("PayPal: Summary", true)]
    [InlineData("Riverbank walks - Chrome", false)] [InlineData("Inbox - Gmail", false)]
    public void Banking_pages_are_off(string title, bool off) => Assert.Equal(off ? OffReason.Banking : OffReason.None, R("chrome", title: title));
    [Fact] public void User_choice_wins()
    {
        Assert.Equal(OffReason.UserChoice, R("notepad", off: ["Notepad"]));
        Assert.Equal(OffReason.None, R("Bitwarden", on: ["bitwarden"]));
    }
    [Fact] public void Second_click_nearby_and_soon_is_a_double_click()
    {
        var d = new DoubleClickDetector(500, 4, 4);
        Assert.False(d.Down(10, 10, 1000)); Assert.True(d.Down(11, 10, 1300));
        Assert.False(d.Down(11, 10, 1400));   // third click starts over
        Assert.False(d.Down(50, 10, 1500)); Assert.False(d.Down(50, 10, 2100));
        d = new DoubleClickDetector(500, 4, 4);
        Assert.False(d.Down(1, 1, uint.MaxValue - 100)); Assert.True(d.Down(1, 1, 100)); // clock wraps
    }
}
