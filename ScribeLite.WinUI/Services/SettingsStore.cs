using System.Text.Json;

namespace ScribeLite.Services;

public sealed record AppSettings(
    string LanguageTag = "",
    string Mode = "quality",
    string Theme = "Dark",
    bool TipDismissed = false);

public static class SettingsStore
{
    private static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScribeLite");

    private static string FilePath => Path.Combine(Dir, "settings.json");
    private static string LogPath => Path.Combine(Dir, "log.txt");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, Options));
        }
        catch
        {
            // settings are best-effort
        }
    }

    public static void AppendLog(string message)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // Cap the log so a long-lived install can't fill the disk.
            const long maxBytes = 512 * 1024;
            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > maxBytes)
            {
                string tail = File.ReadAllText(LogPath);
                int keep = (int)Math.Min(tail.Length, maxBytes / 2);
                File.WriteAllText(LogPath, tail[^keep..]);
            }
            File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // ignore
        }
    }
}
