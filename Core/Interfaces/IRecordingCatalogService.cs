using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Models;

namespace MonitoraUFF_API.Core.Interfaces;

/// <summary>Mantém o catálogo central (câmeras e metadados de gravações) em sincronia com as instâncias.</summary>
public interface IRecordingCatalogService
{
    /// <summary>Importa os monitores da instância como câmeras e marca como inativas as que deixaram de existir.</summary>
    Task<int> SyncCamerasAsync(ZoneminderInstance instance, CancellationToken ct = default);

    /// <summary>Insere no catálogo os eventos encerrados e com vídeo ainda desconhecidos no intervalo.</summary>
    Task<int> SyncRecordingsAsync(ZoneminderInstance instance, Camera camera, DateTime from, DateTime to, CancellationToken ct = default);

    /// <summary>
    /// Sincroniza o intervalo sob demanda e responde a partir do catálogo. Se a instância
    /// estiver indisponível, responde com o que já estava catalogado.
    /// </summary>
    Task<CatalogQueryResult> GetRecordingsAsync(ZoneminderInstance instance, Camera camera, DateTime from, DateTime to, CancellationToken ct = default);
}
