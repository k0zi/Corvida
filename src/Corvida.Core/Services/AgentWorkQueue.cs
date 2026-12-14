using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services;

/// <summary>A board with all of its tasks loaded.</summary>
public sealed record BoardSnapshot(Board Board, IReadOnlyList<KanbanTask> Tasks)
{
    /// <summary>Loads every active (non-archived) board with its tasks.</summary>
    public static async Task<List<BoardSnapshot>> LoadAllAsync(IBoardService boards, ITaskService tasks)
    {
        var result = new List<BoardSnapshot>();
        foreach (var board in await boards.GetBoardsAsync())
            result.Add(await LoadAsync(board, tasks));
        return result;
    }

    public static async Task<BoardSnapshot> LoadAsync(Board board, ITaskService tasks)
    {
        var list = new List<KanbanTask>();
        foreach (var group in board.Groups)
        foreach (var taskId in group.TaskIds)
        {
            var task = await tasks.GetTaskAsync(board.Id, taskId);
            if (task is not null) list.Add(task);
        }
        return new BoardSnapshot(board, list);
    }
}

/// <summary>A task with the board and column it sits in.</summary>
public sealed record AgentWorkItem(Board Board, KanbanGroup Group, KanbanTask Task, bool IsBlocked);

/// <summary>
/// Which tasks belong to an agent, and which one it should pick up next. Pure functions over loaded boards, shared
/// by the desktop's Racka supervisor and the MCP <c>list_agent_tasks</c> tool so both see the same queue.
/// </summary>
public static class AgentWorkQueue
{
    /// <summary>
    /// Every task assigned to <paramref name="agentId"/> on a board it belongs to, in board order and then
    /// in the order <see cref="NextTodo"/> would pick them.
    /// </summary>
    public static List<AgentWorkItem> ListFor(string agentId, IEnumerable<BoardSnapshot> snapshots)
    {
        var result = new List<AgentWorkItem>();
        foreach (var (board, tasks) in snapshots)
        {
            if (board.IsArchived || !ReservedAgents.IsMember(board, agentId)) continue;

            var byId = tasks.ToDictionary(t => t.Id);
            var doneGroupId = TaskDependencies.FindDoneGroup(board)?.Id;
            foreach (var group in board.Groups)
            {
                var cellOrder = board.CellOrders
                    .FirstOrDefault(c => c.GroupId == group.Id && c.AgentId == agentId)?.TaskIds ?? [];
                result.AddRange(tasks
                    .Where(t => t.GroupId == group.Id && t.AssignedAgentId == agentId)
                    .OrderBy(t => PriorityRank(t.Priority))
                    .ThenBy(t => IndexOr(cellOrder, t.Id))
                    .ThenBy(t => IndexOr(group.TaskIds, t.Id))
                    .ThenBy(t => t.Created)
                    .Select(t => new AgentWorkItem(board, group, t, TaskDependencies.IsBlocked(t, byId, doneGroupId))));
            }
        }
        return result;
    }

    /// <summary>
    /// The next task the agent can start: in a board's To Do column and not waiting for an unfinished
    /// prerequisite. High priority first, then the order of the agent's To Do cell. Null when there is none.
    /// </summary>
    public static AgentWorkItem? NextTodo(string agentId, IEnumerable<BoardSnapshot> snapshots) =>
        ListFor(agentId, snapshots)
            .Where(i => !i.IsBlocked && BoardColumns.FindTodo(i.Board)?.Id == i.Group.Id)
            .OrderBy(i => PriorityRank(i.Task.Priority))
            .FirstOrDefault();

    private static int PriorityRank(string priority) => priority switch
    {
        "High" => 0,
        "Low" => 2,
        _ => 1,
    };

    private static int IndexOr(List<string> list, string id)
    {
        var i = list.IndexOf(id);
        return i < 0 ? int.MaxValue : i;
    }
}
