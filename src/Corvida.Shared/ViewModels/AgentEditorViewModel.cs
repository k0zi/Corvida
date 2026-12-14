using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Models;
using Corvida.Services;

namespace Corvida.ViewModels;

public partial class AgentEditorViewModel : ViewModelBase
{
    private readonly IAgentService _agentService;
    private readonly Action<Agent> _onSaved;
    private readonly Action _onBack;
    private readonly Agent _agent;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _personality = string.Empty;
    [ObservableProperty] private string _color = "#4C6EF5";
    [ObservableProperty] private string? _avatarDataUri;
    [ObservableProperty] private bool _isAiAgent;
    [ObservableProperty] private string? _errorMessage;

    /// <summary>The built-in Human member: its name and kind are fixed.</summary>
    public bool IsHuman => ReservedAgents.IsHuman(_agent.Id);
    public bool CanEditIdentity => !IsHuman;

    public IReadOnlyList<string> ColorPalette { get; } = new[]
    {
        "#4C6EF5", "#F03E3E", "#F76707", "#F59F00", "#66A80F",
        "#0CA678", "#0C8599", "#1971C2", "#7048E8", "#AE3EC9",
        "#D6336C", "#495057",
    };

    public AgentEditorViewModel(Agent agent, IAgentService agentService, Action<Agent> onSaved, Action onBack)
    {
        _agent = agent;
        _agentService = agentService;
        _onSaved = onSaved;
        _onBack = onBack;

        Name = agent.Name;
        Description = agent.Description;
        Personality = agent.Personality;
        Color = agent.Color;
        AvatarDataUri = agent.AvatarDataUri;
        IsAiAgent = agent.IsAiAgent;
    }

    [RelayCommand]
    private async Task Save()
    {
        var edited = new Agent
        {
            Id = _agent.Id,
            Name = Name.Trim(),
            Description = Description.Trim(),
            Personality = Personality,
            Color = Color,
            AvatarDataUri = AvatarDataUri,
            IsAiAgent = IsAiAgent,
        };

        // Checked here too so the message appears before a round-trip; the services refuse it either way.
        ErrorMessage = ReservedAgents.Validate(edited);
        if (ErrorMessage is not null) return;

        try
        {
            await _agentService.SaveAgentAsync(edited);
        }
        catch (InvalidOperationException ex)
        {
            ErrorMessage = ex.Message;
            return;
        }

        _agent.Name = edited.Name;
        _agent.Description = edited.Description;
        _agent.Personality = edited.Personality;
        _agent.Color = edited.Color;
        _agent.AvatarDataUri = edited.AvatarDataUri;
        _agent.IsAiAgent = edited.IsAiAgent;
        _onSaved(_agent);
    }

    [RelayCommand]
    private void SelectColor(string hex) => Color = hex;

    [RelayCommand]
    private void GoBack() => _onBack();
}
