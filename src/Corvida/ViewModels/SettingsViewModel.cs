using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Corvida.Models;
using Corvida.Services;
using Material.Icons;

namespace Corvida.ViewModels;

public partial class SettingsViewModel : PageBase
{
    private readonly ISettingsService _settingsService;
    private readonly IDialogService _dialogService;
    private readonly INotificationService _notifications;
    private readonly IExportService _exportService;
    private readonly ISkillInstallerService _skillInstallerService;
    private readonly IAgentInstallerService _agentInstallerService;
    private readonly IMcpInstallerService _mcpInstallerService;
    private readonly IAuthClient _authClient;
    private readonly IApiKeyService _apiKeyService;
    private readonly IServerInstallerService _serverInstaller;
    private readonly IRackaInstallerService _rackaInstaller;
    private Func<Task>? _onSaved;
    private Func<Task>? _onAuthChanged;

    [ObservableProperty] private string _dataPath = string.Empty;
    [ObservableProperty] private string _serverUrl = string.Empty;
    [ObservableProperty] private bool _isLocalFolder;
    [ObservableProperty] private bool _isServerHosted;

    [ObservableProperty] private string _claudeCodeSkillsPath = "~/.claude/skills";
    [ObservableProperty] private string _opencodeSkillsPath = "~/.config/opencode/skills";
    [ObservableProperty] private string _hermesSkillsPath = "~/.hermes/skills";
    [ObservableProperty] private bool _claudeCodeSkillsInstalled;
    [ObservableProperty] private bool _opencodeSkillsInstalled;
    [ObservableProperty] private bool _hermesSkillsInstalled;

    [ObservableProperty] private string _claudeCodeAgentsPath = "~/.claude/agents";
    [ObservableProperty] private string _opencodeAgentsPath = "~/.config/opencode/agent";
    [ObservableProperty] private bool _claudeCodeAgentsInstalled;
    [ObservableProperty] private bool _opencodeAgentsInstalled;

    [ObservableProperty] private string _mcpProjectPath = string.Empty;
    [ObservableProperty] private string _claudeCodeMcpConfigPath = "~/.claude.json";
    [ObservableProperty] private string _opencodeMcpConfigPath = "~/.config/opencode/opencode.json";
    [ObservableProperty] private string _hermesMcpConfigPath = "~/.hermes/config.yaml";
    [ObservableProperty] private bool _claudeCodeMcpInstalled;
    [ObservableProperty] private bool _opencodeMcpInstalled;
    [ObservableProperty] private bool _hermesMcpInstalled;

    [ObservableProperty] private ObservableCollection<ApiKeyInfo> _apiKeys = new();
    [ObservableProperty] private bool _canManageApiKeys;
    [ObservableProperty] private string? _newApiKey;

    [ObservableProperty] private bool _authRequired;
    [ObservableProperty] private bool _authStateKnown;
    [ObservableProperty] private string? _authMessage;

    public override string MenuTitle => "Settings";
    public override MaterialIconKind Icon => MaterialIconKind.Cog;
    public override int DisplayOrder => 99;

