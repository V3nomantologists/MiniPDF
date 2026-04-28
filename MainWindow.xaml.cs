using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using PdfiumViewer;
using SD = System.Drawing;
using SDP = System.Drawing.Printing;
using WpfImage = System.Windows.Controls.Image;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using DragEventArgs = System.Windows.DragEventArgs;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Shapes.Rectangle;
using WpfColor = System.Windows.Media.Color;
using IOPath = System.IO.Path;

namespace MiniPDF;

public partial class MainWindow : Window
{
    private PdfDocument? _doc;
    private string?      _currentPath;
    private double       _zoom = 1.0;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly List<Grid>  _slots    = new();
    private int _lastFindPage = 0;
    private CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _zoomTimer;

    public string? QueuedOpenPath { get; set; }

    public RelayCommand OpenCmd      => new(_ => OpenDialog());
    public RelayCommand SaveAsCmd    => new(_ => SaveAs());
    public RelayCommand PrintCmd     => new(_ => Print());
    public RelayCommand FindCmd      => new(_ => ShowFind());
    public RelayCommand FavCmd       => new(_ => AddFavorite());
    public RelayCommand ZoomInCmd    => new(_ => DoZoom(_zoom * 1.15));
    public RelayCommand ZoomOutCmd   => new(_ => DoZoom(_zoom / 1.15));
    public RelayCommand ZoomResetCmd => new(_ => DoZoom(1.0));

    public MainWindow()
    {
        InitializeComponent();
        _zoom = _settings.DefaultZoom;
        UpdateZoomLabel();
        RebuildRecentMenu();
        RebuildFavMenu();
        if (!_settings.ShowSidebarByDefault) SidebarCol.Width = new GridLength(0);

        _zoomTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _zoomTimer.Tick += (_, __) => { _zoomTimer.Stop(); ReRenderAtNewZoom(); };

        Loaded += (_, __) => { if (!string.IsNullOrEmpty(QueuedOpenPath)) Open(QueuedOpenPath!); };
    }

    // ── Open ─────────────────────────────────────────────────────────────────

    private void Open_Click(object s, RoutedEventArgs e) => OpenDialog();
    private void OpenDialog()
    {
        var dlg = new OpenFileDialog { Filter = "PDF files (*.pdf)|*.pdf|All files|*.*" };
        if (dlg.ShowDialog() == true) Open(dlg.FileName);
    }

    internal async void Open(string path)
    {
        _cts.Cancel(); _cts.Dispose(); _cts = new CancellationTokenSource();

        if (_currentPath != null && _doc != null)
        { _settings.LastPositions[_currentPath] = PageScroll.VerticalOffset; _settings.Save(); }

        StatusBar.Text = $"Loading {IOPath.GetFileName(path)}...";
        PagesHost.Items.Clear();
        _slots.Clear();
        OutlineTree.Items.Clear();
        Title = "MiniPDF - Loading...";

        PdfDocument? newDoc;
        try   { newDoc = await Task.Run(() => PdfDocument.Load(path)); }
        catch (Exception ex)
        {
            MessageBox.Show("Failed to open:\n" + ex.Message, "MiniPDF",
                MessageBoxButton.OK, MessageBoxImage.Error);
            StatusBar.Text = "Ready."; return;
        }

        _doc?.Dispose();
        _doc = newDoc; _currentPath = path;
        Title = $"MiniPDF - {IOPath.GetFileName(path)}";
        PageTotal.Text = _doc.PageCount.ToString();
        PageBox.Text = "1";

        BuildOutline();
        BuildSlots();

        if (_settings.LastPositions.TryGetValue(path, out var pos))
            PageScroll.ScrollToVerticalOffset(pos);

        _settings.AddRecent(path);
        RebuildRecentMenu();
        StatusBar.Text = $"Rendering {_doc.PageCount} pages...";

        await RenderAllAsync(_doc, _zoom, _cts.Token);
    }

    // ── Placeholders ─────────────────────────────────────────────────────────

