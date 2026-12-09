using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HexPicker;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        SetProcessDPIAware();
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();
}

public class MainForm : Form
{
    // Theme Colors
    private readonly Color BgMain = Color.FromArgb(11, 11, 17);         // #0B0B11 Deep obsidian
    private readonly Color BgCard = Color.FromArgb(19, 18, 28);         // #13121C Rounded surface cards
    private readonly Color BgInput = Color.FromArgb(26, 25, 38);        // #1A1926
    private readonly Color PurplePrimary = Color.FromArgb(139, 92, 246);  // #8B5CF6 Neon violet
    private readonly Color PurpleGlow = Color.FromArgb(168, 85, 247);     // #A855F7
    private readonly Color TextPrimary = Color.FromArgb(243, 241, 250);
    private readonly Color TextMuted = Color.FromArgb(150, 145, 172);

    // HSV State
    private float _hue = 262f;       // 0 - 360
    private float _sat = 0.63f;      // 0 - 1
    private float _val = 0.96f;      // 0 - 1
    private bool _updatingFromCode = false;

    // Cached Gradient Bitmaps
    private Bitmap? _hueBitmap;
    private Bitmap? _svBitmap;
    private float _cachedSvHue = -1f;

    // UI Controls
    private readonly RoundedPanel _svCanvas;
    private readonly RoundedPanel _hueCanvas;
    private readonly RoundedPanel _previewSwatch;
    private readonly TextBox _txtHex;
    private readonly Label _lblRgb;
    private readonly Label _lblHsl;
    private readonly Label _lblStatus;
    private readonly FlowLayoutPanel _paletteFlow;
    private readonly List<RoundedPanel> _historyBoxes = new();

    private bool _draggingSv = false;
    private bool _draggingHue = false;

    // Win32 for dragging, rounded corners, and icons
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyIcon(IntPtr hIcon);

    private readonly IntPtr _hIcon;

    public MainForm()
    {
        Text = "HexPicker";
        Size = new Size(465, 500);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgMain;
        ForeColor = TextPrimary;
        DoubleBuffered = true;
        KeyPreview = true;

        using (Bitmap iconBmp = GenerateAppIcon(256))
        {
            _hIcon = iconBmp.GetHicon();
            Icon = Icon.FromHandle(_hIcon);
        }

        int cornerPreference = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(Handle, 33, ref cornerPreference, sizeof(int));
        Region = Region.FromHrgn(CreateRoundRectRgn(0, 0, Width, Height, 16, 16));

        Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = GetRoundedRectPath(new Rectangle(0, 0, Width - 1, Height - 1), 16);
            using var pen = new Pen(PurplePrimary, 1.5f);
            e.Graphics.DrawPath(pen, path);
        };

        var titleBar = new Panel { Dock = DockStyle.Top, Height = 42, BackColor = BgCard };
        titleBar.MouseDown += DragWindow;

        var iconBox = new PictureBox
        {
            Location = new Point(14, 11),
            Size = new Size(20, 20),
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = GenerateAppIcon(48)
        };
        iconBox.MouseDown += DragWindow;

        var lblTitle = new Label
        {
            Text = "HEX PICKER",
            Font = new Font("Segoe UI Semibold", 9.5f),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(40, 12)
        };
        lblTitle.MouseDown += DragWindow;

        var btnClose = CreateHeaderButton("✕", new Point(Width - 38, 7), Color.FromArgb(239, 68, 68));
        btnClose.Click += (s, e) => Close();

        var btnMin = CreateHeaderButton("—", new Point(Width - 72, 7), PurpleGlow);
        btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;

        titleBar.Controls.AddRange(new Control[] { iconBox, lblTitle, btnMin, btnClose });
        Controls.Add(titleBar);

