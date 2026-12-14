using System.ComponentModel;
using System.Text.Json;
using Corvida.Services;
using ModelContextProtocol.Server;

namespace Corvida.Mcp.Tools;

[McpServerToolType]
public sealed class AgentTools(IAgentService agents)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool, Description(
        "List all agents. Returns each agent's ID, name, description, color, and whether it is an AI agent " +
        "(isAiAgent) or a person. The agent with ID 'human' is the built-in Human member: hand a task to it " +
        "when a person has to answer, approve or do something.")]
    public async Task<string> list_agents(CancellationToken cancellationToken)
    {
        var all = await agents.GetAgentsAsync();
        var result = all.Select(a => new { a.Id, a.Name, a.Description, a.Color, a.IsAiAgent });
        return JsonSerializer.Serialize(result, JsonOpts);
    }

    [McpServerTool, Description(
        "Get a agent's full details by ID, including their markdown personality and avatar.")]
    public async Task<string> get_agent(
        [Description("The agent ID")] string agentId,
        CancellationToken cancellationToken)
    {
        var agent = await agents.GetAgentAsync(agentId);
        return agent is null
            ? """{"error":"Agent not found"}"""
            : JsonSerializer.Serialize(agent, JsonOpts);
    }

    [McpServerTool, Description(
        "Create a new agent. Optionally set their description, markdown personality, and accent color. " +
        "The name 'Human' is reserved for the built-in Human member.")]
    public async Task<string> create_agent(
        [Description("The agent's display name")] string name,
        [Description("Optional short description of when to delegate to this agent")] string? description,
        [Description("Optional markdown personality description")] string? personality,
        [Description("Optional hex color, e.g. #4C6EF5")] string? color,
        CancellationToken cancellationToken)
    {
        try
        {
            var agent = await agents.CreateAgentAsync(name);
            if (description is not null) agent.Description = description;
            if (personality is not null) agent.Personality = personality;
            if (color is not null) agent.Color = color;
            if (description is not null || personality is not null || color is not null)
                await agents.SaveAgentAsync(agent);

            return JsonSerializer.Serialize(new { agent.Id, agent.Name, agent.Description, agent.Color }, JsonOpts);
        }
        catch (InvalidOperationException ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, JsonOpts);
        }
    }

    [McpServerTool, Description(
        "Update fields on an existing agent. Only non-null arguments are applied; omit a field to leave it unchanged.")]
    public async Task<string> update_agent(
        [Description("The agent ID to update")] string agentId,
        [Description("New display name, or null to keep existing")] string? name,
        [Description("New short description of when to delegate to this agent, or null to keep existing")] string? description,
        [Description("New markdown personality, or null to keep existing")] string? personality,
        [Description("New hex color, or null to keep existing")] string? color,
        CancellationToken cancellationToken,
        [Description("True to have Racka run this agent autonomously (from the Corvida desktop app), false for a person; omit to keep existing")] bool? isAiAgent = null)
    {
        var agent = await agents.GetAgentAsync(agentId);
        if (agent is null) return """{"error":"Agent not found"}""";

        if (name is not null) agent.Name = name;
        if (description is not null) agent.Description = description;
        if (personality is not null) agent.Personality = personality;
        if (color is not null) agent.Color = color;
        if (isAiAgent is not null) agent.IsAiAgent = isAiAgent.Value;

        try
        {
            await agents.SaveAgentAsync(agent);
        }
        catch (InvalidOperationException ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, JsonOpts);
        }
        return JsonSerializer.Serialize(agent, JsonOpts);
    }

    [McpServerTool, Description(
        "Delete a agent permanently. Fails if the agent still has tasks assigned to them; " +
        "unassign those tasks first. Otherwise they are removed from every board's membership.")]
    public async Task<string> delete_agent(
        [Description("The agent ID to delete")] string agentId,
        CancellationToken cancellationToken)
    {
        try
        {
            await agents.DeleteAgentAsync(agentId);
            return """{"ok":true}""";
        }
        catch (InvalidOperationException ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message }, JsonOpts);
        }
    }
}
