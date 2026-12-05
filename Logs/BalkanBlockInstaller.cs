using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using BalkanBlock.Platform;
using Microsoft.Win32;

namespace BalkanBlock.Installer
{
    static class Program
    {
        private const string InstalledFilesManifestName = "BalkanBlock-installed-files.txt";
        private const string InstallMutexName = @"Local\BalkanBlock-InstallMutation";

        [STAThread]
        static void Main()
        {
            Native.SetProcessDPIAware();
            Ui.LoadFonts();

            string[] args = Environment.GetCommandLineArgs();
            bool silent = args.Length > 1 && args[1].Equals("/silent", StringComparison.OrdinalIgnoreCase);
            if (silent)
            {
                string target = args.Length > 2 ? args[2] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BalkanBlock");
                try
                {
                    InstallTo(target, args.Length <= 2);
                    Console.WriteLine("Instalirano: " + target);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    Environment.Exit(1);
                }
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new InstallerForm());
        }

        internal static void InstallTo(string target, bool shortcuts)
        {
            InstallTo(target, shortcuts, shortcuts, null);
        }

        internal static void InstallTo(string target, bool desktopShortcut, bool startMenuShortcut, Action<int, int> progress)
        {
            using (Mutex mutex = new Mutex(false, InstallMutexName))
            {
                mutex.WaitOne();
                try
                {
                    InstallToCore(target, desktopShortcut, startMenuShortcut, progress);
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }

        private static void InstallToCore(string target, bool desktopShortcut, bool startMenuShortcut, Action<int, int> progress)
        {
            string fullTarget = NormalizeInstallDirectory(target);
            string fullRoot = fullTarget.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            List<string> installedFiles = new List<string>();
            string tempZip = Path.Combine(Path.GetTempPath(), "balkanblock-payload-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                using (FileStream file = File.Create(tempZip))
                {
                    resource.CopyTo(file);
                }

                using (DirectoryGuard guard = new DirectoryGuard())
                {
                    guard.Open(fullTarget, true);

                    using (ZipArchive archive = ZipFile.OpenRead(tempZip))
                    {
                        int total = archive.Entries.Count;
                        int done = 0;
                        if (progress != null)
                        {
                            progress(0, total);
                        }

                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            string destination = Path.GetFullPath(Path.Combine(fullTarget, entry.FullName));
                            if (!string.Equals(destination, fullTarget, StringComparison.OrdinalIgnoreCase)
                                && !destination.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                throw new IOException("Neispravna putanja u arhivi.");
                            }

                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                guard.Open(destination, true);
                            }
                            else
                            {
                                guard.Open(Path.GetDirectoryName(destination), true);
                                using (FileStream output = guard.OpenFileForWrite(destination))
                                using (Stream input = entry.Open())
                                {
                                    output.SetLength(0);
                                    input.CopyTo(output);
                                }

                                installedFiles.Add(destination.Substring(fullRoot.Length).Replace(Path.DirectorySeparatorChar, '/'));
                            }

                            done++;
                            if (progress != null)
                            {
                                progress(done, total);
                            }
                        }
                    }

                    if (!installedFiles.Contains(InstalledFilesManifestName))
                    {
                        installedFiles.Add(InstalledFilesManifestName);
                    }

                    string manifestPath = Path.Combine(fullTarget, InstalledFilesManifestName);
                    using (FileStream output = guard.OpenFileForWrite(manifestPath))
                    using (StreamWriter writer = new StreamWriter(output))
                    {
                        foreach (string installedFile in installedFiles)
                        {
                            writer.WriteLine(installedFile);
                        }
                    }
                }
            }
            finally
            {
                if (File.Exists(tempZip))
                {
                    try { File.Delete(tempZip); } catch { }
                }
            }

            string exe = Path.Combine(fullTarget, "BalkanBlock.exe");
            if (desktopShortcut)
            {
                CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Balkan Block.lnk"), exe, fullTarget);
            }

            if (startMenuShortcut)
            {
                string startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Balkan Block.lnk");
                Directory.CreateDirectory(Path.GetDirectoryName(startMenu));
                CreateShortcut(startMenu, exe, fullTarget);
            }

            RegisterUninstall(fullTarget, Path.Combine(fullTarget, "BalkanBlock-Uninstaller.exe"), installedFiles);
        }

        static string NormalizeInstallDirectory(string path)
        {
            string fullPath = Path.GetFullPath(path);
            string root = Path.GetPathRoot(fullPath);
            string trimmed = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(trimmed, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Korijen diska nije dozvoljen kao instalacioni folder.");
            }

            return trimmed;
        }

