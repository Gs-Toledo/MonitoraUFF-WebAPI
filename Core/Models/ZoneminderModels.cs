namespace MonitoraUFF_API.Core.Models;

/// <summary>Monitor (câmera) como informado pela API de uma instância ZoneMinder.</summary>
public sealed record ZmMonitor(int Id, string Name, bool IsRecording);

/// <summary>Evento (gravação) como informado pela API de uma instância ZoneMinder.</summary>
public sealed record ZmEvent(
    string Id,
    string Name,
    DateTime StartTime,
    DateTime? EndTime,
    double LengthSeconds,
    int Frames,
    bool HasVideo);

/// <summary>
/// Fluxo de bytes vindo de uma instância (vídeo MP4 ou MJPEG ao vivo), com os
/// cabeçalhos necessários para repassá-lo ao cliente. Deve ser descartado após o uso.
/// </summary>
public sealed class ZmStream : IAsyncDisposable
{
    private readonly IDisposable _owner;

    public ZmStream(Stream body, IDisposable owner, int statusCode, string? contentType,
        long? contentLength, string? contentRange, string? acceptRanges)
    {
        Body = body;
        _owner = owner;
        StatusCode = statusCode;
        ContentType = contentType;
        ContentLength = contentLength;
        ContentRange = contentRange;
        AcceptRanges = acceptRanges;
    }

    public Stream Body { get; }
    public int StatusCode { get; }
    public string? ContentType { get; }
    public long? ContentLength { get; }
    public string? ContentRange { get; }
    public string? AcceptRanges { get; }

    public async ValueTask DisposeAsync()
    {
        await Body.DisposeAsync();
        _owner.Dispose();
    }
}

/// <summary>Resultado de uma consulta ao catálogo.</summary>
/// <param name="InstanceReachable">Falso quando a sincronização sob demanda falhou e o
/// resultado contém apenas o que já estava catalogado.</param>
public sealed record CatalogQueryResult(IReadOnlyList<Entities.Recording> Recordings, bool InstanceReachable);

/// <summary>Conteúdo de um link de mídia assinado.</summary>
public sealed record MediaTicket(string Kind, int InstanceId, int CameraId, string? EventId, bool Download);
