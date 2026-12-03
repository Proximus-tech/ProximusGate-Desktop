using System.Drawing;
using System.Windows.Forms;
using ProximusGate.Models;

namespace ProximusGate.UI;

public class ProxyEditorForm : Form
{
    private readonly TextBox _tbQuickUri;
    private readonly RadioButton _rbSocks5;
    private readonly RadioButton _rbHttp;
    private readonly TextBox _tbName;
    private readonly TextBox _tbHost;
    private readonly TextBox _tbPort;
    private readonly TextBox _tbUser;
    private readonly TextBox _tbPass;
    private readonly ProxyProfile? _existing;

    public ProxyProfile? ResultProfile { get; private set; }

    public ProxyEditorForm(ProxyProfile? existing)
    {
        _existing = existing;

        Text = existing == null ? "Добавить прокси" : "Редактировать прокси";
        Icon = Theme.LoadAppIcon();
        BackColor = Theme.BgPrimary;
        ForeColor = Theme.TextPrimary;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(490, 445);

        int y = 16;

        // Quick URI parser
        var lblQuick = Theme.CreateLabel("Быстрая вставка строкой (необязательно)", 9f, true, Theme.AccentCyan);
        lblQuick.Location = new Point(18, y);
        Controls.Add(lblQuick);
        y += 22;

        _tbQuickUri = Theme.CreateTextBox("socks5://user:pass@ip:port или ip:port:user:pass");
        _tbQuickUri.SetBounds(18, y, 342, 28);
        Controls.Add(_tbQuickUri);

        var btnParse = Theme.CreateButton("Разобрать", Theme.BgElevated, Theme.AccentCyan, 104, 28);
        btnParse.Location = new Point(368, y);
        btnParse.Click += (_, _) => ParseQuickUri();
        Controls.Add(btnParse);
        y += 42;

        // Protocol
        var lblProto = Theme.CreateLabel("Протокол подключения");
        lblProto.Location = new Point(18, y);
        Controls.Add(lblProto);
        y += 22;

        _rbSocks5 = new RadioButton
        {
            Text = "SOCKS5",
            ForeColor = Theme.TextPrimary,
            Font = new Font("Segoe UI", 10f),
            AutoSize = true,
            Checked = existing == null || existing.Protocol == ProxyProtocol.SOCKS5,
            Location = new Point(18, y)
        };
        _rbHttp = new RadioButton
        {
            Text = "HTTP / HTTPS",
            ForeColor = Theme.TextPrimary,
            Font = new Font("Segoe UI", 10f),
            AutoSize = true,
            Checked = existing?.Protocol == ProxyProtocol.HTTP,
            Location = new Point(150, y)
        };
        Controls.Add(_rbSocks5);
        Controls.Add(_rbHttp);
        y += 32;

        // Profile Name
        var lblName = Theme.CreateLabel("Название профиля (необязательно)");
        lblName.Location = new Point(18, y);
        Controls.Add(lblName);
        y += 20;

        _tbName = Theme.CreateTextBox("Например: Нидерланды ПК");
        _tbName.SetBounds(18, y, 454, 28);
        _tbName.Text = existing?.Name ?? string.Empty;
        Controls.Add(_tbName);
        y += 40;

        // Host & Port
        var lblHost = Theme.CreateLabel("Хост (IP-адрес или домен) *");
        lblHost.Location = new Point(18, y);
        Controls.Add(lblHost);

        var lblPort = Theme.CreateLabel("Порт *");
        lblPort.Location = new Point(352, y);
        Controls.Add(lblPort);
        y += 20;

        _tbHost = Theme.CreateTextBox("185.10.20.30");
        _tbHost.SetBounds(18, y, 322, 28);
        _tbHost.Text = existing?.Host ?? string.Empty;
        Controls.Add(_tbHost);

        _tbPort = Theme.CreateTextBox("1080");
        _tbPort.SetBounds(352, y, 120, 28);
        _tbPort.Text = existing != null ? existing.Port.ToString() : string.Empty;
        Controls.Add(_tbPort);
        y += 42;

        // Username & Password
        var lblUser = Theme.CreateLabel("Логин (необязательно)");
        lblUser.Location = new Point(18, y);
        Controls.Add(lblUser);

        var lblPass = Theme.CreateLabel("Пароль (необязательно)");
        lblPass.Location = new Point(252, y);
        Controls.Add(lblPass);
        y += 20;

        _tbUser = Theme.CreateTextBox("Логин");
        _tbUser.SetBounds(18, y, 222, 28);
        _tbUser.Text = existing?.Username ?? string.Empty;
        Controls.Add(_tbUser);

        _tbPass = Theme.CreateTextBox("Пароль");
        _tbPass.UseSystemPasswordChar = true;
        _tbPass.SetBounds(252, y, 220, 28);
        _tbPass.Text = existing?.Password ?? string.Empty;
        Controls.Add(_tbPass);
        y += 38;

        var cbShowPass = new CheckBox
        {
            Text = "Показать пароль",
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(252, y)
        };
        cbShowPass.CheckedChanged += (_, _) => _tbPass.UseSystemPasswordChar = !cbShowPass.Checked;
        Controls.Add(cbShowPass);
        y += 42;

        // Save / Cancel buttons
        var btnCancel = Theme.CreateButton("Отмена", Theme.BgElevated, Theme.TextPrimary, 110, 38);
        btnCancel.Location = new Point(236, y);
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Controls.Add(btnCancel);

        var btnSave = Theme.CreateButton("Сохранить", Theme.AccentEmerald, Color.White, 118, 38, bold: true);
        btnSave.FlatAppearance.BorderSize = 0;
        btnSave.Location = new Point(354, y);
        btnSave.Click += (_, _) => OnSave();
        Controls.Add(btnSave);

        AcceptButton = btnSave;
        CancelButton = btnCancel;
    }

    private void ParseQuickUri()
    {
        var defProto = _rbHttp.Checked ? ProxyProtocol.HTTP : ProxyProtocol.SOCKS5;
        var parsed = ProxyProfile.ParseQuickString(_tbQuickUri.Text, defProto);
        if (parsed == null)
        {
            MessageBox.Show(this, "Не удалось распознать строку прокси.", "ProximusGate", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _rbHttp.Checked = parsed.Protocol == ProxyProtocol.HTTP;
        _rbSocks5.Checked = parsed.Protocol == ProxyProtocol.SOCKS5;
        if (!string.IsNullOrWhiteSpace(parsed.Name)) _tbName.Text = parsed.Name;
        _tbHost.Text = parsed.Host;
        _tbPort.Text = parsed.Port.ToString();
        _tbUser.Text = parsed.Username;
        _tbPass.Text = parsed.Password;
    }

    private void OnSave()
    {
        var host = _tbHost.Text.Trim();
        if (string.IsNullOrEmpty(host))
        {
            MessageBox.Show(this, "Введите IP-адрес или домен прокси-сервера.", "Проверка полей", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!int.TryParse(_tbPort.Text.Trim(), out int port) || port is < 1 or > 65535)
        {
            MessageBox.Show(this, "Введите корректный порт (от 1 до 65535).", "Проверка полей", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var profile = _existing?.Clone() ?? new ProxyProfile();
        profile.Name = _tbName.Text.Trim();
        profile.Protocol = _rbHttp.Checked ? ProxyProtocol.HTTP : ProxyProtocol.SOCKS5;
        profile.Host = host;
        profile.Port = port;
        profile.Username = _tbUser.Text.Trim();
        profile.Password = _tbPass.Text;
        profile.LastError = string.Empty;

        ResultProfile = profile;
        DialogResult = DialogResult.OK;
        Close();
    }
}
