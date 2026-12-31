using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CodexProxyLauncher;

// Use the registered desktop application ID instead of running an MSIX payload directly.
static class StoreLaunch
{
    internal static bool IsPackagePath(string path) =>
        Regex.IsMatch(path, @"[\\/]WindowsApps[\\/]OpenAI\.Codex_[^\\/]+[\\/]", RegexOptions.IgnoreCase);

    internal static bool ValidId(string? id) =>
        id != null && Regex.IsMatch(id, @"\AOpenAI\.Codex_2p2nqsd0c76g0![A-Za-z0-9.\-]+\z", RegexOptions.IgnoreCase);

    // Multiple entries (including Skydive) can share ChatGPT.exe.
    internal static string? SelectDesktop(string output)
    {
        string? legacy = null;
        foreach (var line in output.Split('\n', StringSplitOptions.TrimEntries)) {
            var parts = line.Split('|');
            if (parts.Length != 2 || !ValidId(parts[0])) continue;
            bool codex = Regex.IsMatch(parts[1], @"^(app[\\/])?Codex\.exe$", RegexOptions.IgnoreCase);
            if (parts[0].EndsWith("!App", StringComparison.OrdinalIgnoreCase) &&
                (codex || Regex.IsMatch(parts[1], @"^(app[\\/])?ChatGPT\.exe$", RegexOptions.IgnoreCase)))
                return parts[0];
            if (codex && !parts[0].EndsWith("!Skydive", StringComparison.OrdinalIgnoreCase))
                legacy ??= parts[0];
        }
        return legacy;
    }

    internal static async Task<string?> FindId()
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add("""
            [Console]::OutputEncoding = [Text.UTF8Encoding]::new()
            $pkg = Get-AppxPackage -Name OpenAI.Codex | Select-Object -First 1
            if (!$pkg) { exit }
            $prefix = $pkg.PackageFamilyName + '!'
            $apps = (Get-AppxPackageManifest -Package $pkg.PackageFullName).Package.Applications.Application
            foreach ($app in $apps) { $prefix + $app.Id + '|' + $app.Executable }
            Get-StartApps | Where-Object { $_.AppID -like ($prefix + '*') -and $_.Name -eq 'Codex' } |
                ForEach-Object { $_.AppID + '|Codex.exe' }
            """);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12)); }
        catch (TimeoutException) { process.Kill(); return null; }
        var id = SelectDesktop(await output);
        await errors;
        return id;
    }

    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager
    {
        [PreserveSig]
        int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
            [MarshalAs(UnmanagedType.LPWStr)] string? arguments, uint options, out uint pid);
    }

    internal static string Arguments(int port)
    {
        if(port is < 1 or > 65535)throw new ArgumentOutOfRangeException(nameof(port));
        return $"--proxy-server=http://127.0.0.1:{port}";
    }

    internal static void Activate(string id,int port)
    {
        if (!ValidId(id)) throw new ArgumentException("无效的 Codex 应用标识。");
        var type = Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"), true)!;
        var manager = (IApplicationActivationManager)Activator.CreateInstance(type)!;
        try { Marshal.ThrowExceptionForHR(manager.ActivateApplication(id, Arguments(port), 0, out _)); }
        finally { Marshal.ReleaseComObject(manager); }
    }
}
