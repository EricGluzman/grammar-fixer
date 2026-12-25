using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GrammarFixer.Core;
using Microsoft.Win32;

namespace GrammarFixer;

/// Saved in %APPDATA%\GrammarFixer. Holds choices only, never text the user wrote.
sealed class Settings
{
    public List<string> OffApps { get; set; } = [];
    public List<string> OnApps { get; set; } = [];
    public string HebrewModel { get; set; } = ClaudeHebrewModel.DefaultModel;
    /// Whether Hebrew goes to the online AI. Not chosen yet: only when there is a key.
    public bool? HebrewAi { get; set; }
    public string? ProtectedKey { get; set; }
    public bool FirstRunDone { get; set; }

    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrammarFixer", "settings.json");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// The key is encrypted by Windows for this user account.
    public string? GetKey()
    {
        if (ProtectedKey == null) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return null; }
    }

    public void SetKey(string? key) => ProtectedKey = string.IsNullOrWhiteSpace(key) ? null
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));

    [System.Text.Json.Serialization.JsonIgnore] public bool UsesHebrewAi => ProtectedKey != null && (HebrewAi ?? true);

    public static bool StartsWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("GrammarFixer") != null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("GrammarFixer", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("GrammarFixer", false);
        }
    }
}