        static void RegisterUninstall(string installDirectory, string uninstaller, List<string> installedFiles)
        {
            const string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BalkanBlock";
            long sizeBytes = 0;
            foreach (string installedFile in installedFiles)
            {
                FileInfo info = new FileInfo(Path.Combine(installDirectory, installedFile));
                if (info.Exists)
                {
                    sizeBytes += info.Length;
                }
            }

            string command = "\"" + uninstaller + "\" /uninstall \"" + installDirectory + "\"";
            string quietCommand = command + " /quiet";
            DeleteStaleRegistryBackups();
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                key.SetValue("DisplayName", "Balkan Block");
                key.SetValue("DisplayVersion", ReadVersion());
                key.SetValue("Publisher", "Balkan Block Studio");
                key.SetValue("InstallLocation", installDirectory);
                key.SetValue("DisplayIcon", "\"" + Path.Combine(installDirectory, "BalkanBlock.exe") + "\",0");
                key.SetValue("UninstallString", command);
                key.SetValue("QuietUninstallString", quietCommand);
                key.SetValue("EstimatedSize", (int)(sizeBytes / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        static void DeleteStaleRegistryBackups()
        {
            const string parentPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            const string prefix = "BalkanBlock-Uninstaller-Backup-";
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(parentPath, true))
            {
                if (parent == null)
                {
                    return;
                }

                foreach (string name in parent.GetSubKeyNames())
                {
                    if (name.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        parent.DeleteSubKeyTree(name, false);
                    }
                }
            }
        }

        internal static string ReadVersion()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BalkanBlock.Version.txt"))
                {
                    if (stream == null)
                    {
                        return "1.0.0";
                    }

                    using (StreamReader reader = new StreamReader(stream))
                    {
                        string text = reader.ReadToEnd().Trim();
                        return text.Length == 0 ? "1.0.0" : text;
                    }
                }
            }
            catch
            {
                return "1.0.0";
            }
        }

