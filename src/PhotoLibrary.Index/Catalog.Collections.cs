// 사진 파일과 분리된 앨범·태그 연결, 별점과 즐겨찾기를 한 번에 저장합니다.
using Microsoft.Data.Sqlite;

namespace PhotoLibrary.Index;

public sealed record CollectionFilter(bool AllFolders = false, string Album = "", string Tag = "",
    int MinimumStars = 0, bool FavoritesOnly = false);

public sealed record Organization(string Albums, string Tags, int Stars, bool Favorite);

public static partial class Catalog
{
    private const string LabelsSchema = """
        CREATE TABLE labels(root TEXT COLLATE WINPATH NOT NULL, relative_path TEXT COLLATE WINPATH NOT NULL,
            kind INTEGER NOT NULL CHECK(kind IN (0,1)), name TEXT COLLATE WINPATH NOT NULL,
            PRIMARY KEY(root,relative_path,kind,name), FOREIGN KEY(root,relative_path) REFERENCES media(root,relative_path))
        """;
    private static readonly string CollectionsUpgrade = $"""
        ALTER TABLE media ADD COLUMN stars INTEGER NOT NULL DEFAULT 0;
        ALTER TABLE media ADD COLUMN favorite INTEGER NOT NULL DEFAULT 0;
        {LabelsSchema};
        CREATE INDEX labels_name ON labels(kind,name,root,relative_path);
        CREATE INDEX media_all ON media(date_text DESC,root,relative_path);
        PRAGMA user_version=3;
        """;

    private static void RequireCollections(SqliteConnection db)
    {
        if (SchemaVersion(db) < 3) throw new IOException("먼저 ‘검색 최적화’에서 백업 후 사진함을 업데이트하세요.");
    }

    private static string[] Names(string text)
    {
        var names = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length > 50 || names.Any(name => name.Length > 80 || name.Any(char.IsControl)))
            throw new ArgumentException("앨범과 태그는 각각 최대 50개, 이름은 제어문자 없이 80자까지 가능합니다.");
        return names;
    }

    public static (List<string> Albums, List<string> Tags) CollectionNames(string database)
    {
        using var db = Open(Path.GetFullPath(database), create: false);
        RequireCollections(db);
        using var cmd = Command(db, "SELECT DISTINCT kind,name FROM labels ORDER BY kind,name");
        using var rows = cmd.ExecuteReader();
        var albums = new List<string>();
        var tags = new List<string>();
        while (rows.Read()) (rows.GetInt32(0) == 0 ? albums : tags).Add(rows.GetString(1));
        return (albums, tags);
    }

    public static Organization ReadOrganization(string database, MediaEntry entry)
    {
        using var db = Open(Path.GetFullPath(database), create: false);
        RequireCollections(db);
        using var cmd = Command(db, """
            SELECT m.stars,m.favorite,l.kind,l.name FROM media m LEFT JOIN labels l USING(root,relative_path)
            WHERE m.root=$root AND m.relative_path=$path ORDER BY l.kind,l.name
            """, ("$root", entry.Root), ("$path", entry.RelativePath));
        using var rows = cmd.ExecuteReader();
        if (!rows.Read()) throw new IOException("사진을 다시 선택하세요.");
        var stars = rows.GetInt32(0);
        var favorite = rows.GetBoolean(1);
        var albums = new List<string>();
        var tags = new List<string>();
        do
        {
            if (!rows.IsDBNull(2)) (rows.GetInt32(2) == 0 ? albums : tags).Add(rows.GetString(3));
        } while (rows.Read());
        return new(string.Join(", ", albums), string.Join(", ", tags), stars, favorite);
    }

    public static void Organize(string database, MediaEntry entry, Organization value)
    {
        if (value.Stars is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(value));
        var names = new[] { Names(value.Albums), Names(value.Tags) };
        using var db = Open(Path.GetFullPath(database), create: false, verify: true);
        RequireCollections(db);
        using var transaction = db.BeginTransaction();
        using var cmd = Command(db, """
            UPDATE media SET stars=$stars,favorite=$favorite
            WHERE root=$root AND relative_path=$path AND length=$size AND modified_ticks=$ticks
            """, ("$root", entry.Root), ("$path", entry.RelativePath), ("$size", entry.Length),
            ("$ticks", entry.ModifiedTicks), ("$stars", value.Stars), ("$favorite", value.Favorite));
        cmd.Transaction = transaction;
        if (cmd.ExecuteNonQuery() != 1) throw new IOException("파일 정보가 바뀌었습니다. 다시 조회하세요.");
        cmd.CommandText = "DELETE FROM labels WHERE root=$root AND relative_path=$path";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO labels(root,relative_path,kind,name) VALUES($root,$path,$kind,$name)";
        var kind = cmd.Parameters.Add("$kind", SqliteType.Integer);
        var name = cmd.Parameters.Add("$name", SqliteType.Text);
        for (var i = 0; i < names.Length; i++)
        {
            kind.Value = i;
            foreach (var label in names[i]) { name.Value = label; cmd.ExecuteNonQuery(); }
        }
        transaction.Commit();
    }
}
