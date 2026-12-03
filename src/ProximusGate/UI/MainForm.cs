using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
using ProximusGate.Core;
using ProximusGate.Models;

namespace ProximusGate.UI;

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}

public class MainForm : Form
{
    private readonly ConfigRepository _repo;
    private readonly bool _autoStartLaunch;

    private LocalProxyServer? _proxyServer;
    private CancellationTokenSource? _watchdogCts;
    private ConnectionState _connState = ConnectionState.Disconnected;
    private ProxyProfile? _activeProxy;
    private bool _forceExit;
    private readonly HashSet<string> _testingIds = new();

    // UI controls
    private readonly Panel _statusDot;
    private readonly Label _lblStatus;
    private readonly Label _lblCountryBadge;
    private readonly Label _lblActiveInfo;
    private readonly Button _btnConnect;
    private readonly Button _btnDisconnect;
    private readonly DataGridView _grid;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayConnectItem;
    private readonly ToolStripMenuItem _trayDisconnectItem;

    public MainForm(ConfigRepository repo, bool autoStartLaunch)
    {
        _repo = repo;
        _autoStartLaunch = autoStartLaunch;

        Text = AppRuntime.IsPortable ? "ProximusGate Portable — Системный прокси (USB)" : "ProximusGate — Системный прокси для Windows";
        Icon = Theme.LoadAppIcon();
        BackColor = Theme.BgPrimary;
        ForeColor = Theme.TextPrimary;
        MinimumSize = new Size(760, 560);
        Size = new Size(880, 640);
        StartPosition = FormStartPosition.CenterScreen;

        // Root layout
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(16),
            BackColor = Theme.BgPrimary
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 146));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Controls.Add(root);

        // ==================== ROW 0: HEADER ====================
        var headerPanel = new Panel { Dock = DockStyle.Fill };
        var lblTitle = Theme.CreateLabel(
            AppRuntime.IsPortable ? "ProximusGate Portable" : "ProximusGate",
            16f, true, Theme.TextPrimary
        );
        lblTitle.Location = new Point(0, 0);
        var lblSub = Theme.CreateLabel(
            AppRuntime.IsPortable
                ? "Портативный режим (флешка) • прокси сохраняются рядом с программой, без следов на ПК"
                : $"Системный прокси-шлюз • Windows {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}",
            8.5f, false, AppRuntime.IsPortable ? Theme.AccentCyan : Theme.TextSecondary
        );
        lblSub.Location = new Point(2, 29);
        headerPanel.Controls.Add(lblTitle);
        headerPanel.Controls.Add(lblSub);

        var topBtnFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 6, 0, 0)
        };

        var btnSplit = Theme.CreateButton("Исключения сайтов", Theme.BgElevated, Theme.AccentCyan, 150, 36);
        btnSplit.Margin = new Padding(0, 0, 8, 0);
        btnSplit.Click += (_, _) => OpenSplitTunnelDialog();

        var btnSettings = Theme.CreateButton("Настройки", Theme.BgElevated, Theme.TextPrimary, 108, 36);
        btnSettings.Margin = new Padding(0, 0, 8, 0);
        btnSettings.Click += (_, _) => OpenSettingsDialog();

        var btnTray = Theme.CreateButton("В трей", Theme.BgElevated, Theme.TextSecondary, 84, 36);
        btnTray.Click += (_, _) => HideToTray();

        topBtnFlow.Controls.Add(btnSplit);
        topBtnFlow.Controls.Add(btnSettings);
        topBtnFlow.Controls.Add(btnTray);
        headerPanel.Controls.Add(topBtnFlow);
        root.Controls.Add(headerPanel, 0, 0);

        // ==================== ROW 1: STATUS CARD ====================
        var statusCard = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.BgSurface,
            Padding = new Padding(16),
            Margin = new Padding(0, 6, 0, 10)
        };
        statusCard.Paint += (s, e) =>
        {
            using var pen = new Pen(Theme.BorderSubtle, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, statusCard.Width - 1, statusCard.Height - 1);
        };

        var statusTop = new Panel { Dock = DockStyle.Top, Height = 32 };
        _statusDot = new Panel
        {
            Size = new Size(14, 14),
            Location = new Point(0, 8),
            BackColor = Theme.TextMuted
        };
        _statusDot.Paint += (s, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.Clear(Theme.BgSurface);
            using var brush = new SolidBrush(_statusDot.BackColor);
            e.Graphics.FillEllipse(brush, 0, 0, 13, 13);
        };

        _lblStatus = Theme.CreateLabel("Отключено", 13f, true, Theme.TextPrimary);
        _lblStatus.Location = new Point(22, 3);

        _lblCountryBadge = new Label
        {
            Text = "Страна определится при подключении",
            BackColor = Theme.BadgeBg,
            ForeColor = Theme.AccentCyan,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleCenter
        };

        statusTop.Controls.Add(_lblCountryBadge);
        statusTop.Controls.Add(_lblStatus);
        statusTop.Controls.Add(_statusDot);

        _lblActiveInfo = new Label
        {
            Text = "Прокси не выбран — добавьте или выберите сервер ниже",
            ForeColor = Theme.TextSecondary,
            Font = new Font("Segoe UI", 9.5f),
            Dock = DockStyle.Top,
            Height = 26,
            TextAlign = ContentAlignment.MiddleLeft
        };

        var btnRow = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 44,
            ColumnCount = 2,
            RowCount = 1
        };
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _btnConnect = Theme.CreateButton("Подключить", Theme.AccentEmerald, Color.White, 160, 40, bold: true);
        _btnConnect.Dock = DockStyle.Fill;
        _btnConnect.FlatAppearance.BorderSize = 0;
        _btnConnect.Margin = new Padding(0, 0, 8, 0);
        _btnConnect.Click += (_, _) => ConnectSelected();

        _btnDisconnect = Theme.CreateButton("Отключить", Theme.AccentRed, Color.White, 160, 40, bold: true);
        _btnDisconnect.Dock = DockStyle.Fill;
        _btnDisconnect.FlatAppearance.BorderSize = 0;
        _btnDisconnect.Margin = new Padding(8, 0, 0, 0);
        _btnDisconnect.Enabled = false;
        _btnDisconnect.Click += (_, _) => Disconnect();

        btnRow.Controls.Add(_btnConnect, 0, 0);
        btnRow.Controls.Add(_btnDisconnect, 1, 0);

        statusCard.Controls.Add(btnRow);
        statusCard.Controls.Add(_lblActiveInfo);
        statusCard.Controls.Add(statusTop);
        root.Controls.Add(statusCard, 0, 1);

        // ==================== ROW 2: PROXY TOOLBAR ====================
        var toolbarPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 6) };
        var lblList = Theme.CreateLabel("Список прокси-серверов", 11f, true, Theme.TextPrimary);
        lblList.Location = new Point(0, 10);
        toolbarPanel.Controls.Add(lblList);

        var listBtnFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        var btnTestOne = Theme.CreateButton("Тест", Theme.BgElevated, Theme.AccentCyan, 74, 34, bold: true);
        btnTestOne.Margin = new Padding(0, 0, 6, 0);
        btnTestOne.Click += async (_, _) => await TestSelectedProxyAsync();

        var btnTestAll = Theme.CreateButton("Проверить все", Theme.BgElevated, Theme.TextPrimary, 122, 34);
        btnTestAll.Margin = new Padding(0, 0, 6, 0);
        btnTestAll.Click += async (_, _) => await TestAllProxiesAsync();

        var btnAdd = Theme.CreateButton("+ Добавить", Theme.BgElevated, Theme.AccentEmerald, 108, 34, bold: true);
        btnAdd.Margin = new Padding(0, 0, 6, 0);
        btnAdd.Click += (_, _) => AddProxy();

        var btnEdit = Theme.CreateButton("Изменить", Theme.BgElevated, Theme.TextPrimary, 92, 34);
        btnEdit.Margin = new Padding(0, 0, 6, 0);
        btnEdit.Click += (_, _) => EditSelectedProxy();

        var btnDelete = Theme.CreateButton("Удалить", Theme.BgElevated, Theme.AccentRed, 84, 34);
        btnDelete.Click += (_, _) => DeleteSelectedProxy();

        listBtnFlow.Controls.Add(btnTestOne);
        listBtnFlow.Controls.Add(btnTestAll);
        listBtnFlow.Controls.Add(btnAdd);
        listBtnFlow.Controls.Add(btnEdit);
        listBtnFlow.Controls.Add(btnDelete);
        toolbarPanel.Controls.Add(listBtnFlow);
        root.Controls.Add(toolbarPanel, 0, 2);

        // ==================== ROW 3: PROXY TABLE ====================
        _grid = CreateStyledGrid();
        _grid.SelectionChanged += (_, _) => OnGridSelectionChanged();
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) ConnectSelected();
        };
        root.Controls.Add(_grid, 0, 3);

        // ==================== SYSTEM TRAY ====================
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("Открыть ProximusGate", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        _trayConnectItem = new ToolStripMenuItem("Подключить", null, (_, _) => ConnectSelected());
        _trayDisconnectItem = new ToolStripMenuItem("Отключить", null, (_, _) => Disconnect()) { Enabled = false };
        trayMenu.Items.Add(_trayConnectItem);
        trayMenu.Items.Add(_trayDisconnectItem);
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Выход", null, (_, _) => ExitApplication());

        _trayIcon = new NotifyIcon
        {
            Icon = Theme.LoadAppIcon(),
            Text = "ProximusGate — Отключено",
            Visible = true,
            ContextMenuStrip = trayMenu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        // Ensure Windows proxy is ALWAYS restored on logout/shutdown
        SystemEvents.SessionEnding += OnSessionEnding;
        FormClosing += OnFormClosing;
        Shown += OnFormShown;

        RefreshGrid();
        UpdateStatusUi();
    }

    private DataGridView CreateStyledGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.BgSurface,
            BorderStyle = BorderStyle.FixedSingle,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Theme.BorderSubtle,
            EnableHeadersVisualStyles = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowTemplate = { Height = 36 }
        };

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.BgElevated,
            ForeColor = Theme.TextSecondary,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Padding = new Padding(6, 4, 6, 4)
        };
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;

        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.BgSurface,
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.BgSelected,
            SelectionForeColor = Theme.TextPrimary,
            Font = new Font("Segoe UI", 9.5f),
            Padding = new Padding(6, 2, 6, 2)
        };

        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColCountry", HeaderText = "Страна", FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColName", HeaderText = "Название", FillWeight = 22 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColProto", HeaderText = "Протокол", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColEndpoint", HeaderText = "Хост:Порт", FillWeight = 22 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColExitIp", HeaderText = "Внешний IP", FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColPing", HeaderText = "Пинг / Статус", FillWeight = 16 });

        return grid;
    }

    private void OnFormShown(object? sender, EventArgs e)
    {
        if (!AppRuntime.IsPortable) SystemProxyManager.SetAutostart(_repo.Data.Settings.AutoConnectOnBoot);

        if (_autoStartLaunch && _repo.Data.Settings.AutoConnectOnBoot)
        {
            var lastId = _repo.Data.LastConnectedProxyId ?? _repo.Data.SelectedProxyId;
            var profile = _repo.GetById(lastId) ?? _repo.Data.Proxies.FirstOrDefault();
            if (profile != null)
            {
                _repo.Data.SelectedProxyId = profile.Id;
                RefreshGrid();
                ConnectToProxy(profile);
                if (_repo.Data.Settings.MinimizeToTray)
                {
                    HideToTray();
                }
            }
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        Disconnect(silent: true);
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_forceExit && _repo.Data.Settings.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        Disconnect(silent: true);
        SystemEvents.SessionEnding -= OnSessionEnding;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _forceExit = true;
        Close();
    }

    // ==================== PROXY LIST UI ====================

    private void RefreshGrid()
    {
        if (InvokeRequired)
        {
            Invoke(new Action(RefreshGrid));
            return;
        }

        var selectedId = _repo.Data.SelectedProxyId;
        _grid.Rows.Clear();

        int selectRowIdx = -1;
        for (int i = 0; i < _repo.Data.Proxies.Count; i++)
        {
            var p = _repo.Data.Proxies[i];
            string pingText;
            Color pingColor = Theme.TextMuted;

            if (_testingIds.Contains(p.Id))
            {
                pingText = "Проверка…";
                pingColor = Theme.AccentCyan;
            }
            else if (!string.IsNullOrWhiteSpace(p.LastError))
            {
                pingText = $"Ошибка: {p.LastError}";
                pingColor = Theme.AccentRed;
            }
            else if (p.LatencyMs > 0)
            {
                pingText = $"{p.LatencyMs} мс";
                pingColor = p.LatencyMs < 200 ? Theme.AccentEmerald
                    : (p.LatencyMs < 500 ? Theme.AccentAmber : Theme.AccentRed);
            }
            else
            {
                pingText = "Не проверен";
            }

            string prefix = (_connState == ConnectionState.Connected && _activeProxy?.Id == p.Id) ? "● " : "";
            int rowIdx = _grid.Rows.Add(
                p.CountryLabel(),
                prefix + p.DisplayName(),
                p.ProtocolLabel,
                $"{p.Host}:{p.Port}",
                string.IsNullOrWhiteSpace(p.ExitIp) ? "—" : p.ExitIp,
                pingText
            );
            _grid.Rows[rowIdx].Tag = p.Id;
            _grid.Rows[rowIdx].Cells["ColPing"].Style.ForeColor = pingColor;
            _grid.Rows[rowIdx].Cells["ColProto"].Style.ForeColor = Theme.AccentCyan;

            if (p.Id == selectedId) selectRowIdx = rowIdx;
        }

        if (selectRowIdx >= 0 && selectRowIdx < _grid.Rows.Count)
        {
            _grid.ClearSelection();
            _grid.Rows[selectRowIdx].Selected = true;
        }
        else if (_grid.Rows.Count > 0)
        {
            _grid.Rows[0].Selected = true;
            _repo.Data.SelectedProxyId = _grid.Rows[0].Tag as string;
        }

        UpdateStatusUi();
    }

    private ProxyProfile? GetSelectedProfile()
    {
        if (_grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is string id)
        {
            return _repo.GetById(id);
        }
        return _repo.GetById(_repo.Data.SelectedProxyId) ?? _repo.Data.Proxies.FirstOrDefault();
    }

    private void OnGridSelectionChanged()
    {
        if (_grid.SelectedRows.Count > 0 && _grid.SelectedRows[0].Tag is string id)
        {
            _repo.Data.SelectedProxyId = id;
            _repo.Save();
            UpdateStatusUi();
        }
    }

    private void UpdateStatusUi(string? extraMessage = null)
    {
        if (InvokeRequired)
        {
            Invoke(new Action(() => UpdateStatusUi(extraMessage)));
            return;
        }

        var shown = _activeProxy ?? GetSelectedProfile();

        switch (_connState)
        {
            case ConnectionState.Disconnected:
                _lblStatus.Text = "Отключено";
                _statusDot.BackColor = Theme.TextMuted;
                _btnConnect.Enabled = true;
                _btnDisconnect.Enabled = false;
                _trayConnectItem.Enabled = true;
                _trayDisconnectItem.Enabled = false;
                _trayIcon.Text = "ProximusGate — Отключено";
                break;

            case ConnectionState.Connecting:
                _lblStatus.Text = "Подключение…";
                _statusDot.BackColor = Theme.AccentAmber;
                _btnConnect.Enabled = false;
                _btnDisconnect.Enabled = true;
                _trayConnectItem.Enabled = false;
                _trayDisconnectItem.Enabled = true;
                _trayIcon.Text = "ProximusGate — Подключение…";
                break;

            case ConnectionState.Connected:
                _lblStatus.Text = "Подключено";
                _statusDot.BackColor = Theme.AccentEmerald;
                _btnConnect.Enabled = false;
                _btnDisconnect.Enabled = true;
                _trayConnectItem.Enabled = false;
                _trayDisconnectItem.Enabled = true;
                var trayDesc = shown != null && !string.IsNullOrWhiteSpace(shown.CountryName)
                    ? $"ProximusGate — {shown.CountryName} ({shown.ExitIp})"
                    : "ProximusGate — Подключено";
                _trayIcon.Text = trayDesc.Length > 63 ? trayDesc[..63] : trayDesc;
                break;

            case ConnectionState.Reconnecting:
                _lblStatus.Text = "Переподключение / поиск резерва…";
                _statusDot.BackColor = Theme.AccentAmber;
                _btnConnect.Enabled = false;
                _btnDisconnect.Enabled = true;
                _trayConnectItem.Enabled = false;
                _trayDisconnectItem.Enabled = true;
                _trayIcon.Text = "ProximusGate — Поиск резерва…";
                break;
        }
        _statusDot.Invalidate();

        if (shown != null && !string.IsNullOrWhiteSpace(shown.CountryName))
        {
            var ipPart = string.IsNullOrWhiteSpace(shown.ExitIp) ? "" : $" • {shown.ExitIp}";
            _lblCountryBadge.Text = $"{shown.CountryLabel()}{ipPart}";
        }
        else
        {
            _lblCountryBadge.Text = "Страна определится при подключении";
        }

        if (shown != null)
        {
            var modeTag = _repo.Data.Settings.SplitTunnelMode switch
            {
                SplitTunnelMode.EXCLUDE => "Исключения",
                SplitTunnelMode.INCLUDE => "Только список",
                _ => "Все сайты"
            };
            var suffix = !string.IsNullOrWhiteSpace(extraMessage)
                ? $" • {extraMessage}"
                : (_connState == ConnectionState.Connected && _proxyServer != null
                    ? $" • Локальный шлюз 127.0.0.1:{_proxyServer.LocalPort} ({modeTag})"
                    : $" • Режим: {modeTag}");
            _lblActiveInfo.Text = $"Выбран: {shown.DisplayName()} ({shown.ProtocolLabel} • {shown.Host}:{shown.Port}){suffix}";
        }
        else
        {
            _lblActiveInfo.Text = "Прокси не выбран — нажмите «+ Добавить», чтобы добавить сервер";
        }
    }

    // ==================== CONNECT / DISCONNECT / FAILOVER ====================

    private void ConnectSelected()
    {
        var profile = GetSelectedProfile();
        if (profile == null)
        {
            MessageBox.Show(this, "Сначала добавьте хотя бы один прокси-сервер.", "ProximusGate", MessageBoxButtons.OK, MessageBoxIcon.Information);
            AddProxy();
            return;
        }
        ConnectToProxy(profile);
    }

    private void ConnectToProxy(ProxyProfile profile)
    {
        StopProxyInternals();

        _connState = ConnectionState.Connecting;
        _activeProxy = profile;
        UpdateStatusUi("Запуск локального шлюза…");

        try
        {
            var server = new LocalProxyServer(profile, _repo.Data.Settings);
            int localPort = server.Start();
            _proxyServer = server;

            SystemProxyManager.EnableSystemProxy(localPort, _repo.Data.Settings.LanBypass);

            _repo.Data.SelectedProxyId = profile.Id;
            _repo.Data.LastConnectedProxyId = profile.Id;
            _repo.Save();

            _connState = ConnectionState.Connected;
            RefreshGrid();
            UpdateStatusUi();

            // Auto-detect real country & exit IP in background
            _ = DetectGeoIpAfterConnectAsync(profile.Id);

            // Start failover watchdog if enabled
            if (_repo.Data.Settings.AutoFailover)
            {
                StartFailoverWatchdog();
            }
        }
        catch (Exception ex)
        {
            Disconnect(silent: true);
            UpdateStatusUi($"Ошибка запуска: {ex.Message}");
            MessageBox.Show(this, $"Не удалось подключить прокси:\n{ex.Message}", "Ошибка подключения", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task DetectGeoIpAfterConnectAsync(string profileId)
    {
        var profile = _repo.GetById(profileId);
        if (profile == null) return;

        var res = await ProxyTester.TestProxyAsync(profile);
        if (_connState != ConnectionState.Connected || _activeProxy?.Id != profileId) return;

        if (res.Success)
        {
            profile.CountryName = res.CountryName;
            profile.CountryCode = res.CountryCode;
            profile.ExitIp = res.ExitIp;
            profile.LatencyMs = res.LatencyMs;
            profile.LastError = string.Empty;
            _repo.UpsertProxy(profile);
            _activeProxy = profile;
            RefreshGrid();
            UpdateStatusUi($"Пинг {res.LatencyMs} мс");
        }
        else
        {
            profile.LastError = res.Error;
            RefreshGrid();
            UpdateStatusUi($"Внимание: прокси не ответил на тест ({res.Error})");
        }
    }

    private void StartFailoverWatchdog()
    {
        _watchdogCts?.Cancel();
        _watchdogCts?.Dispose();
        _watchdogCts = new CancellationTokenSource();
        var ct = _watchdogCts.Token;

        _ = Task.Run(async () =>
        {
            int consecutiveFailures = 0;
            try
            {
                await Task.Delay(20000, ct).ConfigureAwait(false);
                while (!ct.IsCancellationRequested)
                {
                    var active = _activeProxy;
                    if (active == null || _connState != ConnectionState.Connected) break;

                    bool healthy = await ProxyTester.QuickHealthCheckAsync(active, ct).ConfigureAwait(false);
                    if (healthy)
                    {
                        consecutiveFailures = 0;
                    }
                    else
                    {
                        consecutiveFailures++;
                        if (consecutiveFailures >= 2)
                        {
                            _connState = ConnectionState.Reconnecting;
                            UpdateStatusUi("Прокси не отвечает — поиск резервного сервера…");

                            // 1. Retry active server once
                            var retry = await ProxyTester.TestProxyAsync(active, ct).ConfigureAwait(false);
                            if (retry.Success && !ct.IsCancellationRequested)
                            {
                                consecutiveFailures = 0;
                                _connState = ConnectionState.Connected;
                                UpdateStatusUi($"Соединение восстановлено ({retry.LatencyMs} мс)");
                                await Task.Delay(30000, ct).ConfigureAwait(false);
                                continue;
                            }

                            // 2. Try other saved profiles
                            var candidates = _repo.Data.Proxies.Where(p => p.Id != active.Id).ToList();
                            ProxyProfile? working = null;
                            foreach (var cand in candidates)
                            {
                                if (ct.IsCancellationRequested) return;
                                var check = await ProxyTester.TestProxyAsync(cand, ct).ConfigureAwait(false);
                                if (check.Success)
                                {
                                    cand.CountryName = check.CountryName;
                                    cand.CountryCode = check.CountryCode;
                                    cand.ExitIp = check.ExitIp;
                                    cand.LatencyMs = check.LatencyMs;
                                    cand.LastError = string.Empty;
                                    _repo.UpsertProxy(cand);
                                    working = cand;
                                    break;
                                }
                            }

                            if (working != null && !ct.IsCancellationRequested)
                            {
                                var target = working;
                                BeginInvoke(new Action(() =>
                                {
                                    ConnectToProxy(target);
                                    _trayIcon.ShowBalloonTip(
                                        3000,
                                        "ProximusGate — Резервный сервер",
                                        $"Автоматическое переключение на {target.DisplayName()} ({target.CountryLabel()})",
                                        ToolTipIcon.Info
                                    );
                                }));
                                return;
                            }
                            else
                            {
                                UpdateStatusUi("Все серверы недоступны, повтор через 20 сек…");
                            }
                        }
                    }

                    await Task.Delay(30000, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, ct);
    }

    private void StopProxyInternals()
    {
        try { _watchdogCts?.Cancel(); } catch { }
        try { _watchdogCts?.Dispose(); } catch { }
        _watchdogCts = null;

        try { _proxyServer?.Stop(); } catch { }
        try { _proxyServer?.Dispose(); } catch { }
        _proxyServer = null;
    }

    private void Disconnect(bool silent = false)
    {
        StopProxyInternals();
        SystemProxyManager.RestoreSystemProxy();
        _activeProxy = null;
        _connState = ConnectionState.Disconnected;
        if (!silent)
        {
            RefreshGrid();
            UpdateStatusUi();
        }
    }

    // ==================== CRUD & TESTS ====================

    private void AddProxy()
    {
        using var dlg = new ProxyEditorForm(null);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.ResultProfile != null)
        {
            _repo.UpsertProxy(dlg.ResultProfile);
            _repo.Data.SelectedProxyId = dlg.ResultProfile.Id;
            _repo.Save();
            RefreshGrid();
        }
    }

    private void EditSelectedProxy()
    {
        var profile = GetSelectedProfile();
        if (profile == null) return;

        using var dlg = new ProxyEditorForm(profile);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.ResultProfile != null)
        {
            _repo.UpsertProxy(dlg.ResultProfile);
            RefreshGrid();
            if (_connState == ConnectionState.Connected && _activeProxy?.Id == dlg.ResultProfile.Id)
            {
                ConnectToProxy(dlg.ResultProfile);
            }
        }
    }

    private void DeleteSelectedProxy()
    {
        var profile = GetSelectedProfile();
        if (profile == null) return;

        var res = MessageBox.Show(
            this,
            $"Удалить сервер «{profile.DisplayName()}» из списка?",
            "Удаление прокси",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question
        );
        if (res != DialogResult.Yes) return;

        if (_connState == ConnectionState.Connected && _activeProxy?.Id == profile.Id)
        {
            Disconnect();
        }
        _repo.DeleteProxy(profile.Id);
        RefreshGrid();
    }

    private async Task TestSelectedProxyAsync()
    {
        var profile = GetSelectedProfile();
        if (profile == null) return;
        await TestSingleProfileAsync(profile);
    }

    private async Task TestAllProxiesAsync()
    {
        var list = _repo.Data.Proxies.ToList();
        if (list.Count == 0) return;

        var tasks = list.Select(TestSingleProfileAsync).ToArray();
        await Task.WhenAll(tasks);
    }

    private async Task TestSingleProfileAsync(ProxyProfile profile)
    {
        _testingIds.Add(profile.Id);
        RefreshGrid();

        var res = await ProxyTester.TestProxyAsync(profile);
        if (res.Success)
        {
            profile.CountryName = res.CountryName;
            profile.CountryCode = res.CountryCode;
            profile.ExitIp = res.ExitIp;
            profile.LatencyMs = res.LatencyMs;
            profile.LastError = string.Empty;
        }
        else
        {
            profile.LatencyMs = -1;
            profile.LastError = res.Error;
        }

        _repo.UpsertProxy(profile);
        _testingIds.Remove(profile.Id);
        RefreshGrid();
    }

    // ==================== SPLIT TUNNEL & SETTINGS ====================

    private void OpenSplitTunnelDialog()
    {
        using var dlg = new SplitTunnelForm(_repo.Data.Settings);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _repo.Data.Settings.SplitTunnelMode = dlg.SelectedMode;
            _repo.Data.Settings.SplitTunnelDomains = dlg.Domains;
            _repo.Save();

            if (_connState == ConnectionState.Connected && _activeProxy != null)
            {
                ConnectToProxy(_activeProxy);
            }
            else
            {
                UpdateStatusUi();
            }
        }
    }

    private void OpenSettingsDialog()
    {
        using var dlg = new SettingsForm(_repo.Data.Settings);
        dlg.ExportRequested += ExportJsonBackup;
        dlg.ImportRequested += ImportJsonBackup;

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _repo.Data.Settings.AutoConnectOnBoot = dlg.AutoConnectOnBoot;
            _repo.Data.Settings.AutoFailover = dlg.AutoFailover;
            _repo.Data.Settings.LanBypass = dlg.LanBypass;
            _repo.Data.Settings.MinimizeToTray = dlg.MinimizeToTray;
            _repo.Save();

            SystemProxyManager.SetAutostart(dlg.AutoConnectOnBoot);

            if (_connState == ConnectionState.Connected && _activeProxy != null)
            {
                ConnectToProxy(_activeProxy);
            }
        }
    }

    private void ExportJsonBackup()
    {
        using var sfd = new SaveFileDialog
        {
            Title = "Экспорт профилей ProximusGate",
            Filter = "JSON файлы (*.json)|*.json|Все файлы (*.*)|*.*",
            FileName = "proximusgate-backup.json"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                File.WriteAllText(sfd.FileName, _repo.ExportBackupJson());
                MessageBox.Show(this, "Список прокси успешно экспортирован!", "Экспорт JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Ошибка экспорта: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void ImportJsonBackup()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Импорт профилей ProximusGate",
            Filter = "JSON файлы (*.json)|*.json|Все файлы (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == DialogResult.OK)
        {
            try
            {
                var content = File.ReadAllText(ofd.FileName);
                int count = _repo.ImportBackupJson(content);
                RefreshGrid();
                MessageBox.Show(this, $"Импортировано профилей: {count}", "Импорт JSON", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Ошибка импорта JSON: {ex.Message}", "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
