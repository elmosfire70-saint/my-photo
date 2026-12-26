// 앱에 포함한 VLC로 로컬 영상의 준비·재생·정지와 자원 수명을 관리합니다.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

public partial class VideoPane : UserControl, IDisposable
{
    private LibVLC? _engine;
    private MediaPlayer? _player;
    private readonly DispatcherTimer _timer;
    private int _generation;
    private bool _updating, _draggingSeek, _disposed;
    private bool _live;
    internal event Action<string?>? Finished;
    internal MediaPlayer? Player => _player;
    internal string EngineVersion => _engine?.Version ?? "not initialized";

    public VideoPane()
    {
        InitializeComponent();
        Seek.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _draggingSeek = true), true);
        Seek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) =>
        {
            if (!_draggingSeek) return;
            _draggingSeek = false;
            if (!e.Canceled && _player?.IsSeekable == true) _player.Position = (float)Seek.Value;
        }), true);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdatePlayback();
    }

    internal async Task LoadAsync(string root, string relativePath, bool live = false, long startTime = 0)
    {
        var path = Catalog.ResolveMediaPath(root, relativePath);
        if (!Catalog.IsVideo(path)) throw new IOException("지원되는 로컬 동영상만 재생합니다.");
        var generation = ++_generation;
        if (_engine is null)
        {
            Core.Initialize(Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64"));
            _engine = new LibVLC("--no-video-title-show", "--no-osd", "--no-metadata-network-access", "--no-sub-autodetect-file",
                "--aout=directsound,mmdevice", "--no-drop-late-frames");
            _player = new MediaPlayer(_engine)
            {
                Volume = (int)Volume.Value, EnableKeyInput = false
            };
            Surface.MediaPlayer = _player;
        }
        Information.Text = "로컬 영상 정보 확인 중…";
        using var media = new Media(_engine, path, FromType.FromPath);
        var status = await media.Parse(MediaParseOptions.ParseLocal, 5000);
        if (_disposed || generation != _generation) return;
        var track = status == MediaParsedStatus.Done ? media.Tracks.FirstOrDefault(t => t.TrackType == TrackType.Video) : default;
        if (status != MediaParsedStatus.Done || track.TrackType != TrackType.Video)
            throw new IOException("동영상 스트림을 읽을 수 없습니다. 손상·지원하지 않는 형식일 수 있습니다.");
        Reset();
        if (startTime > 0 && startTime < media.Duration)
            media.AddOption(FormattableString.Invariant($":start-time={startTime / 1000.0:F3}"));
        var video = track.Data.Video;
        var uhd = (ulong)video.Width * video.Height >= 3840 * 2160;
        var h264 = track.Codec == BitConverter.ToUInt32("h264"u8);
        _player!.EnableHardwareDecoding = uhd && (h264 || track.Codec == BitConverter.ToUInt32("hevc"u8));
        // 소프트웨어 디코더가 정지 중 반환된 출력 버퍼에 직접 쓰지 않도록 한다.
        if (!_player.EnableHardwareDecoding) media.AddOption(":no-avcodec-dr");
        _player.Media = media;
        PlayButton.IsEnabled = PauseButton.IsEnabled = StopButton.IsEnabled = true;
        Information.Text = $"재생 준비 · LibVLC {EngineVersion} · 재생 버튼을 누르세요.";
        Clock.Text = "00:00 / " + FormatTime(media.Duration);
        _live = live;
        if (live && !Play()) throw new IOException("Live Photo 영상을 시작할 수 없습니다.");
        _timer.Start();
    }

    internal void Reset()
    {
        _generation++;
        _draggingSeek = false;
        _live = false;
        _timer?.Stop();
        if (_player is not null)
        {
            _player.Stop();
            _player.Media = null;
        }
        PlayButton.IsEnabled = PauseButton.IsEnabled = StopButton.IsEnabled = Seek.IsEnabled = false;
        _updating = true;
        Seek.Value = 0;
        _updating = false;
        Information.Text = "동영상을 선택하세요.";
    }

    internal long StopForFullscreen()
    {
        if (_player is null || _player.State is not (VLCState.Playing or VLCState.Paused or VLCState.Buffering or VLCState.Opening)) return 0;
        var time = _player.Time;
        _player.Stop();
        return Math.Max(0, time);
    }
    internal bool Play()
    {
        if (_player is null || !PlayButton.IsEnabled) return false;
        if (_player.State == VLCState.Paused) _player.SetPause(false);
        else if (!_player.IsPlaying)
        {
            if (_player.State is VLCState.Ended or VLCState.Error) _player.Stop();
            if (!_player.Play()) return false;
        }
        _timer.Start();
        return true;
    }
    internal void Pause() => _player?.SetPause(true);
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (!Play()) Information.Text = "재생을 시작하지 못했습니다.";
    }
    private void Pause_Click(object sender, RoutedEventArgs e) => Pause();
    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_live) { Finished?.Invoke(null); return; }
        _player?.Stop();
        Clock.Text = "정지됨";
    }
    private void Volume_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_player is not null) _player.Volume = (int)e.NewValue;
    }
    private void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating && !_draggingSeek && _player?.IsSeekable == true) _player.Position = (float)e.NewValue;
    }
    private void UpdatePlayback()
    {
        if (_player is null || _disposed) return;
        _updating = true;
        Seek.IsEnabled = _player.IsSeekable;
        if (!_draggingSeek) Seek.Value = Math.Clamp(_player.Position, 0, 1);
        _updating = false;
        Clock.Text = FormatTime(_player.Time) + " / " + FormatTime(_player.Length);
        var state = _player.State;
        Information.Text = state switch
        {
            VLCState.Error => "재생 실패 · 이 파일의 코덱·손상 상태를 확인하세요.",
            VLCState.Playing => "재생 중 · HDR/Dolby Vision 색상은 기기·디스플레이에 따라 다릅니다.",
            VLCState.Paused => "일시정지", VLCState.Ended => "재생 완료", VLCState.Stopped => "정지됨",
            _ => Information.Text
        };
        if (state is VLCState.Ended or VLCState.Error)
        {
            _timer.Stop();
            Finished?.Invoke(state == VLCState.Error ? Information.Text : null);
        }
    }
    private static string FormatTime(long milliseconds) => TimeSpan.FromMilliseconds(Math.Max(0, milliseconds)).ToString(@"hh\:mm\:ss");
    public void Dispose()
    {
        if (_disposed) return;
        Reset();
        _disposed = true;
        Surface.MediaPlayer = null;
        _player?.Dispose();
        _engine?.Dispose();
    }
}
