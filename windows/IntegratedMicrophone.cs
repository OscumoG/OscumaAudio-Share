using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OscumaAudioShare;

internal sealed record MicrophoneProbeResult(bool Installed, bool Compatible, string Detail, string? DevicePath);

// El PCM se escribe en el filtro KS de nuestro controlador de captura. No crea
// endpoints de reproducción ni busca dispositivos por un nombre visible.
internal static class IntegratedMicrophone
{
    private static readonly Guid AudioCategory = new("6994ad04-93ef-11d0-a3cc-00a0c9223196");
    private const uint IoctlKsProperty = 0x002F0003;
    private const int ErrorInsufficientBuffer = 122, ErrorNoMoreItems = 259, ErrorInvalidData = 13;
    private const uint RegistryMultiString = 7, HardwareIdProperty = 1;
    private const uint Present = 2, DeviceInterface = 16;
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint ShareRead = 1, ShareWrite = 2, OpenExisting = 3;
    private const int MaxDevicePropertyBytes = 65536;

    public static MicrophoneProbeResult Probe()
    {
        if (!OperatingSystem.IsWindows())
            return new(false, false, "El micrófono integrado requiere Windows.", null);
        List<string> paths;
        try { paths = FindOwnedFilters(); }
        catch (Exception e) when (e is IOException or InvalidDataException or Win32Exception)
        {
            return new(false, false, "No se pudo comprobar el controlador de micrófono: " + e.Message, null);
        }
        if (paths.Count == 0)
            return new(false, false, "El micrófono de OscumaAudio no está instalado o habilitado. Puedes seguir escuchando el PC en el teléfono.", null);

        string? problem = null;
        foreach (string path in paths)
        {
            try
            {
                using var handle = OpenFilter(path);
                MicrophoneDriverInfo info = GetInfo(handle);
                if (!info.Ready)
                {
                    problem = "El controlador de micrófono está instalado, pero todavía no está listo.";
                    continue;
                }
                return new(true, true, info.ProducerActive
                    ? "Micrófono de OscumaAudio compatible; hay una sesión de audio activa."
                    : "Micrófono de OscumaAudio listo: 48 kHz, mono, 16 bits.", path);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or Win32Exception)
            {
                // SysVAD también publica filtros de topología sin esta propiedad.
                // Solo se considera compatible el filtro que responde la ABI completa.
                problem ??= e.Message;
            }
        }
        return new(true, false, "El controlador está presente, pero no se pudo validar el micrófono: " + problem, null);
    }

