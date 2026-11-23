using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Agent.View.UserControls
{
    /// <summary>A Border with continuous-curvature corners for uniform radii and strokes.</summary>
    public sealed class SmoothBorder : Border
    {
        protected override void OnRender(DrawingContext drawingContext)
        {
            var radius = CornerRadius.TopLeft;
            var stroke = BorderThickness.Left;
            if (radius <= 0 || radius != CornerRadius.TopRight || radius != CornerRadius.BottomRight
                || radius != CornerRadius.BottomLeft || stroke != BorderThickness.Top
                || stroke != BorderThickness.Right || stroke != BorderThickness.Bottom)
            {
                base.OnRender(drawingContext);
                return;
            }

            var inset = BorderBrush != null ? stroke / 2 : 0;
            var width = RenderSize.Width - inset * 2;
            var height = RenderSize.Height - inset * 2;
            if (width <= 0 || height <= 0) return;

            var r = Math.Min(Math.Max(0, radius - inset), Math.Min(width, height) / 2);
            var left = inset;
            var right = inset + width;
            var top = inset;
            var bottom = inset + height;
            var path = new StreamGeometry();
            using (var ctx = path.Open())
            {
                ctx.BeginFigure(new Point(left + r, top), true, true);
                Corner(ctx, new Point(right - r, top), new Vector(1, 0), new Vector(0, 1), r);
                Corner(ctx, new Point(right, bottom - r), new Vector(0, 1), new Vector(-1, 0), r);
                Corner(ctx, new Point(left + r, bottom), new Vector(-1, 0), new Vector(0, -1), r);
                Corner(ctx, new Point(left, top + r), new Vector(0, -1), new Vector(1, 0), r);
            }
            path.Freeze();
            var pen = stroke > 0 && BorderBrush != null ? new Pen(BorderBrush, stroke) : null;
            drawingContext.DrawGeometry(Background, pen, path);
        }

        private static void Corner(StreamGeometryContext ctx, Point start, Vector axis, Vector normal, double r)
        {
            ctx.LineTo(start, true, false);
            // First and last pairs of handles are collinear with the straight sides,
            // giving zero curvature at both ends. Symmetry matches curvature at the split.
            ctx.BezierTo(start + axis * (r * .28), start + axis * (r * .56),
                start + axis * (r * .78) + normal * (r * .22), true, false);
            ctx.BezierTo(start + axis * r + normal * (r * .44), start + axis * r + normal * (r * .72),
                start + axis * r + normal * r, true, false);
        }
    }
}
