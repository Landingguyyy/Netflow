using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using NetTraffic.Core;

namespace NetTraffic.Platform
{
    /// <summary>
    /// Reads the active physical network adapter and returns a reading of its
    /// cumulative byte counters. This is the only place Windows networking APIs
    /// are used for traffic accounting.
    /// </summary>
    public sealed class NetworkSampler
    {
        // This must match MIB_IF_ROW2 from netioapi.h. Keep all field names because
        // missing fields silently shift the 64-bit traffic counters (as discovered
        // while validating this implementation against Get-NetAdapterStatistics).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MIB_IF_ROW2
        {
            public ulong InterfaceLuid;
            public uint InterfaceIndex;
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
            public uint PhysicalAddressLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PhysicalAddress;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] PermanentPhysicalAddress;
            public uint Mtu;
            public uint Type;
            public uint TunnelType;
            public uint MediaType;
            public uint PhysicalMediumType;
            public uint AccessType;
            public uint DirectionType;
            public byte InterfaceAndOperStatusFlags;
            public uint OperStatus;
            public uint AdminStatus;
            public uint MediaConnectState;
            public Guid NetworkGuid;
            public uint ConnectionType;
            public ulong TransmitLinkSpeed;
            public ulong ReceiveLinkSpeed;
            public ulong InOctets;
            public ulong InUcastPkts;
            public ulong InNUcastPkts;
            public ulong InDiscards;
            public ulong InErrors;
            public ulong InUnknownProtos;
            public ulong InUcastOctets;
            public ulong InMulticastOctets;
            public ulong InBroadcastOctets;
            public ulong OutOctets;
            public ulong OutUcastPkts;
            public ulong OutNUcastPkts;
            public ulong OutDiscards;
            public ulong OutErrors;
            public ulong OutUcastOctets;
            public ulong OutMulticastOctets;
            public ulong OutBroadcastOctets;
            public ulong OutQLen;
        }

        [DllImport("iphlpapi.dll")]
        private static extern uint GetIfEntry2(ref MIB_IF_ROW2 row);

