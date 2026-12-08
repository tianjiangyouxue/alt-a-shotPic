// ============================================================
//  AltAShot —— Alt+A 截图工具
//  · 全局热键 Alt+A,拖拽选区截图
//  · 截图自动复制到剪贴板,可选自动保存 PNG
//  · 常驻系统托盘,支持开机自启
// ============================================================
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AltAShot
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main(string[] args)
        {
            // 构建辅助:导出多尺寸 .ico(编译时嵌入 exe)
            if (args.Length >= 2 && string.Equals(args[0], "--export-icon", StringComparison.OrdinalIgnoreCase))
            {
                IconWriter.Export(args[1]);
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\AltAShot_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("Alt+A 截图工具已经在运行。\n\n按 Alt+A 即可截图,或双击托盘图标。",
                        "Alt+A 截图", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                using (TrayApp app = new TrayApp())
                {
                    Application.Run(app);
                }

                GC.KeepAlive(mutex);
            }
        }
    }

    // ------------------------------------------------------------
    //  托盘应用主体
    // ------------------------------------------------------------
    internal sealed class TrayApp : ApplicationContext
    {
        private const int HotkeyId = 1;
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AltAShot";

        private readonly HotkeyWindow _hotkeyWindow;
        private readonly NotifyIcon _tray;
        private readonly Icon _icon;
        private readonly ToolStripMenuItem _captureItem;
        private ToolStripMenuItem _autoSaveItem;
        private ToolStripMenuItem _startupItem;
        private bool _hotkeyOk;
        private bool _capturing;
        private uint _hotkeyMods;
        private uint _hotkeyVk;

        public TrayApp()
        {
            LoadHotkeySettings();

            _icon = AppIcon.Create(32);
            _hotkeyWindow = new HotkeyWindow();
            _hotkeyWindow.HotkeyPressed += OnHotkeyPressed;

            _tray = new NotifyIcon();
            _tray.Icon = _icon;
            _tray.Text = "截图工具";
            _tray.Visible = true;
            _tray.DoubleClick += OnTrayDoubleClick;

            ContextMenuStrip menu = new ContextMenuStrip();

            _captureItem = new ToolStripMenuItem("截图");
            _captureItem.Font = new Font(menu.Font, FontStyle.Bold);
            _captureItem.Click += OnCaptureClick;
            menu.Items.Add(_captureItem);

            ToolStripMenuItem hotkeyItem = new ToolStripMenuItem("设置快捷键...");
            hotkeyItem.Click += OnHotkeySettingsClick;
            menu.Items.Add(hotkeyItem);

            menu.Items.Add(new ToolStripSeparator());

            _autoSaveItem = new ToolStripMenuItem("截图后自动保存 PNG");
            _autoSaveItem.Checked = Settings.AutoSave;
            _autoSaveItem.Click += OnAutoSaveClick;
            menu.Items.Add(_autoSaveItem);

            ToolStripMenuItem openItem = new ToolStripMenuItem("打开保存文件夹");
            openItem.Click += OnOpenFolderClick;
            menu.Items.Add(openItem);

            menu.Items.Add(new ToolStripSeparator());

            _startupItem = new ToolStripMenuItem("开机自动启动");
            _startupItem.Checked = IsStartupEnabled();
            _startupItem.Click += OnStartupClick;
            menu.Items.Add(_startupItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += OnExitClick;
            menu.Items.Add(exitItem);

            menu.Opening += OnMenuOpening;
            _tray.ContextMenuStrip = menu;

            TryRegisterHotkey();
            UpdateHotkeyText();
            RepairStartupPath();
            ShowFirstRunTip();
        }

        // ---------- 热键 ----------

        private void LoadHotkeySettings()
        {
            _hotkeyMods = Settings.HotkeyMods;
            _hotkeyVk = Settings.HotkeyVk;
            // 无配置或配置无效时回退默认 Alt+A
            if ((_hotkeyMods & 0x000F) == 0 || _hotkeyVk == 0)
            {
                _hotkeyMods = NativeMethods.MOD_ALT;
                _hotkeyVk = (uint)Keys.A;
            }
        }

        private bool TryRegisterCurrent()
        {
            return NativeMethods.RegisterHotKey(_hotkeyWindow.Handle, HotkeyId,
                _hotkeyMods | NativeMethods.MOD_NOREPEAT, _hotkeyVk);
        }

        private void TryRegisterHotkey()
        {
            _hotkeyOk = TryRegisterCurrent();
        }

        private void UpdateHotkeyText()
        {
            string text = HotkeyText.Format(_hotkeyMods, _hotkeyVk);
            _captureItem.Text = "截图    " + text;
            _tray.Text = text + " 截图";
        }

        private void OnHotkeySettingsClick(object sender, EventArgs e)
        {
            using (HotkeyForm dlg = new HotkeyForm(_hotkeyMods, _hotkeyVk))
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                ApplyHotkey(dlg.Modifiers, dlg.VirtualKey);
            }
        }

        private void ApplyHotkey(uint mods, uint vk)
        {
            uint oldMods = _hotkeyMods;
            uint oldVk = _hotkeyVk;

            if (_hotkeyOk)
            {
                NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
                _hotkeyOk = false;
            }

            _hotkeyMods = mods;
            _hotkeyVk = vk;
            _hotkeyOk = TryRegisterCurrent();

            if (!_hotkeyOk)
            {
                // 新组合被占用或系统保留:回滚旧组合
                _hotkeyMods = oldMods;
                _hotkeyVk = oldVk;
                _hotkeyOk = TryRegisterCurrent();
                _tray.ShowBalloonTip(5000, "快捷键不可用",
                    HotkeyText.Format(mods, vk) + " 已被其他程序占用或系统保留,已恢复为 " +
                    HotkeyText.Format(oldMods, oldVk) + "。",
                    ToolTipIcon.Warning);
                return;
            }

            Settings.HotkeyMods = mods;
            Settings.HotkeyVk = vk;
            UpdateHotkeyText();
            _tray.ShowBalloonTip(3000, "快捷键已更新",
                "按 " + HotkeyText.Format(mods, vk) + " 截图。", ToolTipIcon.Info);
        }

        private void OnMenuOpening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // 被 QQ/微信 等占用后,关闭占用程序,右键托盘即可自动恢复
            if (!_hotkeyOk)
            {
                TryRegisterHotkey();
                if (_hotkeyOk)
                {
                    string hotkey = HotkeyText.Format(_hotkeyMods, _hotkeyVk);
                    _tray.ShowBalloonTip(3000, "快捷键已恢复", "热键 " + hotkey + " 现在可以使用了。", ToolTipIcon.Info);
                }
            }
        }

        private void OnHotkeyPressed()
        {
            BeginCapture();
        }

        // ---------- 截图流程 ----------

        private void BeginCapture()
        {
            if (_capturing) return;
            _capturing = true;
            try
            {
                Rectangle vs = SystemInformation.VirtualScreen;
                if (vs.Width <= 0 || vs.Height <= 0) return;

                Bitmap full = null;
                try
                {
                    full = CaptureScreen(vs);
                    using (OverlayForm overlay = new OverlayForm(full, vs))
                    {
                        full = null; // 由 overlay 负责释放
                        if (overlay.ShowDialog() == DialogResult.OK && overlay.Result != null)
                        {
                            FinishCapture(overlay.Result);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _tray.ShowBalloonTip(5000, "截图失败", ex.Message, ToolTipIcon.Error);
                }
                finally
                {
                    if (full != null) full.Dispose();
                }
            }
            finally
            {
                _capturing = false;
            }
        }

        private static Bitmap CaptureScreen(Rectangle vs)
        {
            Bitmap bmp = new Bitmap(vs.Width, vs.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(vs.Left, vs.Top, 0, 0, vs.Size, CopyPixelOperation.SourceCopy);
            }
            return bmp;
        }

        private void FinishCapture(Bitmap shot)
        {
            try
            {
                string savedPath = null;
                if (Settings.AutoSave)
                {
                    try
                    {
                        savedPath = SaveShot(shot);
                    }
                    catch (Exception ex)
                    {
                        _tray.ShowBalloonTip(5000, "保存失败", ex.Message, ToolTipIcon.Error);
                    }
                }

                bool copied = CopyToClipboard(shot, savedPath);

                if (!copied)
                {
                    _tray.ShowBalloonTip(5000, "复制到剪贴板失败",
                        "可能有其他程序正在占用剪贴板。",
                        ToolTipIcon.Warning);
                }
            }
            finally
            {
                shot.Dispose();
            }
        }

        private static bool CopyToClipboard(Bitmap image, string filePath)
        {
            // 以 Win32 原生方式同时放置:
            //   CF_DIB + "PNG"     -> 图片(Claude Code 的 Alt+V、浏览器、聊天软件)
            //   CF_UNICODETEXT/CF_HDROP -> 图片文件路径(终端 Ctrl+V,Claude 按路径读图)
            byte[] dib = BitmapToDib(image);
            byte[] png = BitmapToPng(image);
            byte[] text = null;
            byte[] fileDrop = null;
            if (!string.IsNullOrEmpty(filePath))
            {
                text = Encoding.Unicode.GetBytes(filePath + "\0");
                fileDrop = BuildFileDrop(filePath);
            }

            for (int i = 0; i < 6; i++)
            {
                if (NativeClipboard.TrySetImage(dib, png, text, fileDrop)) return true;
                Thread.Sleep(60);
            }
            return false;
        }

        // CF_HDROP:DROPFILES 结构(20 字节)+ UTF-16 文件列表(双 \0 结尾)
        private static byte[] BuildFileDrop(string path)
        {
            byte[] files = Encoding.Unicode.GetBytes(path + "\0\0");
            byte[] data = new byte[20 + files.Length];
            BitConverter.GetBytes(20).CopyTo(data, 0);  // pFiles:文件列表偏移
            BitConverter.GetBytes(0).CopyTo(data, 12);  // fNC = FALSE
            BitConverter.GetBytes(1).CopyTo(data, 16);  // fWide = TRUE
            Buffer.BlockCopy(files, 0, data, 20, files.Length);
            return data;
        }

        private static byte[] BitmapToPng(Bitmap image)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                image.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }

        // BMP 文件去掉 14 字节文件头即为 CF_DIB
        private static byte[] BitmapToDib(Bitmap image)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                image.Save(ms, ImageFormat.Bmp);
                byte[] all = ms.ToArray();
                byte[] dib = new byte[all.Length - 14];
                Buffer.BlockCopy(all, 14, dib, 0, dib.Length);
                return dib;
            }
        }

        private static string SaveShot(Bitmap shot)
        {
            string dir = Settings.SaveDir;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "Shot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png");
            shot.Save(path, ImageFormat.Png);
            return path;
        }

        // ---------- 菜单事件 ----------

        private void OnCaptureClick(object sender, EventArgs e)
        {
            BeginCapture();
        }

        private void OnTrayDoubleClick(object sender, EventArgs e)
        {
            BeginCapture();
        }

        private void OnAutoSaveClick(object sender, EventArgs e)
        {
            _autoSaveItem.Checked = !_autoSaveItem.Checked;
            Settings.AutoSave = _autoSaveItem.Checked;
        }

        private void OnOpenFolderClick(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(Settings.SaveDir);
                Process.Start("explorer.exe", "\"" + Settings.SaveDir + "\"");
            }
            catch (Exception ex)
            {
                _tray.ShowBalloonTip(5000, "打开文件夹失败", ex.Message, ToolTipIcon.Error);
            }
        }

        private void OnStartupClick(object sender, EventArgs e)
        {
            _startupItem.Checked = !_startupItem.Checked;
            try
            {
                SetStartup(_startupItem.Checked);
            }
            catch (Exception ex)
            {
                _startupItem.Checked = !_startupItem.Checked;
                _tray.ShowBalloonTip(5000, "设置自启动失败", ex.Message, ToolTipIcon.Error);
            }
        }

        private void OnExitClick(object sender, EventArgs e)
        {
            _tray.Visible = false;
            ExitThread();
        }

        // ---------- 开机自启 ----------

        private static bool IsStartupEnabled()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
            {
                return k != null && k.GetValue(RunValueName) != null;
            }
        }

        private static void SetStartup(bool enabled)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (enabled)
                {
                    k.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"",
                        RegistryValueKind.String);
                }
                else
                {
                    k.DeleteValue(RunValueName, false);
                }
            }
        }

        // 程序被移动过目录时,自动修正自启路径
        private static void RepairStartupPath()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                {
                    if (k == null) return;
                    string v = k.GetValue(RunValueName) as string;
                    if (v == null) return;
                    string expected = "\"" + Application.ExecutablePath + "\"";
                    if (!string.Equals(v, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        SetStartup(true);
                    }
                }
            }
            catch
            {
            }
        }

        // ---------- 首次运行提示 ----------

        private void ShowFirstRunTip()
        {
            bool seen;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Settings.RegPath))
            {
                seen = k != null && Convert.ToInt32(k.GetValue("ShownTip", 0)) == 1;
            }

            if (!seen || !_hotkeyOk)
            {
                string hotkey = HotkeyText.Format(_hotkeyMods, _hotkeyVk);
                if (_hotkeyOk)
                {
                    _tray.ShowBalloonTip(6000, "截图工具已就绪",
                        "按 " + hotkey + " 开始截图,双击托盘图标也可以。截图会复制到剪贴板并存一份 PNG。",
                        ToolTipIcon.Info);
                }
                else
                {
                    _tray.ShowBalloonTip(8000, hotkey + " 被其他程序占用",
                        "常见于 QQ / 微信。可右键托盘图标直接截图,或用“设置快捷键...”换一个组合键。",
                        ToolTipIcon.Warning);
                }

                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Settings.RegPath))
                {
                    k.SetValue("ShownTip", 1, RegistryValueKind.DWord);
                }
            }
        }

        // ---------- 清理 ----------

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_hotkeyOk)
                {
                    NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
                }
                _hotkeyWindow.Dispose();
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                }
                if (_icon != null) _icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------
    //  全局热键消息窗口(隐藏)
    // ------------------------------------------------------------
    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        public event Action HotkeyPressed;

        public HotkeyWindow()
        {
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                Action handler = HotkeyPressed;
                if (handler != null) handler();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    // ------------------------------------------------------------
    //  全屏选区窗口
    // ------------------------------------------------------------
    internal sealed class OverlayForm : Form
    {
        private readonly Bitmap _full;
        private readonly Bitmap _dimmed;
        private Point _start;
        private Point _current;
        private bool _selecting;

        public Bitmap Result;

        public OverlayForm(Bitmap full, Rectangle virtualScreen)
        {
            _full = full;
            _dimmed = Dim(full);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            DoubleBuffered = true;
            BackColor = Color.Black;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00080000;    // WS_SYSMENU:避免 Alt 键激活系统菜单
                cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW:不出现在 Alt+Tab
                return cp;
            }
        }

        // 生成暗化版本(保留背景轮廓)
        private static Bitmap Dim(Bitmap src)
        {
            Bitmap dst = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(dst))
            {
                ColorMatrix cm = new ColorMatrix(new float[][]
                {
                    new float[] { 0.55f, 0f, 0f, 0f, 0f },
                    new float[] { 0f, 0.55f, 0f, 0f, 0f },
                    new float[] { 0f, 0f, 0.55f, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 1f, 0f },
                    new float[] { 0f, 0f, 0f, 0f, 1f }
                });
                using (ImageAttributes ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(cm);
                    g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height),
                        0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            BringToFront();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(_dimmed, 0, 0);

            Rectangle sel = GetSelection();
            if (_selecting && sel.Width > 0 && sel.Height > 0)
            {
                Rectangle safe = Rectangle.Intersect(sel, new Rectangle(0, 0, _full.Width, _full.Height));
                if (safe.Width > 0 && safe.Height > 0)
                {
                    g.DrawImage(_full, safe, safe, GraphicsUnit.Pixel);
                    using (Pen pen = new Pen(Color.FromArgb(255, 0, 160, 255), 1f))
                    {
                        g.DrawRectangle(pen, sel.X, sel.Y, sel.Width, sel.Height);
                    }
                    DrawSizeLabel(g, sel);
                }
            }
            else
            {
                DrawHint(g);
            }
        }

        private Rectangle GetSelection()
        {
            int x1 = Math.Min(_start.X, _current.X);
            int y1 = Math.Min(_start.Y, _current.Y);
            int x2 = Math.Max(_start.X, _current.X);
            int y2 = Math.Max(_start.Y, _current.Y);
            return new Rectangle(x1, y1, x2 - x1, y2 - y1);
        }

        private void DrawSizeLabel(Graphics g, Rectangle sel)
        {
            string text = sel.Width + " × " + sel.Height;
            Font font = SystemFonts.MessageBoxFont;
            SizeF ts = g.MeasureString(text, font);
            float w = ts.Width + 10f;
            float h = ts.Height + 2f;
            float x = sel.X;
            float y = sel.Y - h - 4f;
            if (y < 2f) y = sel.Y + 4f;
            if (x + w > ClientSize.Width - 2f) x = ClientSize.Width - w - 2f;
            if (x < 2f) x = 2f;

            using (SolidBrush bg = new SolidBrush(Color.FromArgb(215, 18, 18, 18)))
            {
                g.FillRectangle(bg, x, y, w, h);
            }
            using (SolidBrush fg = new SolidBrush(Color.White))
            {
                g.DrawString(text, font, fg, x + 5f, y + 1f);
            }
        }

        private void DrawHint(Graphics g)
        {
            const string hint = "拖动鼠标选择截图区域    Esc / 右键 取消";
            Font font = SystemFonts.MessageBoxFont;
            SizeF ts = g.MeasureString(hint, font);
            float w = ts.Width + 24f;
            float h = ts.Height + 14f;
            float x = (ClientSize.Width - w) / 2f;
            float y = 40f;
            if (x < 0f) x = 0f;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = DrawUtil.RoundedRect(new RectangleF(x, y, w, h), 6f))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(220, 20, 20, 20)))
            {
                g.FillPath(bg, path);
            }
            using (SolidBrush fg = new SolidBrush(Color.White))
            {
                g.DrawString(hint, font, fg, x + 12f, y + 7f);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Cancel();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                Cancel();
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                _selecting = true;
                _start = e.Location;
                _current = e.Location;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_selecting)
            {
                _current = e.Location;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _selecting)
            {
                _selecting = false;
                _current = e.Location;
                Rectangle sel = Rectangle.Intersect(GetSelection(),
                    new Rectangle(0, 0, _full.Width, _full.Height));
                if (sel.Width < 4 || sel.Height < 4)
                {
                    Cancel(); // 单击(未拖动)视为取消
                    return;
                }
                Result = _full.Clone(sel, _full.PixelFormat);
                DialogResult = DialogResult.OK;
                Close();
            }
            base.OnMouseUp(e);
        }

        private void Cancel()
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_dimmed != null) _dimmed.Dispose();
                if (_full != null) _full.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------
    //  快捷键设置对话框(按键捕获)
    // ------------------------------------------------------------
    internal sealed class HotkeyForm : Form
    {
        private readonly Label _keyLabel;
        private readonly Label _hint;
        private uint _mods;
        private uint _vk;

        public uint Modifiers { get { return _mods; } }
        public uint VirtualKey { get { return _vk; } }

        public HotkeyForm(uint mods, uint vk)
        {
            _mods = mods;
            _vk = vk;

            float s = GetUiScale();

            Text = "设置快捷键";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Scaled(380, s), Scaled(200, s));
            Font = SystemFonts.MessageBoxFont;
            KeyPreview = true;
            TopMost = true;

            Label title = new Label();
            title.Text = "按下新的截图快捷键";
            title.AutoSize = true;
            title.Location = new Point(Scaled(16, s), Scaled(14, s));
            Controls.Add(title);

            _keyLabel = new Label();
            _keyLabel.Text = HotkeyText.Format(_mods, _vk);
            _keyLabel.Font = new Font(Font.FontFamily, 16f, FontStyle.Bold);
            _keyLabel.TextAlign = ContentAlignment.MiddleCenter;
            _keyLabel.BorderStyle = BorderStyle.FixedSingle;
            _keyLabel.BackColor = Color.White;
            _keyLabel.Location = new Point(Scaled(16, s), Scaled(44, s));
            _keyLabel.Size = new Size(ClientSize.Width - Scaled(32, s), Scaled(58, s));
            Controls.Add(_keyLabel);

            _hint = new Label();
            _hint.Text = "需包含 Ctrl / Alt / Shift / Win 中至少一个";
            _hint.ForeColor = Color.DimGray;
            _hint.AutoSize = false;
            _hint.Location = new Point(Scaled(16, s), Scaled(110, s));
            _hint.Size = new Size(ClientSize.Width - Scaled(32, s), Scaled(22, s));
            Controls.Add(_hint);

            Button ok = new Button();
            ok.Text = "确定";
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(ClientSize.Width - Scaled(174, s), Scaled(152, s));
            ok.Size = new Size(Scaled(74, s), Scaled(30, s));
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(ClientSize.Width - Scaled(92, s), Scaled(152, s));
            cancel.Size = new Size(Scaled(74, s), Scaled(30, s));
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            Keys key = e.KeyCode & Keys.KeyCode;
            if (key == Keys.None || key == Keys.ProcessKey) return;
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu ||
                key == Keys.LWin || key == Keys.RWin)
                return;

            uint mods = 0;
            Keys mk = Control.ModifierKeys;
            if ((mk & Keys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
            if ((mk & Keys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
            if ((mk & Keys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
            if (IsWinKeyDown()) mods |= NativeMethods.MOD_WIN;

            if (mods == 0)
            {
                if (key == Keys.Escape || key == Keys.Enter) return; // 交给对话框按钮
                _hint.Text = "快捷键需包含 Ctrl / Alt / Shift / Win 至少一个";
                _hint.ForeColor = Color.Red;
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            _mods = mods;
            _vk = (uint)key;
            _keyLabel.Text = HotkeyText.Format(_mods, _vk);
            _hint.Text = "需包含 Ctrl / Alt / Shift / Win 中至少一个";
            _hint.ForeColor = Color.DimGray;
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private static bool IsWinKeyDown()
        {
            return (NativeMethods.GetAsyncKeyState(0x5B) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState(0x5C) & 0x8000) != 0;
        }

        private static float GetUiScale()
        {
            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            int dpi = 96;
            if (hdc != IntPtr.Zero)
            {
                dpi = NativeMethods.GetDeviceCaps(hdc, 88); // LOGPIXELSX
                NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
            }
            if (dpi <= 0) dpi = 96;
            return dpi / 96f;
        }

        private static int Scaled(int value, float scale)
        {
            return (int)Math.Round(value * scale);
        }
    }

    // ------------------------------------------------------------
    //  快捷键显示文本
    // ------------------------------------------------------------
    internal static class HotkeyText
    {
        public static string Format(uint mods, uint vk)
        {
            StringBuilder sb = new StringBuilder();
            if ((mods & NativeMethods.MOD_CONTROL) != 0) sb.Append("Ctrl+");
            if ((mods & NativeMethods.MOD_ALT) != 0) sb.Append("Alt+");
            if ((mods & NativeMethods.MOD_SHIFT) != 0) sb.Append("Shift+");
            if ((mods & NativeMethods.MOD_WIN) != 0) sb.Append("Win+");
            sb.Append(KeyName(vk));
            return sb.ToString();
        }

        public static string KeyName(uint vk)
        {
            if (vk >= (uint)Keys.A && vk <= (uint)Keys.Z)
                return ((char)vk).ToString();
            if (vk >= (uint)Keys.D0 && vk <= (uint)Keys.D9)
                return ((char)('0' + (vk - (uint)Keys.D0))).ToString();
            if (vk >= (uint)Keys.NumPad0 && vk <= (uint)Keys.NumPad9)
                return "Num" + (vk - (uint)Keys.NumPad0);
            return ((Keys)vk).ToString();
        }
    }

    // ------------------------------------------------------------
    //  Native 调用
    // ------------------------------------------------------------
    internal static class NativeMethods
    {
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern int GetDeviceCaps(IntPtr hdc, int nIndex);
    }

    // ------------------------------------------------------------
    //  剪贴板(Win32 原生:CF_DIB + PNG,兼容 Claude Code 等程序)
    // ------------------------------------------------------------
    internal static class NativeClipboard
    {
        private const uint CF_UNICODETEXT = 13;
        private const uint CF_HDROP = 15;
        private const uint CF_DIB = 8;
        private const uint GMEM_MOVEABLE = 0x0002;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        public static bool TrySetImage(byte[] dib, byte[] png, byte[] text, byte[] fileDrop)
        {
            IntPtr hDib = IntPtr.Zero;
            IntPtr hPng = IntPtr.Zero;
            IntPtr hText = IntPtr.Zero;
            IntPtr hDrop = IntPtr.Zero;
            bool opened = false;
            try
            {
                hDib = AllocCopy(dib);
                hPng = AllocCopy(png);
                if (hDib == IntPtr.Zero || hPng == IntPtr.Zero) return false;

                if (text != null)
                {
                    hText = AllocCopy(text);
                    if (hText == IntPtr.Zero) return false;
                }
                if (fileDrop != null)
                {
                    hDrop = AllocCopy(fileDrop);
                    if (hDrop == IntPtr.Zero) return false;
                }

                opened = OpenClipboard(IntPtr.Zero);
                if (!opened) return false;
                if (!EmptyClipboard()) return false;

                if (SetClipboardData(CF_DIB, hDib) == IntPtr.Zero) return false;
                hDib = IntPtr.Zero; // 所有权已移交系统

                uint pngFormat = RegisterClipboardFormat("PNG");
                if (pngFormat != 0 && SetClipboardData(pngFormat, hPng) != IntPtr.Zero)
                {
                    hPng = IntPtr.Zero;
                }

                // 文件路径:终端 Ctrl+V / 文件拖放
                if (hText != IntPtr.Zero && SetClipboardData(CF_UNICODETEXT, hText) != IntPtr.Zero)
                {
                    hText = IntPtr.Zero;
                }
                if (hDrop != IntPtr.Zero && SetClipboardData(CF_HDROP, hDrop) != IntPtr.Zero)
                {
                    hDrop = IntPtr.Zero;
                }

                return true;
            }
            finally
            {
                if (opened) CloseClipboard();
                if (hDib != IntPtr.Zero) GlobalFree(hDib);
                if (hPng != IntPtr.Zero) GlobalFree(hPng);
                if (hText != IntPtr.Zero) GlobalFree(hText);
                if (hDrop != IntPtr.Zero) GlobalFree(hDrop);
            }
        }

        private static IntPtr AllocCopy(byte[] data)
        {
            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, new UIntPtr((uint)data.Length));
            if (hMem == IntPtr.Zero) return IntPtr.Zero;
            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return IntPtr.Zero;
            }
            Marshal.Copy(data, 0, ptr, data.Length);
            GlobalUnlock(hMem);
            return hMem;
        }
    }

    // ------------------------------------------------------------
    //  设置(注册表 HKCU\Software\AltAShot)
    // ------------------------------------------------------------
    internal static class Settings
    {
        public const string RegPath = @"Software\AltAShot";

        // 快捷键修饰键(MOD_ALT / MOD_CONTROL / MOD_SHIFT / MOD_WIN 组合)
        public static uint HotkeyMods
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return 0;
                    object v = k.GetValue("HotkeyMods");
                    return v == null ? 0u : (uint)Convert.ToInt32(v);
                }
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    k.SetValue("HotkeyMods", (int)value, RegistryValueKind.DWord);
                }
            }
        }

        // 主键虚拟键码(VK_A = 0x41)
        public static uint HotkeyVk
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return 0;
                    object v = k.GetValue("HotkeyVk");
                    return v == null ? 0u : (uint)Convert.ToInt32(v);
                }
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    k.SetValue("HotkeyVk", (int)value, RegistryValueKind.DWord);
                }
            }
        }

        public static bool AutoSave
        {
            get
            {
                // 默认开启:截图落盘后剪贴板才能提供图片路径(Ctrl+V 粘贴路径给 Claude)
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k == null) return true;
                    object v = k.GetValue("AutoSave");
                    if (v == null) return true;
                    return Convert.ToInt32(v) == 1;
                }
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RegPath))
                {
                    k.SetValue("AutoSave", value ? 1 : 0, RegistryValueKind.DWord);
                }
            }
        }

        public static string SaveDir
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RegPath))
                {
                    if (k != null)
                    {
                        string v = k.GetValue("SaveDir") as string;
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "AltAShot");
            }
        }
    }

    // ------------------------------------------------------------
    //  托盘图标绘制
    // ------------------------------------------------------------
    internal static class AppIcon
    {
        public static Bitmap Draw(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                float s = size / 32f;
                RectangleF rect = new RectangleF(1.5f * s, 1.5f * s, 29f * s, 29f * s);
                using (GraphicsPath path = DrawUtil.RoundedRect(rect, 7.5f * s))
                using (LinearGradientBrush brush = new LinearGradientBrush(
                    new RectangleF(0f, 0f, size, size),
                    Color.FromArgb(255, 0, 156, 255),
                    Color.FromArgb(255, 0, 84, 190), 90f))
                {
                    g.FillPath(brush, path);
                }

                using (Pen pen = new Pen(Color.White, 3.4f * s))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 16f * s, 8.5f * s, 16f * s, 23.5f * s);
                    g.DrawLine(pen, 8.5f * s, 16f * s, 23.5f * s, 16f * s);
                }

                using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, 0, 110, 210)))
                {
                    float r = 4.2f * s;
                    g.FillEllipse(dot, 16f * s - r / 2f, 16f * s - r / 2f, r, r);
                }
            }
            return bmp;
        }

        public static Icon Create(int size)
        {
            Bitmap bmp = Draw(size);
            IntPtr hIcon = bmp.GetHicon();
            bmp.Dispose();
            return Icon.FromHandle(hIcon);
        }
    }

    internal static class DrawUtil
    {
        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }

    // ------------------------------------------------------------
    //  .ico 导出(构建辅助,--export-icon)
    // ------------------------------------------------------------
    internal static class IconWriter
    {
        public static void Export(string path)
        {
            int[] sizes = new int[] { 16, 24, 32, 48, 64, 256 };
            byte[][] pngs = new byte[sizes.Length][];

            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap b = AppIcon.Draw(sizes[i]))
                using (MemoryStream ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    pngs[i] = ms.ToArray();
                }
            }

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);              // reserved
                w.Write((ushort)1);              // type: icon
                w.Write((ushort)sizes.Length);   // count

                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    int sz = sizes[i];
                    w.Write((byte)(sz >= 256 ? 0 : sz)); // width
                    w.Write((byte)(sz >= 256 ? 0 : sz)); // height
                    w.Write((byte)0);                    // palette
                    w.Write((byte)0);                    // reserved
                    w.Write((ushort)1);                  // planes
                    w.Write((ushort)32);                 // bpp
                    w.Write((uint)pngs[i].Length);
                    w.Write((uint)offset);
                    offset += pngs[i].Length;
                }

                for (int i = 0; i < sizes.Length; i++) w.Write(pngs[i]);
            }
        }
    }
}
