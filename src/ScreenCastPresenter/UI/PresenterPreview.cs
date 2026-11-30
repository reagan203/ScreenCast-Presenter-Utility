using ScreenCastPresenter.Core;
using ScreenCastPresenter.Interop;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenCastPresenter.UI;

/// <summary>What the small preview shows: the window shown and the part of it, its words, and whether the audience sees it live.</summary>
internal sealed record PreviewState(nint Source, Rectangle? Part, string Words, bool Dark);

/// <summary>
/// The small preview of what's shown (<see cref="PreviewPlan"/>): a live thumbnail of the shown
/// window in the corner of the presenter's screen, while the presentation fills a TV or the Zoom
/// screen. Dark, with words, while the audience doesn't see the live window (blank, frozen, black
/// for privacy, minimised), so it never shows something they aren't seeing. Always on top, never
/// takes focus, out of Alt+Tab and the taskbar, excluded from capture (ThemedForm). Drag it to
/// move it; a click goes to the window shown; ✕ switches it off (the tray turns it back on).
/// </summary>
internal sealed class PresenterPreview : ThemedForm
{
    private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;

    private readonly Font _small = new(Theme.UiFont.FontFamily, 8.5f);
    private readonly Font _words = new(Theme.UiFont.FontFamily, 10f);
    private PreviewState? _state;
    private PickerThumbnail? _thumbnail;
    private nint _thumbnailSource;
    private Point _pressAt;
    private Point _formAtPress;
    private bool _pressed;
    private bool _dragging;
    private bool _hoverClose;

    public PresenterPreview()
    {
        Text = "ScreenCast Presenter preview";
        AccessibleName = "Preview of what's shown";
        AccessibleDescription = "Only you see it. Click to go to the window shown, drag to move it. The cross switches it off.";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
    }

    /// <summary>A click (not a drag) anywhere but ✕: go to the window shown.</summary>
    public event EventHandler? Clicked;

    /// <summary>Dragged to a new place (screen coordinates).</summary>
    public event EventHandler<Point>? Moved;

    /// <summary>✕: the presenter doesn't want it.</summary>
    public event EventHandler? CloseClicked;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // Above every app, out of Alt+Tab, and a click never takes focus from the presenter's work.
            cp.ExStyle = (int)((WINDOW_EX_STYLE)cp.ExStyle | WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
            return cp;
        }
    }

    /// <summary>The size it takes, in device pixels.</summary>
    public Size Measure() => new(Px(PreviewPlan.Picture.Width) + 2 * Px(6), Px(6) + Px(PreviewPlan.Picture.Height) + Px(PreviewPlan.Strip));

    /// <summary>Where the picture goes (client coordinates).</summary>
    internal Rectangle PictureBounds => new(Px(6), Px(6), Px(PreviewPlan.Picture.Width), Px(PreviewPlan.Picture.Height));

    /// <summary>The ✕ (client coordinates).</summary>
    internal Rectangle CloseBounds => new(Width - Px(6) - Px(22), PictureBounds.Bottom + (Px(PreviewPlan.Strip) - Px(22)) / 2, Px(22), Px(22));

    /// <summary>True while a live picture is drawn (not dark, and the window could be previewed).</summary>
    internal bool ShowsLivePicture => _thumbnail is not null;

    public void SetState(PreviewState state)
    {
        _state = state;
        Size size = Measure();
        if (Size != size) Size = size;
        UpdateThumbnail();
        Invalidate();
    }

    private int Px(int logical) => LogicalToDeviceUnits(logical);

    private void UpdateThumbnail()
    {
        nint source = Visible && IsHandleCreated && _state is { Dark: false, Source: not 0 } s && WindowEnumerator.IsAlive(s.Source) ? s.Source : 0;
        if (source != _thumbnailSource)
        {
            _thumbnail?.Dispose();
            _thumbnail = source != 0 ? PickerThumbnail.TryCreate(Handle, source) : null;
            _thumbnailSource = _thumbnail is null ? 0 : source;
        }
        if (_thumbnail is null || _state is null) return;
        Size client = WindowEnumerator.ClientSize(_thumbnailSource);
        Rectangle part = _state.Part ?? new Rectangle(Point.Empty, client);
        if (part.Width <= 0 || part.Height <= 0) return;
        Rectangle fit = ScreenCastPresenter.Capture.AspectFit.Fit(part.Size, PictureBounds.Size);
        fit.Offset(PictureBounds.Location);
        _thumbnail.Update(fit, part);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            // Live previews only exist while visible (SRS 4.1).
            _thumbnail?.Dispose();
            _thumbnail = null;
            _thumbnailSource = 0;
        }
        else UpdateThumbnail();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_state is { } s) SetState(s);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Palette p = Theme.Current;
        Graphics g = e.Graphics;
        g.Clear(p.Surface);
        Draw.HighQuality(g);
        Draw.Stroke(g, p.Border, 1, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Px(8));

        // The picture's dark well: DWM draws the live picture on top; dark, the words say why.
        Rectangle picture = PictureBounds;
        Draw.Fill(g, Theme.OutputBlack, picture, Px(4));
        if (_state is { } s && _thumbnail is null)
            Draw.Text(g, s.Dark ? s.Words : "Preview not available", _words, Rectangle.Inflate(picture, -Px(10), -Px(10)), Color.FromArgb(0xE6, 0xE6, 0xE6), centre: true);

        var strip = new Rectangle(Px(8), picture.Bottom, CloseBounds.Left - Px(12), Px(PreviewPlan.Strip));
        Draw.Text(g, _state?.Words ?? "", _small, strip, p.TextDim);

        Rectangle close = CloseBounds;
        if (_hoverClose) Draw.Fill(g, p.Raised, close, Px(4));
        Draw.Text(g, "✕", _small, close, p.Text, centre: true);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = true;
        _dragging = false;
        _pressAt = Cursor.Position;
        _formAtPress = Location;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        bool overClose = CloseBounds.Contains(e.Location);
        if (overClose != _hoverClose)
        {
            _hoverClose = overClose;
            Invalidate(CloseBounds);
        }
        if (!_pressed) return;
        Point now = Cursor.Position;
        if (!_dragging && Math.Abs(now.X - _pressAt.X) + Math.Abs(now.Y - _pressAt.Y) < Px(5)) return;
        _dragging = true;
        Cursor = Cursors.SizeAll;
        Location = new Point(_formAtPress.X + now.X - _pressAt.X, _formAtPress.Y + now.Y - _pressAt.Y);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_pressed) return;
        _pressed = false;
        Cursor = Cursors.Hand;
        if (_dragging)
        {
            _dragging = false;
            Moved?.Invoke(this, Location);
        }
        else if (CloseBounds.Contains(e.Location)) CloseClicked?.Invoke(this, EventArgs.Empty);
        else Clicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_hoverClose) return;
        _hoverClose = false;
        Invalidate(CloseBounds);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_MOUSEACTIVATE)
        {
            m.Result = MA_NOACTIVATE; // clicking it never steals focus
            return;
        }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _thumbnail?.Dispose();
            _small.Dispose();
            _words.Dispose();
        }
        base.Dispose(disposing);
    }
}
