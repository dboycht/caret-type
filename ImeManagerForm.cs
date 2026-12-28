using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class ImeManagerForm : Form
{
    readonly Label detail = new Label();
    readonly Label feedback = new Label();
    readonly CaretButton install = new CaretButton(), remove = new CaretButton(), close = new CaretButton();
    bool busy;

    internal ImeManagerForm(Icon icon)
    {
        Text = "CaretType 输入法管理";
        Icon = icon;
        CaretStyle.FormSurface(this);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(500, 305);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22),
            ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(CaretStyle.Label("Windows 输入法", true), 0, 0);
        detail.Dock = DockStyle.Fill;
        detail.ForeColor = CaretStyle.Muted;
        layout.Controls.Add(detail, 0, 1);
        feedback.Dock = DockStyle.Fill;
        layout.Controls.Add(feedback, 0, 2);
        var actions = CaretStyle.ButtonRow();
        install.Configure("安装输入法", true);
        remove.Configure("卸载输入法", false);
        close.Configure("关闭", false);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.AddRange(new Control[] { install, remove, close });
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);

        install.Click += async delegate { await Manage(true); };
        remove.Click += async delegate {
            if (MessageBox.Show(this, "卸载前请先用 Win+Space 切回原输入法，并关闭曾使用 CaretType 的目标应用。继续卸载？",
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                await Manage(false);
        };
        RefreshState();
    }

    void RefreshState()
    {
        ImeSetup.State state = ImeSetup.ReadState();
        bool canInstall = !state.HasRegistration && ImeSetup.HasPackage;
        install.Enabled = !busy && canInstall;
        remove.Enabled = !busy && (state.HasRegistration || state.HasManagedFile);
        remove.Text = state.HasRegistration ? "卸载输入法" : "清理组件文件";
        close.Enabled = !busy;
        if (state.Ready)
            detail.Text = "已注册。按 Win+Space 选择 CaretType。\n\n卸载前请切回原输入法。";
        else if (state.HasRegistration)
            detail.Text = "检测到不完整的 CaretType 注册。请先卸载，再重新安装。";
        else if (state.HasManagedFile)
            detail.Text = "输入法已注销，组件文件仍在。关闭曾使用 CaretType 的应用后，可以重新清理或安装。";
        else
            detail.Text = "点击「安装输入法」，允许 Windows 的管理员确认。安装后按 Win+Space 选择 CaretType。\n\n"
                + "Windows 10/11 x64，支持简体中文和英语（美国）输入配置。";
        if (!ImeSetup.HasPackage && !state.HasRegistration)
            detail.Text += "\n当前程序缺少安装资源，请使用完整构建。";
    }

    async Task Manage(bool installing)
    {
        busy = true;
        feedback.Text = "等待 Windows 确认并完成操作…";
        RefreshState();
        try
        {
            using (Process child = ImeSetup.StartElevated(installing))
            {
                if (child == null)
                {
                    feedback.Text = "Windows 未启动输入法管理进程。";
                    return;
                }
                int code = await Task.Run(() => { child.WaitForExit(); return child.ExitCode; });
                feedback.Text = Describe((ImeSetup.Result)code, installing);
            }
        }
        catch (Win32Exception ex)
        {
            feedback.Text = ex.NativeErrorCode == 1223 ? "已取消管理员确认。" : ex.Message;
        }
        catch (InvalidOperationException ex) { feedback.Text = ex.Message; }
        finally
        {
            busy = false;
            RefreshState();
        }
    }

    static string Describe(ImeSetup.Result result, bool installing)
    {
        switch (result)
        {
            case ImeSetup.Result.Success:
                return installing ? "安装完成。按 Win+Space 选择 CaretType。" : "输入法已卸载。";
            case ImeSetup.Result.AdministratorRequired: return "需要在 Windows 的提示中允许管理员操作。";
            case ImeSetup.Result.Busy: return "已有一个安装或卸载操作正在执行。";
            case ImeSetup.Result.AlreadyRegistered: return "CaretType 已注册。如需重装，请先卸载。";
            case ImeSetup.Result.PackageMissing: return "当前程序缺少输入法组件，请使用完整构建。";
            case ImeSetup.Result.RegisterFailed: return "Windows 注册输入法失败。请查看当前注册状态。";
            case ImeSetup.Result.UnregisterFailed: return "Windows 注销输入法失败。请切回原输入法并关闭相关应用后重试。";
            case ImeSetup.Result.FileInUse: return "组件文件正在使用。关闭曾使用 CaretType 的应用后重试。";
            case ImeSetup.Result.CleanupPending: return "输入法已注销。关闭相关应用后可清理剩余组件文件。";
            case ImeSetup.Result.AccessDenied: return "Windows 拒绝了配置目录或注册表操作。";
            default: return "操作未完成。Windows 进程退出码为 " + (int)result + "。";
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (busy) e.Cancel = true;
    }

    internal static void ShowAbout(Form owner)
    {
        using (var dialog = new Form())
        {
            dialog.Text = "关于 CaretType";
            dialog.Icon = owner.Icon;
            CaretStyle.FormSurface(dialog);
            dialog.StartPosition = FormStartPosition.CenterParent;
            dialog.FormBorderStyle = FormBorderStyle.FixedDialog;
            dialog.ShowInTaskbar = false;
            dialog.MaximizeBox = dialog.MinimizeBox = false;
            dialog.ClientSize = new Size(460, 360);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24, 20, 24, 20),
                ColumnCount = 1, RowCount = 8 };
            for (int i = 0; i < layout.RowCount; i++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lines = new string[] {
                "版本 " + AppInfo.Version, "作者 " + AppInfo.Author, "许可证 " + AppInfo.LicenseName,
                AppInfo.RepoUrl, "Windows x64 · 原型"
            };
            var heading = CaretStyle.Label("CaretType", true);
            heading.Margin = new Padding(0, 0, 0, 12);
            layout.Controls.Add(heading, 0, 0);
            for (int i = 0; i < lines.Length; i++) {
                var item = CaretStyle.Label(lines[i], false);
                item.Margin = new Padding(0, 0, 0, i == lines.Length - 1 ? 20 : 6);
                layout.Controls.Add(item, 0, i + 1);
            }
            var spacer = new Panel { Height = 8, Margin = new Padding(0) };
            layout.Controls.Add(spacer, 0, 6);
            var button = new CaretButton { DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            button.Configure("关闭", true);
            layout.Controls.Add(button, 0, 7);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = dialog.CancelButton = button;
            dialog.ShowDialog(owner);
        }
    }
}
