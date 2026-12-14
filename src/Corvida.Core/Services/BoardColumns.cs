using System;
using System.Linq;
using Corvida.Models;

namespace Corvida.Services;

/// <summary>
/// Finds the three workflow columns by name. New boards get <c>To-Do</c>/<c>In-Progress</c>/<c>Done</c>, while the
/// plan skill creates <c>To Do</c>/<c>In Progress</c>, so the match ignores case, spaces, hyphens and underscores.
/// </summary>
public static class BoardColumns
{
    public static KanbanGroup? FindTodo(Board board) => Find(board, "todo");
    public static KanbanGroup? FindInProgress(Board board) => Find(board, "inprogress");
    public static KanbanGroup? FindDone(Board board) => Find(board, "done");

    public static string Normalize(string name) =>
        new(name.Where(c => !char.IsWhiteSpace(c) && c is not '-' and not '_').Select(char.ToLowerInvariant).ToArray());

    private static KanbanGroup? Find(Board board, string normalized) =>
        board.Groups.FirstOrDefault(g => Normalize(g.Name) == normalized);
}
