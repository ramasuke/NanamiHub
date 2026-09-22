using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanamiHub;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>ProjectConfig/ProjectInfo.json</summary>
public sealed class ProjectInfo
{
    public const string RelativePath = @"ProjectConfig\ProjectInfo.json";

    [JsonPropertyName("name")]          public string Name          { get; set; } = "";
    [JsonPropertyName("engineVersion")] public string EngineVersion { get; set; } = "";

    public static ProjectInfo? TryLoad(string projectDir)
    {
        var path = Path.Combine(projectDir, RelativePath);
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<ProjectInfo>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save(string projectDir)
    {
        var path = Path.Combine(projectDir, RelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions.Indented) + "\n");
    }
}

public sealed class ProjectEntry : ObservableObject
{
    private string _name = "";
    private string _engineLabel = "";
    private DateTime? _lastOpened;
    private bool _exists = true;

    public string Path { get; set; } = "";
    public DateTime? LastOpened { get => _lastOpened; set { Set(ref _lastOpened, value); Notify(nameof(LastOpenedLabel)); } }

    [JsonIgnore] public string Name        { get => _name;        set => Set(ref _name, value); }
    [JsonIgnore] public string EngineLabel { get => _engineLabel; set => Set(ref _engineLabel, value); }
    [JsonIgnore] public bool   Exists      { get => _exists;      set => Set(ref _exists, value); }
    [JsonIgnore] public string LastOpenedLabel => LastOpened?.ToString("yyyy/MM/dd HH:mm") ?? "-";
}

public enum EngineKind
{
    Installed,
    Source,
}

public sealed class EngineInstall
{
    public string     Version { get; init; } = "";
    public string     Path    { get; init; } = "";
    public EngineKind Kind    { get; init; }

    public string KindLabel => Kind == EngineKind.Installed ? "インストール済み" : "ソース";
    public string Label     => Kind == EngineKind.Installed ? Version : $"source ({System.IO.Path.GetFileName(Path.TrimEnd('\\'))})";

    public string TemplateDir => Kind == EngineKind.Installed
        ? System.IO.Path.Combine(Path, "Template")
        : System.IO.Path.Combine(Path, "tools", "engine_dist", "template");

    public string LibPath(string mode, string configuration) =>
        System.IO.Path.Combine(Path, "lib", mode, configuration, "NanamiEngine.lib");
}

public sealed class HubSettings
{
    public List<ProjectEntry> Projects      { get; set; } = new();
    public List<string>       SourceEngines { get; set; } = new();
    /// <summary>空なら vswhere で探す</summary>
    public string             MsBuildPath   { get; set; } = "";
    /// <summary>エディタとして起動する exe の構成 (Debug / Release)</summary>
    public string             EditorConfiguration { get; set; } = "Debug";
}

public static class JsonOptions
{
    public static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
