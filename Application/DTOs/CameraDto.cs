namespace MonitoraUFF_API.Application.DTOs;

/// <summary>
/// Câmera como vista pela interface. Não inclui endereço nem credenciais da instância:
/// a interface identifica a câmera pelo par (ZoneminderInstanceId, Id) e recebe o vídeo
/// ao vivo por um link assinado do próprio backend.
/// </summary>
public class CameraDto
{
    public int Id { get; set; }
    public int ZoneminderInstanceId { get; set; }
    public string Name { get; set; }
    public string? Coordinates { get; set; }
    public bool IsSavingRecords { get; set; }
    public string LiveUrl { get; set; }
}
