using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace AutoClicker.App.Controls;

/// <summary>Accent insertion line shown between timeline rows while dragging an action.</summary>
public sealed class InsertionAdorner : Adorner
{
    private readonly Brush _brush;
    private double _y;

    public InsertionAdorner(UIElement adornedElement, double y, Brush brush)
        : base(adornedElement)
    {
        _brush = brush;
        _y = y;
        IsHitTestVisible = false;
    }

    public void SetY(double y)
    {
        if (Math.Abs(_y - y) < 0.1)
        {
            return;
        }

        _y = y;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = AdornedElement.RenderSize.Width;
        var pen = new Pen(_brush, 2.0);
        var y = _y;
        drawingContext.DrawLine(pen, new Point(6, y), new Point(width - 6, y));
        drawingContext.DrawEllipse(_brush, null, new Point(7, y), 2.6, 2.6);
        drawingContext.DrawEllipse(_brush, null, new Point(width - 7, y), 2.6, 2.6);
    }
}
