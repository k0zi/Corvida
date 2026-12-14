using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Corvida.Messages;
using Corvida.Services;
using Corvida.Services.Racka;

namespace Corvida.ViewModels;

public partial class RackaAgentListViewModel : ViewModelBase
{
    private readonly IRackaAgentManager _manager;
    private readonly IAgentService _agents;
    private readonly INotificationService _notifications;
    private readonly Action<RackaAgentSupervisor> _onEditProfile;
    private readonly Action<RackaAgentSupervisor> _onShowLog;
    private readonly Action _onSettings;
    private readonly Action _onNewAgent;
    private readonly Action<RackaAgentSupervisor> _onEditPersonality;
    private readonly DispatcherTimer _timer;

    [ObservableProperty] private ObservableCollection<RackaAgentCardViewModel> _cards = new();
    [ObservableProperty] private bool _hasAgents;
    [ObservableProperty] private string? _rackaPath;
    [ObservableProperty] private bool _rackaMissing;

    /// <summary>A bundled agent (Developer, Code Reviewer, …) is missing from Racka.</summary>
    [ObservableProperty] private bool _canAddBuiltIns;

    public RackaAgentListViewModel(
        IRackaAgentManager manager, IAgentService agents, INotificationService notifications,
        Action<RackaAgentSupervisor> onEditProfile, Action<RackaAgentSupervisor> onShowLog, Action onSettings,
        Action onNewAgent, Action<RackaAgentSupervisor> onEditPersonality)
    {
        _onNewAgent = onNewAgent;
        _onEditPersonality = onEditPersonality;
        _manager = manager;
        _agents = agents;
        _notifications = notifications;
        _onEditProfile = onEditProfile;
        _onShowLog = onShowLog;
        _onSettings = onSettings;

        _manager.SupervisorsChanged += () => Dispatcher.UIThread.Post(Rebuild);
        Rebuild();

        // The supervisors change state on their own threads; the cards copy it on a timer instead of being
        // pushed every log line.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    public void Refresh()
    {
        foreach (var card in Cards) card.Refresh();
    }

    private void Rebuild()
    {
        var supervisors = _manager.Supervisors;
        Cards = new ObservableCollection<RackaAgentCardViewModel>(supervisors.Select(s =>
            Cards.FirstOrDefault(c => c.Supervisor == s) ?? new RackaAgentCardViewModel(s, _manager.Store, _onEditProfile, _onShowLog, _onEditPersonality)));
        HasAgents = Cards.Count > 0;
        RackaPath = _manager.ResolveRackaExecutable();
        RackaMissing = RackaPath is null;
        Refresh();
        _ = RefreshBuiltInsAsync();
    }

    private async Task RefreshBuiltInsAsync()
    {
        try
        {
            CanAddBuiltIns = BuiltInAgentSeeder.CanAddToRacka(await _agents.GetAgentsAsync());
        }
        catch (Exception)
        {
            CanAddBuiltIns = false;     // storage unreachable; the next rebuild asks again
        }
    }

    /// <summary>Makes the bundled agents (Developer, Code Reviewer, …) Racka agents, seeding any that were deleted.</summary>
    [RelayCommand]
    private async Task AddBuiltIns()
    {
        try
        {
            var changed = await BuiltInAgentSeeder.AddToRackaAsync(_agents);
            foreach (var agent in changed) WeakReferenceMessenger.Default.Send(new AgentChangedMessage(agent));
            await _manager.RefreshAgentsAsync();
            Rebuild();
            if (changed.Count > 0)
                _notifications.Success(
                    $"{string.Join(", ", changed.Select(a => a.Name))} can now run here. Add them to a board and start them.",
                    "Built-in Agents Added");
        }
        catch (Exception ex)
        {
            _notifications.Error(ex.Message, "Could Not Add the Built-in Agents");
        }
    }

    [RelayCommand]
    private async Task Reload()
    {
        await _manager.RefreshAgentsAsync();
        Rebuild();
    }

    [RelayCommand]
    private void StartAll()
    {
        if (RackaMissing)
        {
            _notifications.Error("The racka command was not found. Install it on the Settings page (Install tab), or set its path in Racka settings.", "Racka Not Found");
            return;
        }
        foreach (var card in Cards.Where(c => !c.Supervisor.IsRunning)) card.Supervisor.Start();
        Refresh();
    }

    [RelayCommand]
    private async Task StopAll()
    {
        await Task.WhenAll(Cards.Where(c => c.Supervisor.IsRunning).Select(c => c.Supervisor.StopAsync()));
        Refresh();
    }

    [RelayCommand]
    private void OpenSettings() => _onSettings();

    [RelayCommand]
    private void NewAgent() => _onNewAgent();
}

/// <summary>One AI agent on the Racka page.</summary>
public partial class RackaAgentCardViewModel : ViewModelBase
{
    private readonly RackaProfileStore _store;
    private readonly Action<RackaAgentSupervisor> _onEditProfile;
    private readonly Action<RackaAgentSupervisor> _onShowLog;
    private readonly Action<RackaAgentSupervisor> _onEditPersonality;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _colorHex = "#808080";
    [ObservableProperty] private string? _avatarDataUri;
    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private string _stateColor = "#868E96";
    [ObservableProperty] private string? _detail;
    [ObservableProperty] private string _engineText = "";
    [ObservableProperty] private string? _counters;
    [ObservableProperty] private bool _canStart;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canResume;
    [ObservableProperty] private bool _canStop;

