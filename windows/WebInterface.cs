using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace OscumaAudioShare;

internal sealed partial class MainWindow
{
    private const string InterfaceOrigin = "https://oscuma.local";
    private readonly StudioPreferencesFile studioFile = new(StudioPreferencesFile.DefaultPath);
    private readonly AudioProcessingOptions processing = new();
    private AudioQualitySettings desktopQuality = new();
    private readonly System.Windows.Forms.Timer studioTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer talkTimer = new() { Interval = 40 };
    private StudioPreferences studio = new();
    private StudioRecording? recording;
    private CaptureApplication[] applications = [];
    private CaptureApplication? selectedApplication;
    private string recordingDirection = "desktop";
    private WebView2? web;
    private Control? nativeLayout;
    private NotifyIcon? tray;
    private WindowsShortcuts? shortcuts;
    private long idleSince;
    private bool webReady, wasTalkHeld, talkSuppressedUntilRelease, studioInitialized, studioDisposed;
    private bool explicitExitRequested, trayHintShown;
    private FormWindowState restoredWindowState = FormWindowState.Normal;
    private string? studioProblem;

    private void InitializeStudio(Control fallback)
    {
        nativeLayout = fallback;
        studio = studioFile.Load(preferences, out studioProblem);
        if (!ProcessLoopbackCapture.IsSupported) studio = studio with { CaptureScope = "endpoint", ExcludeOwnAudio = false };
        recording = new StudioRecording(message =>
        {
            if (closing || IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(() => { if (!closing) { studioProblem = message; PublishWebState(); } })); }
            catch (InvalidOperationException) { }
        });
        ApplyLoadedStudio();
        processing.Desktop = studio.Desktop;
        Volatile.Write(ref desktopQuality, studio.DesktopQuality);
        studioInitialized = true;
        studioTimer.Tick += (_, _) => StudioTick();
        talkTimer.Tick += (_, _) => UpdatePushToTalk();
        Shown += async (_, _) =>
        {
            if (studioDisposed) return;
            shortcuts = new WindowsShortcuts(Handle);
            try { shortcuts.SetEnabled(studio.ShortcutsEnabled); }
            catch (Exception e) { studio = studio with { ShortcutsEnabled = false, PushToTalk = false }; studioProblem = e.Message; }
            SetUpTray(); studioTimer.Start(); talkTimer.Start();
            if (!Environment.GetCommandLineArgs().Contains("--native", StringComparer.OrdinalIgnoreCase))
                await StartWebInterface();
            else if (studioProblem != null) state.Text = studioProblem;
            await RefreshApplications();
        };
        Resize += (_, _) =>
        {
            if (WindowState != FormWindowState.Minimized) restoredWindowState = WindowState;
            else if (studio.MinimizeToTray) HideToTray();
        };
        FormClosed += (_, _) =>
        {
            studioDisposed = true; studioTimer.Stop(); studioTimer.Dispose(); talkTimer.Stop(); talkTimer.Dispose();
            shortcuts?.Dispose(); tray?.Dispose(); web?.Dispose(); recording?.Dispose();
        };
    }

    private IAudioBackend CreateStudioAudioBackend(AudioRoutingOptions routing) =>
        new WindowsAudioBackend(() => Volatile.Read(ref sessionRouting) ?? routing, levels, processing, recording);

    private void ApplyLoadedStudio()
    {
        bool previous = updating, previousInitializing = initializing; updating = true; initializing = true;
        try
        {
            port.Value = studio.Port;
            desktopLevel.Value = studio.DesktopPercent; monitorLevel.Value = studio.MonitorPercent;
            microphoneMode.SelectedIndex = studio.MicrophoneMode == "existing" ? 1 : 0;
            excludeSelf.Checked = studio.CaptureScope != "endpoint" && ProcessLoopbackCapture.IsSupported;
            if (studio.CaptureDeviceId != null) TrySelectEndpoint(capture, studio.CaptureDeviceId);
            if (studio.MonitorDeviceId != null) TrySelectEndpoint(monitorDevice, studio.MonitorDeviceId);
            RestoreExistingMicrophone(studio.ExistingMicrophoneId, studio.ExistingDeviceId);
        }
        finally { updating = previous; }
        LevelsChanged(); UpdateRouting(); initializing = previousInitializing;
        // Reopening preferences never creates a P2P group or an ADB mapping.
        // The selection can be restored only after the native panel is ready.
        if (studio.ConnectionMode != "lan")
            _ = connection.ExecuteWebAction("connection.mode", studio.ConnectionMode);
    }

    private async Task StartWebInterface()
    {
        string assets = Path.Combine(AppContext.BaseDirectory, "ui");
        try
        {
            if (!File.Exists(Path.Combine(assets, "index.html")))
                throw new FileNotFoundException("No se encontraron los archivos de la interfaz local.");
            // The browser profile is per-user and is never created in the installation directory.
            string browserData = Path.Combine(Path.GetDirectoryName(PreferencesFile.DefaultPath)!, "WebView2");
            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = InterfaceStyle.Background };
            Controls.Add(web); web.BringToFront();
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: browserData);
            await web.EnsureCoreWebView2Async(environment);
            if (closing || studioDisposed) return;
            var core = web.CoreWebView2;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.SetVirtualHostNameToFolderMapping("oscuma.local", assets, CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, e) => { if (!WebInterfacePolicy.TrustedDocument(e.Uri)) e.Cancel = true; };
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!WebInterfacePolicy.TrustedResource(e.Request.Uri))
                    e.Response = environment.CreateWebResourceResponse(Stream.Null, 403, "Blocked", "Content-Type: text/plain\r\n");
            };
            core.WebMessageReceived += async (_, e) =>
            {
                if (!WebInterfacePolicy.TrustedDocument(e.Source) || closing || studioDisposed) return;
                await HandleWebMessage(e.WebMessageAsJson);
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess) { ShowNativeInterface("La interfaz web no pudo abrirse. Se muestra la interfaz nativa."); return; }
                webReady = true;
                if (nativeLayout != null) nativeLayout.Visible = false;
                ClientSize = new Size(1180, 790); MinimumSize = new Size(650, 500);
                PublishWebState();
            };
            core.ProcessFailed += (_, _) => ShowNativeInterface("El componente web se cerró. El audio sigue controlado desde la interfaz nativa.");
            core.Navigate(InterfaceOrigin + "/index.html");
        }
        catch (Exception e)
        {
            ShowNativeInterface("No se pudo abrir WebView2. Se mantiene la interfaz nativa. Instala o repara Microsoft Edge WebView2 Runtime para usar el nuevo diseño. " + e.Message);
        }
    }

    private void ShowNativeInterface(string reason)
    {
        if (closing || IsDisposed) return;
        webReady = false;
        if (web != null) web.Visible = false;
        if (nativeLayout != null) { nativeLayout.Visible = true; nativeLayout.BringToFront(); }
        state.Text = reason; studioProblem = reason;
    }

    private void SetUpTray()
    {
        tray = new NotifyIcon { Icon = SystemIcons.Application, Text = "OscumaAudio Share", Visible = studio.CloseToTray || studio.MinimizeToTray };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir OscumaAudio Share", null, (_, _) => RestoreWindow());
        menu.Items.Add("Pausar micrófono y audio", null, (_, _) => { talkSuppressedUntilRelease = true; SetFlags(0); PublishWebState(); });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Interfaz nativa", null, (_, _) => { RestoreWindow(); ShowNativeInterface("Interfaz nativa seleccionada."); });
        menu.Items.Add("Salir y desconectar", null, (_, _) => ExitApplication());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => RestoreWindow();
        tray.BalloonTipClicked += (_, _) => RestoreWindow();
    }
    private void HideToTray(bool showHint = false)
    {
        if (closing || IsDisposed || tray == null) return;
        saveTimer.Stop(); RememberOptions(); FlushRememberedSession();
        if (WindowState != FormWindowState.Minimized) restoredWindowState = WindowState;
        tray.Visible = true;
        Hide();
        if (showHint && !trayHintShown)
        {
            trayHintShown = true;
            tray.ShowBalloonTip(3500, "OscumaAudio Share sigue abierto",
                "El panel se ocultó y la sesión conserva su estado. Usa el icono para abrir el panel o elegir Salir y desconectar.", ToolTipIcon.Info);
        }
    }
    private void RestoreWindow()
    {
        if (closing || IsDisposed) return;
        WindowState = restoredWindowState; Show(); Activate();
        if (tray != null) tray.Visible = studio.CloseToTray || studio.MinimizeToTray;
    }
    private void ExitApplication()
    {
        if (closing || IsDisposed) return;
        explicitExitRequested = true;
        Close();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WindowsSingleInstance.RestoreMessage)
        {
            RestoreWindow(); message.Result = 0;
            return;
        }
        if (message.Msg == WindowsShortcuts.Message && studioInitialized && studio.ShortcutsEnabled && session != null)
        {
            switch (message.WParam.ToInt32())
            {
                case WindowsShortcuts.MicId:
                    if (!studio.PushToTalk) SetFlags(Flags ^ Protocol.MicFlag);
                    break;
                case WindowsShortcuts.DesktopId: SetFlags(Flags ^ Protocol.DesktopFlag); break;
                case WindowsShortcuts.PauseId: SetFlags(0); wasTalkHeld = false; talkSuppressedUntilRelease = true; break;
            }
            PublishWebState();
        }
        base.WndProc(ref message);
    }
    private void UpdatePushToTalk()
    {
        bool keysHeld = WindowsShortcuts.PushToTalkHeld;
        if (!keysHeld) talkSuppressedUntilRelease = false;
        bool held = studio.PushToTalk && studio.ShortcutsEnabled && session != null && keysHeld && !talkSuppressedUntilRelease;
        if (held == wasTalkHeld) return;
        wasTalkHeld = held;
        if (session == null) return;
        SetFlags(held ? Flags | Protocol.MicFlag : Flags & ~Protocol.MicFlag);
        PublishWebState();
    }

    private void StudioTick()
    {
        if (closing || studioDisposed) return;
        ResumeRememberedServerIfReady();
        int effective = session?.State.Effective ?? 0;
        if (session == null || effective != 0) idleSince = 0;
        else
        {
            if (idleSince == 0) idleSince = Environment.TickCount64;
            if (studio.IdleTimeoutMinutes > 0 && Environment.TickCount64 - idleSince >= studio.IdleTimeoutMinutes * 60000L)
            {
                disconnectReason = "Sesión cerrada por inactividad. El audio estaba pausado.";
                StopRememberedSession();
                stopping = true; session.Stop(); idleSince = 0;
            }
        }
        if (recording?.IsActive == true)
        {
            int required = recordingDirection switch { "desktop" => 2, "mic" => 1, _ => 3 };
            if ((effective & required) != required) _ = recording.StopAsync();
        }
        if (tray != null) tray.Text = recording?.IsActive == true ? "OscumaAudio Share · Grabando WAV"
            : effective == 0 ? "OscumaAudio Share · Audio pausado" : "OscumaAudio Share · Audio activo";
        PublishWebState();
    }

    private StudioPreferences CurrentStudio() => studio with
    {
        Port = (int)port.Value,
        DesktopPercent = levels.DesktopPercent, MonitorPercent = levels.MonitorPercent,
        CaptureDeviceId = (capture.SelectedItem as Endpoint)?.Id,
        CaptureScope = studio.CaptureScope == "application" ? "application" : excludeSelf.Checked ? "system" : "endpoint",
        MonitorDeviceId = (monitorDevice.SelectedItem as Endpoint)?.Id,
        MicrophoneMode = SelectedMicrophoneMode == MicrophoneDestinationMode.ExistingDevice ? "existing" : "integrated",
        ExistingDeviceId = wantedExistingDeviceId, ExistingMicrophoneId = wantedExistingMicrophoneId,
        ExcludeOwnAudio = excludeSelf.Checked,
        ConnectionMode = connection.ModeId,
        StartWithWindows = WindowsStartup.IsEnabled
    };

    private void PublishWebState()
    {
        if (!webReady || web?.CoreWebView2 == null || closing || studioDisposed) return;
        var selected = CurrentStudio();
        var settings = JsonSerializer.SerializeToNode(selected, StudioPreferences.Json)!.AsObject();
        settings.Remove("schemaVersion"); settings.Remove("captureRouteRevision"); settings.Remove("existingDeviceId");
        settings["monitorEnabled"] = monitor.Checked;
        settings["captureProcessId"] = selectedApplication?.Id ?? "";
        var payload = new
        {
            type = "state",
            state = new
            {
                platform = "windows", version = "0.1.0-alpha.13", status = state.Text,
                running = session != null || starting, connected = session?.IsConnected ?? false,
                localFlags = Flags, activeFlags = session?.State.Effective ?? 0,
                pairCode = session?.EnhancedPairCode ?? "", legacyPairCode = session?.PairCode ?? "",
                pairing = new { remembered = rememberedStored, resumeOnOpen = rememberedSession?.ResumeOnOpen ?? false,
                    savedFlags = rememberedSession?.SavedFlags ?? 0 },
                settings, connection = connection.WebSnapshot,
                devices = new { capture = EndpointList(capture), monitor = EndpointList(monitorDevice),
                    microphone = microphoneDestinations.Select(x => new { id = x.Id, name = x.Name }).ToArray(),
                    applications = applications.Select(x => new { id = x.Id, name = x.Name }).ToArray() },
                stats = session?.Statistics,
                activeQuality = session?.ActiveDesktopQuality,
                opusNegotiated = session?.OpusNegotiated ?? false,
                qualityInfo = QualityDescription(selected.DesktopQuality),
                recording = recording?.Snapshot,
                capabilities = new
                {
                    desktopDsp = true, micDsp = false, deviceRouting = true,
                    canSendDesktop = send.Enabled, canReceiveMic = mic.Enabled, canDuplex = both.Enabled,
                    canStart = start.Enabled, canChangeRoutes = CanChangeRoutes,
                    canChangeMicRoute = CanChangeMicRoute, canChangeCaptureRoute = CanChangeCaptureRoute,
                    canInstallMicrophone = install.Enabled, excludeOwnAudio = ProcessLoopbackCapture.IsSupported,
                    systemTray = true, startup = true, globalShortcuts = true, pushToTalk = true,
                    recording = true, recordingExport = false, importExport = true, profiles = true, themes = true,
                    codec = "PCM16 / Opus", sampleRate = 48000, microphoneChannels = 1, desktopChannels = 2,
                    transport = "TCP + TLS", variableFormat = false, adaptiveBuffer = false,
                    opus = true, flac = false, perApplicationCapture = ProcessLoopbackCapture.IsSupported,
                    discovery = false, qrPairing = true, multipleDevices = false,
                    reasons = new
                    {
                        micDsp = "Configura el procesamiento del micrófono en Android; el teléfono procesa su señal antes de enviarla.",
                        variableFormat = "La sesión usa PCM16 a 48 kHz. Los formatos negociables requieren una ampliación del protocolo.",
                        runtime = "Interfaz local HTML/CSS con Microsoft Edge WebView2."
                    }
                },
                microphoneStatus = microphoneStatus.Text, routeStatus = route.Text,
                notice = studioProblem,
                shortcuts = new[]
                {
                    new { action = "Micrófono", keys = "Ctrl + Alt + M" },
                    new { action = "Audio del PC", keys = "Ctrl + Alt + A" },
                    new { action = "Pausar todo", keys = "Ctrl + Alt + P" },
                    new { action = "Mantener para hablar", keys = "Ctrl + Alt + Espacio" }
                }
            }
        };
        SendWeb(payload);
    }
    private static object[] EndpointList(ComboBox combo) => combo.Items.OfType<Endpoint>()
        .Where(x => x.Id.Length > 0).Select(x => (object)new { id = x.Id, name = x.Name }).ToArray();
    private string QualityDescription(AudioQualitySettings selected)
    {
        static string Describe(AudioQualitySettings value) => value.Codec == "opus"
            ? $"Opus · {value.BitrateKbps} kb/s · bloques de {value.FrameMs} ms"
            : "PCM16 · 48 kHz · estéreo";
        string description = "Configurado: " + Describe(selected) + ".";
        if (session?.ActiveDesktopQuality is { } active)
            description += " En uso: " + Describe(active) + "." + (active != selected ? " Pausa y reactiva el audio del PC para aplicar el cambio." : "");
        else description += " Se aplica al activar el audio del PC.";
        if (session?.IsConnected == true && !session.OpusNegotiated && selected.Codec == "opus")
            description += " Vuelve a conectar con el código nuevo para usar Opus, o selecciona PCM para esta sesión compatible.";
        return description;
    }
    private void SendWeb(object value)
    {
        if (!webReady || web?.CoreWebView2 == null || closing || studioDisposed) return;
        try { web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(value, StudioPreferences.Json)); }
        catch (InvalidOperationException) { webReady = false; }
    }

    private async Task HandleWebMessage(string json)
    {
        string? id = null;
        try
        {
            if (json.Length > 131072) throw new InvalidDataException("Solicitud demasiado grande.");
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var request = document.RootElement;
            if (request.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Solicitud inválida.");
            id = request.GetProperty("id").GetString();
            if (string.IsNullOrEmpty(id) || id.Length > 128) throw new InvalidDataException("Identificador de solicitud inválido.");
            string action = request.GetProperty("action").GetString() ?? "";
            var payload = request.TryGetProperty("payload", out var data) ? data : default;
            object? result = null;
            switch (action)
            {
                case "getState": break;
                case "connect":
                    if (!start.Enabled || session != null || starting) throw new InvalidOperationException("Prepara el enlace y espera a que termine la operación actual.");
                    // ToggleSession owns its lifetime; awaiting it would keep this command open until disconnection.
                    _ = ToggleSession(); break;
                case "disconnect":
                    StopRememberedSession();
                    talkSuppressedUntilRelease = true; SetFlags(0); stopping = session != null; session?.Stop();
                    if (recording != null) await recording.StopAsync();
                    break;
                case "forgetPairing": ForgetRememberedPairing(); break;
                case "setFlags":
                    int flags = payload.GetProperty("flags").GetInt32();
                    if (flags is < 0 or > 3) throw new InvalidDataException("Máscara de audio inválida.");
                    if (session == null) throw new InvalidOperationException("Inicia la conexión antes de activar el audio.");
                    if (flags == 0) talkSuppressedUntilRelease = true;
                    Routing.ValidateFlags(flags);
                    if (!SetFlags(flags)) throw new InvalidOperationException(state.Text);
                    break;
                case "updateSettings": await UpdateStudioSettings(payload.GetProperty("patch")); break;
                case "applyProfile":
                    await ApplyStudio(CurrentStudio().WithProfile(payload.GetProperty("name").GetString() ?? ""), persist: true); break;
                case "exportSettings": result = new { json = CurrentStudio().Export() }; break;
                case "saveSettingsFile":
                    using (var save = new SaveFileDialog { Title = "Guardar perfil de OscumaAudio Share", Filter = "Perfil JSON (*.json)|*.json",
                        DefaultExt = "json", FileName = "OscumaAudioShare-perfil.json", AddExtension = true, OverwritePrompt = true })
                    {
                        if (save.ShowDialog(this) == DialogResult.OK)
                        { File.WriteAllText(save.FileName, CurrentStudio().Export(), new System.Text.UTF8Encoding(false)); result = new { saved = true }; }
                        else result = new { saved = false };
                    }
                    break;
                case "chooseSettingsFile":
                    using (var choose = new OpenFileDialog { Title = "Abrir perfil de OscumaAudio Share", Filter = "Perfil JSON (*.json)|*.json", CheckFileExists = true })
                    {
                        if (choose.ShowDialog(this) == DialogResult.OK)
                        {
                            using var input = new FileStream(choose.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
                            if (input.Length > 65536) throw new InvalidDataException("El perfil supera los 64 KB.");
                            using var reader = new StreamReader(input, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                            string profileJson = await reader.ReadToEndAsync();
                            await ApplyStudio(CurrentStudio().Import(profileJson), persist: true);
                            studioProblem = "Perfil importado desde el archivo. No se activó ninguna dirección de audio.";
                            result = new { imported = true };
                        }
                        else result = new { cancelled = true };
                    }
                    break;
                case "importSettings":
                    await ApplyStudio(CurrentStudio().Import(payload.GetProperty("json").GetString() ?? ""), persist: true);
                    studioProblem = "Perfil importado. Las direcciones de audio conservan su estado y no se activó ningún permiso.";
                    break;
                case "refreshDevices":
                    if (!refresh.Enabled) throw new InvalidOperationException("Detén la sesión antes de actualizar los dispositivos.");
                    SetFlags(0); LoadDevices(); await ProbeMicrophone(); await RefreshApplications(); ScheduleSave(); break;
                case "refreshApplications":
                    if (!CanChangeCaptureRoute) throw new InvalidOperationException("Pausa el audio del PC antes de cambiar de aplicación.");
                    await RefreshApplications(); break;
                case "installMicrophone":
                    if (!install.Enabled) throw new InvalidOperationException("No hay un paquete de controlador firmado disponible para instalar.");
                    await InstallMicrophone(); break;
                case "copyPairCode":
                    string code = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("legacy", out var legacy) && legacy.GetBoolean()
                        ? session?.PairCode ?? "" : session?.EnhancedPairCode ?? "";
                    if (code.Length == 0) throw new InvalidOperationException("Inicia el servidor para crear un código.");
                    Clipboard.SetText(code); break;
                case "showLicenses": result = new { text = ReadLicenses() }; break;
                case "showNativeInterface": ShowNativeInterface("Interfaz nativa seleccionada."); break;
                case "startRecording":
                    recordingDirection = payload.GetProperty("direction").GetString() ?? "desktop";
                    int required = recordingDirection switch { "desktop" => 2, "mic" => 1, "both" => 3, _ => throw new ArgumentException("Dirección de grabación desconocida.") };
                    if (recording == null || ((session?.State.Effective ?? 0) & required) != required)
                        throw new InvalidOperationException("Activa la dirección de audio en ambos equipos antes de grabar.");
                    using (var folder = new FolderBrowserDialog { Description = "Elige dónde guardar la grabación WAV", UseDescriptionForTitle = true })
                    {
                        if (folder.ShowDialog(this) == DialogResult.OK) recording.Start(folder.SelectedPath, recordingDirection);
                    }
                    break;
                case "stopRecording": if (recording != null) await recording.StopAsync(); break;
                case "exportRecording":
                    throw new InvalidOperationException("Los WAV se guardan directamente en la carpeta que elegiste al iniciar la grabación.");
                default:
                    if (!action.StartsWith("connection.", StringComparison.Ordinal)) throw new InvalidDataException("Acción desconocida.");
                    string? value = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("value", out var item) ? item.GetString() : null;
                    await connection.ExecuteWebAction(action, value);
                    studio = CurrentStudio(); studioFile.Save(studio);
                    break;
            }
            SendWeb(new { type = "result", id, ok = true, data = result });
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Security.Cryptography.CryptographicException or KeyNotFoundException or FormatException or OverflowException or System.Runtime.InteropServices.ExternalException)
        {
            studioProblem = e.Message;
            if (id != null) SendWeb(new { type = "result", id, ok = false, error = e.Message });
        }
        PublishWebState();
    }

    private async Task UpdateStudioSettings(JsonElement patch)
    {
        // Monitor enablement remains session-only and is deliberately absent in profile files.
        if (patch.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Se esperaba un objeto de ajustes.");
        var edited = JsonNode.Parse(patch.GetRawText())!.AsObject();
        if (edited.ContainsKey("existingDeviceId"))
            throw new InvalidDataException("Selecciona una entrada de micrófono; su ruta de audio se resuelve automáticamente.");
        // A cleared capture selection must not migrate back from its old render ID.
        if (edited.ContainsKey("existingMicrophoneId")) edited["existingDeviceId"] = null;
        bool? monitorValue = null;
        if (edited.Remove("monitorEnabled", out var value)) monitorValue = value?.GetValue<bool>() ?? false;
        CaptureApplication? nextApplication = selectedApplication;
        bool processEdited = edited.Remove("captureProcessId", out var processValue);
        if (processEdited)
        {
            if (!CanChangeCaptureRoute)
                throw new InvalidOperationException("Pausa el audio del PC y espera antes de elegir otra aplicación.");
            string key = processValue?.GetValue<string>() ?? "";
            nextApplication = key.Length == 0 ? null : applications.FirstOrDefault(x => x.Id == key)
                ?? throw new InvalidDataException("La aplicación ya no está disponible. Actualiza la lista.");
            if (nextApplication != null) using (ApplicationCapture.OpenVerified(nextApplication.ProcessId, nextApplication.StartTicks)) { }
        }
        if (edited.ContainsKey("captureScope"))
            edited["excludeOwnAudio"] = edited["captureScope"]?.GetValue<string>() != "endpoint";
        else if (edited.ContainsKey("excludeOwnAudio"))
            edited["captureScope"] = edited["excludeOwnAudio"]!.GetValue<bool>() ? "system" : "endpoint";
        if (edited.TryGetPropertyValue("shortcutsEnabled", out var shortcutsValue) && shortcutsValue?.GetValue<bool>() == false)
            edited["pushToTalk"] = false;
        var normalizedPatch = JsonSerializer.SerializeToElement(edited, StudioPreferences.Json);
        var next = CurrentStudio().Patch(normalizedPatch);
        if (edited.ContainsKey("desktop") || edited.ContainsKey("desktopQuality") || edited.ContainsKey("desktopPercent")) next = next with { Profile = "custom" };
        await ApplyStudio(next, persist: true, nextApplication, monitorValue ?? monitor.Checked);
    }

    private Task ApplyStudio(StudioPreferences next, bool persist)
        => ApplyStudio(next, persist, selectedApplication, monitor.Checked);

    private async Task ApplyStudio(StudioPreferences next, bool persist, CaptureApplication? nextApplication, bool nextMonitor)
    {
        next = next with { ExcludeOwnAudio = next.CaptureScope != "endpoint" };
        next.Validate();
        var input = MicrophoneDestinations.ResolveSelection(microphoneDestinations,
            next.ExistingMicrophoneId, next.ExistingDeviceId);
        if (input != null) next = next with { ExistingMicrophoneId = input.Id, ExistingDeviceId = input.RenderDeviceId };
        var previous = CurrentStudio();
        bool connectionChanged = next.Port != previous.Port || next.ConnectionMode != previous.ConnectionMode;
        if (connectionChanged && !CanChangeRoutes)
            throw new InvalidOperationException("Desconecta la sesión y espera antes de cambiar el puerto o el tipo de conexión.");
        if ((next.ExcludeOwnAudio || next.CaptureScope != "endpoint") && !ProcessLoopbackCapture.IsSupported)
            throw new InvalidOperationException("Esta versión de Windows no admite excluir el audio de la propia aplicación.");
        ValidateEndpointChange(capture, previous.CaptureDeviceId, next.CaptureDeviceId);
        ValidateEndpointChange(monitorDevice, previous.MonitorDeviceId, next.MonitorDeviceId);
        if (!string.Equals(previous.ExistingMicrophoneId, next.ExistingMicrophoneId, StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrEmpty(next.ExistingMicrophoneId) && input == null)
            throw new InvalidDataException("La entrada de micrófono del perfil no está disponible. Actualiza los dispositivos y selecciona una entrada.");
        var nextRouting = StudioRouting(next, nextApplication, nextMonitor);
        var previousRouting = Routing;
        bool routesChanged = RoutingChangePolicy.CaptureChanged(previousRouting, nextRouting) ||
            RoutingChangePolicy.MicrophoneChanged(previousRouting, nextRouting);
        RoutingChangePolicy.Validate(previousRouting, nextRouting, RoutingLocalFlags, RoutesBusy);
        if (RoutingChangePolicy.CaptureChanged(previousRouting, nextRouting) && nextRouting.CaptureApplication && nextApplication != null)
            using (ApplicationCapture.OpenVerified(nextApplication.ProcessId, nextApplication.StartTicks)) { }
        if (next.PushToTalk && !next.ShortcutsEnabled) throw new InvalidOperationException("Activa los atajos globales para usar Pulsar para hablar.");
        if (previous.ShortcutsEnabled != next.ShortcutsEnabled)
        {
            shortcuts?.SetEnabled(next.ShortcutsEnabled);
            if (next.ShortcutsEnabled && shortcuts == null) throw new InvalidOperationException("La ventana todavía está iniciándose.");
        }
        try { if (previous.StartWithWindows != next.StartWithWindows) WindowsStartup.SetEnabled(next.StartWithWindows); }
        catch { shortcuts?.SetEnabled(previous.ShortcutsEnabled); throw; }
        bool wasUpdating = updating; updating = true;
        try
        {
            studio = next; processing.Desktop = next.Desktop; Volatile.Write(ref desktopQuality, next.DesktopQuality);
            port.Value = next.Port;
            desktopLevel.Value = next.DesktopPercent; monitorLevel.Value = next.MonitorPercent;
            microphoneMode.SelectedIndex = next.MicrophoneMode == "existing" ? 1 : 0;
            excludeSelf.Checked = next.CaptureScope != "endpoint";
            TrySelectEndpoint(capture, next.CaptureDeviceId); TrySelectEndpoint(monitorDevice, next.MonitorDeviceId);
            RestoreExistingMicrophone(next.ExistingMicrophoneId, next.ExistingDeviceId);
            selectedApplication = nextApplication; monitor.Checked = nextMonitor;
            if (session != null) Volatile.Write(ref sessionRouting, nextRouting);
        }
        finally { updating = wasUpdating; }
        studioProblem = null;
        LevelsChanged(); UpdateRouting();
        // Changing a destination while its channel is paused revokes any
        // saved-but-unavailable permission before a future automatic restart.
        if (routesChanged) RememberChannelChoice();
        if (next.ConnectionMode != previous.ConnectionMode) await connection.ExecuteWebAction("connection.mode", next.ConnectionMode);
        if (next.PushToTalk != previous.PushToTalk) { wasTalkHeld = false; talkSuppressedUntilRelease = true; SetFlags(Flags & ~Protocol.MicFlag); }
        if (!next.CloseToTray && !next.MinimizeToTray && !Visible) RestoreWindow();
        if (tray != null) tray.Visible = next.CloseToTray || next.MinimizeToTray || !Visible;
        UpdateRouting(); ScheduleSave(); connection.PortChanged();
        if (persist) studioFile.Save(CurrentStudio());
    }

    private AudioRoutingOptions StudioRouting(StudioPreferences selected, CaptureApplication? application, bool listen)
        => new(AvailableEndpoint(capture, selected.CaptureDeviceId), selected.CaptureScope != "endpoint",
            microphone.Compatible ? microphone.DevicePath : null, listen,
            AvailableEndpoint(monitorDevice, selected.MonitorDeviceId),
            selected.MicrophoneMode == "existing" ? MicrophoneDestinationMode.ExistingDevice : MicrophoneDestinationMode.Integrated,
            FindExistingMicrophone(selected.ExistingMicrophoneId)?.RenderDeviceId, application?.ProcessId, application?.StartTicks,
            selected.CaptureScope == "application", FindExistingMicrophone(selected.ExistingMicrophoneId)?.Id);

    private static string? AvailableEndpoint(ComboBox selector, string? requested)
        => string.IsNullOrEmpty(requested) ? null : selector.Items.OfType<Endpoint>()
            .FirstOrDefault(x => string.Equals(x.Id, requested, StringComparison.OrdinalIgnoreCase))?.Id;

    private static void ValidateEndpointChange(ComboBox selector, string? previous, string? next)
    {
        if (previous == next || string.IsNullOrEmpty(next)) return;
        if (!selector.Items.OfType<Endpoint>().Any(x => x.Id == next))
            throw new InvalidDataException("El dispositivo del perfil no está disponible. Actualiza la lista y selecciónalo antes de aplicar ese ajuste.");
    }
    private async Task RefreshApplications()
    {
        try
        {
            var found = await Task.Run(ApplicationCapture.List);
            if (closing || studioDisposed) return;
            applications = found;
            if (CanChangeCaptureRoute && selectedApplication != null && !found.Any(x => x.Id == selectedApplication.Id))
            { selectedApplication = null; RoutingChanged(); }
            UpdateRouting(); PublishWebState();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        { studioProblem = "No se pudo actualizar la lista de aplicaciones: " + e.Message; }
    }
    private static void TrySelectEndpoint(ComboBox selector, string? id)
    {
        selector.SelectedIndex = StudioControlPolicy.EndpointIndex(
            selector.Items.OfType<Endpoint>().Select(endpoint => endpoint.Id), id);
    }
    private static string ReadLicenses()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "docs", "licenses");
        string ownLicense = Path.Combine(AppContext.BaseDirectory, "LICENSE");
        return (File.Exists(ownLicense) ? "OscumaAudio Share · MIT\n\n" + File.ReadAllText(ownLicense) + "\n\n" : "") +
            string.Join("\n\n", new[] { "AudioShare-NOTICE.txt", "AudioShare-Apache-2.0.txt", "NAudio-WDL-LICENSE.txt", "WebView2-LICENSE.txt", "WebView2-NOTICE.txt", "Concentus-LICENSE.txt", "QRCode-LICENSE.txt" }
            .Where(name => File.Exists(Path.Combine(root, name))).Select(name => name + "\n\n" + File.ReadAllText(Path.Combine(root, name))));
    }
}
