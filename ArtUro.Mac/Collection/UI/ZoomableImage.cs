using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AtelierIndexDesktop.Collection.UI;

/// <summary>An image viewport whose zoom is anchored to the pointer, without a huge layout surface.</summary>
public sealed class ZoomableImage : Control
{
    private Bitmap? _source;
    private IPointer? _dragPointer;
    private Point _dragStart;
    private Vector _dragOffset;
    private bool _fit = true;
    private readonly Dictionary<IPointer, Point> _touches = [];
    private Point _swipeStart;
    private bool _swipeEligible;
    internal event Action<int>? SwipeRequested;

    public event Action? ViewChanged;
    public bool IsFit => _fit;
    public double Zoom { get; private set; } = 1;
    internal Vector Offset { get; private set; }
    internal double MinimumZoom => Math.Min(0.01, FitZoom);
    internal double MaximumZoom => Math.Max(32, FitZoom);
    private double FitZoom => _source is null || Bounds.Width <= 0 || Bounds.Height <= 0 ? 1
        : Math.Min(Bounds.Width / _source.PixelSize.Width, Bounds.Height / _source.PixelSize.Height);

    public ZoomableImage()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    // The viewer owns and disposes the bitmap, after removing it from this control.
    internal void SetImage(Bitmap? image)
    {
        EndDrag();
        foreach (var pointer in _touches.Keys.ToArray()) pointer.Capture(null);
        _touches.Clear();
        _source = image;
        Fit();
    }

    public void Fit()
    {
        _fit = true;
        Zoom = FitZoom;
        Offset = default;
        ConstrainAndNotify();
    }

    public void ActualSize() => SetZoom(1, new Point(Bounds.Width / 2, Bounds.Height / 2));
    public void ZoomBy(double factor) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);
    internal void ZoomAt(Point anchor, double factor) => SetZoom(Zoom * factor, anchor);

    private void SetZoom(double value, Point anchor)
    {
        if (_source is null || !double.IsFinite(value)) return;
        var next = Math.Clamp(value, MinimumZoom, MaximumZoom);
        var pointInImage = (anchor - Offset) / Zoom;
        Offset = (Vector)(anchor - pointInImage * next);
        Zoom = next;
        _fit = false;
        ConstrainAndNotify();
    }

    internal void PanBy(Vector delta)
    {
        if (_source is null) return;
        Offset += delta;
        ConstrainAndNotify();
    }

    private void ConstrainAndNotify()
    {
        if (_source is not null)
        {
            var width = _source.PixelSize.Width * Zoom;
            var height = _source.PixelSize.Height * Zoom;
            Offset = new Vector(
                width <= Bounds.Width ? (Bounds.Width - width) / 2 : Math.Clamp(Offset.X, Bounds.Width - width, 0),
                height <= Bounds.Height ? (Bounds.Height - height) / 2 : Math.Clamp(Offset.Y, Bounds.Height - height, 0));
        }
        InvalidateVisual();
        ViewChanged?.Invoke();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_fit) Fit();
        else
        {
            Offset += new Vector((e.NewSize.Width - e.PreviousSize.Width) / 2, (e.NewSize.Height - e.PreviousSize.Height) / 2);
            ConstrainAndNotify();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_source is not null)
            context.DrawImage(_source, new Rect(_source.Size),
                new Rect(Offset.X, Offset.Y, _source.PixelSize.Width * Zoom, _source.PixelSize.Height * Zoom));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_source is null) return;
        ZoomAt(e.GetPosition(this), Math.Pow(1.2, e.Delta.Y));
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_source is null) return;
        if (e.Pointer.Type == PointerType.Touch && SwipeRequested is not null)
        {
            Focus();
            var point = e.GetPosition(this);
            if (_touches.Count == 0)
            {
                _swipeStart = point;
                _swipeEligible = IsFit;
            }
            else _swipeEligible = false;
            _touches[e.Pointer] = point;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        if (e.ClickCount == 2)
        {
            EndDrag();
            if (_fit) ActualSize(); else Fit();
        }
        else
        {
            _dragPointer = e.Pointer;
            _dragStart = e.GetPosition(this);
            _dragOffset = Offset;
            e.Pointer.Capture(this);
            Cursor = new Cursor(StandardCursorType.SizeAll);
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_touches.TryGetValue(e.Pointer, out var previous))
        {
            var point = e.GetPosition(this);
            if (_touches.Count == 2)
            {
                var other = _touches.First(touch => touch.Key != e.Pointer).Value;
                var oldDistance = ((Vector)(previous - other)).Length;
                var newDistance = ((Vector)(point - other)).Length;
                if (oldDistance > 1 && newDistance > 1)
                {
                    var center = other + (previous - other) * 0.5;
                    ZoomAt(center, newDistance / oldDistance);
                    PanBy((point - previous) * 0.5);
                }
            }
            else if (_touches.Count == 1 && !IsFit) PanBy(point - previous);
            _touches[e.Pointer] = point;
            e.Handled = true;
            return;
        }
        if (_dragPointer != e.Pointer) return;
        Offset = _dragOffset + (e.GetPosition(this) - _dragStart);
        ConstrainAndNotify();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_touches.Remove(e.Pointer))
        {
            var delta = e.GetPosition(this) - _swipeStart;
            var navigate = _touches.Count == 0 && _swipeEligible && IsFit &&
                Math.Abs(delta.X) >= 64 && Math.Abs(delta.X) > 1.5 * Math.Abs(delta.Y);
            e.Pointer.Capture(null);
            e.Handled = true;
            if (navigate) SwipeRequested?.Invoke(delta.X < 0 ? 1 : -1);
            return;
        }
        if (_dragPointer != e.Pointer) return;
        EndDrag();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_touches.Remove(e.Pointer)) _swipeEligible = false;
        if (e.Pointer == _dragPointer) EndDrag();
    }

    private void EndDrag()
    {
        var pointer = _dragPointer;
        _dragPointer = null;
        pointer?.Capture(null);
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    internal bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Add: case Key.OemPlus: ZoomBy(1.2); break;
            case Key.Subtract: case Key.OemMinus: ZoomBy(1 / 1.2); break;
            case Key.D0: case Key.NumPad0: ActualSize(); break;
            case Key.F: Fit(); break;
            case Key.Left: PanBy(new Vector(40, 0)); break;
            case Key.Right: PanBy(new Vector(-40, 0)); break;
            case Key.Up: PanBy(new Vector(0, 40)); break;
            case Key.Down: PanBy(new Vector(0, -40)); break;
            default: return false;
        }
        return true;
    }
}
