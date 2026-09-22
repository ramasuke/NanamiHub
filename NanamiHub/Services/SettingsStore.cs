using System.IO;
using System.Text.Json;

namespace NanamiHub.Services;

public static class SettingsStore
{
    public static HubSettings Load()
    {
        try
        {
            if (File.Exists(HubPaths.SettingsFile))
                return JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(HubPaths.SettingsFile)) ?? new HubSettings();
        }
        catch (JsonException)
        {
            // NOTE: 壊れていたら作り直す (元のファイルは .bak に残す)
            File.Copy(HubPaths.SettingsFile, HubPaths.SettingsFile + ".bak", overwrite: true);
        }
        return new HubSettings();
    }

    public static void Save(HubSettings settings)
    {
        Directory.CreateDirectory(HubPaths.SettingsDir);
        var temp = HubPaths.SettingsFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions.Indented));
        File.Move(temp, HubPaths.SettingsFile, overwrite: true);
    }
}
