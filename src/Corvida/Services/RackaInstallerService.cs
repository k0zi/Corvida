using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Corvida.Services.Racka;

namespace Corvida.Services;

/// <summary>
/// <c>dotnet tool install|update|uninstall -g Racka</c>. A global tool lands in <c>~/.dotnet/tools</c>, which
/// <see cref="RackaAgentManager.ResolveRackaExecutable"/> searches even when a desktop session's PATH lacks it.
/// It needs the .NET SDK; the packaged Corvida is self-contained and does not bring one.
/// </summary>
public sealed class RackaInstallerService(IRackaAgentManager manager) : IRackaInstallerService
{
    private const string PackageId = "Racka";

    public async Task<RackaToolStatus> GetStatusAsync(bool checkLatest)
    {
        var dotnet = FindDotnet();
        if (dotnet is null)
            return new RackaToolStatus(null, null, null, manager.ResolveRackaExecutable());

        var list = await ProcessRunner.RunAsync(dotnet, ["tool", "list", "-g"]);
        var installed = list.Succeeded ? FindRow(list.StdOut, column: 1) : null;

        string? latest = null;
        if (checkLatest)
        {
            var search = await ProcessRunner.RunAsync(dotnet, ["tool", "search", PackageId, "--take", "5"]);
            latest = search.Succeeded ? FindRow(search.StdOut, column: 1) : null;
        }

        return new RackaToolStatus(dotnet, installed, latest, manager.ResolveRackaExecutable());
    }

    public async Task<ProcessResult> InstallOrUpdateAsync()
    {
        var dotnet = FindDotnet() ?? throw new InvalidOperationException(NoSdk);
        var installed = (await GetStatusAsync(checkLatest: false)).IsInstalled;
        var result = await ProcessRunner.RunAsync(dotnet, ["tool", installed ? "update" : "install", "-g", PackageId]);
        manager.NotifyRackaChanged();
        return result;
    }

    public async Task<ProcessResult> UninstallAsync()
    {
        var dotnet = FindDotnet() ?? throw new InvalidOperationException(NoSdk);
        // The running agents are this tool's processes: end them first. They start again once it is back.
        await manager.StopAllAsync();
        var result = await ProcessRunner.RunAsync(dotnet, ["tool", "uninstall", "-g", PackageId]);
        manager.NotifyRackaChanged();
        return result;
    }

    private const string NoSdk = "The .NET SDK was not found. Install the .NET 10 SDK to install Racka.";

    // Both `tool list` and `tool search` print a table: a header, a dashed rule, then one row per package with
    // the package id first.
    private static string? FindRow(string output, int column)
    {
        var row = output.Split('\n')
            .SkipWhile(l => !l.TrimStart().StartsWith("---", StringComparison.Ordinal))
            .Skip(1)
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .FirstOrDefault(cells => cells.Length > column &&
                                     string.Equals(cells[0], PackageId, StringComparison.OrdinalIgnoreCase));
        return row?[column];
    }

    // A desktop session does not always have the SDK on PATH; look where the installers put it.
    private static string? FindDotnet()
    {
        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name))
            .Concat(new[]
            {
                Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } root ? Path.Combine(root, name) : null,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", name),
                "/usr/share/dotnet/" + name,
                "/usr/lib/dotnet/" + name,
                "/usr/local/share/dotnet/" + name,
            }.OfType<string>());
        return candidates.FirstOrDefault(File.Exists);
    }
}
