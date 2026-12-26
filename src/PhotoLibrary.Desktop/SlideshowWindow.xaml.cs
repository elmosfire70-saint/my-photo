// 사진은 시간 간격, 동영상은 재생 종료에 맞춰 전체 화면 목록을 이동합니다.
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

public partial class SlideshowWindow : Window
{
    private const int PageSize = 200;
    private readonly string _database, _root, _region;
    private readonly CollectionFilter _collection;
    private readonly DateOnly? _from, _to;
    private readonly DispatcherTimer _timer = new();
    private IReadOnlyList<MediaEntry> _page;
    private int _pageOffset = -1, _position;
    private bool _busy, _closed, _atEnd;
    private bool _singleMovie;
    internal long StartTime { get; set; }
    internal bool IsPlaying { get; private set; }
    internal int IntervalSeconds { get; private set; }
    internal MediaEntry? Current { get; private set; }
    internal int Position => _position;
    internal Task DisplayTask { get; private set; } = Task.CompletedTask;

    internal SlideshowWindow(string database, string root, DateOnly? from, DateOnly? to,
        int position, int seconds, bool autoPlay, MediaEntry? firstItem, MediaEntry[] initialPage, string region, CollectionFilter collection)
    {
        InitializeComponent();
        Movie.Controls.Background = System.Windows.Media.Brushes.Black;
        Movie.Information.Visibility = Visibility.Collapsed;
        _database = database; _root = root; _from = from; _to = to; _position = position;
        _page = initialPage;
        _region = region;
        _collection = collection;
        if (_page.Count > 0) _pageOffset = position / PageSize * PageSize;
        IntervalSeconds = seconds;
        IntervalInput.Text = seconds.ToString(CultureInfo.InvariantCulture);
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        SetPlaying(autoPlay);
        _timer.Tick += (_, _) =>
        {
            if (IsPlaying && Photo.Source is not null) DisplayTask = NavigateAsync(_position + 1, 1, automatic: true);
        };
        Movie.Finished += error =>
        {
            if (_closed || _busy) return;
            if (IsPlaying) DisplayTask = NavigateAsync(_position + 1, 1, automatic: true);
            else Hint.Text = error ?? "동영상 재생 완료 · Space 다시 재생 · Esc 복귀";
        };
        Loaded += (_, _) => DisplayTask = NavigateAsync(position, 1, requiredItem: firstItem);
        Closed += (_, _) =>
        {
            _closed = true;
            SetPlaying(false);
            _lifetime.Cancel();
            _lifetime.Dispose();
            Photo.Source = null;
            Movie.Dispose();
        };
    }

