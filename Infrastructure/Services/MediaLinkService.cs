using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using MonitoraUFF_API.Core.Interfaces;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Infrastructure.Services;

/// <summary>
/// Links de mídia protegidos pela Data Protection API do ASP.NET Core: o conteúdo é
/// cifrado e autenticado, e a validade é verificada na leitura. Não exige chave própria.
/// </summary>
public class MediaLinkService : IMediaLinkService
{
    private readonly ITimeLimitedDataProtector _protector;
    private readonly TimeSpan _lifetime;

    public MediaLinkService(IDataProtectionProvider provider, IConfiguration configuration)
    {
        _protector = provider.CreateProtector("MonitoraUFF.MediaLinks.v1").ToTimeLimitedDataProtector();
        _lifetime = TimeSpan.FromMinutes(configuration.GetValue("Media:LinkLifetimeMinutes", 60));
    }

    public string CreateVideoUrl(int instanceId, int cameraId, string eventId, bool download) =>
        $"/api/media/video?t={Protect(new MediaTicket("video", instanceId, cameraId, eventId, download))}";

    public string CreateLiveUrl(int instanceId, int cameraId) =>
        $"/api/media/live?t={Protect(new MediaTicket("live", instanceId, cameraId, null, false))}";

    public bool TryRead(string token, out MediaTicket? ticket)
    {
        try
        {
            ticket = JsonSerializer.Deserialize<MediaTicket>(_protector.Unprotect(token));
            return ticket is not null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            ticket = null;
            return false;
        }
    }

    private string Protect(MediaTicket ticket) =>
        Uri.EscapeDataString(_protector.Protect(JsonSerializer.Serialize(ticket), _lifetime));
}
