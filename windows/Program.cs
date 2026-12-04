using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NAudio.CoreAudioApi;

namespace OscumaAudioShare;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow());
    }
}

internal sealed class MainWindow : Form
{
    private sealed record Endpoint(string Name, string Id)
    {
        public override string ToString() => Name;
    }
    private readonly ComboBox capture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 540 };
    private readonly ComboBox playback = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 540 };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = Protocol.DefaultPort, Width = 120 };
    private readonly CheckBox mic = new() { Text = "Recibir micrófono del teléfono", AutoSize = true };
    private readonly CheckBox send = new() { Text = "Compartir audio del PC", AutoSize = true };
    private readonly Button start = new() { Text = "Iniciar servidor", AutoSize = true };
    private readonly TextBox pairing = new() { ReadOnly = true, Width = 540 };
    private readonly Label state = new() { Text = "Desconectado", AutoSize = true, MaximumSize = new Size(540, 0) };
    private ServerSession? session;
    private bool stopping, updating;

    public MainWindow()
    {
        Text = "OscumaAudio Share · v0.1.0-alpha.1";
        ClientSize = new Size(600, 440);
        MinimumSize = new Size(580, 400);
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(18) };
        void Label(string text) => panel.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(540, 0), Margin = new Padding(3, 8, 3, 3) });
        Label("Dispositivo cuyo audio se comparte");
        panel.Controls.Add(capture);
        Label("Salida del micrófono remoto (cable virtual o auriculares)");
        panel.Controls.Add(playback);
        Label("Puerto TCP");
        panel.Controls.Add(port);
        panel.Controls.Add(mic);
        panel.Controls.Add(send);
        Label("IP local: " + LocalIps());
        panel.Controls.Add(start);
        Label("Código de emparejamiento (copiar al teléfono):");
        panel.Controls.Add(pairing);
        panel.Controls.Add(state);
        Label("Para activar ambas direcciones selecciona salidas distintas. Usa auriculares para evitar eco.");
        Controls.Add(panel);
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var endpoint = new Endpoint(device.FriendlyName, device.ID);
                    capture.Items.Add(endpoint);
                    playback.Items.Add(endpoint);
                }
            }
            if (capture.Items.Count > 0)
            {
                capture.SelectedIndex = 0;
                playback.SelectedIndex = 0;
                using var def = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                for (int i = 0; i < capture.Items.Count; i++)
                    if (((Endpoint)capture.Items[i]).Id == def.ID) { capture.SelectedIndex = i; playback.SelectedIndex = i; break; }
            }
        }
        catch (Exception e) { state.Text = "Error al enumerar audio: " + e.Message; }
        mic.CheckedChanged += (_, _) => ApplyFlags(mic);
        send.CheckedChanged += (_, _) => ApplyFlags(send);
        capture.SelectedIndexChanged += (_, _) => ApplyFlags(send);
        playback.SelectedIndexChanged += (_, _) => ApplyFlags(mic);
        start.Click += async (_, _) => await ToggleSession();
        FormClosing += (_, _) => session?.Stop();
    }

    private static string LocalIps()
    {
        try
        {
            return string.Join(", ", NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Distinct());
        }
        catch { return "(consultar ipconfig)"; }
    }

    private int Flags => (mic.Checked ? 1 : 0) | (send.Checked ? 2 : 0);
    private void ApplyFlags(CheckBox changed)
    {
        if (updating) return;
        if (Flags == 3 && capture.SelectedItem is Endpoint a && playback.SelectedItem is Endpoint b && a.Id == b.Id)
        {
            updating = true;
            changed.Checked = false;
            updating = false;
            state.Text = "Elige dispositivos distintos para evitar realimentación.";
        }
        session?.SetFlags(Flags);
    }

    private void Report(string message)
    {
        if (!IsDisposed && IsHandleCreated)
        {
            try { BeginInvoke(new Action(() => state.Text = message)); } catch (InvalidOperationException) { }
        }
    }

    private async Task ToggleSession()
    {
        if (session != null)
        {
            stopping = true;
            session.Stop();
            start.Enabled = false;
            return;
        }
        if (capture.SelectedItem is not Endpoint a || playback.SelectedItem is not Endpoint b)
        { state.Text = "Selecciona dispositivos de audio."; return; }
        ServerSession current;
        try { current = new ServerSession((int)port.Value, a.Id, b.Id, Report); }
        catch (Exception e) { state.Text = e.Message; return; }
        stopping = false;
        session = current;
        current.SetFlags(Flags);
        pairing.Text = current.PairCode;
        capture.Enabled = playback.Enabled = port.Enabled = false;
        start.Text = "Detener";
        try { await Task.Run(current.RunAsync); state.Text = "Desconectado"; }
        catch (Exception e) { state.Text = stopping ? "Desconectado" : "Sesión finalizada: " + e.Message; }
        finally
        {
            session = null;
            pairing.Clear();
            updating = true;
            mic.Checked = send.Checked = false;
            updating = false;
            capture.Enabled = playback.Enabled = port.Enabled = start.Enabled = true;
            start.Text = "Iniciar servidor";
        }
    }
}
