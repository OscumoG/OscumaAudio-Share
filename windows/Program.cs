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
        WindowsSingleInstance instance;
        try { instance = new WindowsSingleInstance(); }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException or
            System.ComponentModel.Win32Exception or InvalidOperationException or WaitHandleCannotBeOpenedException)
        {
            MessageBox.Show("No se pudo comprobar si OscumaAudio Share ya está abierto. " + error.Message,
                "Abrir OscumaAudio Share", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        using (instance)
        {
            if (!instance.IsPrimary)
            {
                try { WindowsSingleInstance.RestoreExistingWindow(); }
                catch (System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show("OscumaAudio Share ya está abierto. Abre su icono junto al reloj para mostrar el panel.",
                        "OscumaAudio Share", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return;
            }
            Application.Run(new MainWindow());
        }
    }
}

internal sealed partial class MainWindow : Form
{
    private sealed record Endpoint(string Name, string Id) { public override string ToString() => Name; }
    private readonly ComboBox capture = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox monitorDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox microphoneMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly ComboBox existingDevice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
    private readonly Label existingDeviceHint = new() { AutoSize = true, MaximumSize = new Size(590, 0), Text = "Selecciona la misma entrada de micrófono que usarás en Discord, el juego o tu aplicación de llamadas." };
    private readonly CheckBox excludeSelf = new() { Text = "Avanzado: todas las salidas, excepto OscumaAudio (puede mezclar rutas)", AutoSize = true };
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
    private AudioRoutingOptions? lastConfiguredRouting;
    private bool updating, probing, installing, closing, shutdownComplete, stopping, starting, preferencesDirty, initializing = true;
    private string? disconnectReason;
    private string? wantedExistingDeviceId;
    private string? wantedExistingMicrophoneId;
    private IReadOnlyList<MicrophoneDestination> microphoneDestinations = [];
    private long sessionGeneration;

    public MainWindow()
    {
        preferences = preferencesFile.Load(out string? preferenceProblem);
        wantedExistingDeviceId = preferences.ExistingDeviceId;
        wantedExistingMicrophoneId = preferences.ExistingMicrophoneId;
        microphoneMode.Items.AddRange(["Entrada propia OscumaAudio", "Dispositivo existente (cable / mezclador virtual)"]);
        microphoneMode.SelectedIndex = (int)preferences.MicrophoneMode;
        port.Value = preferences.Port;
        connection = new ConnectionPanel(() => (int)port.Value);
        desktopLevel.Value = preferences.DesktopPercent; monitorLevel.Value = preferences.MonitorPercent;
        Text = "OscumaAudio Share · v0.1.0-alpha.13";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(790, 720);
        MinimumSize = new Size(520, 460);
        BackColor = InterfaceStyle.Background; ForeColor = InterfaceStyle.Text;
        Font = new Font("Segoe UI", 10);

        // The same controls and handlers are retained; only their visual parents change.
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var header = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top, ColumnCount = 2, RowCount = 2, BackColor = InterfaceStyle.Surface,
            Padding = new Padding(12), Margin = new Padding(0, 0, 0, 10) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var brand = InterfaceStyle.Stack();
        brand.Controls.Add(InterfaceStyle.Heading("OscumaAudio Share", 17));
        brand.Controls.Add(InterfaceStyle.Note("Windows  ·  v0.1.0-alpha.13"));
        header.Controls.Add(brand, 0, 0);
        start.Anchor = AnchorStyles.Right;
        header.Controls.Add(start, 1, 0);
        state.Margin = new Padding(3, 9, 3, 3);
        state.ForeColor = InterfaceStyle.Text;
        state.AccessibleName = "Estado de la sesión";
        header.Controls.Add(state, 0, 1);
        header.SetColumnSpan(state, 2);
        header.SizeChanged += (_, _) =>
            state.MaximumSize = new Size(Math.Max(160, header.ClientSize.Width - header.Padding.Horizontal - 6), 0);

        var tabs = InterfaceStyle.Navigation();
        var connectPage = InterfaceStyle.Page(tabs, "Conexión");
        var audioPage = InterfaceStyle.Page(tabs, "Audio");
        var settingsPage = InterfaceStyle.Page(tabs, "Ajustes");

        var networkCard = InterfaceStyle.Card(connectPage, "1. Preparar conexión",
            "Elige el tipo de enlace. Prepararlo no activa el micrófono ni la escucha.");
        networkCard.Controls.Add(InterfaceStyle.Label("Puerto TCP"));
        networkCard.Controls.Add(port);
        networkCard.Controls.Add(connection);
        var pairingCard = InterfaceStyle.Card(connectPage, "2. Emparejar el teléfono",
            "Inicia el servidor con el botón de la cabecera. Introduce el código en OscumaAudio Share para Android.");
        pairingCard.Controls.Add(InterfaceStyle.Label("Código de emparejamiento"));
        pairingCard.Controls.Add(pairing); pairingCard.Controls.Add(copy);
        pairingCard.Controls.Add(InterfaceStyle.Note("Comparte el código solo con tu dispositivo. La conexión no activa el audio."));
        var next = new Button { Text = "Ir a controles de audio", AutoSize = true };
        next.Click += (_, _) => tabs.SelectedIndex = 1;
        pairingCard.Controls.Add(next);

        var actions = InterfaceStyle.Card(audioPage, "Control de transmisión",
            "Cada dirección se autoriza por separado en ambos dispositivos. Usa los dos recorridos a la vez o pausa todo.");
        actions.Controls.Add(InterfaceStyle.Row(both, pause));
        var desktopCard = InterfaceStyle.Card(audioPage, "PC → teléfono",
            "Escucha el audio de Windows mediante captura directa, sin una salida virtual adicional.");
        desktopCard.Controls.Add(send);
        desktopCard.Controls.Add(desktopLevelLabel);
        desktopCard.Controls.Add(desktopLevel);
        var phoneCard = InterfaceStyle.Card(audioPage, "Teléfono → PC",
            "Usa el micrófono del teléfono mediante el destino configurado en Ajustes.");
        phoneCard.Controls.Add(mic);
        phoneCard.Controls.Add(route);
        phoneCard.Controls.Add(InterfaceStyle.Note("El monitor de voz y el dispositivo de destino se configuran en Ajustes."));
        var configure = new Button { Text = "Configurar dispositivos", AutoSize = true };
        configure.Click += (_, _) => tabs.SelectedIndex = 2;
        phoneCard.Controls.Add(configure);
        var levelsCard = InterfaceStyle.Card(audioPage, "Niveles y privacidad",
            "Un nivel de 0 % silencia la señal. Para detener la captura, apaga la dirección o pulsa Pausar todo.");
        levelsCard.Controls.Add(resetLevels);
        levelsCard.Controls.Add(InterfaceStyle.Note("Usa auriculares en el teléfono para reducir el eco acústico."));

        var destinationCard = InterfaceStyle.Card(settingsPage, "Destino del micrófono",
            "Selecciona la entrada propia o un cable/mezclador compatible ya instalado.");
        destinationCard.Controls.Add(microphoneMode);
        destinationCard.Controls.Add(existingDevice);
        destinationCard.Controls.Add(existingDeviceHint);
        destinationCard.Controls.Add(microphoneStatus);
        destinationCard.Controls.Add(InterfaceStyle.Row(refresh, install));
        var captureCard = InterfaceStyle.Card(settingsPage, "Captura del audio del PC",
            "Conserva tu salida habitual de Windows. Elige el dispositivo que deseas compartir.");
        excludeSelf.Enabled = ProcessLoopbackCapture.IsSupported;
        excludeSelf.Checked = ProcessLoopbackCapture.IsSupported && preferences.ExcludeOwnAudio;
        captureCard.Controls.Add(excludeSelf);
        captureCard.Controls.Add(capture);
        var monitorCard = InterfaceStyle.Card(settingsPage, "Monitor de voz",
            "Escucharte en el PC es opcional; no modifica las muestras enviadas al micrófono de otra aplicación.");
        monitorCard.Controls.Add(monitor);
        monitorCard.Controls.Add(monitorDevice);
        monitorCard.Controls.Add(monitorLevelLabel);
        monitorCard.Controls.Add(monitorLevel);
        monitorCard.Controls.Add(InterfaceStyle.Note("Con un cable virtual, elige su extremo de grabación en Discord o en el juego."));

        port.AccessibleName = "Puerto TCP";
        pairing.AccessibleName = "Código de emparejamiento";
        microphoneMode.AccessibleName = "Modo de destino del micrófono";
        existingDevice.AccessibleName = "Entrada de micrófono";
        capture.AccessibleName = "Dispositivo de captura del PC";
        monitorDevice.AccessibleName = "Salida del monitor de voz";
        desktopLevel.AccessibleName = "Nivel enviado al teléfono";
        monitorLevel.AccessibleName = "Volumen del monitor de voz";
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(tabs, 0, 1);
        Controls.Add(layout);
        InterfaceStyle.Apply(layout);
        InterfaceStyle.Primary(start);
        InterfaceStyle.Primary(both);
        tabs.SelectedIndexChanged += (_, _) => InterfaceStyle.FitSelectedPage(tabs);
        Shown += (_, _) => InterfaceStyle.FitSelectedPage(tabs);
        LoadDevices();
        mic.CheckedChanged += (_, _) => ApplyFlags(mic);
        send.CheckedChanged += (_, _) => ApplyFlags(send);
        monitor.CheckedChanged += (_, _) => RoutingChanged();
        capture.SelectedIndexChanged += (_, _) => RoutingChanged();
        monitorDevice.SelectedIndexChanged += (_, _) => RoutingChanged();
        microphoneMode.SelectedIndexChanged += (_, _) => RoutingChanged();
        existingDevice.SelectedIndexChanged += (_, _) =>
        {
            if (updating) return;
            wantedExistingMicrophoneId = SelectedExistingMicrophone?.Id;
            wantedExistingDeviceId = SelectedExistingDeviceId;
            RoutingChanged();
        };
        excludeSelf.CheckedChanged += (_, _) =>
        {
            if (!updating && studioInitialized)
                studio = studio with { CaptureScope = excludeSelf.Checked ? "system" : "endpoint" };
            RoutingChanged();
        };
        port.ValueChanged += (_, _) => { ScheduleSave(); connection.PortChanged(); };
        connection.Changed += () =>
        {
            if (closing) return;
            if (studioInitialized && !initializing && !updating && studio.ConnectionMode != connection.ModeId)
            {
                studio = studio with { ConnectionMode = connection.ModeId };
                ScheduleSave();
            }
            UpdateRouting();
        };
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
            if (closing) { e.Cancel = e.CloseReason != CloseReason.WindowsShutDown && !shutdownComplete; return; }
            if (StudioControlPolicy.ShouldHideOnClose(e.CloseReason == CloseReason.UserClosing,
                studio.CloseToTray, explicitExitRequested, tray != null))
            {
                e.Cancel = true;
                HideToTray(showHint: true);
                return;
            }
            // Flush the user's preferences before stopping resets session state.
            saveTimer.Stop(); RememberOptions(); FlushRememberedSession(); session?.Stop(); closing = true; Enabled = false;
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                // Windows must be allowed to finish logging out/shutting down.
                // FormClosed finalizes any pending WAV writer synchronously.
                shutdownComplete = true;
                if (recording != null) _ = recording.StopAsync();
                _ = connection.CloseAsync();
                return;
            }
            e.Cancel = true;
            try
            {
                if (recording != null) await recording.StopAsync();
                await connection.CloseAsync();
            }
            finally { shutdownComplete = true; Close(); }
        };
        FormClosed += (_, _) => saveTimer.Dispose();
        Shown += async (_, _) => await ProbeMicrophone();
        LevelsChanged(); initializing = false; UpdateRouting();
        if (preferenceProblem != null) state.Text = preferenceProblem;
        InitializeStudio(layout);
        LoadRememberedSession();
    }
    private void LoadDevices()
    {
        string? wantedCapture = (capture.SelectedItem as Endpoint)?.Id ?? preferences.CaptureDeviceId;
        string? wantedMonitor = (monitorDevice.SelectedItem as Endpoint)?.Id ?? preferences.MonitorDeviceId;
        bool previousUpdating = updating; updating = true;
        try
        {
            capture.Items.Clear(); monitorDevice.Items.Clear(); existingDevice.Items.Clear();
            microphoneDestinations = [];
            existingDevice.Items.Add(new MicrophoneDestination("", "Selecciona una entrada de micrófono…", null, ""));
            existingDevice.SelectedIndex = 0;
            using var devices = new MMDeviceEnumerator();
            var outputs = WindowsAudioDevices.Enumerate(devices, DataFlow.Render);
            foreach (var device in outputs)
            {
                var endpoint = new Endpoint(device.Name, device.Id);
                capture.Items.Add(endpoint); monitorDevice.Items.Add(endpoint);
            }
            microphoneDestinations = MicrophoneDestinations.Build(
                WindowsAudioDevices.Enumerate(devices, DataFlow.Capture), outputs);
            foreach (var input in microphoneDestinations) existingDevice.Items.Add(input);
            RestoreExistingMicrophone(wantedExistingMicrophoneId, wantedExistingDeviceId);
            if (capture.Items.Count == 0) return;
            string? defaultId = null;
            try { using var def = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); defaultId = def.ID; }
            catch { /* An explicitly selected active endpoint can still be used. */ }
            SelectEndpoint(capture, wantedCapture, defaultId);
            SelectEndpoint(monitorDevice, wantedMonitor, defaultId);
        }
        catch (Exception e) { state.Text = "No se pudieron enumerar los dispositivos de audio: " + e.Message; }
        finally { updating = previousUpdating; }
    }
    private MicrophoneDestination? SelectedExistingMicrophone =>
        existingDevice.SelectedItem is MicrophoneDestination { Id.Length: > 0 } input ? input : null;
    private MicrophoneDestination? FindExistingMicrophone(string? id) =>
        MicrophoneDestinations.ResolveSelection(microphoneDestinations, id, null);
    private void RestoreExistingMicrophone(string? captureId, string? legacyRenderId)
    {
        captureId = string.IsNullOrWhiteSpace(captureId) ? null : captureId;
        legacyRenderId = string.IsNullOrWhiteSpace(legacyRenderId) ? null : legacyRenderId;
        var input = MicrophoneDestinations.ResolveSelection(microphoneDestinations, captureId, legacyRenderId);
        wantedExistingMicrophoneId = input?.Id ?? captureId;
        wantedExistingDeviceId = input == null ? legacyRenderId : input.RenderDeviceId;
        existingDevice.SelectedIndex = input == null ? 0 : existingDevice.Items.IndexOf(input);
    }
    private static void SelectEndpoint(ComboBox selector, string? preferredId, string? defaultId)
    {
        if (!string.IsNullOrEmpty(preferredId))
        {
            // A saved explicit output may be unavailable; do not silently
            // substitute the default output or capture a different route.
            TrySelectEndpoint(selector, preferredId);
            return;
        }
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
        var previous = Volatile.Read(ref sessionRouting) ?? lastConfiguredRouting ?? ConfiguredRouting;
        try
        {
            var next = ConfiguredRouting;
            RoutingChangePolicy.Validate(previous, next, RoutingLocalFlags, RoutesBusy);
            if (session != null) Volatile.Write(ref sessionRouting, next);
            UpdateRouting();
            if (RoutingChangePolicy.CaptureChanged(previous, next) || RoutingChangePolicy.MicrophoneChanged(previous, next))
                RememberChannelChoice();
            ScheduleSave();
        }
        catch (InvalidOperationException error)
        {
            bool wasUpdating = updating; updating = true;
            try
            {
                microphoneMode.SelectedIndex = previous.MicrophoneMode == MicrophoneDestinationMode.ExistingDevice ? 1 : 0;
                TrySelectEndpoint(capture, previous.CaptureId); TrySelectEndpoint(monitorDevice, previous.MonitorDeviceId);
                RestoreExistingMicrophone(previous.ExistingMicrophoneId, previous.ExistingDeviceId);
                monitor.Checked = previous.MonitorEnabled; excludeSelf.Checked = previous.ExcludeOwnAudio;
                if (studioInitialized) studio = studio with
                { CaptureScope = previous.CaptureApplication ? "application" : previous.ExcludeOwnAudio ? "system" : "endpoint" };
            }
            finally { updating = wasUpdating; }
            UpdateRouting(); state.Text = studioProblem = error.Message;
        }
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
            ExistingMicrophoneId = wantedExistingMicrophoneId,
            ExcludeOwnAudio = excludeSelf.Checked,
            DesktopPercent = levels.DesktopPercent, MonitorPercent = levels.MonitorPercent
        };
        try
        {
            preferencesFile.Save(preferences);
            if (studioInitialized) studioFile.Save(CurrentStudio());
            preferencesDirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { state.Text = "Los ajustes se aplicaron, pero no se pudieron guardar: " + e.Message; }
    }
    private MicrophoneDestinationMode SelectedMicrophoneMode => microphoneMode.SelectedIndex == 1
        ? MicrophoneDestinationMode.ExistingDevice : MicrophoneDestinationMode.Integrated;
    private string? SelectedExistingDeviceId => SelectedExistingMicrophone?.RenderDeviceId;
    private AudioRoutingOptions Routing => Volatile.Read(ref sessionRouting) ?? ConfiguredRouting;
    private AudioRoutingOptions ConfiguredRouting => new(
        (capture.SelectedItem as Endpoint)?.Id, excludeSelf.Checked,
        microphone.Compatible ? microphone.DevicePath : null,
        monitor.Checked, (monitorDevice.SelectedItem as Endpoint)?.Id,
        SelectedMicrophoneMode, SelectedExistingDeviceId,
        selectedApplication?.ProcessId, selectedApplication?.StartTicks,
        studioInitialized && studio.CaptureScope == "application", SelectedExistingMicrophone?.Id);
    private int Flags => (mic.Checked ? 1 : 0) | (send.Checked ? 2 : 0);
    private int RoutingLocalFlags => session?.State.Local ?? 0;
    private bool RoutesBusy => starting || stopping || probing || installing || connection.IsBusy || closing;
    private bool CanChangeMicRoute => RoutingChangePolicy.CanChange(RoutingLocalFlags, Protocol.MicFlag, RoutesBusy);
    private bool CanChangeCaptureRoute => RoutingChangePolicy.CanChange(RoutingLocalFlags, Protocol.DesktopFlag, RoutesBusy);
    private bool CanChangeRoutes => session == null && !RoutesBusy;
    private void UpdateRouting()
    {
        var routing = Routing;
        bool idle = session == null && !starting;
        bool existing = routing.MicrophoneMode == MicrophoneDestinationMode.ExistingDevice;
        connection.SetSessionActive(!idle);
        port.Enabled = CanChangeRoutes;
        capture.Enabled = CanChangeCaptureRoute && !excludeSelf.Checked;
        monitor.Enabled = CanChangeMicRoute;
        monitorDevice.Visible = monitor.Checked;
        monitorDevice.Enabled = CanChangeMicRoute && monitor.Checked;
        monitorLevel.Visible = monitorLevelLabel.Visible = monitor.Checked;
        microphoneMode.Enabled = CanChangeMicRoute;
        existingDevice.Visible = existingDeviceHint.Visible = existing;
        existingDevice.Enabled = CanChangeMicRoute && existing;
        excludeSelf.Enabled = CanChangeCaptureRoute && ProcessLoopbackCapture.IsSupported;
        refresh.Enabled = CanChangeRoutes;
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
                ? "Entrada seleccionada: " + SelectedExistingMicrophone?.Name + ". Elige esta misma entrada en tu otra aplicación."
                : SelectedExistingMicrophone != null
                ? SelectedExistingMicrophone.Hint
                : wantedExistingMicrophoneId != null || wantedExistingDeviceId != null
                ? "El micrófono guardado no está disponible o no tiene una ruta compatible. Conéctalo y pulsa Actualizar dispositivos, o selecciona otra entrada."
                : "Selecciona una entrada de micrófono. La lista muestra únicamente dispositivos de grabación de Windows.";
            route.Text = routing.HasExistingDevice
                ? "La voz del teléfono se entrega a la entrada de micrófono seleccionada. El audio del PC se captura directamente."
                : microphoneStatus.Text;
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
        if (routing.CaptureApplication)
            route.Text += "\nAudio del PC: " + (selectedApplication?.Name ?? "selecciona una aplicación abierta en la interfaz web") + ".";
        // Al cambiar opciones en reposo, nunca conservar una autorización incompatible.
        if (session == null && !updating)
        {
            updating = true;
            try { routing.ValidateFlags(Flags); }
            catch { mic.Checked = send.Checked = false; }
            finally { updating = false; }
        }
        if (!updating) lastConfiguredRouting = ConfiguredRouting;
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
        try
        {
            StudioControlPolicy.ValidateFlags(flags, studioInitialized && studio.PushToTalk, wasTalkHeld);
            Routing.ValidateFlags(flags);
            return true;
        }
        catch (Exception e) { state.Text = e.Message; return false; }
    }
    private void ApplyFlags(CheckBox changed)
    {
        if (updating) return;
        if (!TryValidate(Flags)) { updating = true; changed.Checked = false; updating = false; }
        try { session?.SetFlags(Flags); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            int retained = session?.State.Local ?? 0;
            updating = true; mic.Checked = (retained & 1) != 0; send.Checked = (retained & 2) != 0; updating = false;
            state.Text = e.Message; studioProblem = e.Message;
        }
        RememberChannelChoice(); UpdateRouting();
    }
    private bool SetFlags(int flags, bool remember = true)
    {
        if (!TryValidate(flags)) return false;
        try { session?.SetFlags(flags); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        { state.Text = e.Message; studioProblem = e.Message; return false; }
        updating = true; mic.Checked = (flags & 1) != 0; send.Checked = (flags & 2) != 0; updating = false;
        if (remember) RememberChannelChoice();
        UpdateRouting();
        return true;
    }
    private void Report(long generation, string message)
    {
        if (closing || IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if (!closing && generation == sessionGeneration) state.Text = message; })); }
        catch (InvalidOperationException) { }
    }
    private async Task ToggleSession()
    {
        if (session != null) { StopRememberedSession(); SetFlags(0, remember: false); stopping = true; start.Enabled = false; session.Stop(); return; }
        if (starting || closing) return;
        // A manual attempt consumes a pending restoration too. If preparation
        // or binding fails, a timer must not immediately retry the same port.
        resumeServerPending = false;
        long preparation = ++connectionPreparationGeneration;
        PrepareRememberedChannels();
        if (!TryValidate(Flags)) return;
        IPAddress address;
        starting = true; UpdateRouting();
        try { address = await connection.ReadyAddressAsync(); }
        catch (Exception e)
        {
            if (!closing && preparation == connectionPreparationGeneration)
                state.Text = "No se pudo preparar la conexión: " + e.Message;
            return;
        }
        finally { starting = false; if (!closing) UpdateRouting(); }
        if (closing || preparation != connectionPreparationGeneration || !TryValidate(Flags)) return;
        var routing = Routing;
        ServerSession current;
        long generation = ++sessionGeneration;
        try { current = new ServerSession((int)port.Value, CreateStudioAudioBackend(routing), message => Report(generation, message), address,
            () => Volatile.Read(ref desktopQuality), rememberedSession?.Identity); }
        catch (Exception e) { state.Text = e.Message; return; }
        stopping = false; disconnectReason = null; sessionRouting = routing; session = current; current.SetFlags(Flags);
        // ServerSession opens workers only after TLS and the remembered secret
        // authenticate, and each stream also requires the phone's channel flag.
        // An unavailable saved route can temporarily reduce Flags. Keep the
        // user's original choices for another launch; only an explicit channel
        // or route edit replaces them through RememberChannelChoice.
        SaveRememberedSession(resume: true);
        pairing.Text = current.EnhancedPairCode; copy.Enabled = true; port.Enabled = false;
        start.Text = "Detener y desconectar"; UpdateRouting();
        string finalMessage;
        try { await Task.Run(current.RunAsync); finalMessage = disconnectReason ?? "Desconectado"; }
        catch (Exception e) { finalMessage = disconnectReason ?? (stopping ? "Desconectado" : "Sesión finalizada: " + e.Message); }
        if (current.ListeningPort == 0) SaveRememberedSession(resume: false);
        session = null; sessionRouting = null; stopping = false; sessionGeneration++;
        if (closing || IsDisposed) return;
        pairing.Clear(); copy.Enabled = false;
        SetFlags(0, remember: false); port.Enabled = start.Enabled = true;
        start.Text = "Iniciar servidor"; state.Text = finalMessage; UpdateRouting();
        ListenAgainIfRemembered(current);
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
