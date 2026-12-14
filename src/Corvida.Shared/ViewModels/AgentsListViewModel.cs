using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Corvida.Messages;
using Corvida.Models;
using Corvida.Services;

namespace Corvida.ViewModels;

public partial class AgentsListViewModel : ViewModelBase
{
    private readonly IAgentService _agentService;
    private readonly IDialogService _dialogService;
    private readonly INotificationService _notifications;
    private readonly Action<Agent> _onEditAgent;

    [ObservableProperty]
    private ObservableCollection<Agent> _agents = new();

    public AgentsListViewModel(IAgentService agentService, IDialogService dialogService, INotificationService notifications, Action<Agent> onEditAgent)
    {
        _agentService = agentService;
        _dialogService = dialogService;
        _notifications = notifications;
        _onEditAgent = onEditAgent;
    }

    public async Task LoadAsync()
    {
        var agents = await _agentService.GetAgentsAsync();
        // The Human first: it is on every board, and the others follow in the order they were stored.
        Agents = new ObservableCollection<Agent>(agents.OrderBy(a => !ReservedAgents.IsHuman(a.Id)));
    }

    [RelayCommand]
    private async Task AddAgent()
    {
        var name = await _dialogService.ShowInputDialogAsync("Add Agent", "Name:", "e.g. Ada");
        if (name is null) return;

        Agent agent;
        try
        {
            agent = await _agentService.CreateAgentAsync(name);
        }
        catch (InvalidOperationException ex)
        {
            await _dialogService.ShowMessageAsync("Cannot Add Agent", ex.Message);
            return;
        }
        Agents.Add(agent);
        _onEditAgent(agent);
    }

    [RelayCommand]
    private void EditAgent(Agent agent) => _onEditAgent(agent);

    [RelayCommand]
    private async Task DeleteAgent(Agent agent)
    {
        var confirmed = await _dialogService.ShowConfirmDialogAsync(
            "Delete Agent",
            $"Permanently delete agent '{agent.Name}'? They will be removed from every board's " +
            "membership. This cannot be undone.");
        if (!confirmed) return;

        try
        {
            await _agentService.DeleteAgentAsync(agent.Id);
            Agents.Remove(agent);
            WeakReferenceMessenger.Default.Send(new AgentDeletedMessage(agent.Id));
            _notifications.Success($"Agent '{agent.Name}' was deleted.");
        }
        catch (InvalidOperationException ex)
        {
            _notifications.Error(ex.Message, "Cannot Delete Agent");
        }
    }
}
