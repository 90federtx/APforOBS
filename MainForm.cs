using System.Diagnostics;
using APforOBS.Audio;

namespace APforOBS;

public sealed class MainForm : Form
{
    private readonly AudioRouter _router = new();
    private readonly System.Windows.Forms.Timer _watchTimer;
    private readonly System.Windows.Forms.Timer _vuTimer;

    private ComboBox _deviceCombo = null!;
    private Button _refreshDevicesBtn = null!;
    private Button _toggleBtn = null!;
    private CheckBox _autoConnectCheck = null!;
    private TrackBar _volumeTrack = null!;
    private Label _volumeValueLabel = null!;
    private Label _statusBadge = null!;
    private Label _processLabel = null!;
    private Panel _vuPanel = null!;
    private NotifyIcon _trayIcon = null!;

    private float _latestPeak;
    private float _smoothedPeak;
    private bool _userWantsCapture = true;

    private static readonly Color BgDark = Color.FromArgb(24, 24, 28);
    private static readonly Color CardDark = Color.FromArgb(34, 34, 40);
    private static readonly Color AccentPink = Color.FromArgb(250, 45, 72); // Apple Music accent
    private static readonly Color AccentGreen = Color.FromArgb(46, 204, 113);
    private static readonly Color TextPrimary = Color.FromArgb(245, 245, 247);
    private static readonly Color TextMuted = Color.FromArgb(160, 160, 170);

    public MainForm()
    {
        var ver = typeof(MainForm).Assembly.GetName().Version;
        string versionText = ver != null ? $"v{ver.Major}.{ver.Minor}.{ver.Build}" : "";
        Text = $"APforOBS {versionText} — Cattura Audio Apple Music per OBS";
        ClientSize = new Size(504, 456);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgDark;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;

        BuildUi();
        SetupTrayIcon();
        LoadOutputDevices();

        _router.PeakLevelChanged += peak => _latestPeak = peak;
        _router.Stopped += OnRouterStopped;

        _watchTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _watchTimer.Tick += WatchTimer_Tick;
        _watchTimer.Start();

        _vuTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _vuTimer.Tick += VuTimer_Tick;
        _vuTimer.Start();

        UpdateProcessStatus();
    }

    private void BuildUi()
    {
        var headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = CardDark,
            Padding = new Padding(18, 14, 18, 10)
        };

        var titleLabel = new Label
        {
            Text = "APforOBS",
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = AccentPink,
            AutoSize = true,
            Location = new Point(18, 12)
        };

        var subtitleLabel = new Label
        {
            Text = "Cattura SOLO l'audio di Apple Music (WASAPI Loopback)",
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(20, 44)
        };

        _statusBadge = new Label
        {
            Text = "INATTIVO",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = TextPrimary,
            BackColor = Color.FromArgb(70, 70, 80),
            TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(92, 26),
            Location = new Point(394, 22)
        };

        headerPanel.Controls.AddRange([titleLabel, subtitleLabel, _statusBadge]);
        Controls.Add(headerPanel);

        int y = 88;

        // Process status card
        var procCard = CreateCard(18, y, 468, 56);
        _processLabel = new Label
        {
            Text = "Ricerca di Apple Music in corso...",
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(14, 17)
        };
        procCard.Controls.Add(_processLabel);
        Controls.Add(procCard);
        y += 68;

        // Output device selection card
        var deviceCard = CreateCard(18, y, 468, 86);
        var deviceTitle = new Label
        {
            Text = "Dispositivo di uscita (es. CABLE Input per VB-Cable o cuffie/HDMI):",
            Font = new Font("Segoe UI", 8.8f),
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(14, 12)
        };

