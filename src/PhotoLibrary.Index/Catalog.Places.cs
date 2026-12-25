// 원본을 수정하지 않고 검색 날짜와 로컬 행정구역 후보를 사진함에 보관합니다.
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PhotoLibrary.Index;

public static partial class Catalog
{
    private static void RequireEnhanced(SqliteConnection connection)
    {
        if (!Enhanced(connection)) throw new IOException("먼저 ‘검색 최적화’에서 백업 후 DB를 업데이트하세요.");
    }

    public static void CorrectDate(string database, MediaEntry entry, DateOnly? day)
    {
        using var db = Open(Path.GetFullPath(database), create: false, verify: true);
        RequireEnhanced(db);
        var change = day is null
            ? "date_text=original_date,date_source=original_source,original_date=NULL,original_source=NULL"
            : """
              original_date=coalesce(original_date,date_text), original_source=coalesce(original_source,date_source),
              date_text=$day || substr(date_text,11), date_source='user'
              """;
        using var command = Command(db, $"""
            UPDATE media SET {change}
            WHERE root=$root AND relative_path=$path AND length=$size AND modified_ticks=$ticks
                AND date_text=$date AND date_source=$source
            """, ("$root", entry.Root), ("$path", entry.RelativePath), ("$size", entry.Length),
            ("$ticks", entry.ModifiedTicks), ("$date", entry.DateText), ("$source", entry.DateSource));
        if (day is null) command.CommandText += " AND date_source='user'";
        else command.Parameters.AddWithValue("$day", day.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (command.ExecuteNonQuery() != 1) throw new IOException("보정할 사진을 다시 선택하세요.");
    }

    public static int Classify(string database, string root, CancellationToken cancellation)
    {
        using var db = Open(Path.GetFullPath(database), create: false, verify: true);
        RequireEnhanced(db);
        var tools = VideoMetadata.Installed ? Environment.GetEnvironmentVariable("MYPHOTO_SGIS_ROOT") : VideoMetadata.Project;
        if (string.IsNullOrEmpty(tools) || !Path.IsPathFullyQualified(tools)
            || !File.Exists(Path.Combine(tools, "runtime/geo-audit/Scripts/python.exe"))
            || !File.Exists(Path.Combine(tools, "tools/probe_sgis_regions.py"))
            || !File.Exists(Path.Combine(tools, ".cache/korea-boundaries/sgis-20250630.zip")))
            throw new IOException("별도 지역 분석 도구와 경계 자료가 필요합니다. MYPHOTO_SGIS_ROOT 설정을 확인하세요.");
        using var worker = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(tools, "runtime/geo-audit/Scripts/python.exe"))
            {
                WorkingDirectory = tools, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardOutput = true,
                ArgumentList = { "-E", "-s", "-B", "tools/probe_sgis_regions.py", "--candidates", ".cache/korea-boundaries/sgis-20250630.zip" }
            }
        };
        var started = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        try
        {
            using var tx = db.BeginTransaction(deferred: true);
            using var query = Command(db, """
                SELECT rowid,exif_json FROM media WHERE root=$root AND error IS NULL
                AND (instr(exif_json,'GPSLatitude')>0 OR instr(exif_json,'location')>0) ORDER BY rowid
                """, ("$root", root));
            query.Transaction = tx;
            using var update = Command(db, "UPDATE media SET region=$label WHERE rowid=$id");
            update.Transaction = tx;
            var count = 0;
            using var rows = query.ExecuteReader();
            while (rows.Read())
            {
                cancellation.ThrowIfCancellationRequested();
                var json = rows.GetString(1);
                if (GpsMetadata.Read(json).Coordinates is not { } point) continue;
                using var doc = JsonDocument.Parse(json);
                var tags = doc.RootElement;
                var label = "측지기준 미확인 · 분류 보류";
                if (GpsMetadata.IsWgs84(tags))
                {
                    if (!started) { worker.Start(); started = true; }
                    var accuracy = GpsMetadata.Accuracy(tags);
                    timeout.CancelAfter(TimeSpan.FromMinutes(2));
                    worker.StandardInput.WriteLine(JsonSerializer.Serialize(new double?[] { point.Longitude, point.Latitude, accuracy }));
                    var response = worker.StandardOutput.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult()
                        ?? throw new IOException("SGIS 자료 또는 로컬 분석 환경을 확인하세요.");
                    timeout.CancelAfter(Timeout.Infinite);
                    var result = JsonSerializer.Deserialize<string[]>(response)!;
                    if (result.Length > 1) count++;
                    var reason = result[0] switch
                    {
                        "boundary-uncertain" => "경계 인접", "inside" => "구역 내부",
                        "outside" => "경계 밖", "accuracy-unknown" => "측위 오차 미상", _ => "판정 불가"
                    };
                    label = result.Length > 1 ? $"후보 · {string.Join(" / ", result.Skip(1))} ({reason})" : $"후보 없음 · {reason}";
                }
                update.Parameters.Clear();
                update.Parameters.AddWithValue("$label", label);
                update.Parameters.AddWithValue("$id", rows.GetInt64(0));
                update.ExecuteNonQuery();
            }
            rows.Close();
            cancellation.ThrowIfCancellationRequested();
            tx.Commit();
            return count;
        }
        finally
        {
            if (started && !worker.HasExited) worker.Kill();
        }
    }
}
