using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Corvida.Messages;
using Corvida.Models;
using Corvida.Services;
using Corvida.Services.Racka;

namespace Corvida.ViewModels;

/// <summary>A labelled option of a combo box; the instances are shared, so selection compares by reference.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

public partial class TraitOptionViewModel(SoulTrait trait) : ObservableObject
{
    public SoulTrait Trait { get; } = trait;
    public string Label => Trait.Label;
    public string Sentence => Trait.Sentence;
    [ObservableProperty] private bool _isChecked;
}

public partial class BoardOptionViewModel(Board board, bool isMember) : ObservableObject
{
    public Board Board { get; } = board;
    public string Name => Board.Name;
    public bool WasMember { get; } = isMember;
    [ObservableProperty] private bool _isMember = isMember;
}

/// <summary>
/// The Racka page's agent builder: an AI agent's identity, a personality put together from a form
/// (<see cref="AgentSoul"/>) with a live, editable preview, how this desktop runs it and which boards it belongs to.
/// Creates a new agent or edits an existing one.
/// </summary>
public partial class RackaAgentBuilderViewModel : ViewModelBase
{
    private readonly IAgentService _agents;
    private readonly IBoardService _boards;
    private readonly IRackaAgentManager _manager;
    private readonly INotificationService _notifications;
    private readonly Agent? _existing;
    private bool _composing;
    private bool _loading = true;

    // Form fields whose change rebuilds the soul.
    private static readonly HashSet<string> SoulInputs =
    [
        nameof(Name), nameof(Role), nameof(Mission), nameof(SelectedTone), nameof(SelectedVerbosity),
        nameof(SelectedLanguage), nameof(ExtraTraitsText), nameof(ExtraStyleText), nameof(ExpertiseText),
        nameof(RulesText), nameof(CollaborationText), nameof(NotesText),
    ];

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _color;

    [ObservableProperty] private SoulTemplate _selectedTemplate;
    [ObservableProperty] private string _role = "";
    [ObservableProperty] private string _mission = "";
    [ObservableProperty] private Choice<SoulTone> _selectedTone;
    [ObservableProperty] private Choice<SoulVerbosity> _selectedVerbosity;
    [ObservableProperty] private Choice<SoulLanguage> _selectedLanguage;
    [ObservableProperty] private string _extraTraitsText = "";
    [ObservableProperty] private string _extraStyleText = "";
    [ObservableProperty] private string _expertiseText = "";
    [ObservableProperty] private string _rulesText = "";
    [ObservableProperty] private string _collaborationText = "";
    [ObservableProperty] private string _notesText = "";

    [ObservableProperty] private string _soulText = "";
    [ObservableProperty] private bool _isHandEdited;

    [ObservableProperty] private string _engine;
    [ObservableProperty] private string _model;
    [ObservableProperty] private string _workdir;

    [ObservableProperty] private bool _startAfterSave;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isBusy;

    public ObservableCollection<TraitOptionViewModel> Traits { get; }
    public ObservableCollection<BoardOptionViewModel> Boards { get; } = new();

    public IReadOnlyList<SoulTemplate> Templates => AgentSoul.Templates;
    public IReadOnlyList<string> Engines => RackaEngines.All;
    public static IReadOnlyList<string> ColorPalette { get; } =
    [
        "#4C6EF5", "#F03E3E", "#F76707", "#F59F00", "#66A80F",
        "#0CA678", "#0C8599", "#1971C2", "#7048E8", "#AE3EC9",
        "#D6336C", "#495057",
    ];

    public IReadOnlyList<Choice<SoulTone>> Tones { get; } =
    [
        new(SoulTone.Neutral, "Neutral"), new(SoulTone.Friendly, "Friendly"),
        new(SoulTone.Formal, "Formal"), new(SoulTone.Terse, "Terse"),
    ];

    public IReadOnlyList<Choice<SoulVerbosity>> Verbosities { get; } =
    [
        new(SoulVerbosity.Balanced, "Balanced"), new(SoulVerbosity.Brief, "Brief"), new(SoulVerbosity.Detailed, "Detailed"),
    ];

    public IReadOnlyList<Choice<SoulLanguage>> Languages { get; } =
    [
        new(SoulLanguage.Unspecified, "Not specified"), new(SoulLanguage.MatchTask, "The task's language"),
        new(SoulLanguage.English, "English"), new(SoulLanguage.Hungarian, "Hungarian"),
    ];

    public bool IsNew => _existing is null;
    public string Title => IsNew ? "New Racka Agent" : $"Edit {_existing!.Name}";
    public string ConfirmText => IsNew ? "Create agent" : "Save";
    public bool HasBoards => Boards.Count > 0;

