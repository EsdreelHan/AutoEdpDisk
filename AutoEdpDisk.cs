using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AutoEdpDisk
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public class MainForm : Form
    {
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);
        delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")]
        static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);
        const uint GW_HWNDFIRST = 0;
        const uint GW_HWNDNEXT = 2;

        const int SW_MINIMIZE = 6;

        const int SW_RESTORE = 9;
        const uint WM_SETTEXT = 0x000C;
        const uint WM_KEYDOWN = 0x0100;
        const uint WM_KEYUP = 0x0101;
        const uint VK_RETURN = 0x0D;
        const uint WM_COMMAND = 0x0111;
        const uint WM_CLOSE = 0x0010;

        private NotifyIcon trayIcon;
        private TextBox logBox;
        private ManagementEventWatcher watcher;
        private System.Threading.Timer pollTimer;
        private HashSet<string> processedDrives = new HashSet<string>();
        private bool exitRequested = false;

        private string[] passwords = new string[] { "Sgcc1234+", "", "", "", "" };
        private int selectedMask = 1;  // bit 0=pwd1, bit 1=pwd2, etc
        private string exeName = "EdpEDisk.exe";
        private string configPath;
        private string bootDriveLetter = "";
        private bool loginSucceeded = false;
        private int loginRetryCount = 0;
        private readonly object launchLock = new object();
        private bool isLaunching = false;
        private bool autoStart = false;

        public MainForm()
        {
            configPath = Path.Combine(Application.StartupPath, "AutoEdpDisk.ini");
            LoadConfig();
            CheckAutoStartState();

            this.Text = "AutoEdpDisk v1.3 - YYH";
            this.Size = new Size(640, 460);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.MinimizeBox = true;
            this.MaximizeBox = true;
            this.FormClosing += MainForm_FormClosing;
            this.Resize += MainForm_Resize;

            CreateUI();
            CreateTrayIcon();

            AppendLog("=== AutoEdpDisk v1.3 \u542F\u52A8 (Author: YYH) ===");
            int pwdCount = 0;
            foreach (string p in passwords) { if (!string.IsNullOrEmpty(p)) pwdCount++; }
            AppendLog("\u5BC6\u7801\u6570: " + pwdCount + " \u4E2A, \u5DF2\u9009\u4E2D " + CountBits(selectedMask) + " \u4E2A");
            AppendLog("\u81EA\u52A8\u542F\u52A8: " + (autoStart ? "\u5DF2\u5F00\u542F" : "\u672A\u5F00\u542F"));

            ScanExistingDrives();
            StartWmiWatcher();
            pollTimer = new System.Threading.Timer(PollCallback, null, 1000, 3000);
        }

        void LoadConfig()
        {
            try
            {
                if (File.Exists(configPath))
                {
                    string[] lines = File.ReadAllLines(configPath, Encoding.UTF8);
                    foreach (var line in lines)
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith(";") || line.StartsWith("#"))
                            continue;
                        int idx = line.IndexOf('=');
                        if (idx < 0) continue;
                        string key = line.Substring(0, idx).Trim().ToLower();
                        string val = line.Substring(idx + 1).Trim();
                        if (key.StartsWith("password"))
                        {
                            int num = 0;
                            string numStr = key.Substring("password".Length);
                            if (int.TryParse(numStr, out num) && num >= 1 && num <= 5)
                                passwords[num - 1] = val;
                        }
                        else if (key == "exename") exeName = val;
                    }
                }
            }
            catch { }
        }

        void SaveConfig()
        {
            try
            {
                using (var sw = new StreamWriter(configPath, false, Encoding.UTF8))
                {
                    sw.WriteLine("; AutoEdpDisk config");
                    for (int i = 0; i < 5; i++)
                        sw.WriteLine("password" + (i + 1) + "=" + passwords[i]);
                    sw.WriteLine("selected=" + selectedMask);
                    sw.WriteLine("exeName=" + exeName);
                }
                AppendLog("\u914D\u7F6E\u5DF2\u4FDD\u5B58");
            }
            catch (Exception ex)
            {
                AppendLog("\u4FDD\u5B58\u5931\u8D25: " + ex.Message);
            }
        }

        void CheckAutoStartState()
        {
            try
            {
                string startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnkPath = Path.Combine(startupPath, "AutoEdpDisk.lnk");
                autoStart = File.Exists(lnkPath);
            }
            catch { autoStart = false; }
        }

        void SetAutoStart(bool enable)
        {
            try
            {
                string startupPath = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                string lnkPath = Path.Combine(startupPath, "AutoEdpDisk.lnk");
                if (enable)
                {
                    Type t = Type.GetTypeFromCLSID(new Guid("72C24DD5-D70A-438B-8A42-98424B88AFB8"));
                    dynamic shell = Activator.CreateInstance(t);
                    var shortcut = shell.CreateShortcut(lnkPath);
                    shortcut.TargetPath = Application.ExecutablePath;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(Application.ExecutablePath);
                    shortcut.Description = "AutoEdpDisk";
                    shortcut.Save();
                    Marshal.ReleaseComObject(shortcut);
                    Marshal.ReleaseComObject(shell);
                    AppendLog("\u5DF2\u6DFB\u52A0\u5230\u5F00\u673A\u81EA\u542F\u52A8");
                }
                else
                {
                    if (File.Exists(lnkPath)) File.Delete(lnkPath);
                    AppendLog("\u5DF2\u79FB\u9664\u5F00\u673A\u81EA\u542F\u52A8");
                }
                autoStart = enable;
            }
            catch (Exception ex)
            {
                AppendLog("\u81EA\u542F\u52A8\u8BBE\u7F6E\u5931\u8D25: " + ex.Message);
            }
        }

        void CreateUI()
        {
            logBox = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 9), BackColor = Color.Black,
                ForeColor = Color.LimeGreen, Dock = DockStyle.Fill, WordWrap = true
            };
            this.Controls.Add(logBox);

            var panel = new Panel { Dock = DockStyle.Bottom, Height = 40 };
            var btnClear = new Button { Text = "\u6E05\u7A7A\u65E5\u5FD7", Location = new Point(10, 8), Size = new Size(90, 26) };
            btnClear.Click += (s, e) => logBox.Clear();
            var btnSetting = new Button { Text = "\u8BBE\u7F6E", Location = new Point(110, 8), Size = new Size(70, 26) };
            btnSetting.Click += BtnSetting_Click;
            var btnAbout = new Button { Text = "\u5173\u4E8E", Location = new Point(200, 8), Size = new Size(70, 26) };
            btnAbout.Click += (s, e) => MessageBox.Show(
                "AutoEdpDisk v1.3\n\n\u52A0\u5BC6U\u76D8\u81EA\u52A8\u767B\u5F55\u5DE5\u5177\n\u652F\u6301\u591A\u5BC6\u7801\u5C1D\u8BD5\u3001\u81EA\u52A8\u6700\u5C0F\u5316\n\n\u4F5C\u8005: YYH",
                "\u5173\u4E8E", MessageBoxButtons.OK, MessageBoxIcon.Information);
            panel.Controls.Add(btnClear);
            panel.Controls.Add(btnSetting);
            panel.Controls.Add(btnAbout);
            this.Controls.Add(panel);
        }

        void CreateTrayIcon()
        {
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("\u663E\u793A\u7A97\u53E3", null, (s, e) => { Show(); WindowState = FormWindowState.Normal; });
            trayMenu.Items.Add("\u8BBE\u7F6E", null, (s, e) => BtnSetting_Click(null, null));
            trayMenu.Items.Add("-");
            trayMenu.Items.Add("\u9000\u51FA", null, (s, e) => { exitRequested = true; Application.Exit(); });

            trayIcon = new NotifyIcon
            {
                Icon = MakeFrogIcon(),
                Text = "AutoEdpDisk\n\u52A0\u5BC6U\u76D8\u81EA\u52A8\u767B\u5F55",
                ContextMenuStrip = trayMenu, Visible = true
            };
            trayIcon.DoubleClick += (s, e) => { Show(); WindowState = FormWindowState.Normal; };
        }

        Icon MakeFrogIcon()
        {
            var bmp = new Bitmap(32, 32);
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (var brush = new SolidBrush(Color.FromArgb(80, 200, 60)))
            using (var pen = new Pen(Color.FromArgb(40, 140, 30), 1.5f))
            {
                g.FillEllipse(brush, 4, 8, 24, 20); g.DrawEllipse(pen, 4, 8, 24, 20);
                g.FillEllipse(brush, 4, 2, 10, 10); g.FillEllipse(brush, 18, 2, 10, 10);
                g.DrawEllipse(pen, 4, 2, 10, 10); g.DrawEllipse(pen, 18, 2, 10, 10);
                g.FillEllipse(Brushes.White, 6, 4, 6, 6); g.FillEllipse(Brushes.White, 20, 4, 6, 6);
                g.FillEllipse(Brushes.Black, 8, 5, 4, 4); g.FillEllipse(Brushes.Black, 22, 5, 4, 4);
                using (var mp = new Pen(Color.FromArgb(40, 120, 30), 1.5f)) g.DrawArc(mp, 8, 18, 16, 8, 0, 180);
            }
            g.Dispose(); IntPtr hIcon = bmp.GetHicon(); bmp.Dispose();
            return Icon.FromHandle(hIcon);
        }

        void AppendLog(string msg)
        {
            if (logBox.InvokeRequired) { logBox.Invoke(new Action<string>(AppendLog), msg); return; }
            logBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + "\r\n");
            logBox.SelectionStart = logBox.TextLength;
            logBox.ScrollToCaret();
        }

        void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!exitRequested) { e.Cancel = true; Hide(); trayIcon.ShowBalloonTip(1000, "AutoEdpDisk", "\u7A0B\u5E8F\u5DF2\u6700\u5C0F\u5316", ToolTipIcon.Info); }
            else
            {
                trayIcon.Visible = false;
                if (watcher != null) { watcher.Stop(); watcher.Dispose(); }
                if (pollTimer != null) pollTimer.Dispose();
            }
        }

        void MainForm_Resize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Minimized) { Hide(); trayIcon.ShowBalloonTip(500, "AutoEdpDisk", "\u540E\u53F0\u8FD0\u884C\u4E2D", ToolTipIcon.Info); }
        }

        void BtnSetting_Click(object sender, EventArgs e)
        {
            using (var dlg = new Form())
            {
                dlg.Text = "\u8BBE\u7F6E";
                dlg.Size = new Size(430, 350);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false; dlg.MinimizeBox = false; dlg.ShowInTaskbar = false;

                CheckBox[] chks = new CheckBox[5];
                TextBox[] txts = new TextBox[5];
                for (int i = 0; i < 5; i++)
                {
                    chks[i] = new CheckBox
                    {
                        Text = "\u5BC6\u7801" + (i + 1),
                        Location = new Point(12, 15 + i * 32),
                        Size = new Size(65, 24),
                        Checked = ((selectedMask >> i) & 1) == 1
                    };
                    txts[i] = new TextBox { Text = passwords[i], Location = new Point(82, 13 + i * 32), Size = new Size(320, 22) };
                    dlg.Controls.Add(chks[i]);
                    dlg.Controls.Add(txts[i]);
                }

                var chkAuto = new CheckBox { Text = "\u5F00\u673A\u81EA\u52A8\u542F\u52A8", Location = new Point(82, 185), Size = new Size(200, 24), Checked = autoStart };
                var lblHint = new Label { Text = "\u6309\u987A\u5E8F\u5C1D\u8BD5\u52FE\u9009\u7684\u5BC6\u7801\uFF0C\u6210\u529F\u5373\u505C\u6B62", Location = new Point(82, 210), Size = new Size(320, 20), ForeColor = Color.Gray };
                var btnOk = new Button { Text = "\u786E\u5B9A", Location = new Point(160, 245), Size = new Size(80, 28), DialogResult = DialogResult.OK };
                var btnCancel = new Button { Text = "\u53D6\u6D88", Location = new Point(250, 245), Size = new Size(80, 28), DialogResult = DialogResult.Cancel };
                dlg.Controls.Add(chkAuto); dlg.Controls.Add(lblHint);
                dlg.Controls.Add(btnOk); dlg.Controls.Add(btnCancel);
                dlg.AcceptButton = btnOk; dlg.CancelButton = btnCancel;

                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    bool changed = false;
                    int mask = 0;
                    for (int i = 0; i < 5; i++)
                    {
                        string p = txts[i].Text.Trim();
                        if (passwords[i] != p) { passwords[i] = p; changed = true; }
                        if (chks[i].Checked) mask |= (1 << i);
                    }
                    selectedMask = mask;
                    if (changed) { SaveConfig(); AppendLog("\u5BC6\u7801\u5DF2\u66F4\u65B0"); }
                    AppendLog("\u5F53\u524D\u52FE\u9009 " + CountBits(selectedMask) + " \u4E2A\u5BC6\u7801");
                    if (chkAuto.Checked != autoStart) SetAutoStart(chkAuto.Checked);
                }
            }
        }

        // ============== Auto Login ==============

        void AutoLogin()
        {
            loginSucceeded = false;
            loginRetryCount = 0;
            AppendLog("等待登录窗口...");

            IntPtr hWnd = IntPtr.Zero;
            for (int retry = 0; retry < 15; retry++)
            {
                hWnd = FindEdpWindow();
                if (hWnd != IntPtr.Zero) break;
                if (retry < 2) { AppendLog("窗口未就绪，等待..."); }
                Thread.Sleep(1000);
            }

            if (hWnd == IntPtr.Zero)
            {
                AppendLog("未找到登录窗口(超时)");
                DumpAllWindows();
                return;
            }

            AppendLog("已找到登录窗口");

            // Try each selected password
            for (int i = 0; i < 5; i++)
            {
                if (((selectedMask >> i) & 1) == 0) continue;
                string pwd = passwords[i];
                if (string.IsNullOrEmpty(pwd)) continue;
                AppendLog("尝试第" + (i + 1) + "个密码");

                // Bring window to foreground and type password via SendKeys
                ShowWindow(hWnd, SW_RESTORE);
                SetForegroundWindow(hWnd);
                Thread.Sleep(200);

                // Clear field
                SendKeys.SendWait("{DELETE}");
                Thread.Sleep(100);

                // Type password
                SendKeys.SendWait(pwd.Replace("+", "{+}"));
                Thread.Sleep(300);

                // Press Enter to login
                SendKeys.SendWait("{ENTER}");
                Thread.Sleep(1500);

                // Check if login succeeded
                if (FindAnyEdpWindow() == IntPtr.Zero)
                {
                    loginSucceeded = true;
                    AppendLog("登录成功!");
                    MinimizeEdpWindow();
                    return;
                }

                loginRetryCount++;
                // Failed - try to dismiss error dialog (press Enter to click “确定”)
                AppendLog("密码错误，关闭提示...");
                SendKeys.SendWait("{ENTER}");
                Thread.Sleep(500);

                // Also try Alt+F4 as backup


                // Minimize login window for next attempt
                ShowWindow(hWnd, SW_MINIMIZE);
                Thread.Sleep(200);
            }

            AppendLog("密码尝试完毕");
            MinimizeEdpWindow();
        }

        // Find login window by multiple strategies
        IntPtr FindEdpWindow()
        {
            // Strategy 1: Try common titles used by EdpEDisk
            string[] titles = new string[] {
                "\u56FD\u5BB6\u7535\u7F51\u79FB\u52A8\u5B58\u50A8\u4ECB\u8D28\u7BA1\u7406\u7CFB\u7EDF-\u5B89\u5168\u76D8",
                "\u56FD\u5BB6\u7535\u7F51\u79FB\u52A8\u5B58\u50A8\u4ECB\u8D28\u7BA1\u7406\u7CFB\u7EDF\u5B89\u5168\u76D8",
                "\u767B\u5F55",
                "\u5BC6\u7801",
                "EdpEDisk",
                "\u6253\u6807\u7B7E\u5DE5\u5177"
            };
            foreach (string t in titles)
            {
                IntPtr h = FindWindow(null, t);
                if (h != IntPtr.Zero) return h;
            }

            // Strategy 2: Search by partial title match (contains "国家电网")
            IntPtr hwnd = IntPtr.Zero;
            IntPtr hCurrent = GetWindow(IntPtr.Zero, GW_HWNDFIRST);
            while (hCurrent != IntPtr.Zero)
            {
                var textSb = new StringBuilder(512);
                GetWindowText(hCurrent, textSb, textSb.Capacity);
                string title = textSb.ToString();
                if (title.Contains("\u56FD\u5BB6\u7535\u7F51") || title.Contains("Edp"))
                {
                    uint pid;
                    GetWindowThreadProcessId(hCurrent, out pid);
                    try
                    {
                        string pname = Process.GetProcessById((int)pid).ProcessName;
                        if (pname.ToLower().Contains("edp"))
                            return hCurrent;
                    }
                    catch { }
                    if (hCurrent != IntPtr.Zero) return hCurrent;
                }
                hCurrent = GetWindow(hCurrent, GW_HWNDNEXT);
            }

            // Strategy 3: Find any window from EdpEDisk process
            foreach (var p in Process.GetProcessesByName("EdpEDisk"))
            {
                if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
                // Enumerate all windows of the process
                hCurrent = GetWindow(IntPtr.Zero, GW_HWNDFIRST);
                while (hCurrent != IntPtr.Zero)
                {
                    uint pid;
                    GetWindowThreadProcessId(hCurrent, out pid);
                    if (pid == p.Id) return hCurrent;
                    hCurrent = GetWindow(hCurrent, GW_HWNDNEXT);
                }
            }

            return IntPtr.Zero;
        }

        IntPtr FindAnyEdpWindow()
        {
            return FindEdpWindow();
        }

        bool SendEnterVia(IntPtr hTarget)
        {
            PostMessage(hTarget, WM_KEYDOWN, (IntPtr)VK_RETURN, IntPtr.Zero);
            PostMessage(hTarget, WM_KEYUP, (IntPtr)VK_RETURN, IntPtr.Zero);
            Thread.Sleep(800);
            return FindAnyEdpWindow() == IntPtr.Zero;
        }

        IntPtr FindEditControl(IntPtr hParent)
        {
            IntPtr hEdit = FindWindowEx(hParent, IntPtr.Zero, "Edit", null);
            if (hEdit != IntPtr.Zero) return hEdit;
            EnumChildWindows(hParent, (child, lp) =>
            {
                var sb = new StringBuilder(256);
                GetClassName(child, sb, sb.Capacity);
                if (sb.ToString() == "Edit" || sb.ToString().ToLower().Contains("edit"))
                { hEdit = child; return false; }
                return true;
            }, IntPtr.Zero);
            return hEdit;
        }

        void DumpAllWindows()
        {
            try
            {
                AppendLog("--- \u5F53\u524D\u7A97\u53E3\u5217\u8868 ---");
                IntPtr h = GetWindow(IntPtr.Zero, GW_HWNDFIRST);
                while (h != IntPtr.Zero)
                {
                    var sb = new StringBuilder(512);
                    GetWindowText(h, sb, sb.Capacity);
                    string title = sb.ToString();
                    if (title.Length > 0)
                    {
                        var cls = new StringBuilder(128);
                        GetClassName(h, cls, cls.Capacity);
                        uint pid;
                        GetWindowThreadProcessId(h, out pid);
                        AppendLog("  [" + cls + "] \"" + title + "\" (PID:" + pid + ")");
                    }
                    h = GetWindow(h, GW_HWNDNEXT);
                    if (h == IntPtr.Zero) break;
                }
                AppendLog("--- \u5217\u8868\u7ED3\u675F ---");
            }
            catch (Exception ex) { AppendLog("\u6790\u679C\u5931\u8D25: " + ex.Message); }
        }
        int CountBits(int mask)
        {
            int c = 0;
            for (int i = 0; i < 5; i++)
                if ((mask & (1 << i)) != 0) c++;
            return c;
        }

        void OnLoginSuccess()
        {
            AppendLog("已登录成功");
            MinimizeEdpWindow();
        }


        void MinimizeEdpWindow()
        {
            foreach (var p in Process.GetProcessesByName("EdpEDisk"))
                if (p.MainWindowHandle != IntPtr.Zero) ShowWindow(p.MainWindowHandle, SW_MINIMIZE);
        }

        // ============== USB Detection ==============

        void ScanExistingDrives()
        {
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType == DriveType.Removable && drive.IsReady)
                    {
                        string exePath = Path.Combine(drive.RootDirectory.FullName, exeName);
                        if (File.Exists(exePath))
                        {
                            string key = drive.RootDirectory.FullName.TrimEnd('\\');
                            if (loginSucceeded) continue;
                            lock (launchLock)
                            if (processedDrives.Add(key) && !loginSucceeded)
                            { bootDriveLetter = key; AppendLog("\u53D1\u73B0U\u76D8: " + key); LaunchAndLogin(exePath); }
                        }
                    }
                }
            }
            catch (Exception ex) { AppendLog("\u626B\u63CF\u5931\u8D25: " + ex.Message); }
        }

        void StartWmiWatcher()
        {
            try
            {
                watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2"));
                watcher.EventArrived += OnUsbArrived;
                watcher.Start();
                AppendLog("USB \u76D1\u542C\u5DF2\u542F\u52A8");
            }
            catch (Exception ex) { AppendLog("WMI \u5931\u8D25: " + ex.Message); }
        }

        void OnUsbArrived(object sender, EventArrivedEventArgs e)
        {
            try
            {
                string driveName = "";
                var p = e.NewEvent.Properties["DriveName"];
                if (p != null && p.Value != null) driveName = p.Value.ToString();
                if (string.IsNullOrEmpty(driveName)) return;
                Thread.Sleep(3000);
                string exePath = driveName.TrimEnd('\\') + "\\" + exeName;
                if (File.Exists(exePath))
                {
                    string key = driveName.TrimEnd('\\');
                    if (loginSucceeded) return;
                    lock (launchLock)
                    if (processedDrives.Add(key) && !loginSucceeded)
                    { bootDriveLetter = key; AppendLog("USB\u63D2\u5165: " + driveName); LaunchAndLogin(exePath); }
                }
            }
            catch (Exception ex) { AppendLog("USB\u4E8B\u4EF6\u5931\u8D25: " + ex.Message); }
        }

        void PollCallback(object state)
        {
            try
            {
                List<string> currentRemovable = new List<string>();
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (drive.DriveType == DriveType.Removable && drive.IsReady)
                    {
                        currentRemovable.Add(drive.RootDirectory.FullName.TrimEnd('\\').ToUpper());
                        string exePath = Path.Combine(drive.RootDirectory.FullName, exeName);
                        if (File.Exists(exePath))
                        {
                            string key = drive.RootDirectory.FullName.TrimEnd('\\');
                            if (loginSucceeded) continue;
                            lock (launchLock)
                            if (processedDrives.Add(key) && !loginSucceeded)
                            { bootDriveLetter = key; AppendLog("\u53D1\u73B0U\u76D8(\u8F6E\u8BE2): " + key); LaunchAndLogin(exePath); }
                        }
                    }
                }
                if (!string.IsNullOrEmpty(bootDriveLetter))
                {
                    bool stillThere = false;
                    foreach (var d in DriveInfo.GetDrives())
                        if (d.RootDirectory.FullName.TrimEnd('\\').Equals(bootDriveLetter, StringComparison.OrdinalIgnoreCase))
                        { stillThere = true; break; }
                                    if (!stillThere)
                    {
                        AppendLog("U盘已拔出: " + bootDriveLetter);
                        foreach (var px in Process.GetProcessesByName("EdpEDisk"))
                        {
                            px.CloseMainWindow();
                            if (!px.WaitForExit(3000)) px.Kill();
                        }
                        foreach (var px in Process.GetProcessesByName("EdpEdc64"))
                        { try { px.Kill(); } catch { } }
                        bootDriveLetter = "";
                        AppendLog("Edp 进程已终止");
                    }
                }
                var toRemove = new List<string>();
                foreach (var key in processedDrives)
                {
                    bool found = false;
                    foreach (var ck in currentRemovable)
                        if (ck.Equals(key.ToUpper())) { found = true; break; }
                    if (!found) toRemove.Add(key);
                }
                foreach (var key in toRemove) processedDrives.Remove(key);

                if (!loginSucceeded && !isLaunching && !string.IsNullOrEmpty(bootDriveLetter))
                {
                    IntPtr h = FindEdpWindow();
                    if (h != IntPtr.Zero)
                    {
                        lock (launchLock)
                        if (!loginSucceeded)
                        {
                            isLaunching = true;
                            AppendLog("检测到未登录窗口，重试登录...");
                            AutoLogin();
                            isLaunching = false;
                        }
                    }
                }
            }
            catch (Exception ex) { AppendLog("\u8F6E\u8BE2\u5F02\u5E38: " + ex.Message); }
        }

                                void CloseErrorDialogs()
        {
            HashSet<uint> edpPids = new HashSet<uint>();
            foreach (var p in Process.GetProcessesByName("EdpEDisk"))
                edpPids.Add((uint)p.Id);
            if (edpPids.Count == 0) return;

            IntPtr hLogin = FindEdpWindow();
            IntPtr hCur = GetWindow(IntPtr.Zero, GW_HWNDFIRST);
            int closed = 0;
            while (hCur != IntPtr.Zero)
            {
                uint pid;
                GetWindowThreadProcessId(hCur, out pid);
                if (edpPids.Contains(pid) && hCur != hLogin)
                {
                    var cls = new StringBuilder(64);
                    GetClassName(hCur, cls, cls.Capacity);
                    string c = cls.ToString();
                    if (c == "#32770") // dialog box
                    {
                        // Check if this dialog contains "密码不正确" text
                        StringBuilder textSb = new StringBuilder(1024);
                        GetWindowText(hCur, textSb, textSb.Capacity);
                        string title = textSb.ToString();
                        // Also check child controls for the text
                        string childText = GetDialogChildText(hCur);
                        if (childText.Contains("\u5BC6\u7801\u4E0D\u6B63\u786E") || title.Contains("\u5BC6\u7801\u4E0D\u6B63\u786E"))
                        {
                            AppendLog("\u5173\u95ED: \u5BC6\u7801\u4E0D\u6B63\u786E");
                            SendMessage(hCur, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            closed++;
                        }
                    }
                }
                hCur = GetWindow(hCur, GW_HWNDNEXT);
                if (hCur == IntPtr.Zero) break;
            }
        }

        string GetDialogChildText(IntPtr hDlg)
        {
            StringBuilder result = new StringBuilder(1024);
            EnumChildWindows(hDlg, (child, lp) =>
            {
                var sb = new StringBuilder(256);
                GetWindowText(child, sb, sb.Capacity);
                if (sb.Length > 0)
                {
                    if (result.Length > 0) result.Append(" ");
                    result.Append(sb.ToString());
                }
                return true;
            }, IntPtr.Zero);
            return result.ToString();
        }

        void LaunchAndLogin(string exePath)
        {
            try { AppendLog("\u542F\u52A8: " + exePath); Process.Start(exePath); Thread.Sleep(4000); AutoLogin(); }
            catch (Exception ex) { AppendLog("\u542F\u52A8\u5931\u8D25: " + ex.Message); }
        }
    }
}