    private void BuildSlots()
    {
        PagesHost.Items.Clear();
        _slots.Clear();
        if (_doc == null) return;
        const double ptToWpf = 96.0 / 72.0;
        for (int i = 0; i < _doc.PageCount; i++)
        {
            var sz = _doc.PageSizes[i];
            double w = sz.Width * ptToWpf * _zoom, h = sz.Height * ptToWpf * _zoom;

            var bg = new WpfRect { Width=w, Height=h,
                Fill=new SolidColorBrush(WpfColor.FromRgb(210,210,210)) };
            var lbl = new TextBlock
            {
                Text=$"Page {i+1}",
                HorizontalAlignment=System.Windows.HorizontalAlignment.Center,
                VerticalAlignment=System.Windows.VerticalAlignment.Center,
                Foreground=WpfBrushes.Gray, FontSize=13
            };
            var img = new WpfImage { Width=w, Height=h, Stretch=Stretch.Fill,
                Visibility=Visibility.Collapsed };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            var grid = new Grid { Width=w, Height=h, Margin=new Thickness(0,8,0,8) };
            grid.Children.Add(bg);   // [0] grey placeholder
            grid.Children.Add(lbl);  // [1] "Page N" label
            grid.Children.Add(img);  // [2] page image
            _slots.Add(grid);
            PagesHost.Items.Add(grid);
        }
    }

    // ── Render ───────────────────────────────────────────────────────────────

    private async Task RenderAllAsync(PdfDocument doc, double zoom, CancellationToken token)
    {
        const double ptToWpf = 96.0 / 72.0;
        double dpiScale = GetDpiScale();

        for (int i = 0; i < doc.PageCount; i++)
        {
            if (token.IsCancellationRequested) return;

            var sz = doc.PageSizes[i];
            double dispW = sz.Width  * ptToWpf * zoom;
            double dispH = sz.Height * ptToWpf * zoom;
            int rW   = Math.Max(1, (int)(dispW * dpiScale));
            int rH   = Math.Max(1, (int)(dispH * dpiScale));
            int rDpi = Math.Max(72, (int)(96 * dpiScale * zoom));

            BitmapSource? bmp = null;
            try
            {
                int ci = i;
                bmp = await Task.Run(() =>
                {
                    using var raw = (SD.Bitmap)doc.Render(ci, rW, rH, rDpi, rDpi, false);
                    var src = ToBitmapSource(raw);
                    src.Freeze();
                    return src;
                }, token);
            }
            catch (OperationCanceledException) { return; }
            catch { continue; }

            if (token.IsCancellationRequested) return;

            int    ci2=i; double cW=dispW, cH=dispH; var cBmp=bmp;
            Dispatcher.Invoke(() =>
            {
                if (token.IsCancellationRequested || ci2 >= _slots.Count) return;
                var grid = _slots[ci2];
                if (grid.Children[2] is WpfImage img)
                {
                    img.Source = cBmp; img.Width = cW; img.Height = cH;
                    img.Visibility = Visibility.Visible;
                }
                grid.Children[0].Visibility = Visibility.Collapsed;
                grid.Children[1].Visibility = Visibility.Collapsed;
            }, DispatcherPriority.Background);
        }

        if (!token.IsCancellationRequested)
            Dispatcher.Invoke(() =>
                StatusBar.Text = $"{IOPath.GetFileName(_currentPath)} - {doc.PageCount} pages",
                DispatcherPriority.Background);
    }

    // ── Zoom — resize slots instantly, re-render after debounce ──────────────

    private void DoZoom(double z)
    {
        _zoom = Math.Clamp(z, 0.1, 5.0);
        UpdateZoomLabel();

        // Immediately resize slot containers so scroll layout stays correct
        if (_doc != null)
        {
            const double ptToWpf = 96.0 / 72.0;
            for (int i = 0; i < _slots.Count; i++)
            {
                var sz = _doc.PageSizes[i];
                double w = sz.Width * ptToWpf * _zoom, h = sz.Height * ptToWpf * _zoom;
                _slots[i].Width = w; _slots[i].Height = h;
                // Resize children but KEEP their Visibility — don't blank the page
                foreach (UIElement c in _slots[i].Children)
                    if (c is FrameworkElement fe) { fe.Width = w; fe.Height = h; }
            }
        }

        _zoomTimer.Stop(); _zoomTimer.Start();
    }

    // Called after zoom debounce: re-render at new resolution without clearing images
    private void ReRenderAtNewZoom()
    {
        if (_doc == null) return;
        _cts.Cancel(); _cts.Dispose(); _cts = new CancellationTokenSource();
        // Pass current zoom snapshot so in-flight renders use correct value
        var zoom  = _zoom;
        var doc   = _doc;
        var token = _cts.Token;
        var _ = ReRenderZoomAsync(doc, zoom, token);
    }