    private RackaAgentBuilderViewModel(
        IAgentService agents, IBoardService boards, IRackaAgentManager manager, INotificationService notifications,
        Agent? existing, RackaProfile profile, string color)
    {
        _agents = agents;
        _boards = boards;
        _manager = manager;
        _notifications = notifications;
        _existing = existing;

        _color = color;
        _engine = profile.Engine;
        _model = profile.Model ?? "";
        _workdir = profile.Workdir;
        _selectedTemplate = AgentSoul.Templates[0];
        _selectedTone = Tones[0];
        _selectedVerbosity = Verbosities[0];
        _selectedLanguage = Languages[0];

        Traits = new ObservableCollection<TraitOptionViewModel>(AgentSoul.Traits.Select(t => new TraitOptionViewModel(t)));
        foreach (var trait in Traits) trait.PropertyChanged += (_, _) => Recompose();
    }

    /// <summary>A builder for a new agent, filled in from the Developer template.</summary>
    public static async Task<RackaAgentBuilderViewModel> ForNewAsync(
        IAgentService agents, IBoardService boards, IRackaAgentManager manager, INotificationService notifications)
    {
        var existing = await agents.GetAgentsAsync();
        var palette = ColorPalette;
        var color = palette.FirstOrDefault(c => existing.All(a => !string.Equals(a.Color, c, StringComparison.OrdinalIgnoreCase)))
                    ?? palette[existing.Count % palette.Count];

        var vm = new RackaAgentBuilderViewModel(agents, boards, manager, notifications, null, new RackaProfile(), color)
        {
            StartAfterSave = true,
        };
        vm.SelectedTemplate = AgentSoul.Templates.First(t => t.Name == "Developer");
        vm.ApplyTemplate();
        await vm.LoadBoardsAsync(null);
        vm.FinishLoading();
        return vm;
    }

    /// <summary>
    /// A builder showing <paramref name="agent"/>. A personality in the builder's own shape fills the form; any other
    /// text is kept as it is, as a hand-edited soul.
    /// </summary>
    public static async Task<RackaAgentBuilderViewModel> ForExistingAsync(
        Agent agent, IAgentService agents, IBoardService boards, IRackaAgentManager manager, INotificationService notifications)
    {
        var profile = manager.Store.GetOrCreate(agent);
        var vm = new RackaAgentBuilderViewModel(agents, boards, manager, notifications, agent, profile, agent.Color)
        {
            Name = agent.Name,
            Description = agent.Description,
        };

        if (AgentSoul.TryParse(agent.Personality, out var spec))
        {
            vm.Fill(spec);
            vm.FinishLoading();
        }
        else
        {
            vm.FinishLoading();
            vm._composing = true;
            vm.SoulText = agent.Personality;
            vm._composing = false;
            vm.IsHandEdited = true;
        }

        await vm.LoadBoardsAsync(agent.Id);
        return vm;
    }

    private void FinishLoading()
    {
        _loading = false;
        Recompose();
    }

