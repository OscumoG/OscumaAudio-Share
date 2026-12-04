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
    { public override string ToString() => Name; }

    private readonly ComboBox capture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox playback = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly CheckBox excludeSelf = new() { Text = "Capturar todas las aplicaciones, excluyendo el retorno del micrófono", AutoSize = true };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = Protocol.DefaultPort, Width = 120 };
    private readonly CheckBox mic = new() { Text = "Recibir micrófono del teléfono", AutoSize = true };
    private readonly CheckBox send = new() { Text = "Compartir audio del PC", AutoSize = true };
    private readonly Button both = new() { Text = "Activar ambos", AutoSize = true };
    private readonly Button pause = new() { Text = "Pausar todo", AutoSize = true };
    private readonly Button start = new() { Text = "Iniciar servidor", AutoSize = true };
    private readonly TextBox pairing = new() { ReadOnly = true, Width = 590 };
    private readonly Button copy = new() { Text = "Copiar código", AutoSize = true, Enabled = false };
    private readonly Label route = new() { AutoSize = true, MaximumSize = new Size(590, 0) };
    private readonly Label state = new() { Text = "Desconectado · activa una o ambas direcciones al conectar", AutoSize = true, MaximumSize = new Size(590, 0) };
    private ServerSession? session;
    private bool stopping, updating, closing;
    private long sessionGeneration;

    public MainWindow()
    {
        Text = "OscumaAudio Share · v0.1.0-alpha.2";
        ClientSize = new Size(650, 670); MinimumSize = new Size(620, 540);
        BackColor = Color.FromArgb(25, 18, 37); ForeColor = Color.FromArgb(239, 233, 249);
        Font = new Font("Segoe UI", 10);
        var panel = new FlowLayoutPanel
        { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20) };
        void Label(string text) => panel.Controls.Add(new Label
        { Text = text, AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 9, 3, 4) });
        Label("OSCUMA AUDIO SHARE   ·   Windows + Android");
        Label("MICRÓFONO + AUDIO AL MISMO TIEMPO");
        panel.Controls.Add(mic); panel.Controls.Add(send);
        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modes.Controls.AddRange([both, pause]); panel.Controls.Add(modes);
        Label("Captura del audio del PC");
        excludeSelf.Enabled = ProcessLoopbackCapture.IsSupported;
        excludeSelf.Checked = ProcessLoopbackCapture.IsSupported;
        panel.Controls.Add(excludeSelf); panel.Controls.Add(capture);
        Label("Destino del micrófono del teléfono"); panel.Controls.Add(playback);
        panel.Controls.Add(route);
        Label("Puerto TCP"); panel.Controls.Add(port);
        Label("IP del PC: " + LocalIps()); panel.Controls.Add(start);
        Label("Código de emparejamiento para Android"); panel.Controls.Add(pairing); panel.Controls.Add(copy);
        panel.Controls.Add(state);
        Label("Para hablar en Discord u otra app, elige la entrada de un cable virtual como destino y su salida como micrófono en esa app. Para monitorizar tu voz, elige auriculares.");
        Label("Usa auriculares en el teléfono para reducir el eco acústico.");
        Controls.Add(panel);
        foreach (var button in new[] { both, pause, start, copy })
        { button.FlatStyle = FlatStyle.Flat; button.BackColor = Color.FromArgb(92, 48, 140); button.ForeColor = Color.White; }
        LoadDevices();
        mic.CheckedChanged += (_, _) => ApplyFlags(mic);
        send.CheckedChanged += (_, _) => ApplyFlags(send);
        capture.SelectedIndexChanged += (_, _) => UpdateRouting();
        playback.SelectedIndexChanged += (_, _) => UpdateRouting();
        excludeSelf.CheckedChanged += (_, _) => UpdateRouting();
        both.Click += (_, _) => SetBoth(3);
        pause.Click += (_, _) => SetBoth(0);
        start.Click += async (_, _) => await ToggleSession();
        copy.Click += (_, _) => { try { if (pairing.Text.Length > 0) Clipboard.SetText(pairing.Text); } catch (Exception e) { state.Text = e.Message; } };
        FormClosing += (_, _) => { closing = true; session?.Stop(); };
        UpdateRouting();
    }
    private void LoadDevices()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var endpoint = new Endpoint(device.FriendlyName, device.ID);
                    capture.Items.Add(endpoint); playback.Items.Add(endpoint);
                }
            }
            if (capture.Items.Count > 0)
            {
                capture.SelectedIndex = playback.SelectedIndex = 0;
                using var def = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                for (int i = 0; i < capture.Items.Count; i++)
                    if (capture.Items[i] is Endpoint endpoint && endpoint.Id == def.ID)
                    { capture.SelectedIndex = playback.SelectedIndex = i; break; }
            }
        }
        catch (Exception e) { state.Text = "No se pudieron enumerar los dispositivos: " + e.Message; }
    }
    private bool CanDuplex => excludeSelf.Checked ||
        (capture.SelectedItem is Endpoint a && playback.SelectedItem is Endpoint b && a.Id != b.Id);
    private int Flags => (mic.Checked ? 1 : 0) | (send.Checked ? 2 : 0);
    private void UpdateRouting()
    {
        capture.Enabled = session == null && !excludeSelf.Checked;
        both.Enabled = CanDuplex;
        route.Text = excludeSelf.Checked
            ? "Modo simultáneo: captura todas las salidas del PC y excluye el sonido que reproduce esta aplicación."
            : CanDuplex ? "Modo simultáneo disponible: captura y micrófono usan destinos distintos."
            : "Para activar ambos: selecciona un destino distinto para el micrófono (por ejemplo un cable virtual). En Windows 11 también puedes activar la exclusión del retorno.";
        start.Enabled = session != null || Flags != 3 || CanDuplex;
    }
    private void ApplyFlags(CheckBox changed)
    {
        if (updating) return;
        if (Flags == 3 && !CanDuplex)
        {
            updating = true; changed.Checked = false; updating = false;
            state.Text = "No se activó esa dirección: elige otro destino para evitar que el micrófono se reenvíe al teléfono.";
        }
        session?.SetFlags(Flags);
        UpdateRouting();
    }
    private void SetBoth(int flags)
    {
        if (flags == 3 && !CanDuplex) return;
        updating = true; mic.Checked = (flags & 1) != 0; send.Checked = (flags & 2) != 0; updating = false;
        session?.SetFlags(flags);
        UpdateRouting();
    }
    private void Report(long generation, string message)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if (!closing && generation == sessionGeneration) state.Text = message; })); }
        catch (InvalidOperationException) { }
    }
    private async Task ToggleSession()
    {
        if (session != null)
        { stopping = true; start.Enabled = false; session.Stop(); return; }
        if (capture.SelectedItem is not Endpoint a || playback.SelectedItem is not Endpoint b)
        { state.Text = "Selecciona dispositivos de audio."; return; }
        if (Flags == 3 && !CanDuplex) { UpdateRouting(); return; }
        ServerSession current;
        long generation = ++sessionGeneration;
        try
        {
            var backend = new WindowsAudioBackend(a.Id, b.Id, excludeSelf.Checked);
            current = new ServerSession((int)port.Value, backend, message => Report(generation, message));
        }
        catch (Exception e) { state.Text = e.Message; return; }
        stopping = false; session = current; current.SetFlags(Flags);
        pairing.Text = current.PairCode; copy.Enabled = true;
        capture.Enabled = playback.Enabled = port.Enabled = excludeSelf.Enabled = false;
        start.Text = "Detener y desconectar";
        string finalMessage;
        try { await Task.Run(current.RunAsync); finalMessage = "Desconectado"; }
        catch (Exception e) { finalMessage = stopping ? "Desconectado" : "Sesión finalizada: " + e.Message; }
        session = null; sessionGeneration++;
        if (closing || IsDisposed) return;
        pairing.Clear(); copy.Enabled = false;
        SetBoth(0);
        playback.Enabled = port.Enabled = start.Enabled = true;
        excludeSelf.Enabled = ProcessLoopbackCapture.IsSupported;
        start.Text = "Iniciar servidor"; state.Text = finalMessage;
        UpdateRouting();
    }
    private static string LocalIps()
    {
        try
        {
            return string.Join(", ", NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)).Distinct());
        }
        catch { return "(consultar ipconfig)"; }
    }
}
