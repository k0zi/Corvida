using System.Collections.Generic;
using System.Linq;
using System.Text;
using Corvida.Models;

namespace Corvida.Services.Racka;

/// <summary>The message a supervisor sends its Racka agent for one task.</summary>
public static class RackaPrompt
{
    public static string Build(Agent self, Board board, KanbanTask task, IReadOnlyList<Agent> members, bool resuming)
    {
        var sb = new StringBuilder();
        sb.AppendLine(resuming
            ? "You were interrupted while working on this Corvida task. Continue where you left off and finish it."
            : "You have been given a Corvida Kanban task. Work on it now, following the corvida-agent skill.");
        sb.AppendLine();
        sb.AppendLine($"- Your agent ID: `{self.Id}` (you are {self.Name})");
        sb.AppendLine($"- Board: {board.Name} (boardId `{board.Id}`)");
        sb.AppendLine($"- Task: {task.Title} (taskId `{task.Id}`, priority {task.Priority})");
        sb.AppendLine("- The task is already in In Progress and assigned to you.");
        sb.AppendLine();
        sb.AppendLine("## Task description");
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(task.Description) ? "(no description)" : task.Description.Trim());
        sb.AppendLine();
        sb.AppendLine("## Board members you can hand the task to");
        sb.AppendLine();
        foreach (var member in members.Where(m => m.Id != self.Id))
        {
            var kind = ReservedAgents.IsHuman(member.Id) ? "a person" : member.IsAiAgent ? "AI agent" : "person";
            var description = string.IsNullOrWhiteSpace(member.Description) ? "" : $" — {member.Description.Trim()}";
            sb.AppendLine($"- `{member.Id}`: {member.Name} ({kind}){description}");
        }
        sb.AppendLine();
        sb.AppendLine("## How to finish");
        sb.AppendLine();
        sb.AppendLine("End with exactly one of these Corvida MCP calls, then reply with a one-paragraph summary:");
        sb.AppendLine($"- done: `complete_task(boardId, taskId, summary)` — what you did and where the result is;");
        sb.AppendLine($"- someone else's expertise is needed next: `handoff_task(boardId, taskId, toAgentId, note, fromAgentId=\"{self.Id}\")`;");
        sb.AppendLine($"- a person has to answer, approve or act (a question only the user can answer, sudo/elevated access, " +
                      "destructive or hard-to-reverse operations, anything touching external or shared systems, an unclear task): " +
                      $"`handoff_task(..., toAgentId=\"{ReservedAgents.HumanId}\", note=<exactly what is needed>, fromAgentId=\"{self.Id}\")`.");
        sb.AppendLine("Do not touch other tasks. If you end without one of these calls, the task is handed to the Human.");
        return sb.ToString();
    }
}
