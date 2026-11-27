namespace MonitoraUFF_API.Application.Security;

/// <summary>Seção "Auth" da configuração.</summary>
public class AuthOptions
{
    public int AccessTokenMinutes { get; set; } = 60;
    public int RefreshTokenHours { get; set; } = 12;

    /// <summary>
    /// Operadores autorizados. As senhas ficam apenas como hash; configure-as fora do
    /// repositório (user-secrets ou variáveis de ambiente).
    /// </summary>
    public List<AuthUser> Users { get; set; } = new();
}

public class AuthUser
{
    public string UserName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
}
