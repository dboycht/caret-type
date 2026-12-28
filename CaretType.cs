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
    readonly CaretButton pick = new CaretButton(), start = new CaretButton(), pause = new CaretButton();
    readonly CaretButton ime = new CaretButton(), about = new CaretButton();
    readonly NumericUpDown speed = new NumericUpDown();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    readonly TargetMarker marker = new TargetMarker();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Mutex gate;
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor channel;

    List<string> parts, prepared;
    long focusAfter, activationDeadline, sentAt, nextAt;
    int offset, pendingUnits, sequence, run = Guid.NewGuid().GetHashCode();
    bool dragging, running, focusing, awaitingActivation, pauseRequested, registered;
    string pauseReason;
    Point relativePoint;
    IntPtr window, focus;
    uint process;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && (args[0] == ImeSetup.InstallArgument || args[0] == ImeSetup.UninstallArgument))
            return (int)ImeSetup.RunElevated(args[0] == ImeSetup.InstallArgument);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            Application.Run(args.Length == 1 && args[0] == "--test" ? MakeTestWindow() : new CaretType());
            return 0;
        }
        catch (IOException ex)
        {
            MessageBox.Show("请关闭其他 CaretType 实例后重试。\n" + ex.Message, "CaretType");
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
        var form = new Form { Text = "CaretType - native paste test", ClientSize = new Size(500, 300),
            Font = new Font("Segoe UI", 10), Padding = new Padding(14) };
        var footer = new Label { Text = "Type, use an IME, or try to paste.", Dock = DockStyle.Bottom, Height = 40 };
        var field = new NoPasteTextBox { Multiline = true, AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
        field.PasteBlocked = delegate { footer.Text = "Paste blocked."; };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Cut", null, delegate { field.Cut(); });
        menu.Items.Add("Copy", null, delegate { field.Copy(); });
        menu.Items.Add("Paste", null, delegate { field.PasteBlocked(); });
        menu.Items.Add("Select all", null, delegate { field.SelectAll(); });
        field.ContextMenuStrip = menu;
        form.Disposed += delegate { menu.Dispose(); };
        field.TextChanged += delegate { footer.Text = "Text received: " + field.TextLength + " UTF-16 units."; };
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

        Text = "CaretType";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        CaretStyle.FormSurface(this);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(560, 430);
        ClientSize = new Size(680, 545);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(21, 12, 21, 12),
            ColumnCount = 1, RowCount = 7 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        layout.Controls.Add(BuildHeader(), 0, 0);

        var inputMethod = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, Padding = new Padding(8, 6, 5, 6) };
        inputMethod.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputMethod.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inputMethod.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inputMethod.Controls.Add(imeStatus, 0, 0);
        ime.Anchor = AnchorStyles.Right;
        inputMethod.Controls.Add(ime, 1, 0);
        layout.Controls.Add(inputMethod, 0, 1);

        // 临时妥协提示：本软件窗口内 Win+Space 快捷键切换失效，引导去目标窗口切换，待后续根治。
        const string imeSwitchHintText = "请将光标切换到目标文本框窗口并使用Win+Space进行输入法切换，不要在本软件内进行切换";
        var hint = CaretStyle.Label(imeSwitchHintText, false);
        hint.Margin = new Padding(4, 2, 0, 4);
        layout.Controls.Add(hint, 0, 2);

        var label = CaretStyle.Label("待输入文本", false);
        layout.Controls.Add(label, 0, 3);

        text.Dock = DockStyle.Fill;
        text.Margin = new Padding(3, 1, 3, 8);
        text.Multiline = true;
        text.AcceptsReturn = true;
        text.ScrollBars = ScrollBars.Vertical;
        text.BorderStyle = BorderStyle.FixedSingle;
        text.BackColor = Color.White;
        text.ForeColor = CaretStyle.Ink;
        text.AccessibleName = "待输入文本";
        layout.Controls.Add(text, 0, 4);
        layout.Controls.Add(BuildActions(), 0, 5);
        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.Padding = new Padding(8, 0, 4, 0);
        status.BackColor = Color.FromArgb(228, 236, 246);
        status.ForeColor = CaretStyle.Ink;
        layout.Controls.Add(status, 0, 6);
        Controls.Add(layout);

        ime.Click += delegate {
            using (var dialog = new ImeManagerForm(Icon)) dialog.ShowDialog(this);
            RefreshImeStatus();
        };
        about.Click += delegate { ImeManagerForm.ShowAbout(this); };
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
        pause.Click += delegate { RequestPause("已暂停。"); };
        timer.Interval = 10;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        RefreshImeStatus();
        int hintNeededW = hint.GetPreferredSize(Size.Empty).Width + layout.Padding.Horizontal + 12;
        if (ClientSize.Width < hintNeededW) ClientSize = new Size(hintNeededW, ClientSize.Height);
        ApplyMinimumSize();
        DpiChangedAfterParent += delegate { ApplyMinimumSize(); };
        UpdateButtons();
    }

    void ApplyMinimumSize()
    {
        MinimumSize = SizeFromClientSize(ClientSize);
    }

    Control BuildHeader()
    {
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1 };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 43));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Bitmap appImage = Icon.ToBitmap();
        var logo = new PictureBox { Image = appImage, Size = new Size(34, 34),
            Anchor = AnchorStyles.Left, SizeMode = PictureBoxSizeMode.Zoom };
        logo.Disposed += delegate { appImage.Dispose(); };
        header.Controls.Add(logo, 0, 0);
        header.Controls.Add(CaretStyle.Label("CaretType", true), 1, 0);
        about.Configure("关于", false);
        about.Anchor = AnchorStyles.Right;
        header.Controls.Add(about, 2, 0);
        return header;
    }

    Control BuildActions()
    {
        var controls = CaretStyle.ButtonRow();
        pick.Configure("拖动定位", false);
        start.Configure("开始", true);
        pause.Configure("暂停", false);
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
        speed.AccessibleName = "输入间隔，毫秒";
        interval.Controls.AddRange(new Control[] {
            CaretStyle.Label("间隔", false), speed, CaretStyle.Label("ms · 0 为快速", false)
        });
        row.Controls.Add(interval, 1, 0);
        return row;
    }

    void RefreshImeStatus()
    {
        ImeSetup.State state = ImeSetup.ReadState();
        imeStatus.Text = state.Ready ? "Windows 输入法已注册" :
            state.HasRegistration ? "Windows 输入法注册不完整" :
            state.HasManagedFile ? "Windows 输入法已注销，组件待清理" : "Windows 输入法未安装";
        ime.Configure(state.HasRegistration || state.HasManagedFile ? "管理输入法" : "安装输入法", !state.Ready);
        status.Text = state.Ready ? "按住「拖动定位」，在目标输入位置松开。" : "安装 CaretType 输入法后，按 Win+Space 选择它。";
    }

    void UpdateButtons()
    {
        pick.Enabled = !running && !focusing;
        start.Enabled = pick.Enabled && !dragging && window != IntPtr.Zero;
        start.Text = parts == null ? "开始" : "继续";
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
        status.Text = "在目标输入位置松开鼠标。";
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
        status.Text = "已取消拖动。";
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
            status.Text = "已标记目标。点击「开始」定位并输入。";
            marker.Place(cursor);
        }
        else
        {
            status.Text = "请将准星拖到外部应用的输入框。";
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
            status.Text = "请先填写待输入文本。";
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
            status.Text = "目标窗口已关闭。请重新拖动定位。";
            return;
        }
        if (!Native.RegisterHotKey(Handle, HotkeyId, 0x4000, 0x1B))
        {
            status.Text = "无法注册 Esc 暂停。请关闭占用该热键的应用后重试。";
            return;
        }
        registered = true;
        marker.Hide();
        if (!Native.SetForegroundWindow(window) && Native.GetForegroundWindow() != window)
        {
            End("Windows 未激活目标窗口。请将目标窗口显示出来后重试。", false);
            return;
        }
        focusing = true;
        awaitingActivation = true;
        prepared = fresh;
        long now = clock.ElapsedMilliseconds;
        focusAfter = now + 50;
        activationDeadline = now + 800;
        status.Text = "正在等待目标窗口切到前台…";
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
                End("目标窗口未切到前台。请将它显示出来后重试。", false);
                return;
            }
            if (Native.GetForegroundWindow() != window) return;
            if (parts == null && !ClickTarget()) return;
            awaitingActivation = false;
            focusAfter = now + 150;
            status.Text = "正在确认输入焦点…";
            return;
        }
        IntPtr found = FocusAt(window);
        if (found == IntPtr.Zero || (parts != null && found != focus))
        {
            End("无法确认输入焦点。请重新选择输入位置后重试。", false);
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
        running = true;
        focusing = false;
        nextAt = now;
        UpdateButtons();
    }

    bool ClickTarget()
    {
        Point point = relativePoint;
        if (!Native.ClientToScreen(window, ref point) || Root(Native.WindowFromPoint(point)) != window)
        {
            End("落点被遮挡或已移出目标窗口。请重新拖动定位。", false);
            return false;
        }
        if (!Native.SetCursorPos(point.X, point.Y) || Cursor.Position != point)
        {
            End("鼠标无法移到落点。请将目标窗口显示出来后重试。", false);
            return false;
        }
        if (Native.GetForegroundWindow() != window || Root(Native.WindowFromPoint(point)) != window)
        {
            End("点击前目标窗口发生变化。请将它显示出来后重试。", false);
            return false;
        }
        uint sent = Native.Click();
        if (sent != 2)
        {
            End("Windows 接收了 " + sent + "/2 个鼠标事件。如果目标以管理员身份启动，请用普通权限重新打开。", false);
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
            RequestPause("目标窗口焦点改变，已暂停。");

        bool locked;
        try { locked = gate.WaitOne(0); }
        catch (AbandonedMutexException)
        {
            channel.Write(4, Idle);
            gate.ReleaseMutex();
            End("输入法连接已断开。请检查已输入的内容，再开始新的任务。", true);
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
                End(state == Uncertain ? "本批文字已提交，请核对目标框里的文本和光标位置。"
                    : "TSF 拒绝了本批文字（0x" + error.ToString("X8") + "）。请检查目标输入框。", true);
                return;
            }
            if (offset == parts.Count || pauseRequested || (state == Pending && now - sentAt >= 3500))
            {
                channel.Write(4, Idle);
                if (offset == parts.Count) End("输入完成。已确认 " + offset + " 个文本单元。", true);
                else if (pauseRequested) End(pauseReason + Progress(), false);
                else End("输入法未确认。请在目标窗口按 Win+Space 选择 CaretType，再点击「继续」。" + Progress(), false);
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
                status.Text = "正在输入 · Esc 暂停" + Progress();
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
        status.Text = message;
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
            RequestPause("已暂停。");
        base.WndProc(ref message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (dragging) EndPick();
        if (focusing || running)
        {
            RequestPause("已请求暂停。输入停止后可关闭窗口。");
            e.Cancel = true;
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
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
