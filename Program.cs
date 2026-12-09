using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HexPicker;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

public class MainForm : Form
{
    // Theme Colors
    private readonly Color BgMain = Color.FromArgb(13, 13, 18);       // #0D0D12
    private readonly Color BgCard = Color.FromArgb(21, 21, 30);       // #15151E
    private readonly Color BgInput = Color.FromArgb(28, 28, 40);      // #1C1C28
    private readonly Color PurpleBorder = Color.FromArgb(139, 92, 246); // #8B5CF6
    private readonly Color PurpleGlow = Color.FromArgb(168, 85, 247);   // #A855F7
    private readonly Color TextPrimary = Color.FromArgb(244, 244, 248);
    private readonly Color TextMuted = Color.FromArgb(148, 148, 168);

    // HSV State
    private float _hue = 262f;       // 0 - 360
    private float _sat = 0.63f;      // 0 - 1
    private float _val = 0.96f;      // 0 - 1
    private bool _updatingFromCode = false;

    // Controls
    private readonly DoubleBufferedPanel _svCanvas;
    private readonly DoubleBufferedPanel _hueCanvas;
    private readonly Panel _previewSwatch;
    private readonly TextBox _txtHex;
    private readonly Label _lblRgb;
    private readonly Label _lblHsl;
    private readonly Label _lblStatus;
    private readonly FlowLayoutPanel _paletteFlow;
    private readonly List<Panel> _historyBoxes = new();

    private bool _draggingSv = false;
    private bool _draggingHue = false;
    private bool _pickingScreen = false;
    private readonly System.Windows.Forms.Timer _eyedropperTimer;

    // Dragging borderless form
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

