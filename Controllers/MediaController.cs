using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using MonitoraUFF_API.Application;
using MonitoraUFF_API.Core.Interfaces;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Controllers;

/// <summary>
/// Repasse de vídeo das instâncias para o navegador. O acesso é autorizado pelo link
/// assinado (parâmetro t), e não pelo token de sessão, porque o elemento de vídeo do
/// navegador não envia cabeçalhos. A interface nunca recebe endereço nem token de instância.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/media")]
public class MediaController : ControllerBase
{
    private readonly IMediaLinkService _links;
    private readonly IZoneminderRepository _instances;
    private readonly ICameraRepository _cameras;
    private readonly IRecordingRepository _recordings;
    private readonly IZoneMinderService _zoneMinder;
    private readonly ILogger<MediaController> _logger;

    public MediaController(IMediaLinkService links, IZoneminderRepository instances, ICameraRepository cameras,
        IRecordingRepository recordings, IZoneMinderService zoneMinder, ILogger<MediaController> logger)
    {
        _links = links;
        _instances = instances;
        _cameras = cameras;
        _recordings = recordings;
        _zoneMinder = zoneMinder;
        _logger = logger;
    }

    /// <summary>MP4 de um evento, com suporte a Range para avançar e retroceder (RF08, RF09).</summary>
    [HttpGet("video")]
    public async Task Video([FromQuery(Name = "t")] string token, CancellationToken ct)
    {
        if (!_links.TryRead(token, out var ticket) || ticket is not { Kind: "video", EventId: not null })
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var (instance, camera) = await ResolveAsync(ticket);
        if (instance is null || camera is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (ticket.Download)
        {
            var recording = await _recordings.FindByEventIdAsync(camera.Id, ticket.EventId);
            var fileName = recording is null
                ? $"{RecordingFileName.Sanitize(camera.Name)}-{ticket.EventId}.mp4"
                : RecordingFileName.Format(recording.StartTime, recording.EndTime, camera.Name);
            Response.Headers[HeaderNames.ContentDisposition] =
                new ContentDispositionHeaderValue("attachment") { FileNameStar = fileName }.ToString();
        }

        await RelayAsync(() => _zoneMinder.OpenVideoAsync(instance, ticket.EventId, Request.Headers.Range.ToString(), ct), ct);
    }

    /// <summary>Fluxo MJPEG ao vivo de uma câmera.</summary>
    [HttpGet("live")]
    public async Task Live([FromQuery(Name = "t")] string token, CancellationToken ct)
    {
        if (!_links.TryRead(token, out var ticket) || ticket is not { Kind: "live" })
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var (instance, camera) = await ResolveAsync(ticket);
        if (instance is null || camera is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        Response.Headers[HeaderNames.CacheControl] = "no-store";
        await RelayAsync(() => _zoneMinder.OpenLiveStreamAsync(instance, camera.ZmMonitorId, ct), ct);
    }

    private async Task<(Core.Entities.ZoneminderInstance?, Core.Entities.Camera?)> ResolveAsync(MediaTicket ticket)
    {
        var camera = await _cameras.GetByIdAsync(ticket.CameraId);
        if (camera is null || camera.ZoneminderInstanceId != ticket.InstanceId)
        {
            return (null, null);
        }
        return (await _instances.GetByIdAsync(ticket.InstanceId), camera);
    }

    /// <summary>Copia o fluxo da instância para a resposta, sem carregá-lo em memória.</summary>
    private async Task RelayAsync(Func<Task<ZmStream>> open, CancellationToken ct)
    {
        ZmStream stream;
        try
        {
            stream = await open();
        }
        catch (HttpRequestException ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Falha ao abrir mídia na instância.");
            Response.StatusCode = ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.RequestedRangeNotSatisfiable
                ? (int)ex.StatusCode
                : StatusCodes.Status502BadGateway;
            return;
        }

        await using (stream)
        {
            Response.StatusCode = stream.StatusCode;
            Response.ContentType = stream.ContentType;
            Response.ContentLength = stream.ContentLength;
            if (stream.ContentRange is not null)
            {
                Response.Headers[HeaderNames.ContentRange] = stream.ContentRange;
            }
            if (stream.AcceptRanges is not null)
            {
                Response.Headers[HeaderNames.AcceptRanges] = stream.AcceptRanges;
            }

            try
            {
                await stream.Body.CopyToAsync(Response.Body, ct);
            }
            catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or IOException)
            {
                // O navegador fechou a conexão (comum ao avançar o vídeo ou sair da tela).
            }
        }
    }
}
