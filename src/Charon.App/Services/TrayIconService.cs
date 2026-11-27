using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Charon.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _autoStartItem;
    private readonly Icon _trayIcon;

    public event EventHandler? ToggleWindowRequested;
    public event EventHandler<bool>? AutoStartToggled;
    public event EventHandler? ResetPositionRequested;
    public event EventHandler? OpenCacheDirectoryRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? ExitRequested;

    public ImageSource WindowIconSource { get; }

    public TrayIconService(bool initialAutoStart)
    {
        _trayIcon = CreateCharonIcon(32);
        WindowIconSource = CreateWpfIconSource(_trayIcon);

        var menu = new Forms.ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            ForeColor = System.Drawing.Color.FromArgb(0xE4, 0xE2, 0xDC),
            BackColor = System.Drawing.Color.FromArgb(0x16, 0x18, 0x1D),
            Font = new Font("Microsoft YaHei UI", 9f)
        };

        var toggleItem = new Forms.ToolStripMenuItem("显示 / 隐藏主窗口");
        toggleItem.Click += (_, _) => ToggleWindowRequested?.Invoke(this, EventArgs.Empty);

        _autoStartItem = new Forms.ToolStripMenuItem("开机自启")
        {
            CheckOnClick = true,
            Checked = initialAutoStart
        };
        _autoStartItem.Click += (_, _) => AutoStartToggled?.Invoke(this, _autoStartItem.Checked);

        var resetPosItem = new Forms.ToolStripMenuItem("重置悬浮球位置");
        resetPosItem.Click += (_, _) => ResetPositionRequested?.Invoke(this, EventArgs.Empty);

        var openCacheItem = new Forms.ToolStripMenuItem("打开缓存目录");
        openCacheItem.Click += (_, _) => OpenCacheDirectoryRequested?.Invoke(this, EventArgs.Empty);

        var settingsItem = new Forms.ToolStripMenuItem("设置");
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new Forms.ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(toggleItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_autoStartItem);
        menu.Items.Add(resetPosItem);
        menu.Items.Add(openCacheItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Charon — 桌面悬浮中转站",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
                ToggleWindowRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    public void UpdateAutoStartChecked(bool isChecked)
    {
        _autoStartItem.Checked = isChecked;
    }

    /// <summary>
    /// Renders the Charon obsidian + brushed gold ring + sculpted crescent ferry + four-point lantern star icon.
    /// </summary>
    public static Icon CreateCharonIcon(int size)
    {
        using var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(System.Drawing.Color.Transparent);

        float s = size;
        // Obsidian circular medallion with brushed gold ring
        using (var bgBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                   new RectangleF(1, 1, s - 2, s - 2),
                   System.Drawing.Color.FromArgb(0x1E, 0x21, 0x2B),
                   System.Drawing.Color.FromArgb(0x0D, 0x0E, 0x13),
                   LinearGradientMode.ForwardDiagonal))
        using (var ringBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                   new RectangleF(1, 1, s - 2, s - 2),
                   System.Drawing.Color.FromArgb(0xF2, 0xDC, 0x9B),
                   System.Drawing.Color.FromArgb(0x9A, 0x7A, 0x37),
                   LinearGradientMode.ForwardDiagonal))
        using (var ringPen = new System.Drawing.Pen(ringBrush, Math.Max(1.6f, s * 0.065f)))
        {
            g.FillEllipse(bgBrush, 1.5f, 1.5f, s - 3f, s - 3f);
            g.DrawEllipse(ringPen, 1.5f, 1.5f, s - 3f, s - 3f);
        }

        // Four-point bone-white lantern star centered in upper half
        float cx = s * 0.50f;
        float cy = s * 0.40f;
        float rOuterY = s * 0.19f;
        float rOuterX = s * 0.17f;
        float rInner = s * 0.052f;
        using (var starPath = new GraphicsPath())
        {
            starPath.AddPolygon([
                new PointF(cx, cy - rOuterY),
                new PointF(cx + rInner, cy - rInner),
                new PointF(cx + rOuterX, cy),
                new PointF(cx + rInner, cy + rInner),
                new PointF(cx, cy + rOuterY),
                new PointF(cx - rInner, cy + rInner),
                new PointF(cx - rOuterX, cy),
                new PointF(cx - rInner, cy - rInner)
            ]);
            using var starBrush = new SolidBrush(System.Drawing.Color.FromArgb(0xF0, 0xED, 0xE5));
            g.FillPath(starBrush, starPath);
        }

        // Sculpted brushed-gold crescent ferry hull curving below the star
        using (var hullPath = new GraphicsPath())
        {
            var leftTip = new PointF(s * 0.19f, s * 0.56f);
            var rightTip = new PointF(s * 0.81f, s * 0.56f);
            hullPath.AddBezier(leftTip, new PointF(s * 0.30f, s * 0.85f), new PointF(s * 0.70f, s * 0.85f), rightTip);
            hullPath.AddBezier(rightTip, new PointF(s * 0.67f, s * 0.71f), new PointF(s * 0.33f, s * 0.71f), leftTip);
            hullPath.CloseFigure();

            using var goldBrush = new System.Drawing.Drawing2D.LinearGradientBrush(
                new RectangleF(s * 0.18f, s * 0.55f, s * 0.64f, s * 0.30f),
                System.Drawing.Color.FromArgb(0xF2, 0xDC, 0x9B),
                System.Drawing.Color.FromArgb(0xB2, 0x8C, 0x40),
                LinearGradientMode.Horizontal);
            g.FillPath(goldBrush, hullPath);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static ImageSource CreateWpfIconSource(Icon icon)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle,
            Int32Rect.Empty,
            BitmapSizeOptions.FromWidthAndHeight(32, 32));
        source.Freeze();
        return source;
    }

    private static GraphicsPath CreateRoundedRect(float x, float y, float width, float height, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }

    private sealed class DarkMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected
                ? System.Drawing.Color.FromArgb(0xC2, 0xA6, 0x6B)
                : System.Drawing.Color.FromArgb(0xE4, 0xE2, 0xDC);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(0x26, 0x29, 0x32));
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class DarkColorTable : Forms.ProfessionalColorTable
    {
        private static readonly System.Drawing.Color Bg = System.Drawing.Color.FromArgb(0x16, 0x18, 0x1D);
        private static readonly System.Drawing.Color Hover = System.Drawing.Color.FromArgb(0x20, 0x24, 0x2C);
        private static readonly System.Drawing.Color Border = System.Drawing.Color.FromArgb(0x26, 0x29, 0x32);

        public override System.Drawing.Color ToolStripDropDownBackground => Bg;
        public override System.Drawing.Color MenuBorder => Border;
        public override System.Drawing.Color MenuItemBorder => Hover;
        public override System.Drawing.Color MenuItemSelected => Hover;
        public override System.Drawing.Color ImageMarginGradientBegin => Bg;
        public override System.Drawing.Color ImageMarginGradientMiddle => Bg;
        public override System.Drawing.Color ImageMarginGradientEnd => Bg;
    }
}
