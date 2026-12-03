using System.Drawing;
using System.Windows.Forms;
using ProximusGate.Core;
using ProximusGate.Models;

namespace ProximusGate.UI;

public class SettingsForm : Form
{
    private readonly CheckBox _cbAutoBoot;
    private readonly CheckBox _cbFailover;
    private readonly CheckBox _cbLanBypass;
    private readonly CheckBox _cbMinTray;

    public bool AutoConnectOnBoot => !AppRuntime.IsPortable && _cbAutoBoot.Checked;
    public bool AutoFailover => _cbFailover.Checked;
    public bool LanBypass => _cbLanBypass.Checked;
    public bool MinimizeToTray => _cbMinTray.Checked;

    public event Action? ExportRequested;
    public event Action? ImportRequested;

    public SettingsForm(AppSettings settings)
    {
        Text = AppRuntime.IsPortable ? "Настройки ProximusGate Portable" : "Настройки ProximusGate";
        Icon = Theme.LoadAppIcon();
        BackColor = Theme.BgPrimary;
        ForeColor = Theme.TextPrimary;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(490, 380);

        int y = 18;
        var lblHeader = Theme.CreateLabel("Параметры работы", 11f, true, Theme.TextPrimary);
        lblHeader.Location = new Point(18, y);
        Controls.Add(lblHeader);
        y += 32;

        _cbAutoBoot = CreateCheck(
            AppRuntime.IsPortable
                ? "Автозапуск с Windows (отключён в Portable-режиме для флешки)"
                : "Автозапуск и автоподключение при включении Windows",
            !AppRuntime.IsPortable && settings.AutoConnectOnBoot,
            y
        );
        if (AppRuntime.IsPortable)
        {
            _cbAutoBoot.Enabled = false;
            _cbAutoBoot.ForeColor = Theme.TextMuted;
        }
        Controls.Add(_cbAutoBoot);
        y += 32;

        _cbFailover = CreateCheck("Автопереподключение и резервный сервер (Failover)", settings.AutoFailover, y);
        Controls.Add(_cbFailover);
        y += 32;

        _cbLanBypass = CreateCheck("Исключать локальную сеть (LAN Bypass: 192.168.*, 10.*)", settings.LanBypass, y);
        Controls.Add(_cbLanBypass);
        y += 32;

        _cbMinTray = CreateCheck(
            AppRuntime.IsPortable
                ? "Сворачивать в трей при закрытии (выключите для выхода по крестику)"
                : "Сворачивать в системный трей при закрытии окна",
            settings.MinimizeToTray,
            y
        );
        Controls.Add(_cbMinTray);
        y += 38;

        var lblPath = new Label
        {
            Text = $"Хранилище прокси: {AppRuntime.DataDirectory}",
            ForeColor = Theme.AccentCyan,
            Font = new Font("Segoe UI", 8.5f),
            AutoEllipsis = true,
            Bounds = new Rectangle(18, y, 454, 22)
        };
        Controls.Add(lblPath);
        y += 30;

        var lblBackup = Theme.CreateLabel("Резервное копирование профилей (совместимо с Android TV JSON)", 9f, true, Theme.TextSecondary);
        lblBackup.Location = new Point(18, y);
        Controls.Add(lblBackup);
        y += 24;

        var btnExport = Theme.CreateButton("Экспорт JSON", Theme.BgElevated, Theme.AccentCyan, 218, 36);
        btnExport.Location = new Point(18, y);
        btnExport.Click += (_, _) => ExportRequested?.Invoke();
        Controls.Add(btnExport);

        var btnImport = Theme.CreateButton("Импорт JSON", Theme.BgElevated, Theme.AccentEmerald, 218, 36);
        btnImport.Location = new Point(252, y);
        btnImport.Click += (_, _) => ImportRequested?.Invoke();
        Controls.Add(btnImport);
        y += 54;

        var btnSave = Theme.CreateButton("Сохранить настройки", Theme.AccentEmerald, Color.White, 452, 38, bold: true);
        btnSave.FlatAppearance.BorderSize = 0;
        btnSave.Location = new Point(18, y);
        btnSave.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(btnSave);

        AcceptButton = btnSave;
    }

    private static CheckBox CreateCheck(string text, bool isChecked, int y)
    {
        return new CheckBox
        {
            Text = text,
            Checked = isChecked,
            ForeColor = Theme.TextPrimary,
            Font = new Font("Segoe UI", 9.5f),
            AutoSize = true,
            Location = new Point(18, y)
        };
    }
}
