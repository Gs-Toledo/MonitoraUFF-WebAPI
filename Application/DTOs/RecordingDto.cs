namespace MonitoraUFF_API.Application.DTOs;

public class RecordingDto
{
    public string EventId { get; set; }
    public int CameraId { get; set; }
    public int ZoneminderInstanceId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public double LengthSeconds { get; set; }

    // Links assinados e temporários do backend: a interface nunca acessa a instância.
    public string VideoUrl { get; set; }
    public string DownloadUrl { get; set; }
}

public class RecordingsResponseDto
{
    /// <summary>Falso quando a instância não respondeu e a lista vem só do catálogo.</summary>
    public bool InstanceReachable { get; set; }
    public List<RecordingDto> Recordings { get; set; } = new();
}
