using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace NanamiHub.Services;

public static class MsBuild
{
    static MsBuild() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string? Locate(string configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
            return File.Exists(configuredPath) ? configuredPath : null;

        var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                   "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere))
            return null;

        var psi = new ProcessStartInfo(vswhere)
        {
            RedirectStandardOutput = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild", "-utf8", "-find", @"MSBuild\**\Bin\MSBuild.exe" })
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi);
        if (process == null)
            return null;
        var first = process.StandardOutput.ReadLine();
        process.WaitForExit(5000);
        return !string.IsNullOrWhiteSpace(first) && File.Exists(first) ? first : null;
    }

    /// <summary>MSBuild を走らせ、出力を 1 行ずつ log に流す。戻り値は終了コード</summary>
    public static async Task<int> RunAsync(string msbuild, string target, IEnumerable<string> properties,
                                           Action<string> log, CancellationToken cancellation)
    {
        var psi = new ProcessStartInfo(msbuild)
        {
            RedirectStandardOutput = true,
            RedirectStandardError  = true,
            UseShellExecute        = false,
            CreateNoWindow         = true,
            WorkingDirectory       = Path.GetDirectoryName(target)!,
            // NOTE: MSBuild のコンソール出力は OEM コードページ
            StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
            StandardErrorEncoding  = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
        };
        psi.ArgumentList.Add(target);
        foreach (var property in properties)
            psi.ArgumentList.Add("-p:" + property);
        foreach (var arg in new[] { "-p:Platform=x64", "-p:PreferredToolArchitecture=x64", "-m", "-nologo", "-verbosity:minimal", "-nodeReuse:false" })
            psi.ArgumentList.Add(arg);

        log($"> {Path.GetFileName(msbuild)} {string.Join(' ', psi.ArgumentList)}");
        using var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => { if (e.Data != null) log(e.Data); };
        process.ErrorDataReceived  += (_, e) => { if (e.Data != null) log(e.Data); };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellation);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            log("ビルドを中止しました");
            throw;
        }
        return process.ExitCode;
    }
}
