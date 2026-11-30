using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Interfaces;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Infrastructure.Services;

/// <summary>
/// Replicação por busca (pull) dos metadados das instâncias para o banco central.
/// É usada pela sincronização periódica e, sob demanda, pela busca e pela exportação.
/// </summary>
public class RecordingCatalogService : IRecordingCatalogService
{
    private readonly IZoneMinderService _zoneMinder;
    private readonly ICameraRepository _cameras;
    private readonly IRecordingRepository _recordings;
    private readonly ILogger<RecordingCatalogService> _logger;

    public RecordingCatalogService(IZoneMinderService zoneMinder, ICameraRepository cameras,
        IRecordingRepository recordings, ILogger<RecordingCatalogService> logger)
    {
        _zoneMinder = zoneMinder;
        _cameras = cameras;
        _recordings = recordings;
        _logger = logger;
    }

    public async Task<int> SyncCamerasAsync(ZoneminderInstance instance, CancellationToken ct = default)
    {
        var monitors = await _zoneMinder.GetMonitorsAsync(instance, ct);
        var existing = (await _cameras.GetByZoneminderInstanceIdAsync(instance.Id)).ToList();
        var changes = 0;

        foreach (var monitor in monitors)
        {
            var camera = existing.FirstOrDefault(c => c.ZmMonitorId == monitor.Id);
            if (camera is null)
            {
                await _cameras.AddAsync(new Camera
                {
                    ZoneminderInstanceId = instance.Id,
                    ZmMonitorId = monitor.Id,
                    Name = monitor.Name,
                    Url = string.Empty,
                    IsSavingRecords = monitor.IsRecording,
                    IsActive = true
                });
                changes++;
            }
            else if (camera.Name != monitor.Name || camera.IsSavingRecords != monitor.IsRecording || !camera.IsActive)
            {
                camera.Name = monitor.Name;
                camera.IsSavingRecords = monitor.IsRecording;
                camera.IsActive = true;
                await _cameras.UpdateAsync(camera);
                changes++;
            }
        }

        // Monitores removidos da instância: a câmera é mantida, com suas gravações, mas sai da listagem.
        var monitorIds = monitors.Select(m => m.Id).ToHashSet();
        foreach (var camera in existing.Where(c => c.IsActive && !monitorIds.Contains(c.ZmMonitorId)))
        {
            camera.IsActive = false;
            await _cameras.UpdateAsync(camera);
            changes++;
        }

        return changes;
    }

    public async Task<int> SyncRecordingsAsync(ZoneminderInstance instance, Camera camera, DateTime from, DateTime to,
        CancellationToken ct = default)
    {
        var events = await _zoneMinder.GetEventsAsync(instance, camera.ZmMonitorId, from, to, ct);

        // Só entram no catálogo eventos encerrados e com vídeo: um evento em andamento ainda
        // não tem fim definido, e um evento só com JPEGs não pode ser baixado como MP4.
        var candidates = events.Where(e => e.EndTime is not null && e.HasVideo).ToList();
        var known = await _recordings.GetKnownEventIdsAsync(camera.Id, candidates.Select(e => e.Id));

        var newRecordings = candidates
            .Where(e => !known.Contains(e.Id))
            .Select(e => new Recording
            {
                CameraId = camera.Id,
                EventId = e.Id,
                StartTime = e.StartTime,
                EndTime = e.EndTime!.Value,
                RecordingUrl = $"/api/recordings/camera/{camera.Id}/event/{e.Id}"
            })
            .ToList();

        if (newRecordings.Count > 0)
        {
            await _recordings.AddRangeAsync(newRecordings);
            _logger.LogInformation("{Count} gravações novas da câmera {CameraName} catalogadas.", newRecordings.Count, camera.Name);
        }

        return newRecordings.Count;
    }

    public async Task<CatalogQueryResult> GetRecordingsAsync(ZoneminderInstance instance, Camera camera, DateTime from, DateTime to,
        CancellationToken ct = default)
    {
        var reachable = true;
        try
        {
            await SyncRecordingsAsync(instance, camera, from, to, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            reachable = false;
            _logger.LogWarning(ex, "Instância {InstanceUrl} indisponível; respondendo com o catálogo existente.", instance.UrlServer);
        }

        var recordings = await _recordings.GetByCameraAndPeriodAsync(camera.Id, from, to);
        return new CatalogQueryResult(recordings, reachable);
    }
}
