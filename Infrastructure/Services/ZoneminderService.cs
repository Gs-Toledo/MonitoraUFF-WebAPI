using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Interfaces;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Infrastructure.Services;

/// <summary>
/// Cliente das APIs das instâncias ZoneMinder. Registrado como singleton para que o
/// cache de tokens seja compartilhado por todas as requisições e pela sincronização.
/// </summary>
public class ZoneMinderService : IZoneMinderService
{
    public const string VideoClientName = "ZoneminderVideoClient";
    public const string LiveClientName = "ZoneminderLiveClient";

    // Renova o token de acesso quando faltar menos que isso para expirar.
    private static readonly TimeSpan RenewalMargin = TimeSpan.FromMinutes(5);
    private const string ZmDateFormat = "yyyy-MM-dd HH:mm:ss";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ZoneMinderService> _logger;
    private readonly TimeProvider _time;

    private readonly ConcurrentDictionary<int, ZmCredentials> _credentials = new();
    private readonly ConcurrentDictionary<int, SemaphoreSlim> _authLocks = new();

    // Versões até a 1.34 usam StartTime/EndTime; as mais recentes, StartDateTime/EndDateTime.
    // Guarda, por instância, o nome de campo que funcionou.
    private readonly ConcurrentDictionary<int, string> _startFieldByInstance = new();

    private sealed record ZmCredentials(
        string AccessToken,
        DateTimeOffset AccessExpiresAt,
        string? RefreshToken,
        DateTimeOffset RefreshExpiresAt);

