// 읽기 전용 수집·필터·페이지와 비동기 미리보기의 화면 상태를 연결합니다.
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal sealed record PhotoItem(MediaEntry Record)
{
    public string FullPath => Path.Combine(Record.Root, Record.RelativePath);
    public string Marks => (Record.Favorite ? "♥ " : "") + (Record.Stars > 0 ? $"★{Record.Stars}" : "");
    public static string Source(string source) => source switch
    {
        "user" => "사용자 보정", "quicktime-original" => "영상 촬영일",
        "video-created" => "영상 생성일", "exif-original-wall-clock" => "촬영일", _ => "파일 수정 · 추정 UTC"
    };
    public string DateLabel => $"{Record.DateText[..19].Replace('T', ' ')} · {Source(Record.DateSource)}";
    public string StateLabel => Record.Error switch
    {
        "UNVERIFIED_FORMAT" => "재수집 필요",
        "RAW_UNREADABLE" => "RAW 오류",
        not null => "읽기 오류",
        _ when Catalog.IsRaw(Record.RelativePath) => "RAW · " + Path.GetExtension(Record.RelativePath)[1..].ToUpperInvariant(),
        _ when Record.IsLive => Catalog.IsVideo(Record.RelativePath) ? "LIVE 영상" : "LIVE 사진",
        _ => Catalog.IsVideo(Record.RelativePath) ? "동영상" : "정상"
    };
}

public partial class MainWindow : Window
{
    private const int PageSize = 200;
    private string _database;
    private string? _root;
    private int _offset, _listedOffset, _previewVersion, _queryVersion;
    private DateOnly? _listedFrom, _listedTo;
    private string _listedRegion = "";
    private CollectionFilter _listedCollection = new();
    private CancellationTokenSource? _classification;
    private CancellationTokenSource? _scan;
    private readonly DispatcherTimer _timer;
    private readonly SemaphoreSlim _previewGate = new(1);
    private bool _closed, _closeAfterScan;
    private bool _backingUp;
    private readonly DailyBackup _daily;
    private readonly DispatcherTimer _dailyTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly Dictionary<string, (DateOnly Day, string Message)> _dailyResults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Recovery _recovery;
    private string? _previous;
    private bool _unavailable;
    private bool _updatingTimeline;
    private string? _timelineKey = "all";
    private sealed record TimelineChoice(string Key, DateTime? From, DateTime? To);
    private Point? _dragStart;
    private bool _fitToWindow;
    private double _dragHorizontal, _dragVertical;
    internal Task PreviewTask { get; private set; } = Task.CompletedTask;
    internal Task QueryTask => _queryTask;
    private Task _queryTask = Task.CompletedTask;

