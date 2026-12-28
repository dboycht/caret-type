using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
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
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Mutex gate;
    readonly MemoryMappedFile mapping;
    readonly MemoryMappedViewAccessor channel;

    List<string> parts, prepared;
    long pickUntil, focusAfter, sentAt, nextAt;
    int offset, sequence, run = Guid.NewGuid().GetHashCode();
    bool running, focusing, pauseRequested, registered;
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
        Configure(pick, "Pick target (3 s)", false);
        Configure(start, "Start", true);
        Configure(pause, "Pause", false);
        speed.Minimum = 30;
        speed.Maximum = 1000;
        speed.Increment = 10;
        speed.Value = 90;
        speed.Width = 66;
        controls.Controls.AddRange(new Control[] { pick, start, pause,
            new Label { Text = "Interval (ms)", AutoSize = true, Margin = new Padding(12, 8, 3, 0) }, speed });
        layout.Controls.Add(controls, 0, 2);
        status.Dock = DockStyle.Fill;
        layout.Controls.Add(status, 0, 3);
        Controls.Add(layout);

        status.Text = "Pick the target, then point at its input box before the countdown ends.";
        pick.Click += delegate {
            pickUntil = clock.ElapsedMilliseconds + 3000;
            parts = null;
            window = IntPtr.Zero;
            status.Text = "Point at the target input box now.";
            UpdateButtons();
        };
        start.Click += delegate { StartOrResume(); };
        pause.Click += delegate { RequestPause("Paused."); };
        timer.Interval = 20;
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
        pick.Enabled = !running && !focusing && pickUntil == 0;
        start.Enabled = pick.Enabled && window != IntPtr.Zero;
        start.Text = parts == null ? "Start" : "Resume";
        pause.Enabled = running || focusing;
        text.ReadOnly = running || focusing || parts != null;
    }

    void CaptureTarget()
    {
        pickUntil = 0;
        Point cursor = Cursor.Position;
        IntPtr candidate = Root(Native.WindowFromPoint(cursor));
        Native.GetWindowThreadProcessId(candidate, out process);
        var point = cursor;
        if (candidate != IntPtr.Zero && process != Native.GetCurrentProcessId()
            && Native.ScreenToClient(candidate, ref point))
        {
            window = candidate;
            relativePoint = point;
            status.Text = "Target saved. Click Start to focus the input box and send text.";
        }
        else
        {
            status.Text = "No external target selected. Pick again.";
        }
        UpdateButtons();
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
            try { fresh = TextParts(text.Text); }
            catch (ArgumentException ex)
            {
                status.Text = ex.Message;
                return;
            }
        }
        uint currentProcess;
        Native.GetWindowThreadProcessId(window, out currentProcess);
        if (currentProcess != process || !Native.IsWindow(window) || !Native.SetForegroundWindow(window))
        {
            status.Text = "Could not activate the saved window. Pick the target again.";
            return;
        }
        if (!Native.RegisterHotKey(Handle, HotkeyId, 0x4000, 0x1B))
        {
            status.Text = "Esc is unavailable as a pause key. Close the conflicting app and retry.";
            return;
        }
        registered = true;
        if (parts == null)
        {
            Point point = relativePoint;
            if (!Native.ClientToScreen(window, ref point)
                || Root(Native.WindowFromPoint(point)) != window
                || !Native.SetCursorPos(point.X, point.Y) || !Native.Click())
            {
                End("The input point could not be clicked. Pick it again.", true);
                return;
            }
        }
        focusing = true;
        prepared = fresh;
        focusAfter = clock.ElapsedMilliseconds + 200;
        status.Text = "Checking target focus...";
        UpdateButtons();
    }

    void Tick()
    {
        long now = clock.ElapsedMilliseconds;
        if (pickUntil != 0 && now >= pickUntil) CaptureTarget();
        if (focusing && now >= focusAfter)
        {
            IntPtr found = FocusAt(window);
            if (found == IntPtr.Zero || (parts != null && found != focus))
            {
                End("Target focus changed. Pick the field again to start a new run.", false);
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
                offset++;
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
                string part = parts[offset];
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
        running = focusing = pauseRequested = false;
        prepared = null;
        if (discard) parts = null;
        status.Text = message;
        UpdateButtons();
    }

    static List<string> TextParts(string value)
    {
        var result = new List<string>();
        TextElementEnumerator items = StringInfo.GetTextElementEnumerator(value.Replace("\r\n", "\n"));
        while (items.MoveNext())
        {
            string item = items.GetTextElement();
            if (item.Length > 108)
                throw new ArgumentException("One text element exceeds the prototype limit.");
            result.Add(item == "\n" ? "\r\n" : item);
        }
        return result;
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

        public static bool Click()
        {
            var input = new[] {
                new Input { Mouse = new MouseInput { Flags = 2 } },
                new Input { Mouse = new MouseInput { Flags = 4 } }
            };
            return SendInput(2, input, Marshal.SizeOf(typeof(Input))) == 2;
        }
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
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
