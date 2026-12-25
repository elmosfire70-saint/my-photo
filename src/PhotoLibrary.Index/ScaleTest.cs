// 합성 디스크 DB의 모든 페이지를 양방향으로 대조하고 준비된 목록 조회 시간을 측정합니다.
using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace PhotoLibrary.Index;

internal static class ScaleTest
{
    internal static void Run(string output, string root)
    {
        foreach (var total in new[] { 100_000, 1_000_000 })
        {
            var database = Path.Combine(output, $"{total}.sqlite");
            Catalog.Scan(root, database);
            var time = Stopwatch.StartNew();
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
            {
                db.Open();
                db.CreateCollation("WINPATH", (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a, b));
                using var cmd = db.CreateCommand();
                cmd.CommandText = """
                    DROP INDEX media_page;
                    WITH RECURSIVE seq(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM seq WHERE i+1 < $total)
                    INSERT INTO media SELECT $root,printf('사진-%s%07d.jpg',CASE i%2 WHEN 0 THEN 'A' ELSE 'a' END,i),
                        1,i,100,100,date('2025-12-31',printf('-%d days',i/2500))||'T23:59:59.9999999',
                        'exif-original-wall-clock',NULL,'{}','{}',NULL,2,NULL,NULL,NULL,0,0,NULL FROM seq;
                    INSERT INTO media SELECT root||'2',relative_path,length,modified_ticks,width,height,date_text,
                        date_source,offset_text,exif_json,profiles_json,error,extractor,NULL,NULL,NULL,stars,favorite,live_id FROM media WHERE rowid=1;
                    """;
                cmd.Parameters.AddWithValue("$total", total);
                cmd.Parameters.AddWithValue("$root", root);
                cmd.ExecuteNonQuery();
            }
            Console.WriteLine($"{total}: synthetic insert {time.Elapsed.TotalSeconds:F2}s");
            var size = new FileInfo(database).Length;
            time.Restart();
            if (!Catalog.Optimize(database, Path.Combine(output, $"{total}-backup.sqlite"))) throw new Exception("missing upgrade");
            Console.WriteLine($"backup + index {time.Elapsed.TotalSeconds:F2}s, bytes {size} -> {new FileInfo(database).Length}");
            var day = new DateOnly(2025, 12, 31).AddDays(-total / 5000);
            foreach (var filtered in new[] { false, true })
            foreach (var reverse in new[] { false, true })
            {
                var start = filtered ? total / 2 : 0;
                var count = filtered ? 2500 : total;
                DateOnly? bound = filtered ? day : null;
                var samples = new List<double>();
                MediaEntry? anchor = null;
                Catalog.Page(database, root, bound, bound, 200, null, reverse);
                for (var n = 0; n < count; n += 200)
                {
                    time.Restart();
                    var page = Catalog.Page(database, root.ToUpperInvariant(), bound, bound, 200, anchor, reverse);
                    samples.Add(time.Elapsed.TotalMilliseconds);
                    if (page.Count != Math.Min(200, count - n)) throw new Exception($"page size at {n}");
                    var first = start + (reverse ? count - n - page.Count : n);
                    for (var i = 0; i < page.Count; i++)
                        if (page[i].Root != root || page[i].ModifiedTicks != first + i)
                            throw new Exception($"wrong order at {n}+{i}");
                    anchor = reverse ? page[0] : page[^1];
                }
                if (Catalog.Page(database, root, bound, bound, 200, anchor, reverse).Count != 0)
                    throw new Exception("unexpected additional rows");
                samples.Sort();
                var p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
                Console.WriteLine($"PASS {count} rows reverse={reverse} p95={p95:F2} ms max={samples[^1]:F2} ms");
                if (p95 >= 2000) throw new Exception("page latency exceeds target");
            }
        }
    }
}
