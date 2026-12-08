using System.Diagnostics;

namespace WorkoutTimer;

static class Program
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--check")) { WorkoutClock.SelfCheck(); return 0; }

        ApplicationConfiguration.Initialize();
        // Bildschirm an und PC wach halten, solange die App läuft – verhindert die Sperre bei Inaktivität.
        // Gilt für diesen Thread und endet automatisch mit dem Prozess.
        SetThreadExecutionState(0x80000000 /* ES_CONTINUOUS */ | 0x2 /* ES_DISPLAY_REQUIRED */ | 0x1 /* ES_SYSTEM_REQUIRED */);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(24) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new TimerPanel(), 0, 0);
        layout.Controls.Add(new TimerPanel(), 1, 0);

        var form = new Form { Text = "Timer", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath), ClientSize = new Size(1240, 700), MinimumSize = new Size(600, 520), BackColor = Color.FromArgb(0x12, 0x11, 0x15) };
        form.HandleCreated += (_, _) =>
        {
            // Dunkle Titelleiste: helle Schrift/Symbole, dazu die Fensterfarbe als Leistenfarbe (Farbe erst ab Windows 11, sonst wirkungslos)
            int dark = 1, caption = 0x151112; // COLORREF 0x00BBGGRR = BackColor #121115
            DwmSetWindowAttribute(form.Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
            DwmSetWindowAttribute(form.Handle, 35 /* DWMWA_CAPTION_COLOR */, ref caption, sizeof(int));
        };
        form.Controls.Add(layout);
        var headline = new Label
        {
            Text = "Play the long game", Dock = DockStyle.Top, Height = 260, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(0x4C, 0xAF, 0x50), // gleiches Grün wie die Button-Symbole
        };
        form.Controls.Add(headline);
        void FitHeadline()
        {
            // 104 px, in schmalen Fenstern kleiner, damit der Text nicht abgeschnitten wird (Text ist ca. 10 em breit)
            var px = Math.Max(12f, Math.Min(104f, form.ClientSize.Width / 10.5f));
            if (headline.Font.Size == px) return;
            headline.Font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        form.Resize += (_, _) => FitHeadline();
        FitHeadline();
        Application.Run(form);
        return 0;
    }
}

enum ClockState { Idle, Countdown, Running, Paused }

/// <summary>Timer-Logik ohne UI. Zeit kommt aus einer Uhr (Stopwatch), nicht aus gezählten Ticks – driftet nicht.</summary>
class WorkoutClock(Func<TimeSpan> now)
{
    public static readonly TimeSpan CountdownLength = TimeSpan.FromSeconds(15);

    TimeSpan _accumulated; // gelaufene Zeit vor dem letzten Start
    TimeSpan _mark;        // Zeitpunkt des letzten Starts (bzw. Countdown-Starts)

    public ClockState State { get; private set; }

    /// <summary>Startet bei 0 (auch mitten im Lauf oder nach Stop); nach Pause läuft die Zeit weiter. Im Countdown: sofort los bzw. Countdown neu.</summary>
    public void Start(bool withCountdown = false)
    {
        if (State is ClockState.Idle or ClockState.Running) _accumulated = TimeSpan.Zero;
        _mark = now();
        State = withCountdown ? ClockState.Countdown : ClockState.Running;
    }

    /// <summary>Hält die Zeit an. Im Countdown: bricht den Countdown ab.</summary>
    public void Pause()
    {
        if (State == ClockState.Running)
        {
            _accumulated += now() - _mark;
            State = ClockState.Paused;
        }
        else if (State == ClockState.Countdown)
            State = _accumulated > TimeSpan.Zero ? ClockState.Paused : ClockState.Idle;
    }

    /// <summary>Hält an und lässt die letzte Zeit stehen; der nächste Start beginnt bei 0.</summary>
    public void Stop()
    {
        if (State == ClockState.Running) _accumulated += now() - _mark;
        State = ClockState.Idle;
    }

    /// <summary>Lässt einen abgelaufenen Countdown in den Lauf übergehen. Vor dem Anzeigen aufrufen.</summary>
    public void Update()
    {
        if (State == ClockState.Countdown && now() - _mark >= CountdownLength)
        {
            _mark += CountdownLength; // Lauf beginnt exakt am Countdown-Ende, nicht erst beim nächsten Tick
            State = ClockState.Running;
        }
    }

