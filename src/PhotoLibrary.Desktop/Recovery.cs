// 검증된 사진함 복사본과 이전 DB의 시작 경로를 한 번에 전환합니다.
using System.IO;
using System.Text.Json;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal sealed class Recovery(string directory)
{
    internal sealed record State(string Active, string? Previous);
    private readonly string _path = Path.Combine(directory, "recovery.json");

    internal State? Read()
    {
        if (!File.Exists(_path)) return null;
        var file = new FileInfo(_path);
        if (file.Length > 65536 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("복구 설정 파일을 확인하세요.");
        var state = JsonSerializer.Deserialize<State>(File.ReadAllText(_path));
        if (state is null || !Path.IsPathFullyQualified(state.Active)
            || state.Previous is not null && !Path.IsPathFullyQualified(state.Previous))
            throw new IOException("복구 설정 경로가 잘못되었습니다.");
        return state;
    }

    internal (State State, Catalog.Summary Summary) Switch(string source, string current, bool rollback, Func<string, bool> confirm)
    {
        Directory.CreateDirectory(directory);
        using var gate = new FileStream(_path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        if (rollback && Read()?.Previous != source) throw new IOException("이전 DB 설정이 바뀌었습니다. 다시 실행하세요.");
        if (source.Equals(current, StringComparison.OrdinalIgnoreCase))
            throw new IOException("현재 DB가 아닌 백업 파일을 선택하세요.");
        var id = Guid.NewGuid().ToString("N");
        var target = rollback ? source : Path.Combine(directory, $"restored-{id}.sqlite");
        var temporary = _path + "." + id + ".tmp";
        var free = new DriveInfo(Path.GetPathRoot(directory)!).AvailableFreeSpace;
        var size = new FileInfo(source).Length;
        if (!rollback && free < size + 1024 * 1024) throw new IOException("복원 디스크의 공간이 부족합니다.");
        var created = false;
        var committed = false;
        try
        {
            if (!rollback)
            {
                Catalog.Backup(source, target);
                created = true;
            }
            else Catalog.Verify(target);
            // 승인 대기 중 후보 파일이 교체되거나 수정되지 않게 유지한다.
            using var hold = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
            var summary = Catalog.Inspect(target);
            var dates = summary.Count == 0 ? "빈 사진함" : $"{summary.First} ~ {summary.Last}";
            var message = $"대상 파일: {source}\n현재 DB: {current}\n전환할 DB: {target}\n\n" +
                $"폴더 {summary.Roots.Count:N0}개 · 미디어 {summary.Count:N0}건 · {dates}\n" +
                $"최신 항목 GPS: {(summary.SampleGps ? "있음" : "없음 또는 미확인")}\n" +
                $"파일 {size / 1048576d:N2} MB · 전환 전 여유 {free / 1048576d:N0} MB\n\n" +
                "현재 DB는 그대로 남습니다. 사진·동영상 원본은 복원되지 않습니다.\n다음 실행부터도 이 DB를 사용할까요?";
            if (!confirm(message)) throw new OperationCanceledException();
            var state = new State(target, File.Exists(current) ? current : null);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, state);
                stream.Flush(true);
            }
            File.Move(temporary, _path, overwrite: true);
            committed = true;
            return (state, summary);
        }
        finally
        {
            if (!committed && created) File.Delete(target);
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
