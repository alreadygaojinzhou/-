using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AutoInput
{
    static class Program
    {
        // ================= Win32 定义 =================
        const int INPUT_KEYBOARD = 1;
        const int KEYEVENTF_KEYUP   = 0x0002;
        const int KEYEVENTF_UNICODE = 0x0004;
        const ushort VK_CONTROL = 0x11;
        const ushort VK_V       = 0x56;

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion U; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint cInputs, INPUT[] pInputs, int cbSize);

        // 全局热键：Ctrl+Alt+F9 开关
        const int WM_HOTKEY = 0x0312;
        const uint MOD_CONTROL = 0x0002, MOD_ALT = 0x0001;
        const int HK_TOGGLE = 1;
        const uint VK_F9 = 0x78;
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        // ================= 状态 =================
        static bool enabled = true;          // 总开关（快捷键/菜单可暂停）
        static bool armed = false;           // “已就绪”：准备好下一次点击文本框自动输入一次
        static bool clipboardOnly = false;   // true=只用剪贴板作为内容
        static bool modePaste = false;       // true=用剪贴板+Ctrl+V 输入（中文更稳）
        static string contentFile;
        static NotifyIcon tray;
        static ToolStripMenuItem miEnabled, miClipboard, miPaste, miArm;

        [STAThread]
        static void Main()
        {
            contentFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "auto-input.txt");
            if (!File.Exists(contentFile) || string.IsNullOrWhiteSpace(ReadTextRobust(contentFile)))
            {
                File.WriteAllText(contentFile,
                    "这是一段示例文字。\r\n右键托盘图标 → “设置内容”，改成你自己的文字。",
                    new UTF8Encoding(true));
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var form = new TrayForm();

            try { RegisterHotKey(form.Handle, HK_TOGGLE, MOD_CONTROL | MOD_ALT, VK_F9); }
            catch { }

            BuildTray(form);
            tray.ShowBalloonTip(2500, "自动输入助手已启动",
                "点“准备输入”后，下一次点击文本框自动输入一次\n用完即停止，不会误触发\nCtrl+Alt+F9 暂停/恢复", ToolTipIcon.Info);

            if (!InstallMouseHook())
                MessageBox.Show("全局鼠标钩子安装失败，无法监听点击。");

            Application.Run(form);
            UnhookWindowsHookEx(_mouseHook);
            UnregisterHotKey(form.Handle, HK_TOGGLE);
            tray.Visible = false;
            tray.Dispose();
        }

        // 隐藏窗口，用来接收热键消息
        sealed class TrayForm : Form
        {
            public TrayForm()
            {
                ShowInTaskbar = false;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Minimized;
                Opacity = 0;
                StartPosition = FormStartPosition.Manual;
                Shown += (s, e) => Hide();
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HK_TOGGLE)
                {
                    /* 交给菜单项执行 */
                    Program.ToggleFromHotkey();
                    return;
                }
                base.WndProc(ref m);
            }
        }

        // 准备一次：下一次点击文本框自动输入一次，用完即停
        static void ArmOnce()
        {
            armed = true;
            UpdateTrayLabel();
            if (tray != null)
                tray.ShowBalloonTip(1500, "已就绪", "下一次点击文本框将自动输入一次，用完即停止", ToolTipIcon.Info);
        }

        static void Disarm()
        {
            armed = false;
            UpdateTrayLabel();
        }

        static void UpdateTrayLabel()
        {
            if (tray == null) return;
            tray.Text = armed ? "自动输入助手｜已就绪" : "自动输入助手";
        }

        static void ToggleFromHotkey()
        {
            if (miEnabled == null) return;
            enabled = !enabled;
            miEnabled.Checked = enabled;
            if (!enabled) Disarm();
            tray.ShowBalloonTip(1200, enabled ? "已启用" : "已暂停",
                enabled ? "就绪后可下次点击输入" : "已暂停自动输入", ToolTipIcon.Info);
        }

        // ================= 托盘 =================
        static void BuildTray(Form owner)
        {
            tray = new NotifyIcon();
            tray.Icon = MakeIcon();
            tray.Text = "自动输入助手";
            tray.Visible = true;
            tray.DoubleClick += (s, e) => OpenSettings();

            var menu = new ContextMenuStrip();

            miArm = new ToolStripMenuItem("准备输入（下一次点文本框自动输入一次）");
            miArm.Click += (s, e) => ArmOnce();
            miArm.Font = new Font(miArm.Font, FontStyle.Bold);

            var miSet = new ToolStripMenuItem("设置内容（输入你自己的文字）…");
            miSet.Click += (s, e) => OpenSettings();

            miEnabled = new ToolStripMenuItem("启用自动输入") { Checked = true, CheckOnClick = true };
            miEnabled.Click += (s, e) => { enabled = miEnabled.Checked; if (!enabled) Disarm(); };

            miClipboard = new ToolStripMenuItem("只用剪贴板作为内容") { Checked = false, CheckOnClick = true };
            miClipboard.Click += (s, e) => { clipboardOnly = miClipboard.Checked; };

            miPaste = new ToolStripMenuItem("用“粘贴”方式输入（中文更稳）") { Checked = false, CheckOnClick = true };
            miPaste.Click += (s, e) => { modePaste = miPaste.Checked; };

            var miEdit = new ToolStripMenuItem("编辑内容文件 auto-input.txt…");
            miEdit.Click += (s, e) => { Notepad(contentFile); };

            var miOpen = new ToolStripMenuItem("打开所在文件夹");
            miOpen.Click += (s, e) =>
            {
                try { Process.Start("explorer.exe", "/select,\"" + Application.ExecutablePath + "\""); } catch { }
            };

            var miExit = new ToolStripMenuItem("退出");
            miExit.Click += (s, e) => Application.Exit();

            menu.Items.Add(miArm);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miSet);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miEnabled);
            menu.Items.Add(miClipboard);
            menu.Items.Add(miPaste);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miEdit);
            menu.Items.Add(miOpen);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            tray.ContextMenuStrip = menu;
        }

        static void Notepad(string file)
        {
            try { Process.Start("notepad.exe", "\"" + file + "\""); }
            catch { MessageBox.Show("打不开文件：" + file); }
        }

        // ================= 设置内容窗口 =================
        static bool settingsOpen;

        static void OpenSettings()
        {
            if (settingsOpen) return;
            settingsOpen = true;
            try
            {
                var f = new SettingsForm();
                f.ShowDialog();
            }
            finally { settingsOpen = false; }
        }

        static string SafeReadCurrent()
        {
            try
            {
                if (File.Exists(contentFile))
                {
                    string s = ReadTextRobust(contentFile);
                    if (s != null) return s;
                }
            }
            catch { }
            return "";
        }

        sealed class SettingsForm : Form
        {
            readonly TextBox tb;
            readonly Label statusTxt;

            public SettingsForm()
            {
                Text = "自动输入内容设置";
                ClientSize = new Size(580, 330);
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = MinimizeBox = false;
                StartPosition = FormStartPosition.CenterScreen;
                Font = new Font("Microsoft YaHei UI", 10);
                Shown += (s, e) => tb.Focus();

                tb = new TextBox
                {
                    Multiline = true,
                    AcceptsReturn = true,
                    ScrollBars = ScrollBars.Vertical,
                    Bounds = new Rectangle(12, 12, 556, 196),
                    Font = new Font("Microsoft YaHei UI", 11),
                    Text = SafeReadCurrent()
                };
                Controls.Add(tb);

                var hint = new Label
                {
                    Text = "想自动输入的文字写在这里（可多行）。填好后点下面的「准备输入」。",
                    Bounds = new Rectangle(12, 214, 556, 20),
                    ForeColor = Color.DimGray
                };
                Controls.Add(hint);

                statusTxt = new Label
                {
                    Text = "",
                    Bounds = new Rectangle(12, 240, 420, 24),
                    ForeColor = Color.DarkGreen,
                    AutoEllipsis = true
                };
                Controls.Add(statusTxt);

                var arm = new Button { Text = "准备输入（下一次点击生效）", Bounds = new Rectangle(396, 280, 172, 36) };
                arm.Click += delegate { DoArm(); };

                var save = new Button { Text = "只保存", Bounds = new Rectangle(304, 280, 84, 36) };
                save.Click += delegate { DoSave(false); };

                var cancel = new Button { Text = "取消", Bounds = new Rectangle(212, 280, 84, 36), DialogResult = DialogResult.Cancel };
                CancelButton = cancel;
                AcceptButton = arm;
                Controls.Add(arm);
                Controls.Add(save);
                Controls.Add(cancel);
            }

            // 保存内容到 auto-input.txt
            bool DoSave(bool silent)
            {
                try
                {
                    File.WriteAllText(contentFile, tb.Text, new UTF8Encoding(true));
                    if (!silent) statusTxt.Text = "已保存 ✓（点「准备输入」即可使用）";
                    return true;
                }
                catch (Exception ex)
                {
                    statusTxt.Text = "";
                    MessageBox.Show("保存失败：" + ex.Message);
                    return false;
                }
            }

            void DoArm()
            {
                if (!DoSave(true)) return;
                Program.ArmOnce();
                Close();
            }
        }

        static Icon MakeIcon()
        {
            using (var bmp = new Bitmap(16, 16))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(Color.FromArgb(0, 110, 200)))
                        g.FillEllipse(b, 0, 0, 15, 15);
                    using (var f = new Font("Arial", 8, FontStyle.Bold))
                        g.DrawString("A", f, Brushes.White, 4, 2);
                }
                IntPtr h = bmp.GetHicon();
                using (Icon tmp = Icon.FromHandle(h))
                    return (Icon)tmp.Clone();
            }
        }

        // ================= 全局鼠标钩子：只在“真的按一下左键”时触发 =================
        const int WH_MOUSE_LL = 14;
        const uint WM_LBUTTONDOWN = 0x0201;

        static IntPtr _mouseHook;
        static LowLevelMouseProc _proc;

        delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnhookWindowsHookEx(IntPtr hhk);
        [DllImport("user32.dll")]
        static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        static bool InstallMouseHook()
        {
            _proc = MouseHookProc;   // 必须存成静态引用，防止被 GC 回收
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            return _mouseHook != IntPtr.Zero;
        }

        static IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && (uint)wParam == WM_LBUTTONDOWN)
            {
                var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                OnLeftButtonDown(info.pt);
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        static void OnLeftButtonDown(POINT pt)
        {
            try
            {
                if (!enabled || !armed) return;

                // 点在自己程序上（托盘菜单/设置窗口）不触发
                IntPtr hwnd = WindowFromPoint(pt);
                if (hwnd != IntPtr.Zero)
                {
                    uint procId;
                    GetWindowThreadProcessId(hwnd, out procId);
                    if (procId == (uint)Process.GetCurrentProcess().Id) return;
                }

                // 延迟一小会儿，等焦点落到目标上，再确认点的是文本框
                var worker = new Thread(delegate()
                {
                    try
                    {
                        Thread.Sleep(120);
                        if (!enabled || !armed) return;
                        AutomationElement el = AutomationElement.FocusedElement;
                        if (el == null) return;

                        var ct = el.Current.ControlType;
                        if (!(ct == ControlType.Edit || ct == ControlType.Document)) return;

                        if (el.Current.ProcessId == Process.GetCurrentProcess().Id) return;

                        // 密码框不输入，也不消耗这次准备
                        object pw = el.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty);
                        if (pw is bool && (bool)pw) return;

                        if (!IsStillFocused(el)) return;   // 焦点没停住就不输入，保留准备

                        string text = GetContent();
                        if (string.IsNullOrEmpty(text)) return;

                        Disarm();   // 用完这一次
                        if (modePaste) PasteInput(text); else SendUnicode(text);
                    }
                    catch { }
                }) { IsBackground = true };
                worker.Start();
            }
            catch { }
        }

        static bool IsStillFocused(AutomationElement el)
        {
            try
            {
                AutomationElement cur = AutomationElement.FocusedElement;
                if (cur == null) return false;
                if (object.ReferenceEquals(cur, el)) return true;
                return RuntimeIdOf(cur) == RuntimeIdOf(el);
            }
            catch { return false; }
        }

        static string RuntimeIdOf(AutomationElement el)
        {
            try { var id = el.GetRuntimeId(); if (id != null) return string.Join("-", id); } catch { }
            return el.Current.ClassName + "|" + el.Current.Name + "|" + el.Current.ProcessId;
        }

        // ================= 读取内容 =================
        static string GetContent()
        {
            if (!clipboardOnly && File.Exists(contentFile))
            {
                string s = ReadTextRobust(contentFile);
                if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
            try { return Clipboard.GetText().Trim(); } catch { return ""; }
        }

        // 宽容读取：UTF-8(带/不带BOM)、GBK 都能认出来
        static string ReadTextRobust(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                try { return Encoding.GetEncoding(936).GetString(bytes); }  // GBK
                catch { return Encoding.Default.GetString(bytes); }
            }
        }

        // ================= 输入文字 =================
        static void SendUnicode(string text)
        {
            text = text.Replace("\r\n", "\r").Replace("\n", "\r");
            const int CHUNK = 96;
            for (int i = 0; i < text.Length; i += CHUNK)
            {
                int n = Math.Min(CHUNK, text.Length - i);
                var arr = new INPUT[n * 2];
                for (int k = 0; k < n; k++)
                {
                    char c = text[i + k];
                    arr[k * 2]     = MakeUnicodeKey(c, false);
                    arr[k * 2 + 1] = MakeUnicodeKey(c, true);
                }
                SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
                Thread.Sleep(5);
            }
        }

        static INPUT MakeUnicodeKey(char c, bool up)
        {
            var inp = new INPUT { type = INPUT_KEYBOARD };
            inp.U.ki.wVk = 0;
            inp.U.ki.wScan = (ushort)c;
            inp.U.ki.dwFlags = (uint)(KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0));
            return inp;
        }

        // 剪贴板 + Ctrl+V 输入（中文、特殊字符最可靠）
        static void PasteInput(string text)
        {
            IDataObject old = null;
            try { old = Clipboard.GetDataObject(); } catch { }

            for (int i = 0; i < 5 && !TrySetClipboard(text); i++) Thread.Sleep(20);
            Thread.Sleep(30);
            CtrlV();
            Thread.Sleep(120);
            if (old != null) { try { Clipboard.SetDataObject(old, true); } catch { } }
        }

        static bool TrySetClipboard(string t)
        {
            try { Clipboard.SetText(t); return true; } catch { return false; }
        }

        static void CtrlV()
        {
            SendVKey(VK_CONTROL, false);
            SendVKey(VK_V, false);
            SendVKey(VK_V, true);
            SendVKey(VK_CONTROL, true);
        }

        static void SendVKey(ushort vk, bool up)
        {
            var inp = new INPUT { type = INPUT_KEYBOARD };
            inp.U.ki.wVk = vk;
            inp.U.ki.wScan = 0;
            inp.U.ki.dwFlags = (uint)(up ? KEYEVENTF_KEYUP : 0);
            SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(INPUT)));
        }
    }
}