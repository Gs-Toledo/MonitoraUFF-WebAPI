using MonitoraUFF_API.Core.Entities;

namespace MonitoraUFF_API.Core.Interfaces;

public interface IRecordingRepository
{
    Task<Recording> GetByIdAsync(int id);
    Task<IEnumerable<Recording>> GetAllAsync();
    Task<IEnumerable<Recording>> GetByCameraIdAsync(int cameraId);

    /// <summary>Gravações da câmera que se sobrepõem ao intervalo, em ordem cronológica.</summary>
    Task<IReadOnlyList<Recording>> GetByCameraAndPeriodAsync(int cameraId, DateTime from, DateTime to);

    /// <summary>Dos identificadores informados, os que já estão catalogados para a câmera.</summary>
    Task<HashSet<string>> GetKnownEventIdsAsync(int cameraId, IEnumerable<string> eventIds);

    Task<DateTime?> GetLatestStartTimeAsync(int cameraId);
    Task AddAsync(Recording entity);
    Task AddRangeAsync(IEnumerable<Recording> entities);
    Task UpdateAsync(Recording entity);
    Task DeleteAsync(int id);
    Task<Recording> FindByEventIdAsync(int cameraId, string eventId);
}
