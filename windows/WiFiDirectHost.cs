using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFiDirect;
using Windows.Foundation;

namespace OscumaAudioShare;

internal sealed record WiFiDirectPeer(string Name, string LocalAddress, string RemoteAddress);
internal sealed record WiFiDirectHostState(bool IsActive, bool IsStarting, string Message,
    string DeviceName, IReadOnlyList<WiFiDirectPeer> Peers);

// Only owns the Wi-Fi Direct group created by this instance. Audio and TLS stay
// in ServerSession. Public calls and published state run on the WinForms thread.
internal sealed class WiFiDirectHost(Func<string, Task<bool>> confirmPeer) : IDisposable
{
    private sealed class Run
    {
        public readonly SynchronizationContext Context;
        public readonly CancellationTokenSource Cancellation = new();
        public readonly CancellationToken Token;
        public readonly ConcurrentDictionary<WiFiDirectConnectionRequest, byte> QueuedRequests = new();
        public readonly TaskCompletionSource<bool> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public WiFiDirectAdvertisementPublisher? Publisher;
        public WiFiDirectConnectionListener? Listener;
        public WiFiDirectDevice? Device;
        public WiFiDirectConnectionRequest? Request;
        public IAsyncInfo? PendingOperation;
        public TypedEventHandler<WiFiDirectAdvertisementPublisher, WiFiDirectAdvertisementPublisherStatusChangedEventArgs>? StatusHandler;
        public TypedEventHandler<WiFiDirectConnectionListener, WiFiDirectConnectionRequestedEventArgs>? RequestHandler;
        public TypedEventHandler<WiFiDirectDevice, object>? DeviceHandler;
        public bool ConnectionPending;
        public int Closed;
        public Run(SynchronizationContext context) { Context = context; Token = Cancellation.Token; }
    }

