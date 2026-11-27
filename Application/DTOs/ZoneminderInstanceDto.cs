namespace MonitoraUFF_API.Application.DTOs;

// A senha é omitida de propósito: nunca sai do backend.
public class ZoneminderInstanceDto
{
    public int Id { get; set; }
    public string UrlServer { get; set; }
    public string User { get; set; }
}
