using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.BearerToken;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Application.Security;

namespace MonitoraUFF_API.Controllers;

/// <summary>
/// Autenticação dos operadores no backend. A interface só conhece este serviço; as
/// credenciais e os tokens das instâncias ZoneMinder nunca chegam ao navegador.
/// A resposta segue o formato do esquema BearerToken do ASP.NET Core:
/// { tokenType, accessToken, expiresIn, refreshToken }.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly OperatorCredentialStore _operators;
    private readonly IOptionsMonitor<BearerTokenOptions> _bearerOptions;
    private readonly TimeProvider _time;

    public AuthController(OperatorCredentialStore operators, IOptionsMonitor<BearerTokenOptions> bearerOptions, TimeProvider time)
    {
        _operators = operators;
        _bearerOptions = bearerOptions;
        _time = time;
    }

    [HttpPost("login")]
    public IActionResult Login(LoginRequestDto request)
    {
        if (!_operators.Validate(request.UserName, request.Password))
        {
            return Unauthorized();
        }

        return SignIn(CreatePrincipal(request.UserName), BearerTokenDefaults.AuthenticationScheme);
    }

    [HttpPost("refresh")]
    public IActionResult Refresh(RefreshRequestDto request)
    {
        var options = _bearerOptions.Get(BearerTokenDefaults.AuthenticationScheme);
        var ticket = options.RefreshTokenProtector.Unprotect(request.RefreshToken);

        if (ticket?.Properties.ExpiresUtc is not { } expiresUtc || _time.GetUtcNow() >= expiresUtc)
        {
            return Unauthorized();
        }

        // O operador pode ter sido removido da configuração depois do login.
        var userName = ticket.Principal.Identity?.Name;
        if (userName is null || !_operators.Exists(userName))
        {
            return Unauthorized();
        }

        return SignIn(CreatePrincipal(userName), BearerTokenDefaults.AuthenticationScheme);
    }

    private static ClaimsPrincipal CreatePrincipal(string userName) =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, userName) }, BearerTokenDefaults.AuthenticationScheme));
}
