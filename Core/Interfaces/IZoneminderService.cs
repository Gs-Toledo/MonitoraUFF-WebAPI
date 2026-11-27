using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Core.Interfaces;

/// <summary>
/// Único ponto do sistema que conversa com as instâncias ZoneMinder. Cuida da
/// autenticação (login, renovação e cache dos tokens) e das diferenças entre versões.
/// </summary>
public interface IZoneMinderService
{
    Task<IReadOnlyList<ZmMonitor>> GetMonitorsAsync(ZoneminderInstance instance, CancellationToken ct = default);

    /// <summary>Eventos encerrados do monitor que se sobrepõem ao intervalo, percorrendo todas as páginas.</summary>
    Task<IReadOnlyList<ZmEvent>> GetEventsAsync(ZoneminderInstance instance, int monitorId,
        DateTime from, DateTime to, CancellationToken ct = default);

    /// <summary>Abre o MP4 de um evento, repassando o cabeçalho Range quando informado.</summary>
    Task<ZmStream> OpenVideoAsync(ZoneminderInstance instance, string eventId, string? range, CancellationToken ct = default);

    /// <summary>Abre o fluxo MJPEG ao vivo de um monitor.</summary>
    Task<ZmStream> OpenLiveStreamAsync(ZoneminderInstance instance, int monitorId, CancellationToken ct = default);
}
