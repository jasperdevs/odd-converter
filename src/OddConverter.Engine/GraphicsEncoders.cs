namespace OddConverter.Engine;

/// <summary>Finds out what the graphics card of this computer can really do, by trying it on a tiny video.</summary>
internal static class GraphicsEncoders
{
    private static readonly Dictionary<VideoCodec, string?> Found = [];
    private static readonly object Gate = new();

    /// <summary>The encoder to use, or null when there is none that works.</summary>
    public static string? For(VideoCodec codec, CancellationToken stop)
    {
        lock (Gate)
        {
            if (Found.TryGetValue(codec, out var known))
                return known;
            string name = codec switch { VideoCodec.H264 => "h264", VideoCodec.H265 => "hevc", VideoCodec.Av1 => "av1", _ => "" };
            string[] kinds = name.Length == 0 ? [] : OperatingSystem.IsMacOS() ? codec == VideoCodec.Av1 ? [] : ["videotoolbox"] : OperatingSystem.IsWindows() ? ["nvenc", "qsv", "amf"] : ["nvenc"];
            foreach (var kind in kinds)
                if (Works($"{name}_{kind}", stop))
                    return Found[codec] = $"{name}_{kind}";
            return Found[codec] = null;
        }
    }

    /// <summary>It said that it could, and then it could not: a driver problem, or too many videos at once.</summary>
    public static void Forget(VideoCodec codec)
    {
        lock (Gate)
            Found[codec] = null;
    }

    private static bool Works(string encoder, CancellationToken stop)
    {
        try
        {
            Ffmpeg.Run(["-f", "lavfi", "-i", "color=s=640x360:r=30:d=0.2", "-c:v", encoder, "-pix_fmt", "yuv420p", "-f", "null", "-"], null, stop);
            return true;
        }
        catch (FfmpegException)
        {
            return false;
        }
    }
}
