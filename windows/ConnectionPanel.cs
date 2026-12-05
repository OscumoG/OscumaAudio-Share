using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OscumaAudioShare;

// Owns only the selected network link. Audio permissions and workers remain in
// MainWindow/ServerSession; preparing a link never starts an audio device.
internal sealed class ConnectionPanel : FlowLayoutPanel
{
    private readonly Func<int> selectedPort;
    private readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 570 };
    private readonly FlowLayoutPanel lan = Stack(), wifi = Stack(), usb = Stack();
    private readonly Label addresses = TextLabel(), directStatus = TextLabel(), usbStatus = TextLabel();
    private readonly Label notice = TextLabel();
    private readonly TextBox adbPath = new() { ReadOnly = true, Width = 570 };
    private readonly ComboBox phones = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 570 };
    private readonly Button findAdb = Button("Seleccionar adb.exe"), listPhones = Button("Buscar teléfonos USB");
    private readonly Button detectAdb = Button("Detectar ADB instalado");
    private readonly Button prepareUsb = Button("Preparar USB"), direct = Button("Crear enlace Wi-Fi Direct");
    private readonly CancellationTokenSource lifetime = new();
    private readonly WiFiDirectHost directHost;
    private UsbAdbClient? adb;
    private bool busy, sessionActive, closed, resourcesDisposed;
    private string activeDirectKey = "";
    private string[] networkAddresses = [];

    public event Action? Changed;
    public event Action? LinkLost;
    public bool IsBusy => busy;
    public string ModeId => mode.SelectedIndex switch { 1 => "wifiDirect", 2 => "usb", _ => "lan" };
    public object WebSnapshot => new
    {
        mode = ModeId, busy, canStart = CanStart,
        addresses = ConnectionAddresses,
        notice = notice.Text, directStatus = directStatus.Text, usbStatus = usbStatus.Text,
        directActive = directHost.State.IsActive || directHost.State.IsStarting,
        adbPath = adbPath.Text, usbMapped = adb?.Mapping != null,
        selectedPhone = phones.SelectedItem is UsbAdbDevice selected ? PhoneKey(selected) : "",
        phones = phones.Items.OfType<UsbAdbDevice>().Select(phone => new
        {
            id = PhoneKey(phone), name = phone.ToString(), available = phone.CanPrepare
        }).ToArray(),
        canSelectMode = mode.Enabled, canSelectAdb = findAdb.Enabled,
        canDetectAdb = detectAdb.Enabled, canListPhones = listPhones.Enabled,
        canPrepareUsb = prepareUsb.Enabled, canToggleDirect = direct.Enabled
    };
    private static string PhoneKey(UsbAdbDevice phone) => phone.TransportId.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + phone.Serial;
    private string[] ConnectionAddresses => mode.SelectedIndex switch
    {
        1 => DirectAddress() is { } address ? [address.ToString()] : [],
        2 => adb?.Mapping?.Port == selectedPort() ? ["127.0.0.1"] : [],
        _ => networkAddresses.ToArray()
    };

    public async Task ExecuteWebAction(string action, string? value = null)
    {
        if (closed || busy || sessionActive)
            throw new InvalidOperationException("Detén la sesión y espera a que termine la preparación del enlace.");
        switch (action)
        {
            case "connection.mode":
                mode.SelectedIndex = value switch
                {
                    "lan" => 0, "wifiDirect" => 1, "usb" => 2,
                    _ => throw new ArgumentException("Tipo de conexión desconocido.")
                };
                break;
            case "connection.refresh": RefreshAddresses(); Changed?.Invoke(); break;
            case "connection.wifiDirect":
                if (mode.SelectedIndex != 1) throw new InvalidOperationException("Selecciona Wi-Fi Direct primero.");
                await Work(async () =>
                {
                    if (directHost.State.IsActive || directHost.State.IsStarting) directHost.Stop();
                    else await directHost.StartAsync(lifetime.Token);
                }, directStatus);
                break;
            case "connection.chooseAdb":
                if (!findAdb.Enabled) throw new InvalidOperationException("Retira el enlace USB antes de cambiar ADB.");
                ChooseAdb(); break;
            case "connection.detectAdb":
                if (!detectAdb.Enabled) throw new InvalidOperationException("Retira el enlace USB antes de cambiar ADB.");
                await Work(DetectAdb, usbStatus); break;
            case "connection.listPhones":
                if (!listPhones.Enabled) throw new InvalidOperationException("Selecciona ADB y retira el enlace USB antes de buscar teléfonos.");
                await Work(ListPhones, usbStatus); break;
            case "connection.phone":
                if (!phones.Enabled) throw new InvalidOperationException("Retira el enlace USB antes de cambiar el teléfono.");
                int index = phones.Items.OfType<UsbAdbDevice>().ToList().FindIndex(x => PhoneKey(x) == value);
                if (index < 0) throw new ArgumentException("El teléfono ya no está disponible.");
                phones.SelectedIndex = index; Changed?.Invoke(); break;
            case "connection.usb":
                if (mode.SelectedIndex != 2 || !prepareUsb.Enabled) throw new InvalidOperationException("Selecciona un teléfono USB autorizado primero.");
                await Work(PrepareUsb, usbStatus); break;
            default: throw new ArgumentException("Acción de conexión desconocida.");
        }
    }
    public bool CanStart => !closed && !busy && (mode.SelectedIndex switch
    {
        0 => true,
        1 => DirectAddress() != null,
        2 => adb?.Mapping?.Port == selectedPort(),
        _ => false
    });

    public ConnectionPanel(Func<int> selectedPort)
    {
        this.selectedPort = selectedPort;
        AutoSize = true; FlowDirection = FlowDirection.TopDown; WrapContents = false;
        Width = 590; MaximumSize = new Size(590, 0); Margin = new Padding(0, 4, 0, 4);
        directHost = new WiFiDirectHost(ConfirmPeer);
        directHost.StateChanged += _ => DirectChanged();
        mode.Items.AddRange(["Red local / USB compartido", "Wi-Fi Direct", "USB mediante ADB"]);
        mode.SelectedIndex = 0;
        Controls.Add(mode); Controls.Add(notice);

        lan.Controls.Add(TextLabel("Conecta ambos equipos a la misma red. Para USB sin depuración, activa Compartir Internet por USB en Android y utiliza la IP de esa interfaz."));
        lan.Controls.Add(addresses);
        var refreshIps = Button("Actualizar direcciones IP");
        refreshIps.Click += (_, _) => RefreshAddresses();
        lan.Controls.Add(refreshIps); Controls.Add(lan);

        wifi.Controls.Add(TextLabel("Crea el enlace aquí y busca este PC desde Wi-Fi Direct en Android. Confirma el teléfono en Windows; después inicia el servidor y usa el código de emparejamiento."));
        wifi.Controls.Add(TextLabel("Necesita un adaptador con Wi-Fi Direct. La Zona con cobertura inalámbrica móvil de Windows puede impedir crear este enlace."));
        wifi.Controls.Add(direct); wifi.Controls.Add(directStatus); Controls.Add(wifi);
        direct.Click += async (_, _) => await Work(async () =>
        {
            if (directHost.State.IsActive || directHost.State.IsStarting) directHost.Stop();
            else await directHost.StartAsync(lifetime.Token);
        }, directStatus);

        usb.Controls.Add(TextLabel("Conecta el cable, activa Depuración USB en Android y autoriza este PC en el teléfono. Selecciona adb.exe de Android Platform-Tools; no se incluye en esta descarga."));
        usb.Controls.Add(adbPath);
        var usbActions = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(570, 0) };
        usbActions.Controls.AddRange([findAdb, detectAdb, listPhones]); usb.Controls.Add(usbActions);
        usb.Controls.Add(phones); usb.Controls.Add(prepareUsb); usb.Controls.Add(usbStatus); Controls.Add(usb);
        usbStatus.Text = "Selecciona adb.exe o busca una instalación de Android Platform-Tools.";
        findAdb.Click += (_, _) => ChooseAdb();
        detectAdb.Click += async (_, _) => await Work(DetectAdb, usbStatus);
        listPhones.Click += async (_, _) => await Work(ListPhones, usbStatus);
        prepareUsb.Click += async (_, _) => await Work(PrepareUsb, usbStatus);
        phones.SelectedIndexChanged += (_, _) => UpdateControls();
        mode.SelectedIndexChanged += async (_, _) => await Work(async () =>
        {
            if (mode.SelectedIndex != 1) directHost.Stop();
            if (mode.SelectedIndex != 2 && adb?.Mapping != null)
                usbStatus.Text = await adb.ReleaseAsync(lifetime.Token);
            RefreshAddresses();
        }, mode.SelectedIndex == 1 ? directStatus : usbStatus);
        RefreshAddresses(); DirectChanged(); UpdateControls();
    }

    private static FlowLayoutPanel Stack() => new()
    { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, MaximumSize = new Size(580, 0), Margin = Padding.Empty };
    private static Label TextLabel(string text = "") => new()
    { Text = text, AutoSize = true, MaximumSize = new Size(565, 0), Margin = new Padding(3, 5, 3, 5) };
    private static Button Button(string text) => new()
    { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(92, 48, 140), ForeColor = Color.White };

    public void SetSessionActive(bool active)
    {
        if (sessionActive == active) return;
        sessionActive = active;
        activeDirectKey = active && mode.SelectedIndex == 1 ? DirectKey() : "";
        UpdateControls();
    }
    public void PortChanged()
    {
        if (adb?.Mapping is { } mapping && mapping.Port != selectedPort())
            usbStatus.Text = "Cambiaste el puerto. Retira el enlace USB anterior y vuelve a prepararlo con el nuevo puerto.";
        UpdateControls(); Changed?.Invoke();
    }
    public async Task<IPAddress> ReadyAddressAsync()
    {
        if (!CanStart) throw new InvalidOperationException("Prepara el enlace seleccionado antes de iniciar el servidor.");
        if (mode.SelectedIndex == 0) return IPAddress.Any;
        if (mode.SelectedIndex == 1) return DirectAddress() ?? throw new IOException("El enlace Wi-Fi Direct se perdió.");
        busy = true; UpdateControls(); Changed?.Invoke();
        try
        {
            await adb!.ValidateReadyAsync(selectedPort(), lifetime.Token);
            return IPAddress.Loopback;
        }
        finally { busy = false; if (!closed) { UpdateControls(); Changed?.Invoke(); } }
    }

    private async Task<bool> ConfirmPeer(string name)
    {
        await Task.CompletedTask;
        if (closed || IsDisposed || mode.SelectedIndex != 1 || sessionActive) return false;
        return MessageBox.Show(FindForm(), "¿Permitir que «" + name + "» se conecte por Wi-Fi Direct?\n\nEl audio seguirá apagado hasta que lo actives y uses el código de emparejamiento.",
            "Conectar teléfono", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
    private void DirectChanged()
    {
        if (closed || IsDisposed) return;
        var state = directHost.State;
        directStatus.Text = "Nombre de este PC: " + state.DeviceName + "\n" + state.Message;
        var address = DirectAddress();
        if (address != null) directStatus.Text += "\nIP del PC en el enlace: " + address;
        if (sessionActive && mode.SelectedIndex == 1 && activeDirectKey != DirectKey()) LinkLost?.Invoke();
        UpdateControls(); Changed?.Invoke();
    }
    private IPAddress? DirectAddress()
    {
        if (!directHost.State.IsActive || directHost.State.Peers.Count != 1) return null;
        return IPAddress.TryParse(directHost.State.Peers[0].LocalAddress, out var address)
            && address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) ? address : null;
    }
    private string DirectKey() => DirectAddress() is { } address
        ? address + "|" + directHost.State.Peers[0].RemoteAddress + "|" + directHost.State.Peers[0].Name : "";
    private void ChooseAdb()
    {
        if (busy || sessionActive || adb?.Mapping != null) return;
        using var chooser = new OpenFileDialog { Title = "Selecciona adb.exe de Android Platform-Tools", Filter = "Android Debug Bridge (adb.exe)|adb.exe", CheckFileExists = true };
        if (chooser.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { SetAdb(chooser.FileName); }
        catch (Exception e) { usbStatus.Text = e.Message; }
        UpdateControls(); Changed?.Invoke();
    }
    private void SetAdb(string path)
    {
        adb = new UsbAdbClient(path); adbPath.Text = adb.ExecutablePath; phones.Items.Clear();
        usbStatus.Text = "Pulsa Buscar teléfonos USB y selecciona el teléfono autorizado.";
    }
    private async Task DetectAdb()
    {
        string? installed;
        try
        {
            installed = await Task.Run(UsbAdbDiscovery.FindInstalledExecutable, lifetime.Token)
                .WaitAsync(TimeSpan.FromSeconds(4), lifetime.Token);
        }
        catch (TimeoutException)
        { throw new IOException("La búsqueda de ADB tardó demasiado. Usa Seleccionar adb.exe para indicar su ubicación."); }
        if (closed) return;
        if (installed == null) throw new FileNotFoundException("No se encontró adb.exe en Android SDK o PATH. Selecciónalo desde Android Platform-Tools.");
        SetAdb(installed);
    }
    private async Task ListPhones()
    {
        if (adb == null) throw new InvalidOperationException("Selecciona adb.exe primero.");
        var found = await adb.ListDevicesAsync(lifetime.Token);
        if (closed) return;
        phones.Items.Clear();
        foreach (var phone in found) phones.Items.Add(phone);
        if (phones.Items.Count > 0) phones.SelectedIndex = 0;
        usbStatus.Text = found.Count == 0 ? "No se detectaron teléfonos USB. Revisa el cable, la depuración y la autorización en Android."
            : "Selecciona el teléfono. Si aparece sin autorización, acepta este PC en Android y vuelve a buscar.";
    }
    private async Task PrepareUsb()
    {
        if (adb == null) throw new InvalidOperationException("Selecciona adb.exe primero.");
        if (adb.Mapping != null) { usbStatus.Text = await adb.ReleaseAsync(lifetime.Token); return; }
        if (phones.SelectedItem is not UsbAdbDevice phone || !phone.CanPrepare)
            throw new InvalidOperationException("Selecciona un teléfono USB autorizado y disponible.");
        var mapping = await adb.PrepareAsync(phone, selectedPort(), lifetime.Token);
        if (closed) return;
        usbStatus.Text = $"USB preparado para {mapping.Device.Serial}. En Android elige USB (ADB), puerto {mapping.Port}. Inicia el servidor y copia el código."
            + (mapping.CreatedHere ? "" : "\nSe reutiliza un enlace existente; la app lo conservará al cerrar.");
    }
    private async Task Work(Func<Task> action, Label errors)
    {
        if (closed || busy || sessionActive) return;
        notice.Text = "";
        busy = true; UpdateControls(); Changed?.Invoke();
        try { await action(); }
        catch (OperationCanceledException) { if (!closed) notice.Text = errors.Text = "Operación cancelada."; }
        catch (Exception e) { if (!closed) notice.Text = errors.Text = e.Message; }
        finally { busy = false; if (!closed) { UpdateControls(); Changed?.Invoke(); } }
    }
    private void UpdateControls()
    {
        bool idle = !closed && !busy && !sessionActive;
        mode.Enabled = idle;
        lan.Visible = mode.SelectedIndex == 0; wifi.Visible = mode.SelectedIndex == 1; usb.Visible = mode.SelectedIndex == 2;
        direct.Enabled = idle;
        direct.Text = directHost.State.IsActive || directHost.State.IsStarting ? "Cerrar enlace Wi-Fi Direct" : "Crear enlace Wi-Fi Direct";
        bool mapped = adb?.Mapping != null;
        findAdb.Enabled = idle && !mapped;
        detectAdb.Enabled = idle && !mapped;
        listPhones.Enabled = idle && adb != null && !mapped;
        phones.Enabled = idle && !mapped;
        prepareUsb.Enabled = idle && adb != null && (mapped || phones.SelectedItem is UsbAdbDevice { CanPrepare: true });
        prepareUsb.Text = mapped ? "Retirar enlace USB" : "Preparar USB";
    }
    private void RefreshAddresses()
    {
        try
        {
            var found = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
                    .Select(a => (Name: n.Name, Address: a.Address.ToString()))).Distinct().ToArray();
            networkAddresses = found.Select(x => x.Address).Distinct().ToArray();
            string[] lines = found.Select(x => x.Name + ": " + x.Address).ToArray();
            addresses.Text = lines.Length == 0 ? "No se encontró una dirección IPv4 de red activa." : string.Join("\n", lines);
        }
        catch (Exception e) { networkAddresses = []; addresses.Text = "No se pudieron leer las direcciones IP: " + e.Message; }
    }
    public async Task CloseAsync()
    {
        if (closed) return;
        closed = true; lifetime.Cancel(); directHost.Stop();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        if (adb != null)
            try { await adb.ReleaseAsync(timeout.Token); } catch { /* Audio is stopped; leave an uncertain mapping alone. */ }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true; closed = true;
            lifetime.Cancel(); directHost.Dispose(); lifetime.Dispose();
        }
        base.Dispose(disposing);
    }
}
