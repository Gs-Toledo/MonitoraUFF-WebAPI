namespace MonitoraUFF_API.Application;

/// <summary>
/// Convenção de nomes das gravações exportadas, definida com a orientação do trabalho:
/// data --- intervalo de horário --- câmera, legível e ordenável fora do sistema.
/// Exemplo: "2025-07-23 --- 14h15m00s-14h20m00s --- ext-grab-bloc.mp4".
/// </summary>
public static class RecordingFileName
{
    public static string Format(DateTime start, DateTime end, string cameraName)
    {
        var date = start.ToString("yyyy-MM-dd");
        var startText = start.ToString("HH'h'mm'm'ss's'");
        var endText = end.ToString("HH'h'mm'm'ss's'");
        return $"{date} --- {startText}-{endText} --- {Sanitize(cameraName)}.mp4";
    }

    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':' }).ToHashSet();
        var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "camera" : cleaned;
    }
}
