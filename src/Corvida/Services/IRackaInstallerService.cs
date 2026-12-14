using System.Threading.Tasks;

namespace Corvida.Services;

/// <param name="DotnetPath">The <c>dotnet</c> command, or null when no .NET SDK was found.</param>
/// <param name="InstalledVersion">Version of the Racka global tool, or null when it is not installed.</param>
/// <param name="LatestVersion">Newest version on nuget.org, when it was asked for and could be read.</param>
/// <param name="ExecutablePath">The <c>racka</c> the Racka page will start (global tool, PATH or the path set there).</param>
public sealed record RackaToolStatus(string? DotnetPath, string? InstalledVersion, string? LatestVersion, string? ExecutablePath)
{
    public bool IsInstalled => InstalledVersion is not null;

    public bool UpdateAvailable =>
        InstalledVersion is not null && LatestVersion is not null &&
        System.Version.TryParse(InstalledVersion, out var installed) &&
        System.Version.TryParse(LatestVersion, out var latest) && latest > installed;
}

/// <summary>Installs Racka, which runs the AI agents of the Racka page, as a .NET global tool from nuget.org.</summary>
public interface IRackaInstallerService
{
    /// <param name="checkLatest">Also ask nuget.org for the newest version (a network call).</param>
    Task<RackaToolStatus> GetStatusAsync(bool checkLatest);

    /// <summary>Installs the tool, or updates it when it is already installed.</summary>
    Task<ProcessResult> InstallOrUpdateAsync();

    Task<ProcessResult> UninstallAsync();
}
