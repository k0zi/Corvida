using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Corvida.Services;
using Corvida.Services.Racka;
using Material.Icons;

namespace Corvida.ViewModels;

/// <summary>The Racka menu page: the AI agents this desktop runs, their state and their run settings.</summary>
public partial class RackaPageViewModel : PageBase
{
    private readonly IRackaAgentManager _manager;
    private readonly Stack<ViewModelBase> _navStack = new();
    private readonly RackaAgentListViewModel _listVm;

    [ObservableProperty]
    private ViewModelBase _currentViewModel = null!;

    public override string MenuTitle => "Racka";
    public override MaterialIconKind Icon => MaterialIconKind.RobotOutline;
    public override int DisplayOrder => 15;

    public RackaPageViewModel(IRackaAgentManager manager, INotificationService notifications)
    {
        _manager = manager;
        _listVm = new RackaAgentListViewModel(manager, notifications, OpenProfile, OpenLog, OpenSettings);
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
}
