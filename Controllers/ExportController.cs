using System.IO.Compression;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using MonitoraUFF_API.Application;
using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.Controllers;

/// <summary>Seção "Export" da configuração.</summary>
public class ExportOptions
{
    /// <summary>Downloads simultâneos por instância, para não sobrecarregar o ZoneMinder.</summary>
    public int MaxConcurrentDownloadsPerInstance { get; set; } = 3;

    /// <summary>Quantos vídeos podem estar baixados em disco aguardando a vez de entrar no ZIP.</summary>
    public int MaxBufferedFiles { get; set; } = 6;

    /// <summary>Diretório dos arquivos temporários; vazio usa o diretório temporário do sistema.</summary>
    public string? TempDirectory { get; set; }
}

/// <summary>
/// Exportação em lote (RF10). Cada vídeo é copiado em fluxo da instância para um arquivo
/// temporário em disco e, em seguida, também em fluxo, para a entrada do ZIP, que é escrito
/// diretamente no corpo da resposta. Assim, a memória usada não depende do volume exportado
/// (RNF04), e a conexão com a instância é liberada sem esperar o navegador do operador.
/// </summary>
[ApiController]
[Route("api/export")]
public class ExportController : ControllerBase
{
    private readonly ICameraRepository _cameraRepository;
    private readonly IZoneminderRepository _zoneminderRepository;
    private readonly IRecordingCatalogService _catalog;
    private readonly IZoneMinderService _zoneMinder;
    private readonly ExportOptions _options;
    private readonly ILogger<ExportController> _logger;

    private sealed record ExportItem(ZoneminderInstance Instance, Camera Camera, Recording Recording, string EntryName);

    public ExportController(ICameraRepository cameraRepository, IZoneminderRepository zoneminderRepository,
        IRecordingCatalogService catalog, IZoneMinderService zoneMinder, IOptions<ExportOptions> options,
        ILogger<ExportController> logger)
    {
        _cameraRepository = cameraRepository;
        _zoneminderRepository = zoneminderRepository;
        _catalog = catalog;
        _zoneMinder = zoneMinder;
        _options = options.Value;
        _logger = logger;
    }

    [HttpPost("zip")]
    public async Task ExportRecordingsAsZip([FromBody] ExportRequestDto request, CancellationToken ct)
    {
        if (request.EndDate <= request.StartDate)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            await Response.WriteAsync("O fim do período deve ser posterior ao início.", ct);
            return;
        }

        var items = await CollectItemsAsync(request, ct);
        _logger.LogInformation("Exportação de {Count} gravações de {Cameras} câmeras iniciada.", items.Count, request.Cameras.Count);

        // O ZipArchive grava o diretório central de forma síncrona ao ser fechado.
        var syncIo = HttpContext.Features.Get<IHttpBodyControlFeature>();
        if (syncIo is not null)
        {
            syncIo.AllowSynchronousIO = true;
        }

        Response.ContentType = "application/zip";
        Response.Headers[HeaderNames.ContentDisposition] =
            new ContentDispositionHeaderValue("attachment") { FileNameStar = $"export_{DateTime.Now:yyyy-MM-dd_HH-mm}.zip" }.ToString();
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";

