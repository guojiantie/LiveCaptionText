using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class LiveCaptionText : Window
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, IntPtr title);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr key, IntPtr parameters);

    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr window, uint command);

    delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int hook, KeyboardHook callback, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse; // Determines the native INPUT union size.
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll")]
    static extern uint SendInput(uint count, Input[] inputs, int inputSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string module);

    const uint MoveOnly = 0x15; // Keep size, Z order and activation.
    const uint RaiseOnly = 0x13; // Keep position, size and activation.
    const uint PreviousInZOrder = 3;
    static readonly IntPtr AlwaysOnTop = new IntPtr(-1);
    const int ToggleHotkey = 0x4C43;
    const int KeyT = 0x54;
    const ushort MenuMaskKey = 0xE8; // Unassigned virtual key.
    const ushort MediaPlayPauseKey = 0xB3;
    const uint KeyboardInputType = 1;
    const uint KeyUpFlag = 2;
    const int ToolWindow = 0x00000080;
    const int AppWindow = 0x00040000;
    const int TaskbarStyles = ToolWindow | AppWindow;
    const int HideWindow = 0;
    const int ShowWithoutActivation = 4;
    const uint CloseWindowMessage = 0x0010;
    static readonly int InputSize = Marshal.SizeOf(typeof(Input));
    static readonly Input[] MenuMaskInputs =
    {
        new Input { Type = KeyboardInputType, Data = new InputData { Keyboard = new KeyboardInput { Key = MenuMaskKey } } },
        new Input { Type = KeyboardInputType, Data = new InputData { Keyboard = new KeyboardInput { Key = MenuMaskKey, Flags = KeyUpFlag } } }
    };
    static readonly Input[] MediaPlayPauseInputs =
    {
        new Input { Type = KeyboardInputType, Data = new InputData { Keyboard = new KeyboardInput { Key = MediaPlayPauseKey } } },
        new Input { Type = KeyboardInputType, Data = new InputData { Keyboard = new KeyboardInput { Key = MediaPlayPauseKey, Flags = KeyUpFlag } } }
    };
    static readonly PropertyCondition CaptionText = new PropertyCondition(
        AutomationElement.AutomationIdProperty, "CaptionsTextBlock");
    static readonly int[] FontSizes = { 12, 14, 16, 18, 20, 24, 27, 32, 40, 48 };
    static readonly int[] CaptionWidths = { 300, 450, 600, 750, 850, 1000, 1200, 1500 };

    sealed class Settings
    {
        public bool Docked, RightSide;
        public bool Topmost = true;
        public int Screen = 1, Lines = 2, FontSize = 27, Width = 850, Opacity = 100;
        public string Font = "Segoe UI";

        public static Settings Load(string path)
        {
            var result = new Settings();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int separator = line.IndexOf('=');
                    if (separator > 0)
                        values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim();
                }
            }
            catch (IOException) { return result; }
            catch (UnauthorizedAccessException) { return result; }

            int number;
            bool enabled;
            string value;
            if (values.TryGetValue("Docked", out value) && Boolean.TryParse(value, out enabled)) result.Docked = enabled;
            if (values.TryGetValue("RightSide", out value) && Boolean.TryParse(value, out enabled)) result.RightSide = enabled;
            if (values.TryGetValue("Topmost", out value) && Boolean.TryParse(value, out enabled)) result.Topmost = enabled;
            if (ReadNumber(values, "Screen", out number) && number >= 1 && number <= 2) result.Screen = number;
            if (ReadNumber(values, "Lines", out number) && number >= 1 && number <= 6) result.Lines = number;
            if (ReadNumber(values, "FontSize", out number) && Array.IndexOf(FontSizes, number) >= 0) result.FontSize = number;
            if (ReadNumber(values, "Width", out number) && Array.IndexOf(CaptionWidths, number) >= 0) result.Width = number;
            if (ReadNumber(values, "Opacity", out number) && number >= 10 && number <= 100 && number % 5 == 0) result.Opacity = number;
            if (values.TryGetValue("Font", out value) && FindInstalledFont(value) != null) result.Font = value;
            return result;
        }

        static bool ReadNumber(Dictionary<string, string> values, string key, out int number)
        {
            string value;
            values.TryGetValue(key, out value);
            return Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            try
            {
                File.WriteAllLines(temporary, new[]
                {
                    "Docked=" + Docked, "Screen=" + Screen, "RightSide=" + RightSide, "Lines=" + Lines,
                    "Font=" + Font, "FontSize=" + FontSize, "Width=" + Width, "Opacity=" + Opacity,
                    "Topmost=" + Topmost
                });
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    readonly IntPtr source;
    readonly NativeRect original;
    readonly TextBlock text;
    readonly CaptionWordLookup wordLookup;
    Point? playbackPress;
    readonly string settingsPath;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
    readonly DispatcherTimer taskbarTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
    readonly DispatcherTimer zOrderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
    readonly System.Windows.Forms.NotifyIcon tray = new System.Windows.Forms.NotifyIcon();
    readonly System.Drawing.Icon appIcon;
    readonly MenuItem visibilityOption;
    KeyboardHook keyboardCallback;
    IntPtr keyboardHook;
    HwndSource windowSource;
    bool hotkeyRegistered;
    bool shortcutHeld;
    int? originalTaskbarStyles;
    AutomationElement caption;
    bool parked;
    bool docked;
    IntPtr taskbarHandle;
    IntPtr overlayHandle;
    Point floatingPosition;
    int screenNumber = 1;
    bool rightSide;
    int captionWidth = 850;
    int lineCount = 2;
    int fontSize = 27;
    int visibleLines = 2;
    int opacityPercent = 100;
    bool settingsErrorReported;
    bool restored;
    string latestCaption = "";
    readonly CaptionTranscript transcript = new CaptionTranscript();
    readonly CaptionTranscript displayTranscript = new CaptionTranscript();
    System.Threading.Tasks.Task<string> captionRead;
    System.Threading.Tasks.Task<Tuple<Rect, IntPtr>> taskbarRead;
    Rect lastTaskbarGap = Rect.Empty;
    int taskbarReadScreen;
    bool taskbarReadRight;
    readonly string transcriptPath;
    bool skipInitialCaption;
    string lastLayoutCaption;
    double lastLayoutWidth;
    double lastLayoutFont;
    FontFamily lastLayoutFamily;
    int lastLayoutLines;

    LiveCaptionText(IntPtr source, string settingsPath, bool reusedSource)
    {
        this.source = source;
        this.settingsPath = settingsPath;
        skipInitialCaption = reusedSource;
        transcriptPath = Path.Combine(Path.GetDirectoryName(settingsPath), "Transcripts",
            "字幕-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".txt");
        var settings = Settings.Load(settingsPath);
        screenNumber = settings.Screen;
        rightSide = settings.RightSide;
        lineCount = settings.Lines;
        visibleLines = lineCount;
        fontSize = settings.FontSize;
        captionWidth = settings.Width;
        opacityPercent = settings.Opacity;
        if (!GetWindowRect(source, out original))
            throw new Win32Exception();
        var bounds = System.Drawing.Rectangle.FromLTRB(original.Left, original.Top, original.Right, original.Bottom);
        bool onScreen = Array.Exists(System.Windows.Forms.Screen.AllScreens,
            screen => screen.Bounds.IntersectsWith(bounds));
        if (!onScreen)
        {
            var workArea = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
            original.Left = workArea.Left + Math.Max(0, (workArea.Width - bounds.Width) / 2);
            original.Top = Math.Max(workArea.Top, workArea.Bottom - bounds.Height - 40);
            original.Right = original.Left + bounds.Width;
            original.Bottom = original.Top + bounds.Height;
        }
        caption = FindCaption(source);

        Title = "实时字幕纯文字";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Transparent;
        Topmost = settings.Topmost;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = Math.Min(captionWidth, SystemParameters.WorkArea.Width - 20);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        text = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = FindInstalledFont(settings.Font) ?? SystemFonts.MessageFontFamily,
            FontSize = fontSize,
            Opacity = opacityPercent / 100.0,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.WrapWithOverflow,
            TextAlignment = TextAlignment.Left,
            Padding = new Thickness(10, 6, 10, 6),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 6, ShadowDepth = 1, Opacity = 1
            }
        };
        Content = text;
        wordLookup = new CaptionWordLookup(text, delegate { return KeyDownNow(0x10); });
        MouseLeftButtonDown += (sender, e) =>
        {
            Point point = e.GetPosition(text);
            if (docked && !IsCaptionTextAt(point)) return;
            if (!CaptureMouse()) return;
            playbackPress = point;
            e.Handled = true;
        };
        MouseMove += (sender, e) =>
        {
            if (!playbackPress.HasValue) return;
            Vector delta = e.GetPosition(text) - playbackPress.Value;
            if (!ExceedsClickThreshold(delta)) return;
            ReleaseMouseCapture();
            if (!docked && e.LeftButton == System.Windows.Input.MouseButtonState.Pressed)
                DragMove();
        };
        MouseLeftButtonUp += (sender, e) =>
        {
            if (!playbackPress.HasValue) return;
            Point point = e.GetPosition(text);
            bool click = !ExceedsClickThreshold(point - playbackPress.Value) && IsCaptionTextAt(point);
            ReleaseMouseCapture();
            if (click)
                SendInput((uint)MediaPlayPauseInputs.Length, MediaPlayPauseInputs, InputSize);
            e.Handled = true;
        };
        LostMouseCapture += delegate { playbackPress = null; };
        text.MouseDown += (sender, e) =>
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Middle)
                e.Handled = wordLookup.ShowClickedWord(e.GetPosition(text));
        };
        KeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Escape) Close();
        };

        var menu = new ContextMenu();
        var mode = new MenuItem { Header = "字幕位置" };
        mode.Items.Add(MakeOption("浮动窗口", !settings.Docked, delegate { SetDocked(false); }));
        foreach (int display in new[] { 1, 2 })
        {
            int number = display;
            mode.Items.Add(MakeOption("屏幕 " + number + " · 任务栏左侧", settings.Docked && number == screenNumber && !rightSide,
                delegate { screenNumber = number; rightSide = false; SetDocked(true); }));
            mode.Items.Add(MakeOption("屏幕 " + number + " · 任务栏右侧", settings.Docked && number == screenNumber && rightSide,
                delegate { screenNumber = number; rightSide = true; SetDocked(true); }));
        }
        menu.Items.Add(mode);
        var lines = new MenuItem { Header = "字幕行数" };
        foreach (int line in new[] { 1, 2, 3, 4, 5, 6 })
        {
            int count = line;
            lines.Items.Add(MakeOption(count + " 行", count == lineCount, delegate { lineCount = count; UpdateLayoutMode(); }));
        }
        menu.Items.Add(lines);
        var sizes = new MenuItem { Header = "文字大小" };
        foreach (int size in FontSizes)
        {
            int points = size;
            sizes.Items.Add(MakeOption(points + " px", points == fontSize, delegate { fontSize = points; UpdateLayoutMode(); }));
        }
        menu.Items.Add(sizes);
        var widths = new MenuItem { Header = "字幕宽度（每行长度）" };
        foreach (int width in CaptionWidths)
        {
            int length = width;
            widths.Items.Add(MakeOption(length + " px", length == captionWidth,
                delegate { captionWidth = length; UpdateLayoutMode(); }));
        }
        menu.Items.Add(widths);
        var opacity = new MenuItem { Header = "文字不透明度" };
        for (int level = 10; level <= 100; level += 5)
        {
            int percent = level;
            opacity.Items.Add(MakeOption(percent + "%", percent == opacityPercent, delegate
            {
                opacityPercent = percent;
                text.Opacity = percent / 100.0;
            }));
        }
        menu.Items.Add(opacity);
        var font = new MenuItem { Header = "选择字体…（" + text.FontFamily.Source + "）" };
        font.Click += delegate
        {
            using (var dialog = new System.Windows.Forms.FontDialog
            {
                FontMustExist = true, ShowEffects = false, AllowVerticalFonts = false,
                AllowScriptChange = false, MinSize = 10, MaxSize = 10
            })
            using (var currentFont = new System.Drawing.Font(text.FontFamily.Source, 10))
            {
                dialog.Font = currentFont;
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                FontFamily selected = FindInstalledFont(dialog.Font.Name);
                if (selected == null) return;
                text.FontFamily = selected;
                font.Header = "选择字体…（" + selected.Source + "）";
                UpdateLayoutMode();
                SaveSettings();
            }
        };
        menu.Items.Add(font);
        var keepOnTop = new MenuItem { Header = "保持置顶", IsCheckable = true, IsChecked = Topmost };
        keepOnTop.Click += delegate
        {
            Topmost = keepOnTop.IsChecked;
            UpdateZOrderMonitoring();
            SaveSettings();
        };
        menu.Items.Add(keepOnTop);
        visibilityOption = new MenuItem { Header = "隐藏字幕（Win + T）" };
        visibilityOption.Click += delegate { ToggleVisibility(); };
        menu.Items.Add(visibilityOption);
        var openTranscript = new MenuItem { Header = "打开本次字幕（TXT）" };
        openTranscript.Click += delegate { OpenTranscript(); };
        menu.Items.Add(openTranscript);
        menu.Items.Add(new Separator());
        var exit = new MenuItem { Header = "退出并关闭实时字幕" };
        exit.Click += delegate { Close(); };
        menu.Items.Add(exit);
        ContextMenu = menu;

        appIcon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetEntryAssembly().Location);
        tray.Icon = appIcon ?? System.Drawing.SystemIcons.Information;
        Icon = Imaging.CreateBitmapSourceFromHIcon(tray.Icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        tray.Text = "实时字幕纯文字";
        tray.MouseUp += delegate(object sender, System.Windows.Forms.MouseEventArgs e)
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Right)
            {
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                menu.IsOpen = true;
            }
            else if (e.Button == System.Windows.Forms.MouseButtons.Left)
            {
                ToggleVisibility();
            }
        };
        tray.Visible = true;

        Loaded += delegate
        {
            if (overlayHandle != IntPtr.Zero) return;
            overlayHandle = new WindowInteropHelper(this).Handle;
            var app = System.Windows.Forms.SystemInformation.VirtualScreen;
            int outside = app.Left - (original.Right - original.Left) - 64;
            if (!SetWindowPos(source, IntPtr.Zero, outside, original.Top, 0, 0, MoveOnly))
                throw new Win32Exception();
            parked = true;
            NativeRect moved;
            if (!GetWindowRect(source, out moved) || moved.Right > app.Left)
                throw new InvalidOperationException("请先把实时字幕的位置切换为浮动，再启动纯文字工具。");

            HideSourceTaskbarButton();

            // Move once after layout rather than letting the window shift with every caption.
            WindowStartupLocation = WindowStartupLocation.Manual;
            var work = SystemParameters.WorkArea;
            Left = work.Left + (work.Width - Width) / 2;
            Top = Math.Max(work.Top, work.Bottom - 175);
            SetDocked(settings.Docked);
            RefreshCaption();
            if (IsWindow(source)) timer.Start();
            StartVisibilityShortcut();
        };
        timer.Tick += delegate { RefreshCaption(); };
        taskbarTimer.Tick += delegate { UpdateLayoutMode(); };
        zOrderTimer.Tick += delegate { KeepAboveTaskbar(); };
    }

    void ApplySourceStyle(int style)
    {
        // Explorer re-evaluates taskbar eligibility when the window is shown again.
        // The source window is already parked off-screen during this transition.
        bool wasVisible = ShowWindow(source, HideWindow);
        try
        {
            LiveCaptionOpacity.WriteStyle(source, style);
        }
        finally
        {
            if (wasVisible) ShowWindow(source, ShowWithoutActivation);
        }
    }

    void HideSourceTaskbarButton()
    {
        try
        {
            int before = LiveCaptionOpacity.ReadStyle(source);
            int hidden = (before & ~TaskbarStyles) | ToolWindow;
            if (hidden == before) return;
            ApplySourceStyle(hidden);
            originalTaskbarStyles = before & TaskbarStyles;
        }
        catch (Win32Exception) { } // Keep captions available if Windows rejects the style change.
    }

    void StartVisibilityShortcut()
    {
        windowSource = HwndSource.FromHwnd(overlayHandle);
        windowSource.AddHook(HandleHotkeyMessage);
        hotkeyRegistered = RegisterHotKey(overlayHandle, ToggleHotkey, 0x4008, KeyT); // MOD_NOREPEAT | MOD_WIN
        if (hotkeyRegistered) return;

        // Explorer normally owns Win+T. Intercept only this chord while the tool is running.
        keyboardCallback = HandleKeyboard;
        keyboardHook = SetWindowsHookEx(13, keyboardCallback, GetModuleHandle(null), 0);
        if (keyboardHook == IntPtr.Zero)
            tray.ShowBalloonTip(3000, Title, "Win + T 当前不可用。单击托盘图标可以显示或隐藏字幕。",
                System.Windows.Forms.ToolTipIcon.Warning);
    }

    IntPtr HandleHotkeyMessage(IntPtr window, int message, IntPtr key, IntPtr parameters, ref bool handled)
    {
        if (message == 0x0312 && key.ToInt32() == ToggleHotkey)
        {
            handled = true;
            ToggleVisibility();
        }
        return IntPtr.Zero;
    }

    static bool KeyDownNow(int key)
    {
        return GetAsyncKeyState(key) < 0;
    }

    IntPtr HandleKeyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && Marshal.ReadInt32(data) == KeyT)
        {
            int kind = message.ToInt32();
            if ((kind == 0x0101 || kind == 0x0105) && shortcutHeld)
            {
                shortcutHeld = false;
                return new IntPtr(1);
            }
            if (kind == 0x0100 || kind == 0x0104)
            {
                if (shortcutHeld) return new IntPtr(1);
                if ((KeyDownNow(0x5B) || KeyDownNow(0x5C)) &&
                    !KeyDownNow(0x10) && !KeyDownNow(0x11) && !KeyDownNow(0x12))
                {
                    shortcutHeld = true;
                    // Explorer saw Win go down. Mask its release before swallowing T.
                    SendInput((uint)MenuMaskInputs.Length, MenuMaskInputs, InputSize);
                    Dispatcher.BeginInvoke(new Action(ToggleVisibility));
                    return new IntPtr(1);
                }
            }
        }
        return CallNextHookEx(keyboardHook, code, message, data);
    }

    void ToggleVisibility()
    {
        if (restored || overlayHandle == IntPtr.Zero) return;
        if (IsVisible)
        {
            HideOverlay();
            return;
        }

        visibilityOption.Header = "隐藏字幕（Win + T）";
        Show();
        if (docked) taskbarTimer.Start();
        UpdateLayoutMode();
        UpdateZOrderMonitoring();
    }

    void HideOverlay()
    {
        Hide();
        visibilityOption.Header = "显示字幕（Win + T）";
        taskbarTimer.Stop();
        zOrderTimer.Stop();
    }

    static FontFamily FindInstalledFont(string name)
    {
        foreach (FontFamily family in Fonts.SystemFontFamilies)
        {
            if (String.Equals(family.Source, name, StringComparison.OrdinalIgnoreCase))
                return family;
            foreach (string localizedName in family.FamilyNames.Values)
                if (String.Equals(localizedName, name, StringComparison.OrdinalIgnoreCase))
                    return family;
        }
        return null;
    }

    void SaveSettings()
    {
        var settings = new Settings
        {
            Docked = docked, Screen = screenNumber, RightSide = rightSide, Lines = lineCount,
            Font = text.FontFamily.Source, FontSize = fontSize, Width = captionWidth,
            Opacity = opacityPercent, Topmost = Topmost
        };
        try
        {
            settings.Save(settingsPath);
            settingsErrorReported = false;
        }
        catch (IOException) { ReportSettingsError(); }
        catch (UnauthorizedAccessException) { ReportSettingsError(); }
    }

    void ReportSettingsError()
    {
        if (settingsErrorReported) return;
        settingsErrorReported = true;
        tray.ShowBalloonTip(3000, Title, "无法写入设置文件。当前更改可能不会在下次启动时恢复。",
            System.Windows.Forms.ToolTipIcon.Warning);
    }

    MenuItem MakeOption(string title, bool selected, Action apply)
    {
        var item = new MenuItem { Header = title, IsCheckable = true, IsChecked = selected };
        item.Click += delegate
        {
            var parent = (MenuItem)item.Parent;
            foreach (MenuItem sibling in parent.Items)
                sibling.IsChecked = sibling == item;
            apply();
            SaveSettings();
        };
        return item;
    }

    void SetDocked(bool value)
    {
        if (value && !docked)
        {
            floatingPosition = new Point(Left, Top);
            if (IsVisible) taskbarTimer.Start();
        }
        else if (!value && docked)
        {
            taskbarTimer.Stop();
            Left = floatingPosition.X;
            Top = floatingPosition.Y;
        }
        docked = value;
        UpdateLayoutMode();
        UpdateZOrderMonitoring();
    }

    void UpdateZOrderMonitoring()
    {
        if (docked && Topmost && IsVisible)
        {
            KeepAboveTaskbar();
            zOrderTimer.Start();
        }
        else
        {
            zOrderTimer.Stop();
        }
    }

    void KeepAboveTaskbar()
    {
        if (taskbarHandle == IntPtr.Zero || overlayHandle == IntPtr.Zero || text.Visibility != Visibility.Visible)
            return;

        // The taskbar is also topmost. Raising the overlay once does not preserve their relative order.
        for (IntPtr above = GetWindow(overlayHandle, PreviousInZOrder); above != IntPtr.Zero;
             above = GetWindow(above, PreviousInZOrder))
        {
            if (above == taskbarHandle)
            {
                SetWindowPos(overlayHandle, AlwaysOnTop, 0, 0, 0, 0, RaiseOnly);
                return;
            }
        }
    }

    static Tuple<Rect, IntPtr> ReadTaskbarGap(int screen, bool right)
    {
        IntPtr handle = IntPtr.Zero;
        Rect gap = Rect.Empty;
        try { gap = FindTaskbarGap(screen, right, out handle); }
        catch (ElementNotAvailableException) { }
        catch (COMException) { }
        catch (InvalidOperationException) { }
        return Tuple.Create(gap, handle);
    }

    static Rect FindTaskbarGap(int screenNumber, bool rightSide, out IntPtr taskbarHandle)
    {
        taskbarHandle = IntPtr.Zero;
        var screens = System.Windows.Forms.Screen.AllScreens;
        var screen = Array.Find(screens, candidate =>
            candidate.DeviceName.EndsWith("DISPLAY" + screenNumber, StringComparison.OrdinalIgnoreCase));
        if (screen == null) return Rect.Empty;
        string className = screen.Primary ? "Shell_TrayWnd" : "Shell_SecondaryTrayWnd";
        IntPtr handle = IntPtr.Zero;
        NativeRect position;
        do
        {
            handle = FindWindowEx(IntPtr.Zero, handle, className, IntPtr.Zero);
            if (handle == IntPtr.Zero) return Rect.Empty;
        } while (!GetWindowRect(handle, out position) || !screen.Bounds.Contains(
            position.Left + (position.Right - position.Left) / 2,
            position.Top + (position.Bottom - position.Top) / 2));
        taskbarHandle = handle;
        var taskbar = AutomationElement.FromHandle(handle);
        Rect bounds = taskbar.Current.BoundingRectangle;
        if (bounds.IsEmpty || bounds.Width < bounds.Height * 3 || bounds.Height < 16)
            return Rect.Empty;
        if (bounds.Top < screen.Bounds.Top || bounds.Bottom > screen.Bounds.Bottom)
            return Rect.Empty;

        var buttons = taskbar.FindAll(TreeScope.Descendants,
            new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Separator),
                new PropertyCondition(AutomationElement.ClassNameProperty, "TrayNotifyWnd")));
        var occupied = new List<Rect>();
        foreach (AutomationElement button in buttons)
        {
            var current = button.Current;
            Rect box = current.BoundingRectangle;
            if (!current.IsOffscreen && !box.IsEmpty && box.IntersectsWith(bounds))
                occupied.Add(box);
        }
        if (occupied.Count == 0) return Rect.Empty;
        occupied.Sort((left, right) => left.Left.CompareTo(right.Left));
        double cursor = bounds.Left + 8;
        var gaps = new List<Rect>();
        foreach (Rect box in occupied)
        {
            double end = box.Left - 8;
            if (end - cursor >= 150)
                gaps.Add(new Rect(cursor, bounds.Top, end - cursor, bounds.Height));
            cursor = Math.Max(cursor, box.Right + 8);
        }
        double remaining = bounds.Right - 8 - cursor;
        if (remaining >= 150)
            gaps.Add(new Rect(cursor, bounds.Top, remaining, bounds.Height));
        return gaps.Count == 0 ? Rect.Empty : gaps[rightSide ? gaps.Count - 1 : 0];
    }

    void UpdateLayoutMode()
    {
        if (!docked)
        {
            text.Visibility = Visibility.Visible;
            text.Padding = new Thickness(10, 6, 10, 6);
            text.FontSize = fontSize;
            visibleLines = lineCount;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(captionWidth, area.Width - 20);
            RenderCaption();
            if (Top >= area.Top && Top < area.Bottom && Top + text.Height > area.Bottom)
                Top = Math.Max(area.Top, area.Bottom - text.Height);
            return;
        }

        if (taskbarRead != null && taskbarRead.IsCompleted)
        {
            if (taskbarReadScreen == screenNumber && taskbarReadRight == rightSide)
            {
                var result = taskbarRead.Result;
                lastTaskbarGap = result.Item1;
                taskbarHandle = result.Item2;
            }
            taskbarRead = null;
        }
        if (taskbarReadScreen != screenNumber || taskbarReadRight != rightSide)
            lastTaskbarGap = Rect.Empty;
        if (taskbarRead == null)
        {
            int screen = taskbarReadScreen = screenNumber;
            bool right = taskbarReadRight = rightSide;
            taskbarRead = System.Threading.Tasks.Task.Run(() => ReadTaskbarGap(screen, right));
        }
        Rect gap = lastTaskbarGap;
        if (gap.IsEmpty || gap.Width < 150)
        {
            text.Visibility = Visibility.Collapsed;
            return;
        }

        var transform = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
        var start = transform.Transform(gap.TopLeft);
        var end = transform.Transform(gap.BottomRight);
        double availableHeight = end.Y - start.Y - 4;
        if (availableHeight < 12)
        {
            text.Visibility = Visibility.Collapsed;
            return;
        }
        text.Visibility = Visibility.Visible;
        text.Padding = new Thickness(4, 0, 4, 0);
        Width = Math.Min(captionWidth, end.X - start.X);
        visibleLines = Math.Min(lineCount, Math.Max(1, (int)(availableHeight / 15)));
        text.FontSize = Math.Min(fontSize, Math.Floor(Math.Floor(availableHeight / visibleLines) / 1.25));
        Left = rightSide ? end.X - Width : start.X;
        Top = start.Y + (end.Y - start.Y - visibleLines * Math.Ceiling(text.FontSize * 1.25)) / 2;
        RenderCaption();
    }

    void RenderCaption()
    {
        double height = Math.Ceiling(text.FontSize * 1.25);
        text.LineHeight = height;
        text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        text.Height = height * visibleLines + text.Padding.Top + text.Padding.Bottom;
        double contentWidth = Math.Max(1, Width - text.Padding.Left - text.Padding.Right);
        if (lastLayoutCaption == latestCaption && lastLayoutWidth == contentWidth &&
            lastLayoutFont == text.FontSize && lastLayoutFamily == text.FontFamily && lastLayoutLines == visibleLines)
            return;
        lastLayoutCaption = latestCaption;
        lastLayoutWidth = contentWidth;
        lastLayoutFont = text.FontSize;
        lastLayoutFamily = text.FontFamily;
        lastLayoutLines = visibleLines;
        string value = System.Text.RegularExpressions.Regex.Replace(displayTranscript.GetTail(4096), @"\s+", " ").Trim();
        if (value.Length != 0)
        {
            var measure = new TextBlock
            {
                FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight,
                TextWrapping = text.TextWrapping, LineHeight = height, LineStackingStrategy = text.LineStackingStrategy
            };
            measure.Text = value;
            measure.Measure(new Size(contentWidth, double.PositiveInfinity));
            measure.Arrange(new Rect(0, 0, contentWidth, measure.DesiredSize.Height));
            int lineTotal = (int)Math.Round(measure.DesiredSize.Height / height);
            if (lineTotal > visibleLines)
            {
                var start = measure.ContentStart.GetLineStartPosition(lineTotal - visibleLines);
                if (start != null)
                    value = new System.Windows.Documents.TextRange(start, measure.ContentEnd).Text;
            }
        }
        if (text.Text != value) text.Text = value;
    }


    static AutomationElement FindCaption(IntPtr window)
    {
        return AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, CaptionText);
    }

    static IntPtr OpenCaptionWindow(out bool reusedSource)
    {
        IntPtr window = LiveCaptionOpacity.TryFindCaptionWindow();
        reusedSource = window != IntPtr.Zero;
        if (window == IntPtr.Zero)
        {
            string executable = Path.Combine(Environment.SystemDirectory, "LiveCaptions.exe");
            if (!File.Exists(executable))
                throw new InvalidOperationException("当前 Windows 没有安装实时辅助字幕。");
            using (Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true })) { }
        }

        var wait = Stopwatch.StartNew();
        do
        {
            if (window != IntPtr.Zero)
            {
                try
                {
                    if (FindCaption(window) != null) return window;
                }
                catch (ElementNotAvailableException) { }
                catch (COMException) { }
            }
            System.Threading.Thread.Sleep(200);
            window = LiveCaptionOpacity.TryFindCaptionWindow();
        }
        while (wait.Elapsed < TimeSpan.FromSeconds(12));

        throw new InvalidOperationException(
            "等待 Windows 实时辅助字幕窗口超时。如果系统显示首次使用或语言下载提示，请完成设置后重新打开工具。");
    }

    void RefreshCaption()
    {
        if (!IsWindow(source))
        {
            Close();
            return;
        }

        if (captionRead != null && !captionRead.IsCompleted) return;
        string value = captionRead == null ? null : captionRead.Result;
        captionRead = System.Threading.Tasks.Task.Run(() => ReadCaptionText());
        if (value == null) return;
        transcript.Observe(value, skipInitialCaption);
        skipInitialCaption = false;
        if (latestCaption != value)
        {
            latestCaption = value;
            displayTranscript.Observe(System.Text.RegularExpressions.Regex.Replace(value, @"\s+", " "));
            RenderCaption();
        }
    }

    string ReadCaptionText()
    {
        try
        {
            if (caption == null) caption = FindCaption(source);
            return caption == null ? null : (caption.Current.Name ?? "").Trim();
        }
        catch (ElementNotAvailableException) { caption = null; }
        catch (COMException) { caption = null; }
        catch (InvalidOperationException) { caption = null; }
        return null;
    }

    void OpenTranscript()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(transcriptPath));
            File.WriteAllText(transcriptPath, transcript.GetText(), new System.Text.UTF8Encoding(true));
            using (Process.Start(new ProcessStartInfo(transcriptPath) { UseShellExecute = true })) { }
        }
        catch (Exception error)
        {
            MessageBox.Show("无法打开本次字幕 TXT。\n" + error.Message, Title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    bool CloseSource()
    {
        if (!PostMessage(source, CloseWindowMessage, IntPtr.Zero, IntPtr.Zero))
            return false;

        var wait = Stopwatch.StartNew();
        while (IsWindow(source) && wait.Elapsed < TimeSpan.FromSeconds(1))
            System.Threading.Thread.Sleep(25);
        return !IsWindow(source);
    }

    bool IsCaptionTextAt(Point point)
    {
        return !String.IsNullOrEmpty(text.Text) && text.GetPositionFromPoint(point, false) != null;
    }

    static bool ExceedsClickThreshold(Vector delta)
    {
        return Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    void Finish(bool closeSource)
    {
        if (restored) return;
        restored = true;
        wordLookup.Dispose();
        if (hotkeyRegistered) UnregisterHotKey(overlayHandle, ToggleHotkey);
        if (keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(keyboardHook);
        if (windowSource != null && !windowSource.IsDisposed) windowSource.RemoveHook(HandleHotkeyMessage);
        timer.Stop();
        taskbarTimer.Stop();
        zOrderTimer.Stop();
        tray.Visible = false;
        tray.Dispose();
        if (appIcon != null) appIcon.Dispose();
        if (parked && IsWindow(source))
        {
            // If the source refuses the close request, leave its window accessible.
            if (closeSource && CloseSource()) return;
            if (originalTaskbarStyles.HasValue)
            {
                try
                {
                    int current = LiveCaptionOpacity.ReadStyle(source);
                    ApplySourceStyle((current & ~TaskbarStyles) | originalTaskbarStyles.Value);
                }
                catch (Win32Exception) { }
            }
            SetWindowPos(source, IntPtr.Zero, original.Left, original.Top, 0, 0, MoveOnly);
        }
        parked = false;
    }

    [STAThread]
    static void Main()
    {
        bool firstInstance;
        using (var instance = new System.Threading.Mutex(true, @"Local\LiveCaptionMirror", out firstInstance))
        {
            if (!firstInstance)
            {
                MessageBox.Show("请先退出正在运行的实时字幕镜像或纯文字工具。", "实时字幕纯文字");
                return;
            }
            LiveCaptionText overlay = null;
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "LiveCaptionText", "settings.ini");
                bool reusedSource;
                IntPtr source = OpenCaptionWindow(out reusedSource);
                overlay = new LiveCaptionText(source, path, reusedSource);
                overlay.Closed += delegate { overlay.Finish(true); };
                new Application().Run(overlay);
            }
            catch (Exception error)
            {
                if (overlay != null) overlay.Finish(false);
                MessageBox.Show(error.Message, "实时字幕纯文字");
            }
        }
    }
}
