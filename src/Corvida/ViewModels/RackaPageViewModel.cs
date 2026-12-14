using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Corvida.Services;
using Corvida.Services.Racka;
using Corvida.Views.Dialogs;
using Material.Icons;

namespace Corvida.ViewModels;

/// <summary>The Racka menu page: the AI agents this desktop runs, their state and their run settings.</summary>
public partial class RackaPageViewModel : PageBase
{
    private readonly IRackaAgentManager _manager;
    private readonly IAgentService _agents;
    private readonly IBoardService _boards;
    private readonly IDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly Stack<ViewModelBase> _navStack = new();
    private readonly RackaAgentListViewModel _listVm;

    [ObservableProperty]
    private ViewModelBase _currentViewModel = null!;

    public override string MenuTitle => "Racka";
    public override MaterialIconKind Icon => MaterialIconKind.RobotOutline;
    public override int DisplayOrder => 15;

    public RackaPageViewModel(
        IRackaAgentManager manager, IAgentService agents, IBoardService boards, IDialogService dialogs,
        INotificationService notifications)
    {
        _manager = manager;
        _agents = agents;
        _boards = boards;
        _dialogs = dialogs;
        _notifications = notifications;
        _listVm = new RackaAgentListViewModel(manager, agents, notifications, OpenProfile, OpenLog, OpenSettings,
            () => _ = OpenBuilderAsync(null), s => _ = OpenBuilderAsync(s));
        _navStack.Push(_listVm);
        CurrentViewModel = _listVm;
    }

    private void NavigateTo(ViewModelBase vm)
    {
        _navStack.Push(vm);
        CurrentViewModel = vm;
    }

    private void GoBack()
    {
        if (_navStack.Count <= 1) return;
        if (_navStack.Pop() is System.IDisposable disposable) disposable.Dispose();
        CurrentViewModel = _navStack.Peek();
        _listVm.Refresh();
    }

    private void OpenProfile(RackaAgentSupervisor supervisor) =>
        NavigateTo(new RackaAgentProfileViewModel(supervisor, _manager.Store, GoBack));

    private void OpenLog(RackaAgentSupervisor supervisor) =>
        NavigateTo(new RackaAgentLogViewModel(supervisor, GoBack));

    private void OpenSettings() =>
        NavigateTo(new RackaSettingsViewModel(_manager, GoBack));

    /// <summary>The agent builder dialog: a new agent, or the one <paramref name="supervisor"/> runs.</summary>
    private async Task OpenBuilderAsync(RackaAgentSupervisor? supervisor)
    {
        RackaAgentBuilderViewModel builder;
        try
        {
            // Edit the stored agent, not the supervisor's copy, which is only refreshed on change events.
            var agent = supervisor is null ? null : await _agents.GetAgentAsync(supervisor.AgentId) ?? supervisor.Agent;
            builder = agent is null
                ? await RackaAgentBuilderViewModel.ForNewAsync(_agents, _boards, _manager, _notifications)
                : await RackaAgentBuilderViewModel.ForExistingAsync(agent, _agents, _boards, _manager, _notifications);
        }
        catch (Exception ex)
        {
            _notifications.Error(ex.Message, "Could Not Open the Agent Builder");
            return;
        }

        var saved = await _dialogs.ShowCustomAsync(builder.Title, complete => new RackaAgentBuilderDialog(builder, complete), false);
        if (saved) _listVm.Refresh();
    }
}
