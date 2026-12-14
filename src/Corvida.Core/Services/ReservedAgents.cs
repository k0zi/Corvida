using System;
using Corvida.Models;

namespace Corvida.Services;

/// <summary>
/// The built-in <c>Human</c> member. Agents hand a task to it when a person has to act — answer a question,
/// approve something risky, do what an agent may not — so the name has to mean exactly that one member:
/// nobody can create or rename another agent to it, and it can be neither deleted nor run as an AI agent.
/// It is an implicit member of every board, so a hand-off to it never depends on board membership.
/// </summary>
public static class ReservedAgents
{
    public const string HumanId = "human";
    public const string HumanName = "Human";
    public const string HumanColor = "#868E96";

    public static bool IsHuman(string? agentId) => agentId == HumanId;

    /// <summary>True when <paramref name="name"/> is the reserved name, ignoring case and surrounding spaces.</summary>
    public static bool IsReservedName(string? name) =>
        string.Equals(name?.Trim(), HumanName, StringComparison.OrdinalIgnoreCase);

    public static Agent CreateHuman() => new()
    {
        Id = HumanId,
        Name = HumanName,
        Description = "A person. Tasks that need a human decision, answer or action are handed over here.",
        Color = HumanColor,
    };

    /// <summary>True when the agent belongs to the board: listed in <see cref="Board.AgentIds"/>, or the Human.</summary>
    public static bool IsMember(Board board, string? agentId) =>
        agentId is not null && (IsHuman(agentId) || board.AgentIds.Contains(agentId));

    /// <summary>
    /// Why <paramref name="agent"/> may not be saved, or null when it may. Shared by the local service, the API
    /// and the MCP tools so they refuse the same things.
    /// </summary>
    public static string? Validate(Agent agent)
    {
        if (string.IsNullOrWhiteSpace(agent.Name))
            return "The agent needs a name.";
        if (IsHuman(agent.Id))
        {
            if (!string.Equals(agent.Name.Trim(), HumanName, StringComparison.Ordinal))
                return $"The built-in {HumanName} member cannot be renamed.";
            if (agent.IsAiAgent)
                return $"The built-in {HumanName} member cannot be an AI agent.";
            return null;
        }
        return IsReservedName(agent.Name)
            ? $"\"{HumanName}\" is reserved for the built-in member that agents hand tasks to; choose another name."
            : null;
    }
}
