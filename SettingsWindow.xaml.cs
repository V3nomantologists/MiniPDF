using System.Windows;

namespace MiniPDF;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _s;
    public SettingsWindow(AppSettings s)
    {
        InitializeComponent();
        _s = s;
        ZoomBox.Text = ((int)Math.Round(s.DefaultZoom * 100)).ToString();
        DpiBox.Text = s.RenderDpi.ToString();
        SidebarCheck.IsChecked = s.ShowSidebarByDefault;
        ContinuousCheck.IsChecked = s.ContinuousScroll;
        ThemeCheck.IsChecked = s.DarkTheme;
        foreach (var f in s.Favorites) FavList.Items.Add(f);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(ZoomBox.Text, out var z) && z >= 25 && z <= 500) _s.DefaultZoom = z / 100.0;
        if (int.TryParse(DpiBox.Text, out var d) && d >= 72 && d <= 300) _s.RenderDpi = d;
        _s.ShowSidebarByDefault = SidebarCheck.IsChecked == true;
        _s.ContinuousScroll = ContinuousCheck.IsChecked == true;
        _s.DarkTheme = ThemeCheck.IsChecked == true;
        _s.Favorites = FavList.Items.Cast<string>().ToList();
        DialogResult = true;
        Close();
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
    private void RemoveFav_Click(object sender, RoutedEventArgs e)
    {
        if (FavList.SelectedItem != null) FavList.Items.Remove(FavList.SelectedItem);
    }
}
