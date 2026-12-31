using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MyControllerX.Core;

namespace MyControllerX.UI;

/// <summary>Shared colours and drawing helpers for the live views.</summary>
public abstract class LiveView : FrameworkElement
{
    protected static Brush Res(string key) => (Brush)Application.Current.Resources[key];
    protected static readonly Brush Panel = Res("Panel"), PanelHi = Res("PanelHi"), Line = Res("Line"),
        Text = Res("Text"), Muted = Res("Muted"), Raw = Res("Raw"), Out = Res("Out"), Bg = Res("Bg");

    protected void Label(DrawingContext dc, string text, Point center, double size, Brush brush, bool bold = false)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    protected static Brush Fade(Brush b, double opacity)
    {
        var c = b.CloneCurrentValue();
        c.Opacity = opacity;
        c.Freeze();
        return c;
    }
}

/// <summary>Drawing of the controller. Lights up live and doubles as the button picker.</summary>
public sealed class ControllerView : LiveView
{
    private const double W = 480, H = 330;
    private static readonly Geometry Body = Geometry.Parse(
        "M130,62 C160,50 188,52 204,62 L276,62 C292,52 320,50 350,62 C396,78 424,158 440,232 C452,284 428,314 398,302 C366,288 350,248 318,238 L162,238 C130,248 114,288 82,302 C52,314 28,284 40,232 C56,158 84,78 130,62 Z");

    private static readonly (PadInput Id, Rect Box, bool Round)[] Parts =
    [
        (PadInput.LT, new(108, 2, 84, 24), false), (PadInput.RT, new(288, 2, 84, 24), false),
        (PadInput.LB, new(100, 31, 100, 19), false), (PadInput.RB, new(280, 31, 100, 19), false),
        (PadInput.LS, new(99, 91, 64, 64), true), (PadInput.RS, new(261, 160, 64, 64), true),
        (PadInput.Up, new(178, 162, 22, 23), false), (PadInput.Down, new(178, 205, 22, 23), false),
        (PadInput.Left, new(156, 184, 23, 22), false), (PadInput.Right, new(199, 184, 23, 22), false),
        (PadInput.Y, new(334, 76, 30, 30), true), (PadInput.A, new(334, 134, 30, 30), true),
        (PadInput.X, new(305, 105, 30, 30), true), (PadInput.B, new(363, 105, 30, 30), true),
        (PadInput.Back, new(196, 111, 24, 16), false), (PadInput.Start, new(260, 111, 24, 16), false),
        (PadInput.Guide, new(226, 78, 28, 28), true),
    ];

    private PadState _raw;
    private PadFamily _family;
    private bool _connected;
    private PadInput? _hover;

    public PadInput? Selected { get; private set; }
    public event Action<PadInput>? Picked;

    public void Select(PadInput? input) { if (Selected != input) { Selected = input; InvalidateVisual(); } }

    public void Update(in PadState raw, PadFamily family, bool connected)
    {
        if (raw.Equals(_raw) && family == _family && connected == _connected) return;
        (_raw, _family, _connected) = (raw, family, connected);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        double w = double.IsInfinity(available.Width) ? W : available.Width;
        double h = double.IsInfinity(available.Height) ? H * w / W : available.Height;
        double k = Math.Min(w / W, h / H);
        return new Size(W * k, H * k);
    }

    private double Scale => ActualWidth / W;

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(Scale, Scale));
        dc.PushOpacity(_connected ? 1 : 0.55);
        dc.DrawGeometry(Panel, new Pen(Line, 1.5), Body);

        foreach (var (id, box, round) in Parts)
        {
            var edge = Selected == id ? new Pen(Out, 2.5) : new Pen(_hover == id ? Text : Line, 1.5);
            bool on = _raw.Has(id);
            var fill = on ? Raw : PanelHi;
            var center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);

            if (id is PadInput.LT or PadInput.RT)
            {
                double v = id == PadInput.LT ? _raw.LT : _raw.RT;
                dc.PushClip(new RectangleGeometry(box, 6, 6));
                dc.DrawRectangle(PanelHi, null, box);
                dc.DrawRectangle(Fade(Raw, 0.75), null, new Rect(box.X, box.Y, box.Width * v, box.Height));
                dc.Pop();
                dc.DrawRoundedRectangle(null, edge, box, 6, 6);
            }
            else if (id is PadInput.LS or PadInput.RS)
            {
                double x = id == PadInput.LS ? _raw.LX : _raw.RX, y = id == PadInput.LS ? _raw.LY : _raw.RY;
                dc.DrawEllipse(Bg, edge, center, 32, 32);
                center = new Point(center.X + x * 12, center.Y - y * 12);
                bool moved = Math.Abs(x) > 0.1 || Math.Abs(y) > 0.1;
                dc.DrawEllipse(fill, new Pen(moved ? Raw : Line, 1.5), center, 21, 21);
                continue;
            }
            else if (round) dc.DrawEllipse(fill, edge, center, box.Width / 2, box.Height / 2);
            else dc.DrawRoundedRectangle(fill, edge, box, 4, 4);

            string? text = Short(id);
            if (text is not null) Label(dc, text, center, id is PadInput.Up or PadInput.Down or PadInput.Left or PadInput.Right ? 10 : 12.5, on ? Bg : Text, true);
        }
        dc.Pop();
        dc.Pop();
    }

    private string? Short(PadInput i) => i switch
    {
        PadInput.Up => "▲", PadInput.Down => "▼", PadInput.Left => "◀", PadInput.Right => "▶",
        PadInput.Back or PadInput.Start or PadInput.Guide => null,
        PadInput.A when _family == PadFamily.PlayStation => "✕",
        PadInput.B when _family == PadFamily.PlayStation => "○",
        PadInput.X when _family == PadFamily.PlayStation => "□",
        PadInput.Y when _family == PadFamily.PlayStation => "△",
        _ => Labels.Input(i, _family),
    };

    private PadInput? Hit(Point p)
    {
        p = new Point(p.X / Scale, p.Y / Scale);
        foreach (var (id, box, _) in Parts) if (box.Contains(p)) return id;
        return null;
    }

    // The gaps between buttons must receive the mouse too, so hover clears.
    protected override HitTestResult HitTestCore(PointHitTestParameters p) => new PointHitTestResult(this, p.HitPoint);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var h = Hit(e.GetPosition(this));
        Cursor = h is null ? null : Cursors.Hand;
        ToolTip = h is { } i ? Labels.Input(i, _family) : null;
        if (h != _hover) { _hover = h; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Hit(e.GetPosition(this)) is { } i) Picked?.Invoke(i); }
}

