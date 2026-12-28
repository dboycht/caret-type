using System.Drawing;
using System.Windows.Forms;

internal static class CaretStyle
{
    internal static readonly Color Background = Color.FromArgb(242, 245, 249);
    internal static readonly Color Ink = Color.FromArgb(28, 41, 58);
    internal static readonly Color Muted = Color.FromArgb(68, 85, 106);
    internal static readonly Color Accent = Color.FromArgb(0, 95, 184);
    internal static readonly Color Border = Color.FromArgb(201, 212, 225);
    internal static readonly Font Body = new Font("Segoe UI", 10);
    internal static readonly Font Heading = new Font("Segoe UI", 16, FontStyle.Bold);

    internal static void FormSurface(Form form)
    {
        form.Font = Body;
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.BackColor = Background;
        form.ForeColor = Ink;
    }

    internal static Label Label(string text, bool heading)
    {
        return new Label {
            Text = text, AutoSize = true, Anchor = AnchorStyles.Left,
            Font = heading ? Heading : Body, ForeColor = heading ? Ink : Muted
        };
    }

    internal static void Button(Button button, string text, bool primary)
    {
        button.Text = text;
        button.AutoSize = true;
        button.FlatStyle = FlatStyle.Flat;
        button.UseVisualStyleBackColor = false;
        button.Padding = new Padding(9, 4, 9, 4);
        button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(0, 75, 150) : Color.FromArgb(225, 236, 248);
        button.BackColor = primary ? Accent : Color.White;
        button.ForeColor = primary ? Color.White : Ink;
    }

    internal static FlowLayoutPanel ButtonRow()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
    }
}
