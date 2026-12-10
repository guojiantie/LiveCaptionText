using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal static class LiveCaptionOpacity
{
    const int ExtendedStyle = -20;
    const int Layered = 0x80000;
    const uint Alpha = 2;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    static extern int SetWindowLong(IntPtr window, int index, int value);

    [DllImport("kernel32.dll")]
    static extern void SetLastError(uint error);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte alpha, out uint flags);

    delegate bool WindowEnumerator(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern bool EnumWindows(WindowEnumerator callback, IntPtr parameter);

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

    static IntPtr FindCaptionDesktopWindow(int processId)
    {
        IntPtr found = IntPtr.Zero;
        var name = new StringBuilder(256);
        EnumWindows(delegate(IntPtr window, IntPtr parameter)
        {
            uint owner;
            GetWindowThreadProcessId(window, out owner);
            if (owner != processId || !IsWindowVisible(window))
                return true;
            if (GetClassName(window, name, name.Capacity) == 0 ||
                !String.Equals(name.ToString(), "LiveCaptionsDesktopWindow", StringComparison.Ordinal))
                return true;
            found = window;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    internal static IntPtr FindCaptionWindow()
    {
        IntPtr window = TryFindCaptionWindow();
        if (window != IntPtr.Zero)
            return window;
        throw new InvalidOperationException("请先按 Win + Ctrl + L 打开实时辅助字幕。");
    }

    internal static IntPtr TryFindCaptionWindow()
    {
        string systemCaption = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
        int session = Process.GetCurrentProcess().SessionId;
        foreach (Process process in Process.GetProcessesByName("LiveCaptions"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == session &&
                        String.Equals(process.MainModule.FileName, systemCaption, StringComparison.OrdinalIgnoreCase))
                    {
                        IntPtr window = FindCaptionDesktopWindow(process.Id);
                        if (window != IntPtr.Zero)
                            return window;
                    }
                }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
        }
        return IntPtr.Zero;
    }

    internal static void WriteStyle(IntPtr window, int style)
    {
        SetLastError(0);
        int previous = SetWindowLong(window, ExtendedStyle, style);
        int error = Marshal.GetLastWin32Error();
        if (previous == 0 && error != 0)
            throw new Win32Exception(error);
    }

    internal static int ReadStyle(IntPtr window)
    {
        SetLastError(0);
        int style = GetWindowLong(window, ExtendedStyle);
        int error = Marshal.GetLastWin32Error();
        if (style == 0 && error != 0)
            throw new Win32Exception(error);
        return style;
    }

    static int Apply(int percent)
    {
        IntPtr window = FindCaptionWindow();
        int style = ReadStyle(window);
        byte desired = (byte)Math.Round(percent * 255.0 / 100);
        uint key = 0;
        uint flags = 0;
        byte existing;
        bool addLayer = (style & Layered) == 0;
        if (!addLayer)
        {
            if (!GetLayeredWindowAttributes(window, out key, out existing, out flags))
                throw new InvalidOperationException("字幕窗口正在使用另一种分层绘制方式，无法安全应用透明度。");
            if ((flags & Alpha) != 0 && existing == desired)
                return 0;
        }
        else if (percent == 100)
        {
            return 0;
        }

        if (addLayer)
            WriteStyle(window, style | Layered);
        if (!SetLayeredWindowAttributes(window, key, desired, flags | Alpha))
        {
            int error = Marshal.GetLastWin32Error();
            if (addLayer)
                WriteStyle(window, style);
            throw new Win32Exception(error);
        }
        return 1;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length != 0)
        {
            // Optional diagnostic file lets a shell inspect results from the GUI executable.
            int percent;
            if (args.Length > 2 || !Int32.TryParse(args[0], out percent) || percent < 10 || percent > 100)
                return 2;
            string result;
            int exitCode = 0;
            try { result = "writes=" + Apply(percent); }
            catch (Exception error) { result = error.Message; exitCode = 1; }
            if (args.Length == 2)
                File.WriteAllText(args[1], result);
            return exitCode;
        }

        Application.EnableVisualStyles();
        using (Form form = new Form())
        {
            form.Text = "实时字幕透明度";
            form.ClientSize = new System.Drawing.Size(390, 130);
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.MaximizeBox = false;

            var slider = new TrackBar { Left = 12, Top = 32, Width = 280, Minimum = 10,
                Maximum = 100, Value = 75, TickFrequency = 10 };
            var label = new Label { Left = 16, Top = 10, AutoSize = true, Text = "不透明度 75%" };
            var apply = new Button { Left = 299, Top = 32, Width = 76, Text = "应用" };
            var status = new Label { Left = 16, Top = 83, Width = 358, Height = 43,
                Text = "打开实时辅助字幕，选择不透明度后点击应用。" };
            slider.ValueChanged += delegate { label.Text = "不透明度 " + slider.Value + "%"; };
            apply.Click += delegate
            {
                try
                {
                    Apply(slider.Value);
                    status.Text = "当前字幕窗口的不透明度为 " + slider.Value + "%。";
                }
                catch (Exception error) { status.Text = error.Message; }
            };
            form.AcceptButton = apply;
            form.Controls.AddRange(new Control[] { slider, label, apply, status });
            Application.Run(form);
        }
        return 0;
    }
}
