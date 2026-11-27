using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.BackgroundServices;

/// <summary>Seção "Sync" da configuração.</summary>
public class SyncOptions
{
    /// <summary>Intervalo entre ciclos de sincronização.</summary>
    public int IntervalMinutes { get; set; } = 15;

    /// <summary>Quantos dias buscar para uma câmera que ainda não tem nada no catálogo.</summary>
    public int InitialLookbackDays { get; set; } = 7;
}

/// <summary>
/// Sincronização periódica do catálogo: a cada ciclo, importa as câmeras de cada instância
/// e os eventos novos de cada câmera. Falhas são isoladas por instância e por câmera.
/// </summary>
public class RecordingSyncService : BackgroundService
{
    // Reconsulta um trecho já catalogado para não perder eventos que terminaram depois do ciclo anterior.
    private static readonly TimeSpan Overlap = TimeSpan.FromHours(1);

    private readonly ILogger<RecordingSyncService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly SyncOptions _options;

    public RecordingSyncService(ILogger<RecordingSyncService> logger, IServiceScopeFactory scopeFactory,
        Microsoft.Extensions.Options.IOptions<SyncOptions> options)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _options = options.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes));
        _logger.LogInformation("Sincronização do catálogo iniciada; intervalo de {Interval}.", interval);

        using var timer = new PeriodicTimer(interval);
        do
        {
            await RunCycleAsync(stoppingToken);
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        // O serviço é singleton e os repositórios têm ciclo por requisição: cada ciclo cria
        // seu próprio escopo, para não compartilhar o mesmo contexto de banco entre ciclos.
        using var scope = _scopeFactory.CreateScope();
        var instances = scope.ServiceProvider.GetRequiredService<IZoneminderRepository>();
        var cameras = scope.ServiceProvider.GetRequiredService<ICameraRepository>();
        var recordings = scope.ServiceProvider.GetRequiredService<IRecordingRepository>();
        var catalog = scope.ServiceProvider.GetRequiredService<IRecordingCatalogService>();

        var now = DateTime.Now;
        foreach (var instance in await instances.GetAllAsync())
        {
            try
            {
                await catalog.SyncCamerasAsync(instance, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Instância {InstanceUrl} indisponível neste ciclo.", instance.UrlServer);
                continue;
            }

            foreach (var camera in await cameras.GetActiveAsync(instance.Id))
            {
                try
                {
                    var latest = await recordings.GetLatestStartTimeAsync(camera.Id);
                    var from = latest is DateTime last ? last - Overlap : now.AddDays(-_options.InitialLookbackDays);
                    await catalog.SyncRecordingsAsync(instance, camera, from, now, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Falha ao sincronizar a câmera {CameraName} da instância {InstanceUrl}.",
                        camera.Name, instance.UrlServer);
                }
            }
        }

        _logger.LogInformation("Ciclo de sincronização concluído.");
    }
}
