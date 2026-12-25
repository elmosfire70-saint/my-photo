// 앨범·태그 목록을 불러오고 선택한 항목의 정리 정보를 저장한 뒤 검색 결과를 갱신합니다.
using System.Windows;
using System.Windows.Controls;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

public partial class MainWindow
{
    private void ResetCollections()
    {
        AlbumFilter.ItemsSource = TagFilter.ItemsSource = null;
        AlbumFilter.Text = TagFilter.Text = "";
        MinimumStars.SelectedIndex = 0;
        FavoritesOnly.IsChecked = AllFolders.IsChecked = false;
    }

    private void ClearCollections_Click(object sender, RoutedEventArgs e)
    {
        ResetCollections();
        Apply_Click(sender, e);
    }

    private async void Names_Opened(object sender, EventArgs e)
    {
        if (_root is null || _backingUp || _scan is not null) return;
        var database = _database;
        var box = (ComboBox)sender;
        try
        {
            var names = await Task.Run(() => Catalog.CollectionNames(database));
            if (_closed || database != _database || !box.IsDropDownOpen) return;
            var text = box.Text;
            box.ItemsSource = box == AlbumFilter ? names.Albums : names.Tags;
            box.Text = text;
        }
        catch (Exception ex) { Status.Text = "정리 목록 조회 실패 · " + ex.Message; }
    }

    private async void Organize_Click(object sender, RoutedEventArgs e) =>
        await OrganizeAsync(dialog => dialog.ShowDialog() == true);

    internal async Task OrganizeAsync(Func<OrganizationWindow, bool> edit)
    {
        if (_scan is not null || _backingUp || !_queryTask.IsCompleted || PhotoList.SelectedItem is not PhotoItem item)
        { Status.Text = "수집과 조회가 끝난 뒤 항목을 선택하세요."; return; }
        RecoveryBusy(true);
        try
        {
            var saved = await Task.Run(() => Catalog.ReadOrganization(_database, item.Record));
            var dialog = new OrganizationWindow(item.FullPath, saved) { Owner = this };
            if (!edit(dialog)) return;
            var value = dialog.Value;
            if (value == saved) return;
            await Task.Run(() => Catalog.Organize(_database, item.Record, value));
            Status.Text = "사진함에 저장했습니다. 검색 조건에서 벗어난 항목은 목록에서 빠집니다.";
            await RefreshRowsAsync(keepFilters: true);
            if (PhotoList.Items.Count == 0 && _listedOffset > 0)
            {
                _offset = _listedOffset - PageSize;
                await RefreshRowsAsync(keepFilters: true);
            }
        }
        catch (Exception ex) { Status.Text = "사진함 정리 실패 · " + ex.Message; }
        finally { RecoveryBusy(false); }
    }
}
