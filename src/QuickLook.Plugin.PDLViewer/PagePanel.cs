using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.PDLViewer;

internal sealed class PagePanel : FrameworkElement
{
    private Size _pageSize;
    private Vector _pan;
    private Point _lastMouse;
    private bool _fit = true;

    public BitmapSource Source { get; private set; }
    public double ZoomFactor { get; private set; } = 1;
    public event Action ZoomChanged;
    public event Action<int> PageRequested;

    private Point Center => new Point(ActualWidth / 2, ActualHeight / 2);
    private double FitFactor => Math.Min(ActualWidth / _pageSize.Width, ActualHeight / _pageSize.Height);
    private double PanLimitX => Math.Max(0, (_pageSize.Width * ZoomFactor - ActualWidth) / 2);
    private double PanLimitY => Math.Max(0, (_pageSize.Height * ZoomFactor - ActualHeight) / 2);

    public PagePanel()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SizeChanged += (_, _) => Zoom(_fit ? FitFactor : ZoomFactor, Center);
    }

    public void ShowPage(BitmapSource source)
    {
        Source = source;
        _pageSize = new Size(source.Width, source.Height);
        _fit = true;
        _pan = default;
        Zoom(FitFactor, Center);
    }

    public void Refine(BitmapSource source)
    {
        // Pixel rounding at a new DPI must not shift the page under the pointer.
        Source = source;
        InvalidateVisual();
    }

    public void Zoom(double factor, Point anchor)
    {
        if (Source == null || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        double fit = FitFactor;
        factor = Math.Max(fit * 0.1, Math.Min(fit * 5, factor));
        _fit = factor == fit;
        Vector offset = anchor - Center;
        _pan = offset + (_pan - offset) * (factor / ZoomFactor);
        ZoomFactor = factor;
        UpdatePan();
        ZoomChanged?.Invoke();
    }

    private void UpdatePan()
    {
        _pan.X = Math.Max(-PanLimitX, Math.Min(PanLimitX, _pan.X));
        _pan.Y = Math.Max(-PanLimitY, Math.Min(PanLimitY, _pan.Y));
        Cursor = PanLimitX > 0 || PanLimitY > 0 ? Cursors.Hand : null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        // Keep the margins hit-testable for wheel and drag gestures.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Source == null)
            return;

        double width = _pageSize.Width * ZoomFactor;
        double height = _pageSize.Height * ZoomFactor;
        Point center = Center + _pan;
        drawing.DrawImage(Source, new Rect(center.X - width / 2, center.Y - height / 2, width, height));
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Source == null || e.Delta == 0)
            return;

        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            Zoom(ZoomFactor * Math.Pow(1.2, e.Delta / 120d), e.GetPosition(this));
            return;
        }

        int direction = Math.Sign(e.Delta);
        if (direction * _pan.Y >= PanLimitY - 0.01)
            PageRequested?.Invoke(-direction);
        else
        {
            _pan.Y += e.Delta * 0.5;
            UpdatePan();
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount == 2)
            Zoom(FitFactor, Center);
        else if (PanLimitX > 0 || PanLimitY > 0)
        {
            _lastMouse = e.GetPosition(this);
            CaptureMouse();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured)
            return;

        Point position = e.GetPosition(this);
        _pan += position - _lastMouse;
        _lastMouse = position;
        UpdatePan();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }
}
