using Microsoft.AspNetCore.Mvc;
using MonitoraUFF_API.Application;
using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.Controllers;

[ApiController]
[Route("api/recordings")]
public class RecordingsController : ControllerBase
{
    // Limita o intervalo de uma consulta para não sobrecarregar as instâncias.
    private static readonly TimeSpan MaxWindow = TimeSpan.FromDays(31);

    private readonly ICameraRepository _cameraRepository;
    private readonly IZoneminderRepository _zoneminderRepository;
    private readonly IRecordingRepository _recordingRepository;
    private readonly IRecordingCatalogService _catalog;
    private readonly IMediaLinkService _links;

    public RecordingsController(ICameraRepository cameraRepository, IZoneminderRepository zoneminderRepository,
        IRecordingRepository recordingRepository, IRecordingCatalogService catalog, IMediaLinkService links)
    {
        _cameraRepository = cameraRepository;
        _zoneminderRepository = zoneminderRepository;
        _recordingRepository = recordingRepository;
        _catalog = catalog;
        _links = links;
    }

    /// <summary>
    /// Gravações de uma câmera no intervalo (RF06). Sem intervalo, considera o dia corrente.
    /// O intervalo é sincronizado sob demanda com a instância e a resposta vem do catálogo.
    /// </summary>
    [HttpGet("instance/{instanceId:int}/camera/{cameraId:int}")]
    public async Task<ActionResult<RecordingsResponseDto>> GetRecordingsForCamera(int instanceId, int cameraId,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var start = from ?? DateTime.Today;
        var end = to ?? start.AddDays(1);
        if (end <= start || end - start > MaxWindow)
        {
            return BadRequest($"Intervalo inválido: o fim deve ser posterior ao início e o período não pode passar de {MaxWindow.TotalDays} dias.");
        }

        var camera = await _cameraRepository.GetByIdAsync(cameraId);
        if (camera is null || camera.ZoneminderInstanceId != instanceId)
        {
            return NotFound("Câmera não encontrada nesta instância do ZoneMinder.");
        }

        var instance = await _zoneminderRepository.GetByIdAsync(instanceId);
        if (instance is null)
        {
            return NotFound("Instância do ZoneMinder não encontrada.");
        }

        var result = await _catalog.GetRecordingsAsync(instance, camera, start, end, ct);
        return Ok(new RecordingsResponseDto
        {
            InstanceReachable = result.InstanceReachable,
            Recordings = result.Recordings.Select(r => r.ToDto(camera, _links)).ToList()
        });
    }

    /// <summary>Uma gravação catalogada, com links de reprodução e download.</summary>
    [HttpGet("camera/{cameraId:int}/event/{eventId}")]
    public async Task<ActionResult<RecordingDto>> GetRecording(int cameraId, string eventId)
    {
        var camera = await _cameraRepository.GetByIdAsync(cameraId);
        var recording = camera is null ? null : await _recordingRepository.FindByEventIdAsync(cameraId, eventId);
        return recording is null ? NotFound() : Ok(recording.ToDto(camera!, _links));
    }
}