    public TimeSpan Elapsed => State == ClockState.Running ? _accumulated + (now() - _mark) : _accumulated;
    public TimeSpan CountdownLeft => CountdownLength - (now() - _mark);

    public string Display => State == ClockState.Countdown
        ? Math.Ceiling(CountdownLeft.TotalSeconds).ToString("0")
        : $"{(int)Elapsed.TotalMinutes:00}:{Elapsed.Seconds:00}"; // TotalMinutes: läuft über 59:59 hinaus weiter

    /// <summary>Aufruf: Timer.exe --check (Exitcode 0 = ok).</summary>
    public static void SelfCheck()
    {
        var t = TimeSpan.Zero;
        var c = new WorkoutClock(() => t);
        void Wait(double s) { t += TimeSpan.FromSeconds(s); c.Update(); }
        void Expect(ClockState state, string display)
        {
            if (c.State != state || c.Display != display)
                throw new Exception($"erwartet {state} {display}, ist {c.State} {c.Display}");
        }

        Expect(ClockState.Idle, "00:00");
        c.Start(); Wait(65); Expect(ClockState.Running, "01:05");
        c.Pause(); Wait(30); Expect(ClockState.Paused, "01:05");
        c.Start(); Wait(5); Expect(ClockState.Running, "01:10");             // Fortsetzen nach Pause
        c.Start(); Wait(3); Expect(ClockState.Running, "00:03");             // Start im Lauf: Neustart bei 0
        c.Stop(); Wait(10); Expect(ClockState.Idle, "00:03");                // Stop lässt die letzte Zeit stehen
        c.Start(); Wait(2); Expect(ClockState.Running, "00:02");             // nach Stop: wieder ab 0

        c.Start(withCountdown: true); Expect(ClockState.Countdown, "15");    // Countdown-Start im Lauf
        Wait(14.5); Expect(ClockState.Countdown, "1");
        Wait(2.5); Expect(ClockState.Running, "00:02");                      // Countdown zählt nicht mit
        c.Pause(); c.Start(withCountdown: true); Wait(3); Expect(ClockState.Countdown, "12");
        c.Pause(); Expect(ClockState.Paused, "00:02");                       // Countdown abgebrochen
        c.Start(withCountdown: true); Wait(16); Expect(ClockState.Running, "00:03"); // nach Pause: läuft weiter
        Wait(3600); Expect(ClockState.Running, "60:03");
        c.Stop(); Expect(ClockState.Idle, "60:03");
        c.Start(withCountdown: true); c.Pause(); Expect(ClockState.Idle, "00:00");
        c.Start(withCountdown: true); Wait(5); c.Start(); Wait(1); Expect(ClockState.Running, "00:01");   // Play im Countdown: sofort los
        c.Start(withCountdown: true); Wait(5); c.Start(withCountdown: true); Wait(14); Expect(ClockState.Countdown, "1"); // Countdown neu gestartet
        c.Stop(); Expect(ClockState.Idle, "00:00");
    }
}

enum Icon { Play, Countdown, Pause, Stop }

/// <summary>Flacher Button, der sein Symbol selbst zeichnet (gefüllt, skaliert mit der Größe).</summary>
class IconButton : Button
{
    static readonly Color Active = Color.FromArgb(0x4C, 0xAF, 0x50), Inactive = Color.FromArgb(0x2B, 0x3B, 0x2D);
    readonly Icon _icon;

    public IconButton(Icon icon)
    {
        _icon = icon;
        SetStyle(ControlStyles.Selectable, false); // kein Fokusrahmen
        Dock = DockStyle.Fill;
        Margin = new Padding(4);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.FromArgb(0x2A, 0x29, 0x2F);
        FlatAppearance.MouseDownBackColor = Color.FromArgb(0x35, 0x34, 0x3B);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); // Hintergrund inkl. Hover
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Enabled ? Active : Inactive);
        float s = Math.Min(Width, Height) * 0.5f, cx = Width / 2f, cy = Height / 2f, h = s / 2;
        void Triangle(float left, float right) =>
            g.FillPolygon(brush, new PointF[] { new(left, cy - h), new(right, cy), new(left, cy + h) });
        switch (_icon)
        {
            case Icon.Play: Triangle(cx - s * 0.4f, cx + s * 0.5f); break;
            case Icon.Countdown: Triangle(cx - s * 0.75f, cx); Triangle(cx, cx + s * 0.75f); break;
            case Icon.Pause:
                g.FillRectangle(brush, cx - s * 0.42f, cy - h, s * 0.3f, s);
                g.FillRectangle(brush, cx + s * 0.12f, cy - h, s * 0.3f, s);
                break;
            case Icon.Stop: g.FillRectangle(brush, cx - h, cy - h, s, s); break;
        }
    }
}

