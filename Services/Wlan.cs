using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace HusnexaLiveGauge.Services;

/// <summary>Wi-Fi name, signal and speed straight from Windows' WLAN service (any Windows language, no helper programs).</summary>
internal static class Wlan
{
    public sealed record Info(string Ssid, int Signal, double RateMbps, string Radio);

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
    [DllImport("wlanapi.dll")]
    private static extern int WlanQueryInterface(IntPtr handle, in Guid guid, int opCode, IntPtr reserved, out int size, out IntPtr data, IntPtr valueType);

    private const int CurrentConnection = 7;
    private const int InterfaceInfoSize = 532;     // GUID + WCHAR[256] + state
    private const int ConnectionSize = 588;        // WLAN_CONNECTION_ATTRIBUTES up to the security block

    /// <summary>Connected Wi-Fi adapters by their interface id. Empty if Windows won't tell (e.g. location access is off).</summary>
    public static Dictionary<Guid, Info> Read()
    {
        var result = new Dictionary<Guid, Info>();
        IntPtr handle = IntPtr.Zero, list = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out handle) != 0) return result;
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out list) != 0) return result;

            int count = Marshal.ReadInt32(list);
            for (int i = 0; i < count; i++)
            {
                var guid = Marshal.PtrToStructure<Guid>(list + 8 + i * InterfaceInfoSize);
                if (WlanQueryInterface(handle, guid, CurrentConnection, IntPtr.Zero, out int size, out IntPtr data, IntPtr.Zero) != 0) continue;
                try
                {
                    if (size < ConnectionSize) continue;
                    int len = Math.Clamp(Marshal.ReadInt32(data, 520), 0, 32);
                    var ssid = new byte[len];
                    Marshal.Copy(data + 524, ssid, 0, len);
                    string radio = Marshal.ReadInt32(data, 568) switch
                    {
                        4 => "802.11a", 5 => "802.11b", 6 => "802.11g", 7 => "802.11n",
                        8 => "802.11ac", 10 => "802.11ax", 11 => "802.11be", _ => "",
                    };
                    result[guid] = new Info(Encoding.UTF8.GetString(ssid), Marshal.ReadInt32(data, 576),
                        (uint)Marshal.ReadInt32(data, 580) / 1000.0, radio);
                }
                finally { WlanFreeMemory(data); }
            }
        }
        catch { /* no WLAN service on this PC */ }
        finally
        {
            if (list != IntPtr.Zero) WlanFreeMemory(list);
            if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
        }
        return result;
    }
}
