// 정리 창에서 저장을 확정한 입력만 사진함으로 돌려줍니다.
using System.Windows;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

public partial class OrganizationWindow : Window
{
    internal OrganizationWindow(string file, Organization current)
    {
        InitializeComponent();
        FileLabel.Text = file;
        Albums.Text = current.Albums;
        TagsInput.Text = current.Tags;
        Stars.SelectedIndex = current.Stars;
        Favorite.IsChecked = current.Favorite;
    }

    internal Organization Value => new(Albums.Text, TagsInput.Text, Stars.SelectedIndex, Favorite.IsChecked == true);

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