class TimerPanel : UserControl
{
    const int ButtonRowHeight = 96;

    readonly WorkoutClock _clock;
    readonly Label _display = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
    readonly IconButton _startCountdown = new(Icon.Countdown), _start = new(Icon.Play), _pause = new(Icon.Pause), _stop = new(Icon.Stop);
    readonly System.Windows.Forms.Timer _refresh = new() { Interval = 100 };

    public TimerPanel()
    {
        var stopwatch = Stopwatch.StartNew(); // eigene Uhr je Panel – nichts geteilt
        _clock = new WorkoutClock(() => stopwatch.Elapsed);
        Dock = DockStyle.Fill;
        Margin = new Padding(24);
        Padding = new Padding(12);
        BackColor = Color.FromArgb(0x1C, 0x1B, 0x1F);

        var tips = new ToolTip();
        tips.SetToolTip(_startCountdown, "Start nach 15 Sekunden Countdown");
        tips.SetToolTip(_start, "Start / Fortsetzen (im Lauf: Neustart bei 00:00)");
        tips.SetToolTip(_pause, "Pause");
        tips.SetToolTip(_stop, "Stop (Zeit bleibt stehen)");

        var buttons = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = ButtonRowHeight, ColumnCount = 4, RowCount = 1 };
        buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        foreach (var b in new[] { _startCountdown, _start, _pause, _stop })
        {
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            buttons.Controls.Add(b);
        }

        Controls.Add(_display); // zuerst hinzufügen = zuletzt gedockt, füllt den Rest
        Controls.Add(buttons);

        _start.Click += (_, _) => { _clock.Start(); Render(); };
        _startCountdown.Click += (_, _) => { _clock.Start(withCountdown: true); Render(); };
        _pause.Click += (_, _) => { _clock.Pause(); Render(); };
        _stop.Click += (_, _) => { _clock.Stop(); Render(); };
        _refresh.Tick += (_, _) => Render();
        _refresh.Start();
        Render();
    }

    void Render()
    {
        _clock.Update();
        var s = _clock.State;
        _display.Text = _clock.Display;
        _display.ForeColor = s switch
        {
            ClockState.Countdown => Color.FromArgb(0xFB, 0x92, 0x3C),
            ClockState.Paused => Color.FromArgb(0x7A, 0x78, 0x80),
            _ => Color.FromArgb(0x4C, 0xAF, 0x50), // gleiches Grün wie die Button-Symbole
        };
        _pause.Enabled = s is ClockState.Running or ClockState.Countdown;
        _stop.Enabled = s != ClockState.Idle;
    }

    // Font hier setzen, nicht im Resize des Labels: ein Font-Wechsel setzt ein gedocktes Label auf
    // seine Ursprungsgröße zurück; das Layout nach base.OnResize dockt es wieder korrekt.
    protected override void OnResize(EventArgs e)
    {
        float w = ClientSize.Width - Padding.Horizontal, h = ClientSize.Height - Padding.Vertical - ButtonRowHeight;
        var px = Math.Max(12f, Math.Min(w / 3.2f, h * 0.8f)); // "00:00" ist fett etwa 3,2 em breit
        var old = _display.Font;
        var font = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
        if (font.Equals(old)) font.Dispose(); // gleiche Größe: der Setter würde den neuen Font ignorieren – alten behalten
        else
        {
            _display.Font = font;
            if (!ReferenceEquals(old, Font)) old.Dispose(); // geerbten Standard-Font nicht entsorgen
        }
        base.OnResize(e);
        PerformLayout();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _refresh.Dispose();
        base.Dispose(disposing);
    }
}
