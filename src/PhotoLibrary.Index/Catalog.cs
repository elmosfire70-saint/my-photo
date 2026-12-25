// 원본 폴더를 읽기 전용으로 수집하고 SQLite에서 날짜별 사진 목록을 조회합니다.
using System.Globalization;
using System.Text.Json;
using ImageMagick;
using Microsoft.Data.Sqlite;

namespace PhotoLibrary.Index;

public sealed record ScanResult(int Written, int Skipped, int Errors, bool SupportsLivePhoto);
public sealed record MonthSummary(string Month, long Count, long EstimatedCount, long ErrorCount);
public sealed record MediaEntry(string Root, string RelativePath, string DateText, string DateSource,
    long? Width, long? Height, string? Error, long Length, long ModifiedTicks, int Stars = 0, bool Favorite = false, bool IsLive = false);
public sealed record MediaRow(string Root, string RelativePath, string DateText, string DateSource,
    string? Offset, long? Width, long? Height, string ExifJson, string ProfilesJson, string? Error,
    string? OriginalDate = null, string? OriginalSource = null, string? Region = null);

public static partial class Catalog
{
    private const string MediaSchema = """
        CREATE TABLE media(root TEXT COLLATE WINPATH NOT NULL, relative_path TEXT COLLATE WINPATH NOT NULL,
            length INTEGER NOT NULL, modified_ticks INTEGER NOT NULL, width INTEGER, height INTEGER,
            date_text TEXT NOT NULL, date_source TEXT NOT NULL, offset_text TEXT,
            exif_json TEXT NOT NULL, profiles_json TEXT NOT NULL, error TEXT,
            PRIMARY KEY(root,relative_path))
        """;
    private const int ApplicationId = 0x50484F54;
    private const int Extractor = 2;
    private const string Upgrade = """
        ALTER TABLE media ADD COLUMN extractor INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE media ADD COLUMN original_date TEXT;
        ALTER TABLE media ADD COLUMN original_source TEXT;
        ALTER TABLE media ADD COLUMN region TEXT;
        PRAGMA user_version=2;
        """;
    private static bool Enhanced(SqliteConnection connection) => SchemaVersion(connection) >= 2;
    private static int SchemaVersion(SqliteConnection connection)
    {
        using var version = Command(connection, "PRAGMA user_version");
        return Convert.ToInt32(version.ExecuteScalar());
    }
    private const string PageIndex = "CREATE INDEX media_page ON media(root,date_text DESC,relative_path ASC)";
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".avif", ".heic", ".heif" };
    private static readonly HashSet<string> RawFormats = new(StringComparer.OrdinalIgnoreCase)
        { ".cr2", ".cr3", ".nef", ".arw", ".dng" };

    public static bool IsRaw(string path) => RawFormats.Contains(Path.GetExtension(path));

    public static bool IsVideo(string path) => Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".mov", StringComparison.OrdinalIgnoreCase);

    public static string ResolveMediaPath(string root, string relativePath)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (Path.IsPathRooted(relativePath) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new IOException("선택한 사진 폴더 밖의 파일은 열지 않습니다.");
        RejectLinks(path);
        if (!File.Exists(path)) throw new FileNotFoundException("미디어 파일을 찾을 수 없습니다.");
        return path;
    }

    public static ScanResult Scan(string root, string database, CancellationToken cancellation = default,
        Action<ScanResult>? progress = null)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        database = Path.GetFullPath(database);
        RejectLinks(root);
        RejectLinks(database);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Source root is unavailable; records are retained.");
        if (database.Equals(root, StringComparison.OrdinalIgnoreCase)
            || database.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Database must be outside the source root.");
        cancellation.ThrowIfCancellationRequested();
        using var connection = Open(database, create: true);
        var schema = SchemaVersion(connection);
        var enhanced = schema >= 2;
        var live = schema >= 4;
        var result = new ScanResult(0, 0, 0, live);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var path in Directory.EnumerateFiles(root, "*", options))
        {
            cancellation.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(path);
            if (!Supported.Contains(extension) && !RawFormats.Contains(extension) && !IsVideo(path)) continue;
            var relative = Path.GetRelativePath(root, path);
            var file = new FileInfo(path);
            var length = file.Length;
            var modified = file.LastWriteTimeUtc;
            var readLive = live && (IsVideo(path) || extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".heic" or ".heif");
            var version = readLive ? 3 : Extractor;
            string? liveId = null;
            using var existing = Command(connection,
                "SELECT COUNT(*) FROM media WHERE root=$root AND relative_path=$path AND length=$length AND modified_ticks=$ticks AND error IS NULL"
                + (enhanced ? $" AND extractor={version}" : ""),
                ("$root", root), ("$path", relative), ("$length", length), ("$ticks", modified.Ticks));
            // ponytail: 크기·수정시각이 같은 내용 변경은 놓칩니다. 엄밀한 변경 감지는 후속 해시 검사로 보완합니다.
            if (Convert.ToInt64(existing.ExecuteScalar()) == 1)
            {
                result = result with { Skipped = result.Skipped + 1 };
                progress?.Invoke(result);
                continue;
            }
            var date = modified.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
            var dateSource = "file-modified-utc-estimated";
            string? offset = null;
            long? width = null, height = null;
            var exifJson = "{}";
            var profilesJson = "{}";
            string? error = null;
            if (IsVideo(path))
            {
                var video = VideoMetadata.Read(path, cancellation);
                file.Refresh();
                if (!file.Exists || file.Length != length || file.LastWriteTimeUtc != modified)
                    error = "READ_FAILED_OR_CHANGED";
                else if (video.MetadataStatus != "read") version = 0;
                else
                {
                    if (video.Width > 0 && video.Height > 0) (width, height) = (video.Width, video.Height);
                    if (video.Capture() is { } capture) (date, dateSource, offset) = capture;
                    if (readLive) liveId = Identifier(video.Tags.GetValueOrDefault("com.apple.quicktime.content.identifier"));
                }
                exifJson = JsonSerializer.Serialize(video);
            }
            else
            {
                try
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var image = new MagickImage();
                    var raw = IsRaw(path);
                    if (raw) image.Ping(path, new MagickReadSettings { Format = MagickFormat.Dng });
                    else image.Ping(stream);
                    width = image.Width;
                    height = image.Height;
                    string? captured;
                    string? zone;
                    if (raw)
                    {
                        var tags = RawMetadata.Read(stream);
                        tags.TryAdd("Make", image.GetAttribute("dng:make"));
                        tags.TryAdd("Model", image.GetAttribute("dng:camera.model.name"));
                        captured = tags.GetValueOrDefault("DateTimeOriginal") as string;
                        zone = tags.GetValueOrDefault("OffsetTimeOriginal") as string;
                        if (tags.ContainsKey("MetadataStatus")) version = 0;
                        exifJson = JsonSerializer.Serialize(tags);
                    }
                    else
                    {
                        var exif = image.GetExifProfile();
                        if (readLive) liveId = AppleIdentifier(exif?.GetValue(ExifTag.MakerNote)?.Value);
                        exifJson = JsonSerializer.Serialize(exif?.Values.ToDictionary(v => v.Tag.ToString(), v => v.GetValue())
                            ?? new Dictionary<string, object>());
                        captured = exif?.GetValue(ExifTag.DateTimeOriginal)?.Value;
                        zone = exif?.GetValue(ExifTag.OffsetTimeOriginal)?.Value;
                    }
                    profilesJson = JsonSerializer.Serialize(image.ProfileNames.ToDictionary(name => name,
                        name => Convert.ToBase64String(image.GetProfile(name)!.ToByteArray())));
                    if (DateTime.TryParseExact(captured, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var parsed))
                    {
                        date = parsed.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
                        dateSource = "exif-original-wall-clock";
                        offset = zone;
                    }
                    file.Refresh();
                    if (!file.Exists || file.Length != length || file.LastWriteTimeUtc != modified)
                        throw new IOException("Source changed during metadata read.");
                }
                catch (Exception exception) when (exception is MagickException or IOException or UnauthorizedAccessException)
                {
                    error = exception is MagickException and not MagickBlobErrorException
                        ? (IsRaw(path) ? "RAW_UNREADABLE" : "INVALID_IMAGE") : "READ_FAILED_OR_CHANGED";
                    width = height = null;
                    exifJson = profilesJson = "{}";
                    date = modified.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
                    dateSource = "file-modified-utc-estimated";
                    offset = null;
                }
            }
            cancellation.ThrowIfCancellationRequested();
            var columns = enhanced ? ",extractor" : "";
            var values = enhanced ? ",$version" : "";
            var dates = enhanced ? """
                original_date=CASE WHEN date_source='user' THEN excluded.date_text END,
                original_source=CASE WHEN date_source='user' THEN excluded.date_source END,
                date_text=CASE WHEN date_source='user' THEN media.date_text ELSE excluded.date_text END,
                date_source=CASE WHEN date_source='user' THEN 'user' ELSE excluded.date_source END,
                region=CASE WHEN length=excluded.length AND modified_ticks=excluded.modified_ticks AND excluded.error IS NULL THEN region END,
                extractor=excluded.extractor,
                """ : "date_text=excluded.date_text, date_source=excluded.date_source,";
            if (live)
            {
                columns += ",live_id";
                values += ",$live";
                dates += " live_id=excluded.live_id,";
            }
            using var save = Command(connection, $"""
                INSERT INTO media(root, relative_path, length, modified_ticks, width, height,
                    date_text, date_source, offset_text, exif_json, profiles_json, error{columns})
                VALUES ($root, $path, $length, $ticks, $width, $height, $date, $source, $offset, $exif, $profiles, $error{values})
                ON CONFLICT(root, relative_path) DO UPDATE SET length=excluded.length,
                    modified_ticks=excluded.modified_ticks, width=excluded.width, height=excluded.height,
                    {dates} offset_text=excluded.offset_text,
                    exif_json=excluded.exif_json, profiles_json=excluded.profiles_json, error=excluded.error
                """, ("$root", root), ("$path", relative), ("$length", length), ("$ticks", modified.Ticks),
                ("$width", width), ("$height", height), ("$date", date), ("$source", dateSource),
                ("$offset", offset), ("$exif", exifJson), ("$profiles", profilesJson), ("$error", error));
            if (enhanced) save.Parameters.AddWithValue("$version", version);
            if (live) save.Parameters.AddWithValue("$live", error is null && liveId is not null ? liveId : DBNull.Value);
            save.ExecuteNonQuery();
            result = result with { Written = result.Written + 1, Errors = result.Errors + (error is null ? 0 : 1) };
            progress?.Invoke(result);
        }
        return result;
    }

    public static bool Optimize(string database, string backup)
    {
        using var connection = Open(Path.GetFullPath(database), create: false, verify: true);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var version = Command(connection, "PRAGMA user_version");
        version.Transaction = transaction;
        var current = Convert.ToInt32(version.ExecuteScalar());
        using var index = Command(connection, "SELECT sql FROM sqlite_schema WHERE name='media_page'");
        index.Transaction = transaction;
        var sql = index.ExecuteScalar() as string;
        if (sql is not null)
        {
            if (sql != PageIndex) throw new IOException("기존 검색 인덱스 구조가 다릅니다.");
            if (current == 4) return false;
        }
        // 쓰기 예약을 유지한 채 별도 읽기 연결에서 같은 시점의 백업을 검증한다.
        Backup(database, backup);
        Inspect(backup);
        index.CommandText = (sql is null ? PageIndex + ";" : "") + (current < 2 ? Upgrade : "")
            + (current < 3 ? CollectionsUpgrade : "") + (current < 4 ? LiveUpgrade : "");
        index.ExecuteNonQuery();
        transaction.Commit();
        return true;
    }

    public static IReadOnlyList<MediaEntry> Page(string database, string root, DateOnly? from, DateOnly? to,
        int limit, MediaEntry? anchor = null, bool previous = false, int offset = 0, string region = "",
        CollectionFilter? filter = null)
    {
        if (limit is < 1 or > 1000 || offset < 0) throw new ArgumentOutOfRangeException();
        if (from > to) throw new ArgumentException("시작일은 종료일보다 늦을 수 없습니다.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        using var connection = Open(Path.GetFullPath(database), create: false);
        filter ??= new();
        var schema = SchemaVersion(connection);
        var columns = schema >= 3 ? "stars,favorite" : "0,0";
        columns += schema >= 4 ? "," + LivePair : ",0";
        using var command = Command(connection, $"""
            SELECT root,relative_path,date_text,date_source,width,height,error,length,modified_ticks,{columns}
            FROM media WHERE 1
            """, ("$root", root), ("$limit", limit), ("$offset", offset));
        if (!filter.AllFolders) command.CommandText += " AND root=$root";
        if (filter.MinimumStars is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(filter));
        if (filter.MinimumStars != 0 || filter.FavoritesOnly || filter.Album != "" || filter.Tag != "")
        {
            RequireCollections(connection);
            if (filter.FavoritesOnly) command.CommandText += " AND favorite=1";
            if (filter.MinimumStars > 0)
            {
                command.CommandText += " AND stars >= $stars";
                command.Parameters.AddWithValue("$stars", filter.MinimumStars);
            }
            foreach (var (kind, name) in new[] { (0, filter.Album), (1, filter.Tag) })
            {
                if (name.Length == 0) continue;
                command.CommandText += $" AND (root,relative_path) IN (SELECT root,relative_path FROM labels WHERE kind={kind} AND name=$name{kind})";
                command.Parameters.AddWithValue($"$name{kind}", name.Trim());
            }
        }
        if (region.Length != 0)
        {
            RequireEnhanced(connection);
            command.CommandText += " AND instr(region,$region)>0";
            command.Parameters.AddWithValue("$region", region);
        }
        if (anchor is not null)
        {
            if (offset != 0 || !filter.AllFolders && !StringComparer.OrdinalIgnoreCase.Equals(root, anchor.Root))
                throw new ArgumentException("페이지 기준과 폴더 또는 위치가 일치하지 않습니다.");
            var key = filter.AllFolders ? "(root,relative_path)" : "relative_path";
            var boundary = filter.AllFolders ? "($folder,$path)" : "$path";
            if (filter.AllFolders) command.Parameters.AddWithValue("$folder", anchor.Root);
            command.CommandText += previous
                ? $" AND date_text >= $date AND (date_text > $date OR {key} < {boundary})"
                : $" AND date_text <= $date AND (date_text < $date OR {key} > {boundary})";
            command.Parameters.AddWithValue("$date", anchor.DateText);
            command.Parameters.AddWithValue("$path", anchor.RelativePath);
        }
        if (from is { } first)
        {
            command.CommandText += " AND date_text >= $from";
            command.Parameters.AddWithValue("$from", first.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        if (to is { } last)
        {
            command.CommandText += " AND date_text <= $to";
            command.Parameters.AddWithValue("$to", last.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59.9999999");
        }
        command.CommandText += previous ? " ORDER BY date_text ASC,root DESC,relative_path DESC" : " ORDER BY date_text DESC,root,relative_path";
        command.CommandText += " LIMIT $limit OFFSET $offset";
        using var reader = command.ExecuteReader();
        var rows = new List<MediaEntry>(limit);
        while (reader.Read()) rows.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetInt64(7), reader.GetInt64(8),
            reader.GetInt32(9), reader.GetBoolean(10), reader.GetBoolean(11)));
        if (previous) rows.Reverse();
        return rows;
    }

    public static MediaRow Detail(string database, MediaEntry entry)
    {
        using var connection = Open(Path.GetFullPath(database), create: false);
        var extra = Enhanced(connection) ? "original_date,original_source,region" : "NULL,NULL,NULL";
        using var command = Command(connection, $"""
            SELECT offset_text,exif_json,{extra} FROM media WHERE root=$root AND relative_path=$path
                AND length=$length AND modified_ticks=$ticks
            """, ("$root", entry.Root), ("$path", entry.RelativePath), ("$length", entry.Length), ("$ticks", entry.ModifiedTicks));
        using var row = command.ExecuteReader();
        if (!row.Read()) throw new IOException("사진 정보가 변경되었습니다. 목록을 다시 조회하세요.");
        return new(entry.Root, entry.RelativePath, entry.DateText, entry.DateSource,
            row.IsDBNull(0) ? null : row.GetString(0), entry.Width, entry.Height, row.GetString(1), "{}", entry.Error,
            row[2] as string, row[3] as string, row[4] as string);
    }

    public static IReadOnlyList<MediaRow> List(string database, DateOnly? from = null, DateOnly? to = null, int limit = 200,
        string? root = null, int offset = 0)
    {
        if (limit is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(limit));
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (from > to) throw new ArgumentException("From date must not exceed to date.");
        using var connection = Open(Path.GetFullPath(database), create: false);
        using var command = Command(connection, """
            SELECT root,relative_path,date_text,date_source,offset_text,width,height,exif_json,profiles_json,error
            FROM media WHERE ($from IS NULL OR date_text >= $from) AND ($to IS NULL OR date_text <= $to)
                AND ($root IS NULL OR root=$root)
            ORDER BY date_text DESC,root,relative_path LIMIT $limit OFFSET $offset
            """, ("$from", from?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("$to", to is { } lastDate ? lastDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:59:59.9999999" : null),
            ("$limit", limit), ("$root", root is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))),
            ("$offset", offset));
        using var reader = command.ExecuteReader();
        var rows = new List<MediaRow>();
        while (reader.Read()) rows.Add(new MediaRow(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetInt64(5), reader.IsDBNull(6) ? null : reader.GetInt64(6),
            reader.GetString(7), reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9)));
        return rows;
    }

    public static IReadOnlyList<MonthSummary> Months(string database, string root, bool allFolders = false)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        using var connection = Open(Path.GetFullPath(database), create: false);
        using var command = Command(connection, $"""
            SELECT substr(date_text,1,7) AS month,COUNT(*),
                SUM(CASE WHEN date_source='file-modified-utc-estimated' THEN 1 ELSE 0 END),
                SUM(CASE WHEN error IS NOT NULL THEN 1 ELSE 0 END)
            FROM media {(allFolders ? "" : "WHERE root=$root")} GROUP BY month ORDER BY month DESC
            """, ("$root", root));
        using var reader = command.ExecuteReader();
        var months = new List<MonthSummary>();
        while (reader.Read()) months.Add(new MonthSummary(reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3)));
        return months;
    }

    public static void Backup(string database, string destination)
    {
        database = Path.GetFullPath(database);
        destination = Path.GetFullPath(destination);
        RejectLinks(destination);
        if (string.Equals(database, destination, StringComparison.OrdinalIgnoreCase)
            || File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("기존 파일에는 백업할 수 없습니다. 새 파일 이름을 선택하세요.");
        var directory = Path.GetDirectoryName(destination)!;
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException("백업 폴더가 없습니다.");
        using var source = Open(database, create: false);
        var temporary = Path.Combine(directory, ".photo-backup-" + Guid.NewGuid().ToString("N") + ".sqlite");
        // CreateNew로 이번 작업 소유의 임시 파일만 확보하며 기존 파일은 덮지 않습니다.
        using (new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        try
        {
            using (var target = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = temporary, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString()))
            {
                target.Open();
                target.CreateCollation("WINPATH", (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left, right));
                source.BackupDatabase(target);
            }
            Verify(temporary);
            File.Move(temporary, destination, overwrite: false);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-journal", "-wal", "-shm" })
                if (File.Exists(temporary + suffix)) File.Delete(temporary + suffix);
        }
    }

    public sealed record Summary(long Count, string? First, string? Last, List<string> Roots, bool SampleGps);

    public static Summary Inspect(string database)
    {
        using var connection = Open(Path.GetFullPath(database), create: false);
        using var schema = Command(connection, "SELECT sql FROM sqlite_schema WHERE name='media' AND type='table'");
        static string Normalize(string sql) => string.Join(" ", sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var version = SchemaVersion(connection);
        var enhanced = version >= 2;
        using var extras = Command(connection, "SELECT COUNT(*) FROM sqlite_schema WHERE type IN ('trigger','view') OR (type='table' AND name NOT IN ('media','sqlite_stat1','sqlite_stat4','labels'))");
        var expected = enhanced ? MediaSchema.Replace("PRIMARY KEY", "extractor INTEGER NOT NULL DEFAULT 0, original_date TEXT, original_source TEXT, region TEXT, PRIMARY KEY") : MediaSchema;
        using var labels = Command(connection, "SELECT sql FROM sqlite_schema WHERE name='labels' AND type='table'");
        if (version >= 3)
        {
            expected = expected.Replace("PRIMARY KEY", "stars INTEGER NOT NULL DEFAULT 0, favorite INTEGER NOT NULL DEFAULT 0, PRIMARY KEY");
            if (version >= 4) expected = expected.Replace("PRIMARY KEY", "live_id TEXT, PRIMARY KEY");
            if (labels.ExecuteScalar() is not string table || Normalize(table) != Normalize(LabelsSchema))
                throw new IOException("앨범·태그 구조가 일치하지 않습니다.");
            using var invalidLabels = Command(connection, """
                SELECT 1 FROM labels WHERE name='' OR length(name)>80 OR instr(name,',')>0
                UNION ALL SELECT 1 FROM media WHERE stars NOT IN (0,1,2,3,4,5) OR favorite NOT IN (0,1) LIMIT 1
                """);
            using var foreignKeys = Command(connection, "PRAGMA foreign_key_check");
            if (invalidLabels.ExecuteScalar() is not null || foreignKeys.ExecuteScalar() is not null)
                throw new IOException("사진 정리 정보가 손상되었습니다.");
        }
        else if (labels.ExecuteScalar() is not null) throw new IOException("지원하지 않는 앨범 구조입니다.");
        if (schema.ExecuteScalar() is not string definition || Normalize(definition) != Normalize(expected)
            || Convert.ToInt64(extras.ExecuteScalar()) != 0)
            throw new IOException("사진함 테이블 구조가 일치하지 않습니다.");
        using var totals = Command(connection, "SELECT COUNT(*),MIN(date_text),MAX(date_text) FROM media");
        using var row = totals.ExecuteReader();
        row.Read();
        var count = row.GetInt64(0);
        var roots = new List<string>();
        using var folders = Command(connection, "SELECT DISTINCT root FROM media ORDER BY root");
        using var reader = folders.ExecuteReader();
        while (reader.Read())
        {
            var root = reader.GetString(0);
            if (!Path.IsPathFullyQualified(root)) throw new IOException("잘못된 등록 폴더입니다.");
            roots.Add(root);
        }
        if (count == 0) return new(0, null, null, roots, false);
        using var invalid = Command(connection, """
            SELECT 1 FROM media WHERE length(date_text) <> 27
              OR strftime('%Y-%m-%dT%H:%M:%S',substr(date_text,1,19)) IS NOT substr(date_text,1,19)
              OR substr(date_text,1,4)='0000' LIMIT 1
            """);
        if (invalid.ExecuteScalar() is not null) throw new IOException("잘못된 사진 날짜입니다.");
        if (enhanced)
        {
            using var corrections = Command(connection, """
                SELECT 1 FROM media WHERE date_source='user' AND
                    (original_date IS NULL OR original_source IS NULL OR original_source='user'
                     OR length(original_date)<>27 OR substr(original_date,1,4)='0000'
                     OR strftime('%Y-%m-%dT%H:%M:%S',substr(original_date,1,19)) IS NOT substr(original_date,1,19))
                LIMIT 1
                """);
            if (corrections.ExecuteScalar() is not null) throw new IOException("보정 전 원본 날짜가 잘못되었습니다.");
        }
        using var sample = Command(connection, "SELECT exif_json FROM media ORDER BY date_text DESC LIMIT 1");
        var gps = GpsMetadata.Read((string)sample.ExecuteScalar()!);
        if (gps.Error == "GPS_INVALID_JSON") throw new IOException("대표 사진의 태그를 읽을 수 없습니다.");
        return new(count, row.GetString(1)[..10], row.GetString(2)[..10], roots, gps.Coordinates is not null);
    }

    public static void Verify(string database)
    {
        // 읽기 전용 핸들은 CHECK 위반을 놓칠 수 있어 RW 핸들에 query_only를 적용합니다.
        using var connection = Open(Path.GetFullPath(database), create: false, verify: true);
        using var check = Command(connection, "PRAGMA query_only=ON; PRAGMA integrity_check");
        if (!string.Equals(check.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
            throw new IOException("DB 무결성 검사에 실패했습니다.");
    }

    private static SqliteConnection Open(string path, bool create, bool verify = false)
    {
        RejectLinks(path);
        var existed = File.Exists(path);
        if (create) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = create ? SqliteOpenMode.ReadWriteCreate : verify ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            connection.CreateCollation("WINPATH", (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left, right));
            using var identity = Command(connection, "PRAGMA application_id");
            using var version = Command(connection, "PRAGMA user_version");
            if (existed || !create)
            {
                if (Convert.ToInt32(identity.ExecuteScalar()) != ApplicationId || Convert.ToInt32(version.ExecuteScalar()) is not (1 or 2 or 3 or 4))
                    throw new IOException("Not a supported photo catalog; existing database was not modified.");
            }
            else
            {
                using var initialize = Command(connection, $"""
                    BEGIN;
                    PRAGMA application_id={ApplicationId};
                    PRAGMA user_version=1;
                    {MediaSchema};
                    CREATE INDEX media_date ON media(date_text);
                    {PageIndex};
                    {Upgrade}
                    {CollectionsUpgrade}
                    {LiveUpgrade}
                    COMMIT;
                    """);
                initialize.ExecuteNonQuery();
            }
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value ?? DBNull.Value);
        return command;
    }

    private static void RejectLinks(string path)
    {
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
            if ((File.Exists(current.FullName) || Directory.Exists(current.FullName))
                && (File.GetAttributes(current.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Symbolic links and junctions are not supported in catalog paths.");
    }
}
