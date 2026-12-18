using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PDLViewer;

public sealed class PageViewer : DockPanel, IDisposable
{
    private readonly string _path;
    private readonly ContextObject _context;
    private readonly List<BitmapSource> _pages;
    private readonly ListBox _thumbnails = new ListBox();
    private readonly dynamic _panel;
    private CancellationTokenSource _redraw;
    private int _requestedDpi;
    private bool _disposed;

    public int TotalPages => _pages.Count;
    public int CurrentPage
    {
        get => _thumbnails.SelectedIndex;
        set
        {
            if (value < 0 || value >= TotalPages)
                return;
            _thumbnails.SelectedIndex = value;
            _thumbnails.ScrollIntoView(_thumbnails.SelectedItem);
        }
    }

    internal PageViewer(string path, ContextObject context, List<BitmapSource> pages)
    {
        _path = path;
        _context = context;
        _pages = pages;

        // Bind to QuickLook's bundled image control without redistributing its assembly.
        const string assembly = "QuickLook.Plugin.ImageViewer";
        var type = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == assembly)?.GetType(assembly + ".ImagePanel")
            ?? throw new TypeLoadException(assembly);
        _panel = Activator.CreateInstance(type);
        _panel.ContextObject = context;
        _panel.ZoomWithControlKey = true;
        _panel.ShowZoomLevelInfo = false;
        _panel.MetaIconVisibility = Visibility.Collapsed;
        _panel.BackgroundVisibility = Visibility.Collapsed;
        _panel.RenderMode = BitmapScalingMode.HighQuality;
        _panel.ZoomChanged += new EventHandler(UpdateResolution);
        _panel.ImageScrolled += new EventHandler<int>(Navigate);
        NameScope.SetNameScope(this, new NameScope());
        RegisterName("pagePanel", _panel);

        _thumbnails.Width = 150;
        _thumbnails.BorderThickness = new Thickness(0);
        _thumbnails.Background = Brushes.Transparent;
        _thumbnails.Focusable = false;
        _thumbnails.Visibility = pages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ScrollViewer.SetHorizontalScrollBarVisibility(_thumbnails, ScrollBarVisibility.Disabled);
        foreach (var page in pages)
        {
            var thumbnail = new Image { Source = page, Width = 112, Height = 136, Margin = new Thickness(4) };
            RenderOptions.SetBitmapScalingMode(thumbnail, BitmapScalingMode.HighQuality);
            _thumbnails.Items.Add(thumbnail);
        }
        _thumbnails.SelectionChanged += SelectPage;
        Children.Add(_thumbnails);
        Children.Add((FrameworkElement)_panel);
    }

    private void SelectPage(object sender, SelectionChangedEventArgs e)
    {
        if (_disposed || CurrentPage < 0)
            return;

        _redraw?.Cancel();
        _redraw = null;
        _context.Title = $"{CurrentPage + 1} / {TotalPages}  {Path.GetFileName(_path)}";
        _panel.Source = _pages[CurrentPage];
        _panel.ZoomToFit = true;
        _panel.MinZoomFactor = 0.001;
        _panel.MaxZoomFactor = 1000d;
        _panel.ResetZoom();
        _panel.DoZoomToFit();
        double fit = _panel.ZoomToFitFactor;
        if (fit > 0)
        {
            _panel.MinZoomFactor = fit * 0.1;
            _panel.MaxZoomFactor = fit * 5;
        }
        _panel.ScrollToTop();
        UpdateResolution(this, EventArgs.Empty);
    }

    private void Navigate(object sender, int delta)
    {
        Point offset = _panel.GetScrollPosition();
        Size extent = _panel.GetScrollSize();
        if (delta < 0 && offset.Y >= extent.Height - 0.01)
            CurrentPage++;
        else if (delta > 0 && offset.Y <= 0.01)
            CurrentPage--;
    }

    private async void UpdateResolution(object sender, EventArgs e)
    {
        if (_disposed || CurrentPage < 0)
            return;

        // ImagePanel debounces wheel events. Keep the current image visible until
        // a sharper one is ready. WPF measures images in 96-DPI logical units.
        BitmapSource source = _panel.Source;
        double zoom = _panel.ZoomFactor;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double maxScale = Math.Min(32767 / Math.Max(source.Width, source.Height),
            Math.Sqrt(Raster.MaxPixels / (source.Width * source.Height)));
        // Leave room for GhostPDL to round page dimensions to whole pixels.
        int dpi = (int)Math.Min(Raster.MaxDpi, Math.Min(Math.Ceiling(96 * zoom * scale), 96 * maxScale * 0.99));
        if (dpi <= source.DpiX || (_redraw != null && dpi == _requestedDpi))
            return;

        _redraw?.Cancel();
        using var pending = new CancellationTokenSource();
        _redraw = pending;
        _requestedDpi = dpi;
        var token = pending.Token;
        int page = CurrentPage + 1;
        try
        {
            var frames = await Task.Run(() => Renderer.Render(_path, token, page, dpi), token);
            if (!token.IsCancellationRequested)
                _panel.Source = frames[0];
        }
        catch (Exception ex)
        {
            // A failed refinement should leave the original preview usable.
            if (!token.IsCancellationRequested)
                Trace.WriteLine(ex);
        }
        finally
        {
            if (_redraw == pending)
                _redraw = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _redraw?.Cancel();
        _panel.ZoomChanged -= new EventHandler(UpdateResolution);
        _panel.ImageScrolled -= new EventHandler<int>(Navigate);
        _panel.Dispose();
    }
}