        _svCanvas = new RoundedPanel
        {
            Location = new Point(18, 58),
            Size = new Size(260, 230),
            Cursor = Cursors.Cross,
            CornerRadius = 12
        };
        _svCanvas.Paint += PaintSvCanvas;
        _svCanvas.MouseDown += (s, e) => { _draggingSv = true; UpdateSvFromMouse(e.Location); };
        _svCanvas.MouseMove += (s, e) => { if (_draggingSv) UpdateSvFromMouse(e.Location); };
        _svCanvas.MouseUp += (s, e) => { _draggingSv = false; AddToHistory(GetCurrentColor()); };
        Controls.Add(_svCanvas);

        _hueCanvas = new RoundedPanel
        {
            Location = new Point(292, 58),
            Size = new Size(24, 230),
            Cursor = Cursors.Hand,
            CornerRadius = 12
        };
        _hueCanvas.Paint += PaintHueCanvas;
        _hueCanvas.MouseDown += (s, e) => { _draggingHue = true; UpdateHueFromMouse(e.Y); };
        _hueCanvas.MouseMove += (s, e) => { if (_draggingHue) UpdateHueFromMouse(e.Y); };
        _hueCanvas.MouseUp += (s, e) => { _draggingHue = false; AddToHistory(GetCurrentColor()); };
        Controls.Add(_hueCanvas);

        int rightX = 332;
        int rightW = 115;

        _previewSwatch = new RoundedPanel
        {
            Location = new Point(rightX, 58),
            Size = new Size(rightW, 64),
            CornerRadius = 12,
            BackColor = GetCurrentColor()
        };
        _previewSwatch.Paint += DrawPurpleOutline;
        Controls.Add(_previewSwatch);

        var hexContainer = new RoundedPanel
        {
            Location = new Point(rightX, 132),
            Size = new Size(rightW, 36),
            CornerRadius = 8,
            BackColor = BgInput
        };
        hexContainer.Paint += DrawPurpleOutline;

