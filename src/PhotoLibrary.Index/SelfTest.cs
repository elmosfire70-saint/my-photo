// 합성 이미지로 DB 수집·중단/재개·날짜 검색과 원본 불변성을 검증합니다.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImageMagick;
using Microsoft.Data.Sqlite;

namespace PhotoLibrary.Index;

internal static class SelfTest
{
    internal static void Run(string output, bool scale = false)
    {
        output = Path.GetFullPath(output);
        var artifacts = Path.GetFullPath("test-artifacts") + Path.DirectorySeparatorChar;
        if (!output.StartsWith(artifacts, StringComparison.OrdinalIgnoreCase) || Directory.Exists(output))
            throw new ArgumentException("Self-test needs a new directory under test-artifacts.");
        for (var parent = Directory.GetParent(output); parent is not null; parent = parent.Parent)
            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Self-test does not follow links or junctions.");
        var root = Path.Combine(output, "한글 사진 ä");
        Directory.CreateDirectory(Path.Combine(root, "nested"));
        if (scale) { ScaleTest.Run(output, root); return; }
        var jpeg = Path.Combine(root, "촬영 A.JPG");
        using (var image = new MagickImage(MagickColors.CornflowerBlue, 64, 48))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, "2020:01:02 03:04:05");
            exif.SetValue(ExifTag.OffsetTimeOriginal, "+09:00");
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            exif.SetValue(ExifTag.GPSLatitude, new[] { new Rational(32u), new Rational(30u), new Rational(0u) });
            image.SetProfile(exif);
            image.Write(jpeg);
        }
        File.SetAttributes(jpeg, File.GetAttributes(jpeg) | FileAttributes.ReadOnly);
        var png = Path.Combine(root, "nested", "fallback.png");
        using (var image = new MagickImage(MagickColors.Red, 32, 24)) image.Write(png);
        var invalidDate = Path.Combine(root, "invalid-date.jpg");
        using (var image = new MagickImage(MagickColors.Blue, 16, 12))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, "not-a-date");
            image.SetProfile(exif);
            image.Write(invalidDate);
        }
        var modified = new DateTime(2021, 7, 2, 12, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(png, modified);
        File.SetLastWriteTimeUtc(invalidDate, modified);
        File.WriteAllText(Path.Combine(root, "broken.jpg"), "not an image");
        File.WriteAllText(Path.Combine(root, "unverified.cr2"), "synthetic placeholder, not a RAW fixture");
        File.WriteAllText(Path.Combine(root, "ignored.txt"), "not media");
        var hashes = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        var database = Path.Combine(output, "catalog.sqlite");
        using (var cancellation = new CancellationTokenSource())
        {
            try
            {
                Catalog.Scan(root, database, cancellation.Token, state => { if (state.Written > state.Errors) cancellation.Cancel(); });
                throw new Exception("FAIL: expected cancellation");
            }
            catch (OperationCanceledException) { }
        }
        var checkpoints = Catalog.List(database);
        var completed = checkpoints.Count(row => row.Error is null);
        Check(checkpoints.Count is > 0 and < 5 && completed == 1, "committed checkpoints after cancellation");
        var resumed = Catalog.Scan(root, database);
        Check(resumed.Written == 5 - completed && resumed.Skipped == completed, "resume skips committed healthy item and retries errors");
        var rows = Catalog.List(database);
        Check(rows.Count == 5 && rows.Count(row => row.Error is not null) == 2, "corrupt and unverified files isolated");
        Check(rows.Any(row => row.Error == "UNVERIFIED_FORMAT") && rows.Any(row => row.Error == "INVALID_IMAGE"), "distinct error reasons");
        var captured = rows.Single(row => row.RelativePath == "촬영 A.JPG");
        Check(captured.DateText == "2020-01-02T03:04:05.0000000" && captured.DateSource == "exif-original-wall-clock"
            && captured.Offset == "+09:00" && captured.Width == 64 && captured.Height == 48, "capture date provenance and dimensions");
        using (var tags = JsonDocument.Parse(captured.ExifJson))
            Check(tags.RootElement.GetProperty("GPSLatitude")[1].GetProperty("Numerator").GetUInt32() == 30,
                "EXIF arrays stored as values, not type names");
        Check(GpsMetadata.Read(captured.ExifJson).Error == "GPS_INCOMPLETE", "partial GPS is not guessed");
        using (var profiles = JsonDocument.Parse(captured.ProfilesJson))
        {
            var exif = new ExifProfile(Convert.FromBase64String(profiles.RootElement.GetProperty("exif").GetString()!));
            Check(exif.GetValue(ExifTag.DateTimeOriginal)?.Value == "2020:01:02 03:04:05"
                && exif.GetValue(ExifTag.GPSLatitude)?.Value[1] == new Rational(30u), "EXIF profile and GPS preserved");
        }
        Check(Catalog.List(database, new DateOnly(2020, 1, 2), new DateOnly(2020, 1, 2)).Count == 1, "inclusive capture date range");
        var fallback = Catalog.List(database, new DateOnly(2021, 7, 2), new DateOnly(2021, 7, 2));
        Check(fallback.Count == 2 && fallback.All(row => row.DateSource == "file-modified-utc-estimated"), "missing or invalid EXIF uses explicit UTC estimate");
        Check(Catalog.List(database, limit: 1).Count == 1, "bounded query");
        Check(Catalog.List(database, root: root, offset: 1).Count == 4, "folder-filtered next page");
        Check(Catalog.List(database, root: Path.Combine(output, "other")).Count == 0, "other roots excluded");
        Expect<ArgumentOutOfRangeException>(() => Catalog.List(database, offset: -1), "negative offset rejected");
        var repeat = Catalog.Scan(root.ToUpperInvariant(), database);
        Check(repeat.Skipped == 3 && repeat.Written == 2 && Catalog.List(database).Count == 5, "idempotent roots and retryable errors");
        foreach (var pair in hashes) Check(pair.Value.SequenceEqual(SHA256.HashData(File.ReadAllBytes(pair.Key))), "source bytes unchanged");
        Expect<ArgumentException>(() => Catalog.Scan(root, Path.Combine(root, "unsafe.sqlite")), "database inside source rejected");
        Check(!File.Exists(Path.Combine(root, "unsafe.sqlite")), "no database written in source");
        Expect<DirectoryNotFoundException>(() => Catalog.Scan(Path.Combine(output, "offline"), database), "unavailable root rejected");
        Check(Catalog.List(database).Count == 5, "offline scan retains rows");
        Expect<ArgumentException>(() => Catalog.List(database, new DateOnly(2022, 1, 1), new DateOnly(2020, 1, 1)), "reversed dates rejected");
        var foreign = Path.Combine(output, "foreign.sqlite");
        using (var connection = new SqliteConnection($"Data Source={foreign};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE unrelated(value TEXT)";
            command.ExecuteNonQuery();
        }
        var foreignHash = SHA256.HashData(File.ReadAllBytes(foreign));
        Expect<IOException>(() => Catalog.Scan(root, foreign), "foreign database rejected");
        Check(foreignHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(foreign))), "foreign database unchanged");
        using (var image = new MagickImage(MagickColors.Green, 12, 13)) image.Write(png);
        Catalog.Scan(root, database);
        Check(Catalog.List(database).Single(row => row.RelativePath.EndsWith("fallback.png")).Width == 12
            && Catalog.List(database).Count == 5, "changed file updates without duplicates");
        Check(Catalog.Months(database, root).Sum(month => month.Count) == 5, "timeline counts entire root");
        var timelineRoot = Path.Combine(output, "timeline ä");
        Directory.CreateDirectory(timelineRoot);
        foreach (var sample in new[] { ("leap-a", "2020:02:29 23:59:59"), ("leap-b", "2020:02:01 00:00:00"),
            ("dec", "2020:12:31 23:59:59"), ("jan", "2021:01:01 00:00:00") })
        {
            using var image = new MagickImage(MagickColors.Blue, 8, 6);
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, sample.Item2);
            image.SetProfile(exif);
            image.Write(Path.Combine(timelineRoot, sample.Item1 + ".jpg"));
        }
        using (var image = new MagickImage(MagickColors.Red, 8, 6)) image.Write(Path.Combine(timelineRoot, "estimated.png"));
        File.WriteAllText(Path.Combine(timelineRoot, "pending.mp4"), "synthetic catalog-only placeholder");
        File.WriteAllText(Path.Combine(timelineRoot, "unverified.cr2"), "synthetic raw placeholder");
        foreach (var name in new[] { "estimated.png", "pending.mp4", "unverified.cr2" })
            File.SetLastWriteTimeUtc(Path.Combine(timelineRoot, name), new DateTime(2022, 3, 5, 0, 0, 0, DateTimeKind.Utc));
        var timelineHashes = Directory.GetFiles(timelineRoot).ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        Catalog.Scan(timelineRoot, database);
        var databaseHash = SHA256.HashData(File.ReadAllBytes(database));
        var months = Catalog.Months(database, timelineRoot.ToUpperInvariant());
        Check(months.Select(month => month.Month).SequenceEqual(new[] { "2022-03", "2021-01", "2020-12", "2020-02" }), "descending calendar months");
        Check(months[0] == new MonthSummary("2022-03", 3, 3, 1) && months[3] == new MonthSummary("2020-02", 2, 0, 0),
            "timeline separates estimated UTC and errors");
        Check(months.Sum(month => month.Count) == 7 && Catalog.Months(database, root).Sum(month => month.Count) == 5, "timeline roots isolated");
        Check(Catalog.Months(database, Path.Combine(output, "missing-root")).Count == 0, "empty timeline");
        Check(Catalog.List(database, new DateOnly(2020, 2, 1), new DateOnly(2020, 2, 29), root: timelineRoot).Count == 2, "leap month bounds");
        Check(Catalog.List(database, new DateOnly(2020, 12, 1), new DateOnly(2020, 12, 31), root: timelineRoot).Count == 1, "December bounds");
        Check(Catalog.List(database, new DateOnly(2021, 1, 1), new DateOnly(2021, 12, 31), root: timelineRoot).Count == 1, "year bounds exclude previous December");
        Check(databaseHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(database))), "timeline queries do not mutate database");
        Check(timelineHashes.All(pair => pair.Value.SequenceEqual(SHA256.HashData(File.ReadAllBytes(pair.Key)))), "timeline sources unchanged");
        CheckGps();
        CheckBackup(database, output);
        var legacy = Path.Combine(output, "legacy.sqlite");
        Catalog.Backup(database, legacy);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacy, Pooling = false }.ToString()))
        {
            connection.Open();
            connection.CreateCollation("WINPATH", StringComparer.OrdinalIgnoreCase.Compare);
            using var drop = connection.CreateCommand();
            drop.CommandText = """
                DROP INDEX media_live;
                ALTER TABLE media DROP COLUMN live_id;
                DROP TABLE labels;
                DROP INDEX media_all;
                ALTER TABLE media DROP COLUMN stars;
                ALTER TABLE media DROP COLUMN favorite;
                ALTER TABLE media DROP COLUMN region;
                ALTER TABLE media DROP COLUMN original_source;
                ALTER TABLE media DROP COLUMN original_date;
                ALTER TABLE media DROP COLUMN extractor;
                PRAGMA user_version=1;
                """;
            drop.ExecuteNonQuery();
        }
        var before = Catalog.Page(legacy, root, null, null, 200);
        var snapshot = Path.Combine(output, "before-index.sqlite");
        Expect<DirectoryNotFoundException>(() => Catalog.Optimize(legacy, Path.Combine(output, "missing", "backup.sqlite")), "no index without backup");
        Check(Catalog.Optimize(legacy, snapshot) && !Catalog.Optimize(legacy, snapshot), "legacy index installed once");
        Check(before.SequenceEqual(Catalog.Page(legacy, root, null, null, 200))
            && Catalog.List(snapshot).SequenceEqual(Catalog.List(legacy)), "legacy ordering and full backup preserved");
        Catalog.Verify(legacy);
        var entry = before.Single(x => x.RelativePath == "촬영 A.JPG");
        Catalog.CorrectDate(legacy, entry, new DateOnly(2024, 2, 29));
        Check(Catalog.Scan(root, legacy).Skipped == 0, "old extraction version reprocessed");
        var corrected = Catalog.Page(legacy, root, new(2024, 2, 29), new(2024, 2, 29), 200).Single();
        Check(corrected.DateSource == "user" && Catalog.Detail(legacy, corrected).OriginalDate == entry.DateText,
            "date correction and original survive reanalysis");
        var damaged = Path.Combine(output, "damaged-correction.sqlite");
        Catalog.Backup(legacy, damaged);
        Check(Catalog.Inspect(damaged).Count == Catalog.Inspect(legacy).Count, "valid correction survives backup");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = damaged, Pooling = false }.ToString()))
        {
            connection.Open();
            using var corrupt = connection.CreateCommand();
            corrupt.CommandText = "UPDATE media SET original_date=NULL WHERE date_source='user'";
            corrupt.ExecuteNonQuery();
        }
        Expect<IOException>(() => Catalog.Inspect(damaged), "broken correction refused before restore");
        Catalog.CorrectDate(legacy, corrected, null);
        Check(Catalog.Page(legacy, root, null, null, 200).Contains(entry), "reset correction restores original");
        CheckVideo(output);
        CheckCollections(output, database, root, jpeg);
        Console.WriteLine("PASS: catalog self-test completed");
    }

    private static void CheckCollections(string output, string database, string root, string jpeg)
    {
        var copy = Path.Combine(output, "collections-v2.sqlite");
        Catalog.Backup(database, copy);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString()))
        {
            db.Open();
            db.CreateCollation("WINPATH", StringComparer.OrdinalIgnoreCase.Compare);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                DROP INDEX media_live;
                ALTER TABLE media DROP COLUMN live_id;
                DROP TABLE labels; DROP INDEX media_all;
                ALTER TABLE media DROP COLUMN stars; ALTER TABLE media DROP COLUMN favorite;
                PRAGMA user_version=2;
                UPDATE media SET region='서울특별시' WHERE date_text LIKE '2020-01-02%';
                """;
            cmd.ExecuteNonQuery();
        }
        var day = new DateOnly(2020, 1, 2);
        var entry = Catalog.Page(copy, root, day, day, 1).Single();
        var marks = new Organization("여행, 가족, 여행", " Trip, trip, 100% ", 4, true);
        Expect<IOException>(() => Catalog.Organize(copy, entry, marks), "v2 refuses writes before upgrade");
        var snapshot = Path.Combine(output, "v2-backup.sqlite");
        Check(Catalog.Optimize(copy, snapshot) && Catalog.Inspect(snapshot).Count == Catalog.Inspect(copy).Count, "v2 backup and upgrade");
        var other = Directory.CreateDirectory(Path.Combine(output, "다른 사진")).FullName;
        File.Copy(jpeg, Path.Combine(other, entry.RelativePath));
        Catalog.Scan(other, copy);
        var second = Catalog.Page(copy, other, day, day, 1).Single();
        Catalog.Organize(copy, entry, marks);
        Catalog.Organize(copy, second, marks with { Stars = 5, Favorite = false });
        var all = new CollectionFilter(true, "여행", "TRIP", 4);
        var pair = Catalog.Page(copy, root, day, day, 10, filter: all);
        Check(pair.Count == 2 && pair[0].Root != pair[1].Root && pair[0].RelativePath == pair[1].RelativePath,
            "same path and date across folders, album/tag normalized");
        Check(Catalog.Page(copy, root, day, day, 1, pair[0], filter: all).Single() == pair[1]
            && Catalog.Page(copy, root, day, day, 1, pair[1], true, filter: all).Single() == pair[0], "multi-root cursors both ways");
        Check(Catalog.Page(copy, root, day, day, 10, region: "서울", filter: all with { FavoritesOnly = true }).Single().Root == root
            && Catalog.Page(copy, root, day, day, 10, filter: all with { MinimumStars = 5 }).Single().Root == other
            && Catalog.Page(copy, root, day, day, 10, filter: all with { Tag = "%" }).Count == 0, "combined filters and literal names");
        Expect<ArgumentOutOfRangeException>(() => Catalog.Organize(copy, entry, marks with { Stars = 6 }), "invalid rating rejected");
        Expect<IOException>(() => Catalog.Organize(copy, entry with { Length = -1 }, marks), "stale file rejected");
        var saved = Catalog.ReadOrganization(copy, entry);
        Check(saved.Albums == "가족, 여행" && saved.Tags == "100%, Trip" && saved.Favorite && saved.Stars == 4, "multiple labels deduplicated");
        Catalog.CorrectDate(copy, entry, day.AddDays(1));
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString()))
        {
            db.Open();
            db.CreateCollation("WINPATH", StringComparer.OrdinalIgnoreCase.Compare);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                DROP INDEX media_live;
                ALTER TABLE media DROP COLUMN live_id;
                UPDATE media SET extractor=2;
                PRAGMA user_version=3;
                """;
            cmd.ExecuteNonQuery();
        }
        var v3 = Path.Combine(output, "v3-backup.sqlite");
        Check(Catalog.Optimize(copy, v3) && Catalog.ReadOrganization(v3, entry) == saved, "v3 backup before live upgrade");
        Catalog.Scan(root, copy);
        var corrected = Catalog.Page(copy, root, day.AddDays(1), day.AddDays(1), 10, region: "서울", filter: all).Single();
        Check(corrected.DateSource == "user" && Catalog.ReadOrganization(copy, corrected) == saved,
            "live rescan preserves date, region and organization");
        Catalog.CorrectDate(copy, corrected, null);
        var backup = Path.Combine(output, "organized.sqlite");
        Catalog.Backup(copy, backup);
        Catalog.Inspect(backup);
        File.SetLastWriteTimeUtc(Path.Combine(other, entry.RelativePath), DateTime.UtcNow.AddHours(-2));
        Catalog.Scan(other, copy);
        Check(Catalog.ReadOrganization(backup, entry) == saved && Catalog.ReadOrganization(copy, second).Stars == 5, "backup and changed file rescan retain organization");
        Catalog.Organize(copy, entry, new("", "", 0, false));
        Check(Catalog.Page(copy, root, null, null, 10, filter: all).Single().Root == other, "clearing does not affect other folder");
    }

    private static void CheckVideo(string output)
    {
        var folder = Directory.CreateDirectory(Path.Combine(output, "영상 시험")).FullName;
        var path = Path.Combine(folder, "여행.MOV");
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(VideoMetadata.Bin, "ffmpeg.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-v", "error", "-nostdin", "-n", "-f", "lavfi", "-i", "color=size=160x90:duration=0.2",
                "-movflags", "use_metadata_tags", "-metadata", "com.apple.quicktime.creationdate=2024-03-01T00:00:01+0900",
                "-metadata", "creation_time=2024-02-29T15:00:01Z", "-metadata", "com.apple.quicktime.location.ISO6709=+37.5665+126.9780+012.3/",
                "-metadata", "com.apple.quicktime.model=Test Phone",
                "-metadata", "com.apple.quicktime.content.identifier=12345678-1234-4321-ABCD-0123456789AB", path }
        })!;
        process.WaitForExit();
        Check(process.ExitCode == 0, "synthetic MOV generated");
        var hash = SHA256.HashData(File.ReadAllBytes(path));
        var db = Path.Combine(output, "video.sqlite");
        Catalog.Scan(folder, db);
        var row = Catalog.List(db).Single();
        Check(row.DateText == "2024-03-01T00:00:01.0000000" && row.Offset == "+09:00"
            && row.DateSource == "quicktime-original" && row.Width == 160 && row.ExifJson.Contains("Test Phone"),
            "MOV local midnight takes precedence over UTC creation");
        Check(GpsMetadata.Read(row.ExifJson).Coordinates == new GpsCoordinates(37.5665, 126.978)
            && hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))), "MOV GPS and original bytes");
        var tags = new VideoMetadata { Tags = { ["creation_time"] = "2024-02-29T23:59:59" } };
        Check(tags.Capture() is { Offset: null, Source: "video-created" }, "no timezone guessed");
        tags.Tags["location"] = "-33.8650+151.2090/";
        Check(GpsMetadata.Read(JsonSerializer.Serialize(tags)).Coordinates == new GpsCoordinates(-33.865,151.209), "southern video GPS");
        tags.Tags["location"] = "+91.0000-181.0000/";
        Check(GpsMetadata.Read(JsonSerializer.Serialize(tags)).Error == "GPS_INVALID_VALUE", "out-of-range video GPS refused");
        CheckLivePhoto(output, db, folder, path);
    }

    private static void CheckLivePhoto(string output, string db, string folder, string movie)
    {
        var photos = Directory.CreateDirectory(Path.Combine(output, "사진 시험")).FullName;
        var still = Path.Combine(photos, "renamed.jpg");
        var note = Convert.FromHexString("4170706C6520694F530000014D4D000100110002000000250000002000000000")
            .Concat("12345678-1234-4321-abcd-0123456789ab\0"u8.ToArray()).ToArray();
        using (var image = new MagickImage(MagickColors.Blue, 60, 40))
        {
            image.Write(Path.Combine(photos, "여행.jpg"));
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.MakerNote, note);
            image.SetProfile(exif);
            image.Write(still);
        }
        Catalog.Scan(photos, db);
        MediaEntry Photo() => Catalog.Page(db, photos, null, null, 10).Single(x => x.RelativePath == "renamed.jpg");
        var photo = Photo();
        Check(photo.IsLive && Catalog.Page(db, folder, null, null, 1).Single().IsLive
            && Catalog.LiveMovie(db, photo).RelativePath == "여행.MOV", "renamed pair across folders by Apple identifier");
        Check(!Catalog.Page(db, photos, null, null, 10).Single(x => x.RelativePath == "여행.jpg").IsLive, "no filename guess");
        Check(Catalog.Scan(photos, db).Skipped == 2, "live photo incremental scan");
        var backup = Path.Combine(output, "live-backup.sqlite");
        Catalog.Backup(db, backup);
        Check(Catalog.Inspect(backup).Count == 3 && Catalog.LiveMovie(backup, photo).Root == folder, "live backup");
        var duplicate = Path.Combine(folder, "duplicate.mov");
        File.Copy(movie, duplicate);
        Catalog.Scan(folder, db);
        Check(!Photo().IsLive, "duplicate video blocks pairing");
        Expect<IOException>(() => Catalog.LiveMovie(db, photo), "stale selection after duplicate refused");
        File.WriteAllText(duplicate, "broken");
        Catalog.Scan(folder, db);
        Check(Photo().IsLive, "changed video clears old identifier");
        File.SetLastWriteTimeUtc(movie, DateTime.UtcNow.AddDays(-1));
        Expect<IOException>(() => Catalog.LiveMovie(db, photo), "changed video requires rescan");
        Check(Catalog.AppleIdentifier(note[..30]) is null, "truncated maker note ignored");
        note[24] = 255;
        Check(Catalog.AppleIdentifier(note) is null, "invalid maker note offset ignored");
    }

    private static void CheckBackup(string database, string output)
    {
        var sourceHash = SHA256.HashData(File.ReadAllBytes(database));
        var backup = Path.Combine(output, "backup.sqlite");
        Catalog.Backup(database, backup);
        var summary = Catalog.Inspect(backup);
        Check(summary.Count == Catalog.List(database).Count && summary.Roots.Count == 2 && summary.First is not null,
            "recovery summary reads all folders and dates");
        Check(Catalog.List(database).SequenceEqual(Catalog.List(backup)), "backup reopens with identical catalog rows");
        Check(sourceHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(database))), "backup does not modify source database");
        var backupHash = SHA256.HashData(File.ReadAllBytes(backup));
        Expect<IOException>(() => Catalog.Backup(database, backup), "existing backup refused");
        Expect<IOException>(() => Catalog.Backup(database, database), "source overwrite refused");
        Check(backupHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(backup))), "existing backup preserved");
        Expect<DirectoryNotFoundException>(() => Catalog.Backup(database, Path.Combine(output, "missing", "backup.sqlite")), "missing backup directory rejected");
        var invalid = Path.Combine(output, "corrupt.sqlite"); File.WriteAllText(invalid, "not a database");
        var failed = Path.Combine(output, "failed-backup.sqlite");
        Expect<SqliteException>(() => Catalog.Backup(invalid, failed), "corrupt source rejected");
        Check(!File.Exists(failed) && !Directory.GetFiles(output, ".photo-backup-*").Any(), "failure leaves no published or temporary backup");
        var inconsistent = Path.Combine(output, "inconsistent.sqlite");
        Catalog.Backup(database, inconsistent);
        using (var broken = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = inconsistent, Pooling = false }.ToString()))
        {
            broken.Open();
            using var command = broken.CreateCommand();
            command.CommandText = "CREATE TABLE invalid_fixture(value INTEGER CHECK(value>0)); PRAGMA ignore_check_constraints=ON; INSERT INTO invalid_fixture VALUES(-1);";
            command.ExecuteNonQuery();
        }
        Expect<IOException>(() => Catalog.Inspect(inconsistent), "unexpected schema rejected");
        Expect<IOException>(() => Catalog.Backup(inconsistent, failed), "integrity failure prevents publication");
        Check(!File.Exists(failed) && !Directory.GetFiles(output, ".photo-backup-*").Any(), "integrity failure cleans owned temporary files");
        using (var writer = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            writer.Open();
            writer.CreateCollation("WINPATH", (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left, right));
            using var command = writer.CreateCommand();
            command.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; UPDATE media SET offset_text='+01:23';";
            command.ExecuteNonQuery();
            Check(new FileInfo(database + "-wal").Length > 0, "committed changes remain in WAL during backup");
            var walBackup = Path.Combine(output, "wal-backup.sqlite");
            Catalog.Backup(database, walBackup);
            Check(Catalog.Inspect(walBackup).Count == summary.Count, "WAL snapshot passes restore inspection");
            Check(Catalog.List(walBackup).All(row => row.Offset == "+01:23"), "backup includes committed WAL changes");
        }
    }

    private static void CheckGps()
    {
        static string Json(uint[] latitude, uint[] longitude, string northSouth = "N", string eastWest = "E", uint denominator = 1) =>
            JsonSerializer.Serialize(new
            {
                GPSLatitude = latitude.Select(n => new { Numerator = n, Denominator = denominator }),
                GPSLongitude = longitude.Select(n => new { Numerator = n, Denominator = denominator }),
                GPSLatitudeRef = northSouth, GPSLongitudeRef = eastWest
            });
        var valid = Json([37, 30, 0], [126, 15, 0]);
        Check(GpsMetadata.Read(valid).Coordinates == new GpsCoordinates(37.5, 126.25), "GPS rational conversion");
        Check(GpsMetadata.Read(Json([37, 30, 0], [126, 15, 0], denominator: 2)).Coordinates == new GpsCoordinates(18.75, 63.125), "GPS fractional rationals");
        Check(GpsMetadata.Read(Json([37, 30, 0], [126, 15, 0], "S", "W")).Coordinates == new GpsCoordinates(-37.5, -126.25), "GPS south west signs");
        Check(GpsMetadata.Read(Json([1, 0, 0], [2, 0, 0], " s\0 ", "w")).Coordinates == new GpsCoordinates(-1, -2), "GPS reference padding and case");
        Check(GpsMetadata.Read(Json([0, 0, 0], [0, 0, 0])).Coordinates == new GpsCoordinates(0, 0), "GPS zero is valid");
        Check(GpsMetadata.Read(Json([90, 0, 0], [180, 0, 0])).Coordinates == new GpsCoordinates(90, 180), "GPS poles and antimeridian");
        foreach (var invalid in new[]
        {
            Json([90, 1, 0], [180, 0, 0]), Json([0, 0, 0], [180, 0, 1]),
            Json([1, 60, 0], [2, 0, 0]), Json([1, 0, 60], [2, 0, 0]),
            Json([1, 0], [2, 0, 0]), Json([1, 0, 0], [2, 0, 0], denominator: 0),
            Json([1, 0, 0], [2, 0, 0], "X", "E"), Json([1, 0, 0], [2, 0, 0], "", "E")
        }) Check(GpsMetadata.Read(invalid).Error == "GPS_INVALID_VALUE", "GPS invalid value rejected");
        var negative = JsonNode.Parse(valid)!;
        negative["GPSLatitude"]![0]!["Numerator"] = -1;
        Check(GpsMetadata.Read(negative.ToJsonString()).Error == "GPS_INVALID_VALUE", "GPS negative rational rejected");
        var wrongType = JsonNode.Parse(valid)!;
        wrongType["GPSLongitude"] = "126.25";
        Check(GpsMetadata.Read(wrongType.ToJsonString()).Error == "GPS_INVALID_VALUE", "GPS wrong type rejected");
        var partial = JsonNode.Parse(valid)!.AsObject();
        partial.Remove("GPSLatitudeRef");
        Check(GpsMetadata.Read(partial.ToJsonString()).Error == "GPS_INCOMPLETE", "GPS missing direction not guessed");
        Check(GpsMetadata.Read("{}") == new GpsReadResult(null, null), "GPS absent remains unknown");
        Check(GpsMetadata.Read("{").Error == "GPS_INVALID_JSON" && GpsMetadata.Read("[]").Error == "GPS_INVALID_JSON", "GPS malformed JSON rejected");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }

    private static void Expect<T>(Action action, string message) where T : Exception
    {
        try { action(); }
        catch (T) { Console.WriteLine("PASS: " + message); return; }
        throw new Exception("FAIL: " + message);
    }
}
