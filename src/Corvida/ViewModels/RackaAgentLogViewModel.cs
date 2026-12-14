using System;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Services.Racka;

namespace Corvida.ViewModels;

/// <summary>The last lines a Racka agent wrote, refreshed while the view is open.</summary>
public partial class RackaAgentLogViewModel : ViewModelBase, IDisposable
{
    private readonly RackaAgentSupervisor _supervisor;
    private readonly Action _onBack;
    private readonly DispatcherTimer _timer;
    private int _lastCount = -1;
    private string? _lastLine;

    [ObservableProperty] private string _text = "";

    public RackaAgentLogViewModel(RackaAgentSupervisor supervisor, Action onBack)
    {
        _supervisor = supervisor;
        _onBack = onBack;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    public string AgentName => _supervisor.Agent.Name;

    private void Refresh()
    {
        var lines = _supervisor.LogLines;
        var last = lines.Count == 0 ? null : lines[^1];
        if (lines.Count == _lastCount && last == _lastLine) return;
        _lastCount = lines.Count;
        _lastLine = last;
        Text = lines.Count == 0 ? "(nothing logged yet)" : string.Join('\n', lines);
    }

    [RelayCommand]
    private void GoBack() => _onBack();

    public void Dispose() => _timer.Stop();
}
