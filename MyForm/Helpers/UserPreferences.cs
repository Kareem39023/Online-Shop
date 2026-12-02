using System.Text.Json;
using MyForm.Data;

namespace MyForm.Helpers;

public sealed record UserPreferences(ThemeMode Theme, string Language)
{
    public static UserPreferences Default { get; } = new(ThemeMode.Light, "en");
    private static string PathName => Path.Combine(SqliteDatabase.DataDirectory, "preferences.json");

    public static UserPreferences Load(string? path = null)
    {
        try
        {
            string source = path ?? PathName;
            if (!File.Exists(source)) return Default;
            var loaded = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(source));
            if (loaded is null || loaded.Language is not ("en" or "ar") || !Enum.IsDefined(loaded.Theme)) return Default;
            return loaded;
        }
        catch (Exception ex)
        {
            AppLog.Write(ex, "Loading user preferences");
            return Default;
        }
    }

    public static void Save(ThemeMode theme, string language, string? path = null)
    {
        if (language is not ("en" or "ar")) throw new ArgumentOutOfRangeException(nameof(language));
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        string target = path ?? PathName;
        string? directory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(directory)) throw new ArgumentException("Preference path must include a directory.", nameof(path));
        Directory.CreateDirectory(directory);
        string temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new UserPreferences(theme, language)));
        try { File.Move(temporary, target, overwrite: true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