        var tempDir = Path.Combine(
            string.IsNullOrWhiteSpace(_options.TempDirectory) ? Path.GetTempPath() : _options.TempDirectory,
            $"monitorauff-export-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var perInstance = items.Select(i => i.Instance.Id).Distinct().ToDictionary(
            id => id, _ => new SemaphoreSlim(Math.Max(1, _options.MaxConcurrentDownloadsPerInstance)));
        var bufferSlots = new SemaphoreSlim(Math.Max(1, _options.MaxBufferedFiles));
        var results = items.Select(_ => new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();

        // Produtor: reserva as vagas de buffer na ordem da lista, para que o primeiro item
        // pendente sempre consiga ser baixado, e dispara os downloads.
        var downloads = new List<Task>();
        var producer = Task.Run(async () =>
        {
            for (var i = 0; i < items.Count; i++)
            {
                await bufferSlots.WaitAsync(cts.Token);
                downloads.Add(DownloadToTempFileAsync(items[i], Path.Combine(tempDir, $"{i}.mp4"),
                    perInstance[items[i].Instance.Id], results[i], cts.Token));
            }
        }, cts.Token);

        var written = 0;
        try
        {
            using var archive = new ZipArchive(Response.Body, ZipArchiveMode.Create, leaveOpen: true);
            for (var i = 0; i < items.Count; i++)
            {
                var path = await results[i].Task;
                if (path is not null)
                {
                    // MP4 já é comprimido: a entrada é gravada sem compressão, e o ZIP serve só de pacote.
                    var entry = archive.CreateEntry(items[i].EntryName, CompressionLevel.NoCompression);
                    await using (var entryStream = entry.Open())
                    await using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 81920, useAsync: true))
                    {
                        await file.CopyToAsync(entryStream, cts.Token);
                    }
                    TryDelete(path);
                    written++;
                }
                bufferSlots.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException && ct.IsCancellationRequested)
        {
            _logger.LogInformation("Exportação interrompida pelo cliente após {Written} gravações.", written);
        }
        finally
        {
            cts.Cancel();
            try { await producer; } catch (OperationCanceledException) { }
            // Só depois do produtor terminar a lista de downloads deixa de mudar.
            await Task.WhenAll(downloads);
            TryDeleteDirectory(tempDir);
            foreach (var gate in perInstance.Values) gate.Dispose();
            bufferSlots.Dispose();
        }

        _logger.LogInformation("Exportação concluída: {Written} de {Total} gravações.", written, items.Count);
    }

    private async Task<List<ExportItem>> CollectItemsAsync(ExportRequestDto request, CancellationToken ct)
    {
        var items = new List<ExportItem>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var identifier in request.Cameras)
        {
            var camera = await _cameraRepository.GetByIdAsync(identifier.CameraId);
            if (camera is null || camera.ZoneminderInstanceId != identifier.ZoneminderInstanceId)
            {
                _logger.LogWarning("Câmera {CameraId} da instância {InstanceId} não encontrada; ignorada.",
                    identifier.CameraId, identifier.ZoneminderInstanceId);
                continue;
            }

            var instance = await _zoneminderRepository.GetByIdAsync(camera.ZoneminderInstanceId);
            if (instance is null)
            {
                continue;
            }

            // Sincroniza o período sob demanda e monta a lista a partir do catálogo.
            var result = await _catalog.GetRecordingsAsync(instance, camera, request.StartDate, request.EndDate, ct);
            var folder = RecordingFileName.Sanitize(camera.Name);
            foreach (var recording in result.Recordings)
            {
                var name = $"{folder}/{RecordingFileName.Format(recording.StartTime, recording.EndTime, camera.Name)}";
                if (!usedNames.Add(name))
                {
                    name = $"{name[..^4]} ({recording.EventId}).mp4";
                    usedNames.Add(name);
                }
                items.Add(new ExportItem(instance, camera, recording, name));
            }
        }

        return items;
    }

    private async Task DownloadToTempFileAsync(ExportItem item, string path, SemaphoreSlim instanceGate,
        TaskCompletionSource<string?> result, CancellationToken ct)
    {
        var acquired = false;
        try
        {
            await instanceGate.WaitAsync(ct);
            acquired = true;

            await using (var video = await _zoneMinder.OpenVideoAsync(item.Instance, item.Recording.EventId, null, ct))
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await video.Body.CopyToAsync(file, ct);
            }

            result.TrySetResult(path);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDelete(path);
            result.TrySetResult(null);
        }
        catch (Exception ex)
        {
            // Uma gravação removida pela retenção da instância, por exemplo, não interrompe as demais.
            _logger.LogWarning(ex, "Gravação {EventId} da câmera {CameraName} ignorada na exportação.",
                item.Recording.EventId, item.Camera.Name);
            TryDelete(path);
            result.TrySetResult(null);
        }
        finally
        {
            if (acquired)
            {
                instanceGate.Release();
            }
        }
    }

    private void TryDelete(string path)
    {
        try { if (System.IO.File.Exists(path)) System.IO.File.Delete(path); }
        catch (IOException ex) { _logger.LogWarning(ex, "Arquivo temporário {Path} não pôde ser removido.", path); }
    }

    private void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (IOException ex) { _logger.LogWarning(ex, "Diretório temporário {Path} não pôde ser removido.", path); }
    }
}
