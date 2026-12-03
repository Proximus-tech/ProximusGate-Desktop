using System.Drawing;
using System.Windows.Forms;
using ProximusGate.Models;

namespace ProximusGate.UI;

public class SplitTunnelForm : Form
{
    private readonly RadioButton _rbAll;
    private readonly RadioButton _rbExclude;
    private readonly RadioButton _rbInclude;
    private readonly TextBox _tbDomains;

    public SplitTunnelMode SelectedMode { get; private set; }
    public List<string> Domains { get; private set; } = new();

    public SplitTunnelForm(AppSettings settings)
    {
        Text = "Раздельное туннелирование (Исключения сайтов)";
        Icon = Theme.LoadAppIcon();
        BackColor = Theme.BgPrimary;
        ForeColor = Theme.TextPrimary;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(540, 440);

        int y = 16;

        var lblTitle = Theme.CreateLabel("Режим маршрутизации сайтов", 11f, true, Theme.TextPrimary);
        lblTitle.Location = new Point(18, y);
        Controls.Add(lblTitle);
        y += 28;

        _rbAll = new RadioButton
        {
            Text = "Весь трафик через прокси (кроме локальной сети при LAN Bypass)",
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Checked = settings.SplitTunnelMode == SplitTunnelMode.ALL,
            Location = new Point(18, y)
        };
        Controls.Add(_rbAll);
        y += 26;

        _rbExclude = new RadioButton
        {
            Text = "Исключить указанные сайты (они идут напрямую без прокси)",
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Checked = settings.SplitTunnelMode == SplitTunnelMode.EXCLUDE,
            Location = new Point(18, y)
        };
        Controls.Add(_rbExclude);
        y += 26;

        _rbInclude = new RadioButton
        {
            Text = "Только указанные сайты через прокси (остальные идут напрямую)",
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Checked = settings.SplitTunnelMode == SplitTunnelMode.INCLUDE,
            Location = new Point(18, y)
        };
        Controls.Add(_rbInclude);
        y += 34;

        var lblHint = Theme.CreateLabel(
            "Список доменов (по одному в строке, поддерживается *):\nНапример: *.ru, sberbank.ru, gosuslugi.ru или youtube.com, googlevideo.com",
            9f, false, Theme.TextSecondary
        );
        lblHint.Location = new Point(18, y);
        Controls.Add(lblHint);
        y += 38;

        _tbDomains = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.BgInput,
            ForeColor = Theme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 10f),
            Text = string.Join(Environment.NewLine, settings.SplitTunnelDomains ?? new List<string>())
        };
        _tbDomains.SetBounds(18, y, 504, 185);
        Controls.Add(_tbDomains);
        y += 196;

        var btnPresetYoutube = Theme.CreateButton("Шаблон: YouTube", Theme.BgElevated, Theme.AccentCyan, 145, 34);
        btnPresetYoutube.Location = new Point(18, y);
        btnPresetYoutube.Click += (_, _) =>
        {
            _rbInclude.Checked = true;
            _tbDomains.Text = string.Join(Environment.NewLine, new[]
            {
                "youtube.com",
                "youtu.be",
                "googlevideo.com",
                "ytimg.com",
                "ggpht.com",
                "2ip.ru",
                "2ip.io"
            });
        };
        Controls.Add(btnPresetYoutube);

        var btnCancel = Theme.CreateButton("Отмена", Theme.BgElevated, Theme.TextPrimary, 100, 34);
        btnCancel.Location = new Point(304, y);
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };
        Controls.Add(btnCancel);

        var btnSave = Theme.CreateButton("Сохранить", Theme.AccentEmerald, Color.White, 110, 34, bold: true);
        btnSave.FlatAppearance.BorderSize = 0;
        btnSave.Location = new Point(412, y);
        btnSave.Click += (_, _) =>
        {
            SelectedMode = _rbExclude.Checked
                ? SplitTunnelMode.EXCLUDE
                : (_rbInclude.Checked ? SplitTunnelMode.INCLUDE : SplitTunnelMode.ALL);
            Domains = _tbDomains.Text
                .Split(new[] { '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(btnSave);

        AcceptButton = btnSave;
        CancelButton = btnCancel;
    }
}
