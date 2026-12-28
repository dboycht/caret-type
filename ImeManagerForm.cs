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
    TableLayoutPanel layout;
    FlowLayoutPanel actions;
    bool busy;

    internal ImeManagerForm(Icon icon)
    {
        Text = L10n.T("ManagerTitle");
        Icon = icon;
        CaretStyle.FormSurface(this);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ShowInTaskbar = false;
        MinimizeBox = MaximizeBox = false;
        ClientSize = new Size(500, 305);

        layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22),
            ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(CaretStyle.Label(L10n.T("ManagerHeading"), true), 0, 0);
        detail.Dock = DockStyle.Fill;
        detail.ForeColor = CaretStyle.Muted;
        layout.Controls.Add(detail, 0, 1);
        feedback.Dock = DockStyle.Fill;
        layout.Controls.Add(feedback, 0, 2);
        actions = CaretStyle.ButtonRow();
        install.Configure(L10n.T("InstallButton"), true);
        remove.Configure(L10n.T("RemoveButton"), false);
        close.Configure(L10n.T("CloseButton"), false);
        close.DialogResult = DialogResult.Cancel;
        CancelButton = close;
        actions.Controls.AddRange(new Control[] { install, remove, close });
        layout.Controls.Add(actions, 0, 3);
        Controls.Add(layout);

        install.Click += async delegate { await Manage(true); };
        remove.Click += async delegate {
            if (MessageBox.Show(this, L10n.T("UninstallConfirm"),
                Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
                await Manage(false);
        };
        RefreshState();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToContent();
    }

    void FitToContent()
    {
        if (layout == null || actions == null) return;
        layout.PerformLayout();
        int actionWidth = 0;
        foreach (Control action in actions.Controls)
            actionWidth += action.GetPreferredSize(Size.Empty).Width + action.Margin.Horizontal;
        int neededClientWidth = actionWidth + layout.Padding.Horizontal + 24;
        if (ClientSize.Width < Math.Max(600, neededClientWidth))
            ClientSize = new Size(Math.Max(600, neededClientWidth), ClientSize.Height);
    }

    void RefreshState()
    {
        ImeSetup.State state = ImeSetup.ReadState();
        bool canInstall = !state.HasRegistration && ImeSetup.HasPackage;
        install.Enabled = !busy && canInstall;
        remove.Enabled = !busy && (state.HasRegistration || state.HasManagedFile);
        remove.Text = state.HasRegistration ? L10n.T("RemoveButton") : L10n.T("CleanupButton");
        close.Enabled = !busy;
        if (state.Ready)
            detail.Text = L10n.T("ManagerReady");
        else if (state.HasRegistration)
            detail.Text = L10n.T("ManagerIncomplete");
        else if (state.HasManagedFile)
            detail.Text = L10n.T("ManagerManagedFile");
        else
            detail.Text = L10n.T("ManagerNotInstalled");
        if (!ImeSetup.HasPackage && !state.HasRegistration)
            detail.Text += L10n.T("ManagerNoPackageSuffix");
        FitToContent();
    }

    async Task Manage(bool installing)
    {
        busy = true;
        feedback.Text = L10n.T("WaitingWindows");
        RefreshState();
        try
        {
            using (Process child = ImeSetup.StartElevated(installing))
            {
                if (child == null)
                {
                    feedback.Text = L10n.T("NoSetupProcess");
                    return;
                }
                int code = await Task.Run(() => { child.WaitForExit(); return child.ExitCode; });
                feedback.Text = Describe((ImeSetup.Result)code, installing);
            }
        }
        catch (Win32Exception ex)
        {
            feedback.Text = ex.NativeErrorCode == 1223 ? L10n.T("UacCancelled") : ex.Message;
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
                return installing ? L10n.T("ResultSuccessInstall") : L10n.T("ResultSuccessUninstall");
            case ImeSetup.Result.AdministratorRequired: return L10n.T("ResultAdminRequired");
            case ImeSetup.Result.Busy: return L10n.T("ResultBusy");
            case ImeSetup.Result.AlreadyRegistered: return L10n.T("ResultAlreadyRegistered");
            case ImeSetup.Result.PackageMissing: return L10n.T("ResultPackageMissing");
            case ImeSetup.Result.RegisterFailed: return L10n.T("ResultRegisterFailed");
            case ImeSetup.Result.UnregisterFailed: return L10n.T("ResultUnregisterFailed");
            case ImeSetup.Result.FileInUse: return L10n.T("ResultFileInUse");
            case ImeSetup.Result.CleanupPending: return L10n.T("ResultCleanupPending");
            case ImeSetup.Result.AccessDenied: return L10n.T("ResultAccessDenied");
            default: return L10n.T("ResultUnknown", (int)result);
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
            dialog.Text = L10n.T("AboutTitle");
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
                L10n.T("AboutVersion", AppInfo.Version), L10n.T("AboutAuthor", AppInfo.Author),
                L10n.T("AboutLicense", AppInfo.LicenseName), AppInfo.RepoUrl, L10n.T("AboutPlatform")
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
            button.Configure(L10n.T("CloseButton"), true);
            layout.Controls.Add(button, 0, 7);
            dialog.Controls.Add(layout);
            dialog.AcceptButton = dialog.CancelButton = button;
            dialog.ShowDialog(owner);
        }
    }
}
