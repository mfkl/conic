using System.Runtime.InteropServices;
using System.Text;
using Conic.Services;
using Player.Application;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

internal sealed class WindowsSettingsPlatform : ISettingsPlatform
{
    public bool ListsAudioDevices => true;

    public IReadOnlyList<SettingOption> AudioDevices() => AudioEndpoints.List();

    public bool ProtectsSecrets => true;

    public string? Protect(string? secret) => SecretProtection.Protect(secret);

    public string? Unprotect(string? protectedValue) => SecretProtection.Unprotect(protectedValue);
}

internal static unsafe class AudioEndpoints
{
    // PKEY_Device_FriendlyName
    private static readonly PROPERTYKEY FriendlyName = new()
    {
        fmtid = new Guid(0xa45c254e, 0xdf1c, 0x4efd, 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0),
        pid = 14,
    };

    public static IReadOnlyList<SettingOption> List()
    {
        List<SettingOption> devices = [new(string.Empty, "System default")];
        IMMDeviceEnumerator* enumerator = null;
        IMMDeviceCollection* collection = null;
        try
        {
            Guid clsid = CLSID.CLSID_MMDeviceEnumerator, iid = IID.IID_IMMDeviceEnumerator;
            if (FAILED(CoCreateInstance(&clsid, null, 0x17u /* CLSCTX_ALL */, &iid, (void**)&enumerator))) return devices;
            if (FAILED(enumerator->EnumAudioEndpoints(EDataFlow.eRender, 0x1 /* DEVICE_STATE_ACTIVE */, &collection))) return devices;
            uint count;
            if (FAILED(collection->GetCount(&count))) return devices;
            for (uint index = 0; index < count; index++)
            {
                IMMDevice* device = null;
                if (FAILED(collection->Item(index, &device))) continue;
                try
                {
                    char* id = null;
                    if (FAILED(device->GetId(&id))) continue;
                    string value = new(id);
                    CoTaskMemFree(id);
                    devices.Add(new(value, Name(device) ?? value));
                }
                finally { device->Release(); }
            }
        }
        finally
        {
            if (collection is not null) collection->Release();
            if (enumerator is not null) enumerator->Release();
        }
        return devices;
    }

    private static string? Name(IMMDevice* device)
    {
        IPropertyStore* store = null;
        if (FAILED(device->OpenPropertyStore(STGM.STGM_READ, &store))) return null;
        PROPVARIANT value = default;
        try
        {
            PROPERTYKEY key = FriendlyName;
            if (FAILED(store->GetValue(&key, &value)) || value.vt != (ushort)VARENUM.VT_LPWSTR) return null;
            return new string(value.pwszVal);
        }
        finally
        {
            PropVariantClear(&value);
            store->Release();
        }
    }
}

internal static unsafe partial class SecretProtection
{
    private const int UiForbidden = 0x1;
    private static readonly byte[] Entropy = "Conic HTTP proxy password"u8.ToArray();

    public static string? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret)) return null;
        byte[] clear = Encoding.UTF8.GetBytes(secret);
        try { return Convert.ToBase64String(Transform(clear, protect: true)); }
        finally { Array.Clear(clear); }
    }

    public static string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return null;
        try
        {
            byte[] clear = Transform(Convert.FromBase64String(protectedValue), protect: false);
            try { return Encoding.UTF8.GetString(clear); }
            finally { Array.Clear(clear); }
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException) { return null; }
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        fixed (byte* inputBytes = input)
        fixed (byte* entropyBytes = Entropy)
        {
            DataBlob source = new() { Size = input.Length, Data = inputBytes };
            DataBlob entropy = new() { Size = Entropy.Length, Data = entropyBytes };
            DataBlob result = default;
            bool ok = protect
                ? CryptProtectData(&source, null, &entropy, 0, 0, UiForbidden, &result)
                : CryptUnprotectData(&source, 0, &entropy, 0, 0, UiForbidden, &result);
            if (!ok) throw new InvalidOperationException($"DPAPI failed ({Marshal.GetLastPInvokeError()}).");
            try { return new ReadOnlySpan<byte>(result.Data, result.Size).ToArray(); }
            finally
            {
                new Span<byte>(result.Data, result.Size).Clear();
                LocalFree((nint)result.Data);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public byte* Data;
    }

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(DataBlob* input, char* description, DataBlob* entropy, nint reserved, nint prompt, int flags, DataBlob* output);

    [LibraryImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(DataBlob* input, nint description, DataBlob* entropy, nint reserved, nint prompt, int flags, DataBlob* output);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
