using Corvida.Models;
using Corvida.Services;

namespace Corvida.Core.Tests;

public class BoardColumnsTests
{
    [Theory]
    [InlineData("To-Do")]
    [InlineData("To Do")]
    [InlineData("todo")]
    [InlineData(" TO_DO ")]
    public void FindTodo_MatchesTheUsualSpellings(string name)
    {
        var board = new Board { Groups = [new KanbanGroup { Id = "g", Name = name }] };
        Assert.Equal("g", BoardColumns.FindTodo(board)?.Id);
    }

    [Fact]
    public void FindInProgress_And_FindDone_MatchTheDefaultBoardColumns()
    {
        var board = new Board
        {
            Groups =
            [
                new KanbanGroup { Id = "a", Name = "To-Do" },
                new KanbanGroup { Id = "b", Name = "In-Progress" },
                new KanbanGroup { Id = "c", Name = "Done" },
            ],
        };
        Assert.Equal("b", BoardColumns.FindInProgress(board)?.Id);
        Assert.Equal("c", BoardColumns.FindDone(board)?.Id);
        Assert.Equal("c", TaskDependencies.FindDoneGroup(board)?.Id);
    }

    [Fact]
    public void Find_ReturnsNull_WhenTheColumnIsMissing()
    {
        var board = new Board { Groups = [new KanbanGroup { Id = "a", Name = "Backlog" }] };
        Assert.Null(BoardColumns.FindTodo(board));
    }
}

