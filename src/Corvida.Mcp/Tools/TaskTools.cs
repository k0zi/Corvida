using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Corvida.Models;
using Corvida.Services;
using ModelContextProtocol.Server;

namespace Corvida.Mcp.Tools;

[McpServerToolType]
public sealed class TaskTools(IBoardService boards, ITaskService tasks, IAgentService agents)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    [McpServerTool, Description(
        "List all tasks for a board. Fetches full details for every task across all groups.")]
    public async Task<string> list_tasks(
        [Description("The board ID")] string boardId,
        CancellationToken cancellationToken)
    {
        var all = await boards.GetBoardsAsync();
        var board = all.FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";

        return JsonSerializer.Serialize(await LoadTasksAsync(board), JsonOpts);
    }

    [McpServerTool, Description(
        "Get a single task's full details by board ID and task ID.")]
    public async Task<string> get_task(
        [Description("The board ID the task belongs to")] string boardId,
        [Description("The task ID")] string taskId,
        CancellationToken cancellationToken)
    {
        var task = await tasks.GetTaskAsync(boardId, taskId);
        return task is null
            ? """{"error":"Task not found"}"""
            : JsonSerializer.Serialize(task, JsonOpts);
    }

    [McpServerTool, Description(
        "Create a new task in a specific group on a board.")]
    public async Task<string> create_task(
        [Description("The board ID")] string boardId,
        [Description("The group (column) ID to place the task in")] string groupId,
        [Description("Task title")] string title,
        [Description("Task description (markdown supported)")] string description,
        [Description("Priority: Low, Medium, or High")] string priority,
        [Description("Optional planned start date in ISO-8601 format, e.g. 2026-06-15")] string? plannedStart,
        [Description("Optional planned end date in ISO-8601 format, e.g. 2026-06-30")] string? plannedEnd,
        [Description("Optional PERT optimistic estimate, in days")] double? estimateOptimistic,
        [Description("Optional PERT most likely estimate, in days")] double? estimateMostLikely,
        [Description("Optional PERT pessimistic estimate, in days")] double? estimatePessimistic,
        CancellationToken cancellationToken)
    {
        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        var group = board?.Groups.FirstOrDefault(g => g.Id == groupId);
        if (group is null) return """{"error":"Group not found"}""";

        var task = new KanbanTask
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            BoardId = boardId,
            GroupId = groupId,
            Title = title,
            Description = description,
            Priority = priority,
            Created = DateTime.UtcNow,
            PlannedStart = plannedStart is not null ? ParseUtc(plannedStart) : null,
            PlannedEnd   = plannedEnd   is not null ? ParseUtc(plannedEnd)   : null,
            EstimateOptimistic  = estimateOptimistic,
            EstimateMostLikely  = estimateMostLikely,
            EstimatePessimistic = estimatePessimistic,
        };

        await tasks.SaveTaskAsync(task);
        group.TaskIds.Add(task.Id);
        TaskPlacement.RelocateInCellOrders(board!, task.Id, groupId, null);
        await boards.SaveBoardAsync(board!);

        return JsonSerializer.Serialize(new { task.Id, task.Title, task.GroupId }, JsonOpts);
    }

    [McpServerTool, Description(
        "Update fields on an existing task. Only non-null arguments are applied; omit a field to leave it unchanged.")]
    public async Task<string> update_task(
        [Description("The board ID")] string boardId,
        [Description("The task ID to update")] string taskId,
        [Description("New title, or null to keep existing")] string? title,
        [Description("New description (markdown), or null to keep existing")] string? description,
        [Description("New priority (Low/Medium/High), or null to keep existing")] string? priority,
        [Description("New planned start date ISO-8601, or null to keep existing")] string? plannedStart,
        [Description("New planned end date ISO-8601, or null to keep existing")] string? plannedEnd,
        [Description("New PERT optimistic estimate in days, or null to keep existing")] double? estimateOptimistic,
        [Description("New PERT most likely estimate in days, or null to keep existing")] double? estimateMostLikely,
        [Description("New PERT pessimistic estimate in days, or null to keep existing")] double? estimatePessimistic,
        CancellationToken cancellationToken)
    {
        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        if (title        is not null) task.Title        = title;
        if (description  is not null) task.Description  = description;
        if (priority     is not null) task.Priority     = priority;
        if (plannedStart is not null) task.PlannedStart = ParseUtc(plannedStart);
        if (plannedEnd   is not null) task.PlannedEnd   = ParseUtc(plannedEnd);
        if (estimateOptimistic  is not null) task.EstimateOptimistic  = estimateOptimistic;
        if (estimateMostLikely  is not null) task.EstimateMostLikely  = estimateMostLikely;
        if (estimatePessimistic is not null) task.EstimatePessimistic = estimatePessimistic;

        await tasks.SaveTaskAsync(task);
        return JsonSerializer.Serialize(task, JsonOpts);
    }

    [McpServerTool, Description(
        "Delete a task permanently and remove it from its group's task list.")]
    public async Task<string> delete_task(
        [Description("The board ID")] string boardId,
        [Description("The task ID to delete")] string taskId,
        CancellationToken cancellationToken)
    {
        await tasks.DeleteTaskAsync(boardId, taskId);

        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        if (board is not null)
        {
            var changed = false;
            foreach (var group in board.Groups)
                changed |= group.TaskIds.Remove(taskId);
            foreach (var cell in board.CellOrders.ToList())
            {
                if (!cell.TaskIds.Remove(taskId)) continue;
                changed = true;
                if (cell.TaskIds.Count == 0) board.CellOrders.Remove(cell);
            }
            if (changed) await boards.SaveBoardAsync(board);
        }

        return """{"ok":true}""";
    }

    [McpServerTool, Description(
        "Move a task from one group (column) to another on the same board.")]
    public async Task<string> move_task(
        [Description("The board ID")] string boardId,
        [Description("The task ID to move")] string taskId,
        [Description("The destination group ID")] string toGroupId,
        CancellationToken cancellationToken)
    {
        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";

        if (board.Groups.All(g => g.Id != toGroupId)) return """{"error":"Destination group not found"}""";

        var sourceGroup = board.Groups.FirstOrDefault(g => g.TaskIds.Contains(taskId));
        if (sourceGroup is null) return """{"error":"Task not found in any group"}""";

        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        await TaskPlacement.MoveAsync(boards, tasks, board, task, toGroupId, task.AssignedAgentId);
        return JsonSerializer.Serialize(new { taskId, from = sourceGroup.Id, to = toGroupId }, JsonOpts);
    }

    [McpServerTool, Description(
        "Assign a task to a agent (vertical placement in the board's swimlane grid), " +
        "or pass agentId=null to unassign it back to the Unassigned row. The agent must be a board member; " +
        "the built-in Human ('human') always is.")]
    public async Task<string> assign_agent(
        [Description("The board ID")] string boardId,
        [Description("The task ID to assign")] string taskId,
        [Description("The agent ID to assign the task to, or null to unassign")] string? agentId,
        CancellationToken cancellationToken)
    {
        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";

        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        if (agentId is not null)
        {
            if (await agents.GetAgentAsync(agentId) is null) return """{"error":"Agent not found"}""";
            if (!ReservedAgents.IsMember(board, agentId))
                return """{"error":"The agent is not a member of this board; add it with add_board_member first"}""";
        }

        await TaskPlacement.MoveAsync(boards, tasks, board, task, task.GroupId, agentId);

        return JsonSerializer.Serialize(new { taskId, assignedAgentId = agentId }, JsonOpts);
    }

    [McpServerTool, Description(
        "List the tasks assigned to an agent across every active board it belongs to, grouped by column " +
        "(e.g. To Do / In Progress / Done). 'blocked' means a prerequisite task is not done yet.")]
    public async Task<string> list_agent_tasks(
        [Description("The agent ID")] string agentId,
        CancellationToken cancellationToken)
    {
        var items = AgentWorkQueue.ListFor(agentId, await BoardSnapshot.LoadAllAsync(boards, tasks));
        return JsonSerializer.Serialize(items.Select(i => new
        {
            boardId = i.Board.Id,
            boardName = i.Board.Name,
            groupId = i.Group.Id,
            groupName = i.Group.Name,
            taskId = i.Task.Id,
            i.Task.Title,
            i.Task.Priority,
            blocked = i.IsBlocked,
        }), JsonOpts);
    }

    [McpServerTool, Description(
        "Hand a task over to another board member: assigns it to them, moves it to the board's To Do column and " +
        "appends your note to the description under a '## Handoff from <you>' heading. Use toAgentId='human' when a " +
        "person has to answer a question, approve or do something; the note must then say exactly what is needed.")]
    public async Task<string> handoff_task(
        [Description("The board ID")] string boardId,
        [Description("The task ID")] string taskId,
        [Description("The agent ID that takes the task over, or 'human'")] string toAgentId,
        [Description("What was done so far and what the next member has to do (markdown)")] string note,
        CancellationToken cancellationToken,
        [Description("Your own agent ID, to sign the note; optional")] string? fromAgentId = null)
    {
        var board = (await boards.GetBoardsAsync()).FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";
        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        var target = await agents.GetAgentAsync(toAgentId);
        if (target is null) return """{"error":"Target agent not found"}""";
        if (!ReservedAgents.IsMember(board, toAgentId))
            return """{"error":"The target agent is not a member of this board; hand it to a member or to 'human'"}""";

        var todo = BoardColumns.FindTodo(board);
        if (todo is null) return """{"error":"The board has no To Do column"}""";

        var from = fromAgentId is null ? null : await agents.GetAgentAsync(fromAgentId);
        var heading = $"Handoff from {from?.Name ?? fromAgentId ?? task.AssignedAgentId ?? "unknown"} to {target.Name}";
        task.Description = TaskPlacement.AppendSection(task.Description, heading, note);
        await TaskPlacement.MoveAsync(boards, tasks, board, task, todo.Id, toAgentId);

        return JsonSerializer.Serialize(new { taskId, assignedAgentId = toAgentId, groupId = todo.Id }, JsonOpts);
    }

    [McpServerTool, Description(
        "Finish a task: appends the summary to the description under a '## Result' heading and moves the task to " +
        "the board's Done column. The assignee does not change.")]
    public async Task<string> complete_task(
        [Description("The board ID")] string boardId,
        [Description("The task ID")] string taskId,
        [Description("What was done and where the result is (markdown)")] string summary,
        CancellationToken cancellationToken)
    {
        var board = (await boards.GetBoardsAsync()).FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";
        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        var done = BoardColumns.FindDone(board);
        if (done is null) return """{"error":"The board has no Done column"}""";

        task.Description = TaskPlacement.AppendSection(task.Description, "Result", summary);
        await TaskPlacement.MoveAsync(boards, tasks, board, task, done.Id, task.AssignedAgentId);

        return JsonSerializer.Serialize(new { taskId, groupId = done.Id }, JsonOpts);
    }

    [McpServerTool, Description(
        "Make a task depend on another task of the same board: it should only start once the other one is done. " +
        "Refused when it would create a dependency cycle.")]
    public async Task<string> add_dependency(
        [Description("The board ID")] string boardId,
        [Description("The task that has to wait")] string taskId,
        [Description("The task that has to be finished first")] string dependsOnTaskId,
        CancellationToken cancellationToken)
    {
        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";

        var byId = (await LoadTasksAsync(board)).ToDictionary(t => t.Id);
        if (!byId.TryGetValue(taskId, out var task)) return """{"error":"Task not found"}""";
        if (!byId.ContainsKey(dependsOnTaskId)) return """{"error":"Prerequisite task not found on this board"}""";
        if (task.DependsOn.Contains(dependsOnTaskId))
            return JsonSerializer.Serialize(new { taskId, dependsOn = task.DependsOn }, JsonOpts);
        if (TaskDependencies.WouldCreateCycle(byId, taskId, dependsOnTaskId))
            return """{"error":"Dependency cycle: the task would end up waiting for itself"}""";

        task.DependsOn.Add(dependsOnTaskId);
        await tasks.SaveTaskAsync(task);
        return JsonSerializer.Serialize(new { taskId, dependsOn = task.DependsOn }, JsonOpts);
    }

    [McpServerTool, Description("Remove a dependency added with add_dependency.")]
    public async Task<string> remove_dependency(
        [Description("The board ID")] string boardId,
        [Description("The task that waits")] string taskId,
        [Description("The prerequisite task to remove")] string dependsOnTaskId,
        CancellationToken cancellationToken)
    {
        var task = await tasks.GetTaskAsync(boardId, taskId);
        if (task is null) return """{"error":"Task not found"}""";

        if (task.DependsOn.Remove(dependsOnTaskId))
            await tasks.SaveTaskAsync(task);
        return JsonSerializer.Serialize(new { taskId, dependsOn = task.DependsOn }, JsonOpts);
    }

    [McpServerTool, Description(
        "PERT schedule of a board computed from task dependencies and three-point estimates (days; a task without " +
        "an estimate counts as 1 day). Returns the phases (tasks of one phase do not depend on each other and can be " +
        "done in parallel), per task the expected duration, earliest/latest start and finish, slack and whether it is " +
        "critical, plus the critical path and the expected project duration with its standard deviation.")]
    public async Task<string> get_pert_schedule(
        [Description("The board ID")] string boardId,
        CancellationToken cancellationToken)
    {
        var allBoards = await boards.GetBoardsAsync();
        var board = allBoards.FirstOrDefault(b => b.Id == boardId);
        if (board is null) return """{"error":"Board not found"}""";

        var schedule = PertCalculator.Calculate(await LoadTasksAsync(board));
        if (schedule.HasCycle)
            return JsonSerializer.Serialize(new
            {
                error = "Dependency cycle",
                cycle = schedule.Cycle.Select(t => new { t.Id, t.Title }),
            }, JsonOpts);

        var doneGroupId = TaskDependencies.FindDoneGroup(board)?.Id;
        return JsonSerializer.Serialize(new
        {
            projectDuration = Math.Round(schedule.ProjectDuration, 2),
            projectStdDev = Math.Round(schedule.ProjectStdDev, 2),
            criticalPath = schedule.CriticalPath.Select(n => n.Task.Id),
            phases = schedule.Phases.Select((phase, i) => new
            {
                phase = i + 1,
                tasks = phase.Select(n => new
                {
                    n.Task.Id,
                    n.Task.Title,
                    done = TaskDependencies.IsDone(n.Task, doneGroupId),
                    dependsOn = n.Predecessors.Select(p => p.Task.Id),
                    expected = Math.Round(n.Expected, 2),
                    n.HasEstimate,
                    earliestStart = Math.Round(n.EarliestStart, 2),
                    earliestFinish = Math.Round(n.EarliestFinish, 2),
                    latestStart = Math.Round(n.LatestStart, 2),
                    latestFinish = Math.Round(n.LatestFinish, 2),
                    slack = Math.Round(n.Slack, 2),
                    n.IsCritical,
                }),
            }),
        }, JsonOpts);
    }

    private async Task<List<KanbanTask>> LoadTasksAsync(Board board)
    {
        var result = new List<KanbanTask>();
        foreach (var group in board.Groups)
            foreach (var taskId in group.TaskIds)
            {
                var t = await tasks.GetTaskAsync(board.Id, taskId);
                if (t is not null) result.Add(t);
            }
        return result;
    }

    private static DateTime ParseUtc(string value) => DateTime.Parse(
        value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
