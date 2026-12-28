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
    readonly Button pick = new Button(), start = new Button(), pause = new Button();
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
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            Application.Run(args.Length == 1 && args[0] == "--test" ? MakeTestWindow() : new CaretType());
        }
        catch (IOException ex)
        {
            MessageBox.Show("Close the other CaretType instance and retry.\n" + ex.Message, "CaretType");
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
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(243, 246, 250);
        MinimumSize = new Size(510, 350);
        ClientSize = new Size(620, 390);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18),
            ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        var label = new Label { Text = "Text to send", AutoSize = true };
        layout.Controls.Add(label, 0, 0);
        text.Dock = DockStyle.Fill;
        text.Multiline = true;
        text.AcceptsReturn = true;
        text.ScrollBars = ScrollBars.Vertical;
        layout.Controls.Add(text, 0, 1);

        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
        Configure(pick, "Drag to target", false);
        Configure(start, "Start", true);
        Configure(pause, "Pause", false);
        speed.Minimum = 0;
        speed.Maximum = 1000;
        speed.Increment = 5;
        speed.Value = 35;
        speed.Width = 66;
        controls.Controls.AddRange(new Control[] { pick, start, pause,
            new Label { Text = "Interval (ms, 0 = Fast)", AutoSize = true, Margin = new Padding(12, 8, 3, 0) }, speed });
        layout.Controls.Add(controls, 0, 2);
        status.Dock = DockStyle.Fill;
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        status.Text = "Hold Drag to target and release over the insertion point.";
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
        pause.Click += delegate { RequestPause("Paused."); };
        timer.Interval = 10;
        timer.Tick += delegate { Tick(); };
        timer.Start();
        UpdateButtons();
    }

    static void Configure(Button button, string label, bool primary)
    {
        button.Text = label;
        button.AutoSize = true;
        button.FlatStyle = FlatStyle.Flat;
        button.Padding = new Padding(3, 2, 3, 2);
        if (primary)
        {
            button.BackColor = Color.FromArgb(0, 95, 184);
            button.ForeColor = Color.White;
        }
    }

    void UpdateButtons()
    {
        pick.Enabled = !running && !focusing;
        start.Enabled = pick.Enabled && !dragging && window != IntPtr.Zero;
        start.Text = parts == null ? "Start" : "Resume";
        pause.Enabled = running || focusing;
        text.ReadOnly = running || focusing || parts != null;
    }

    void BeginPick(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        marker.Hide();
        dragging = true;
        pick.Capture = true;
        pick.Cursor = Cursor.Current = Cursors.Cross;
        status.Text = "Release over the target input position.";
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
        status.Text = "Drag canceled.";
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
            status.Text = "Target saved. Click Start to focus the input box and send text.";
            marker.Place(cursor);
        }
        else
        {
            status.Text = "Drop over an external input box to set a target.";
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
            status.Text = "Enter some text first.";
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
            status.Text = "The saved window has closed. Drag to the target again.";
            return;
        }
        if (!Native.RegisterHotKey(Handle, HotkeyId, 0x4000, 0x1B))
        {
            status.Text = "Esc is unavailable as a pause key. Close the conflicting app and retry.";
            return;
        }
        registered = true;
        marker.Hide();
        if (!Native.SetForegroundWindow(window) && Native.GetForegroundWindow() != window)
        {
            End("Windows did not activate the saved window. Bring it into view and retry.", false);
            return;
        }
        focusing = true;
        awaitingActivation = true;
        prepared = fresh;
        long now = clock.ElapsedMilliseconds;
        focusAfter = now + 50;
        activationDeadline = now + 800;
        status.Text = "Waiting for the target window...";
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
                End("The target did not become the foreground window. Bring it into view and retry.", false);
                return;
            }
            if (Native.GetForegroundWindow() != window) return;
            if (parts == null && !ClickTarget()) return;
            awaitingActivation = false;
            focusAfter = now + 150;
            status.Text = "Checking target input focus...";
            return;
        }
        IntPtr found = FocusAt(window);
        if (found == IntPtr.Zero || (parts != null && found != focus))
        {
            End("The input focus could not be confirmed. Pick the field and retry.", false);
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
            End("The saved point is covered or outside the target. Drag to the input box again.", false);
            return false;
        }
        if (!Native.SetCursorPos(point.X, point.Y) || Cursor.Position != point)
        {
            End("The cursor could not reach the saved point. Make the target visible and retry.", false);
            return false;
        }
        if (Native.GetForegroundWindow() != window || Root(Native.WindowFromPoint(point)) != window)
        {
            End("The target changed before the click. Bring it into view and retry.", false);
            return false;
        }
        uint sent = Native.Click();
        if (sent != 2)
        {
            End("Windows accepted " + sent + "/2 mouse events. If the target was opened as administrator, reopen it normally.", false);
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
            RequestPause("Paused because target focus changed.");

        bool locked;
        try { locked = gate.WaitOne(0); }
        catch (AbandonedMutexException)
        {
            channel.Write(4, Idle);
            gate.ReleaseMutex();
            End("The input service disconnected. Check the target before starting a new run.", true);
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
                End(state == Uncertain ? "Text was inserted, but the caret could not be advanced. Check the target."
                    : "TSF rejected this edit (0x" + error.ToString("X8") + "). Check the target.", true);
                return;
            }
            if (offset == parts.Count || pauseRequested || (state == Pending && now - sentAt >= 3500))
            {
                channel.Write(4, Idle);
                if (offset == parts.Count) End("Done. " + offset + " text units confirmed.", true);
                else if (pauseRequested) End(pauseReason + Progress(), false);
                else End("No TSF confirmation. Select the CaretType input profile in the target and retry." + Progress(), false);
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
                status.Text = "Sending. Esc to pause." + Progress();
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
            RequestPause("Paused.");
        base.WndProc(ref message);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (dragging) EndPick();
        if (focusing || running)
        {
            RequestPause("Paused. Close again once sending has stopped.");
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