    // Screen pixel reading
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr hdc, int nXPos, int nYPos);

    public MainForm()
    {
        Text = "HexPicker";
        Size = new Size(460, 490);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgMain;
        ForeColor = TextPrimary;
        DoubleBuffered = true;
        KeyPreview = true;

        // Outer Purple Window Border
        Paint += (s, e) =>
        {
            using var pen = new Pen(PurpleBorder, 1.5f);
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        };

        // Top Title Bar
        var titleBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 38,
            BackColor = BgCard
        };
        titleBar.Paint += (s, e) =>
        {
            using var pen = new Pen(Color.FromArgb(60, 139, 92, 246), 1);
            e.Graphics.DrawLine(pen, 0, titleBar.Height - 1, titleBar.Width, titleBar.Height - 1);
        };
        titleBar.MouseDown += DragWindow;

        var lblTitle = new Label
        {
            Text = "◈  HEX PICKER",
            Font = new Font("Segoe UI Semibold", 9.5f),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(14, 10)
        };
        lblTitle.MouseDown += DragWindow;

        var btnClose = CreateTopButton("✕", new Point(Width - 36, 4), Color.FromArgb(239, 68, 68));
        btnClose.Click += (s, e) => Close();

        var btnMin = CreateTopButton("—", new Point(Width - 70, 4), PurpleGlow);
        btnMin.Click += (s, e) => WindowState = FormWindowState.Minimized;

        titleBar.Controls.AddRange(new Control[] { lblTitle, btnMin, btnClose });
        Controls.Add(titleBar);

        // Main Saturation / Value Box
        _svCanvas = new DoubleBufferedPanel
        {
            Location = new Point(18, 54),
            Size = new Size(260, 230),
            Cursor = Cursors.Cross
        };
        _svCanvas.Paint += PaintSvCanvas;
        _svCanvas.MouseDown += (s, e) => { _draggingSv = true; UpdateSvFromMouse(e.Location); };
        _svCanvas.MouseMove += (s, e) => { if (_draggingSv) UpdateSvFromMouse(e.Location); };
        _svCanvas.MouseUp += (s, e) => { _draggingSv = false; AddToHistory(GetCurrentColor()); };
        Controls.Add(_svCanvas);

        // Vertical Hue Slider
        _hueCanvas = new DoubleBufferedPanel
        {
            Location = new Point(290, 54),
            Size = new Size(24, 230),
            Cursor = Cursors.Hand
        };
        _hueCanvas.Paint += PaintHueCanvas;
        _hueCanvas.MouseDown += (s, e) => { _draggingHue = true; UpdateHueFromMouse(e.Y); };
        _hueCanvas.MouseMove += (s, e) => { if (_draggingHue) UpdateHueFromMouse(e.Y); };
        _hueCanvas.MouseUp += (s, e) => { _draggingHue = false; AddToHistory(GetCurrentColor()); };
        Controls.Add(_hueCanvas);

        // Right Column: Preview + Controls
        int rightX = 328;
        int rightW = 114;

        _previewSwatch = new Panel
        {
            Location = new Point(rightX, 54),
            Size = new Size(rightW, 64),
            BackColor = GetCurrentColor()
        };
        _previewSwatch.Paint += DrawPurpleOutline;
        Controls.Add(_previewSwatch);

        // HEX Input Card
        var hexBoxContainer = new Panel
        {
            Location = new Point(rightX, 128),
            Size = new Size(rightW, 34),
            BackColor = BgInput
        };
        hexBoxContainer.Paint += DrawPurpleOutline;

        _txtHex = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = BgInput,
            ForeColor = TextPrimary,
            Font = new Font("Consolas", 11f, FontStyle.Bold),
            Location = new Point(8, 8),
            Width = rightW - 16,
            MaxLength = 7,
            TextAlign = HorizontalAlignment.Center
        };
        _txtHex.TextChanged += OnHexInputChanged;
        hexBoxContainer.Controls.Add(_txtHex);
        Controls.Add(hexBoxContainer);

        // Copy HEX Button
        var btnCopyHex = CreateAccentButton("Copy HEX", new Point(rightX, 170), new Size(rightW, 32), true);
        btnCopyHex.Click += (s, e) => CopyToClipboard(_txtHex.Text, "Copied HEX");
        Controls.Add(btnCopyHex);

        // Eyedropper Button
        var btnEyedrop = CreateAccentButton("Eyedropper", new Point(rightX, 210), new Size(rightW, 32), false);
        btnEyedrop.Click += (s, e) => StartEyedropper();
        Controls.Add(btnEyedrop);

        // Status Feedback Label
        _lblStatus = new Label
        {
            Location = new Point(rightX, 250),
            Size = new Size(rightW, 34),
            Font = new Font("Segoe UI", 8f),
            ForeColor = PurpleGlow,
            TextAlign = ContentAlignment.TopCenter,
            Text = "Ready"
        };
        Controls.Add(_lblStatus);

        // Readout Strip (RGB & HSL clickable to copy)
        var readoutCard = new Panel
        {
            Location = new Point(18, 298),
            Size = new Size(424, 42),
            BackColor = BgCard
        };
        readoutCard.Paint += DrawPurpleOutline;

        _lblRgb = new Label
        {
            Location = new Point(12, 12),
            Size = new Size(200, 20),
            Font = new Font("Consolas", 9.5f),
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _lblRgb.Click += (s, e) => CopyToClipboard(_lblRgb.Text, "Copied RGB");

        _lblHsl = new Label
        {
            Location = new Point(220, 12),
            Size = new Size(192, 20),
            Font = new Font("Consolas", 9.5f),
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleRight,
            Cursor = Cursors.Hand
        };
        _lblHsl.Click += (s, e) => CopyToClipboard(_lblHsl.Text, "Copied HSL");

        readoutCard.Controls.AddRange(new Control[] { _lblRgb, _lblHsl });
        Controls.Add(readoutCard);

        // Curated Palette Section
        var lblPalette = new Label
        {
            Text = "CURATED PALETTE",
            Font = new Font("Segoe UI Semibold", 8f),
            ForeColor = TextMuted,
            Location = new Point(18, 352),
            AutoSize = true
        };
        Controls.Add(lblPalette);

        _paletteFlow = new FlowLayoutPanel
        {
            Location = new Point(18, 372),
            Size = new Size(424, 34),
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };

        string[] curatedHexes = {
            "#8B5CF6", "#A855F7", "#6366F1", "#EC4899",
            "#FF6B00", "#F97316", "#06B6D4", "#10B981",
            "#F4F4F8", "#1E1E2E", "#121218", "#09090D"
        };

        foreach (var hex in curatedHexes)
        {
            var c = ColorTranslator.FromHtml(hex);
            var swatch = CreateMiniSwatch(c, 28);
            _paletteFlow.Controls.Add(swatch);
        }
        Controls.Add(_paletteFlow);

        // Recent History Section
        var lblRecent = new Label
        {
            Text = "RECENT",
            Font = new Font("Segoe UI Semibold", 8f),
            ForeColor = TextMuted,
            Location = new Point(18, 416),
            AutoSize = true
        };
        Controls.Add(lblRecent);

        var historyFlow = new FlowLayoutPanel
        {
            Location = new Point(18, 436),
            Size = new Size(424, 32),
            BackColor = Color.Transparent
        };

        for (int i = 0; i < 12; i++)
        {
            var box = CreateMiniSwatch(BgCard, 28);
            _historyBoxes.Add(box);
            historyFlow.Controls.Add(box);
        }
        Controls.Add(historyFlow);

        // Eyedropper Timer
        _eyedropperTimer = new System.Windows.Forms.Timer { Interval = 25 };
        _eyedropperTimer.Tick += EyedropperTick;

        KeyDown += (s, e) =>
        {
            if (_pickingScreen && (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
            {
                StopEyedropper(true);
            }
        };

        SyncUiFromHsv();
        AddToHistory(GetCurrentColor());
    }

    private void DragWindow(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }
    }

    private Button CreateTopButton(string text, Point loc, Color hoverColor)
    {
        var btn = new Button
        {
            Text = text,
            Location = loc,
            Size = new Size(30, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.Transparent,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 9f),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.FlatAppearance.MouseOverBackColor = Color.FromArgb(35, 35, 50);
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
            BackColor = filled ? PurpleBorder : BgCard,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI Semibold", 9f),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.FlatAppearance.BorderColor = PurpleBorder;
        btn.FlatAppearance.MouseOverBackColor = filled ? PurpleGlow : Color.FromArgb(36, 30, 56);
        return btn;
    }

    private Panel CreateMiniSwatch(Color color, int size)
    {
        var p = new Panel
        {
            Size = new Size(size, size),
            BackColor = color,
            Margin = new Padding(0, 0, 7, 0),
            Cursor = Cursors.Hand
        };
        p.Paint += (s, e) =>
        {
            using var pen = new Pen(Color.FromArgb(110, 139, 92, 246), 1);
            e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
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
        if (sender is Control c)
        {
            using var pen = new Pen(PurpleBorder, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
        }
    }

    private void PaintSvCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, _svCanvas.Width, _svCanvas.Height);

        Color pureHue = HsvToColor(_hue, 1f, 1f);
        using (var whiteToHue = new LinearGradientBrush(rect, Color.White, pureHue, LinearGradientMode.Horizontal))
        {
            g.FillRectangle(whiteToHue, rect);
        }
        using (var transparentToBlack = new LinearGradientBrush(rect, Color.FromArgb(0, 0, 0, 0), Color.Black, LinearGradientMode.Vertical))
        {
            g.FillRectangle(transparentToBlack, rect);
        }

        // Purple Border
        using (var borderPen = new Pen(PurpleBorder, 1))
        {
            g.DrawRectangle(borderPen, 0, 0, _svCanvas.Width - 1, _svCanvas.Height - 1);
        }

        // Selector Ring
        float cx = _sat * (_svCanvas.Width - 1);
        float cy = (1f - _val) * (_svCanvas.Height - 1);
        using var outerRing = new Pen(Color.Black, 2.5f);
        using var innerRing = new Pen(Color.White, 1.5f);
        g.DrawEllipse(outerRing, cx - 6, cy - 6, 12, 12);
        g.DrawEllipse(innerRing, cx - 6, cy - 6, 12, 12);
    }

    private void PaintHueCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        int h = _hueCanvas.Height;
        int w = _hueCanvas.Width;

        for (int y = 0; y < h; y++)
        {
            float hue = (y / (float)(h - 1)) * 360f;
            using var pen = new Pen(HsvToColor(hue, 1f, 1f));
            g.DrawLine(pen, 0, y, w, y);
        }

        using (var borderPen = new Pen(PurpleBorder, 1))
        {
            g.DrawRectangle(borderPen, 0, 0, w - 1, h - 1);
        }

        int indicatorY = (int)((_hue / 360f) * (h - 1));
        using var markerPen = new Pen(Color.White, 2);
        g.DrawRectangle(markerPen, 1, Math.Clamp(indicatorY - 2, 1, h - 5), w - 3, 4);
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

        // Compute HSL for display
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
            catch { /* Ignore invalid partial hex */ }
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

    private void StartEyedropper()
    {
        _pickingScreen = true;
        _lblStatus.Text = "Hover & press\nSPACE or ESC";
        _eyedropperTimer.Start();
    }

    private void StopEyedropper(bool keep)
    {
        _pickingScreen = false;
        _eyedropperTimer.Stop();
        if (keep)
        {
            AddToHistory(GetCurrentColor());
            CopyToClipboard(_txtHex.Text, $"Picked {_txtHex.Text}");
        }
    }

    private void EyedropperTick(object? sender, EventArgs e)
    {
        Point pos = Cursor.Position;
        IntPtr hdc = GetDC(IntPtr.Zero);
        uint pixel = GetPixel(hdc, pos.X, pos.Y);
        ReleaseDC(IntPtr.Zero, hdc);

        int r = (int)(pixel & 0x000000FF);
        int g = (int)((pixel & 0x0000FF00) >> 8);
        int b = (int)((pixel & 0x00FF0000) >> 16);
        SetFromColor(Color.FromArgb(r, g, b));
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
}

public class DoubleBufferedPanel : Panel
{
    public DoubleBufferedPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
    }
}