        [DllImport("iphlpapi.dll")]
        private static extern uint GetBestInterface(uint destinationAddress, out uint bestInterfaceIndex);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr clientHandle);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr clientHandle, IntPtr reserved);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr clientHandle, IntPtr reserved, out IntPtr interfaceList);

        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr clientHandle, ref Guid interfaceGuid, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, IntPtr opcodeValueType);

        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr memory);

        private const uint IfOperStatusUp = 1;
        private const int WlanOpcodeCurrentConnection = 7;
        private const int WlanInterfaceInfoSize = 532;
        private const int WlanInterfaceStateConnected = 1;

        private static readonly string[] ExcludedDescriptionMarkers = new string[]
        {
            "virtual", "hyper-v", "vmware", "virtualbox", "tap-windows", "wintun",
            "wireguard", "openvpn", "tailscale", "zerotier", "vpn", "loopback",
            "pseudo", "wi-fi direct", "hosted network", "bluetooth device", "npcap",
            "docker", "wsl", "isatap", "teredo", "6to4"
        };

        public string LastError { get; private set; }

        public NetworkSample GetSample()
        {
            LastError = null;
            DateTime now = DateTime.Now;
            long timestampUtc = EpochTime.ToUnixSeconds(now);
            string localDate = EpochTime.LocalDateString(now);

            NetworkInterface adapter = ChooseActiveInterface();
            if (adapter == null)
            {
                return NetworkSample.Disconnected(timestampUtc, localDate);
            }

            int ifIndex = GetIPv4Index(adapter);
            if (ifIndex <= 0)
            {
                LastError = "无法取得网卡接口索引。";
                return null;
            }

            MIB_IF_ROW2 row = new MIB_IF_ROW2();
            row.InterfaceIndex = (uint)ifIndex;
            uint rc = GetIfEntry2(ref row);
            if (rc != 0)
            {
                LastError = "读取网卡流量计数失败（GetIfEntry2 返回 " + rc + "）。";
                return null;
            }
            if (row.OperStatus != IfOperStatusUp)
            {
                return NetworkSample.Disconnected(timestampUtc, localDate);
            }

            NetworkSample sample = new NetworkSample();
            sample.IsConnected = true;
            sample.RxBytes = ClampToLong(row.InOctets);
            sample.TxBytes = ClampToLong(row.OutOctets);
            sample.TimestampUtc = timestampUtc;
            sample.LocalDate = localDate;
            sample.AdapterId = adapter.Id;
            sample.AdapterName = adapter.Description ?? adapter.Name ?? "";

            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            {
                string bssid;
                string ssid = TryGetSsid(adapter, out bssid);
                sample.Kind = NetworkKinds.Wifi;
                if (!string.IsNullOrEmpty(ssid))
                {
                    sample.NetworkKey = NetworkKeys.ComposeWifi(ssid, bssid);
                    sample.DisplayName = ssid;
                }
                else
                {
                    // Hidden SSID or WLAN query unavailable: still account for the
                    // bytes instead of dropping them, but key by this adapter.
                    sample.NetworkKey = "wifi-adapter:" + adapter.Id;
                    sample.DisplayName = adapter.Name + "（Wi-Fi）";
                }
            }
            else if (adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet
                     || adapter.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet
                     || adapter.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT
                     || adapter.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx)
            {
                sample.Kind = NetworkKinds.Ethernet;
                sample.NetworkKey = "ethernet:" + adapter.Id;
                sample.DisplayName = adapter.Name;
            }
            else
            {
                sample.Kind = NetworkKinds.Other;
                sample.NetworkKey = "other:" + adapter.Id;
                sample.DisplayName = adapter.Name;
            }
            return sample;
        }

        private static NetworkInterface ChooseActiveInterface()
        {
            List<NetworkInterface> candidates = new List<NetworkInterface>();
            foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                if (!IsSupportedType(adapter.NetworkInterfaceType)) continue;
                if (IsExcludedDescription(adapter.Description)) continue;
                if (GetIPv4Index(adapter) <= 0) continue;
                candidates.Add(adapter);
            }
            if (candidates.Count == 0) return null;

            // Let Windows choose the interface it would use for an external IPv4
            // destination. This follows the current route/metric and avoids counting
            // a secondary adapter or VPN as a second network.
            uint bestIndex;
            uint rc = GetBestInterface(RouteProbeAddress(), out bestIndex);
            if (rc == 0 && bestIndex != 0)
            {
                foreach (NetworkInterface candidate in candidates)
                {
                    if ((uint)GetIPv4Index(candidate) == bestIndex) return candidate;
                }
            }

            foreach (NetworkInterface candidate in candidates)
            {
                if (HasDefaultGateway(candidate)) return candidate;
            }
            return candidates[0];
        }

        private static bool IsSupportedType(NetworkInterfaceType type)
        {
            return type == NetworkInterfaceType.Wireless80211
                || type == NetworkInterfaceType.Ethernet
                || type == NetworkInterfaceType.GigabitEthernet
                || type == NetworkInterfaceType.FastEthernetT
                || type == NetworkInterfaceType.FastEthernetFx
                || type == NetworkInterfaceType.Wwanpp
                || type == NetworkInterfaceType.Wwanpp2;
        }

        private static bool IsExcludedDescription(string description)
        {
            if (string.IsNullOrEmpty(description)) return false;
            string lower = description.ToLowerInvariant();
            foreach (string marker in ExcludedDescriptionMarkers)
            {
                if (lower.Contains(marker)) return true;
            }
            return false;
        }

        private static bool HasDefaultGateway(NetworkInterface adapter)
        {
            try
            {
                foreach (GatewayIPAddressInformation gateway in adapter.GetIPProperties().GatewayAddresses)
                {
                    if (gateway.Address != null && !gateway.Address.Equals(IPAddress.Any) && !gateway.Address.Equals(IPAddress.IPv6Any))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }

        private static int GetIPv4Index(NetworkInterface adapter)
        {
            try
            {
                IPv4InterfaceProperties properties = adapter.GetIPProperties().GetIPv4Properties();
                return properties == null ? -1 : properties.Index;
            }
            catch
            {
                return -1;
            }
        }

        private static uint RouteProbeAddress()
        {
            // 8.8.8.8 in network byte order. The address is only used for route
            // selection and never contacted.
            return BitConverter.ToUInt32(new byte[] { 8, 8, 8, 8 }, 0);
        }

        private static long ClampToLong(ulong value)
        {
            return value > long.MaxValue ? long.MaxValue : (long)value;
        }

        /// <summary>
        /// Queries the SSID through the native WLAN API. Only reads the current
        /// connection, never scans, so it does not change radio state.
        /// </summary>
        private static string TryGetSsid(NetworkInterface adapter, out string bssid)
        {
            bssid = "";
            Guid adapterGuid;
            bool hasGuid = Guid.TryParse(adapter.Id, out adapterGuid);
            uint negotiated;
            IntPtr handle;
            uint rc = WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle);
            if (rc != 0) return null;
            try
            {
                IntPtr list;
                rc = WlanEnumInterfaces(handle, IntPtr.Zero, out list);
                if (rc != 0) return null;
                try
                {
                    int count = Marshal.ReadInt32(list, 0);
                    for (int i = 0; i < count; i++)
                    {
                        long item = list.ToInt64() + 8 + (long)i * WlanInterfaceInfoSize;
                        Guid guid = (Guid)Marshal.PtrToStructure(new IntPtr(item), typeof(Guid));
                        string description = Marshal.PtrToStringUni(new IntPtr(item + 16));
                        int state = Marshal.ReadInt32(new IntPtr(item + 528));
                        if (state != WlanInterfaceStateConnected) continue;
                        bool matches = hasGuid && guid == adapterGuid;
                        if (!matches && !string.IsNullOrEmpty(description)
                            && string.Equals(description, adapter.Description, StringComparison.OrdinalIgnoreCase))
                        {
                            matches = true;
                        }
                        if (!matches) continue;

                        IntPtr data;
                        uint dataSize;
                        uint qrc = WlanQueryInterface(handle, ref guid, WlanOpcodeCurrentConnection, IntPtr.Zero, out dataSize, out data, IntPtr.Zero);
                        if (qrc != 0) continue;
                        try
                        {
                            // WLAN_CONNECTION_ATTRIBUTES: isState (4), connectionMode (4),
                            // profileName (512), then wlanAssociationAttributes.dot11Ssid
                            // at offset 520: uSSIDLength (4) + ucSSID[32] at offset 524.
                            int length = Marshal.ReadInt32(data, 520);
                            if (length < 0) length = 0;
                            if (length > 32) length = 32;
                            if (length == 0) return null;
                            byte[] bytes = new byte[length];
                            Marshal.Copy(new IntPtr(data.ToInt64() + 524), bytes, 0, length);
                            string ssid = Encoding.UTF8.GetString(bytes).TrimEnd('\0').Trim();
                            // WLAN_ASSOCIATION_ATTRIBUTES follows the 36-byte
                            // DOT11_SSID and 4-byte BSS type: dot11Bssid[6] at 560.
                            byte[] ap = new byte[6];
                            Marshal.Copy(new IntPtr(data.ToInt64() + 560), ap, 0, 6);
                            bool allZero = true;
                            for (int b = 0; b < ap.Length; b++)
                            {
                                if (ap[b] != 0) { allZero = false; break; }
                            }
                            if (!allZero) bssid = NetworkKeys.FormatBssidBytes(ap);
                            return ssid.Length == 0 ? null : ssid;
                        }
                        finally
                        {
                            WlanFreeMemory(data);
                        }
                    }
                }
                finally
                {
                    WlanFreeMemory(list);
                }
            }
            catch
            {
                return null;
            }
            finally
            {
                WlanCloseHandle(handle, IntPtr.Zero);
            }
            return null;
        }
    }
}
