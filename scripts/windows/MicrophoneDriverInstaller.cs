// Builds under Windows PowerShell 5.1 Add-Type as well as the .NET SDK.
// Installs only the OscumaAudio capture driver after catalog-member verification.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace OscumaAudio.Setup
{
    public sealed class DriverInstallResult
    {
        public DriverInstallResult() { InstanceId = String.Empty; }
        public string InstanceId { get; internal set; }
        public bool CreatedDevice { get; internal set; }
        public bool RebootRequired { get; internal set; }
        public bool DeviceStarted { get; internal set; }
        public uint DeviceProblem { get; internal set; }
    }

    public static class MicrophoneDriverInstaller
    {
        public const string HardwareId = @"ROOT\OSCUMAAUDIO_MICROPHONE";
        public const string InfName = "OscumaAudioMicrophone.inf";
        public const string SysName = "OscumaAudioMicrophone.sys";
        public const string CatName = "OscumaAudioMicrophone.cat";
        private static readonly Guid MediaClass = new Guid("4d36e96c-e325-11ce-bfc1-08002be10318");
        private static readonly Guid DriverActionVerify = new Guid("f750e6c3-38ee-11d1-85e5-00c04fc295ee");
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);

        // The manifest hashes detect incomplete/mixed packages. Trust comes from the signed
        // catalog and the verified membership of BOTH INF and SYS, not from this JSON file.
        public static DriverInstallResult Install(string packageDirectory, IDictionary<string, string> hashes)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT || !Environment.Is64BitProcess)
                throw new PlatformNotSupportedException("Usa Windows x64 y PowerShell de 64 bits.");
            using (var package = new VerifiedPackage(packageDirectory, hashes))
            {
                ValidateInfIdentity(package.InfPath, package.InfFile);
                VerifyCatalogMember(package.CatPath, package.InfPath, package.InfFile.SafeFileHandle);
                VerifyCatalogMember(package.CatPath, package.SysPath, package.SysFile.SafeFileHandle);
                return InstallVerifiedRootDevice(package.InfPath);
            }
        }

        // Integrity only: this method never checks signature trust or installs anything.
        // Install uses the same verifier, then keeps its handles locked through native setup.
        public static void ValidatePackageHashes(string packageDirectory, IDictionary<string, string> hashes)
        {
            using (var package = new VerifiedPackage(packageDirectory, hashes)) { }
        }

        public static void ValidateHashManifest(IDictionary<string, string> hashes)
        {
            if (hashes == null || hashes.Count != 3) throw new InvalidDataException("El manifiesto debe incluir exactamente INF, SYS y CAT.");
            foreach (string name in new[] { InfName, SysName, CatName })
            {
                if (!hashes.ContainsKey(name)) throw new InvalidDataException("SHA-256 ausente: " + name);
                string expected = hashes[name];
                if (expected == null || !Regex.IsMatch(expected, "\\A[0-9a-fA-F]{64}\\z"))
                    throw new InvalidDataException("SHA-256 ausente o inválido: " + name);
            }
        }

        private static void VerifyHash(FileStream file, string name, IDictionary<string, string> hashes)
        {
            file.Position = 0;
            string actual;
            using (var sha = SHA256.Create()) actual = Hex(sha.ComputeHash(file));
            file.Position = 0;
            if (!String.Equals(actual, hashes[name], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El archivo no coincide con el manifiesto: " + name);
        }

        private sealed class VerifiedPackage : IDisposable
        {
            public readonly string InfPath, SysPath, CatPath;
            public readonly FileStream InfFile, SysFile, CatFile;
            public VerifiedPackage(string directory, IDictionary<string, string> hashes)
            {
                ValidateHashManifest(hashes);
                string folder = Path.GetFullPath(directory);
                RejectReparsePoint(folder);
                InfPath = Path.Combine(folder, InfName); SysPath = Path.Combine(folder, SysName); CatPath = Path.Combine(folder, CatName);
                foreach (string file in new[] { InfPath, SysPath, CatPath }) RejectReparsePoint(file);
                try
                {
                    InfFile = new FileStream(InfPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    SysFile = new FileStream(SysPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    CatFile = new FileStream(CatPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    VerifyHash(InfFile, InfName, hashes);
                    VerifyHash(SysFile, SysName, hashes);
                    VerifyHash(CatFile, CatName, hashes);
                }
                catch { Dispose(); throw; }
            }
            public void Dispose()
            {
                if (CatFile != null) CatFile.Dispose();
                if (SysFile != null) SysFile.Dispose();
                if (InfFile != null) InfFile.Dispose();
            }
        }

        private static void RejectReparsePoint(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("El paquete no puede contener enlaces o puntos de reanálisis: " + Path.GetFileName(path));
        }

        private static void ValidateInfIdentity(string path, FileStream stream)
        {
            Guid actual;
            var className = new StringBuilder(64);
            uint required;
            if (!SetupDiGetINFClass(path, out actual, className, (uint)className.Capacity, out required)) Win32("Leer clase del INF");
            if (actual != MediaClass) throw new InvalidDataException("El INF no es un controlador de audio MEDIA.");
            stream.Position = 0;
            string text;
            using (var reader = new StreamReader(stream, Encoding.UTF8, true, 4096, true)) text = reader.ReadToEnd();
            stream.Position = 0;
            if (!Regex.IsMatch(text, @"(?im)^\s*[^;\r\n]+?=\s*[^,\r\n]+,\s*ROOT\\OSCUMAAUDIO_MICROPHONE\s*(?:;[^\r\n]*)?$"))
                throw new InvalidDataException("El INF no declara el identificador del micrófono OscumaAudio.");
        }

        private static void VerifyCatalogMember(string catalog, string member, SafeFileHandle file)
        {
            IntPtr admin = IntPtr.Zero, infoPointer = IntPtr.Zero, hashPointer = IntPtr.Zero;
            Guid action = DriverActionVerify;
            if (!CryptCATAdminAcquireContext2(out admin, ref action, "SHA256", IntPtr.Zero, 0)) Win32("Abrir verificador de catálogo SHA-256");
            try
            {
                uint length = 0;
                if (!CryptCATAdminGetHashSize(admin, file, ref length, IntPtr.Zero, 0)) Win32("Calcular tamaño de huella del catálogo");
                if (length == 0 || length > 128) throw new InvalidDataException("Longitud de huella de catálogo inesperada.");
                byte[] hash = new byte[length];
                if (!CryptCATAdminCalcHashFromFileHandle2(admin, file, ref length, hash, 0)) Win32("Calcular huella del catálogo");
                hashPointer = Marshal.AllocHGlobal(hash.Length);
                Marshal.Copy(hash, 0, hashPointer, hash.Length);
                var info = new WinTrustCatalogInfo();
                info.Size = (uint)Marshal.SizeOf(typeof(WinTrustCatalogInfo));
                info.CatalogPath = catalog; info.MemberTag = Hex(hash); info.MemberPath = member;
                info.MemberFile = file.DangerousGetHandle(); info.CalculatedHash = hashPointer;
                info.CalculatedHashLength = length; info.CatAdmin = admin;
                infoPointer = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WinTrustCatalogInfo)));
                Marshal.StructureToPtr(info, infoPointer, false);
                var data = new WinTrustData();
                data.Size = (uint)Marshal.SizeOf(typeof(WinTrustData));
                data.UiChoice = 2; // WTD_UI_NONE
                data.RevocationChecks = 1; // WTD_REVOKE_WHOLECHAIN
                data.UnionChoice = 2; // WTD_CHOICE_CATALOG
                data.Info = infoPointer;
                data.StateAction = 1; // WTD_STATEACTION_VERIFY
                data.ProviderFlags = 0x80; // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
                try
                {
                    int result = WinVerifyTrust(InvalidHandle, ref action, ref data);
                    if (result != 0)
                        throw new InvalidDataException(String.Format("El catálogo no autoriza {0} como controlador firmado válido (0x{1:X8}). Se necesita un paquete de producción firmado; no se cambia la protección de Windows.", Path.GetFileName(member), unchecked((uint)result)));
                }
                finally { data.StateAction = 2; WinVerifyTrust(InvalidHandle, ref action, ref data); }
                GC.KeepAlive(file);
            }
            finally
            {
                if (infoPointer != IntPtr.Zero) { Marshal.DestroyStructure(infoPointer, typeof(WinTrustCatalogInfo)); Marshal.FreeHGlobal(infoPointer); }
                if (hashPointer != IntPtr.Zero) Marshal.FreeHGlobal(hashPointer);
                if (admin != IntPtr.Zero) CryptCATAdminReleaseContext(admin, 0);
            }
        }

        private static DriverInstallResult InstallVerifiedRootDevice(string inf)
        {
            Guid media = MediaClass;
            IntPtr devices = SetupDiGetClassDevs(ref media, "ROOT", IntPtr.Zero, 2); // present root devices only
            if (devices == InvalidHandle) Win32("Enumerar dispositivos existentes");
            bool found = false, created = false;
            var item = NewDeviceInfo();
            try
            {
                for (uint index = 0; ; index++)
                {
                    var candidate = NewDeviceInfo();
                    if (!SetupDiEnumDeviceInfo(devices, index, ref candidate))
                    {
                        if (Marshal.GetLastWin32Error() != 259) Win32("Leer dispositivo existente");
                        break;
                    }
                    if (HasHardwareId(devices, ref candidate)) { item = candidate; found = true; break; }
                }
                if (!found)
                {
                    SetupDiDestroyDeviceInfoList(devices);
                    devices = SetupDiCreateDeviceInfoList(ref media, IntPtr.Zero);
                    if (devices == InvalidHandle) Win32("Crear lista de dispositivo");
                    item = NewDeviceInfo();
                    if (!SetupDiCreateDeviceInfo(devices, "OscumaAudioMicrophone", ref media, "OscumaAudio Microphone", IntPtr.Zero, 1, ref item))
                        Win32("Crear dispositivo de micrófono");
                    byte[] hardware = Encoding.Unicode.GetBytes(HardwareId + "\0\0");
                    if (!SetupDiSetDeviceRegistryProperty(devices, ref item, 1, hardware, (uint)hardware.Length)) Win32("Asignar identificador del micrófono");
                    if (!SetupDiCallClassInstaller(0x19, devices, ref item)) Win32("Registrar micrófono raíz"); // DIF_REGISTERDEVICE
                    created = true;
                }
                bool reboot;
                if (!UpdateDriverForPlugAndPlayDevices(IntPtr.Zero, HardwareId, inf, 0, out reboot))
                {
                    int error = Marshal.GetLastWin32Error();
                    // Roll back ONLY the new device instance created by this invocation.
                    if (created && !SetupDiCallClassInstaller(5, devices, ref item))
                        throw new Win32Exception(error, "No se pudo instalar el controlador; tampoco se pudo retirar la nueva instancia vacía.");
                    throw new Win32Exception(error, "Windows rechazó la instalación del micrófono.");
                }
                var id = new StringBuilder(512);
                uint required;
                if (!SetupDiGetDeviceInstanceId(devices, ref item, id, (uint)id.Capacity, out required)) Win32("Leer instancia instalada");
                uint status = 0, problem = 0;
                bool started = false;
                for (int i = 0; i < 25 && !reboot; i++)
                {
                    if (CM_Get_DevNode_Status(out status, out problem, item.DevInst, 0) == 0 && (status & 8) != 0 && problem == 0)
                    { started = true; break; }
                    Thread.Sleep(200);
                }
                return new DriverInstallResult { InstanceId = id.ToString(), CreatedDevice = created, RebootRequired = reboot,
                    DeviceStarted = started, DeviceProblem = problem };
            }
            finally { if (devices != InvalidHandle) SetupDiDestroyDeviceInfoList(devices); }
        }

        private static bool HasHardwareId(IntPtr devices, ref DeviceInfo item)
        {
            uint type, needed;
            SetupDiGetDeviceRegistryPropertySize(devices, ref item, 1, out type, IntPtr.Zero, 0, out needed);
            int error = Marshal.GetLastWin32Error();
            if (error == 13) return false;
            if (error != 122) throw new Win32Exception(error, "No se pudo comprobar un identificador de hardware existente.");
            if (needed == 0 || needed > 65536) throw new InvalidDataException("Identificador de hardware existente de tamaño inesperado.");
            byte[] value = new byte[needed];
            if (!SetupDiGetDeviceRegistryProperty(devices, ref item, 1, out type, value, needed, out needed)) Win32("Leer identificador de hardware");
            if (type != 7) return false;
            foreach (string id in Encoding.Unicode.GetString(value).Split('\0'))
                if (String.Equals(id, HardwareId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        private static DeviceInfo NewDeviceInfo() { return new DeviceInfo { Size = (uint)Marshal.SizeOf(typeof(DeviceInfo)) }; }
        private static string Hex(byte[] value) { return BitConverter.ToString(value).Replace("-", ""); }
        private static void Win32(string message) { throw new Win32Exception(Marshal.GetLastWin32Error(), message); }

        [StructLayout(LayoutKind.Sequential)]
        private struct DeviceInfo { public uint Size; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WinTrustCatalogInfo
        {
            public uint Size, CatalogVersion;
            [MarshalAs(UnmanagedType.LPWStr)] public string CatalogPath;
            [MarshalAs(UnmanagedType.LPWStr)] public string MemberTag;
            [MarshalAs(UnmanagedType.LPWStr)] public string MemberPath;
            public IntPtr MemberFile, CalculatedHash;
            public uint CalculatedHashLength;
            public IntPtr CatalogContext, CatAdmin;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct WinTrustData
        {
            public uint Size; public IntPtr PolicyCallbackData, SipClientData;
            public uint UiChoice, RevocationChecks, UnionChoice; public IntPtr Info;
            public uint StateAction; public IntPtr StateData, UrlReference;
            public uint ProviderFlags, UiContext; public IntPtr SignatureSettings;
        }
        [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, ref Guid subsystem, string algorithm, IntPtr policy, uint flags);
        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, SafeFileHandle file, ref uint length, [Out] byte[] hash, uint flags);
        [DllImport("wintrust.dll", EntryPoint = "CryptCATAdminCalcHashFromFileHandle2", ExactSpelling = true, SetLastError = true)]
        private static extern bool CryptCATAdminGetHashSize(IntPtr admin, SafeFileHandle file, ref uint length, IntPtr hash, uint flags);
        [DllImport("wintrust.dll", ExactSpelling = true)]
        private static extern bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);
        [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
        private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WinTrustData data);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetINFClassW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetINFClass(string path, out Guid guid, StringBuilder className, uint size, out uint required);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, string enumerator, IntPtr window, uint flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid guid, IntPtr window);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr devices, uint index, ref DeviceInfo item);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiCreateDeviceInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiCreateDeviceInfo(IntPtr devices, string name, ref Guid guid, string description, IntPtr window, uint flags, ref DeviceInfo item);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr devices, ref DeviceInfo item, uint property, out uint type, byte[] value, uint size, out uint required);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryPropertySize(IntPtr devices, ref DeviceInfo item, uint property, out uint type, IntPtr value, uint size, out uint required);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiSetDeviceRegistryPropertyW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiSetDeviceRegistryProperty(IntPtr devices, ref DeviceInfo item, uint property, byte[] value, uint size);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(uint function, IntPtr devices, ref DeviceInfo item);
        [DllImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr devices, ref DeviceInfo item, StringBuilder value, uint size, out uint required);
        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr devices);
        [DllImport("newdev.dll", EntryPoint = "UpdateDriverForPlugAndPlayDevicesW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UpdateDriverForPlugAndPlayDevices(IntPtr window, string hardwareId, string inf, uint flags, out bool reboot);
        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        private static extern uint CM_Get_DevNode_Status(out uint status, out uint problem, uint device, uint flags);
    }
}