        _txtHex = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = BgInput,
            ForeColor = TextPrimary,
            Font = new Font("Consolas", 11.5f, FontStyle.Bold),
            Location = new Point(6, 9),
            Width = rightW - 12,
            MaxLength = 7,
            TextAlign = HorizontalAlignment.Center
        };
        _txtHex.TextChanged += OnHexInputChanged;
        hexContainer.Controls.Add(_txtHex);
        Controls.Add(hexContainer);

        var btnCopyHex = CreateAccentButton("Copy HEX", new Point(rightX, 178), new Size(rightW, 34), true);
        btnCopyHex.Click += (s, e) => CopyToClipboard(_txtHex.Text, "Copied HEX!");
        Controls.Add(btnCopyHex);

        var btnEyedrop = CreateAccentButton("Pick Screen", new Point(rightX, 220), new Size(rightW, 34), false);
        btnEyedrop.Click += (s, e) => PickScreenColor();
        Controls.Add(btnEyedrop);

        _lblStatus = new Label
        {
            Location = new Point(rightX, 262),
            Size = new Size(rightW, 30),
            Font = new Font("Segoe UI", 8f),
            ForeColor = PurpleGlow,
            TextAlign = ContentAlignment.TopCenter,
            Text = "Ready"
        };
        Controls.Add(_lblStatus);

        var readoutCard = new RoundedPanel
        {
            Location = new Point(18, 304),
            Size = new Size(429, 44),
            CornerRadius = 10,
            BackColor = BgCard
        };
        readoutCard.Paint += DrawPurpleOutline;

        _lblRgb = new Label
        {
            Location = new Point(14, 13),
            Size = new Size(190, 20),
            Font = new Font("Consolas", 10f),
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _lblRgb.Click += (s, e) => CopyToClipboard(_lblRgb.Text, "Copied RGB!");

        _lblHsl = new Label
        {
            Location = new Point(210, 13),
            Size = new Size(205, 20),
            Font = new Font("Consolas", 10f),
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleRight,
            Cursor = Cursors.Hand
        };
        _lblHsl.Click += (s, e) => CopyToClipboard(_lblHsl.Text, "Copied HSL!");

        readoutCard.Controls.AddRange(new Control[] { _lblRgb, _lblHsl });
        Controls.Add(readoutCard);

        var lblPalette = new Label
        {
            Text = "CURATED PALETTE",
            Font = new Font("Segoe UI Semibold", 7.5f),
            ForeColor = TextMuted,
            Location = new Point(20, 358),
            AutoSize = true
        };
        Controls.Add(lblPalette);

        _paletteFlow = new FlowLayoutPanel
        {
            Location = new Point(18, 376),
            Size = new Size(429, 34),
            BackColor = Color.Transparent
        };

        string[] curatedHexes = {
            "#8B5CF6", "#A855F7", "#6366F1", "#EC4899",
            "#F43F5E", "#FF6B00", "#F59E0B", "#10B981",
            "#06B6D4", "#3B82F6", "#181824", "#0B0B11"
        };

        foreach (var hex in curatedHexes)
        {
            var c = ColorTranslator.FromHtml(hex);
            _paletteFlow.Controls.Add(CreateMiniSwatch(c, 28));
        }
        Controls.Add(_paletteFlow);

        var lblRecent = new Label
        {
            Text = "RECENT HISTORY",
            Font = new Font("Segoe UI Semibold", 7.5f),
            ForeColor = TextMuted,
            Location = new Point(20, 420),
            AutoSize = true
        };
        Controls.Add(lblRecent);

        var historyFlow = new FlowLayoutPanel
        {
            Location = new Point(18, 438),
            Size = new Size(429, 34),
            BackColor = Color.Transparent
        };

        for (int i = 0; i < 12; i++)
        {
            var box = CreateMiniSwatch(BgCard, 28);
            _historyBoxes.Add(box);
            historyFlow.Controls.Add(box);
        }
        Controls.Add(historyFlow);

        BuildHueBitmap();
        BuildSvBitmap();
        SyncUiFromHsv();
        AddToHistory(GetCurrentColor());
    }

    private void BuildHueBitmap()
    {
        int w = Math.Max(1, _hueCanvas.Width);
        int h = Math.Max(1, _hueCanvas.Height);
        _hueBitmap?.Dispose();
        _hueBitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);

        var data = _hueBitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] buffer = new byte[stride * h];

            for (int y = 0; y < h; y++)
            {
                float hue = (h <= 1) ? 0f : (y / (float)(h - 1)) * 360f;
                Color c = HsvToColor(hue, 1f, 1f);
                int rowOffset = y * stride;

                for (int x = 0; x < w; x++)
                {
                    int idx = rowOffset + x * 4;
                    buffer[idx] = c.B;
                    buffer[idx + 1] = c.G;
                    buffer[idx + 2] = c.R;
                    buffer[idx + 3] = 255;
                }
            }

            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
        }
        finally
        {
            _hueBitmap.UnlockBits(data);
        }
    }

    private void BuildSvBitmap()
    {
        int w = Math.Max(1, _svCanvas.Width);
        int h = Math.Max(1, _svCanvas.Height);

        if (_svBitmap == null || _svBitmap.Width != w || _svBitmap.Height != h)
        {
            _svBitmap?.Dispose();
            _svBitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        }

        var data = _svBitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] buffer = new byte[stride * h];

            for (int y = 0; y < h; y++)
            {
                float val = 1f - ((h <= 1) ? 0f : (y / (float)(h - 1)));
                int rowOffset = y * stride;

                for (int x = 0; x < w; x++)
                {
                    float sat = (w <= 1) ? 0f : (x / (float)(w - 1));
                    Color c = HsvToColor(_hue, sat, val);
                    int idx = rowOffset + x * 4;
                    buffer[idx] = c.B;
                    buffer[idx + 1] = c.G;
                    buffer[idx + 2] = c.R;
                    buffer[idx + 3] = 255;
                }
            }

            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
        }
        finally
        {
            _svBitmap.UnlockBits(data);
        }

        _cachedSvHue = _hue;
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }
    }

    private Button CreateHeaderButton(string text, Point loc, Color hoverColor)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = new Size(28, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.Transparent,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5f),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(32, 28, 44);
        btn.MouseEnter += (s, e) => btn.ForeColor = hoverColor;
        btn.MouseLeave += (s, e) => btn.ForeColor = TextMuted;
        return btn;
    }

    private Button CreateAccentButton(string text, Point loc, Size size, bool filled)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = size,
            FlatStyle = FlatStyle.Flat,
            BackColor = filled ? PurplePrimary : BgCard,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI Semibold", 9f),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = PurplePrimary;
        btn.FlatAppearance.MouseOverBackColor = filled ? PurpleGlow : Color.FromArgb(38, 30, 58);

        btn.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = GetRoundedRectPath(new Rectangle(0, 0, btn.Width - 1, btn.Height - 1), 8);
            using var brush = new SolidBrush(btn.BackColor);
            e.Graphics.FillPath(brush, path);
            using var pen = new Pen(PurplePrimary, 1f);
            e.Graphics.DrawPath(pen, path);

            TextRenderer.DrawText(e.Graphics, btn.Text, btn.Font,
                new Rectangle(0, 0, btn.Width, btn.Height), btn.ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        return btn;
    }

    private RoundedPanel CreateMiniSwatch(Color color, int size)
    {
        var p = new RoundedPanel
        {
            Size = new Size(size, size),
            BackColor = color,
            CornerRadius = 6,
            Margin = new Padding(0, 0, 7, 0),
            Cursor = Cursors.Hand
        };
        p.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = GetRoundedRectPath(new Rectangle(0, 0, p.Width - 1, p.Height - 1), 6);
            using var pen = new Pen(Color.FromArgb(80, 139, 92, 246), 1);
            e.Graphics.DrawPath(pen, path);
        };
        p.Click += (s, e) =>
        {
            SetFromColor(p.BackColor);
            CopyToClipboard(_txtHex.Text, $"Selected {_txtHex.Text}");
        };
        return p;
    }

    private void DrawPurpleOutline(object? sender, PaintEventArgs e)
    {
        if (sender is RoundedPanel rp)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = GetRoundedRectPath(new Rectangle(0, 0, rp.Width - 1, rp.Height - 1), rp.CornerRadius);
            using var pen = new Pen(PurplePrimary, 1.2f);
            e.Graphics.DrawPath(pen, path);
        }
    }

    private void PaintSvCanvas(object? sender, PaintEventArgs e)
    {
        if (_svBitmap == null || Math.Abs(_cachedSvHue - _hue) > 0.01f)
        {
            BuildSvBitmap();
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = _svCanvas.Width;
        int h = _svCanvas.Height;
        var rect = new Rectangle(0, 0, w, h);

        g.DrawImage(_svBitmap!, rect);

        using var path = GetRoundedRectPath(new Rectangle(0, 0, w - 1, h - 1), _svCanvas.CornerRadius);
        using var pen = new Pen(PurplePrimary, 1.5f);
        g.DrawPath(pen, path);

        float cx = _sat * Math.Max(0, w - 1);
        float cy = (1f - _val) * Math.Max(0, h - 1);
        using var outer = new Pen(Color.Black, 2.5f);
        using var inner = new Pen(Color.White, 1.5f);
        g.DrawEllipse(outer, cx - 6, cy - 6, 12, 12);
        g.DrawEllipse(inner, cx - 6, cy - 6, 12, 12);
    }

    private void PaintHueCanvas(object? sender, PaintEventArgs e)
    {
        if (_hueBitmap == null)
        {
            BuildHueBitmap();
        }

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = _hueCanvas.Width;
        int h = _hueCanvas.Height;
        var rect = new Rectangle(0, 0, w, h);

        g.DrawImage(_hueBitmap!, rect);

        using var path = GetRoundedRectPath(new Rectangle(0, 0, w - 1, h - 1), _hueCanvas.CornerRadius);
        using var pen = new Pen(PurplePrimary, 1.5f);
        g.DrawPath(pen, path);

        int indicatorY = (int)((_hue / 360f) * Math.Max(0, h - 1));
        using var markerPen = new Pen(Color.White, 2);
        g.DrawRectangle(markerPen, 1, Math.Clamp(indicatorY - 2, 1, Math.Max(1, h - 5)), Math.Max(1, w - 3), 4);
    }

    private void UpdateSvFromMouse(Point p)
    {
        _sat = Math.Clamp(p.X / (float)(_svCanvas.Width - 1), 0f, 1f);
        _val = 1f - Math.Clamp(p.Y / (float)(_svCanvas.Height - 1), 0f, 1f);
        SyncUiFromHsv();
    }

    private void UpdateHueFromMouse(int y)
    {
        _hue = Math.Clamp((y / (float)(_hueCanvas.Height - 1)) * 360f, 0f, 359.9f);
        SyncUiFromHsv();
    }

    private void SyncUiFromHsv()
    {
        _updatingFromCode = true;
        Color c = GetCurrentColor();
        _previewSwatch.BackColor = c;
        _txtHex.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        _lblRgb.Text = $"rgb({c.R}, {c.G}, {c.B})";

        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = Math.Max(r, Math.Max(g, b));
        float min = Math.Min(r, Math.Min(g, b));
        float l = (max + min) / 2f;
        float s = (max == min) ? 0f : (l > 0.5f ? (max - min) / (2f - max - min) : (max - min) / (max + min));
        _lblHsl.Text = $"hsl({Math.Round(_hue)}°, {Math.Round(s * 100)}%, {Math.Round(l * 100)}%)";

        _svCanvas.Invalidate();
        _hueCanvas.Invalidate();
        _updatingFromCode = false;
    }

    private void OnHexInputChanged(object? sender, EventArgs e)
    {
        if (_updatingFromCode) return;
        string raw = _txtHex.Text.Trim();
        if (!raw.StartsWith("#")) raw = "#" + raw;
        if (raw.Length == 7)
        {
            try
            {
                Color c = ColorTranslator.FromHtml(raw);
                SetFromColor(c, updateTextBox: false);
            }
            catch { }
        }
    }

    private void SetFromColor(Color c, bool updateTextBox = true)
    {
        ColorToHsv(c, out _hue, out _sat, out _val);
        if (updateTextBox)
        {
            SyncUiFromHsv();
        }
        else
        {
            _updatingFromCode = true;
            _previewSwatch.BackColor = c;
            _lblRgb.Text = $"rgb({c.R}, {c.G}, {c.B})";
            _svCanvas.Invalidate();
            _hueCanvas.Invalidate();
            _updatingFromCode = false;
        }
    }

    private void AddToHistory(Color c)
    {
        for (int i = _historyBoxes.Count - 1; i > 0; i--)
        {
            _historyBoxes[i].BackColor = _historyBoxes[i - 1].BackColor;
        }
        _historyBoxes[0].BackColor = c;
    }

    private void CopyToClipboard(string text, string statusMsg)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Clipboard.SetText(text);
        _lblStatus.Text = statusMsg;
    }

    private void PickScreenColor()
    {
        Opacity = 0.4;
        using var overlay = new EyedropperOverlay();
        if (overlay.ShowDialog() == DialogResult.OK)
        {
            SetFromColor(overlay.SelectedColor);
            AddToHistory(overlay.SelectedColor);
            CopyToClipboard(_txtHex.Text, $"Picked {_txtHex.Text}!");
        }
        Opacity = 1.0;
    }

    private Color GetCurrentColor() => HsvToColor(_hue, _sat, _val);

    private static Color HsvToColor(float h, float s, float v)
    {
        int hi = (int)Math.Floor(h / 60f) % 6;
        float f = (h / 60f) - (float)Math.Floor(h / 60f);

        int vInt = (int)Math.Round(v * 255f);
        int p = (int)Math.Round(v * (1f - s) * 255f);
        int q = (int)Math.Round(v * (1f - f * s) * 255f);
        int t = (int)Math.Round(v * (1f - (1f - f) * s) * 255f);

        return hi switch
        {
            0 => Color.FromArgb(vInt, t, p),
            1 => Color.FromArgb(q, vInt, p),
            2 => Color.FromArgb(p, vInt, t),
            3 => Color.FromArgb(p, q, vInt),
            4 => Color.FromArgb(t, p, vInt),
            _ => Color.FromArgb(vInt, p, q)
        };
    }

    private static void ColorToHsv(Color c, out float h, out float s, out float v)
    {
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = Math.Max(r, Math.Max(g, b));
        float min = Math.Min(r, Math.Min(g, b));
        float delta = max - min;

        h = 0f;
        if (delta > 0f)
        {
            if (max == r) h = 60f * (((g - b) / delta) % 6f);
            else if (max == g) h = 60f * (((b - r) / delta) + 2f);
            else h = 60f * (((r - g) / delta) + 4f);
            if (h < 0f) h += 360f;
        }

        s = (max == 0f) ? 0f : (delta / max);
        v = max;
    }

    public static GraphicsPath GetRoundedRectPath(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private Bitmap GenerateAppIcon(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.CompositingQuality = CompositingQuality.HighQuality;

        int margin = Math.Max(2, size / 16);
        var r = new Rectangle(margin, margin, size - margin * 2, size - margin * 2);
        int radius = size / 5;

        using (var path = GetRoundedRectPath(r, radius))
        {
            using var bgBrush = new SolidBrush(Color.FromArgb(11, 11, 17));
            g.FillPath(bgBrush, path);

            using var glowPen = new Pen(Color.FromArgb(139, 92, 246), Math.Max(1.5f, size / 32f));
            g.DrawPath(glowPen, path);
        }

        float cx = size / 2f;
        float cy = size / 2f;
        float hexR = size * 0.28f;
        var hexPoints = new PointF[6];
        for (int i = 0; i < 6; i++)
        {
            double angle = Math.PI / 3 * i - Math.PI / 6;
            hexPoints[i] = new PointF(
                cx + (float)(hexR * Math.Cos(angle)),
                cy + (float)(hexR * Math.Sin(angle))
            );
        }

        using (var hexPath = new GraphicsPath())
        {
            hexPath.AddPolygon(hexPoints);
            using var hexPen = new Pen(Color.FromArgb(168, 85, 247), Math.Max(1f, size / 48f));
            g.DrawPath(hexPen, hexPath);
        }

        float scale = size / 256f;
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-45);

        using (var dropBrush = new SolidBrush(Color.FromArgb(192, 132, 252)))
        using (var tipPen = new Pen(Color.FromArgb(243, 241, 250), 3.5f * scale))
        {
            g.FillPolygon(dropBrush, new PointF[] {
                new PointF(-6 * scale, -25 * scale),
                new PointF(6 * scale, -25 * scale),
                new PointF(10 * scale, 15 * scale),
                new PointF(0 * scale, 35 * scale),
                new PointF(-10 * scale, 15 * scale),
            });
            g.DrawPolygon(tipPen, new PointF[] {
                new PointF(-6 * scale, -25 * scale),
                new PointF(6 * scale, -25 * scale),
                new PointF(10 * scale, 15 * scale),
                new PointF(0 * scale, 35 * scale),
                new PointF(-10 * scale, 15 * scale),
            });

            using var bulbBrush = new SolidBrush(Color.FromArgb(139, 92, 246));
            g.FillEllipse(bulbBrush, -12 * scale, -50 * scale, 24 * scale, 28 * scale);
            g.DrawEllipse(tipPen, -12 * scale, -50 * scale, 24 * scale, 28 * scale);

            using var dropPath = new GraphicsPath();
            dropPath.AddEllipse(-4 * scale, 48 * scale, 8 * scale, 8 * scale);
            g.FillPath(dropBrush, dropPath);
        }

        g.ResetTransform();
        return bmp;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        _hueBitmap?.Dispose();
        _svBitmap?.Dispose();
        if (_hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }
    }
}

