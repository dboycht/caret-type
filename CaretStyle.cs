using System;
using System.Drawing;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("CaretType")]
[assembly: System.Reflection.AssemblyProduct("CaretType")]
[assembly: System.Reflection.AssemblyCompany("Mizuki")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]

internal static class AppInfo
{
    internal const string Version = "1.0.2";
    internal const string WindowTitle = "CaretType " + Version;
    internal const string Author = "Mizuki";
    internal const string LicenseName = "CC BY-NC 4.0";
    internal const string RepoUrl = "https://github.com/dboycht/caret-type";
}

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

    internal static FlowLayoutPanel ButtonRow()
    {
        return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false };
    }
}

internal sealed class CaretButton : Button
{
    bool primary;

    internal CaretButton()
    {
        AutoSize = true;
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        Padding = new Padding(9, 4, 9, 4);
        RefreshColors();
    }

    internal void Configure(string text, bool isPrimary)
    {
        Text = text;
        primary = isPrimary;
        RefreshColors();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        RefreshColors();
    }

    void RefreshColors()
    {
        bool highlighted = primary && Enabled;
        BackColor = !Enabled ? Color.FromArgb(233, 237, 242) : highlighted ? CaretStyle.Accent : Color.White;
        ForeColor = !Enabled ? CaretStyle.Muted : highlighted ? Color.White : CaretStyle.Ink;
        FlatAppearance.BorderColor = highlighted ? CaretStyle.Accent : CaretStyle.Border;
        FlatAppearance.MouseOverBackColor = highlighted ? Color.FromArgb(0, 75, 150) : Color.FromArgb(225, 236, 248);
    }
}