    public RackaAgentCardViewModel(
        RackaAgentSupervisor supervisor, RackaProfileStore store,
        Action<RackaAgentSupervisor> onEditProfile, Action<RackaAgentSupervisor> onShowLog,
        Action<RackaAgentSupervisor> onEditPersonality)
    {
        Supervisor = supervisor;
        _onEditPersonality = onEditPersonality;
        _store = store;
        _onEditProfile = onEditProfile;
        _onShowLog = onShowLog;
        Refresh();
    }

    public RackaAgentSupervisor Supervisor { get; }

    public void Refresh()
    {
        var s = Supervisor;
        var agent = s.Agent;
        Name = agent.Name;
        ColorHex = agent.Color;
        AvatarDataUri = agent.AvatarDataUri;

        var task = s.CurrentTaskTitle is null ? null : $"“{s.CurrentTaskTitle}” on {s.CurrentBoardName}";
        (StateText, StateColor, Detail) = s.State switch
        {
            RackaAgentState.Stopped => ("Stopped", "#868E96", (string?)null),
            RackaAgentState.Starting => ("Starting…", "#1971C2", null),
            RackaAgentState.Sleeping => ("Sleeping", "#0C8599", "No task assigned; wakes up when one arrives."),
            RackaAgentState.Working when s.IsPaused => ("Pausing", "#F59F00", "Finishing " + task + ", then takes no new task."),
            RackaAgentState.Working => ("Working", "#66A80F", task),
            RackaAgentState.Paused => ("Paused", "#F59F00", "Takes no new task until resumed."),
            RackaAgentState.Stopping => ("Stopping…", "#868E96", null),
            RackaAgentState.Error => ("Error", "#F03E3E", s.LastError),
            _ => (s.State.ToString(), "#868E96", null),
        };

        var profile = _store.GetOrCreate(agent);
        EngineText = string.IsNullOrWhiteSpace(profile.Model) ? profile.Engine : $"{profile.Engine} · {profile.Model}";
        Counters = s.IsRunning && s.LastStatus is { } status
            ? $"{status.CompletedTasks} done · {status.FailedTasks} failed"
            : null;

        var running = s.IsRunning;
        CanStart = !running;
        CanStop = running;
        CanPause = running && !s.IsPaused;
        CanResume = running && s.IsPaused;
    }

    [RelayCommand]
    private void Start()
    {
        Supervisor.Start();
        Refresh();
    }

    [RelayCommand]
    private void Pause()
    {
        Supervisor.Pause();
        Refresh();
    }

    [RelayCommand]
    private void Resume()
    {
        Supervisor.Resume();
        Refresh();
    }

    [RelayCommand]
    private async Task Stop()
    {
        var stopping = Supervisor.StopAsync();
        Refresh();
        await stopping;
        Refresh();
    }

    [RelayCommand]
    private void EditProfile() => _onEditProfile(Supervisor);

    [RelayCommand]
    private void ShowLog() => _onShowLog(Supervisor);

    [RelayCommand]
    private void EditPersonality() => _onEditPersonality(Supervisor);
}
