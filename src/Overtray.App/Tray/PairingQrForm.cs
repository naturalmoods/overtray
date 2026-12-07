using QRCoder;
using Overtray.Core.Pairing;

namespace Overtray.App.Tray;

internal sealed class PairingQrForm : Form
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private const int MinimumQrPixels = 300;

    private readonly PairingCodes _codes;
    private readonly System.Windows.Forms.Timer _expiry = new() { Interval = (int)Lifetime.TotalMilliseconds };
    private readonly Bitmap _qr;

    private PairingQrForm(string dnsName, PairingCodes codes)
    {
        _codes = codes;

        // The code lives in the fragment: it never reaches the server as part of the URL.
        string url = $"https://{dnsName}/pair#{codes.Create()}";
        _qr = RenderQr(url);

        Text = "Pair phone";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var picture = new PictureBox
        {
            Image = _qr,
            Size = _qr.Size,
            SizeMode = PictureBoxSizeMode.Normal,
            Margin = new Padding(0),
        };

        var instructions = new Label
        {
            Text = "Scan with the phone camera. Valid for 2 minutes, single use.",
            AutoSize = true,
            MaximumSize = new Size(_qr.Width, 0),
            Margin = new Padding(0, 12, 0, 4),
        };

        var host = new Label
        {
            Text = dnsName,
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0),
        };

        var layout = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };
        layout.Controls.AddRange([picture, instructions, host]);
        Controls.Add(layout);

        _expiry.Tick += (_, _) => Close();
        _expiry.Start();
    }

    // Returns null (after explaining what is missing) when Tailscale has no DNS name to pair against.
    public static PairingQrForm? TryCreate(PairingCodes codes)
    {
        string? dnsName = TailscaleInfo.GetDnsName(out string problem);
        if (dnsName is null)
        {
            MessageBox.Show(problem, "Pair phone", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }

        return new PairingQrForm(dnsName, codes);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _codes.Consumed += OnConsumed;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _codes.Consumed -= OnConsumed;
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _expiry.Dispose();
            _qr.Dispose();
        }

        base.Dispose(disposing);
    }

    // The code was used: this QR has done its job. Raised on the request thread.
    private void OnConsumed()
    {
        try
        {
            BeginInvoke((Action)Close);
        }
        catch (InvalidOperationException)
        {
            // The form is already closing.
        }
    }

    private static Bitmap RenderQr(string url)
    {
        using var generator = new QRCodeGenerator();
        using QRCodeData data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        int modules = data.ModuleMatrix.Count;
        int scale = (int)Math.Ceiling((double)MinimumQrPixels / modules);

        using var qr = new QRCode(data);
        return qr.GetGraphic(scale);
    }
}
