using System.Diagnostics;
using System.Net;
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
    private sealed record Endpoint(string Name, string Id) { public override string ToString() => Name; }
    private readonly ComboBox capture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox monitorDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox microphoneMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox existingDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly Label existingDeviceHint = new() { AutoSize = true, MaximumSize = new Size(590, 0), Text = "Elige el extremo de reproducción de tu cable o mezclador. En Discord o el juego usa su extremo de grabación. Ejemplo: CABLE Input aquí → CABLE Output en la otra app." };
    private readonly CheckBox excludeSelf = new() { Text = "Todas las aplicaciones, excluyendo el audio de OscumaAudio", AutoSize = true };
    private readonly CheckBox monitor = new() { Text = "Escucharme en el PC (opcional)", AutoSize = true };
    private readonly CheckBox mic = new() { Text = "Usar el teléfono como micrófono de Windows", AutoSize = true };
    private readonly CheckBox send = new() { Text = "Escuchar el audio del PC en el teléfono", AutoSize = true };
    private readonly NumericUpDown port = new() { Minimum = 1024, Maximum = 65535, Value = Protocol.DefaultPort, Width = 120 };
    private readonly Button both = new() { Text = "Activar ambos", AutoSize = true };
    private readonly Button pause = new() { Text = "Pausar todo", AutoSize = true };
    private readonly Button refresh = new() { Text = "Actualizar dispositivos", AutoSize = true };
    private readonly Button resetLevels = new() { Text = "Restablecer niveles", AutoSize = true };
    private readonly Button install = new() { Text = "Instalar micrófono", AutoSize = true };
    private readonly Button start = new() { Text = "Iniciar servidor", AutoSize = true };
    private readonly Button copy = new() { Text = "Copiar código", AutoSize = true, Enabled = false };
    private readonly TextBox pairing = new() { ReadOnly = true, Width = 590 };
    private readonly Label microphoneStatus = new() { AutoSize = true, MaximumSize = new Size(590, 0) };
    private readonly Label route = new() { AutoSize = true, MaximumSize = new Size(590, 0) };
    private readonly Label state = new() { Text = "Desconectado", AutoSize = true, MaximumSize = new Size(590, 0) };
    private readonly TrackBar desktopLevel = new() { Minimum = 0, Maximum = 100, Value = 100, TickFrequency = 25, Width = 570, Height = 38, AutoSize = false };
    private readonly TrackBar monitorLevel = new() { Minimum = 0, Maximum = 100, Value = 100, TickFrequency = 25, Width = 570, Height = 38, AutoSize = false };
    private readonly Label desktopLevelLabel = new() { AutoSize = true };
    private readonly Label monitorLevelLabel = new() { AutoSize = true };
    private readonly AudioLevels levels = new();
    private readonly PreferencesFile preferencesFile = new(PreferencesFile.DefaultPath);
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 400 };
    private readonly ConnectionPanel connection;
    private AppPreferences preferences = new();
    private MicrophoneProbeResult microphone = new(false, false, "Comprobando entrada de micrófono…", null);
    private ServerSession? session;
    private AudioRoutingOptions? sessionRouting;
    private bool updating, probing, installing, closing, stopping, starting, preferencesDirty, initializing = true;
    private string? disconnectReason;
    private string? wantedExistingDeviceId;
    private long sessionGeneration;

    public MainWindow()
    {
        preferences = preferencesFile.Load(out string? preferenceProblem);
        wantedExistingDeviceId = preferences.ExistingDeviceId;
        microphoneMode.Items.AddRange(["Entrada propia OscumaAudio", "Dispositivo existente (cable / mezclador virtual)"]);
        microphoneMode.SelectedIndex = (int)preferences.MicrophoneMode;
        port.Value = preferences.Port;
        connection = new ConnectionPanel(() => (int)port.Value);
        desktopLevel.Value = preferences.DesktopPercent; monitorLevel.Value = preferences.MonitorPercent;
        Text = "OscumaAudio Share · v0.1.0-alpha.6";
        ClientSize = new Size(650, 780); MinimumSize = new Size(620, 540);
        BackColor = Color.FromArgb(25, 18, 37); ForeColor = Color.FromArgb(239, 233, 249);
        Font = new Font("Segoe UI", 10);
        var panel = new FlowLayoutPanel
        { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20) };
        void Label(string text) => panel.Controls.Add(new Label
        { Text = text, AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 9, 3, 4) });
        Label("OSCUMA AUDIO SHARE   ·   Windows + Android");
        Label("CONEXIÓN CON EL TELÉFONO");
        Label("Puerto TCP"); panel.Controls.Add(port); panel.Controls.Add(connection); panel.Controls.Add(start);
        Label("Código de emparejamiento para Android"); panel.Controls.Add(pairing); panel.Controls.Add(copy);
        panel.Controls.Add(state);
        Label("MICRÓFONO Y AUDIO INDEPENDIENTES");
        panel.Controls.Add(send); panel.Controls.Add(mic);
        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modes.Controls.AddRange([both, pause]); panel.Controls.Add(modes);
        Label("Destino de la voz del teléfono"); panel.Controls.Add(microphoneMode);
        panel.Controls.Add(existingDevice); panel.Controls.Add(existingDeviceHint); panel.Controls.Add(microphoneStatus);
        var setup = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        setup.Controls.AddRange([refresh, install]); panel.Controls.Add(setup);
        Label("Audio del PC → teléfono · captura directa, sin salida virtual");
        excludeSelf.Enabled = ProcessLoopbackCapture.IsSupported;
        excludeSelf.Checked = ProcessLoopbackCapture.IsSupported && preferences.ExcludeOwnAudio;
        panel.Controls.Add(excludeSelf); panel.Controls.Add(capture);
        panel.Controls.Add(desktopLevelLabel); panel.Controls.Add(desktopLevel);
        panel.Controls.Add(monitor); panel.Controls.Add(monitorDevice);
        panel.Controls.Add(monitorLevelLabel); panel.Controls.Add(monitorLevel);
        panel.Controls.Add(resetLevels); panel.Controls.Add(route);
        Label("Un nivel de 0% silencia la señal. Para detener la captura, apaga la dirección o pulsa Pausar todo.");
        Label("Con un cable o mezclador existente, selecciona su entrada de grabación en Discord o el juego. Con el controlador propio, selecciona OscumaAudio Microphone. Conserva la salida habitual de Windows para escuchar el PC.");
        Label("Usa auriculares en el teléfono para reducir el eco acústico.");
        Controls.Add(panel);
        foreach (var button in new[] { both, pause, refresh, install, start, copy, resetLevels })
        { button.FlatStyle = FlatStyle.Flat; button.BackColor = Color.FromArgb(92, 48, 140); button.ForeColor = Color.White; }
        LoadDevices();
        mic.CheckedChanged += (_, _) => ApplyFlags(mic);
        send.CheckedChanged += (_, _) => ApplyFlags(send);
        monitor.CheckedChanged += (_, _) => UpdateRouting();
        capture.SelectedIndexChanged += (_, _) => RoutingChanged();
        monitorDevice.SelectedIndexChanged += (_, _) => RoutingChanged();
        microphoneMode.SelectedIndexChanged += (_, _) => RoutingChanged();
        existingDevice.SelectedIndexChanged += (_, _) =>
        {
            if (updating) return;
            wantedExistingDeviceId = SelectedExistingDeviceId;
            RoutingChanged();
        };
        excludeSelf.CheckedChanged += (_, _) => RoutingChanged();
        port.ValueChanged += (_, _) => { ScheduleSave(); connection.PortChanged(); };
        connection.Changed += () => { if (!closing) UpdateRouting(); };
        connection.LinkLost += () =>
        {
            if (session == null) return;
            disconnectReason = "El enlace Wi-Fi Direct se perdió. Vuelve a preparar la conexión.";
            stopping = true; session.Stop(); UpdateRouting();
        };
        desktopLevel.ValueChanged += (_, _) => LevelsChanged();
        monitorLevel.ValueChanged += (_, _) => LevelsChanged();
        resetLevels.Click += (_, _) => { desktopLevel.Value = monitorLevel.Value = 100; };
        saveTimer.Tick += (_, _) => { saveTimer.Stop(); RememberOptions(); };
        both.Click += (_, _) => SetFlags(3);
        pause.Click += (_, _) => SetFlags(0);
        refresh.Click += async (_, _) =>
        {
            SetFlags(0); LoadDevices(); await ProbeMicrophone(); ScheduleSave();
        };
        install.Click += async (_, _) => await InstallMicrophone();
        start.Click += async (_, _) => await ToggleSession();
        copy.Click += (_, _) => { try { if (pairing.Text.Length > 0) Clipboard.SetText(pairing.Text); } catch (Exception e) { state.Text = e.Message; } };
        FormClosing += async (_, e) =>
        {
            if (closing) return;
            e.Cancel = true;
            session?.Stop(); saveTimer.Stop(); RememberOptions(); closing = true; Enabled = false;
            try { await connection.CloseAsync(); }
            finally { Close(); }
        };
        FormClosed += (_, _) => saveTimer.Dispose();
        Shown += async (_, _) => await ProbeMicrophone();
        LevelsChanged(); initializing = false; UpdateRouting();
        if (preferenceProblem != null) state.Text = preferenceProblem;
    }
    private void LoadDevices()
    {
        string? wantedCapture = (capture.SelectedItem as Endpoint)?.Id ?? preferences.CaptureDeviceId;
        string? wantedMonitor = (monitorDevice.SelectedItem as Endpoint)?.Id ?? preferences.MonitorDeviceId;
        bool previousUpdating = updating; updating = true;
        try
        {
            capture.Items.Clear(); monitorDevice.Items.Clear(); existingDevice.Items.Clear();
            existingDevice.Items.Add(new Endpoint("Selecciona el dispositivo que recibirá la voz…", ""));
            existingDevice.SelectedIndex = 0;
            using var devices = new MMDeviceEnumerator();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var endpoint = new Endpoint(device.FriendlyName, device.ID);
                    capture.Items.Add(endpoint); monitorDevice.Items.Add(endpoint); existingDevice.Items.Add(endpoint);
                    if (string.Equals(endpoint.Id, wantedExistingDeviceId, StringComparison.OrdinalIgnoreCase))
                        existingDevice.SelectedIndex = existingDevice.Items.Count - 1;
                }
            }
            if (capture.Items.Count == 0) return;
            string? defaultId = null;
            try { using var def = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); defaultId = def.ID; }
            catch { /* An explicitly selected active endpoint can still be used. */ }
            SelectEndpoint(capture, wantedCapture, defaultId);
            SelectEndpoint(monitorDevice, wantedMonitor, defaultId);
        }
        catch (Exception e) { state.Text = "No se pudieron enumerar las salidas de audio: " + e.Message; }
        finally { updating = previousUpdating; }
    }
    private static void SelectEndpoint(ComboBox selector, string? preferredId, string? defaultId)
    {
        int index = 0;
        for (int i = 0; i < selector.Items.Count; i++)
            if (selector.Items[i] is Endpoint device && device.Id == defaultId) index = i;
        for (int i = 0; i < selector.Items.Count; i++)
            if (selector.Items[i] is Endpoint device && device.Id == preferredId) { index = i; break; }
        selector.SelectedIndex = index;
    }
    private void RoutingChanged()
    {
        if (updating) return;
        UpdateRouting(); ScheduleSave();
    }
    private void LevelsChanged()
    {
        levels.DesktopPercent = desktopLevel.Value; levels.MonitorPercent = monitorLevel.Value;
        desktopLevelLabel.Text = $"Nivel enviado al teléfono: {levels.DesktopPercent}%";
        monitorLevelLabel.Text = $"Volumen para escucharme en el PC: {levels.MonitorPercent}%";
        ScheduleSave();
    }
    private void ScheduleSave()
    {
        if (initializing || updating || closing) return;
        preferencesDirty = true;
        saveTimer.Stop(); saveTimer.Start();
    }
    private void RememberOptions()
    {
        // Preserve an unreadable or newer settings file until the user actually
        // changes a preference; merely opening and closing is not an edit.
        if (initializing || closing || !preferencesDirty) return;
        preferences = new AppPreferences
        {
            Port = (int)port.Value,
            CaptureDeviceId = (capture.SelectedItem as Endpoint)?.Id,
            MonitorDeviceId = (monitorDevice.SelectedItem as Endpoint)?.Id,
            MicrophoneMode = SelectedMicrophoneMode,
            ExistingDeviceId = wantedExistingDeviceId,
            ExcludeOwnAudio = excludeSelf.Checked,
            DesktopPercent = levels.DesktopPercent, MonitorPercent = levels.MonitorPercent
        };
        try { preferencesFile.Save(preferences); preferencesDirty = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { state.Text = "Los ajustes se aplicaron, pero no se pudieron guardar: " + e.Message; }
    }
    private MicrophoneDestinationMode SelectedMicrophoneMode => microphoneMode.SelectedIndex == 1
        ? MicrophoneDestinationMode.ExistingDevice : MicrophoneDestinationMode.Integrated;
    private string? SelectedExistingDeviceId => existingDevice.SelectedItem is Endpoint { Id.Length: > 0 } endpoint ? endpoint.Id : null;
    private AudioRoutingOptions Routing => sessionRouting ?? new AudioRoutingOptions(
        (capture.SelectedItem as Endpoint)?.Id, excludeSelf.Checked,
        microphone.Compatible ? microphone.DevicePath : null,
        monitor.Checked, (monitorDevice.SelectedItem as Endpoint)?.Id,
        SelectedMicrophoneMode, SelectedExistingDeviceId);
    private int Flags => (mic.Checked ? 1 : 0) | (send.Checked ? 2 : 0);
    private void UpdateRouting()
    {
        var routing = Routing;
        bool idle = session == null && !starting;
        bool existing = routing.MicrophoneMode == MicrophoneDestinationMode.ExistingDevice;
        connection.SetSessionActive(!idle);
        port.Enabled = idle && !connection.IsBusy;
        capture.Enabled = idle && !excludeSelf.Checked && !probing && !installing;
        monitor.Enabled = idle && !probing && !installing;
        monitorDevice.Visible = monitor.Checked;
        monitorDevice.Enabled = idle && monitor.Checked && !probing && !installing;
        monitorLevel.Visible = monitorLevelLabel.Visible = monitor.Checked;
        microphoneMode.Enabled = idle && !probing && !installing;
        existingDevice.Visible = existingDeviceHint.Visible = existing;
        existingDevice.Enabled = idle && existing && !probing && !installing;
        excludeSelf.Enabled = idle && ProcessLoopbackCapture.IsSupported && !probing && !installing;
        refresh.Enabled = idle && !probing && !installing;
        install.Visible = !existing;
        install.Enabled = idle && !existing && !probing && !installing && HasDriverPackage;
        start.Enabled = !installing && !stopping && !probing && !starting && (session != null || connection.CanStart);
        mic.Enabled = routing.HasMicrophoneDestination;
        send.Enabled = routing.CanShareDesktop;
        both.Enabled = routing.HasMicrophoneDestination && routing.CanShareDesktop && routing.SupportsDuplex;
        mic.Text = existing ? "Enviar voz del teléfono al dispositivo existente"
            : routing.HasSystemMicrophone ? "Usar el teléfono como micrófono de Windows"
            : "Recibir voz del teléfono (solo escucharme)";
        if (existing)
        {
            microphoneStatus.Text = routing.HasExistingDevice
                ? "Destino seleccionado: " + (existingDevice.SelectedItem as Endpoint)?.Name + ". La conexión no activa el envío de voz."
                : wantedExistingDeviceId != null
                ? "El dispositivo guardado no está disponible. Conéctalo y pulsa Actualizar dispositivos, o selecciona otro."
                : "Selecciona el dispositivo existente que recibirá la voz. La lista incluye todas las salidas activas; elegir unos altavoces solo reproducirá la voz por ellos.";
            route.Text = "La voz se envía al dispositivo existente seleccionado. Para usarla como micrófono, configura la entrada de grabación correspondiente en la otra app. El audio del PC se captura directamente.";
            if (monitor.Checked) route.Text += "\nEscucharme en el PC usa otro destino; su volumen no cambia la voz enviada al cable o mezclador.";
        }
        else
        {
            microphoneStatus.Text = microphone.Detail + (!microphone.Compatible && !HasDriverPackage
                ? "\nEl paquete de controlador firmado todavía no está incluido. Puedes elegir un dispositivo existente, o escuchar el PC sin ningún controlador adicional." : "");
            route.Text = !monitor.Checked
                ? "Tu voz no se reproduce por los altavoces del PC. El audio del PC se captura directamente."
                : !routing.HasSystemMicrophone
                ? "Solo monitorización de voz: podrás escucharte, pero no aparecerá como micrófono en otras aplicaciones."
                : "Monitor de voz opcional activado; el micrófono para otras apps usa la entrada propia de OscumaAudio.";
        }
        if (routing.HasMicrophoneDestination && routing.CanShareDesktop)
        {
            try { routing.ValidateFlags(3); }
            catch (InvalidOperationException e) { route.Text += "\n" + e.Message; }
        }
        // Al cambiar opciones en reposo, nunca conservar una autorización incompatible.
        if (session == null && !updating)
        {
            updating = true;
            try { routing.ValidateFlags(Flags); }
            catch { mic.Checked = send.Checked = false; }
            finally { updating = false; }
        }
    }
    private async Task ProbeMicrophone()
    {
        if (session != null || probing) return;
        probing = true; UpdateRouting();
        MicrophoneProbeResult result;
        try { result = await Task.Run(IntegratedMicrophone.Probe); }
        catch (Exception e) { result = new(false, false, "No se pudo comprobar el micrófono: " + e.Message, null); }
        if (closing || IsDisposed) return;
        microphone = result; probing = false; UpdateRouting();
    }
    private bool TryValidate(int flags)
    {
        try { Routing.ValidateFlags(flags); return true; }
        catch (Exception e) { state.Text = e.Message; return false; }
    }
    private void ApplyFlags(CheckBox changed)
    {
        if (updating) return;
        if (!TryValidate(Flags)) { updating = true; changed.Checked = false; updating = false; }
        session?.SetFlags(Flags);
    }
    private void SetFlags(int flags)
    {
        if (!TryValidate(flags)) return;
        updating = true; mic.Checked = (flags & 1) != 0; send.Checked = (flags & 2) != 0; updating = false;
        session?.SetFlags(flags);
    }
    private void Report(long generation, string message)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if (!closing && generation == sessionGeneration) state.Text = message; })); }
        catch (InvalidOperationException) { }
    }
    private async Task ToggleSession()
    {
        if (session != null) { stopping = true; start.Enabled = false; session.Stop(); return; }
        if (starting || closing || !TryValidate(Flags)) return;
        IPAddress address;
        starting = true; UpdateRouting();
        try { address = await connection.ReadyAddressAsync(); }
        catch (Exception e) { if (!closing) state.Text = "No se pudo preparar la conexión: " + e.Message; return; }
        finally { starting = false; if (!closing) UpdateRouting(); }
        if (closing || !TryValidate(Flags)) return;
        var routing = Routing;
        ServerSession current;
        long generation = ++sessionGeneration;
        try { current = new ServerSession((int)port.Value, new WindowsAudioBackend(routing, levels), message => Report(generation, message), address); }
        catch (Exception e) { state.Text = e.Message; return; }
        stopping = false; disconnectReason = null; sessionRouting = routing; session = current; current.SetFlags(Flags);
        pairing.Text = current.PairCode; copy.Enabled = true; port.Enabled = false;
        start.Text = "Detener y desconectar"; UpdateRouting();
        string finalMessage;
        try { await Task.Run(current.RunAsync); finalMessage = disconnectReason ?? "Desconectado"; }
        catch (Exception e) { finalMessage = disconnectReason ?? (stopping ? "Desconectado" : "Sesión finalizada: " + e.Message); }
        session = null; sessionRouting = null; stopping = false; sessionGeneration++;
        if (closing || IsDisposed) return;
        pairing.Clear(); copy.Enabled = false;
        SetFlags(0); port.Enabled = start.Enabled = true;
        start.Text = "Iniciar servidor"; state.Text = finalMessage; UpdateRouting();
    }
    private static string DriverPackage => Path.Combine(AppContext.BaseDirectory, "microphone-driver");
    private static string InstallerScript => Path.Combine(AppContext.BaseDirectory, "scripts", "install-microphone.ps1");
    private static bool HasDriverPackage => File.Exists(InstallerScript) && File.Exists(Path.Combine(DriverPackage, "manifest.json"));
    private async Task InstallMicrophone()
    {
        if (session != null || installing || !HasDriverPackage) return;
        installing = true; UpdateRouting();
        try
        {
            string shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe");
            var info = new ProcessStartInfo(shell) { UseShellExecute = true, Verb = "runas" };
            info.Arguments = "-NoProfile -File \"" + InstallerScript + "\" -PackageDirectory \"" + DriverPackage + "\"";
            using var process = Process.Start(info);
            if (process == null) throw new InvalidOperationException("No se pudo iniciar el instalador del micrófono.");
            install.Enabled = false; await process.WaitForExitAsync();
            if (closing || IsDisposed) return;
            if (process.ExitCode != 0) state.Text = "El controlador no se instaló. Revisa el resultado del instalador.";
            await ProbeMicrophone();
        }
        catch (Exception e) { if (!closing) state.Text = "Instalación no completada: " + e.Message; }
        finally { installing = false; if (!closing) UpdateRouting(); }
    }
}
