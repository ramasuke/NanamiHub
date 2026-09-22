using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NanamiHub.Services;

public sealed class ProjectService
{
    public const string EnginePathProps = "EnginePath.props";
    private static readonly XNamespace MsBuildNs = "http://schemas.microsoft.com/developer/msbuild/2003";
    private static readonly string[] TextExtensions = { ".sln", ".vcxproj", ".props", ".json", ".txt", ".filters" };

    private readonly HubSettings    _settings;
    private readonly EngineRegistry _engines;

    public ProjectService(HubSettings settings, EngineRegistry engines)
    {
        _settings = settings;
        _engines  = engines;
    }

    public static bool IsValidProjectName(string name) => Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]{0,63}$");

    /// <summary>エンジンのリポジトリそのもの (エンジンをソースからビルドするプロジェクト)</summary>
    public static bool IsSourceProject(string projectDir) => EngineRegistry.IsSourceEngine(projectDir);

    public static bool LooksLikeProject(string dir) =>
        Directory.Exists(Path.Combine(dir, "ProjectConfig")) || Directory.EnumerateFiles(dir, "*.sln").Any();

    public static string? FindSolution(string projectDir)
    {
        var solutions = Directory.EnumerateFiles(projectDir, "*.sln").ToList();
        return solutions.Count == 1 ? solutions[0] : null;
    }

    public string? FindEditorExe(string projectDir)
    {
        var dir = Path.Combine(projectDir, "x64", _settings.EditorConfiguration);
        if (!Directory.Exists(dir))
            return null;
        return new DirectoryInfo(dir).EnumerateFiles("*.exe").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    public void Refresh(ProjectEntry entry)
    {
        entry.Exists = Directory.Exists(entry.Path);
        var info = entry.Exists ? ProjectInfo.TryLoad(entry.Path) : null;
        entry.Name = info?.Name is { Length: > 0 } name ? name : Path.GetFileName(entry.Path.TrimEnd('\\'));
        if (!entry.Exists)
            entry.EngineLabel = "(フォルダがありません)";
        else if (IsSourceProject(entry.Path))
            entry.EngineLabel = "source (このリポジトリ)";
        else
            entry.EngineLabel = _engines.Resolve(entry.Path, info)?.Label ?? $"{info?.EngineVersion} (未インストール)";
    }

    public ProjectEntry AddExisting(string dir)
    {
        dir = Path.GetFullPath(dir);
        if (!LooksLikeProject(dir))
            throw new InvalidOperationException("ProjectConfig フォルダか .sln があるフォルダを選んでください");
        var entry = _settings.Projects.FirstOrDefault(p => HubPaths.SamePath(p.Path, dir));
        if (entry == null)
        {
            entry = new ProjectEntry { Path = dir };
            _settings.Projects.Add(entry);
        }
        Refresh(entry);
        return entry;
    }

    public ProjectEntry Create(string name, string location, EngineInstall engine)
    {
        if (!IsValidProjectName(name))
            throw new InvalidOperationException("プロジェクト名は英字か _ で始まる英数字と _ だけにしてください (最大 64 文字)");
        if (!Directory.Exists(engine.TemplateDir))
            throw new InvalidOperationException($"テンプレートが見つかりません: {engine.TemplateDir}");

        var projectDir = Path.Combine(location, name);
        if (Directory.Exists(projectDir) && Directory.EnumerateFileSystemEntries(projectDir).Any())
            throw new InvalidOperationException($"フォルダが空ではありません: {projectDir}");

        var tokens = new Dictionary<string, string>
        {
            ["__PROJECT_GUID__"]   = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}",
            ["__SOLUTION_GUID__"]  = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}",
            ["__ENGINE_DIR__"]     = HubPaths.WithTrailingSlash(engine.Path),
            ["__ENGINE_VERSION__"] = engine.Version,
            ["__PROJECT__"]        = name,
        };

        foreach (var source in Directory.EnumerateFiles(engine.TemplateDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(engine.TemplateDir, source).Replace("__PROJECT__", name);
            if (relative.Equals("gitignore.txt", StringComparison.OrdinalIgnoreCase))
                relative = ".gitignore";
            var target = Path.Combine(projectDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);

            if (TextExtensions.Contains(Path.GetExtension(source).ToLowerInvariant()))
            {
                var bytes   = File.ReadAllBytes(source);
                var hasBom  = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                var text    = new UTF8Encoding(false).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
                foreach (var (token, value) in tokens)
                    text = text.Replace(token, value);
                File.WriteAllText(target, text, new UTF8Encoding(hasBom));
            }
            else
            {
                File.Copy(source, target);
            }
        }

        return AddExisting(projectDir);
    }

    public static string? ReadEngineDir(string projectDir)
    {
        var path = Path.Combine(projectDir, EnginePathProps);
        if (!File.Exists(path))
            return null;
        try
        {
            return XDocument.Load(path).Descendants(MsBuildNs + "NanamiEngineDir").FirstOrDefault()?.Value;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    public static void WriteEngineDir(string projectDir, EngineInstall engine)
    {
        var path = Path.Combine(projectDir, EnginePathProps);
        var doc = new XDocument(
            new XElement(MsBuildNs + "Project",
                new XElement(MsBuildNs + "PropertyGroup",
                    new XElement(MsBuildNs + "NanamiEngineDir", HubPaths.WithTrailingSlash(engine.Path)))));
        using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            doc.Save(writer);

        var info = ProjectInfo.TryLoad(projectDir) ?? new ProjectInfo { Name = Path.GetFileName(projectDir.TrimEnd('\\')) };
        info.EngineVersion = engine.Version;
        info.Save(projectDir);
    }

    /// <summary>エディタ exe をビルドする。エンジンの lib が無ければ (ソースのエンジンなら) 先に lib をビルドする</summary>
    public async Task<bool> BuildEditorAsync(ProjectEntry project, Action<string> log, CancellationToken cancellation)
    {
        var msbuild = MsBuild.Locate(_settings.MsBuildPath)
                      ?? throw new InvalidOperationException("MSBuild が見つかりません。設定で MSBuild.exe のパスを指定してください");
        var solution = FindSolution(project.Path)
                       ?? throw new InvalidOperationException($"{project.Path} に .sln がちょうど 1 つある必要があります");
        var configuration = _settings.EditorConfiguration;

        if (!IsSourceProject(project.Path))
        {
            var engine = _engines.Resolve(project.Path, ProjectInfo.TryLoad(project.Path))
                         ?? throw new InvalidOperationException("このプロジェクトのエンジンがインストールされていません");
            if (!File.Exists(engine.LibPath("Editor", configuration)))
            {
                if (engine.Kind != EngineKind.Source)
                    throw new InvalidOperationException($"エンジンに Editor|{configuration} の lib がありません: {engine.LibPath("Editor", configuration)}");
                log($"エンジンの lib (Editor|{configuration}) をビルドします");
                var libExit = await MsBuild.RunAsync(msbuild, Path.Combine(engine.Path, "NanamiEngineLib.vcxproj"),
                    new[] { $"Configuration={configuration}", "NanamiApplicationMode=Editor" }, log, cancellation);
                if (libExit != 0)
                    return false;
            }
        }

        var exit = await MsBuild.RunAsync(msbuild, solution,
            new[] { $"Configuration={configuration}", "NanamiApplicationMode=Editor" }, log, cancellation);
        return exit == 0;
    }

    public void LaunchEditor(ProjectEntry project)
    {
        var exe = FindEditorExe(project.Path)
                  ?? throw new InvalidOperationException($"エディタの exe がありません (x64\\{_settings.EditorConfiguration})。先にビルドしてください");
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute  = false,
            WorkingDirectory = project.Path,
        };
        psi.ArgumentList.Add("-project");
        psi.ArgumentList.Add(project.Path);
        Process.Start(psi);

        project.LastOpened = DateTime.Now;
    }
}
