// 고정된 로컬 ffprobe에서 지원 동영상의 날짜, 위치, 기기와 해상도를 읽습니다.
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhotoLibrary.Index;

internal sealed class VideoMetadata
{
    internal static string? Demuxer(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mov" or ".mp4" => "mov",
        ".avi" => "avi",
        ".mkv" => "matroska",
        ".wmv" => "asf",
        _ => null
    };

    internal static readonly bool Installed = AppContext.TryGetSwitch("MyPhoto.Installed", out var installed) && installed;
    internal static readonly string Project = Installed ? AppContext.BaseDirectory
        : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    internal static readonly string Bin = Installed ? Project
        : Path.Combine(Project, "runtime/ffmpeg-fixtures-8.1.2/ffmpeg-8.1.2-essentials_build/bin");
    private static readonly string Probe = Path.Combine(Bin, "ffprobe.exe");
    private static readonly Lazy<bool> Available = new(() =>
    {
        using var file = File.OpenRead(Probe);
        return Convert.ToHexString(SHA256.HashData(file)) == "B49CCC7C6547B141AD5A2F6EC69CC04323D7133D7704D70B331B904C63EECB07";
    });

    public string MediaKind => "video";
    public string MetadataStatus { get; init; } = "read";
    public Dictionary<string, string> Tags { get; init; } = new();
    public string? Make => Tags.GetValueOrDefault("com.apple.quicktime.make") ?? Tags.GetValueOrDefault("make");
    public string? Model => Tags.GetValueOrDefault("com.apple.quicktime.model") ?? Tags.GetValueOrDefault("model");
    public int Width { get; init; }
    public int Height { get; init; }

    internal static VideoMetadata Read(string path, string demuxer, CancellationToken cancellation)
    {
        try
        {
            if (!Available.Value) return new() { MetadataStatus = "probe-unavailable" };
            using var process = Process.Start(new ProcessStartInfo(Probe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, WorkingDirectory = Bin,
                ArgumentList = { "-v", "quiet", "-protocol_whitelist", "file", "-f", demuxer, "-select_streams", "v:0",
                    "-show_entries", "stream=width,height:format_tags=creation_time,location,location-eng,make,model,com.apple.quicktime.creationdate,com.apple.quicktime.location.ISO6709,com.apple.quicktime.make,com.apple.quicktime.model,com.apple.quicktime.location.accuracy.horizontal,com.apple.quicktime.content.identifier",
                    "-of", "json", "-i", path }
            })!;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            try
            {
                var buffer = new char[65536];
                var length = process.StandardOutput.ReadBlockAsync(buffer.AsMemory(), deadline.Token).AsTask().GetAwaiter().GetResult();
                if (length == buffer.Length) throw new IOException("영상 태그 크기 초과");
                process.WaitForExitAsync(deadline.Token).GetAwaiter().GetResult();
                if (process.ExitCode != 0) return new() { MetadataStatus = "read-failed" };
                using var doc = JsonDocument.Parse(buffer.AsMemory(0, length));
                var streams = doc.RootElement.GetProperty("streams");
                if (streams.GetArrayLength() == 0) return new() { MetadataStatus = "read-failed" };
                return new()
                {
                    Width = streams[0].GetProperty("width").GetInt32(),
                    Height = streams[0].GetProperty("height").GetInt32(),
                    Tags = doc.RootElement.GetProperty("format").TryGetProperty("tags", out var tags)
                        ? tags.Deserialize<Dictionary<string, string>>()! : new()
                };
            }
            finally { if (!process.HasExited) process.Kill(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
            or JsonException or KeyNotFoundException or OperationCanceledException or InvalidOperationException)
        {
            cancellation.ThrowIfCancellationRequested();
            return new() { MetadataStatus = ex is FileNotFoundException or DirectoryNotFoundException ? "probe-unavailable" : "read-failed" };
        }
    }

    internal (string Date, string Source, string? Offset)? Capture()
    {
        foreach (var key in new[] { "com.apple.quicktime.creationdate", "creation_time" })
        {
            if (!Tags.TryGetValue(key, out var value)) continue;
            var match = Regex.Match(value, @"^(\d{4}-\d\d-\d\d[T ]\d\d:\d\d:\d\d(?:\.\d{1,7})?)(Z|[+-]\d\d:?\d\d)?$");
            if (!match.Success || !DateTime.TryParseExact(match.Groups[1].Value.Replace(' ', 'T'),
                "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) continue;
            var zone = match.Groups[2].Value;
            if (zone == "Z") zone = "+00:00";
            if (zone.Length == 5) zone = zone.Insert(3, ":");
            if (zone.Length != 0 && !Regex.IsMatch(zone, @"^[+-](?:(?:0\d|1[0-3]):[0-5]\d|14:00)$")) continue;
            return (date.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture),
                key == "creation_time" ? "video-created" : "quicktime-original", zone.Length == 0 ? null : zone);
        }
        return null;
    }
}
