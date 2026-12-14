using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Services.Racka;

namespace Corvida.ViewModels;

/// <summary>Settings shared by every Racka agent of this desktop.</summary>
public partial class RackaSettingsViewModel : ViewModelBase
{
    private readonly IRackaAgentManager _manager;
    private readonly Action _onBack;

    [ObservableProperty] private string _rackaExecutable;
    [ObservableProperty] private string _mcpProjectPath;
    [ObservableProperty] private decimal? _pollIntervalSeconds;
    [ObservableProperty] private decimal? _taskTimeoutMinutes;
    [ObservableProperty] private string? _resolvedRacka;

    public RackaSettingsViewModel(IRackaAgentManager manager, Action onBack)
    {
        _manager = manager;
        _onBack = onBack;
        var settings = manager.Store.Settings;
        _rackaExecutable = settings.RackaExecutable ?? "";
        _mcpProjectPath = settings.McpProjectPath ?? "";
        _pollIntervalSeconds = settings.PollIntervalSeconds;
        _taskTimeoutMinutes = settings.TaskTimeoutMinutes;
        _resolvedRacka = manager.ResolveRackaExecutable();
    }

    public string AgentsFolder => RackaPaths.AgentsRoot;
    public string RuntimeFolder => RackaPaths.RuntimeDir;

    [RelayCommand]
    private void Save()
    {
        _manager.Store.SaveSettings(new RackaSettings
        {
            RackaExecutable = RackaExecutable,
            McpProjectPath = McpProjectPath,
            PollIntervalSeconds = (int)(PollIntervalSeconds ?? 60),
            TaskTimeoutMinutes = (int)(TaskTimeoutMinutes ?? 240),
        });
        _onBack();
    }

    [RelayCommand]
    private void GoBack() => _onBack();
}
