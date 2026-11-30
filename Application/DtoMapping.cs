using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.Application;

public static class DtoMapping
{
    public static CameraDto ToDto(this Camera camera, IMediaLinkService links) => new()
    {
        Id = camera.Id,
        ZoneminderInstanceId = camera.ZoneminderInstanceId,
        Name = camera.Name,
        Coordinates = camera.Coordinates,
        IsSavingRecords = camera.IsSavingRecords,
        LiveUrl = links.CreateLiveUrl(camera.ZoneminderInstanceId, camera.Id)
    };

    public static RecordingDto ToDto(this Recording recording, Camera camera, IMediaLinkService links) => new()
    {
        EventId = recording.EventId,
        CameraId = camera.Id,
        ZoneminderInstanceId = camera.ZoneminderInstanceId,
        StartTime = recording.StartTime,
        EndTime = recording.EndTime,
        LengthSeconds = (recording.EndTime - recording.StartTime).TotalSeconds,
        VideoUrl = links.CreateVideoUrl(camera.ZoneminderInstanceId, camera.Id, recording.EventId, download: false),
        DownloadUrl = links.CreateVideoUrl(camera.ZoneminderInstanceId, camera.Id, recording.EventId, download: true)
    };

    public static ZoneminderInstanceDto ToDto(this ZoneminderInstance instance) => new()
    {
        Id = instance.Id,
        UrlServer = instance.UrlServer,
        User = instance.User
    };
}
