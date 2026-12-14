using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Corvida.Services.Racka;

// Mirrors of Racka.Core.Messaging's contracts (camelCase JSON on the agent's Unix socket). Racka is a separate
// tool, not a library this app references, so the few fields used here are restated.
public sealed record RackaMessage(
    string Id, string From, string To, string Kind, string Text,
    string? ConversationKey = null, int? TimeoutSeconds = null, IReadOnlyList<string>? Chain = null, string Source = "corvida");

public sealed record RackaReply(string Id, bool Success, string Output, string? Error = null, bool Queued = false);

public sealed record RackaStatus(
    string Name, string Engine, string? Model, string State, string? CurrentTaskId, string? CurrentTaskFrom,
    int QueueLength, DateTimeOffset StartedAt, int ProcessId, int CompletedTasks, int FailedTasks);

/// <summary>HTTP over one Racka agent's Unix socket: <c>/status</c>, <c>/messages</c>, <c>/cancel</c>.</summary>
public sealed class RackaBusClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly string _name;
    private readonly HttpClient _http;

    public RackaBusClient(string rackaName, string socketPath)
    {
        _name = rackaName;
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        // A task can run for hours; each call passes its own cancellation instead.
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, BaseAddress = new Uri($"http://{rackaName}/") };
    }

    /// <summary>The agent's status, or null when nothing answers on the socket.</summary>
    public async Task<RackaStatus?> TryGetStatusAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await _http.GetFromJsonAsync<RackaStatus>("status", JsonOpts, cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException or JsonException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>Sends a task and waits for its result (<c>ask</c>).</summary>
    public async Task<RackaReply> AskAsync(string id, string text, string conversationKey, int timeoutSeconds, CancellationToken ct)
    {
        var message = new RackaMessage(id, "corvida", _name, "ask", text, conversationKey, timeoutSeconds, []);
        using var response = await _http.PostAsJsonAsync("messages", message, JsonOpts, ct);
        if (!response.IsSuccessStatusCode)
            return new RackaReply(id, false, "", $"Racka refused the task: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        return await response.Content.ReadFromJsonAsync<RackaReply>(JsonOpts, ct)
               ?? new RackaReply(id, false, "", "Racka sent an empty reply.");
    }

    /// <summary>Cancels the running task, if any. Best effort.</summary>
    public async Task CancelAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            using var _ = await _http.PostAsync("cancel", null, cts.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException or OperationCanceledException)
        {
        }
    }

    public void Dispose() => _http.Dispose();
}