/// <summary>Stick position before and after the settings, with the deadzone drawn to scale.</summary>
public sealed class StickPlot : LiveView
{
    private double _x, _y;
    private StickSettings _s = new();

    public void Update(double x, double y, StickSettings s) { (_x, _y, _s) = (x, y, s); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        double r = Math.Min(ActualWidth, ActualHeight) / 2 - 6;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(Bg, new Pen(Line, 1.5), c, r, r);

        var zone = Fade(Raw, 0.16);
        if (_s.Shape == DeadzoneShape.Radial) dc.DrawEllipse(zone, null, c, r * _s.Deadzone, r * _s.Deadzone);
        else
        {
            dc.PushClip(new EllipseGeometry(c, r, r));
            double d = r * _s.Deadzone;
            dc.DrawRectangle(zone, null, new Rect(c.X - r, c.Y - d, 2 * r, 2 * d));
            dc.DrawRectangle(zone, null, new Rect(c.X - d, c.Y - r, 2 * d, 2 * r));
            dc.Pop();
        }
        if (_s.FullAt < 0.995)
            dc.DrawEllipse(null, new Pen(Muted, 1) { DashStyle = DashStyles.Dash }, c, r * _s.FullAt, r * _s.FullAt);
        var thin = new Pen(Line, 1);
        dc.DrawLine(thin, new Point(c.X - r, c.Y), new Point(c.X + r, c.Y));
        dc.DrawLine(thin, new Point(c.X, c.Y - r), new Point(c.X, c.Y + r));

        Point At(double x, double y)
        {
            double m = Math.Max(1, Math.Sqrt(x * x + y * y));
            return new Point(c.X + x / m * r, c.Y - y / m * r);
        }
        var (ox, oy) = MappingEngine.ShapeStick(_x, _y, _s);
        dc.DrawLine(new Pen(Out, 2), c, At(ox, oy));
        dc.DrawEllipse(Out, null, At(ox, oy), 6, 6);
        dc.DrawEllipse(null, new Pen(Raw, 2.5), At(_x, _y), 8, 8);
    }
}

/// <summary>Response curve of a trigger: pull across, output up, with the current pull marked.</summary>
public sealed class TriggerPlot : LiveView
{
    private double _v;
    private bool _on;
    private TriggerSettings _s = new();

    public void Update(double v, TriggerSettings s)
    {
        _on = MappingEngine.IsTriggerOn(v, s.ActivationPoint, _on);
        (_v, _s) = (v, s);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        const double pad = 8;
        double w = ActualWidth - 2 * pad, h = ActualHeight - 2 * pad;
        if (w <= 0 || h <= 0) return;
        Point P(double x, double y) => new(pad + x * w, pad + (1 - y) * h);

        dc.DrawRoundedRectangle(Bg, new Pen(Line, 1.5), new Rect(1, 1, ActualWidth - 2, ActualHeight - 2), 6, 6);
        if (!_s.Digital && _s.Deadzone > 0) dc.DrawRectangle(Fade(Raw, 0.16), null, new Rect(P(0, 1), P(_s.Deadzone, 0)));
        if (_v > 0) dc.DrawRectangle(Fade(Raw, 0.35), null, new Rect(P(0, 1), P(_v, 0)));

        var curve = new StreamGeometry();
        using (var g = curve.Open())
        {
            g.BeginFigure(P(0, 0), false, false);
            if (_s.Digital)
            {
                g.LineTo(P(_s.ActivationPoint, 0), true, false);
                g.LineTo(P(_s.ActivationPoint, 1), true, false);
                g.LineTo(P(1, 1), true, false);
            }
            else for (int i = 1; i <= 100; i++) g.LineTo(P(i / 100.0, MappingEngine.ShapeTrigger(i / 100.0, _s)), true, true);
        }
        dc.DrawGeometry(null, new Pen(Out, 2.5), curve);
        double y = _s.Digital ? (_on ? 1 : 0) : MappingEngine.ShapeTrigger(_v, _s);
        dc.DrawEllipse(Out, new Pen(Bg, 2), P(_v, y), 7, 7);
    }
}