    private Run? current;
    private bool disposed;
    public event Action<WiFiDirectHostState>? StateChanged;
    public WiFiDirectHostState State { get; private set; } = new(false, false,
        "Wi-Fi Direct apagado.", Environment.MachineName, Array.Empty<WiFiDirectPeer>());

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (current != null) throw new InvalidOperationException("Wi-Fi Direct ya está iniciado.");
        var context = SynchronizationContext.Current ?? throw new InvalidOperationException(
            "Inicia Wi-Fi Direct desde la ventana de la aplicación.");
        var run = new Run(context);
        current = run;
        Publish(true, true, "Preparando Wi-Fi Direct…");
        using var registration = cancellationToken.Register(() => Post(run, () =>
        {
            if (IsCurrent(run)) Stop();
        }));
        try
        {
            var listener = run.Listener = new WiFiDirectConnectionListener();
            run.RequestHandler = (sender, args) =>
            {
                // Obtain the request in the event callback, then hold it while
                // the UI makes the decision; disposing rejects an unaccepted peer.
                WiFiDirectConnectionRequest request;
                try { request = args.GetConnectionRequest(); }
                catch (Exception error) { Post(run, () => ReportConnectionError(run, error)); return; }
                run.QueuedRequests.TryAdd(request, 0);
                if (Volatile.Read(ref run.Closed) != 0 || !Post(run, () =>
                {
                    if (run.QueuedRequests.TryRemove(request, out _)) BeginRequest(run, request);
                })) RejectQueued(run, request);
            };
            listener.ConnectionRequested += run.RequestHandler;
            var publisher = run.Publisher = new WiFiDirectAdvertisementPublisher();
            publisher.Advertisement.IsAutonomousGroupOwnerEnabled = true;
            publisher.Advertisement.LegacySettings.IsEnabled = false;
            publisher.Advertisement.ListenStateDiscoverability = WiFiDirectAdvertisementListenStateDiscoverability.Normal;
            publisher.Advertisement.SupportedConfigurationMethods.Clear();
            publisher.Advertisement.SupportedConfigurationMethods.Add(WiFiDirectConfigurationMethod.PushButton);
            run.StatusHandler = (_, args) =>
            {
                var status = args.Status;
                var error = args.Error;
                Post(run, () => PublisherChanged(run, status, error));
            };
            publisher.StatusChanged += run.StatusHandler;
            publisher.Start();
            // The Started event can arrive after Start returns. Treat only the
            // native Started state as success, never a successful method call.
            if (publisher.Status == WiFiDirectAdvertisementPublisherStatus.Started)
                PublisherChanged(run, publisher.Status, WiFiDirectError.Success);
            await run.Started.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }
        catch (Exception error)
        {
            if (IsCurrent(run))
            {
                Cleanup(run);
                Publish(false, false, error is OperationCanceledException
                    ? "Wi-Fi Direct cancelado." : "No se pudo iniciar Wi-Fi Direct. " + Explain(error));
            }
            throw;
        }
    }

    public void Stop()
    {
        var run = current;
        if (run != null) Cleanup(run);
        Publish(false, false, "Wi-Fi Direct apagado.");
    }

    private bool IsCurrent(Run run) => ReferenceEquals(current, run) && Volatile.Read(ref run.Closed) == 0;
    private static bool Post(Run run, Action action)
    {
        if (Volatile.Read(ref run.Closed) != 0) return false;
        try { run.Context.Post(_ => action(), null); return true; }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.InvalidAsynchronousStateException)
        { return false; }
    }
    private static void RejectQueued(Run run, WiFiDirectConnectionRequest request)
    { if (run.QueuedRequests.TryRemove(request, out _)) Try(request.Dispose); }

    private void PublisherChanged(Run run, WiFiDirectAdvertisementPublisherStatus status, WiFiDirectError error)
    {
        if (!IsCurrent(run)) return;
        if (status == WiFiDirectAdvertisementPublisherStatus.Started)
        {
            run.Started.TrySetResult(true);
            if (run.Device == null && !run.ConnectionPending)
                Publish(true, false, "Wi-Fi Direct disponible. Busca este PC desde Android.");
        }
        else if (status is WiFiDirectAdvertisementPublisherStatus.Aborted or WiFiDirectAdvertisementPublisherStatus.Stopped)
        {
            string reason = error switch
            {
                WiFiDirectError.RadioNotAvailable => "Activa Wi-Fi y comprueba que el adaptador permita Wi-Fi Direct.",
                WiFiDirectError.ResourceInUse => "El adaptador está ocupado. Desactiva la zona con cobertura móvil de Windows e inténtalo de nuevo.",
                _ => "Windows detuvo el anuncio Wi-Fi Direct. Revisa el adaptador o vuelve a intentarlo."
            };
            run.Started.TrySetException(new IOException(reason));
            Cleanup(run);
            Publish(false, false, reason);
        }
    }

    private async void BeginRequest(Run run, WiFiDirectConnectionRequest request)
    {
        if (!IsCurrent(run) || run.Device != null || run.ConnectionPending)
        { Try(request.Dispose); return; }
        run.ConnectionPending = true;
        run.Request = request;
        WiFiDirectDevice? connected = null;
        bool accepted = false;
        try
        {
            string name = CleanName(request.DeviceInformation.Name);
            Publish(true, false, "Solicitud de conexión de " + name + ".");
            if (!await confirmPeer(name) || !IsCurrent(run)) return;
            Publish(true, false, "Conectando con " + name + "…");
            var parameters = new WiFiDirectConnectionParameters { GroupOwnerIntent = 15 };
            parameters.PreferenceOrderedConfigurationMethods.Add(WiFiDirectConfigurationMethod.PushButton);
            if (!request.DeviceInformation.Pairing.IsPaired)
            {
                var custom = request.DeviceInformation.Pairing.Custom;
                // The user already confirmed this one request above. PBC maps
                // to ConfirmOnly; a PIN ceremony is not silently substituted.
                int allowPairing = 1;
                TypedEventHandler<DeviceInformationCustomPairing, DevicePairingRequestedEventArgs> pairingHandler = (_, args) =>
                {
                    if (Volatile.Read(ref run.Closed) == 0 && Volatile.Read(ref allowPairing) != 0 &&
                        args.PairingKind == DevicePairingKinds.ConfirmOnly)
                        args.Accept();
                };
                custom.PairingRequested += pairingHandler;
                try
                {
                    var kinds = WiFiDirectConnectionParameters.GetDevicePairingKinds(WiFiDirectConfigurationMethod.PushButton);
                    var pairing = await Complete(run, custom.PairAsync(kinds, DevicePairingProtectionLevel.Default, parameters));
                    if (pairing.Status is not (DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired))
                        throw new IOException("Windows no completó el emparejamiento Wi-Fi Direct (" + pairing.Status + ").");
                }
                finally { Interlocked.Exchange(ref allowPairing, 0); custom.PairingRequested -= pairingHandler; }
            }
            if (!IsCurrent(run)) return;
            // FromIdAsync is invoked on the UI thread, as required by the
            // Microsoft Wi-Fi Direct advertiser sample. Await retains that context.
            connected = await Complete(run, WiFiDirectDevice.FromIdAsync(request.DeviceInformation.Id, parameters));
            if (connected == null) throw new IOException("Windows no abrió el enlace Wi-Fi Direct.");
            if (!IsCurrent(run)) return;
            var pair = connected.GetConnectionEndpointPairs().FirstOrDefault(p =>
                IsV4(p.LocalHostName?.CanonicalName) && IsV4(p.RemoteHostName?.CanonicalName));
            if (pair == null) throw new IOException("El enlace no recibió direcciones IPv4 utilizables.");
            if (connected.ConnectionStatus != WiFiDirectConnectionStatus.Connected)
                throw new IOException("El dispositivo se desconectó antes de terminar el enlace.");
            run.DeviceHandler = (device, _) => Post(run, () => DeviceChanged(run, device));
            connected.ConnectionStatusChanged += run.DeviceHandler;
            run.Device = connected;
            var peer = new WiFiDirectPeer(name, pair.LocalHostName.CanonicalName, pair.RemoteHostName.CanonicalName);
            accepted = true;
            connected = null; // ownership now belongs to Run, until disconnect/Stop.
            Publish(true, false, "Wi-Fi Direct conectado. Ya puedes iniciar el servidor de audio.", peer);
            // Observe a disconnect that raced the event subscription.
            DeviceChanged(run, run.Device);
        }
        catch (Exception error)
        {
            if (IsCurrent(run)) ReportConnectionError(run, error);
        }
        finally
        {
            if (connected != null)
            {
                if (run.DeviceHandler != null) Try(() => connected.ConnectionStatusChanged -= run.DeviceHandler);
                if (ReferenceEquals(run.Device, connected)) run.Device = null;
                Try(connected.Dispose);
            }
            // The accepted WiFiDirectDevice owns the live connection. Dispose
            // the request too: IClosable releases its unmanaged request state,
            // including on success, without disposing that separate device.
            if (ReferenceEquals(run.Request, request)) Try(() => request.Dispose());
            if (ReferenceEquals(run.Request, request)) run.Request = null;
            run.ConnectionPending = false;
            // A rejected/failed request must leave the current group available
            // for another attempt, without resurrecting a stopped generation.
            if (IsCurrent(run) && !accepted && run.Device == null && State.Peers.Count == 0 &&
                State.Message.StartsWith("Solicitud de conexión", StringComparison.Ordinal))
                Publish(true, false, "Solicitud rechazada. Wi-Fi Direct sigue disponible.");
        }
    }

    private static async Task<T> Complete<T>(Run run, IAsyncOperation<T> operation)
    {
        run.PendingOperation = operation;
        try
        {
            if (Volatile.Read(ref run.Closed) != 0) operation.Cancel();
            return await operation.AsTask(run.Token);
        }
        finally
        {
            if (ReferenceEquals(run.PendingOperation, operation)) run.PendingOperation = null;
            Try(() => { if (operation.Status != AsyncStatus.Started) operation.Close(); });
        }
    }

    private void DeviceChanged(Run run, WiFiDirectDevice device)
    {
        if (!IsCurrent(run) || !ReferenceEquals(run.Device, device)) return;
        try
        {
            if (device.ConnectionStatus == WiFiDirectConnectionStatus.Connected) return;
        }
        catch { /* A native closed device is also a lost link. */ }
        if (run.DeviceHandler != null) Try(() => device.ConnectionStatusChanged -= run.DeviceHandler);
        run.DeviceHandler = null; run.Device = null;
        Try(device.Dispose);
        Publish(true, false, "El teléfono se desconectó. Wi-Fi Direct sigue disponible.");
    }

    private void ReportConnectionError(Run run, Exception error)
    {
        if (IsCurrent(run)) Publish(true, false, "No se pudo conectar el teléfono. " + Explain(error), State.Peers.ToArray());
    }

    private void Cleanup(Run run)
    {
        if (Interlocked.Exchange(ref run.Closed, 1) != 0) return;
        if (ReferenceEquals(current, run)) current = null;
        run.Started.TrySetCanceled();
        Try(run.Cancellation.Cancel);
        if (run.PendingOperation != null) Try(run.PendingOperation.Cancel);
        foreach (var request in run.QueuedRequests.Keys) RejectQueued(run, request);
        if (run.Request != null) Try(run.Request.Dispose);
        run.Request = null;
        if (run.Device != null)
        {
            var device = run.Device;
            if (run.DeviceHandler != null) Try(() => device.ConnectionStatusChanged -= run.DeviceHandler);
            Try(device.Dispose); run.Device = null;
        }
        if (run.Listener != null && run.RequestHandler != null)
            Try(() => run.Listener.ConnectionRequested -= run.RequestHandler);
        if (run.Publisher != null)
        {
            if (run.StatusHandler != null) Try(() => run.Publisher.StatusChanged -= run.StatusHandler);
            Try(run.Publisher.Stop);
        }
        run.Listener = null; run.Publisher = null;
        run.Cancellation.Dispose();
    }

    private void Publish(bool active, bool starting, string message, params WiFiDirectPeer[] peers)
    {
        State = new(active, starting, message, Environment.MachineName, Array.AsReadOnly(peers));
        StateChanged?.Invoke(State);
    }

    private static bool IsV4(string? address) => IPAddress.TryParse(address, out var parsed) &&
        parsed.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(parsed) &&
        !parsed.Equals(IPAddress.Any) && !parsed.Equals(IPAddress.Broadcast);
    private static string CleanName(string? name)
    {
        string clean = new((name ?? "").Where(c => !char.IsControl(c) &&
            char.GetUnicodeCategory(c) != UnicodeCategory.Format).Take(80).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "Dispositivo Wi-Fi Direct" : clean;
    }
    private static string Explain(Exception error) => error is TimeoutException
        ? "Windows no respondió a tiempo. Revisa Wi-Fi y vuelve a intentarlo."
        : error.Message;
    private static void Try(Action cleanup) { try { cleanup(); } catch { /* Continue releasing the other owned objects. */ } }
    public void Dispose() { if (disposed) return; disposed = true; Stop(); }
}