public class ReservedAgentsTests
{
    [Theory]
    [InlineData("Human", true)]
    [InlineData(" human", true)]
    [InlineData("Humane", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsReservedName(string? name, bool expected) =>
        Assert.Equal(expected, ReservedAgents.IsReservedName(name));

    [Fact]
    public void Validate_RefusesAnotherAgentNamedHuman() =>
        Assert.NotNull(ReservedAgents.Validate(new Agent { Id = "x", Name = "HUMAN" }));

    [Fact]
    public void Validate_AcceptsTheHumanItself() =>
        Assert.Null(ReservedAgents.Validate(ReservedAgents.CreateHuman()));

    [Fact]
    public void Validate_RefusesAnEmptyName() =>
        Assert.NotNull(ReservedAgents.Validate(new Agent { Id = "x", Name = "  " }));

    [Fact]
    public void IsMember_TheHumanBelongsToEveryBoard()
    {
        var board = new Board { AgentIds = ["a"] };
        Assert.True(ReservedAgents.IsMember(board, ReservedAgents.HumanId));
        Assert.True(ReservedAgents.IsMember(board, "a"));
        Assert.False(ReservedAgents.IsMember(board, "b"));
        Assert.False(ReservedAgents.IsMember(board, null));
    }
}

public class AgentWorkQueueTests
{
    private const string Agent = "dev";

    private static (Board Board, List<KanbanTask> Tasks) MakeBoard(string id = "b1", bool member = true)
    {
        var board = new Board
        {
            Id = id,
            Name = id,
            AgentIds = member ? [Agent] : [],
            Groups =
            [
                new KanbanGroup { Id = id + "-todo", Name = "To-Do" },
                new KanbanGroup { Id = id + "-doing", Name = "In-Progress" },
                new KanbanGroup { Id = id + "-done", Name = "Done" },
            ],
        };
        return (board, []);
    }

    private static KanbanTask AddTask(Board board, List<KanbanTask> tasks, string id, string group,
        string? assignee = Agent, string priority = "Medium", params string[] dependsOn)
    {
        var task = new KanbanTask
        {
            Id = id, Title = id, BoardId = board.Id, GroupId = board.Id + "-" + group,
            AssignedAgentId = assignee, Priority = priority, DependsOn = dependsOn.ToList(),
        };
        board.Groups.First(g => g.Id == task.GroupId).TaskIds.Add(id);
        tasks.Add(task);
        return task;
    }

    [Fact]
    public void NextTodo_ReturnsNull_WhenNothingIsAssigned()
    {
        var (board, tasks) = MakeBoard();
        AddTask(board, tasks, "t1", "todo", assignee: "someone-else");
        AddTask(board, tasks, "t2", "todo", assignee: null);
        Assert.Null(AgentWorkQueue.NextTodo(Agent, [new BoardSnapshot(board, tasks)]));
    }

    [Fact]
    public void NextTodo_SkipsTasksOutsideTodo_AndBlockedOnes()
    {
        var (board, tasks) = MakeBoard();
        AddTask(board, tasks, "doing", "doing");
        AddTask(board, tasks, "done", "done");
        AddTask(board, tasks, "prereq", "doing", assignee: "other");
        AddTask(board, tasks, "blocked", "todo", dependsOn: "prereq");
        AddTask(board, tasks, "ready", "todo");

        Assert.Equal("ready", AgentWorkQueue.NextTodo(Agent, [new BoardSnapshot(board, tasks)])?.Task.Id);
    }

    [Fact]
    public void NextTodo_TakesHighPriorityFirst_ThenTheCellOrder()
    {
        var (board, tasks) = MakeBoard();
        AddTask(board, tasks, "low", "todo", priority: "Low");
        AddTask(board, tasks, "medium-2", "todo");
        AddTask(board, tasks, "medium-1", "todo");
        board.CellOrders.Add(new SwimlaneCellOrder { GroupId = "b1-todo", AgentId = Agent, TaskIds = ["medium-1", "medium-2"] });

        Assert.Equal("medium-1", AgentWorkQueue.NextTodo(Agent, [new BoardSnapshot(board, tasks)])?.Task.Id);

        AddTask(board, tasks, "high", "todo", priority: "High");
        Assert.Equal("high", AgentWorkQueue.NextTodo(Agent, [new BoardSnapshot(board, tasks)])?.Task.Id);
    }

    [Fact]
    public void NextTodo_IgnoresBoardsTheAgentIsNotAMemberOf_AndArchivedOnes()
    {
        var (notMember, t1) = MakeBoard("b1", member: false);
        AddTask(notMember, t1, "a", "todo");
        var (archived, t2) = MakeBoard("b2");
        archived.IsArchived = true;
        AddTask(archived, t2, "b", "todo");

        Assert.Null(AgentWorkQueue.NextTodo(Agent, [new BoardSnapshot(notMember, t1), new BoardSnapshot(archived, t2)]));
    }

    [Fact]
    public void NextTodo_FindsTheHumansTasksOnEveryBoard()
    {
        var (board, tasks) = MakeBoard(member: false);
        AddTask(board, tasks, "ask", "todo", assignee: ReservedAgents.HumanId);
        Assert.Equal("ask", AgentWorkQueue.NextTodo(ReservedAgents.HumanId, [new BoardSnapshot(board, tasks)])?.Task.Id);
    }

    [Fact]
    public void ListFor_ReportsEveryColumn_AndWhetherATaskIsBlocked()
    {
        var (board, tasks) = MakeBoard();
        AddTask(board, tasks, "prereq", "todo");
        AddTask(board, tasks, "waits", "todo", dependsOn: "prereq");
        AddTask(board, tasks, "finished", "done");

        var items = AgentWorkQueue.ListFor(Agent, [new BoardSnapshot(board, tasks)]);
        Assert.Equal(["prereq", "waits", "finished"], items.Select(i => i.Task.Id));
        Assert.True(items.Single(i => i.Task.Id == "waits").IsBlocked);
        Assert.False(items.Single(i => i.Task.Id == "prereq").IsBlocked);
    }
}

public class TaskPlacementTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly BoardService _boards;
    private readonly TaskService _tasks;

    public TaskPlacementTests()
    {
        var settings = new FakeSettingsService();
        settings.Settings.DataPath = _dir.Path;
        _boards = new BoardService(settings);
        _tasks = new TaskService(settings);
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task MoveAsync_KeepsGroupTaskAndCellOrderInStep()
    {
        var board = await _boards.CreateBoardAsync("B");
        var todo = BoardColumns.FindTodo(board)!;
        var doing = BoardColumns.FindInProgress(board)!;
        var task = new KanbanTask { Id = "t1", Title = "T", BoardId = board.Id, GroupId = todo.Id, AssignedAgentId = "dev" };
        await _tasks.SaveTaskAsync(task);
        todo.TaskIds.Add(task.Id);
        TaskPlacement.RelocateInCellOrders(board, task.Id, todo.Id, "dev");
        await _boards.SaveBoardAsync(board);

        await TaskPlacement.MoveAsync(_boards, _tasks, board, task, doing.Id, ReservedAgents.HumanId);

        var stored = (await _boards.GetBoardsAsync()).Single(b => b.Id == board.Id);
        Assert.DoesNotContain("t1", stored.Groups.Single(g => g.Id == todo.Id).TaskIds);
        Assert.Contains("t1", stored.Groups.Single(g => g.Id == doing.Id).TaskIds);
        var cell = Assert.Single(stored.CellOrders);
        Assert.Equal((doing.Id, ReservedAgents.HumanId), (cell.GroupId, cell.AgentId));
        var reloaded = (await _tasks.GetTaskAsync(board.Id, "t1"))!;
        Assert.Equal((doing.Id, ReservedAgents.HumanId), (reloaded.GroupId, reloaded.AssignedAgentId));
    }

    [Fact]
    public void AppendSection_AddsAHeadingAfterTheDescription()
    {
        Assert.Equal("Old text\n\n## Result\n\nDone.", TaskPlacement.AppendSection("Old text\n", "Result", " Done. "));
        Assert.Equal("## Result\n\nDone.", TaskPlacement.AppendSection("", "Result", "Done."));
    }
}