        static void CreateShortcut(string linkPath, string exe, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { linkPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exe });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workDir });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "Balkan Block" });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exe + ",0" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
    }

    static class Native
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);
    }

    static class Ui
    {
        public static readonly Color Bg = Color.FromArgb(15, 14, 11);
        public static readonly Color Surface = Color.FromArgb(26, 24, 19);
        public static readonly Color SurfaceLift = Color.FromArgb(38, 35, 28);
        public static readonly Color Border = Color.FromArgb(56, 52, 43);
        public static readonly Color Text = Color.FromArgb(242, 239, 230);
        public static readonly Color Muted = Color.FromArgb(160, 156, 144);
        public static readonly Color MutedDim = Color.FromArgb(110, 106, 96);
        public static readonly Color Accent = Color.FromArgb(250, 184, 18);
        public static readonly Color AccentHover = Color.FromArgb(255, 201, 60);
        public static readonly Color AccentPress = Color.FromArgb(216, 154, 6);
        public static readonly Color Ink = Color.FromArgb(11, 10, 8);
        public static readonly Color Danger = Color.FromArgb(235, 74, 48);

        public static float Scale = 1f;
        public static FontFamily DisplayFamily;
        public static FontFamily BodyFamily;

        static readonly List<GCHandle> FontHandles = new List<GCHandle>();
        static readonly PrivateFontCollection Fonts = new PrivateFontCollection();

        public const TextFormatFlags Tight = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        public static int S(float value)
        {
            return (int)Math.Round(value * Scale);
        }

        public static void LoadFonts()
        {
            AddEmbeddedFont(Fonts, "BalkanBlock.Fonts.Black.ttf");
            AddEmbeddedFont(Fonts, "BalkanBlock.Fonts.Medium.ttf");

            foreach (FontFamily family in Fonts.Families)
            {
                string name = family.Name;
                if (DisplayFamily == null && name.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    DisplayFamily = family;
                }
                else if (BodyFamily == null && name.IndexOf("Medium", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    BodyFamily = family;
                }
            }

            if (DisplayFamily == null)
            {
                DisplayFamily = new FontFamily("Segoe UI");
            }

            if (BodyFamily == null)
            {
                BodyFamily = new FontFamily("Segoe UI");
            }
        }

        static void AddEmbeddedFont(PrivateFontCollection collection, string resourceName)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    return;
                }

                byte[] data = new byte[stream.Length];
                int offset = 0;
                while (offset < data.Length)
                {
                    int read = stream.Read(data, offset, data.Length - offset);
                    if (read <= 0)
                    {
                        break;
                    }

                    offset += read;
                }

                GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
                FontHandles.Add(handle);
                collection.AddMemoryFont(handle.AddrOfPinnedObject(), data.Length);
            }
        }

        public static Font Display(float pixels)
        {
            try
            {
                return new Font(DisplayFamily, pixels * Scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch
            {
                return new Font("Segoe UI", pixels * Scale, FontStyle.Bold, GraphicsUnit.Pixel);
            }
        }

        public static Font Body(float pixels)
        {
            try
            {
                return new Font(BodyFamily, pixels * Scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            catch
            {
                return new Font("Segoe UI", pixels * Scale, FontStyle.Regular, GraphicsUnit.Pixel);
            }
        }

        public static int CharWidth(Graphics graphics, char character, Font font)
        {
            if (character == ' ')
            {
                return (int)Math.Round(font.Size * 0.3f);
            }

            return TextRenderer.MeasureText(graphics, character.ToString(), font, new Size(1000, 1000), Tight).Width;
        }

        public static int MeasureTracked(Graphics graphics, string text, Font font, int tracking)
        {
            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                width += CharWidth(graphics, text[i], font);
                if (i < text.Length - 1)
                {
                    width += tracking;
                }
            }

            return width;
        }

        public static int DrawTracked(Graphics graphics, string text, Font font, Color color, int x, int y, int tracking)
        {
            int cursor = x;
            for (int i = 0; i < text.Length; i++)
            {
                TextRenderer.DrawText(graphics, text[i].ToString(), font, new Point(cursor, y), color, Tight);
                cursor += CharWidth(graphics, text[i], font);
                if (i < text.Length - 1)
                {
                    cursor += tracking;
                }
            }

            return cursor - x;
        }

        public static void DrawTrackedCentered(Graphics graphics, string text, Font font, Color color, Rectangle bounds, int tracking)
        {
            int width = MeasureTracked(graphics, text, font, tracking);
            int x = bounds.Left + (bounds.Width - width) / 2;
            int y = bounds.Top + (bounds.Height - font.Height) / 2;
            DrawTracked(graphics, text, font, color, x, y, tracking);
        }

        public static void DrawTrackedRight(Graphics graphics, string text, Font font, Color color, int right, int y, int tracking)
        {
            int width = MeasureTracked(graphics, text, font, tracking);
            DrawTracked(graphics, text, font, color, right - width, y, tracking);
        }
    }

    sealed class FlatButton : Control
    {
        bool hover;
        bool pressed;

        public bool Accent { get; set; }

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
            BackColor = Ui.Surface;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                pressed = true;
                Focus();
                Invalidate();
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && pressed)
            {
                pressed = false;
                Invalidate();
                if (ClientRectangle.Contains(e.Location) && Enabled)
                {
                    OnClick(EventArgs.Empty);
                }
            }

            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Space || keyData == Keys.Enter)
            {
                return true;
            }

            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                pressed = true;
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (pressed && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                pressed = false;
                Invalidate();
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (Enabled)
                {
                    OnClick(EventArgs.Empty);
                }

                return;
            }

            base.OnKeyUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            pressed = false;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Color fill;
            Color ink;
            if (Accent)
            {
                fill = !Enabled ? Color.FromArgb(120, Ui.Accent) : pressed ? Ui.AccentPress : hover ? Ui.AccentHover : Ui.Accent;
                ink = Ui.Ink;
            }
            else
            {
                fill = !Enabled ? Ui.Surface : pressed ? Ui.SurfaceLift : hover ? Color.FromArgb(46, 42, 34) : Ui.Surface;
                ink = !Enabled ? Ui.MutedDim : Ui.Text;
            }

            Rectangle body = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush brush = new SolidBrush(fill))
            {
                graphics.FillRectangle(brush, body);
            }

            if (!Accent)
            {
                using (Pen pen = new Pen(hover && Enabled ? Ui.Accent : Ui.Border))
                {
                    graphics.DrawRectangle(pen, body);
                }
            }

            if (Focused && Enabled)
            {
                Rectangle ring = new Rectangle(2, 2, Width - 5, Height - 5);
                using (Pen pen = new Pen(Accent ? Ui.Ink : Ui.Accent))
                {
                    graphics.DrawRectangle(pen, ring);
                }
            }

            Ui.DrawTrackedCentered(graphics, Text, Font, ink, ClientRectangle, Ui.S(2.5f));
        }
    }

    sealed class FlatCheck : Control
    {
        bool checkedState = true;
        bool hover;

        public bool Checked
        {
            get { return checkedState; }
            set
            {
                if (checkedState == value)
                {
                    return;
                }

                checkedState = value;
                Invalidate();
            }
        }

        public FlatCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.CheckButton;
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            AccessibleName = Text;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
            }

            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && Enabled)
            {
                Checked = !Checked;
                OnClick(EventArgs.Empty);
            }

            base.OnMouseUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Space || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && e.KeyCode == Keys.Space)
            {
                Checked = !Checked;
                OnClick(EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            int size = Ui.S(18);
            Rectangle box = new Rectangle(0, (Height - size) / 2, size, size);
            Color border = !Enabled ? Ui.Border : (hover || Focused) ? Ui.Accent : Ui.Muted;

            using (SolidBrush fill = new SolidBrush(Checked ? Ui.Accent : Color.Transparent))
            {
                graphics.FillRectangle(fill, box);
            }

            using (Pen pen = new Pen(border))
            {
                graphics.DrawRectangle(pen, box);
            }

            if (Checked)
            {
                Point p1 = new Point(box.Left + (int)(box.Width * 0.22f), box.Top + (int)(box.Height * 0.52f));
                Point p2 = new Point(box.Left + (int)(box.Width * 0.42f), box.Top + (int)(box.Height * 0.72f));
                Point p3 = new Point(box.Left + (int)(box.Width * 0.78f), box.Top + (int)(box.Height * 0.30f));
                using (Pen pen = new Pen(Ui.Ink, Math.Max(1f, Ui.S(2f))))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    graphics.DrawLines(pen, new Point[] { p1, p2, p3 });
                }
            }

            Color textColor = !Enabled ? Ui.MutedDim : hover ? Ui.Text : Ui.Muted;
            int textX = box.Right + Ui.S(10);
            int textY = (Height - Font.Height) / 2;
            TextRenderer.DrawText(graphics, Text, Font, new Point(textX, textY), textColor, Ui.Tight);
        }
    }

    sealed class ProgressStrip : Control
    {
        int value;

        public int Value
        {
            get { return value; }
            set
            {
                int clamped = Math.Max(0, Math.Min(100, value));
                if (this.value == clamped)
                {
                    return;
                }

                this.value = clamped;
                Invalidate();
            }
        }

        public ProgressStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            AccessibleRole = AccessibleRole.ProgressBar;
            AccessibleName = "Napredak instalacije";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            using (SolidBrush track = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
            {
                graphics.FillRectangle(track, new Rectangle(0, 0, Width, Height));
            }

            int filled = (int)Math.Round(Width * (value / 100f));
            if (filled > 0)
            {
                using (SolidBrush fill = new SolidBrush(Ui.Accent))
                {
                    graphics.FillRectangle(fill, new Rectangle(0, 0, filled, Height));
                }
            }
        }
    }

    sealed class InstallerForm : Form
    {
        enum Stage
        {
            Ready,
            Installing,
            Done
        }

        const int DesignWidth = 680;
        const int DesignHeight = 540;
        const int WmNcLButtonDown = 0xA1;
        const int HtCaption = 0x2;

        readonly TextBox pathBox = new TextBox();
        readonly FlatButton browseButton = new FlatButton();
        readonly FlatButton installButton = new FlatButton();
        readonly FlatButton playButton = new FlatButton();
        readonly FlatButton quitButton = new FlatButton();
        readonly FlatCheck desktopCheck = new FlatCheck();
        readonly FlatCheck startMenuCheck = new FlatCheck();
        readonly ProgressStrip progress = new ProgressStrip();

        readonly Font fontDisplay;
        readonly Font fontDisplayLarge;
        readonly Font fontBrand;
        readonly Font fontSubtitle;
        readonly Font fontBody;
        readonly Font fontSmall;
        readonly Font fontMeta;
        readonly Font fontButton;
        readonly Font fontPath;
        readonly Font fontCheck;
        readonly Font fontWatermark;

        readonly string version;
        readonly string defaultPath;

        Stage stage = Stage.Ready;
        string status = "SPREMNO ZA INSTALACIJU";
        bool statusIsError;
        string installedPath = "";
        bool closeHover;
        IntPtr brandIconHandle;
        Rectangle closeRect;

        public InstallerForm()
        {
            using (Graphics screen = Graphics.FromHwnd(IntPtr.Zero))
            {
                Ui.Scale = screen.DpiX / 96f;
            }

            fontDisplay = Ui.Display(54f);
            fontDisplayLarge = Ui.Display(64f);
            fontBrand = Ui.Display(13f);
            fontSubtitle = Ui.Body(12f);
            fontBody = Ui.Body(13f);
            fontSmall = Ui.Body(10f);
            fontMeta = Ui.Body(9f);
            fontButton = Ui.Display(16f);
            fontPath = Ui.Body(13f);
            fontCheck = Ui.Body(12f);
            fontWatermark = Ui.Display(300f);

            version = Program.ReadVersion();
            defaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BalkanBlock");

            Text = "Balkan Block — instalacija";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Ui.S(DesignWidth), Ui.S(DesignHeight));
            BackColor = Ui.Bg;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            Font = fontBody;

            brandIconHandle = CreateBrandIcon();
            if (brandIconHandle != IntPtr.Zero)
            {
                Icon = Icon.FromHandle(brandIconHandle);
            }

            BuildControls();
        }

        static IntPtr CreateBrandIcon()
        {
            try
            {
                using (Bitmap bitmap = new Bitmap(32, 32))
                {
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.Clear(Ui.Accent);
                        using (Font font = new Font(Ui.DisplayFamily, 17f, FontStyle.Regular, GraphicsUnit.Pixel))
                        {
                            TextRenderer.DrawText(graphics, "BB", font, new Rectangle(0, 0, 32, 32), Ui.Ink,
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                        }
                    }

                    return bitmap.GetHicon();
                }
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        void BuildControls()
        {
            closeRect = new Rectangle(Ui.S(DesignWidth) - Ui.S(52), 0, Ui.S(52), Ui.S(52));

            int fieldTop = Ui.S(256);
            int fieldHeight = Ui.S(46);

            pathBox.BorderStyle = BorderStyle.None;
            pathBox.BackColor = Ui.Surface;
            pathBox.ForeColor = Ui.Text;
            pathBox.Font = fontPath;
            pathBox.Text = defaultPath;
            pathBox.TabIndex = 0;
            int textHeight = pathBox.PreferredHeight;
            pathBox.SetBounds(Ui.S(36) + Ui.S(16), fieldTop + (fieldHeight - textHeight) / 2, Ui.S(476) - Ui.S(32), textHeight);
            pathBox.Enter += delegate { Invalidate(); };
            pathBox.Leave += delegate { Invalidate(); };

            browseButton.Text = "IZABERI";
            browseButton.Font = fontButton;
            browseButton.SetBounds(Ui.S(524), fieldTop, Ui.S(120), fieldHeight);
            browseButton.TabIndex = 1;
            browseButton.Click += Browse;

            desktopCheck.Text = "Prečica na desktopu";
            desktopCheck.Checked = true;
            desktopCheck.Font = fontCheck;
            desktopCheck.SetBounds(Ui.S(36), Ui.S(348), Ui.S(240), Ui.S(28));
            desktopCheck.TabIndex = 2;

            startMenuCheck.Text = "Prečica u Start meniju";
            startMenuCheck.Checked = true;
            startMenuCheck.Font = fontCheck;
            startMenuCheck.SetBounds(Ui.S(300), Ui.S(348), Ui.S(280), Ui.S(28));
            startMenuCheck.TabIndex = 3;

            progress.SetBounds(Ui.S(36), Ui.S(394), Ui.S(608), Ui.S(4));
            progress.TabIndex = 4;
            progress.TabStop = false;

            installButton.Text = "INSTALIRAJ";
            installButton.Font = fontButton;
            installButton.Accent = true;
            installButton.SetBounds(Ui.S(420), Ui.S(444), Ui.S(224), Ui.S(56));
            installButton.TabIndex = 5;
            installButton.Click += delegate { BeginInstall(); };

            playButton.Text = "IGRAJ";
            playButton.Font = fontButton;
            playButton.Accent = true;
            playButton.SetBounds(Ui.S(420), Ui.S(444), Ui.S(224), Ui.S(56));
            playButton.TabIndex = 6;
            playButton.Visible = false;
            playButton.Click += delegate { Play(); };

            quitButton.Text = "ZATVORI";
            quitButton.Font = fontButton;
            quitButton.SetBounds(Ui.S(258), Ui.S(444), Ui.S(150), Ui.S(56));
            quitButton.TabIndex = 7;
            quitButton.Visible = false;
            quitButton.Click += delegate { Close(); };

            Controls.Add(pathBox);
            Controls.Add(browseButton);
            Controls.Add(desktopCheck);
            Controls.Add(startMenuCheck);
            Controls.Add(progress);
            Controls.Add(installButton);
            Controls.Add(playButton);
            Controls.Add(quitButton);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ClassStyle |= 0x00020000;
                return parameters;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            installButton.Focus();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics graphics = e.Graphics;
            graphics.Clear(Ui.Bg);

            using (Pen grid = new Pen(Color.FromArgb(9, 255, 255, 255)))
            {
                for (int x = 0; x < Width; x += Ui.S(44))
                {
                    graphics.DrawLine(grid, x, 0, x, Height);
                }

                for (int y = 0; y < Height; y += Ui.S(44))
                {
                    graphics.DrawLine(grid, 0, y, Width, y);
                }
            }

            Point[] band = new Point[]
            {
                new Point(Ui.S(468), 0),
                new Point(Ui.S(560), 0),
                new Point(Ui.S(330), Height),
                new Point(Ui.S(238), Height)
            };
            using (SolidBrush red = new SolidBrush(Color.FromArgb(16, 158, 20, 11)))
            {
                graphics.FillPolygon(red, band);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using (SolidBrush watermark = new SolidBrush(Color.FromArgb(9, 255, 255, 255)))
            {
                graphics.DrawString("BB", fontWatermark, watermark, new PointF(Ui.S(392), Ui.S(150)));
            }

            using (SolidBrush accent = new SolidBrush(Ui.Accent))
            {
                graphics.FillRectangle(accent, 0, 0, Width, Ui.S(2));
            }

            DrawChrome(graphics);

            if (stage == Stage.Done)
            {
                DrawDone(graphics);
            }
            else
            {
                DrawSetup(graphics);
            }

            using (Pen border = new Pen(Ui.Border))
            {
                graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
        }

        void DrawChrome(Graphics graphics)
        {
            Rectangle logo = new Rectangle(Ui.S(36), Ui.S(12), Ui.S(28), Ui.S(28));
            using (SolidBrush accent = new SolidBrush(Ui.Accent))
            {
                graphics.FillRectangle(accent, logo);
            }

            Ui.DrawTrackedCentered(graphics, "BB", fontBrand, Ui.Ink, logo, Ui.S(1f));

            int brandX = Ui.S(76);
            int brandY = (Ui.S(52) - fontBrand.Height) / 2;
            string first = "BALKAN ";
            Size firstSize = TextRenderer.MeasureText(graphics, first, fontBrand, new Size(1000, 100), Ui.Tight);
            TextRenderer.DrawText(graphics, first, fontBrand, new Point(brandX, brandY), Ui.Text, Ui.Tight);
            TextRenderer.DrawText(graphics, "BLOCK", fontBrand, new Point(brandX + firstSize.Width, brandY), Ui.Accent, Ui.Tight);

            Ui.DrawTrackedRight(graphics, "SETUP " + version, fontMeta, Ui.MutedDim, closeRect.Left - Ui.S(14), (Ui.S(52) - fontMeta.Height) / 2, Ui.S(1.5f));

            Rectangle close = closeRect;
            if (closeHover)
            {
                using (SolidBrush fill = new SolidBrush(Ui.Danger))
                {
                    graphics.FillRectangle(fill, close);
                }
            }

            Color crossColor = closeHover ? Color.White : Ui.Muted;
            int inset = Ui.S(18);
            using (Pen pen = new Pen(crossColor, Math.Max(1f, Ui.S(2f))))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                graphics.DrawLine(pen, close.Left + inset, close.Top + inset, close.Right - inset, close.Bottom - inset);
                graphics.DrawLine(pen, close.Right - inset, close.Top + inset, close.Left + inset, close.Bottom - inset);
            }

            using (Pen rule = new Pen(Color.FromArgb(26, 255, 255, 255)))
            {
                graphics.DrawLine(rule, 0, Ui.S(52), Width, Ui.S(52));
            }
        }

        void DrawSetup(Graphics graphics)
        {
            Ui.DrawTracked(graphics, "// TAKTIČKA INSTALACIJA", fontSmall, Ui.Accent, Ui.S(36), Ui.S(84), Ui.S(2f));

            string first = "BALKAN ";
            Size firstSize = TextRenderer.MeasureText(graphics, first, fontDisplay, new Size(2000, 200), Ui.Tight);
            TextRenderer.DrawText(graphics, first, fontDisplay, new Point(Ui.S(36), Ui.S(100)), Ui.Text, Ui.Tight);
            TextRenderer.DrawText(graphics, "BLOCK", fontDisplay, new Point(Ui.S(36) + firstSize.Width, Ui.S(100)), Ui.Accent, Ui.Tight);

            using (Pen rule = new Pen(Color.FromArgb(28, 255, 255, 255)))
            {
                graphics.DrawLine(rule, Ui.S(36), Ui.S(180), Ui.S(DesignWidth - 36), Ui.S(180));
            }

            TextRenderer.DrawText(graphics, "Postavi igru na ovaj računar. Online multiplayer je uključen.", fontSubtitle, new Point(Ui.S(36), Ui.S(192)), Ui.Muted, Ui.Tight);

            Ui.DrawTracked(graphics, "01  //  LOKACIJA", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(232), Ui.S(1.5f));

            Rectangle field = new Rectangle(Ui.S(36), Ui.S(256), Ui.S(476), Ui.S(46));
            using (SolidBrush fill = new SolidBrush(Ui.Surface))
            {
                graphics.FillRectangle(fill, field);
            }

            Color fieldBorder = pathBox.Focused ? Ui.Accent : Ui.Border;
            using (Pen pen = new Pen(fieldBorder))
            {
                graphics.DrawRectangle(pen, field);
            }

            if (pathBox.Focused)
            {
                using (SolidBrush marker = new SolidBrush(Ui.Accent))
                {
                    graphics.FillRectangle(marker, field.Left, field.Top, Ui.S(3), field.Height);
                }
            }

            TextRenderer.DrawText(graphics, "Bez administratorskih prava — instalira se za trenutnog korisnika.", fontMeta, new Point(Ui.S(36), Ui.S(306)), Ui.MutedDim, Ui.Tight);

            Ui.DrawTracked(graphics, "02  //  OPCIJE", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(328), Ui.S(1.5f));

            Color statusColor = statusIsError ? Ui.Danger : stage == Stage.Installing ? Ui.Accent : Ui.Muted;
            TextRenderer.DrawText(graphics, status, fontMeta, new Rectangle(Ui.S(36), Ui.S(406), Ui.S(608), Ui.S(20)), statusColor,
                Ui.Tight | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            Ui.DrawTracked(graphics, "VERZIJA " + version + "   //   WINDOWS X64", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(452), Ui.S(1.2f));
            Ui.DrawTracked(graphics, "ONLINE MULTIPLAYER   //   CLOUDFLARE READY", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(468), Ui.S(1.2f));
        }

        void DrawDone(Graphics graphics)
        {
            Ui.DrawTracked(graphics, "// INSTALACIJA ZAVRŠENA", fontSmall, Ui.Accent, Ui.S(36), Ui.S(84), Ui.S(2f));

            TextRenderer.DrawText(graphics, "SPREMNO.", fontDisplayLarge, new Point(Ui.S(36), Ui.S(100)), Ui.Accent, Ui.Tight);

            using (Pen rule = new Pen(Color.FromArgb(28, 255, 255, 255)))
            {
                graphics.DrawLine(rule, Ui.S(36), Ui.S(196), Ui.S(DesignWidth - 36), Ui.S(196));
            }

            TextRenderer.DrawText(graphics, "Balkan Block je instaliran na ovaj računar.", fontBody, new Point(Ui.S(36), Ui.S(208)), Ui.Text, Ui.Tight);
            TextRenderer.DrawText(graphics, installedPath, fontSubtitle, new Rectangle(Ui.S(36), Ui.S(234), Ui.S(608), Ui.S(48)), Ui.Muted,
                TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);

            string shortcut = desktopCheck.Checked ? "Prečica na desktopu je spremna." : "Prečica na desktopu nije napravljena.";
            TextRenderer.DrawText(graphics, shortcut, fontMeta, new Point(Ui.S(36), Ui.S(292)), Ui.MutedDim, Ui.Tight);

            TextRenderer.DrawText(graphics, "Možeš igrati odmah — online soba se pravi iz menija igre.", fontMeta, new Point(Ui.S(36), Ui.S(310)), Ui.MutedDim, Ui.Tight);

            Ui.DrawTracked(graphics, "VERZIJA " + version + "   //   WINDOWS X64", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(452), Ui.S(1.2f));
            Ui.DrawTracked(graphics, "ONLINE MULTIPLAYER   //   CLOUDFLARE READY", fontMeta, Ui.MutedDim, Ui.S(36), Ui.S(468), Ui.S(1.2f));
        }

        void Browse(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Izaberi folder za Balkan Block";
                dialog.ShowNewFolderButton = true;
                if (Directory.Exists(pathBox.Text))
                {
                    dialog.SelectedPath = pathBox.Text;
                }

                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    pathBox.Text = dialog.SelectedPath;
                    pathBox.Focus();
                }
            }
        }

        void BeginInstall()
        {
            if (stage != Stage.Ready)
            {
                return;
            }

            string target = pathBox.Text.Trim();
            if (target.Length == 0)
            {
                SetStatus("IZABERI FOLDER ZA INSTALACIJU", true);
                return;
            }

            stage = Stage.Installing;
            SetStatus("PRIPREMA...", false);
            progress.Value = 0;
            pathBox.ReadOnly = true;
            browseButton.Enabled = false;
            desktopCheck.Enabled = false;
            startMenuCheck.Enabled = false;
            installButton.Enabled = false;
            installButton.Text = "INSTALIRAM...";
            Invalidate();

            int lastPercent = -1;
            Thread thread = new Thread(delegate()
            {
                try
                {
                    Program.InstallTo(target, desktopCheck.Checked, startMenuCheck.Checked, delegate(int done, int total)
                    {
                        int percent = total <= 0 ? 0 : (int)(100L * done / total);
                        if (percent == lastPercent)
                        {
                            return;
                        }

                        lastPercent = percent;
                        Post(delegate
                        {
                            progress.Value = percent;
                            SetStatus("INSTALIRAM  " + percent + "%", false);
                        });
                    });

                    Post(delegate { FinishInstall(target); });
                }
                catch (Exception exception)
                {
                    Post(delegate { FailInstall(exception); });
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        void Post(Action action)
        {
            if (IsDisposed)
            {
                return;
            }

            try
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(action);
                }
            }
            catch (InvalidOperationException)
            {
            }
        }

        void FinishInstall(string target)
        {
            stage = Stage.Done;
            installedPath = Path.GetFullPath(target);
            progress.Value = 100;
            SetStatus("INSTALACIJA JE ZAVRŠENA", false);

            pathBox.Visible = false;
            browseButton.Visible = false;
            desktopCheck.Visible = false;
            startMenuCheck.Visible = false;
            progress.Visible = false;
            installButton.Visible = false;
            playButton.Visible = true;
            quitButton.Visible = true;
            playButton.Focus();
            Invalidate();
        }

        void FailInstall(Exception exception)
        {
            stage = Stage.Ready;
            installButton.Text = "POKUŠAJ PONOVO";
            installButton.Enabled = true;
            pathBox.ReadOnly = false;
            browseButton.Enabled = true;
            desktopCheck.Enabled = true;
            startMenuCheck.Enabled = true;

            string message = exception is UnauthorizedAccessException || exception is IOException
                ? "NE MOGU DA PIŠEM U TAJ FOLDER. ZATVORI IGRU AKO JE POKRENUTA."
                : "GREŠKA: " + exception.Message;
            SetStatus(message, true);
            installButton.Focus();
        }

        void Play()
        {
            if (stage != Stage.Done)
            {
                return;
            }

            string exe = Path.Combine(installedPath, "BalkanBlock.exe");
            if (!File.Exists(exe))
            {
                SetStatus("IGRA NIJE PRONAĐENA U INSTALIRANOM FOLDERU", true);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = installedPath });
                Close();
            }
            catch (Exception)
            {
                SetStatus("POKRETANJE IGRE NIJE USPJELO", true);
            }
        }

        void SetStatus(string text, bool error)
        {
            status = text;
            statusIsError = error;
            Invalidate();
        }

        void TryClose()
        {
            if (stage == Stage.Installing)
            {
                SetStatus("SAČEKAJ DA SE INSTALACIJA ZAVRŠI", true);
                return;
            }

            Close();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool hover = stage != Stage.Installing && closeRect.Contains(e.Location);
            if (hover != closeHover)
            {
                closeHover = hover;
                Cursor = hover ? Cursors.Hand : Cursors.Default;
                Invalidate(closeRect);
            }

            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (closeHover)
            {
                closeHover = false;
                Cursor = Cursors.Default;
                Invalidate(closeRect);
            }

            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (closeRect.Contains(e.Location))
                {
                    TryClose();
                    return;
                }

                if (e.Y < Ui.S(52))
                {
                    Native.ReleaseCapture();
                    Native.SendMessage(Handle, WmNcLButtonDown, HtCaption, 0);
                    return;
                }
            }

            base.OnMouseDown(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                TryClose();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (e.KeyCode == Keys.Enter)
            {
                if (stage == Stage.Ready)
                {
                    BeginInstall();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }

                if (stage == Stage.Done)
                {
                    Play();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
            }

            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (stage == Stage.Installing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                SetStatus("SAČEKAJ DA SE INSTALACIJA ZAVRŠI", true);
                return;
            }

            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
            {
                return;
            }

            fontDisplay.Dispose();
            fontDisplayLarge.Dispose();
            fontBrand.Dispose();
            fontSubtitle.Dispose();
            fontBody.Dispose();
            fontSmall.Dispose();
            fontMeta.Dispose();
            fontButton.Dispose();
            fontPath.Dispose();
            fontCheck.Dispose();
            fontWatermark.Dispose();

            if (brandIconHandle != IntPtr.Zero)
            {
                Native.DestroyIcon(brandIconHandle);
                brandIconHandle = IntPtr.Zero;
            }
        }
    }
}