    private async Task LoadBoardsAsync(string? agentId)
    {
        try
        {
            foreach (var board in (await _boards.GetBoardsAsync()).Where(b => !b.IsArchived).OrderBy(b => b.Name))
                Boards.Add(new BoardOptionViewModel(board, agentId is not null && board.AgentIds.Contains(agentId)));
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not load the boards: " + ex.Message;
        }
        OnPropertyChanged(nameof(HasBoards));
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is { } name && SoulInputs.Contains(name)) Recompose();
    }

    // The user typed into the preview: from now on the form no longer overwrites it.
    partial void OnSoulTextChanged(string value)
    {
        if (!_composing && !_loading) IsHandEdited = true;
    }

    [RelayCommand]
    private void SelectColor(string color) => Color = color;

    /// <summary>Replaces the personality fields with the selected template's.</summary>
    [RelayCommand]
    private void ApplyTemplate()
    {
        var wasLoading = _loading;
        _loading = true;     // one recompose at the end, not one per field
        Fill(SelectedTemplate.Spec);
        if (string.IsNullOrWhiteSpace(Description) || AgentSoul.Templates.Any(t => t.Description == Description))
            Description = SelectedTemplate.Name == "Custom" ? "" : SelectedTemplate.Description;
        _loading = wasLoading;
        Recompose();
    }

    /// <summary>Drops the hand edits of the preview and builds it from the form again.</summary>
    [RelayCommand]
    private void RebuildFromForm()
    {
        IsHandEdited = false;
        Recompose();
    }

    private void Fill(AgentSoulSpec spec)
    {
        Role = spec.Role;
        Mission = spec.Mission;
        foreach (var trait in Traits) trait.IsChecked = spec.Traits.Contains(trait.Trait.Key);
        ExtraTraitsText = Lines(spec.ExtraTraits);
        SelectedTone = Tones.First(t => t.Value == spec.Tone);
        SelectedVerbosity = Verbosities.First(v => v.Value == spec.Verbosity);
        SelectedLanguage = Languages.First(l => l.Value == spec.Language);
        ExtraStyleText = Lines(spec.ExtraStyle);
        ExpertiseText = Lines(spec.Expertise);
        RulesText = Lines(spec.Rules);
        CollaborationText = Lines(spec.Collaboration);
        NotesText = spec.Notes;
    }

    private AgentSoulSpec BuildSpec() => new()
    {
        Role = Role,
        Mission = Mission,
        Traits = Traits.Where(t => t.IsChecked).Select(t => t.Trait.Key).ToList(),
        ExtraTraits = Items(ExtraTraitsText),
        Tone = SelectedTone.Value,
        Verbosity = SelectedVerbosity.Value,
        Language = SelectedLanguage.Value,
        ExtraStyle = Items(ExtraStyleText),
        Expertise = Items(ExpertiseText),
        Rules = Items(RulesText),
        Collaboration = Items(CollaborationText),
        Notes = NotesText,
    };

    private void Recompose()
    {
        if (_loading || IsHandEdited) return;
        _composing = true;
        SoulText = AgentSoul.Compose(string.IsNullOrWhiteSpace(Name) ? "Agent" : Name, BuildSpec());
        _composing = false;
    }

    private static string Lines(IEnumerable<string> items) => string.Join("\n", items);

    // One item per line; a leading "- " typed out of habit is dropped.
    private static List<string> Items(string text) => text
        .Split('\n')
        .Select(l => l.Trim())
        .Select(l => l.StartsWith("- ", StringComparison.Ordinal) ? l[2..].Trim() : l)
        .Where(l => l.Length > 0)
        .ToList();

    /// <summary>Saves the agent, its board membership and run settings; false (and an error shown) if it could not.</summary>
    public async Task<bool> SaveAsync()
    {
        if (IsBusy) return false;
        ErrorMessage = null;
        var name = Name.Trim();

        var candidate = new Agent { Id = _existing?.Id ?? "", Name = name, IsAiAgent = true };
        if (ReservedAgents.Validate(candidate) is { } refused)
        {
            ErrorMessage = refused;
            return false;
        }
        if (string.IsNullOrWhiteSpace(SoulText))
        {
            ErrorMessage = "The personality is empty.";
            return false;
        }

        IsBusy = true;
        try
        {
            var others = await _agents.GetAgentsAsync();
            if (others.Any(a => a.Id != _existing?.Id && string.Equals(a.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase)))
            {
                ErrorMessage = $"Another member is already called \"{name}\". Agents hand tasks to each other by name, so choose another one.";
                return false;
            }

            // The loaded agent is a copy: fields the builder does not show (the avatar) are kept.
            var agent = _existing is null ? await _agents.CreateAgentAsync(name) : Copy(_existing);
            agent.Name = name;
            agent.Description = Description.Trim();
            agent.Color = Color;
            agent.Personality = SoulText.Trim() + "\n";
            agent.IsAiAgent = true;
            await _agents.SaveAgentAsync(agent);

            await SaveBoardsAsync(agent.Id);

            _manager.Store.GetOrCreate(agent);
            _manager.Store.Update(agent.Id, p =>
            {
                p.Engine = Engine;
                p.Model = string.IsNullOrWhiteSpace(Model) ? null : Model.Trim();
                p.Workdir = string.IsNullOrWhiteSpace(Workdir) ? RackaPaths.DefaultWorkdir : Workdir.Trim();
            });

            WeakReferenceMessenger.Default.Send(new AgentChangedMessage(agent));
            await _manager.RefreshAgentsAsync();
            StartOrTellToRestart(agent);
            return true;
        }
        catch (InvalidOperationException ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            ErrorMessage = "Could not save the agent: " + ex.Message;
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SaveBoardsAsync(string agentId)
    {
        var changed = Boards.Where(b => b.IsMember != b.WasMember).ToList();
        if (changed.Count == 0) return;

        // Re-read the boards: they may have changed while the dialog was open.
        var current = await _boards.GetBoardsAsync();
        foreach (var option in changed)
        {
            var board = current.FirstOrDefault(b => b.Id == option.Board.Id);
            if (board is null) continue;
            if (option.IsMember && !board.AgentIds.Contains(agentId)) board.AgentIds.Add(agentId);
            else if (!option.IsMember && !board.AgentIds.Remove(agentId)) continue;
            await _boards.SaveBoardAsync(board);
            WeakReferenceMessenger.Default.Send(new BoardChangedMessage(board));
        }
    }

    private void StartOrTellToRestart(Agent agent)
    {
        var supervisor = _manager.Supervisors.FirstOrDefault(s => s.AgentId == agent.Id);
        if (supervisor is { IsRunning: true })
        {
            if (!IsNew)
                _notifications.Info($"{agent.Name} keeps running with its old personality and settings until it is restarted.", "Restart to Apply");
            return;
        }
        if (!StartAfterSave || supervisor is null) return;

        if (_manager.ResolveRackaExecutable() is null)
        {
            _notifications.Error("The racka command was not found, so the agent was not started. Install it on the Settings page (Install tab).", "Racka Not Found");
            return;
        }
        supervisor.Start();
    }

    private static Agent Copy(Agent a) => new()
    {
        Id = a.Id,
        Name = a.Name,
        Description = a.Description,
        Personality = a.Personality,
        Color = a.Color,
        AvatarDataUri = a.AvatarDataUri,
        IsAiAgent = a.IsAiAgent,
    };
}
