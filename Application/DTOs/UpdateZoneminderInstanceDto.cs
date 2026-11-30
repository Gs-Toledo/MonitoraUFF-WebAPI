using System.ComponentModel.DataAnnotations;

namespace MonitoraUFF_API.Application.DTOs;

public class UpdateZoneminderInstanceDto
{
    [Required, Url] public string UrlServer { get; set; }
    [Required] public string User { get; set; }

    // Obrigatória no cadastro; na edição, em branco mantém a senha atual.
    public string? Password { get; set; }
}
