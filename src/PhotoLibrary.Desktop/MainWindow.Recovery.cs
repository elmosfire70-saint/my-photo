// DB 복원 승인과 장애 안내, 재수집 없는 복원 폴더 탐색을 담당합니다.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

public partial class MainWindow
{
    private void ClearCatalog()
    {
        _queryVersion++;
        _root = null;
        _offset = _listedOffset = 0;
        _listedFrom = _listedTo = null;
        Region.Text = _listedRegion = "";
        RecoveredRoots.ItemsSource = null;
        RecoveredRoots.Visibility = Visibility.Collapsed;
        PhotoList.ItemsSource = null;
        PreviousPage.IsEnabled = NextPage.IsEnabled = Rescan.IsEnabled = false;
        PageLabel.Text = "";
        FromDate.SelectedDate = ToDate.SelectedDate = null;
        FolderLabel.Text = "사진 폴더를 선택하세요.";
        ResetTimeline();
    }

    private void ShowCatalog(Catalog.Summary summary)
    {
        ClearCatalog();
        _unavailable = false;
        DailyStatus.Text = "자동 백업 확인 대기";
        if (summary.Roots.Count == 0) return;
        RecoveredRoots.ItemsSource = summary.Roots;
        RecoveredRoots.Visibility = Visibility.Visible;
        RecoveredRoots.SelectedIndex = 0;
    }

    private async void RecoveredRoot_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RecoveredRoots.SelectedItem is not string root) return;
        _root = root;
        Region.Text = _listedRegion = "";
        _offset = _listedOffset = 0;
        PhotoList.ItemsSource = null;
        FromDate.SelectedDate = ToDate.SelectedDate = null;
        ResetTimeline();
        Rescan.IsEnabled = true;
        await RefreshRowsAsync(refreshTimeline: true);
    }

    private void RecoveryBusy(bool busy)
    {
        _backingUp = busy;
        ((FrameworkElement)Content).IsEnabled = !busy;
        UndoRestore.IsEnabled = _previous is not null;
        ChooseFolder.IsEnabled = !_unavailable;
        BackupDatabase.IsEnabled = !_unavailable;
    }

    internal async Task OpenStartupAsync()
    {
        RecoveryBusy(true);
        Status.Text = "사진함 DB 확인 중…";
        try
        {
            var saved = _recovery.Read();
            if (saved is not null)
            {
                _database = saved.Active;
                _previous = saved.Previous;
            }
            else if (!File.Exists(_database))
            {
                Status.Text = "폴더를 선택하거나 DB 복원으로 백업을 여세요.";
                return;
            }
            var summary = await Task.Run(() =>
            {
                Catalog.Verify(_database);
                return Catalog.Inspect(_database);
            });
            Status.Text = $"DB 확인 완료 · {summary.Count:N0}건 · {_database}";
            ShowCatalog(summary);
            await QueryTask;
        }
        catch (Exception ex)
        {
            _unavailable = true;
            ClearCatalog();
            DailyStatus.Text = "자동 백업 보류";
            Status.Text = $"DB 연결 또는 검증 실패 · {_database} · {ex.Message}\n저장 장치를 확인하거나 DB 복원, 이전 DB 또는 DB 위치를 선택하세요.";
        }
        finally { RecoveryBusy(false); }
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "신뢰할 수 있는 사진함 백업 선택", Filter = "사진함 DB|*.sqlite;*.db;*.sqlite3|모든 파일|*.*", AddToRecent = false };
        if (picker.ShowDialog(this) == true) await RestoreAsync(picker.FileName, false, Confirm);
    }

    private async void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_previous is not null) await RestoreAsync(_previous, true, Confirm);
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "검증된 사진함으로 전환",
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    internal async Task RestoreAsync(string source, bool rollback, Func<string, bool> confirm)
    {
        if (_closed || _backingUp || _scan is not null)
        { Status.Text = "진행 중인 작업이 끝난 뒤 복원하세요."; return; }
        RecoveryBusy(true);
        var switched = false;
        try
        {
            await QueryTask;
            Status.Text = "복원할 사진함 검증 중…";
            var result = await Task.Run(() => _recovery.Switch(source, _database, rollback,
                message => Dispatcher.Invoke(() => confirm(message))));
            switched = true;
            _database = result.State.Active;
            _previous = result.State.Previous;
            Status.Text = $"{(rollback ? "이전 DB 전환" : "DB 복원")} 완료 · {result.Summary.Count:N0}건 · {_database}";
            ShowCatalog(result.Summary);
            await QueryTask;
        }
        catch (OperationCanceledException) { Status.Text = "전환 취소 · 기존 DB 유지"; }
        catch (Exception ex)
        {
            Status.Text = (switched ? "전환 후 열기 실패 · 이전 DB로 돌아가세요. " : "DB 전환 실패 · 기존 DB 유지 · ") + ex.Message;
        }
        finally { RecoveryBusy(false); }
        if (switched) await RunDailyBackupAsync();
    }
}