    public static IAudioPlayback OpenSink(string devicePath)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("El micrófono integrado requiere Windows.");
        if (string.IsNullOrWhiteSpace(devicePath))
            throw new IOException("El micrófono de OscumaAudio no está disponible. Actualiza la lista de dispositivos.");
        // Una ruta procedente de ajustes antiguos o de otro dispositivo nunca basta.
        if (!FindOwnedFilters().Contains(devicePath, StringComparer.OrdinalIgnoreCase))
            throw new IOException("El micrófono de OscumaAudio se desconectó o cambió. Actualiza la lista de dispositivos.");
        SafeFileHandle handle = OpenFilter(devicePath);
        try
        {
            if (!GetInfo(handle).Ready) throw new IOException("El controlador de micrófono todavía no está listo.");
            return new MicrophoneSink(handle);
        }
        catch { handle.Dispose(); throw; }
    }

    private sealed class MicrophoneSink : IAudioPlayback
    {
        private readonly SafeFileHandle handle;
        private readonly ulong token;
        private readonly byte[] session;
        private readonly object gate = new();
        private bool disposed;

        public MicrophoneSink(SafeFileHandle handle)
        {
            this.handle = handle;
            Span<byte> random = stackalloc byte[8];
            do
            {
                RandomNumberGenerator.Fill(random);
                token = BinaryPrimitives.ReadUInt64LittleEndian(random);
            } while (token == 0);
            session = MicrophoneProtocol.Session(token);
            SetProperty(handle, MicrophoneProtocol.Begin, session, "reservar el micrófono");
        }

        public void Write(byte[] pcm)
        {
            ArgumentNullException.ThrowIfNull(pcm);
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                byte[] packet = MicrophoneProtocol.Pcm(token, pcm);
                SetProperty(handle, MicrophoneProtocol.Write, packet, "enviar audio al micrófono");
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                // END vacía el PCM pendiente y deja silencio. El controlador tiene
                // además una concesión de 3 s para cubrir cierres de proceso abruptos.
                try { SetProperty(handle, MicrophoneProtocol.End, session, "detener el micrófono"); }
                finally { handle.Dispose(); }
            }
        }
    }

    private static SafeFileHandle OpenFilter(string path)
    {
        var handle = CreateFile(path, GenericRead | GenericWrite, ShareRead | ShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw DeviceFailure("abrir el micrófono", error);
    }

    private static MicrophoneDriverInfo GetInfo(SafeFileHandle handle)
    {
        byte[] request = MicrophoneProtocol.Property(MicrophoneProtocol.GetInfo);
        byte[] response = new byte[MicrophoneProtocol.InfoBytes];
        if (!DeviceIoControl(handle, IoctlKsProperty, request, (uint)request.Length,
            response, (uint)response.Length, out uint returned, IntPtr.Zero))
            throw DeviceFailure("consultar el controlador de micrófono", Marshal.GetLastWin32Error());
        if (returned != response.Length)
            throw new InvalidDataException("El controlador de micrófono devolvió un tamaño de respuesta incompatible.");
        return MicrophoneProtocol.ParseInfo(response);
    }

    private static void SetProperty(SafeFileHandle handle, uint id, byte[] value, string operation)
    {
        byte[] request = MicrophoneProtocol.Property(id);
        // IOCTL_KS_PROPERTY usa OutputBuffer para Value también en una operación SET.
        if (!DeviceIoControl(handle, IoctlKsProperty, request, (uint)request.Length,
            value, (uint)value.Length, out uint returned, IntPtr.Zero))
            throw DeviceFailure(operation, Marshal.GetLastWin32Error());
        if (returned > value.Length)
            throw new InvalidDataException("El controlador de micrófono devolvió una longitud no válida.");
    }

    private static IOException DeviceFailure(string operation, int error)
    {
        string explanation = error switch
        {
            5 => "Windows denegó el acceso al controlador de micrófono.",
            32 or 170 or 2404 => "Otra sesión está utilizando el micrófono de OscumaAudio.",
            2 or 3 or 21 or 1167 => "El controlador de micrófono no está disponible. Actualiza la lista de dispositivos.",
            _ => new Win32Exception(error).Message
        };
        return new IOException($"No se pudo {operation}: {explanation} (Windows {error}).", new Win32Exception(error));
    }

    private static List<string> FindOwnedFilters()
    {
        Guid category = AudioCategory;
        using var devices = SetupDiGetClassDevs(ref category, null, IntPtr.Zero, Present | DeviceInterface);
        if (devices.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (uint index = 0; ; index++)
        {
            var item = new DeviceInterfaceData { Size = (uint)Marshal.SizeOf<DeviceInterfaceData>() };
            if (!SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref category, index, ref item))
            {
                int error = Marshal.GetLastWin32Error();
                if (error == ErrorNoMoreItems) break;
                throw new Win32Exception(error);
            }
            var device = new DeviceInfoData { Size = (uint)Marshal.SizeOf<DeviceInfoData>() };
            bool queried = SetupDiGetDeviceInterfaceDetail(devices, ref item, IntPtr.Zero, 0, out uint needed, ref device);
            int detailError = Marshal.GetLastWin32Error();
            if (!queried && detailError != ErrorInsufficientBuffer) throw new Win32Exception(detailError);
            if (!HasOurHardwareId(devices, ref device)) continue;
            if (needed < 8 || needed > MaxDevicePropertyBytes || needed % 2 != 0)
                throw new InvalidDataException("Windows devolvió una ruta de micrófono no válida.");

            IntPtr detail = Marshal.AllocHGlobal((int)needed);
            try
            {
                // cbSize incluye padding en x64; DevicePath empieza en offset 4.
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                if (!SetupDiGetDeviceInterfaceDetail(devices, ref item, detail, needed, out uint actual, ref device))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (actual < 8 || actual > needed || actual % 2 != 0)
                    throw new InvalidDataException("Windows devolvió una ruta de micrófono incompleta.");
                byte[] pathBytes = new byte[actual - 4];
                Marshal.Copy(IntPtr.Add(detail, 4), pathBytes, 0, pathBytes.Length);
                string encodedPath = Encoding.Unicode.GetString(pathBytes);
                int end = encodedPath.IndexOf('\0');
                if (end <= 0) throw new InvalidDataException("Windows devolvió una ruta de micrófono sin terminador.");
                paths.Add(encodedPath[..end]);
            }
            finally { Marshal.FreeHGlobal(detail); }
        }
        return paths.ToList();
    }

    private static bool HasOurHardwareId(SafeDeviceInfoHandle devices, ref DeviceInfoData device)
    {
        bool queried = SetupDiGetDeviceRegistryProperty(devices, ref device, HardwareIdProperty,
            out _, null, 0, out uint needed);
        int error = Marshal.GetLastWin32Error();
        if (!queried && error == ErrorInvalidData) return false;
        if (!queried && error != ErrorInsufficientBuffer) throw new Win32Exception(error);
        if (needed < 4 || needed > MaxDevicePropertyBytes || needed % 2 != 0) return false;
        byte[] data = new byte[needed];
        if (!SetupDiGetDeviceRegistryProperty(devices, ref device, HardwareIdProperty,
            out uint type, data, (uint)data.Length, out uint actual))
        {
            error = Marshal.GetLastWin32Error();
            if (error == ErrorInvalidData) return false;
            throw new Win32Exception(error);
        }
        if (type != RegistryMultiString || actual < 4 || actual > data.Length || actual % 2 != 0) return false;
        string ids = Encoding.Unicode.GetString(data, 0, (int)actual);
        if (!ids.EndsWith("\0\0", StringComparison.Ordinal)) return false;
        return ids.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Any(id => string.Equals(id, MicrophoneProtocol.HardwareId, StringComparison.OrdinalIgnoreCase));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInterfaceData
    {
        public uint Size;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public UIntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint DeviceInstance;
        public UIntPtr Reserved;
    }

    private sealed class SafeDeviceInfoHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeDeviceInfoHandle() : base(true) { }
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle);
    }

    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeDeviceInfoHandle SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(SafeDeviceInfoHandle devices, IntPtr device, ref Guid category,
        uint memberIndex, ref DeviceInterfaceData data);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(SafeDeviceInfoHandle devices, ref DeviceInterfaceData data,
        IntPtr detail, uint size, out uint requiredSize, ref DeviceInfoData device);
    [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryProperty(SafeDeviceInfoHandle devices, ref DeviceInfoData data,
        uint property, out uint type, [Out] byte[]? buffer, uint size, out uint requiredSize);
    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string filename, uint access, uint share, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, [In] byte[] input, uint inputSize,
        [In, Out] byte[] output, uint outputSize, out uint returned, IntPtr overlapped);
}