    // Re-renders pages and updates the existing Image sources in-place (no blank flash)
    private async Task ReRenderZoomAsync(PdfDocument doc, double zoom, CancellationToken token)
    {
        const double ptToWpf = 96.0 / 72.0;
        double dpiScale = GetDpiScale();

        for (int i = 0; i < doc.PageCount; i++)
        {
            if (token.IsCancellationRequested) return;

            var sz = doc.PageSizes[i];
            double dispW = sz.Width  * ptToWpf * zoom;
            double dispH = sz.Height * ptToWpf * zoom;
            int rW   = Math.Max(1, (int)(dispW * dpiScale));
            int rH   = Math.Max(1, (int)(dispH * dpiScale));
            int rDpi = Math.Max(72, (int)(96 * dpiScale * zoom));

            BitmapSource? bmp = null;
            try
            {
                int ci = i;
                bmp = await Task.Run(() =>
                {
                    using var raw = (SD.Bitmap)doc.Render(ci, rW, rH, rDpi, rDpi, false);
                    var src = ToBitmapSource(raw);
                    src.Freeze();
                    return src;
                }, token);
            }
            catch (OperationCanceledException) { return; }
            catch { continue; }

            if (token.IsCancellationRequested) return;

            int ci2=i; double cW=dispW, cH=dispH; var cBmp=bmp;
            Dispatcher.Invoke(() =>
            {
                if (token.IsCancellationRequested || ci2 >= _slots.Count) return;
                var grid = _slots[ci2];
                if (grid.Children[2] is WpfImage img)
                {
                    // Update source and size — image stays visible the whole time
                    img.Source = cBmp; img.Width = cW; img.Height = cH;
                    img.Visibility = Visibility.Visible;
                }
                // Keep placeholder hidden (already was after initial render)
                grid.Children[0].Visibility = Visibility.Collapsed;
                grid.Children[1].Visibility = Visibility.Collapsed;
            }, DispatcherPriority.Background);
        }
    }

    private void UpdateZoomLabel() => ZoomLabel.Text = $"{(int)Math.Round(_zoom * 100)}%";

    private static BitmapSource ToBitmapSource(SD.Bitmap bmp)
    {
        var hbmp = bmp.GetHbitmap();
        try { return Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DeleteObject(hbmp); }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr h);

    private double GetDpiScale()
    {
        var src = PresentationSource.FromVisual(this);
        return src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
    }

    // ── Outline ──────────────────────────────────────────────────────────────

    private void BuildOutline()
    {
        OutlineTree.Items.Clear();
        if (_doc == null) return;
        try
        {
            foreach (var bm in _doc.Bookmarks) OutlineTree.Items.Add(MakeNode(bm));
            if (OutlineTree.Items.Count == 0)
                OutlineTree.Items.Add(new TreeViewItem
                    { Header="(no chapters)", Foreground=WpfBrushes.Gray, IsEnabled=false });
        }
        catch { }
    }

    private TreeViewItem MakeNode(PdfBookmark bm)
    {
        var t = new TreeViewItem { Header=bm.Title, Tag=bm.PageIndex, IsExpanded=true };
        foreach (var c in bm.Children) t.Items.Add(MakeNode(c));
        return t;
    }

