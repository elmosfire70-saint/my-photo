// Apple 식별자를 읽어 유일한 사진·동영상 쌍만 연결하고 재생 직전 원본 상태를 확인합니다.
using System.Buffers.Binary;
using System.Text;

namespace PhotoLibrary.Index;

public static partial class Catalog
{
    private const string LiveUpgrade = """
        ALTER TABLE media ADD COLUMN live_id TEXT;
        CREATE INDEX media_live ON media(live_id) WHERE live_id IS NOT NULL;
        PRAGMA user_version=4;
        """;

    // 현재 목록의 기간·앨범·등록 폴더 밖에 있는 동영상도 같은 DB에서 찾는다.
    private const string LivePair = """
        CASE WHEN live_id IS NULL THEN 0 ELSE (
          SELECT count(*)=2 AND sum(lower(substr(p.relative_path,-4)) IN ('.mov','.mp4'))=1
          FROM media p WHERE p.live_id=media.live_id
        ) END
        """;

    private static string? Identifier(string? text) =>
        Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty ? id.ToString("D") : null;

    internal static string? AppleIdentifier(ReadOnlySpan<byte> note)
    {
        if (note.Length < 16 || !note.StartsWith("Apple iOS\0"u8)) return null;
        var little = note[12..14].SequenceEqual("II"u8);
        if (!little && !note[12..14].SequenceEqual("MM"u8)) return null;
        int Short(ReadOnlySpan<byte> bytes) => little
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
        int Int(ReadOnlySpan<byte> bytes) => little
            ? BinaryPrimitives.ReadInt32LittleEndian(bytes) : BinaryPrimitives.ReadInt32BigEndian(bytes);
        var end = 16 + Short(note[14..]) * 12;
        if (end > note.Length) return null;
        string? result = null;
        for (var i = 16; i < end; i += 12)
        {
            var tag = note.Slice(i, 12);
            if (Short(tag) != 0x0011) continue;
            var length = Int(tag[4..]);
            var offset = Int(tag[8..]);
            if (result != null || Short(tag[2..]) != 2 || length is not (36 or 37)
                || offset < end || offset > note.Length - length || length == 37 && note[offset + 36] != 0) return null;
            result = Identifier(Encoding.ASCII.GetString(note.Slice(offset, 36)));
            if (result is null) return null;
        }
        return result;
    }

    public static (string Root, string RelativePath) LiveMovie(string database, MediaEntry photo)
    {
        using var db = Open(Path.GetFullPath(database), create: false);
        if (!photo.IsLive || IsVideo(photo.RelativePath) || SchemaVersion(db) < 4)
            throw new IOException("연결된 Live Photo가 없습니다.");
        using var cmd = Command(db, """
            SELECT root,relative_path,length,modified_ticks FROM media WHERE live_id=(
              SELECT live_id FROM media WHERE root=$root AND relative_path=$path
                AND length=$length AND modified_ticks=$ticks AND error IS NULL
            ) LIMIT 3
            """, ("$root", photo.Root), ("$path", photo.RelativePath), ("$length", photo.Length), ("$ticks", photo.ModifiedTicks));
        using var rows = cmd.ExecuteReader();
        (string Root, string RelativePath)? movie = null;
        int count = 0;
        while (rows.Read())
        {
            var root = rows.GetString(0);
            var path = rows.GetString(1);
            if (++count > 2) break;
            var file = new FileInfo(ResolveMediaPath(root, path));
            if (file.Length != rows.GetInt64(2) || file.LastWriteTimeUtc.Ticks != rows.GetInt64(3))
                throw new IOException("원본이 변경되었습니다. 해당 폴더를 다시 수집하세요.");
            if (IsVideo(path)) movie = (root, path);
        }
        if (count != 2 || movie is null) throw new IOException("사진과 영상이 일대일로 연결되지 않습니다. 다시 조회하세요.");
        return movie.Value;
    }
}
