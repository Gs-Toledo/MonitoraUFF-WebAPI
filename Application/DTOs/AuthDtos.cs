using System.ComponentModel.DataAnnotations;

namespace MonitoraUFF_API.Application.DTOs;

public class LoginRequestDto
{
    [Required] public string UserName { get; set; } = string.Empty;
    [Required] public string Password { get; set; } = string.Empty;
}

public class RefreshRequestDto
{
    [Required] public string RefreshToken { get; set; } = string.Empty;
}