    public ZoneMinderService(IHttpClientFactory httpClientFactory, ILogger<ZoneMinderService> logger, TimeProvider time)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _time = time;
    }

    // ------------------------------------------------------------------ monitores

    public async Task<IReadOnlyList<ZmMonitor>> GetMonitorsAsync(ZoneminderInstance instance, CancellationToken ct = default)
    {
        using var response = await SendAuthorizedAsync(instance,
            token => $"{BaseUrl(instance)}/api/monitors.json?token={token}",
            Options.DefaultName, HttpCompletionOption.ResponseContentRead, null, ct);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var monitors = new List<ZmMonitor>();
        foreach (var item in json.GetProperty("monitors").EnumerateArray())
        {
            var monitor = item.GetProperty("Monitor");
            if (!int.TryParse(ReadString(monitor, "Id"), out var id))
            {
                continue;
            }

            monitors.Add(new ZmMonitor(id, ReadString(monitor, "Name") ?? $"Monitor {id}", IsRecording(monitor)));
        }

        return monitors;
    }

    private static bool IsRecording(JsonElement monitor)
    {
        // ZoneMinder 1.37+: campo Recording (None, OnMotion, Always).
        var recording = ReadString(monitor, "Recording");
        if (recording is not null)
        {
            return !string.Equals(recording, "None", StringComparison.OrdinalIgnoreCase);
        }

        // Até a 1.36: campo Function. Monitor e Nodect apenas exibem ou analisam.
        var function = ReadString(monitor, "Function");
        return function is "Record" or "Mocord" or "Modect";
    }

    // ------------------------------------------------------------------ eventos

    public async Task<IReadOnlyList<ZmEvent>> GetEventsAsync(ZoneminderInstance instance, int monitorId,
        DateTime from, DateTime to, CancellationToken ct = default)
    {
        var preferred = _startFieldByInstance.GetValueOrDefault(instance.Id, "StartDateTime");
        var candidates = preferred == "StartDateTime"
            ? new[] { "StartDateTime", "StartTime" }
            : new[] { "StartTime", "StartDateTime" };

        HttpStatusCode? lastStatus = null;
        foreach (var startField in candidates)
        {
            var (events, status) = await QueryEventsAsync(instance, monitorId, from, to, startField, ct);
            if (events is not null)
            {
                _startFieldByInstance[instance.Id] = startField;
                return events;
            }
            lastStatus = status;
        }

        throw new HttpRequestException(
            $"A instância {instance.UrlServer} recusou a consulta de eventos (HTTP {(int?)lastStatus}).",
            null, lastStatus);
    }

    private async Task<(List<ZmEvent>? Events, HttpStatusCode Status)> QueryEventsAsync(
        ZoneminderInstance instance, int monitorId, DateTime from, DateTime to, string startField, CancellationToken ct)
    {
        var endField = startField == "StartDateTime" ? "EndDateTime" : "EndTime";

        // Eventos que se sobrepõem ao intervalo: terminam depois do início e começam antes do fim.
        // Os filtros são segmentos do caminho; os espaços precisam ser codificados como %20.
        var filter = $"MonitorId:{monitorId}" +
                     $"/{endField} >=:{from.ToString(ZmDateFormat, CultureInfo.InvariantCulture)}" +
                     $"/{startField} <=:{to.ToString(ZmDateFormat, CultureInfo.InvariantCulture)}";
        filter = filter.Replace(" ", "%20");

        var events = new List<ZmEvent>();
        var page = 1;
        var pageCount = 1;
        do
        {
            var currentPage = page;
            using var response = await SendAuthorizedAsync(instance,
                token => $"{BaseUrl(instance)}/api/events/index/{filter}.json?page={currentPage}&token={token}",
                Options.DefaultName, HttpCompletionOption.ResponseContentRead, null, ct);

            if (!response.IsSuccessStatusCode)
            {
                // Na primeira página, um erro costuma indicar nome de campo de outra versão.
                if (page == 1)
                {
                    return (null, response.StatusCode);
                }
                response.EnsureSuccessStatusCode();
            }

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            foreach (var item in json.GetProperty("events").EnumerateArray())
            {
                var parsed = ParseEvent(item.GetProperty("Event"));
                if (parsed is not null)
                {
                    events.Add(parsed);
                }
            }

            if (json.TryGetProperty("pagination", out var pagination) &&
                int.TryParse(ReadString(pagination, "pageCount"), out var count))
            {
                pageCount = count;
            }
            page++;
        } while (page <= pageCount);

        return (events, HttpStatusCode.OK);
    }

    private static ZmEvent? ParseEvent(JsonElement e)
    {
        var id = ReadString(e, "Id");
        var start = ParseZmDate(ReadString(e, "StartDateTime", "StartTime"));
        if (id is null || start is null)
        {
            return null;
        }

        var end = ParseZmDate(ReadString(e, "EndDateTime", "EndTime"));
        double.TryParse(ReadString(e, "Length"), NumberStyles.Any, CultureInfo.InvariantCulture, out var length);
        int.TryParse(ReadString(e, "Frames"), out var frames);

        // DefaultVideo é o nome do MP4 do evento; vazio quando o evento só tem JPEGs.
        // Versões que não expõem o campo são tratadas como tendo vídeo.
        var hasVideo = !e.TryGetProperty("DefaultVideo", out _) || !string.IsNullOrEmpty(ReadString(e, "DefaultVideo"));

        return new ZmEvent(id, ReadString(e, "Name") ?? $"Event-{id}", start.Value, end, length, frames, hasVideo);
    }

    // ------------------------------------------------------------------ vídeo

    public async Task<ZmStream> OpenVideoAsync(ZoneminderInstance instance, string eventId, string? range, CancellationToken ct = default)
    {
        var response = await SendAuthorizedAsync(instance,
            token => $"{BaseUrl(instance)}/index.php?mode=mp4&view=view_video&eid={Uri.EscapeDataString(eventId)}&token={token}",
            VideoClientName, HttpCompletionOption.ResponseHeadersRead,
            request =>
            {
                if (!string.IsNullOrEmpty(range))
                {
                    request.Headers.TryAddWithoutValidation("Range", range);
                }
            }, ct);

        return await ToStreamAsync(response, "video/mp4", ct);
    }

    public async Task<ZmStream> OpenLiveStreamAsync(ZoneminderInstance instance, int monitorId, CancellationToken ct = default)
    {
        var connKey = Random.Shared.Next(1, 999_999);
        var response = await SendAuthorizedAsync(instance,
            token => $"{BaseUrl(instance)}/cgi-bin/nph-zms?mode=jpeg&monitor={monitorId}&scale=100&maxfps=10&buffer=1000&connkey={connKey}&token={token}",
            LiveClientName, HttpCompletionOption.ResponseHeadersRead, null, ct);

        return await ToStreamAsync(response, "multipart/x-mixed-replace", ct);
    }

    private static async Task<ZmStream> ToStreamAsync(HttpResponseMessage response, string fallbackType, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"A instância respondeu HTTP {(int)status}.", null, status);
        }

        var body = await response.Content.ReadAsStreamAsync(ct);
        return new ZmStream(
            body,
            response,
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString() ?? fallbackType,
            response.Content.Headers.ContentLength,
            response.Content.Headers.ContentRange?.ToString(),
            response.Headers.AcceptRanges.Count > 0 ? string.Join(", ", response.Headers.AcceptRanges) : null);
    }

    // ------------------------------------------------------------------ autenticação

    /// <summary>
    /// Envia uma requisição autenticada. A API do ZoneMinder exige o token como parâmetro
    /// da URL. Se a instância recusar o token (HTTP 401), renova as credenciais e tenta
    /// uma única vez mais.
    /// </summary>
    private async Task<HttpResponseMessage> SendAuthorizedAsync(ZoneminderInstance instance, Func<string, string> buildUrl,
        string clientName, HttpCompletionOption completion, Action<HttpRequestMessage>? configure, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await GetAccessTokenAsync(instance, forceRenew: attempt > 0, ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, buildUrl(Uri.EscapeDataString(token)));
            configure?.Invoke(request);

            var client = _httpClientFactory.CreateClient(clientName);
            var response = await client.SendAsync(request, completion, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                response.Dispose();
                continue;
            }
            return response;
        }
    }

    private async Task<string> GetAccessTokenAsync(ZoneminderInstance instance, bool forceRenew, CancellationToken ct)
    {
        if (!forceRenew && TryGetValidToken(instance.Id, out var cached))
        {
            return cached;
        }

        // Evita que várias requisições simultâneas façam login na mesma instância.
        var gate = _authLocks.GetOrAdd(instance.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (!forceRenew && TryGetValidToken(instance.Id, out cached))
            {
                return cached;
            }

            ZmCredentials? renewed = null;
            if (_credentials.TryGetValue(instance.Id, out var current) &&
                current.RefreshToken is not null &&
                current.RefreshExpiresAt - _time.GetUtcNow() > RenewalMargin)
            {
                // Renovação pelo token de renovação: não reenvia usuário e senha.
                renewed = await RequestTokenAsync(instance, new() { ["token"] = current.RefreshToken }, current, ct);
            }

            renewed ??= await RequestTokenAsync(instance,
                new() { ["user"] = instance.User, ["pass"] = instance.Password }, null, ct);

            if (renewed is null)
            {
                _credentials.TryRemove(instance.Id, out _);
                throw new HttpRequestException($"Falha ao autenticar na instância {instance.UrlServer}.");
            }

            _credentials[instance.Id] = renewed;
            return renewed.AccessToken;
        }
        finally
        {
            gate.Release();
        }
    }

    private bool TryGetValidToken(int instanceId, out string token)
    {
        if (_credentials.TryGetValue(instanceId, out var credentials) &&
            credentials.AccessExpiresAt - _time.GetUtcNow() > RenewalMargin)
        {
            token = credentials.AccessToken;
            return true;
        }

        token = string.Empty;
        return false;
    }

    private async Task<ZmCredentials?> RequestTokenAsync(ZoneminderInstance instance, Dictionary<string, string> form,
        ZmCredentials? previous, CancellationToken ct)
    {
        var isRefresh = previous is not null;
        try
        {
            var client = _httpClientFactory.CreateClient();
            using var response = await client.PostAsync($"{BaseUrl(instance)}/api/host/login.json",
                new FormUrlEncodedContent(form), ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("{Operation} recusado pela instância {InstanceUrl}: HTTP {Status}.",
                    isRefresh ? "Renovação de token" : "Login", instance.UrlServer, (int)response.StatusCode);
                return null;
            }

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
            var accessToken = ReadString(json, "access_token");
            if (string.IsNullOrEmpty(accessToken))
            {
                // Sem access_token: ZoneMinder anterior à 1.34 ou AUTH_HASH_SECRET não configurado.
                _logger.LogError("A instância {InstanceUrl} não devolveu access_token. Verifique a versão (1.34+) " +
                                 "e o parâmetro AUTH_HASH_SECRET.", instance.UrlServer);
                return null;
            }

            var now = _time.GetUtcNow();
            var accessSeconds = ReadInt(json, "access_token_expires") ?? 3600;
            var refreshToken = ReadString(json, "refresh_token") ?? previous?.RefreshToken;
            var refreshExpiresAt = ReadInt(json, "refresh_token_expires") is int refreshSeconds
                ? now.AddSeconds(refreshSeconds)
                : previous?.RefreshExpiresAt ?? now;

            _logger.LogInformation("{Operation} bem-sucedido na instância {InstanceUrl}.",
                isRefresh ? "Renovação de token" : "Login", instance.UrlServer);
            return new ZmCredentials(accessToken, now.AddSeconds(accessSeconds), refreshToken, refreshExpiresAt);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogError(ex, "Falha ao obter token da instância {InstanceUrl}.", instance.UrlServer);
            return null;
        }
    }

    // ------------------------------------------------------------------ utilitários

    private static string BaseUrl(ZoneminderInstance instance) => instance.UrlServer.TrimEnd('/');

    /// <summary>Lê a primeira propriedade existente e não nula, aceitando texto ou número.</summary>
    private static string? ReadString(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value))
            {
                switch (value.ValueKind)
                {
                    case JsonValueKind.String:
                        return value.GetString();
                    case JsonValueKind.Number:
                    case JsonValueKind.True:
                    case JsonValueKind.False:
                        return value.GetRawText();
                }
            }
        }
        return null;
    }

    private static int? ReadInt(JsonElement obj, string name) =>
        int.TryParse(ReadString(obj, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static DateTime? ParseZmDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        if (DateTime.TryParseExact(value, ZmDateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : null;
    }
}
