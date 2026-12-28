using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed class CaretType : Form
{
    const string MappingName = @"Local\CaretType.WinPrototype.Channel";
    const string MutexName = @"Local\CaretType.WinPrototype.Lock";
    const int ChannelSize = 256;
    const int Magic = 0x43545950;
    const int Idle = 0, Pending = 1, Applied = 2, Rejected = 3, Uncertain = 4;
    const int HotkeyId = 1;

    readonly TextBox text = new TextBox();
    readonly Label status = new Label();
    readonly Label imeStatus = CaretStyle.Label("", false);
    readonly Label inputLabel = CaretStyle.Label("", false);
    readonly Label intervalLabel = CaretStyle.Label("", false);
    readonly Label intervalTail = CaretStyle.Label("", false);
    readonly CaretButton pick = new CaretButton(), start = new CaretButton(), pause = new CaretButton();
    readonly CaretButton ime = new CaretButton(), about = new CaretButton(), topmost = new CaretButton();
    readonly ComboBox language = new ComboBox();
    readonly NumericUpDown speed = new NumericUpDown();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly TargetMarker marker = new TargetMarker();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Mutex gate;
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor channel;
    InputMethodSwitcher inputMethodSwitcher;
    InputMethodProfile previousInputMethod;
    TableLayoutPanel contentLayout;
    Control headerRow, inputMethodRow, actionRow;

    List<string> parts, prepared;
    long focusAfter, activationDeadline, sentAt, nextAt;
    int offset, pendingUnits, sequence, run = Guid.NewGuid().GetHashCode();
    bool dragging, running, focusing, awaitingActivation, pauseRequested, registered, loadingLanguage, inputMethodSwitched;
    string pauseReason;
    Point relativePoint;
    IntPtr window, focus;
    uint process;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && (args[0] == ImeSetup.InstallArgument || args[0] == ImeSetup.UninstallArgument))
            return (int)ImeSetup.RunElevated(args[0] == ImeSetup.InstallArgument);
        L10n.Initialize();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (ImeSetup.IsElevated())
        {
            MessageBox.Show(L10n.T("ElevatedWarning"), AppInfo.WindowTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
        try
        {
            Application.Run(args.Length == 1 && args[0] == "--test" ? MakeTestWindow() : new CaretType());
            return 0;
        }
        catch (IOException ex)
        {
            MessageBox.Show(L10n.T("AnotherInstance") + ex.Message, AppInfo.WindowTitle);
            return 1;
        }
    }

    sealed class NoPasteTextBox : TextBox
    {
        public Action PasteBlocked;

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V) || keyData == (Keys.Shift | Keys.Insert))
            {
                PasteBlocked();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0302)
            {
                PasteBlocked();
                return;
            }
            base.WndProc(ref message);
        }
    }

    static Form MakeTestWindow()
    {
        var form = new Form { Text = L10n.T("TestTitle") + " " + AppInfo.Version, ClientSize = new Size(500, 300),
            Font = new Font("Segoe UI", 10), Padding = new Padding(14) };
        var footer = new Label { Text = L10n.T("TestFooter"), Dock = DockStyle.Bottom, Height = 40 };
        var field = new NoPasteTextBox { Multiline = true, AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        field.PasteBlocked = delegate { footer.Text = L10n.T("TestPasteBlocked"); };
        var menu = new ContextMenuStrip();
        menu.Items.Add(L10n.T("Cut"), null, delegate { field.Cut(); });
        menu.Items.Add(L10n.T("Copy"), null, delegate { field.Copy(); });
        menu.Items.Add(L10n.T("Paste"), null, delegate { field.PasteBlocked(); });
        menu.Items.Add(L10n.T("SelectAll"), null, delegate { field.SelectAll(); });
        field.ContextMenuStrip = menu;
        form.Disposed += delegate { menu.Dispose(); };
        field.TextChanged += delegate { footer.Text = L10n.T("TextReceived", field.TextLength); };
        form.Controls.Add(field);
        form.Controls.Add(footer);
        return form;
    }

    CaretType()
    {
        gate = new Mutex(false, MutexName);
        mapping = MemoryMappedFile.CreateNew(MappingName, ChannelSize, MemoryMappedFileAccess.ReadWrite);
        channel = mapping.CreateViewAccessor();
        channel.Write(0, Magic);

        Text = AppInfo.WindowTitle;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        CaretStyle.FormSurface(this);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(560, 430);
        ClientSize = new Size(680, 545);
        TopMost = AppSettings.ReadTopMost();

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(21, 12, 21, 12),
            ColumnCount = 1, RowCount = 6 };
        contentLayout = layout;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        headerRow = BuildHeader();
        layout.Controls.Add(headerRow, 0, 0);

        var inputMethod = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, Padding = new Padding(8, 6, 5, 6) };
        inputMethod.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputMethod.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inputMethod.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inputMethod.Controls.Add(imeStatus, 0, 0);
        inputMethodRow = inputMethod;
        ime.Anchor = AnchorStyles.Right;
        inputMethod.Controls.Add(ime, 1, 0);
        layout.Controls.Add(inputMethod, 0, 1);

        layout.Controls.Add(inputLabel, 0, 2);

        text.Dock = DockStyle.Fill;
        text.Margin = new Padding(3, 1, 3, 8);
        text.Multiline = true;
        text.AcceptsReturn = true;
        text.ScrollBars = ScrollBars.Vertical;
        text.BorderStyle = BorderStyle.FixedSingle;
        text.BackColor = Color.White;
        text.ForeColor = CaretStyle.Ink;
        layout.Controls.Add(text, 0, 3);
        actionRow = BuildActions();
        layout.Controls.Add(actionRow, 0, 4);
        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.Padding = new Padding(8, 0, 4, 0);
        status.BackColor = Color.FromArgb(228, 236, 246);
        status.ForeColor = CaretStyle.Ink;
        layout.Controls.Add(status, 0, 5);
        Controls.Add(layout);

        ime.Click += delegate {
            using (var dialog = new ImeManagerForm(Icon)) dialog.ShowDialog(this);
            RefreshImeStatus();
        };
        about.Click += delegate { ImeManagerForm.ShowAbout(this); };
        topmost.Click += delegate { ToggleTopMost(); };
        pick.MouseDown += BeginPick;
        pick.MouseUp += FinishPick;
        pick.MouseCaptureChanged += delegate {
            if (!dragging || pick.Capture || IsDisposed || Disposing) return;
            BeginInvoke((Action)delegate {
                if (!dragging || pick.Capture) return;
                if ((Control.MouseButtons & MouseButtons.Left) == 0)
                    SaveTarget(Cursor.Position);
                else
                    CancelPick();
            });
        };
        start.Click += delegate { StartOrResume(); };
        pause.Click += delegate { RequestPause(L10n.T("StatusPaused")); };
        timer.Interval = 10;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        RefreshImeStatus();
        ApplyLanguage();
        DpiChangedAfterParent += delegate { FitToContent(); };
        UpdateButtons();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitToContent();
    }

    void FitToContent()
    {
        if (contentLayout == null) return;
        contentLayout.PerformLayout();
        int contentWidth = inputLabel.GetPreferredSize(Size.Empty).Width;
        contentWidth = Math.Max(contentWidth, headerRow.PreferredSize.Width + headerRow.Margin.Horizontal);
        contentWidth = Math.Max(contentWidth, inputMethodRow.PreferredSize.Width + inputMethodRow.Margin.Horizontal);
        contentWidth = Math.Max(contentWidth, actionRow.PreferredSize.Width + actionRow.Margin.Horizontal);
        int neededClientWidth = contentWidth + contentLayout.Padding.Horizontal + 6;
        if (ClientSize.Width < neededClientWidth)
            ClientSize = new Size(neededClientWidth, ClientSize.Height);
        MinimumSize = SizeFromClientSize(new Size(Math.Max(680, neededClientWidth), ClientSize.Height));
    }

    bool EnsureCaretTypeInput()
    {
        if (inputMethodSwitcher == null)
        {
            try { inputMethodSwitcher = new InputMethodSwitcher(); }
            catch (Exception) { return false; }
        }
        try
        {
            InputMethodProfile previous;
            bool changed;
            int error;
            if (!inputMethodSwitcher.TryActivateCaretType(out previous, out changed, out error))
                return false;
            if (changed)
            {
                previousInputMethod = previous;
                inputMethodSwitched = true;
            }
            return true;
        }
        catch (Exception) { return false; }
    }

    bool RestoreInputMethod()
    {
        if (!inputMethodSwitched || inputMethodSwitcher == null)
        {
            inputMethodSwitched = false;
            return true;
        }
        int error = unchecked((int)0x80004005);
        try
        {
            error = inputMethodSwitcher.Restore(previousInputMethod);
            if (error != 0)
            {
                Thread.Sleep(80);
                error = inputMethodSwitcher.Restore(previousInputMethod);
            }
        }
        catch (Exception) { }
        inputMethodSwitched = false;
        return error == 0;
    }

    Control BuildHeader()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 43));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Bitmap appImage = Icon.ToBitmap();
        var logo = new PictureBox { Image = appImage, Size = new Size(34, 34),
            Anchor = AnchorStyles.Left, SizeMode = PictureBoxSizeMode.Zoom };
        logo.Disposed += delegate { appImage.Dispose(); };
        header.Controls.Add(logo, 0, 0);
        header.Controls.Add(CaretStyle.Label("CaretType", true), 1, 0);
        language.DropDownStyle = ComboBoxStyle.DropDownList;
        language.FlatStyle = FlatStyle.Flat;
        language.Font = CaretStyle.Body;
        language.ForeColor = CaretStyle.Ink;
        language.BackColor = Color.White;
        language.Width = 170;
        language.Margin = new Padding(0, 0, 10, 0);
        language.Anchor = AnchorStyles.Right;
        language.SelectedIndexChanged += delegate {
            if (loadingLanguage) return;
            L10n.SetLanguage((AppLanguage)language.SelectedIndex);
            ApplyLanguage();
        };
        header.Controls.Add(language, 2, 0);
        topmost.Anchor = AnchorStyles.Right;
        topmost.Margin = new Padding(0, 0, 10, 0);
        header.Controls.Add(topmost, 3, 0);
        about.Configure(L10n.T("AboutButton"), false);
        about.Anchor = AnchorStyles.Right;
        header.Controls.Add(about, 4, 0);
        return header;
    }

    Control BuildActions()
    {
        var controls = CaretStyle.ButtonRow();
        pick.Configure(L10n.T("PickButton"), false);
        start.Configure(L10n.T("StartButton"), true);
        pause.Configure(L10n.T("PauseButton"), false);
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1 };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        controls.Controls.AddRange(new Control[] { pick, start, pause });
        row.Controls.Add(controls, 0, 0);
        var interval = CaretStyle.ButtonRow();
        interval.Anchor = AnchorStyles.Right;
        speed.Minimum = 0;
        speed.Maximum = 1000;
        speed.Increment = 5;
        speed.Value = 15;
        speed.Width = 63;
        speed.AccessibleName = L10n.T("IntervalAccessible");
        intervalLabel.Text = L10n.T("IntervalLabel");
        intervalTail.Text = L10n.T("IntervalTail");
        interval.Controls.AddRange(new Control[] {
            intervalLabel, speed, intervalTail
        });
        row.Controls.Add(interval, 1, 0);
        return row;
    }

    void RefreshImeStatus()
    {
        ImeSetup.State state = ImeSetup.ReadState();
        UpdateImeStateText(state);
        status.Text = state.Ready ? L10n.T("StatusReady") : L10n.T("StatusInstallFirst");
    }

    void UpdateImeStateText(ImeSetup.State state)
    {
        imeStatus.Text = state.Ready ? L10n.T("ImeReady") :
            state.HasRegistration ? L10n.T("ImeIncomplete") :
            state.HasManagedFile ? L10n.T("ImeUnregistered") : L10n.T("ImeNotInstalled");
        ime.Configure(state.HasRegistration || state.HasManagedFile ? L10n.T("ManageButton") : L10n.T("InstallButton"), !state.Ready);
    }

    void ApplyLanguage()
    {
        loadingLanguage = true;
        try
        {
            language.Items.Clear();
            language.Items.Add(L10n.T("LanguageSystem"));
            language.Items.Add("简体中文");
            language.Items.Add("English");
            language.Items.Add("日本語");
            int widestItem = 0;
            foreach (object item in language.Items)
                widestItem = Math.Max(widestItem, TextRenderer.MeasureText(item.ToString(), language.Font).Width);
            language.Width = Math.Max(170, widestItem + 32);
            language.SelectedIndex = (int)L10n.Setting;
            language.AccessibleName = L10n.T("LanguageLabel");
        }
        finally { loadingLanguage = false; }
        inputLabel.Text = L10n.T("InputTextLabel");
        text.AccessibleName = L10n.T("InputTextLabel");
        pick.Configure(L10n.T("PickButton"), false);
        pause.Configure(L10n.T("PauseButton"), false);
        about.Configure(L10n.T("AboutButton"), false);
        intervalLabel.Text = L10n.T("IntervalLabel");
        intervalTail.Text = L10n.T("IntervalTail");
        speed.AccessibleName = L10n.T("IntervalAccessible");
        UpdateTopMostButton();
        ImeSetup.State state = ImeSetup.ReadState();
        UpdateImeStateText(state);
        if (!running && !focusing && !dragging && parts == null)
            status.Text = state.Ready ? L10n.T("StatusReady") : L10n.T("StatusInstallFirst");
        FitToContent();
        UpdateButtons();
    }

    void UpdateTopMostButton()
    {
        topmost.Configure(TopMost ? L10n.T("TopMostOn") : L10n.T("TopMostOff"), TopMost);
    }

    void ToggleTopMost()
    {
        TopMost = !TopMost;
        AppSettings.WriteTopMost(TopMost);
        UpdateTopMostButton();
        FitToContent();
    }

    void UpdateButtons()
    {
        pick.Enabled = !running && !focusing;
        start.Enabled = pick.Enabled && !dragging && window != IntPtr.Zero;
        start.Text = parts == null ? L10n.T("StartButton") : L10n.T("ResumeButton");
        pause.Enabled = running || focusing;
        ime.Enabled = about.Enabled = !running && !focusing && !dragging;
        text.ReadOnly = running || focusing || parts != null;
    }

    void BeginPick(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        marker.Hide();
        dragging = true;
        pick.Capture = true;
        pick.Cursor = Cursor.Current = Cursors.Cross;
        status.Text = L10n.T("StatusReleaseToPick");
        UpdateButtons();
    }

    void FinishPick(object sender, MouseEventArgs e)
    {
        if (dragging && e.Button == MouseButtons.Left) SaveTarget(Cursor.Position);
    }

    void EndPick()
    {
        dragging = false;
        pick.Capture = false;
        pick.Cursor = Cursor.Current = Cursors.Default;
    }

    void CancelPick()
    {
        EndPick();
        status.Text = L10n.T("StatusPickCancelled");
        UpdateButtons();
    }

    void SaveTarget(Point cursor)
    {
        EndPick();
        IntPtr candidate = Root(Native.WindowFromPoint(cursor));
        uint candidateProcess;
        Native.GetWindowThreadProcessId(candidate, out candidateProcess);
        var point = cursor;
        if (candidate != IntPtr.Zero && candidateProcess != Native.GetCurrentProcessId()
            && Native.ScreenToClient(candidate, ref point))
        {
            window = candidate;
            process = candidateProcess;
            relativePoint = point;
            parts = null;
            status.Text = L10n.T("StatusTargetMarked");
            marker.Place(cursor);
        }
        else
        {
            status.Text = L10n.T("StatusPickExternal");
        }
        UpdateButtons();
    }

    void RefreshMarker()
    {
        if (dragging) return;
        Point point = relativePoint;
        if (!running && !focusing && Visible && WindowState != FormWindowState.Minimized
            && window != IntPtr.Zero && Native.ClientToScreen(window, ref point)
            && Root(Native.WindowFromPoint(point)) == window)
            marker.Place(point);
        else
            marker.Hide();
    }

    void StartOrResume()
    {
        if (text.TextLength == 0)
        {
            status.Text = L10n.T("StatusFillText");
            return;
        }
        List<string> fresh = null;
        if (parts == null)
        {
            try { fresh = SendText.Split(text.Text); }
            catch (ArgumentException ex)
            {
                status.Text = ex.Message;
                return;
            }
        }
        if (!TargetWindowExists())
        {
            status.Text = L10n.T("StatusTargetClosed");
            return;
        }
        if (!Native.RegisterHotKey(Handle, HotkeyId, 0x4000, 0x1B))
        {
            status.Text = L10n.T("StatusEscHotkeyFailed");
            return;
        }
        registered = true;
        marker.Hide();
        if (!Native.SetForegroundWindow(window) && Native.GetForegroundWindow() != window)
        {
            End(L10n.T("StatusActivateFailed"), false);
            return;
        }
        focusing = true;
        awaitingActivation = true;
        prepared = fresh;
        long now = clock.ElapsedMilliseconds;
        focusAfter = now + 50;
        activationDeadline = now + 800;
        status.Text = L10n.T("StatusWaitingActivation");
        UpdateButtons();
    }

    bool TargetWindowExists()
    {
        uint currentProcess;
        return Native.GetWindowThreadProcessId(window, out currentProcess) != 0 && currentProcess == process;
    }

    void AdvanceFocus(long now)
    {
        if (awaitingActivation)
        {
            if (!TargetWindowExists() || (now >= activationDeadline && Native.GetForegroundWindow() != window))
            {
                End(L10n.T("StatusNotActivated"), false);
                return;
            }
            if (Native.GetForegroundWindow() != window) return;
            if (parts == null && !ClickTarget()) return;
            awaitingActivation = false;
            focusAfter = now + 150;
            status.Text = L10n.T("StatusConfirmingFocus");
            return;
        }
        IntPtr found = FocusAt(window);
        if (found == IntPtr.Zero || (parts != null && found != focus))
        {
            End(L10n.T("StatusFocusFailed"), false);
            return;
        }
        if (parts == null)
        {
            parts = prepared;
            prepared = null;
            offset = 0;
            run++;
            focus = found;
        }
        if (!EnsureCaretTypeInput())
        {
            End(L10n.T("StatusAutoSwitchFailed", Progress()), false);
            return;
        }
        running = true;
        focusing = false;
        nextAt = now + (inputMethodSwitched ? 120 : 0);
        UpdateButtons();
    }

    bool ClickTarget()
    {
        Point point = relativePoint;
        if (!Native.ClientToScreen(window, ref point) || Root(Native.WindowFromPoint(point)) != window)
        {
            End(L10n.T("StatusPointBlocked"), false);
            return false;
        }
        if (!Native.SetCursorPos(point.X, point.Y) || Cursor.Position != point)
        {
            End(L10n.T("StatusCursorFailed"), false);
            return false;
        }
        if (Native.GetForegroundWindow() != window || Root(Native.WindowFromPoint(point)) != window)
        {
            End(L10n.T("StatusTargetChanged"), false);
            return false;
        }
        uint sent = Native.Click();
        if (sent != 2)
        {
            End(L10n.T("StatusClickRejected", sent), false);
            return false;
        }
        return true;
    }

    void Tick()
    {
        long now = clock.ElapsedMilliseconds;
        if (dragging)
        {
            if ((Control.MouseButtons & MouseButtons.Left) == 0)
                SaveTarget(Cursor.Position);
            else
                Cursor.Current = Cursors.Cross;
            return;
        }
        RefreshMarker();
        if (focusing && now >= focusAfter) AdvanceFocus(now);
        if (!running) return;
        if (FocusAt(window) != focus && !pauseRequested)
            RequestPause(L10n.T("StatusFocusChangedPaused"));

        bool locked;
        try { locked = gate.WaitOne(0); }
        catch (AbandonedMutexException)
        {
            channel.Write(4, Idle);
            gate.ReleaseMutex();
            End(L10n.T("StatusDisconnected"), true);
            return;
        }
        if (!locked) return;
        try
        {
            int state = channel.ReadInt32(4);
            if (state == Applied)
            {
                offset += pendingUnits;
                channel.Write(4, Idle);
                state = Idle;
                nextAt = now + (int)speed.Value;
            }
            if (state == Rejected || state == Uncertain)
            {
                int error = channel.ReadInt32(20);
                channel.Write(4, Idle);
                End(state == Uncertain ? L10n.T("StatusUncertain") : L10n.T("StatusRejected", error.ToString("X8")), true);
                return;
            }
            if (offset == parts.Count || pauseRequested || (state == Pending && now - sentAt >= 3500))
            {
                channel.Write(4, Idle);
                if (offset == parts.Count) End(L10n.T("StatusComplete", offset), true);
                else if (pauseRequested) End(pauseReason + Progress(), false);
                else End(L10n.T("StatusUnconfirmed", Progress()), false);
                return;
            }
            if (state == Idle && now >= nextAt)
            {
                string part = SendText.NextBatch(parts, offset, speed.Value == 0, out pendingUnits);
                byte[] bytes = Encoding.Unicode.GetBytes(part);
                channel.Write(8, run);
                channel.Write(12, ++sequence);
                channel.Write(16, part.Length);
                channel.Write(24, window.ToInt64());
                channel.Write(32, focus.ToInt64());
                channel.WriteArray(40, bytes, 0, bytes.Length);
                channel.Write(4, Pending);
                sentAt = now;
                status.Text = L10n.T("StatusTyping", Progress());
            }
        }
        finally { gate.ReleaseMutex(); }
    }

    string Progress() { return "  " + offset + " / " + parts.Count; }

    void RequestPause(string reason)
    {
        if (focusing) End(reason, false);
        else if (running && !pauseRequested)
        {
            pauseRequested = true;
            pauseReason = reason;
        }
    }

    void End(string message, bool discard)
    {
        if (registered)
        {
            Native.UnregisterHotKey(Handle, HotkeyId);
            registered = false;
        }
        running = focusing = awaitingActivation = pauseRequested = false;
        prepared = null;
        if (discard) parts = null;
        status.Text = RestoreInputMethod() ? message : L10n.T("StatusRestoreFailed");
        UpdateButtons();
    }

    static IntPtr Root(IntPtr handle) { return Native.GetAncestor(handle, 2); }

    static IntPtr FocusAt(IntPtr wanted)
    {
        if (Native.GetForegroundWindow() != wanted) return IntPtr.Zero;
        uint processId;
        uint threadId = Native.GetWindowThreadProcessId(wanted, out processId);
        var state = new Native.GuiThreadInfo();
        state.Size = Marshal.SizeOf(state);
        if (threadId == 0 || !Native.GetGUIThreadInfo(threadId, ref state) || Root(state.Focus) != wanted)
            return IntPtr.Zero;
        return state.Focus;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312 && message.WParam.ToInt32() == HotkeyId)
            RequestPause(L10n.T("StatusPaused"));
        base.WndProc(ref message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (dragging) EndPick();
        if (focusing || running)
        {
            RequestPause(L10n.T("StatusPauseRequested"));
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        RestoreInputMethod();
        timer.Dispose();
        marker.Dispose();
        channel.Dispose();
        mapping.Dispose();
        gate.Dispose();
        base.OnFormClosed(e);
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct GuiThreadInfo
        {
            public int Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInput
        {
            public int X, Y, Data, Flags, Time;
            public UIntPtr Extra;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Input { public int Type; public MouseInput Mouse; }

        public static uint Click()
        {
            var input = new[] {
                new Input { Mouse = new MouseInput { Flags = 2 } },
                new Input { Mouse = new MouseInput { Flags = 4 } }
            };
            return SendInput(2, input, Marshal.SizeOf(typeof(Input)));
        }
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
        [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    }
}
