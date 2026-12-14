using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Services;

namespace Corvida.ViewModels;

/// <summary>The "Racka" card on the Settings page's Install tab: the tool that runs the AI agents.</summary>
public partial class SettingsViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRackaInstalled), nameof(IsDotnetMissing), nameof(RackaInstallLabel))]
    private RackaToolStatus? _rackaStatus;

    [ObservableProperty] private string _rackaStatusText = "Checking…";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRackaIdle))]
    [NotifyCanExecuteChangedFor(nameof(InstallRackaCommand), nameof(UninstallRackaCommand), nameof(RefreshRackaStatusCommand))]
    private bool _rackaBusy;

    public bool IsRackaIdle => !RackaBusy;
    public bool IsRackaInstalled => RackaStatus?.IsInstalled == true;
    public bool IsDotnetMissing => RackaStatus is { DotnetPath: null };

    public string RackaInstallLabel => RackaStatus switch
    {
        { UpdateAvailable: true } s => $"Update to {s.LatestVersion}",
        { IsInstalled: true } => "Check for update",
        _ => "Install",
    };

    private bool CanRunRackaCommand() => !RackaBusy;

    /// <summary>Re-reads the installed version and asks nuget.org for the newest one.</summary>
    [RelayCommand(CanExecute = nameof(CanRunRackaCommand))]
    private Task RefreshRackaStatusAsync() => LoadRackaStatusAsync(checkLatest: true);

    // At startup only the local state: no network call until the user asks for it.
    private async Task LoadRackaStatusAsync(bool checkLatest)
    {
        try
        {
            RackaStatus = await _rackaInstaller.GetStatusAsync(checkLatest);
            RackaStatusText = DescribeRacka(RackaStatus, checkLatest);
        }
        catch (Exception ex)
        {
            RackaStatusText = ex.Message;
        }
    }

    private static string DescribeRacka(RackaToolStatus status, bool checkedLatest)
    {
        if (status.DotnetPath is null)
            return status.ExecutablePath is null
                ? "Not installed, and the .NET SDK needed to install it was not found."
                : $"Using {status.ExecutablePath}. The .NET SDK was not found, so it cannot be installed or updated from here.";
        if (!status.IsInstalled)
            return status.ExecutablePath is null
                ? "Not installed."
                : $"Not installed as a global tool; the Racka page uses {status.ExecutablePath}.";

        var latest = status.UpdateAvailable ? $" Version {status.LatestVersion} is available."
            : checkedLatest && status.LatestVersion is not null ? " This is the newest version." : "";
        return $"Racka {status.InstalledVersion} is installed ({status.ExecutablePath ?? "global tool"}).{latest}";
    }

    [RelayCommand(CanExecute = nameof(CanRunRackaCommand))]
    private async Task InstallRackaAsync()
    {
        // Installed and not known to be outdated: the button means "check", so look first.
        if (RackaStatus is { IsInstalled: true, UpdateAvailable: false })
        {
            RackaBusy = true;
            try { await LoadRackaStatusAsync(checkLatest: true); }
            finally { RackaBusy = false; }
            if (RackaStatus is not { UpdateAvailable: true }) return;
        }

        var updating = RackaStatus?.IsInstalled == true;
        RackaBusy = true;
        RackaStatusText = updating ? "Updating Racka…" : "Installing Racka from nuget.org…";
        try
        {
            var result = await _rackaInstaller.InstallOrUpdateAsync();
            if (result.Succeeded)
                _notifications.Success(updating
                    ? "Racka was updated. Restart running agents to use the new version."
                    : "Racka was installed. Start the AI agents on the Racka page.");
            else
                _notifications.Error(result.Error, updating ? "Could Not Update Racka" : "Could Not Install Racka");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex.Message, "Could Not Install Racka");
        }
        finally
        {
            RackaBusy = false;
        }
        await LoadRackaStatusAsync(checkLatest: false);
    }

    [RelayCommand(CanExecute = nameof(CanRunRackaCommand))]
    private async Task UninstallRackaAsync()
    {
        var confirmed = await _dialogService.ShowConfirmDialogAsync(
            "Uninstall Racka",
            "Uninstall the Racka tool? Running AI agents are stopped first. Their memory and settings are kept.");
        if (!confirmed) return;

        RackaBusy = true;
        RackaStatusText = "Uninstalling Racka…";
        try
        {
            var result = await _rackaInstaller.UninstallAsync();
            if (result.Succeeded) _notifications.Success("Racka was uninstalled.");
            else _notifications.Error(result.Error, "Could Not Uninstall Racka");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex.Message, "Could Not Uninstall Racka");
        }
        finally
        {
            RackaBusy = false;
        }
        await LoadRackaStatusAsync(checkLatest: false);
    }
}
