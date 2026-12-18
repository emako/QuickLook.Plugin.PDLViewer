using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    private readonly PagePanel _panel = new PagePanel();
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

        _panel.ZoomChanged += UpdateResolution;
        _panel.PageRequested += Navigate;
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
        Children.Add(_panel);
    }

    private void SelectPage(object sender, SelectionChangedEventArgs e)
    {
        if (_disposed || CurrentPage < 0)
            return;

        _redraw?.Cancel();
        _redraw = null;
        _context.Title = $"{CurrentPage + 1} / {TotalPages}  {Path.GetFileName(_path)}";
        _panel.ShowPage(_pages[CurrentPage]);
    }

    private void Navigate(int delta) => CurrentPage += delta;

    private async void UpdateResolution()
    {
        if (_disposed || CurrentPage < 0)
            return;

        // WPF measures images in 96-DPI logical units.
        var source = _panel.Source;
        double zoom = _panel.ZoomFactor;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double maxScale = Math.Min(32767 / Math.Max(source.Width, source.Height),
            Math.Sqrt(Raster.MaxPixels / (source.Width * source.Height)));
        // Leave room for GhostPDL to round page dimensions to whole pixels.
        int dpi = (int)Math.Min(Raster.MaxDpi, Math.Min(Math.Ceiling(96 * zoom * scale), 96 * maxScale * 0.99));
        if (_redraw != null && dpi == _requestedDpi)
            return;

        _redraw?.Cancel();
        _redraw = null;
        if (dpi <= source.DpiX)
            return;

        using var pending = new CancellationTokenSource();
        _redraw = pending;
        _requestedDpi = dpi;
        var token = pending.Token;
        int page = CurrentPage + 1;
        try
        {
            // Coalesce wheel and resize events before starting another renderer.
            await Task.Delay(120, token);
            var frames = await Task.Run(() => Renderer.Render(_path, token, page, dpi), token);
            if (!token.IsCancellationRequested)
                _panel.Refine(frames[0]);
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
        _panel.ZoomChanged -= UpdateResolution;
        _panel.PageRequested -= Navigate;
        _thumbnails.SelectionChanged -= SelectPage;
        if (_panel.IsMouseCaptured)
            _panel.ReleaseMouseCapture();
    }
}
