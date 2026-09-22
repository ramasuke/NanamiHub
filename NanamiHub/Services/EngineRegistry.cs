using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NanamiHub.Services;

public sealed class EngineRegistry
{
    private readonly HubSettings _settings;

    public EngineRegistry(HubSettings settings) => _settings = settings;

    public IReadOnlyList<EngineInstall> All()
    {
        var engines = new List<EngineInstall>();
        if (Directory.Exists(HubPaths.EnginesDir))
        {
            foreach (var dir in Directory.EnumerateDirectories(HubPaths.EnginesDir))
            {
                var version = ReadVersion(dir);
                if (version != null)
                    engines.Add(new EngineInstall { Version = version, Path = HubPaths.WithTrailingSlash(dir), Kind = EngineKind.Installed });
            }
        }
        foreach (var dir in _settings.SourceEngines.Where(IsSourceEngine))
            engines.Add(new EngineInstall { Version = "source", Path = HubPaths.WithTrailingSlash(dir), Kind = EngineKind.Source });

        return engines.OrderBy(e => e.Kind).ThenByDescending(e => e.Version, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>ProjectInfo のバージョン、なければ EnginePath.props のパスからエンジンを探す</summary>
    public EngineInstall? Resolve(string projectDir, ProjectInfo? info)
    {
        var engines = All();
        if (info != null && info.EngineVersion != "source")
        {
            var byVersion = engines.FirstOrDefault(e => e.Kind == EngineKind.Installed && e.Version == info.EngineVersion);
            if (byVersion != null)
                return byVersion;
        }
        var fromProps = ProjectService.ReadEngineDir(projectDir);
        if (fromProps != null && Directory.Exists(fromProps))
        {
            return engines.FirstOrDefault(e => HubPaths.SamePath(e.Path, fromProps))
                   ?? new EngineInstall { Version = ReadVersion(fromProps) ?? "source", Path = HubPaths.WithTrailingSlash(fromProps),
                                          Kind = IsSourceEngine(fromProps) ? EngineKind.Source : EngineKind.Installed };
        }
        return null;
    }

    public static bool IsSourceEngine(string dir) =>
        File.Exists(Path.Combine(dir, "NanamiEngineLib.vcxproj")) && File.Exists(Path.Combine(dir, "NanamiEngine.props"));

    public static string? ReadVersion(string dir)
    {
        var path = Path.Combine(dir, "engine.json");
        if (!File.Exists(path))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void AddSourceEngine(string dir)
    {
        if (!IsSourceEngine(dir))
            throw new InvalidOperationException("NanamiEngineLib.vcxproj と NanamiEngine.props があるフォルダ (エンジンのリポジトリ) を選んでください");
        if (!_settings.SourceEngines.Any(d => HubPaths.SamePath(d, dir)))
            _settings.SourceEngines.Add(Path.GetFullPath(dir));
    }

    public void RemoveSourceEngine(EngineInstall engine) =>
        _settings.SourceEngines.RemoveAll(d => HubPaths.SamePath(d, engine.Path));

    /// <summary>tools.engine_dist で作ったフォルダか zip をインストールする</summary>
    public EngineInstall Install(string folderOrZip)
    {
        string? tempDir = null;
        var sourceDir = folderOrZip;
        try
        {
            if (File.Exists(folderOrZip) && Path.GetExtension(folderOrZip).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                tempDir = Path.Combine(Path.GetTempPath(), "NanamiHub-" + Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(folderOrZip, tempDir);
                sourceDir = tempDir;
            }

            var version = ReadVersion(sourceDir)
                          ?? throw new InvalidOperationException("engine.json が見つかりません。tools.engine_dist で作ったフォルダか zip を選んでください");
            if (!Regex.IsMatch(version, @"^[0-9A-Za-z._-]+$"))
                throw new InvalidOperationException($"バージョン名に使えない文字があります: {version}");

            var target = Path.Combine(HubPaths.EnginesDir, version);
            if (Directory.Exists(target))
                throw new InvalidOperationException($"エンジン {version} は既にインストールされています");

            CopyDirectory(sourceDir, target);
            return new EngineInstall { Version = version, Path = HubPaths.WithTrailingSlash(target), Kind = EngineKind.Installed };
        }
        finally
        {
            if (tempDir != null && Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    public static void Uninstall(EngineInstall engine)
    {
        if (engine.Kind != EngineKind.Installed)
            throw new InvalidOperationException("ソースのエンジンは一覧から外すだけで、削除はしません");
        // WARNING: Engines フォルダの外は絶対に消さない
        var full = Path.GetFullPath(engine.Path);
        if (!full.StartsWith(HubPaths.WithTrailingSlash(Path.GetFullPath(HubPaths.EnginesDir)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Engines フォルダの外にあるため削除しません: {full}");
        Directory.Delete(full, recursive: true);
    }

    public static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(destination, Path.GetRelativePath(source, file)));
    }
}