    internal static bool TrySeconds(string text, out int seconds) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out seconds) && seconds is >= 1 and <= 300;

    private sealed record Frame(int Position, MediaEntry Row, BitmapSource? Bitmap, long Length, DateTime Modified);
    private readonly SemaphoreSlim _reader = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _ahead;
    private Task<Frame?>? _next;
    private int _generation;
    internal bool HasPreparedItem => _next is { IsCompletedSuccessfully: true, Result: not null };

    private void CancelAhead()
    {
        _generation++;
        _ahead?.Cancel();
        _ahead?.Dispose();
        _ahead = null;
        _next = null;
    }

    private void SetPlaying(bool playing)
    {
        IsPlaying = playing;
        _timer.Stop();
        CancelAhead();
        UpdateControls();
        Schedule();
    }

    private void UpdateControls()
    {
        PlayPause.Content = IsPlaying ? "일시정지 (Space)" : _singleMovie ? "슬라이드쇼 시작" : "재생 (Space)";
        Movie.PlayButton.Visibility = Movie.PauseButton.Visibility = Movie.StopButton.Visibility =
            _singleMovie ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Schedule()
    {
        if (!IsPlaying || _busy || _closed || _atEnd || Current is null) return;
        if (Photo.Source is not null) _timer.Start();
        _ahead = new CancellationTokenSource();
        _next = PrepareAsync(_position + 1, 1, _ahead.Token);
        // 사용자가 방향을 바꿔 결과를 버려도 작업 예외는 관찰한다.
        _ = _next.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
    }

    private static FileInfo Inspect(MediaEntry row) => new(Catalog.ResolveMediaPath(row.Root, row.RelativePath));

    private static bool Unchanged(Frame frame)
    {
        try
        {
            var file = Inspect(frame.Row);
            return file.Length == frame.Length && file.LastWriteTimeUtc == frame.Modified;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private async Task<Frame?> PrepareAsync(int target, int direction, CancellationToken token, MediaEntry? requiredItem = null)
    {
        await _reader.WaitAsync(token);
        try
        {
            return await Task.Run(() =>
            {
                while (target >= 0)
                {
                    token.ThrowIfCancellationRequested();
                    var offset = target / PageSize * PageSize;
                    if (offset != _pageOffset)
                    {
                        var previous = offset == _pageOffset - PageSize;
                        var anchor = previous ? _page[0] : offset == _pageOffset + PageSize ? _page[^1] : null;
                        var page = Catalog.Page(_database, _root, _from, _to, PageSize, anchor, previous,
                            offset: anchor is null ? offset : 0, region: _region, filter: _collection);
                        if (page.Count == 0) break;
                        _page = page;
                        _pageOffset = offset;
                    }
                    var index = target - offset;
                    if (index >= _page.Count) break;
                    var row = _page[index];
                    if (requiredItem is not null && row != requiredItem) return null;
                    if (row.Error is null)
                    {
                        try
                        {
                            token.ThrowIfCancellationRequested();
                            var file = Inspect(row);
                            var length = file.Length;
                            var modified = file.LastWriteTimeUtc;
                            var bitmap = Catalog.IsVideo(row.RelativePath) ? null : PreviewLoader.Load(row.Root, row.RelativePath);
                            return new Frame(target, row, bitmap, length, modified);
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ImageMagick.MagickException)
                        { /* 읽기 실패한 파일만 건너뛴다. */ }
                    }
                    if (requiredItem is not null) return null;
                    target += direction;
                }
                return null;
            }, token);
        }
        finally { _reader.Release(); }
    }

    private async Task NavigateAsync(int target, int direction, bool automatic = false, MediaEntry? requiredItem = null)
    {
        if (_busy || _closed) return;
        _busy = true;
        _timer.Stop();
        Previous.IsEnabled = Next.IsEnabled = false;
        var pending = direction == 1 && target == _position + 1 ? _next : null;
        if (pending is null) CancelAhead();
        var generation = _generation;
        if (pending?.IsCompletedSuccessfully != true) Hint.Text = "불러오는 중…";
        try
        {
            var frame = await (pending ?? PrepareAsync(target, direction, _lifetime.Token, requiredItem));
            if (_closed || automatic && generation != _generation) return;
            if (pending is not null && frame is not null && !await Task.Run(() => Unchanged(frame)))
            {
                if (_closed || automatic && generation != _generation) return;
                frame = await PrepareAsync(frame.Position, direction, _lifetime.Token);
            }
            if (_closed || automatic && generation != _generation) return;
            while (frame is { Bitmap: null })
            {
                try
                {
                    await Movie.LoadAsync(frame.Row.Root, frame.Row.RelativePath,
                        startTime: requiredItem is null ? 0 : StartTime);
                    if (_closed) return;
                    Movie.Visibility = Visibility.Visible;
                    Movie.UpdateLayout();
                    if (!Movie.Play())
                    {
                        Movie.Reset();
                        Movie.Visibility = Visibility.Collapsed;
                        throw new IOException("동영상을 재생할 수 없습니다.");
                    }
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (_closed) return;
                    if (requiredItem is not null && !IsPlaying) { frame = null; break; }
                    requiredItem = null;
                    frame = await PrepareAsync(frame.Position + direction, direction, _lifetime.Token);
                    if (_closed) return;
                }
            }
            if (frame is null)
            {
                if (requiredItem is not null)
                {
                    SetPlaying(false);
                    PlayPause.IsEnabled = false;
                    Hint.Text = "선택한 사진 또는 동영상을 열 수 없습니다. Esc로 돌아가 목록과 원본을 확인하세요.";
                    return;
                }
                _atEnd = direction > 0;
                if (Movie.IsVisible && IsPlaying) Movie.Pause();
                SetPlaying(false);
                var kind = Movie.IsVisible ? "동영상" : "사진";
                Hint.Text = Current is null ? "표시할 사진이나 동영상이 없습니다."
                    : _atEnd ? $"마지막 {kind}입니다. 다시 재생하면 처음부터 시작합니다." : $"첫 번째 {kind}입니다.";
                return;
            }
            if (frame.Bitmap is not null && Movie.IsVisible)
            {
                Movie.Reset();
                Movie.Visibility = Visibility.Collapsed;
            }
            _singleMovie = frame.Bitmap is null && !IsPlaying;
            UpdateControls();
            Current = frame.Row;
            _position = frame.Position;
            _atEnd = false;
            Photo.Source = frame.Bitmap;
            Caption.Text = _collection.AllFolders ? Path.Combine(frame.Row.Root, frame.Row.RelativePath) : frame.Row.RelativePath;
            var skipped = Math.Abs(frame.Position - target);
            Hint.Text = (frame.Bitmap is not null ? $"화면 맞춤 · 사진 {IntervalSeconds}초 간격 · Esc 복귀"
                : _singleMovie ? "단일 영상 · Space 재생/일시정지 · Esc 복귀" : "영상 종료 후 자동 이동 · Esc 복귀")
                + (skipped > 0 ? $" · {skipped}개 오류/읽기 실패 건너뜀" : "");
        }
        catch (OperationCanceledException) when (_closed || generation != _generation) { }
        catch (Exception exception) { if (!_closed && generation == _generation) { SetPlaying(false); Hint.Text = "미디어 조회 실패 · " + exception.Message; } }
        finally
        {
            CancelAhead();
            _busy = false;
            if (!_closed)
            {
                Previous.IsEnabled = Next.IsEnabled = Current is not null;
                Schedule();
            }
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => DisplayTask = NavigateAsync(_position - 1, -1);
    private void Next_Click(object sender, RoutedEventArgs e) => DisplayTask = NavigateAsync(_position + 1, 1);
    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (!PlayPause.IsEnabled || _busy) return;
        if (_singleMovie) _atEnd = false;
        if (Movie.IsVisible && !_atEnd)
        {
            if (IsPlaying) Movie.Pause();
            else if (!Movie.Play()) { Hint.Text = "동영상을 재생할 수 없습니다."; return; }
            Hint.Text = IsPlaying ? "일시정지 · Space 계속" : "영상 종료 후 자동 이동 · Esc 복귀";
        }
        _singleMovie = false;
        SetPlaying(!IsPlaying);
        if (IsPlaying && !_busy && (_atEnd || Current is null)) DisplayTask = NavigateAsync(0, 1);
    }
    private void ApplyInterval_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySeconds(IntervalInput.Text, out var seconds))
        { Hint.Text = $"1~300초의 정수를 입력하세요. 기존 {IntervalSeconds}초 설정은 유지됩니다."; IntervalInput.Focus(); return; }
        IntervalSeconds = seconds;
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        if (!Movie.IsVisible && !_busy) SetPlaying(IsPlaying);
        Hint.Text = $"사진 {seconds}초 간격 적용 · Space 재생/일시정지 · Esc 복귀";
    }
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Escape or Key.F11) { e.Handled = true; Close(); return; }
        if (e.OriginalSource is TextBox)
        { if (e.Key == Key.Enter) { e.Handled = true; ApplyInterval_Click(this, e); } return; }
        switch (e.Key)
        {
            case Key.Space:
                e.Handled = true;
                if (_singleMovie && !_busy)
                {
                    if (Movie.Player?.IsPlaying == true) Movie.Pause();
                    else Movie.Play();
                }
                else PlayPause_Click(this, e);
                break;
            case Key.Left: e.Handled = true; Previous_Click(this, e); break;
            case Key.Right: e.Handled = true; Next_Click(this, e); break;
        }
    }
}
