using System.IO;

namespace NanamiHub.Services;

public static class HubPaths
{
    public static string SettingsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NanamiHub");

    public static string SettingsFile => Path.Combine(SettingsDir, "settings.json");

    public static string EnginesDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NanamiHub", "Engines");

    public static string WithTrailingSlash(string path) =>
        path.EndsWith('\\') || path.EndsWith('/') ? path : path + "\\";

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