public class RoundedPanel : Panel
{
    public int CornerRadius { get; set; } = 10;
    public RoundedPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = MainForm.GetRoundedRectPath(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
        using var brush = new SolidBrush(BackColor);
        e.Graphics.FillPath(brush, path);
    }
}

public class EyedropperOverlay : Form
{
    public Color SelectedColor { get; private set; } = Color.White;
    private readonly Bitmap _screenCapture;
    private Point _cursorPos;

    public EyedropperOverlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;

        Rectangle bounds = SystemInformation.VirtualScreen;
        Location = bounds.Location;
        Size = bounds.Size;

        _screenCapture = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(_screenCapture))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }

        MouseDown += (s, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                SelectedColor = GetColorAtPoint(e.Location);
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        MouseMove += (s, e) =>
        {
            _cursorPos = e.Location;
            Invalidate();
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;

        g.DrawImageUnscaled(_screenCapture, 0, 0);

        int zoomRadius = 4;
        int cellSize = 11;
        int totalWidth = (zoomRadius * 2 + 1) * cellSize;

        int mx = _cursorPos.X + 15;
        int my = _cursorPos.Y + 15;

        if (mx + totalWidth > Width) mx = _cursorPos.X - totalWidth - 15;
        if (my + totalWidth > Height) my = _cursorPos.Y - totalWidth - 15;

        Color centerColor = GetColorAtPoint(_cursorPos);

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var borderPen = new Pen(Color.FromArgb(139, 92, 246), 2))
        using (var bgBrush = new SolidBrush(Color.FromArgb(19, 18, 28)))
        {
            g.FillRectangle(bgBrush, mx - 2, my - 2, totalWidth + 4, totalWidth + 24);
            g.DrawRectangle(borderPen, mx - 2, my - 2, totalWidth + 4, totalWidth + 24);
        }

        for (int dy = -zoomRadius; dy <= zoomRadius; dy++)
        {
            for (int dx = -zoomRadius; dx <= zoomRadius; dx++)
            {
                Color pixelColor = GetColorAtPoint(new Point(_cursorPos.X + dx, _cursorPos.Y + dy));
                int px = mx + (dx + zoomRadius) * cellSize;
                int py = my + (dy + zoomRadius) * cellSize;

                using var b = new SolidBrush(pixelColor);
                g.FillRectangle(b, px, py, cellSize, cellSize);

                if (dx == 0 && dy == 0)
                {
                    using var targetPen = new Pen(Color.FromArgb(139, 92, 246), 1.5f);
                    g.DrawRectangle(targetPen, px, py, cellSize - 1, cellSize - 1);
                }
            }
        }

        string hexText = $"#{centerColor.R:X2}{centerColor.G:X2}{centerColor.B:X2}";
        using var font = new Font("Consolas", 8.5f, FontStyle.Bold);
        using var textBrush = new SolidBrush(Color.FromArgb(243, 241, 250));
        g.DrawString(hexText, font, textBrush, mx + 4, my + totalWidth + 3);
    }

    private Color GetColorAtPoint(Point pt)
    {
        if (pt.X >= 0 && pt.X < _screenCapture.Width && pt.Y >= 0 && pt.Y < _screenCapture.Height)
        {
            return _screenCapture.GetPixel(pt.X, pt.Y);
        }
        return Color.Black;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _screenCapture?.Dispose();
        }
        base.Dispose(disposing);
    }
}
