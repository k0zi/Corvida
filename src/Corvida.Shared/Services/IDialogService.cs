using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services;

public enum MessageKind
{
    Info,
    Warning,
    Error,
}

public interface IDialogService
{
    Task<string?> ShowInputDialogAsync(string title, string prompt, string placeholder = "");
    Task<bool> ShowConfirmDialogAsync(string title, string message);

    /// <summary>
    /// A message the user has to acknowledge — for text too long or too important for a toast
    /// (<see cref="INotificationService"/>), e.g. addresses to note down or a list of skipped files.
    /// </summary>
    Task ShowMessageAsync(string title, string message, MessageKind kind = MessageKind.Info);

    /// <summary>Prompts for a password. Returns null if the user cancels.</summary>
    Task<string?> ShowPasswordDialogAsync(string title, string prompt, string confirmLabel = "Confirm");
    Task<string?> ShowPickerDialogAsync(string title, IReadOnlyList<string> options);
    Task<List<string>?> ShowBoardMembersDialogAsync(IReadOnlyList<Agent> allAgents, List<string> currentMemberIds);

    /// <summary>
    /// Shows a dialog body the caller builds: a window on the desktop, an overlay in the browser. The body gets the
    /// callback that closes the dialog with a result; Cancel or Esc closes it with <paramref name="defaultResult"/>.
    /// A body implementing <c>IDialogBody</c> has its OK/Cancel row drawn by the window.
    /// </summary>
    Task<TResult> ShowCustomAsync<TResult>(string title, Func<Action<TResult>, Avalonia.Controls.Control> createContent, TResult defaultResult);
}