        _deviceCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(14, 38),
            Width = 356,
            BackColor = BgDark,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat
        };

        _refreshDevicesBtn = new Button
        {
            Text = "Aggiorna",
            Location = new Point(378, 37),
            Size = new Size(76, 27),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(52, 52, 62),
            ForeColor = TextPrimary,
            Cursor = Cursors.Hand
        };
        _refreshDevicesBtn.FlatAppearance.BorderSize = 0;
        _refreshDevicesBtn.Click += (_, _) => LoadOutputDevices();

        deviceCard.Controls.AddRange([deviceTitle, _deviceCombo, _refreshDevicesBtn]);
        Controls.Add(deviceCard);
        y += 98;

        // Volume + VU meter card
        var audioCard = CreateCard(18, y, 468, 92);
        var volLabel = new Label
        {
            Text = "Volume:",
            Font = new Font("Segoe UI", 9f),
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(14, 14)
        };

        _volumeTrack = new TrackBar
        {
            Minimum = 0,
            Maximum = 200,
            Value = 100,
            TickFrequency = 25,
            Location = new Point(74, 8),
            Size = new Size(330, 32),
            BackColor = CardDark
        };
        _volumeTrack.ValueChanged += (_, _) =>
        {
            _router.Gain = _volumeTrack.Value / 100f;
            _volumeValueLabel.Text = $"{_volumeTrack.Value}%";
        };

        _volumeValueLabel = new Label
        {
            Text = "100%",
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Location = new Point(410, 14)
        };

        var vuLabel = new Label
        {
            Text = "Livello audio Apple Music:",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = TextMuted,
            AutoSize = true,
            Location = new Point(14, 48)
        };

        _vuPanel = new Panel
        {
            Location = new Point(14, 68),
            Size = new Size(440, 14),
            BackColor = BgDark
        };
        _vuPanel.Paint += VuPanel_Paint;

        audioCard.Controls.AddRange([volLabel, _volumeTrack, _volumeValueLabel, vuLabel, _vuPanel]);
        Controls.Add(audioCard);
        y += 104;

        // Controls row
        _autoConnectCheck = new CheckBox
        {
            Text = "Avvia/riconnetti automaticamente quando Apple Music è aperto",
            Checked = true,
            AutoSize = true,
            ForeColor = TextMuted,
            Location = new Point(20, y + 6)
        };
        _autoConnectCheck.CheckedChanged += (_, _) =>
        {
            if (_autoConnectCheck.Checked && !_router.IsRunning)
            {
                _userWantsCapture = true;
                TryStartCapture(showErrorIfMissing: false);
            }
        };
        Controls.Add(_autoConnectCheck);
        y += 34;

        _toggleBtn = new Button
        {
            Text = "Avvia Cattura Audio",
            Location = new Point(18, y),
            Size = new Size(468, 40),
            FlatStyle = FlatStyle.Flat,
            BackColor = AccentPink,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        _toggleBtn.FlatAppearance.BorderSize = 0;
        _toggleBtn.Click += ToggleBtn_Click;
        Controls.Add(_toggleBtn);
    }

    private static Panel CreateCard(int x, int y, int width, int height)
    {
        return new Panel
        {
            Location = new Point(x, y),
            Size = new Size(width, height),
            BackColor = CardDark
        };
    }

    private void SetupTrayIcon()
    {
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Mostra APforOBS", null, (_, _) => ShowFromTray());
        trayMenu.Items.Add("Esci", null, (_, _) =>
        {
            _trayIcon.Visible = false;
            Application.Exit();
        });

        _trayIcon = new NotifyIcon
        {
            Text = "APforOBS — Apple Music Audio",
            Icon = SystemIcons.Application,
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_autoConnectCheck.Checked && _userWantsCapture && !_router.IsRunning)
        {
            TryStartCapture(showErrorIfMissing: false);
        }
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized)
        {
            Hide();
        }
    }

    private void LoadOutputDevices()
    {
        var previousId = (_deviceCombo.SelectedItem as AudioDeviceItem)?.Id;
        var devices = AudioRouter.GetOutputDevices();

        _deviceCombo.Items.Clear();
        foreach (var dev in devices)
        {
            _deviceCombo.Items.Add(dev);
        }

        if (_deviceCombo.Items.Count == 0) return;

        // Restore previous selection, or auto-select best virtual cable (CABLE Input -> VoiceMeeter -> Voicemod)
        int indexToSelect = 0;
        if (previousId != null)
        {
            int idx = devices.FindIndex(d => d.Id == previousId);
            if (idx >= 0) indexToSelect = idx;
        }
        else
        {
            var bestVirtual = devices
                .Select((d, i) => (Device: d, Index: i))
                .Where(x => x.Device.IsVirtualCable)
                .OrderBy(x => x.Device.VirtualPriority)
                .FirstOrDefault();
            if (bestVirtual.Device != null) indexToSelect = bestVirtual.Index;
        }

        _deviceCombo.SelectedIndex = indexToSelect;
    }

    private void ToggleBtn_Click(object? sender, EventArgs e)
    {
        if (_router.IsRunning)
        {
            _userWantsCapture = false;
            _router.Stop();
            UpdateUiState();
        }
        else
        {
            _userWantsCapture = true;
            TryStartCapture(showErrorIfMissing: true);
        }
    }

    private void TryStartCapture(bool showErrorIfMissing)
    {
        if (_deviceCombo.SelectedItem is not AudioDeviceItem selectedDevice)
        {
            if (showErrorIfMissing)
                MessageBox.Show("Seleziona un dispositivo di uscita audio.", "APforOBS", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var proc = AudioRouter.FindAppleMusicProcess();
        if (proc == null)
        {
            if (showErrorIfMissing)
                MessageBox.Show("Apple Music non è aperto. Apri Apple Music e riprova!", "APforOBS", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            _router.Gain = _volumeTrack.Value / 100f;
            _router.Start(proc.Id, proc.ProcessName, selectedDevice.Id);
            UpdateUiState();
        }
        catch (Exception ex)
        {
            _userWantsCapture = false;
            MessageBox.Show($"Errore nell'avvio della cattura WASAPI:\n{ex.Message}", "APforOBS", MessageBoxButtons.OK, MessageBoxIcon.Error);
            UpdateUiState();
        }
    }

    private void WatchTimer_Tick(object? sender, EventArgs e)
    {
        UpdateProcessStatus();

        if (_router.IsRunning && _router.ActiveProcessId.HasValue)
        {
            bool exited = false;
            try
            {
                using var p = Process.GetProcessById(_router.ActiveProcessId.Value);
                exited = p.HasExited;
            }
            catch
            {
                exited = true;
            }

            if (exited)
            {
                _router.Stop();
                UpdateUiState();
                return;
            }

            // Auto-switch if another Apple Music process becomes the active audio producer
            using var bestProc = AudioRouter.FindAppleMusicProcess();
            if (bestProc != null && bestProc.Id != _router.ActiveProcessId.Value)
            {
                if (_deviceCombo.SelectedItem is AudioDeviceItem selectedDevice)
                {
                    try
                    {
                        _router.Gain = _volumeTrack.Value / 100f;
                        _router.Start(bestProc.Id, bestProc.ProcessName, selectedDevice.Id);
                        UpdateUiState();
                    }
                    catch
                    {
                        // Keep current capture if switching fails
                    }
                }
            }
        }
        else if (_autoConnectCheck.Checked && _userWantsCapture)
        {
            // Auto-start when Apple Music is detected and auto-connect is enabled
            using var proc = AudioRouter.FindAppleMusicProcess();
            if (proc != null)
            {
                TryStartCapture(showErrorIfMissing: false);
            }
        }
    }

    private void UpdateProcessStatus()
    {
        if (_router.IsRunning)
        {
            _processLabel.Text = $"● Cattura attiva da: {_router.ActiveProcessName}.exe (PID {_router.ActiveProcessId})";
            _processLabel.ForeColor = AccentGreen;
            return;
        }

        using var proc = AudioRouter.FindAppleMusicProcess();
        if (proc != null)
        {
            _processLabel.Text = $"✓ Apple Music rilevato: {proc.ProcessName}.exe (PID {proc.Id}) — Pronto";
            _processLabel.ForeColor = TextPrimary;
        }
        else
        {
            _processLabel.Text = "○ Apple Music non trovato. Apri l'app Apple Music...";
            _processLabel.ForeColor = TextMuted;
        }
    }

    private void OnRouterStopped(string? errorMessage)
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            UpdateUiState();
            if (!string.IsNullOrEmpty(errorMessage))
            {
                _processLabel.Text = $"⚠ Cattura interrotta: {errorMessage}";
                _processLabel.ForeColor = Color.Orange;
            }
        });
    }

    private void UpdateUiState()
    {
        bool running = _router.IsRunning;
        _statusBadge.Text = running ? "ATTIVO" : "INATTIVO";
        _statusBadge.BackColor = running ? AccentGreen : Color.FromArgb(70, 70, 80);

        _toggleBtn.Text = running ? "Ferma Cattura Audio" : "Avvia Cattura Audio";
        _toggleBtn.BackColor = running ? Color.FromArgb(65, 65, 76) : AccentPink;

        _deviceCombo.Enabled = !running;
        _refreshDevicesBtn.Enabled = !running;

        UpdateProcessStatus();
    }

    private void VuTimer_Tick(object? sender, EventArgs e)
    {
        float target = _router.IsRunning ? _latestPeak : 0f;
        _smoothedPeak = target > _smoothedPeak
            ? _smoothedPeak + (target - _smoothedPeak) * 0.5f
            : _smoothedPeak * 0.85f;

        if (_smoothedPeak < 0.005f) _smoothedPeak = 0f;
        _vuPanel.Invalidate();
    }

    private void VuPanel_Paint(object? sender, PaintEventArgs e)
    {
        var rect = _vuPanel.ClientRectangle;
        int fillWidth = (int)(rect.Width * Math.Clamp(_smoothedPeak, 0f, 1f));
        if (fillWidth <= 0) return;

        Color barColor = _smoothedPeak > 0.85f
            ? AccentPink
            : _smoothedPeak > 0.6f
                ? Color.FromArgb(241, 196, 15)
                : AccentGreen;

        using var brush = new SolidBrush(barColor);
        e.Graphics.FillRectangle(brush, 0, 0, fillWidth, rect.Height);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _watchTimer.Stop();
        _vuTimer.Stop();
        _router.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        base.OnFormClosing(e);
    }
}