    public SettingsViewModel(ISettingsService settingsService, IDialogService dialogService, INotificationService notifications, IExportService exportService, ISkillInstallerService skillInstallerService, IAgentInstallerService agentInstallerService, IMcpInstallerService mcpInstallerService, IAuthClient authClient, IApiKeyService apiKeyService, IServerInstallerService serverInstaller, IRackaInstallerService rackaInstaller)
    {
        _serverInstaller = serverInstaller;
        _rackaInstaller = rackaInstaller;
        _authClient = authClient;
        _apiKeyService = apiKeyService;
        _settingsService = settingsService;
        _dialogService = dialogService;
        _notifications = notifications;
        _exportService = exportService;
        _skillInstallerService = skillInstallerService;
        _agentInstallerService = agentInstallerService;
        _mcpInstallerService = mcpInstallerService;

        DataPath = settingsService.Settings.DataPath;
        ServerUrl = settingsService.Settings.ServerUrl ?? string.Empty;
        _isLocalFolder = settingsService.Settings.StorageMode == StorageMode.LocalFolder;
        _isServerHosted = settingsService.Settings.StorageMode == StorageMode.ServerHosted;

        _claudeCodeSkillsInstalled = _skillInstallerService.IsInstalled(ClaudeCodeSkillsPath);
        _opencodeSkillsInstalled = _skillInstallerService.IsInstalled(OpencodeSkillsPath);
        _hermesSkillsInstalled = _skillInstallerService.IsInstalled(HermesSkillsPath);

        _claudeCodeMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.ClaudeCode, ClaudeCodeMcpConfigPath);
        _opencodeMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.OpenCode, OpencodeMcpConfigPath);
        _hermesMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.Hermes, HermesMcpConfigPath);

        _ = RefreshAgentInstallStateAsync();
        _ = LoadServerStateAsync();
        _ = LoadRackaStatusAsync(checkLatest: false);
    }

    partial void OnClaudeCodeSkillsPathChanged(string value) => ClaudeCodeSkillsInstalled = _skillInstallerService.IsInstalled(value);
    partial void OnOpencodeSkillsPathChanged(string value) => OpencodeSkillsInstalled = _skillInstallerService.IsInstalled(value);
    partial void OnHermesSkillsPathChanged(string value) => HermesSkillsInstalled = _skillInstallerService.IsInstalled(value);

    partial void OnClaudeCodeAgentsPathChanged(string value) => _ = RefreshOneAgentInstallStateAsync(AgentTarget.ClaudeCode, value, v => ClaudeCodeAgentsInstalled = v);
    partial void OnOpencodeAgentsPathChanged(string value) => _ = RefreshOneAgentInstallStateAsync(AgentTarget.OpenCode, value, v => OpencodeAgentsInstalled = v);

    partial void OnClaudeCodeMcpConfigPathChanged(string value) => ClaudeCodeMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.ClaudeCode, value);
    partial void OnOpencodeMcpConfigPathChanged(string value) => OpencodeMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.OpenCode, value);
    partial void OnHermesMcpConfigPathChanged(string value) => HermesMcpInstalled = _mcpInstallerService.IsInstalled(McpTarget.Hermes, value);

    private async Task RefreshAgentInstallStateAsync()
    {
        await RefreshOneAgentInstallStateAsync(AgentTarget.ClaudeCode, ClaudeCodeAgentsPath, v => ClaudeCodeAgentsInstalled = v);
        await RefreshOneAgentInstallStateAsync(AgentTarget.OpenCode, OpencodeAgentsPath, v => OpencodeAgentsInstalled = v);
    }

    private async Task RefreshOneAgentInstallStateAsync(AgentTarget target, string path, Action<bool> setInstalled) =>
        setInstalled(await _agentInstallerService.IsInstalledAsync(target, path));

    partial void OnIsLocalFolderChanged(bool value)
    {
        if (value) _isServerHosted = false;
        OnPropertyChanged(nameof(IsServerHosted));
    }

    partial void OnIsServerHostedChanged(bool value)
    {
        if (value) _isLocalFolder = false;
        OnPropertyChanged(nameof(IsLocalFolder));
    }

    public void SetOnSaved(Func<Task> onSaved) => _onSaved = onSaved;

    [RelayCommand]
    private async Task Save()
    {
        _settingsService.Settings.DataPath = DataPath.Trim();
        _settingsService.Settings.ServerUrl = ServerUrl.Trim();
        _settingsService.Settings.StorageMode = IsServerHosted ? StorageMode.ServerHosted : StorageMode.LocalFolder;
        await _settingsService.SaveAsync();
        if (_onSaved != null) await _onSaved();
    }

    public async Task ExportToFolderAsync(string folder)
    {
        try
        {
            await _exportService.ExportAsync(folder);
            _notifications.Success($"All boards and tasks exported to {folder}.", "Export Complete");
        }
        catch (System.Exception ex)
        {
            _notifications.Error(ex.Message, "Export Failed");
        }
    }

    [RelayCommand]
    private Task ToggleClaudeCodeSkills() => ToggleSkillInstallAsync(ClaudeCodeSkillsPath, installed => ClaudeCodeSkillsInstalled = installed);

    [RelayCommand]
    private Task ToggleOpencodeSkills() => ToggleSkillInstallAsync(OpencodeSkillsPath, installed => OpencodeSkillsInstalled = installed);

    [RelayCommand]
    private Task ToggleHermesSkills() => ToggleSkillInstallAsync(HermesSkillsPath, installed => HermesSkillsInstalled = installed);

    private async Task ToggleSkillInstallAsync(string path, Action<bool> setInstalled)
    {
        try
        {
            if (_skillInstallerService.IsInstalled(path))
            {
                await _skillInstallerService.UninstallAsync(path);
                _notifications.Success($"Skills removed from {path}.");
            }
            else
            {
                await _skillInstallerService.InstallAsync(path);
                _notifications.Success($"Skills installed to {path}.");
            }
            setInstalled(_skillInstallerService.IsInstalled(path));
        }
        catch (System.Exception ex)
        {
            _notifications.Error(ex.Message, "Skill Install Failed");
        }
    }

    [RelayCommand]
    private Task ToggleClaudeCodeAgents() => ToggleAgentInstallAsync(AgentTarget.ClaudeCode, ClaudeCodeAgentsPath, installed => ClaudeCodeAgentsInstalled = installed);

    [RelayCommand]
    private Task ToggleOpencodeAgents() => ToggleAgentInstallAsync(AgentTarget.OpenCode, OpencodeAgentsPath, installed => OpencodeAgentsInstalled = installed);

    private async Task ToggleAgentInstallAsync(AgentTarget target, string path, Action<bool> setInstalled)
    {
        try
        {
            var installing = !await _agentInstallerService.IsInstalledAsync(target, path);
            var result = installing
                ? await _agentInstallerService.InstallAsync(target, path)
                : await _agentInstallerService.UninstallAsync(target, path);

            setInstalled(await _agentInstallerService.IsInstalledAsync(target, path));
            await ReportAgentInstallAsync(target, installing, result);
        }
        catch (System.Exception ex)
        {
            _notifications.Error(ex.Message, "Agent Install Failed");
        }
    }

    /// <summary>
    /// Tells the user what the run actually did. Staying silent is misleading here: a name conflict
    /// leaves an agent uninstalled, and every target only picks up its agents folder on restart.
    /// </summary>
    private async Task ReportAgentInstallAsync(AgentTarget target, bool installing, AgentInstallResult result)
    {
        var tool = AgentTargetNames.Display(target);
        var lines = new List<string>();

        if (installing)
        {
            if (result.Written == 0 && result.Conflicts.Count == 0)
            {
                _notifications.Info(
                    "There are no agents to export yet. Create one on the Agents page first.", "Nothing to Install");
                return;
            }

            lines.Add($"Wrote {result.Written} agent definition(s) for {tool}.");

            if (result.Removed > 0)
                lines.Add($"Cleaned up {result.Removed} stale definition(s) left behind by renamed or deleted agents.");
        }
        else
        {
            lines.Add($"Removed {result.Removed} agent definition(s) from {tool}.");
        }

        if (result.Conflicts.Count > 0)
            lines.Add($"Skipped, because a file Corvida did not write already occupies that name: {string.Join(", ", result.Conflicts)}.");

        if (result.KeptModified.Count > 0)
            lines.Add($"Left in place, because they were edited after Corvida wrote them: {string.Join(", ", result.KeptModified)}.");

        if (installing)
            lines.Add($"Restart {tool} for it to pick the definitions up.");

        var skipped = result.Conflicts.Count > 0 || result.KeptModified.Count > 0;
        await _dialogService.ShowMessageAsync(
            installing ? "Agents Installed" : "Agents Removed", string.Join("\n\n", lines),
            skipped ? MessageKind.Warning : MessageKind.Info);
    }

    [RelayCommand]
    private Task ToggleClaudeCodeMcp() => ToggleMcpInstallAsync(McpTarget.ClaudeCode, ClaudeCodeMcpConfigPath, installed => ClaudeCodeMcpInstalled = installed);

    [RelayCommand]
    private Task ToggleOpencodeMcp() => ToggleMcpInstallAsync(McpTarget.OpenCode, OpencodeMcpConfigPath, installed => OpencodeMcpInstalled = installed);

    [RelayCommand]
    private Task ToggleHermesMcp() => ToggleMcpInstallAsync(McpTarget.Hermes, HermesMcpConfigPath, installed => HermesMcpInstalled = installed);

    private async Task ToggleMcpInstallAsync(McpTarget target, string configPath, Action<bool> setInstalled)
    {
        if (string.IsNullOrWhiteSpace(McpProjectPath) && _mcpInstallerService.BundledServerPath is null
            && !_mcpInstallerService.IsInstalled(target, configPath))
        {
            _notifications.Warning(
                "This is a source build without a bundled MCP server. Set the path to Corvida.Mcp.csproj first.",
                "MCP Server Install Failed");
            return;
        }

        try
        {
            if (_mcpInstallerService.IsInstalled(target, configPath))
            {
                _mcpInstallerService.Uninstall(target, configPath);
                _notifications.Success($"The Corvida MCP server was removed from {configPath}.");
            }
            else
            {
                _mcpInstallerService.Install(target, configPath, McpProjectPath.Trim());
                _notifications.Success($"The Corvida MCP server was registered in {configPath}.");
            }
            setInstalled(_mcpInstallerService.IsInstalled(target, configPath));
        }
        catch (System.Exception ex)
        {
            _notifications.Error(ex.Message, "MCP Server Install Failed");
        }
    }
}