    private void OutlineTree_SelectedItemChanged(object s, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem t && t.Tag is int idx) GoToPage(idx + 1);
    }

    // ── Page nav ─────────────────────────────────────────────────────────────

    private void GoToPage(int one)
    {
        if (_doc == null || _slots.Count == 0) return;
        one = Math.Clamp(one, 1, _doc.PageCount);
        try
        {
            var off = _slots[one-1].TransformToAncestor(PagesHost).Transform(new WpfPoint(0,0)).Y;
            PageScroll.ScrollToVerticalOffset(off);
        }
        catch { }
        PageBox.Text = one.ToString();
    }

    private void PrevPage_Click(object s, RoutedEventArgs e) => GoToPage(int.Parse(PageBox.Text) - 1);
    private void NextPage_Click(object s, RoutedEventArgs e) => GoToPage(int.Parse(PageBox.Text) + 1);
    private void PageBox_KeyDown(object s, KeyEventArgs e)
        { if (e.Key == Key.Enter && int.TryParse(PageBox.Text, out var n)) GoToPage(n); }

    // ── View ─────────────────────────────────────────────────────────────────

    private void ToggleSidebar_Click(object s, RoutedEventArgs e)
        => SidebarCol.Width = SidebarCol.Width.Value > 0 ? new GridLength(0) : new GridLength(260);

    private void FitWidth_Click(object s, RoutedEventArgs e)
    {
        if (_doc == null) return;
        DoZoom((PageScroll.ViewportWidth - 24) / (_doc.PageSizes[0].Width * (96.0/72.0)));
    }
    private void FitPage_Click(object s, RoutedEventArgs e)
    {
        if (_doc == null) return;
        const double p = 96.0/72.0;
        DoZoom(Math.Min((PageScroll.ViewportWidth-24)/(_doc.PageSizes[0].Width*p),
                        (PageScroll.ViewportHeight-24)/(_doc.PageSizes[0].Height*p)));
    }
    private void ZoomIn_Click(object s, RoutedEventArgs e)    => DoZoom(_zoom * 1.15);
    private void ZoomOut_Click(object s, RoutedEventArgs e)   => DoZoom(_zoom / 1.15);
    private void ZoomReset_Click(object s, RoutedEventArgs e) => DoZoom(1.0);

    private void PageScroll_PreviewMouseWheel(object s, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
            { DoZoom(_zoom * (e.Delta > 0 ? 1.1 : 1/1.1)); e.Handled = true; }
    }

    private void PageScroll_ScrollChanged(object s, ScrollChangedEventArgs e)
    {
        if (_doc == null || _slots.Count == 0) return;
        double center = PageScroll.VerticalOffset + PageScroll.ViewportHeight / 2;
        for (int i = 0; i < _slots.Count; i++)
        {
            try
            {
                var top = _slots[i].TransformToAncestor(PagesHost).Transform(new WpfPoint(0,0)).Y;
                if (top + _slots[i].ActualHeight >= center) { PageBox.Text = (i+1).ToString(); break; }
            }
            catch { }
        }
    }

    // ── Drag & drop ──────────────────────────────────────────────────────────

    private void Window_DragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }
    private void Window_Drop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] f && f.Length > 0) Open(f[0]);
    }

    // ── Find ─────────────────────────────────────────────────────────────────

    private void Find_Click(object s, RoutedEventArgs e) => ShowFind();
    private void ShowFind() { FindBar.Visibility=Visibility.Visible; FindBox.Focus(); FindBox.SelectAll(); }
    private void FindClose_Click(object s, RoutedEventArgs e) { FindBar.Visibility=Visibility.Collapsed; FindStatus.Text=""; }
    private void FindBox_KeyDown(object s, KeyEventArgs e) { if (e.Key==Key.Enter) FindNext(); }
    private void FindNext_Click(object s, RoutedEventArgs e) => FindNext();
    private void FindNext()
    {
        if (_doc == null || string.IsNullOrEmpty(FindBox.Text)) return;
        for (int i = _lastFindPage; i < _doc.PageCount; i++)
        {
            string txt; try { txt = _doc.GetPdfText(i) ?? ""; } catch { continue; }
            if (txt.IndexOf(FindBox.Text, StringComparison.OrdinalIgnoreCase) >= 0)
                { GoToPage(i+1); FindStatus.Text=$"Found on page {i+1}"; _lastFindPage=i+1; return; }
        }
        _lastFindPage = 0; FindStatus.Text = "No more matches.";
    }

    // ── Favourites ───────────────────────────────────────────────────────────

    private void AddFav_Click(object s, RoutedEventArgs e) => AddFavorite();
    private void AddFavorite()
    {
        if (_currentPath == null) return;
        if (!_settings.Favorites.Contains(_currentPath))
            { _settings.Favorites.Add(_currentPath); _settings.Save(); RebuildFavMenu(); StatusBar.Text="Added to favorites."; }
        else StatusBar.Text = "Already in favorites.";
    }
    private void RebuildFavMenu()
    {
        for (int i = FavMenu.Items.Count-1; i >= 2; i--) FavMenu.Items.RemoveAt(i);
        foreach (var f in _settings.Favorites)
            { var mi=new MenuItem{Header=IOPath.GetFileName(f),ToolTip=f}; mi.Click+=(_,__)=>Open(f); FavMenu.Items.Add(mi); }
    }
    private void RebuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        if (_settings.Recents.Count == 0) RecentMenu.Items.Add(new MenuItem{Header="(none)",IsEnabled=false});
        foreach (var r in _settings.Recents)
            { var mi=new MenuItem{Header=IOPath.GetFileName(r),ToolTip=r}; mi.Click+=(_,__)=>Open(r); RecentMenu.Items.Add(mi); }
    }

    // ── File ops ─────────────────────────────────────────────────────────────

    private void SaveAs_Click(object s, RoutedEventArgs e) => SaveAs();
    private void SaveAs()
    {
        if (_currentPath == null) return;
        var dlg = new SaveFileDialog{Filter="PDF|*.pdf",FileName=IOPath.GetFileName(_currentPath)};
        if (dlg.ShowDialog()==true) { File.Copy(_currentPath,dlg.FileName,true); StatusBar.Text="Saved: "+dlg.FileName; }
    }

    private void ExportImages_Click(object s, RoutedEventArgs e)
    {
        if (_doc == null) return;
        var dlg = new SaveFileDialog{Filter="PNG|*.png",FileName="page.png"};
        if (dlg.ShowDialog()!=true) return;
        var dir=IOPath.GetDirectoryName(dlg.FileName)!; var name=IOPath.GetFileNameWithoutExtension(dlg.FileName);
        for (int i=0; i<_doc.PageCount; i++)
        {
            var sz=_doc.PageSizes[i];
            using var img=_doc.Render(i,(int)(sz.Width*2),(int)(sz.Height*2),150,150,false);
            img.Save(IOPath.Combine(dir,$"{name}_{i+1:D3}.png"),SD.Imaging.ImageFormat.Png);
        }
        StatusBar.Text=$"Exported {_doc.PageCount} images to {dir}";
    }

    private void ExportText_Click(object s, RoutedEventArgs e)
    {
        if (_doc == null) return;
        var dlg = new SaveFileDialog{Filter="Text|*.txt",FileName=IOPath.GetFileNameWithoutExtension(_currentPath??"out")+".txt"};
        if (dlg.ShowDialog()!=true) return;
        using var w = new StreamWriter(dlg.FileName);
        for (int i=0; i<_doc.PageCount; i++)
            { w.WriteLine($"--- Page {i+1} ---"); try { w.WriteLine(_doc.GetPdfText(i)); } catch { } }
        StatusBar.Text = "Exported.";
    }

    private void Print_Click(object s, RoutedEventArgs e) => Print();
    private void Print()
    {
        if (_doc == null) return;
        var pd = new SDP.PrintDocument();
        var dlg = new System.Windows.Forms.PrintDialog{Document=pd,AllowSomePages=true,UseEXDialog=true};
        dlg.PrinterSettings.MinimumPage=1; dlg.PrinterSettings.MaximumPage=_doc.PageCount;
        dlg.PrinterSettings.FromPage=1;    dlg.PrinterSettings.ToPage=_doc.PageCount;
        if (dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK) return;
        using var pd2 = _doc.CreatePrintDocument();
        pd2.PrinterSettings=dlg.PrinterSettings; pd2.Print();
        StatusBar.Text = "Sent to printer.";
    }

    private void Exit_Click(object s, RoutedEventArgs e) { _cts.Cancel(); _doc?.Dispose(); Close(); }

    // ── Settings / Help ──────────────────────────────────────────────────────

    private void Settings_Click(object s, RoutedEventArgs e)
    {
        var w = new SettingsWindow(_settings){Owner=this};
        if (w.ShowDialog()==true)
        {
            _settings.Save();
            if (_doc != null)
            {
                _cts.Cancel(); _cts.Dispose(); _cts = new CancellationTokenSource();
                BuildSlots();
                var _ = RenderAllAsync(_doc, _zoom, _cts.Token);
            }
        }
    }
    private void Shortcuts_Click(object s, RoutedEventArgs e)
        => MessageBox.Show("Ctrl+O  Open\nCtrl+S  Save copy\nCtrl+P  Print\nCtrl+F  Find\nCtrl+D  Favorite\nCtrl++ / Ctrl+-  Zoom\nCtrl+0  Reset zoom\nCtrl+Wheel  Zoom","Shortcuts");
    private void About_Click(object s, RoutedEventArgs e)
        => MessageBox.Show("MiniPDF v1.0\nRendering by PDFium","About MiniPDF");

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        if (_currentPath != null && _doc != null)
            { _settings.LastPositions[_currentPath]=PageScroll.VerticalOffset; }
        _doc?.Dispose();
        _settings.DefaultZoom = _zoom;
        _settings.Save();
        base.OnClosed(e);
    }
}

public class RelayCommand : ICommand
{
    private readonly Action<object?> _exec;
    public RelayCommand(Action<object?> exec) => _exec = exec;
    public bool CanExecute(object? p) => true;
    public void Execute(object? p) => _exec(p);
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}
