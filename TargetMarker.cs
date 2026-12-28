using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed class TargetMarker : Form
{
    Point center;

    public TargetMarker()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(40, 40);
        BackColor = Color.White;
        Opacity = 0.99;
        TopMost = true;
        DoubleBuffered = true;

        using (var ring = new GraphicsPath())
        using (var opening = new GraphicsPath())
        {
            ring.AddEllipse(5, 5, 30, 30);
            opening.AddEllipse(11, 11, 18, 18);
            var shape = new Region(ring);
            shape.Exclude(opening);
            shape.Union(new Rectangle(1, 18, 12, 5));
            shape.Union(new Rectangle(27, 18, 12, 5));
            shape.Union(new Rectangle(18, 1, 5, 12));
            shape.Union(new Rectangle(18, 27, 5, 12));
            Region = shape;
        }
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            const int TransparentStyle = 0x20;
            const int ToolWindow = 0x80;
            const int NoActivate = 0x08000000;
            var parameters = base.CreateParams;
            parameters.ExStyle |= TransparentStyle | ToolWindow | NoActivate;
            return parameters;
        }
    }

    internal void Place(Point point)
    {
        if (Visible && center == point) return;
        center = point;
        Location = new Point(point.X - ClientSize.Width / 2, point.Y - ClientSize.Height / 2);
        if (!Visible) Show();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int x = ClientSize.Width / 2, y = ClientSize.Height / 2;
        using (var outer = new Pen(Color.White, 5))
        using (var inner = new Pen(Color.FromArgb(0, 95, 184), 3))
        {
            DrawReticle(e.Graphics, outer, x, y);
            DrawReticle(e.Graphics, inner, x, y);
        }
    }

    static void DrawReticle(Graphics graphics, Pen pen, int x, int y)
    {
        graphics.DrawEllipse(pen, x - 12, y - 12, 24, 24);
        graphics.DrawLine(pen, x - 17, y, x - 7, y);
        graphics.DrawLine(pen, x + 7, y, x + 17, y);
        graphics.DrawLine(pen, x, y - 17, x, y - 7);
        graphics.DrawLine(pen, x, y + 7, x, y + 17);
    }
}
