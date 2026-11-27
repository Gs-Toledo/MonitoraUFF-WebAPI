using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Core.Interfaces;

/// <summary>
/// Gera e valida links de mídia de curta duração. O elemento de vídeo do navegador não
/// envia cabeçalhos, então o vídeo é entregue por URL; em vez de expor o token de sessão
/// na URL, cada link autoriza um único recurso por tempo limitado.
/// </summary>
public interface IMediaLinkService
{
    string CreateVideoUrl(int instanceId, int cameraId, string eventId, bool download);
    string CreateLiveUrl(int instanceId, int cameraId);
    bool TryRead(string token, out MediaTicket? ticket);
}
