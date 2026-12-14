using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Corvida.Models;

namespace Corvida.Services;

public class HttpAgentService(IHttpClientFactory factory, ISettingsService settings) : IAgentService
{
    private HttpClient Client => factory.CreateClient("CorvidaApi");
    private string Base => (settings.Settings.ServerUrl ?? "http://localhost:5083").TrimEnd('/');

    public async Task<List<Agent>> GetAgentsAsync()
    {
        try
        {
            return await Client.GetFromJsonAsync<List<Agent>>($"{Base}/api/agents") ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw HttpErrors.Translate(ex, Base);
        }
    }

    public async Task<Agent?> GetAgentAsync(string agentId)
    {
        try
        {
            var resp = await Client.GetAsync($"{Base}/api/agents/{agentId}");
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<Agent>();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw HttpErrors.Translate(ex, Base);
        }
    }

    public async Task<Agent> CreateAgentAsync(string name)
    {
        try
        {
            var resp = await Client.PostAsJsonAsync($"{Base}/api/agents", new { Name = name });
            await ThrowIfRefusedAsync(resp);
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<Agent>())!;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw HttpErrors.Translate(ex, Base);
        }
    }

    public async Task SaveAgentAsync(Agent agent)
    {
        try
        {
            var resp = await Client.PutAsJsonAsync($"{Base}/api/agents/{agent.Id}", agent);
            await ThrowIfRefusedAsync(resp);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw HttpErrors.Translate(ex, Base);
        }
    }

    public async Task DeleteAgentAsync(string agentId)
    {
        try
        {
            var resp = await Client.DeleteAsync($"{Base}/api/agents/{agentId}");
            if (resp.StatusCode == HttpStatusCode.NotFound) return;

            if (resp.StatusCode == HttpStatusCode.Conflict)
            {
                var problem = await resp.Content.ReadFromJsonAsync<Dictionary<string, string>>();
                throw new InvalidOperationException(
                    problem is not null && problem.TryGetValue("error", out var msg)
                        ? msg
                        : "Agent has assigned tasks and cannot be deleted.");
            }

            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw HttpErrors.Translate(ex, Base);
        }
    }

    // 400 is the API refusing the agent itself (the reserved Human name); surface its reason the way the
    // local service does, as an InvalidOperationException the UI shows.
    private static async Task ThrowIfRefusedAsync(HttpResponseMessage resp)
    {
        if (resp.StatusCode is not (HttpStatusCode.BadRequest or HttpStatusCode.Conflict)) return;
        Dictionary<string, string>? problem = null;
        try { problem = await resp.Content.ReadFromJsonAsync<Dictionary<string, string>>(); }
        catch (System.Text.Json.JsonException) { }
        throw new InvalidOperationException(
            problem is not null && problem.TryGetValue("error", out var msg) ? msg : "The server refused the agent.");
    }
}
