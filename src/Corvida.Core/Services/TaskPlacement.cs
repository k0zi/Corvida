using System.Linq;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services;

/// <summary>
/// Moves a task between columns and lanes. Where a task sits is recorded three times — the group's
/// <see cref="KanbanGroup.TaskIds"/>, the task's own <see cref="KanbanTask.GroupId"/>/<see cref="KanbanTask.AssignedAgentId"/>,
/// and the swimlane cell in <see cref="Board.CellOrders"/> — so every move goes through here to keep them in step.
/// </summary>
public static class TaskPlacement
{
    /// <summary>
    /// Puts <paramref name="task"/> at the end of <paramref name="toGroupId"/> in the lane of
    /// <paramref name="assigneeId"/> and saves the task and the board.
    /// </summary>
    public static async Task MoveAsync(
        IBoardService boards, ITaskService tasks, Board board, KanbanTask task, string toGroupId, string? assigneeId)
    {
        var target = board.Groups.First(g => g.Id == toGroupId);
        if (!target.TaskIds.Contains(task.Id))   // a re-assignment within the column keeps its place
        {
            foreach (var group in board.Groups)
                group.TaskIds.Remove(task.Id);
            target.TaskIds.Add(task.Id);
        }

        task.GroupId = toGroupId;
        task.AssignedAgentId = assigneeId;
        await tasks.SaveTaskAsync(task);

        RelocateInCellOrders(board, task.Id, toGroupId, assigneeId);
        await boards.SaveBoardAsync(board);
    }

    /// <summary>Moves the task's entry in <see cref="Board.CellOrders"/> to the end of the (group, agent) cell.</summary>
    public static void RelocateInCellOrders(Board board, string taskId, string groupId, string? agentId)
    {
        foreach (var cell in board.CellOrders.ToList())
        {
            if (cell.TaskIds.Remove(taskId) && cell.TaskIds.Count == 0)
                board.CellOrders.Remove(cell);
        }

        var target = board.CellOrders.FirstOrDefault(c => c.GroupId == groupId && c.AgentId == agentId);
        if (target is null)
        {
            target = new SwimlaneCellOrder { GroupId = groupId, AgentId = agentId };
            board.CellOrders.Add(target);
        }
        if (!target.TaskIds.Contains(taskId))
            target.TaskIds.Add(taskId);
    }

    /// <summary>Appends a <c>## heading</c> section to a markdown description.</summary>
    public static string AppendSection(string description, string heading, string body)
    {
        var trimmed = description.TrimEnd();
        var section = $"## {heading}\n\n{body.Trim()}";
        return trimmed.Length == 0 ? section : $"{trimmed}\n\n{section}";
    }
}
