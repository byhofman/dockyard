using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Dockyard.Tray;

// The app icon's crane and container (branding/app-icon/icon.svg, 100x100 units) tinted by engine state, with a context badge, a green dot while running, a ring while busy and a down arrow for an update.
static class TrayIconRenderer
{
    const int Size = 64;
    static readonly Geometry Mark = Geometry.Parse(
        "F0 M31 22H69A3 3 0 0 1 69 28H31A3 3 0 0 1 31 22Z M48.7 28H51.3V39H48.7Z " +
        "M45.25 39H54.75A2.25 2.25 0 0 1 54.75 43.5H45.25A2.25 2.25 0 0 1 45.25 39Z " +
        "M30 46H70A4 4 0 0 1 74 50V69A4 4 0 0 1 70 73H30A4 4 0 0 1 26 69V50A4 4 0 0 1 30 46Z " +
        string.Concat(new[] { 35, 43, 51, 59, 67 }.Select(x => FormattableString.Invariant($"M{x - 1.2} 56A1.2 1.2 0 0 1 {x + 1.2} 56V67A1.2 1.2 0 0 1 {x - 1.2} 67Z "))));
    static readonly Matrix MarkToIcon =
        Matrix.CreateTranslation(-50, -47.5) * Matrix.CreateScale(Size / 54.0, Size / 54.0) * Matrix.CreateTranslation(Size / 2.0, Size / 2.0);
    static readonly Dictionary<TrayImage, WindowIcon> Cache = [];

    static readonly IBrush BadgeBrush = new SolidColorBrush(TrayColors.Badge);
    static readonly IBrush BadgeTextBrush = new SolidColorBrush(TrayColors.BadgeText);
    static readonly IBrush UpdateBrush = new SolidColorBrush(TrayColors.Update);
    static readonly IBrush RunningBrush = new SolidColorBrush(TrayColors.RunningDot);
    static readonly IPen BusyPen = new Pen(new SolidColorBrush(TrayColors.Busy), Size * 0.1);

    public static WindowIcon Render(TrayImage image)
    {
        if (Cache.TryGetValue(image, out var cached)) return cached;
        var icon = new WindowIcon(Draw(image));
        Cache[image] = icon;
        return icon;
    }

    internal static RenderTargetBitmap Draw(TrayImage image)
    {
        var (mark, badge, update) = (TrayColors.For(image.Level), image.Badge, image.Update);
        var running = image.Level == TrayLevel.Running;
        var busy = image.Level == TrayLevel.Busy;
        var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size), new Vector(96, 96));
        using (var ctx = bitmap.CreateDrawingContext())
        {
            var bounds = new Rect(0, 0, Size, Size);
            var d = Size * 0.56;
            var badgeRect = new Rect(Size - d, Size - d, d, d);
            var cutout = badgeRect.Inflate(Size / 16.0);
            var dot = Size * 0.36;
            var arrowSize = Size * 0.44;
            var arrowRect = new Rect(Size - arrowSize, 0, arrowSize, arrowSize);
            var runningRect = new Rect(0, Size - dot, dot, dot);

            Geometry clip = new RectangleGeometry(bounds);
            if (badge is not null) clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip, new EllipseGeometry(cutout));
            if (update) clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip, DownArrow(arrowRect.Inflate(Size / 16.0)));
            if (running || busy) clip = new CombinedGeometry(GeometryCombineMode.Exclude, clip, new EllipseGeometry(runningRect.Inflate(Size / 16.0)));
            using (ctx.PushGeometryClip(clip))
            using (ctx.PushTransform(MarkToIcon))
                ctx.DrawGeometry(new SolidColorBrush(mark), null, Mark);

            if (badge is not null)
            {
                ctx.DrawEllipse(BadgeBrush, null, badgeRect);
                var text = new FormattedText(badge, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), d * 0.78, BadgeTextBrush);
                ctx.DrawText(text, new Point(badgeRect.Center.X - text.Width / 2, badgeRect.Center.Y - text.Height / 2));
            }
            if (update) ctx.DrawGeometry(UpdateBrush, null, DownArrow(arrowRect));
            if (running) ctx.DrawEllipse(RunningBrush, null, runningRect);
            if (busy) ctx.DrawEllipse(null, BusyPen, runningRect.Deflate(BusyPen.Thickness / 2));
        }
        return bitmap;
    }

    // A shaft and a head pointing down, filling the box.
    static Geometry DownArrow(Rect r)
    {
        var shaft = r.Width * 0.38;
        var neck = r.Y + r.Height * 0.46;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(r.Center.X - shaft / 2, r.Y), true);
            c.LineTo(new Point(r.Center.X + shaft / 2, r.Y));
            c.LineTo(new Point(r.Center.X + shaft / 2, neck));
            c.LineTo(new Point(r.Right, neck));
            c.LineTo(new Point(r.Center.X, r.Bottom));
            c.LineTo(new Point(r.X, neck));
            c.LineTo(new Point(r.Center.X - shaft / 2, neck));
            c.EndFigure(true);
        }
        return g;
    }
}