    public MainWindow(string database, bool onlineMaps = false, string? backupSettings = null, bool checkStartup = false)
    {
        InitializeComponent();
        Workspace.SizeChanged += (_, e) => ArrangeLocation(e.NewSize);
        Viewer.SizeChanged += (_, _) => { if (_fitToWindow) FitPreview(); };
        VideoPanel.LiveFinished += ReturnToStill;
        Sidebar.SizeChanged += (_, e) =>
        {
            Timeline.Height = Math.Clamp(e.NewSize.Height - 350, 32, 145);
            if (e.NewSize.Height < 385 && CollectionsPanel.IsExpanded) TimelinePanel.IsExpanded = false;
        };
        TimelinePanel.Expanded += (_, _) => { if (Sidebar.ActualHeight < 385) CollectionsPanel.IsExpanded = false; };
        CollectionsPanel.Expanded += (_, _) => { if (Sidebar.ActualHeight < 385) TimelinePanel.IsExpanded = false; };
        _database = Path.GetFullPath(database);
        var directory = Path.GetDirectoryName(_database)!;
        MapPanel.Configure(onlineMaps, Path.Combine(directory, "map-tiles-v1"),
            settings: checkStartup ? Path.Combine(directory, "online-map.txt") : null);
        _daily = new DailyBackup(backupSettings ?? Path.Combine(Path.GetDirectoryName(_database)!, "backup-settings.json"));
        _recovery = new Recovery(Path.GetDirectoryName(_database)!);
        Loaded += async (_, _) => { if (checkStartup) await OpenStartupAsync(); _dailyTimer.Start(); await RunDailyBackupAsync(); };
        _dailyTimer.Tick += async (_, _) => await RunDailyBackupAsync();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _timer.Tick += async (_, _) => { if (_queryTask.IsCompleted) await RefreshRowsAsync(); };
        Closing += OnClosing;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) _classification?.Cancel(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F11) { e.Handled = true; CreateSlideshow(false)?.ShowDialog(); } };
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "기존 사진 폴더 선택", Multiselect = false, AddToRecent = false };
        if (picker.ShowDialog(this) == true) await ScanFolderAsync(picker.FolderName);
    }

    private async void ChooseDatabase_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog { Title = "사진함 DB 위치", FileName = "catalog.sqlite", Filter = "사진함 DB|*.sqlite", AddToRecent = false, OverwritePrompt = false };
        if (picker.ShowDialog(this) == true)
        {
            _database = Path.GetFullPath(picker.FileName);
            _unavailable = false;
            ClearCatalog();
            ChooseFolder.IsEnabled = BackupDatabase.IsEnabled = true;
            Status.Text = "이번 실행의 DB 위치를 선택했습니다. 폴더를 선택하세요.";
            await RunDailyBackupAsync();
        }
    }

    private async void DailyFolder_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "일일 DB 백업 폴더 · 사진 원본은 포함하지 않음", AddToRecent = false };
        if (picker.ShowDialog(this) == true) await SetDailyFolderAsync(picker.FolderName);
    }
    private async void DisableDaily_Click(object sender, RoutedEventArgs e) => await SetDailyFolderAsync(null);

    internal async Task SetDailyFolderAsync(string? folder)
    {
        if (_backingUp || _scan is not null) return;
        try { _daily.SetFolder(folder); _dailyResults.Clear(); await RunDailyBackupAsync(); }
        catch (Exception exception) { DailyStatus.Text = "자동 백업 설정 실패 · " + exception.Message; }
        DailyStatus.ToolTip = DailyStatus.Text;
    }

    internal async Task RunDailyBackupAsync(DateOnly? date = null)
    {
        if (_closed || _unavailable || _backingUp || _scan is not null) return;
        try
        {
            if (_daily.Folder() is null) { DailyStatus.Text = "자동 백업 꺼짐 · 폴더를 지정하세요."; DailyStatus.ToolTip = DailyStatus.Text; return; }
        }
        catch (Exception exception) { DailyStatus.Text = "자동 백업 설정 실패 · " + exception.Message; DailyStatus.ToolTip = DailyStatus.Text; return; }
        var database = _database;
        var day = date ?? DateOnly.FromDateTime(DateTime.Now);
        if (_dailyResults.TryGetValue(database, out var saved) && saved.Day == day)
        { DailyStatus.Text = saved.Message; DailyStatus.ToolTip = saved.Message; return; }
        if (!File.Exists(database)) { DailyStatus.Text = "자동 백업 대기 · 수집한 DB가 없습니다."; return; }
        _backingUp = true;
        ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = false;
        DailyStatus.Text = "자동 백업 확인 중…";
        try { DailyStatus.Text = await Task.Run(() => _daily.Run(database, day)); }
        catch (Exception exception) { DailyStatus.Text = "자동 백업 실패 · " + exception.Message; }
        finally
        {
            _dailyResults[database] = (day, DailyStatus.Text);
            _backingUp = false;
            ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = true;
            DailyStatus.ToolTip = DailyStatus.Text;
        }
    }

    private async void Optimize_Click(object sender, RoutedEventArgs e)
    {
        if (_backingUp || _scan is not null || _unavailable || !File.Exists(_database))
        { Status.Text = "사용 가능한 사진함과 진행 중인 DB 작업을 확인하세요."; return; }
        var picker = new SaveFileDialog
        {
            Title = "Live Photo 기능 업데이트 전 백업 · 이미 적용된 경우 생략",
            FileName = $"photo-before-index-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite",
            Filter = "사진함 DB|*.sqlite", AddToRecent = false, OverwritePrompt = true
        };
        if (picker.ShowDialog(this) != true || _backingUp) return;
        var destination = picker.FileName;
        RecoveryBusy(true);
        Status.Text = "DB 백업 확인 및 검색 최적화 중…";
        try
        {
            Status.Text = await Task.Run(() => Catalog.Optimize(_database, destination))
                ? "DB 업데이트 완료 · Live Photo 사진과 영상이 있는 폴더를 각각 다시 수집하세요. 백업 " + destination : "이미 최적화된 DB입니다. 새 백업을 만들지 않았습니다.";
        }
        catch (Exception ex) { Status.Text = "검색 최적화 실패 · " + ex.Message; }
        finally { RecoveryBusy(false); }
    }

    private async void BackupDatabase_Click(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog { Title = "사진함 DB 백업 · 새 파일만 가능", FileName = $"photo-backup-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite",
            Filter = "사진함 DB|*.sqlite", AddToRecent = false, OverwritePrompt = true };
        if (picker.ShowDialog(this) == true) await BackupDatabaseAsync(picker.FileName);
    }

    internal async Task BackupDatabaseAsync(string destination)
    {
        if (_backingUp || _scan is not null || !File.Exists(_database))
        { Status.Text = "수집을 마친 사진함 DB가 있어야 백업할 수 있습니다."; return; }
        var database = _database;
        _backingUp = true;
        ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = false;
        Status.Text = "DB 백업과 무결성 검사 중 · 원본 사진은 변경하지 않습니다.";
        try
        {
            await Task.Run(() => Catalog.Backup(database, destination));
            Status.Text = "DB 백업 검증 완료 · " + destination;
        }
        catch (Exception exception) { Status.Text = "DB 백업 실패 · " + exception.Message; }
        finally
        {
            _backingUp = false;
            ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = true;
        }
    }

    internal async Task ScanFolderAsync(string root)
    {
        if (_scan is not null || _backingUp || _unavailable) return;
        RecoveredRoots.Visibility = Visibility.Collapsed;
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _queryVersion++;
        _offset = _listedOffset = 0;
        _listedFrom = _listedTo = null;
        Region.Text = _listedRegion = "";
        PreviousPage.IsEnabled = NextPage.IsEnabled = false;
        PhotoList.ItemsSource = null;
        ResetTimeline();
        FolderLabel.Text = _root;
        FromDate.SelectedDate = ToDate.SelectedDate = null;
        ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = false;
        CancelScan.IsEnabled = true;
        _scan = new CancellationTokenSource();
        var cancellation = _scan.Token;
        _timer.Start();
        Status.Text = "수집 중 · 원본 파일을 수정하지 않습니다.";
        try
        {
            var result = await Task.Run(() => Catalog.Scan(_root, _database, cancellation));
            Status.Text = $"수집 완료 · 저장 {result.Written} · 재사용 {result.Skipped} · 오류/미검증 {result.Errors}";
            if (!result.SupportsLivePhoto) Status.Text += " · Live Photo를 사용하려면 ‘검색 최적화’ 후 다시 수집하세요.";
        }
        catch (OperationCanceledException) { Status.Text = "수집 취소 · 다시 수집하면 저장한 항목을 재사용합니다."; }
        catch (Exception exception) { Status.Text = "수집 실패 · " + exception.Message; }
        finally
        {
            _timer.Stop();
            _scan.Dispose();
            _scan = null;
            ChooseFolder.IsEnabled = ChooseDatabase.IsEnabled = Rescan.IsEnabled = BackupDatabase.IsEnabled = DailyFolder.IsEnabled = DisableDaily.IsEnabled = true;
            CancelScan.IsEnabled = false;
            await RefreshRowsAsync(refreshTimeline: true);
            if (_closeAfterScan) Close();
            else await RunDailyBackupAsync();
        }
    }

    internal Task RefreshRowsAsync(bool refreshTimeline = false, int move = 0, bool keepFilters = false)
    {
        _queryTask = RefreshAfterAsync(_queryTask, ++_queryVersion, refreshTimeline, move, keepFilters || move != 0);
        return _queryTask;
    }

    private async Task RefreshAfterAsync(Task prior, int version, bool refreshTimeline, int move, bool keepFilters)
    {
        await prior;
        if (_closed || _root is null || !File.Exists(_database)) return;
        var root = _root;
        var database = _database;
        var offset = _offset;
        var from = FromDate.SelectedDate is { } first ? DateOnly.FromDateTime(first) : (DateOnly?)null;
        var to = ToDate.SelectedDate is { } last ? DateOnly.FromDateTime(last) : (DateOnly?)null;
        MediaEntry? anchor = null;
        var region = keepFilters ? _listedRegion : Region.Text.Trim();
        var collection = keepFilters ? _listedCollection : new CollectionFilter(AllFolders.IsChecked == true,
            AlbumFilter.Text.Trim(), TagFilter.Text.Trim(), MinimumStars.SelectedIndex, FavoritesOnly.IsChecked == true);
        if (keepFilters) { from = _listedFrom; to = _listedTo; }
        refreshTimeline |= collection.AllFolders != _listedCollection.AllFolders;
        if (move != 0)
        {
            if (PhotoList.ItemsSource is not IList<PhotoItem> { Count: > 0 } page) return;
            anchor = move < 0 ? page[0].Record : page[^1].Record;
            offset = _listedOffset + PageSize * move;
        }
        try
        {
            var result = await Task.Run(() => (
                Rows: Catalog.Page(database, root, from, to, move < 0 ? PageSize : PageSize + 1,
                    anchor, previous: move < 0, offset: anchor is null ? offset : 0, region: region, filter: collection),
                Months: refreshTimeline ? Catalog.Months(database, root, collection.AllFolders) : null));
            if (_closed || root != _root || database != _database) return;
            // 타임라인은 기간/페이지와 무관하므로 오래된 목록 요청에서도 같은 루트의 집계는 반영합니다.
            if (result.Months is not null && (version == _queryVersion || collection.AllFolders == _listedCollection.AllFolders))
                RenderTimeline(result.Months, collection.AllFolders);
            if (version != _queryVersion) return;
            _listedFrom = from; _listedTo = to; _offset = _listedOffset = offset;
            _listedRegion = region;
            _listedCollection = collection;
            var rows = result.Rows;
            var selected = (PhotoList.SelectedItem as PhotoItem)?.FullPath;
            var items = rows.Take(PageSize).Select(row => new PhotoItem(row)).ToList();
            if (PhotoList.ItemsSource is not IReadOnlyList<PhotoItem> previous || !previous.SequenceEqual(items))
            {
                PhotoList.ItemsSource = items;
                if (selected is not null) PhotoList.SelectedItem = items.FirstOrDefault(item => item.FullPath == selected);
            }
            NextPage.IsEnabled = move < 0 || rows.Count > PageSize;
            PreviousPage.IsEnabled = offset > 0;
            PageLabel.Text = $"{offset / PageSize + 1}쪽 · {items.Count}건";
            if (region.Length > 0) PageLabel.Text += " · " + region;
        }
        catch (Exception exception)
        {
            if (_closed || version != _queryVersion || root != _root || database != _database) return;
            _offset = _listedOffset;
            Status.Text = "목록 조회 실패 · " + exception.Message;
        }
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e) { if (_root is not null) await ScanFolderAsync(_root); }
    private void CancelScan_Click(object sender, RoutedEventArgs e) => _scan?.Cancel();
    private void AllRegions_Click(object sender, RoutedEventArgs e) { Region.Clear(); Apply_Click(sender, e); }

    private async void Classify_Click(object sender, RoutedEventArgs e) => await ClassifyAsync();
    private void CancelRegion_Click(object sender, RoutedEventArgs e) => _classification?.Cancel();

    internal async Task ClassifyAsync()
    {
        if (_root is null || _scan is not null || _backingUp || _unavailable)
        { Status.Text = "사진 폴더 수집을 마친 뒤 지역을 분석하세요."; return; }
        using var cancellation = new CancellationTokenSource();
        _classification = cancellation;
        _backingUp = true;
        CancelRegion.Visibility = Visibility.Visible;
        foreach (UIElement child in LayoutRoot.Children)
            if (child != StatusBar) child.IsEnabled = false;
        CancelRegion.Focus();
        try
        {
            await QueryTask;
            Status.Text = "국가데이터처 SGIS 2025-06-30 · 이 PC에서 지역 후보 분석 중… Esc로 취소";
            var count = await Task.Run(() => Catalog.Classify(_database, _root, cancellation.Token));
            Status.Text = $"지역 후보 {count:N0}건 · 국가데이터처 SGIS 2025-06-30 · 시도 또는 시군구 이름으로 검색하세요.";
            _offset = 0;
            await RefreshRowsAsync();
            if (PhotoList.SelectedItem is PhotoItem item) await (PreviewTask = ShowPreviewAsync(item));
        }
        catch (OperationCanceledException) { Status.Text = "지역 분석이 취소되었거나 시간이 초과됐습니다."; }
        catch (Exception ex) { Status.Text = "지역 분석 실패 · " + ex.Message; }
        finally
        {
            CancelRegion.Visibility = Visibility.Collapsed;
            foreach (UIElement child in LayoutRoot.Children)
                if (child != StatusBar) child.ClearValue(IsEnabledProperty);
            _classification = null;
            _backingUp = false;
        }
    }

    private async void Correct_Click(object sender, RoutedEventArgs e) => await CorrectAsync(sender == ResetDate);

    internal async Task CorrectAsync(bool reset)
    {
        if (_scan is not null || _backingUp || PhotoList.SelectedItem is not PhotoItem item) return;
        if (!reset && Correction.SelectedDate is null) { Status.Text = "보정할 날짜를 선택하세요."; return; }
        DateOnly? date = reset ? null : DateOnly.FromDateTime(Correction.SelectedDate!.Value);
        RecoveryBusy(true);
        try
        {
            await QueryTask;
            if (!ReferenceEquals(PhotoList.SelectedItem, item)) return;
            await Task.Run(() => Catalog.CorrectDate(_database, item.Record, date));
            _offset = 0;
            Status.Text = "DB 날짜 변경 완료 · 원본 불변 · 검색 범위를 벗어나면 목록에서 사라질 수 있습니다.";
            await RefreshRowsAsync(refreshTimeline: true);
        }
        catch (Exception ex) { Status.Text = "날짜 보정 실패 · " + ex.Message; }
        finally { RecoveryBusy(false); }
    }
    private async void Apply_Click(object sender, RoutedEventArgs e) { _timelineKey = null; UpdateTimelineSelection(); _offset = 0; await RefreshRowsAsync(); }
    private async void Clear_Click(object sender, RoutedEventArgs e) { FromDate.SelectedDate = ToDate.SelectedDate = null; _timelineKey = "all"; UpdateTimelineSelection(); _offset = 0; await RefreshRowsAsync(); }
    private async void Previous_Click(object sender, RoutedEventArgs e) => await RefreshRowsAsync(move: -1);
    private async void Next_Click(object sender, RoutedEventArgs e) => await RefreshRowsAsync(move: 1);

    private void ResetTimeline()
    {
        ResetCollections();
        _listedCollection = new();
        _updatingTimeline = true;
        Timeline.Items.Clear();
        _timelineKey = "all";
        TimelineSummary.Text = "폴더 전체 집계 · 수집 완료/취소 후 갱신됩니다.";
        _updatingTimeline = false;
    }

    private void RenderTimeline(IReadOnlyList<MonthSummary> months, bool allFolders)
    {
        _updatingTimeline = true;
        try
        {
            Timeline.Items.Clear();
            var count = months.Sum(month => month.Count);
            TimelineSummary.Text = $"{(allFolders ? "모든 폴더" : "폴더 전체")} {count:N0}개 · 추정 UTC {months.Sum(month => month.EstimatedCount):N0} · 오류/미검증 {months.Sum(month => month.ErrorCount):N0}";
            Timeline.Items.Add(new TreeViewItem { Header = $"전체 날짜 · {count:N0}개", Tag = new TimelineChoice("all", null, null) });
            // ponytail: 월 그룹을 모두 생성합니다. 비정상적으로 긴 연대의 대량 집계는 계층 가상화로 보완합니다.
            foreach (var year in months.GroupBy(month => month.Month[..4]))
            {
                var number = int.Parse(year.Key, CultureInfo.InvariantCulture);
                var yearItem = new TreeViewItem
                {
                    Header = $"{year.Key}년 · {year.Sum(month => month.Count):N0}개",
                    Tag = new TimelineChoice(year.Key, new DateTime(number, 1, 1), new DateTime(number, 12, 31)),
                    ToolTip = $"추정 UTC {year.Sum(month => month.EstimatedCount):N0} · 오류/미검증 {year.Sum(month => month.ErrorCount):N0}",
                    IsExpanded = _timelineKey?.StartsWith(year.Key, StringComparison.Ordinal) == true || year.Key == months[0].Month[..4]
                };
                foreach (var month in year)
                {
                    var start = DateTime.ParseExact(month.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    yearItem.Items.Add(new TreeViewItem
                    {
                        Header = $"{start.Month:00}월 · {month.Count:N0}개 · 추정 {month.EstimatedCount:N0}",
                        Tag = new TimelineChoice(month.Month, start, new DateTime(start.Year, start.Month, DateTime.DaysInMonth(start.Year, start.Month))),
                        ToolTip = $"오류/미검증 {month.ErrorCount:N0}개 포함 · 촬영일 또는 추정 UTC의 달력 날짜"
                    });
                }
                Timeline.Items.Add(yearItem);
            }
        }
        finally { _updatingTimeline = false; }
        UpdateTimelineSelection();
    }

    private void UpdateTimelineSelection()
    {
        _updatingTimeline = true;
        try
        {
            foreach (var parent in Timeline.Items.Cast<TreeViewItem>())
                foreach (var item in new[] { parent }.Concat(parent.Items.Cast<TreeViewItem>()))
                    item.IsSelected = item.Tag is TimelineChoice choice && choice.Key == _timelineKey;
        }
        finally { _updatingTimeline = false; }
    }

    private async void Timeline_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_updatingTimeline || e.NewValue is not TreeViewItem { Tag: TimelineChoice choice } || choice.Key == _timelineKey) return;
        _timelineKey = choice.Key;
        FromDate.SelectedDate = choice.From;
        ToDate.SelectedDate = choice.To;
        _offset = 0;
        await RefreshRowsAsync();
    }

    private async void PhotoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        PreviewTask = ShowPreviewAsync(PhotoList.SelectedItem as PhotoItem);
        await PreviewTask;
    }

    private async Task ShowPreviewAsync(PhotoItem? item)
    {
        var version = ++_previewVersion;
        MapPanel.SetPhoto(null);
        EditOrganization.IsEnabled = item is not null;
        SaveDate.IsEnabled = ResetDate.IsEnabled = false;
        Correction.SelectedDate = null;
        TagsPanel.IsExpanded = false;
        RawTags.Clear();
        InfoScroll.ScrollToHome();
        Metadata.Text = "";
        _stillHint = null;
        LiveButton.Visibility = Visibility.Collapsed;
        VideoPanel.Reset();
        VideoPanel.Visibility = Visibility.Collapsed;
        Viewer.Visibility = Visibility.Visible;
        ImageTools.IsEnabled = true;
        RotationTools.IsEnabled = false;
        PreviewRotation.Angle = 0;
        Preview.Source = null;
        Preview.Width = Preview.Height = 0;
        if (item is null) { PreviewHint.Text = "사진을 선택하세요."; return; }
        PreviewHint.Text = "사진 정보 조회 중…";
        var database = _database;
        MediaRow row;
        try { row = await Task.Run(() => Catalog.Detail(database, item.Record)); }
        catch (Exception ex)
        {
            if (version == _previewVersion && !_closed) PreviewHint.Text = "사진 정보 조회 실패 · " + ex.Message;
            return;
        }
        if (version != _previewVersion || _closed) return;
        MapPanel.SetPhoto(row);
        var gps = GpsMetadata.Read(row.ExifJson);
        var location = gps.Error == "VIDEO_UNREAD" ? "GPS · 영상 정보 미추출 · 다시 수집 또는 도구 확인"
            : row.Error is not null ? "GPS · 미검증/읽기 오류로 위치 미확정"
            : gps.Coordinates is { } point ? FormattableString.Invariant($"원본 GPS · 위도 {point.Latitude:F6} · 경도 {point.Longitude:F6}")
            : gps.Error == "GPS_INCOMPLETE" ? "GPS · 일부 태그 누락으로 위치 미확정"
            : gps.Error is not null ? "GPS · 형식/값 오류로 위치 미확정"
            : "GPS · 정보 없음(위치 추정하지 않음)";
        using var doc = JsonDocument.Parse(gps.Error == "GPS_INVALID_JSON" ? "{}" : row.ExifJson);
        var tags = doc.RootElement;
        string Tag(string key) => tags.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim('\0', ' ') : "";
        if (Tag("MediaKind") == "raw" && Tag("MetadataStatus") == "read-failed")
            location = "RAW 촬영 정보 일부를 읽지 못했습니다. 다시 수집하면 재시도합니다.";
        var device = $"{Tag("Make")} {Tag("Model")}".Trim();
        var size = row.Width is null ? "해상도 미상" : $"{row.Width} × {row.Height} px";
        var zone = (row.OriginalSource ?? row.DateSource) == "file-modified-utc-estimated" ? "" : " · " + (row.Offset ?? "시간대 미상");
        var original = row.OriginalDate is { Length: >= 19 } raw
            ? $" · {PhotoItem.Source(row.OriginalSource!)} {raw[..19].Replace('T', ' ')}" : "";
        if (gps.Coordinates is not null)
        {
            var accuracy = GpsMetadata.Accuracy(tags);
            location += $" · {(GpsMetadata.IsWgs84(tags) ? "WGS84" : "측지기준 미확인")} · " +
                (accuracy is null ? "오차 미상" : $"EXIF 오차 {accuracy:0.##}m");
            location += "\nSGIS 2025-06-30 · " + (row.Region ?? "지역 분석 전");
        }
        var exposure = Catalog.IsRaw(row.RelativePath)
            ? string.Join(" · ", new[] { Tag("LensModel"), Tag("FocalLength"), Tag("FNumber"), Tag("ExposureTime"),
                Tag("ISO") is { Length: > 0 } iso ? "ISO " + iso : "" }.Where(value =>
                    value is not ("" or "----" or "0 mm" or "f/0.0" or "ISO 0"))) : "";
        Metadata.Text = $"{item.DateLabel}{original}{zone}\n{(device == "" ? "기기 미상" : device)} · {size} · {item.FullPath}\n"
            + (exposure.Length > 0 ? exposure + "\n" : "") + location;
        RawTags.Text = row.ExifJson.Length > 20000 ? row.ExifJson[..20000] + "… (일부 표시)" : row.ExifJson;
        Correction.SelectedDate = DateTime.ParseExact(row.DateText[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture);
        SaveDate.IsEnabled = row.Error is null;
        ResetDate.IsEnabled = row.DateSource == "user";
        if (row.Error is not null)
        {
            PreviewHint.Text = row.Error switch
            {
                "UNVERIFIED_FORMAT" => "이전 수집 기록입니다. ‘다시 수집’을 눌러 RAW 정보를 갱신하세요.",
                "RAW_UNREADABLE" => "RAW를 읽을 수 없습니다. 손상되었거나 지원되지 않는 기종·압축 방식일 수 있습니다.",
                _ => $"{item.StateLabel} · {row.Error} · 원본을 수정하지 않았습니다."
            };
            return;
        }
        if (Catalog.IsVideo(row.RelativePath))
        {
            Viewer.Visibility = Visibility.Collapsed;
            VideoPanel.Visibility = Visibility.Visible;
            ImageTools.IsEnabled = false;
            PreviewHint.Text = "동영상 · " + item.DateLabel + " · 원본 변환 없음";
            try { await VideoPanel.LoadAsync(row.Root, row.RelativePath); }
            catch (Exception exception) { if (version == _previewVersion && !_closed) PreviewHint.Text = "동영상 열기 실패 · " + exception.Message; }
            return;
        }
        PreviewHint.Text = "미리보기 생성 중…";
        await _previewGate.WaitAsync();
        try
        {
            if (version != _previewVersion || _closed) return;
            var bitmap = await Task.Run(() => PreviewLoader.Load(row.Root, row.RelativePath));
            if (version != _previewVersion || _closed) return;
            Preview.Source = bitmap;
            Preview.Width = bitmap.PixelWidth;
            Preview.Height = bitmap.PixelHeight;
            RotationTools.IsEnabled = true;
            if (item.Record.IsLive)
            {
                LiveButton.Content = "▶ LIVE 재생";
                LiveButton.Visibility = Visibility.Visible;
            }
            PreviewHint.Text = (Catalog.IsRaw(row.RelativePath) ? item.StateLabel + " · " : "")
                + $"{bitmap.PixelWidth} × {bitmap.PixelHeight} 미리보기 · 긴 변 최대 2400px · 드래그 이동 · Ctrl+휠 확대";
            FitPreview();
        }
        catch (Exception exception) { if (version == _previewVersion && !_closed) PreviewHint.Text = "미리보기 실패 · " + exception.Message; }
        finally { _previewGate.Release(); }
    }

    private string? _stillHint;

    private async void Live_Click(object sender, RoutedEventArgs e)
    {
        if (_stillHint is not null) { ReturnToStill(null); return; }
        if (PhotoList.SelectedItem is not PhotoItem { Record.IsLive: true } item || Preview.Source is null) return;
        if (_scan is not null) { Status.Text = "수집이 끝난 뒤 재생하세요."; return; }
        var version = ++_previewVersion;
        var database = _database;
        _stillHint = PreviewHint.Text;
        LiveButton.Content = "사진으로";
        ImageTools.IsEnabled = false;
        PreviewHint.Text = "연결된 영상 확인 중…";
        try
        {
            var movie = await Task.Run(() => Catalog.LiveMovie(database, item.Record));
            if (_closed || version != _previewVersion) return;
            Viewer.Visibility = Visibility.Collapsed;
            VideoPanel.Visibility = Visibility.Visible;
            PreviewHint.Text = $"LIVE · {Path.Combine(movie.Root, movie.RelativePath)}";
            await VideoPanel.LoadAsync(movie.Root, movie.RelativePath, live: true);
        }
        catch (Exception ex)
        {
            if (!_closed && version == _previewVersion) ReturnToStill("LIVE 재생 실패 · " + ex.Message);
        }
    }

    private void ReturnToStill(string? error)
    {
        if (_stillHint is null) return;
        _previewVersion++;
        PreviewHint.Text = error ?? _stillHint;
        _stillHint = null;
        LiveButton.Content = "▶ LIVE 재생";
        VideoPanel.Reset();
        VideoPanel.Visibility = Visibility.Collapsed;
        Viewer.Visibility = Visibility.Visible;
        ImageTools.IsEnabled = true;
    }

    private void ArrangeLocation(Size size)
    {
        // 사진 너비가 620 이상 남을 때만 지도와 정보를 오른쪽에 세로로 배치합니다.
        var side = size.Width >= 960;
        MapColumn.Width = new GridLength(side ? 0.5 : 0.8, GridUnitType.Star);
        DetailsRow.Height = side ? new GridLength(0.8, GridUnitType.Star)
            : new GridLength(Math.Clamp(size.Height * 0.34, 158, 260));
        Grid.SetColumnSpan(MediaArea, side ? 1 : 2);
        Grid.SetRowSpan(MediaArea, side ? 2 : 1);
        Grid.SetRow(MapPanel, side ? 1 : 2);
        Grid.SetColumn(Details, side ? 1 : 0);
        Details.Margin = side ? new Thickness(0, 12, 0, 0) : new Thickness(0, 0, 12, 0);
        MediaArea.Margin = side ? new Thickness(0, 0, 12, 0) : new Thickness(0);
    }

    private void Rotate_Click(object sender, RoutedEventArgs e)
    {
        if (!RotationTools.IsEnabled || Preview.Source is null) return;
        PreviewRotation.Angle = (PreviewRotation.Angle + (sender == RotateLeft ? 270 : 90)) % 360;
        FitPreview();
    }

    internal void FitPreview()
    {
        if (Preview.Source is not BitmapSource bitmap) return;
        var bounds = PreviewRotation.TransformBounds(new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
        var fit = 100 * Math.Min(Math.Max(1, Viewer.ActualWidth - 4) / bounds.Width,
            Math.Max(1, Viewer.ActualHeight - 4) / bounds.Height);
        Zoom.Minimum = Math.Min(10, fit);
        Zoom.Value = Math.Min(fit, Zoom.Maximum);
        _fitToWindow = true;
        Viewer.ScrollToHome();
    }
    private void Fit_Click(object sender, RoutedEventArgs e) => FitPreview();
    private void Zoom_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _fitToWindow = false;
        if (PreviewScale is not null) PreviewScale.ScaleX = PreviewScale.ScaleY = e.NewValue / 100;
    }
    private void Viewer_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        Zoom.Value += e.Delta > 0 ? 25 : -25;
        e.Handled = true;
    }
    private void Preview_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { e.Handled = true; CreateSlideshow(false)?.ShowDialog(); return; }
        _dragStart = e.GetPosition(Viewer); _dragHorizontal = Viewer.HorizontalOffset; _dragVertical = Viewer.VerticalOffset;
        Preview.CaptureMouse(); Preview.Cursor = Cursors.Hand; e.Handled = true;
    }
    private void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(Viewer);
        Viewer.ScrollToHorizontalOffset(_dragHorizontal - point.X + start.X);
        Viewer.ScrollToVerticalOffset(_dragVertical - point.Y + start.Y);
    }
    private void Preview_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null; Preview.ReleaseMouseCapture(); Preview.Cursor = Cursors.Arrow;
    }
    private void FullScreen_Click(object sender, RoutedEventArgs e) => CreateSlideshow(false)?.ShowDialog();
    private void Slideshow_Click(object sender, RoutedEventArgs e) => CreateSlideshow(true)?.ShowDialog();

    internal SlideshowWindow? CreateSlideshow(bool autoPlay)
    {
        ReturnToStill(null);
        if (_backingUp || _scan is not null || !_queryTask.IsCompleted || _root is null || !File.Exists(_database))
        { Status.Text = "사진 폴더 수집을 완료한 뒤 실행하세요."; return null; }
        if (!SlideshowWindow.TrySeconds(SlideInterval.Text, out var seconds))
        { Status.Text = "슬라이드쇼 간격은 1~300초의 정수로 입력하세요."; SlideInterval.Focus(); return null; }
        if (!autoPlay && PhotoList.SelectedItem is not PhotoItem { Record.Error: null })
        { Status.Text = "정상 사진을 선택한 뒤 전체 화면을 여세요."; return null; }
        if (!autoPlay && PhotoList.SelectedItem is PhotoItem selected && Catalog.IsVideo(selected.Record.RelativePath))
        { Status.Text = "사진 전체 화면에서는 동영상을 재생하지 않습니다."; return null; }
        // 화면 정렬 순번 대신 마지막으로 조회한 페이지의 DB 순번과 파일 경로를 사용한다.
        var position = 0;
        MediaEntry? firstPhoto = null;
        MediaEntry[] initialPage = [];
        if (PhotoList.SelectedItem is PhotoItem item)
        {
            if (PhotoList.ItemsSource is not IList<PhotoItem> page || page.IndexOf(item) < 0)
            { Status.Text = "목록을 새로 조회한 뒤 사진을 다시 선택하세요."; return null; }
            initialPage = page.Select(photo => photo.Record).ToArray();
            position = _listedOffset + page.IndexOf(item);
            if (item.Record.Error is null && !Catalog.IsVideo(item.Record.RelativePath))
                firstPhoto = item.Record;
        }
        var show = new SlideshowWindow(_database, _root, _listedFrom, _listedTo,
            position, seconds, autoPlay, firstPhoto, initialPage, _listedRegion, _listedCollection) { Owner = this };
        show.Closed += (_, _) => SlideInterval.Text = show.IntervalSeconds.ToString(CultureInfo.InvariantCulture);
        return show;
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _classification?.Cancel();
        if (_backingUp) { e.Cancel = true; Status.Text = "DB 작업이 끝난 뒤 종료하세요."; return; }
        if (_scan is not null) { e.Cancel = true; _closeAfterScan = true; _scan.Cancel(); Status.Text = "저장된 항목을 보존하고 종료하는 중…"; }
        else { _closed = true; _previewVersion++; _timer.Stop(); _dailyTimer.Stop(); MapPanel.Dispose(); VideoPanel.Dispose(); }
    }
}
