using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AutoAudioSwitcher
{
    /// <summary>
    /// Universal 2.4 GHz wireless headset HID detector with Windows Endpoint fallback.
    /// Strict C# 5 compatible (compiles with .NET Framework 4.x csc.exe).
    /// Coexists cleanly with vendor software (NGENUITY, GG, G HUB, iCUE) via shared
    /// overlapped handles and automatic re-enumeration on unplug.
    /// </summary>
    public sealed class HidDetector : IDisposable
    {
        private static string MethodHid
        {
            get { return Loc.T("mode.hid"); }
        }

        private static string MethodWindows
        {
            get { return Loc.T("mode.windows"); }
        }

        private static string MethodAlwaysActive
        {
            get { return Loc.T("mode.always_active"); }
        }

        private const int IoTimeoutMs = 500;
        private const int StaleReEnumerateErrors = 2;
        private const long CycleCacheTtlMs = 1200;

        // Win32 file access / share / creation / flags
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x00000001;
        private const uint FILE_SHARE_WRITE = 0x00000002;
        private const uint OPEN_EXISTING = 3;
        private const uint FILE_FLAG_OVERLAPPED = 0x40000000;

        // Win32 error codes
        private const int ERROR_SUCCESS = 0;
        private const int ERROR_FILE_NOT_FOUND = 2;
        private const int ERROR_INVALID_HANDLE = 6;
        private const int ERROR_BAD_COMMAND = 22;
        private const int ERROR_GEN_FAILURE = 31;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;
        private const int ERROR_NO_MORE_ITEMS = 259;
        private const int ERROR_OPERATION_ABORTED = 995;
        private const int ERROR_IO_PENDING = 997;
        private const int ERROR_DEVICE_NOT_CONNECTED = 1167;

        // SetupAPI flags
        private const uint DIGCF_PRESENT = 0x00000002;
        private const uint DIGCF_DEVICEINTERFACE = 0x00000010;

        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        // Verified HID protocol families.
        // Only profiles with verified VID/PID/UsagePage/bytes from open-source drivers
        // (HeadsetControl, hid-steelseries-arctis, Solaar/HID++, HyperHeadset, etc.) are included.
        private enum ProtocolKind
        {
            HyperXCloudAlpha,       // 0x03F0:0x098D, UsagePage 0xFF43, In=31 Out=31, 21 BB 03 / 21 BB 0B
            HyperXCloud3,           // 0x03F0:0x05B7, UsagePage 0xFF13, Report 0x66 0x89 -> byte[4] battery %
            HyperXCloud2,           // 0x03F0:0x018B / 0x0951:0x1718, 06 FF BB 02 -> byte[7] battery %
            HyperXCloudFlight,      // 0x0951:0x16C4 / 0x1723, 21 FF 05 -> bytes[3..4] BE mV
            SteelSeriesArctisLegacy,// 0x1038:0x1260/12AD/12B3, 06 14 (state) / 06 18 (battery)
            SteelSeriesArctis9,     // 0x1038:0x12C2/12C4, 06 14 (state) / 06 18 (power byte[2])
            SteelSeriesArctisNova7, // 0x1038:0x2202/2206/220A/220E, UsagePage 0xFFC0, 00 B0
            CorsairVoid,            // 0x1B1C:0x0A14/0A16/0A1A/0A38/0A4F/0A51/0A55, C9 64 -> 64 00 <lvl> B1 <st>
            CorsairHs80Receiver,    // 0x1B1C:0x0A6B, UsagePage 0xFF42, 02 09 02 0F -> 01 <ch> 02 00 <lo> <hi>
            LogitechHidPP           // 0x046D:0x0ABA/0AB5/0AC4/0A87/0A66/0A5B, Report 0x11 (20B) HID++ 2.0
        }

        private sealed class HidProfile
        {
            public string ProfileId;
            public string DisplayName;
            public string Brand;
            public ushort VendorId;
            public ushort ProductId;
            public ushort[] UsagePages;
            public ushort MinInputLen;
            public ushort MinOutputLen;
            public ushort ExactInputLen;
            public ushort ExactOutputLen;
            public ProtocolKind Protocol;
            public string[] MatchKeywords;

            public HidProfile(
                string profileId,
                string displayName,
                string brand,
                ushort vendorId,
                ushort productId,
                ushort[] usagePages,
                ushort minInputLen,
                ushort minOutputLen,
                ushort exactInputLen,
                ushort exactOutputLen,
                ProtocolKind protocol,
                string[] matchKeywords)
            {
                this.ProfileId = profileId;
                this.DisplayName = displayName;
                this.Brand = brand;
                this.VendorId = vendorId;
                this.ProductId = productId;
                this.UsagePages = usagePages;
                this.MinInputLen = minInputLen;
                this.MinOutputLen = minOutputLen;
                this.ExactInputLen = exactInputLen;
                this.ExactOutputLen = exactOutputLen;
                this.Protocol = protocol;
                this.MatchKeywords = matchKeywords;
            }
        }

        private sealed class CachedHandle
        {
            public string DevicePath;
            public SafeFileHandle Handle;
            public ushort InputLength;
            public ushort OutputLength;
            public ushort UsagePage;
            public int ConsecutiveErrors;

            // Logitech HID++ feature index cache (avoids querying Root every poll)
            public bool HidPpProbed;
            public byte HidPpDeviceIndex;
            public ushort HidPpBatteryFeatureId;
            public byte HidPpBatteryFeatureIndex;
        }

        private static readonly HidProfile[] SupportedProfiles = BuildProfiles();

        private readonly object _sync = new object();
        private readonly Dictionary<string, CachedHandle> _handleCache =
            new Dictionary<string, CachedHandle>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HidDongleInfo> _lastScanByProfile =
            new Dictionary<string, HidDongleInfo>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DetectionStatus> _cycleQueryCache =
            new Dictionary<string, DetectionStatus>(StringComparer.OrdinalIgnoreCase);
        private List<HidDongleInfo> _cycleScan;
        private long _cycleTimestamp;
        private bool _disposed;
        private byte _hidPpSwId = 1;

        public void BeginPollCycle()
        {
            ClearCycleCache();
        }

        public void ClearCycleCache()
        {
            lock (_sync)
            {
                _cycleScan = null;
                _cycleQueryCache.Clear();
                _cycleTimestamp = 0;
            }
        }

        private List<HidDongleInfo> GetCycleDongles()
        {
            lock (_sync)
            {
                if (_cycleScan != null && IsCycleCacheValidLocked())
                {
                    return new List<HidDongleInfo>(_cycleScan);
                }
            }

            List<HidDongleInfo> fresh = ScanSupportedDongles();
            lock (_sync)
            {
                _cycleScan = new List<HidDongleInfo>(fresh);
                _cycleQueryCache.Clear();
                _cycleTimestamp = Stopwatch.GetTimestamp();
            }
            return fresh;
        }

        private DetectionStatus QueryDongleCached(string profileId)
        {
            string key = profileId ?? "";
            lock (_sync)
            {
                DetectionStatus cached;
                if (IsCycleCacheValidLocked() && _cycleQueryCache.TryGetValue(key, out cached) && cached != null)
                {
                    return CloneStatus(cached);
                }
            }

            DetectionStatus live = QueryDongle(profileId);
            lock (_sync)
            {
                if (_cycleTimestamp == 0 || !IsCycleCacheValidLocked())
                {
                    _cycleQueryCache.Clear();
                    _cycleTimestamp = Stopwatch.GetTimestamp();
                }
                _cycleQueryCache[key] = CloneStatus(live);
            }
            return live;
        }

        private bool IsCycleCacheValidLocked()
        {
            if (_cycleTimestamp == 0)
            {
                return false;
            }
            long elapsedTicks = Stopwatch.GetTimestamp() - _cycleTimestamp;
            if (elapsedTicks < 0)
            {
                return false;
            }
            double elapsedMs = (elapsedTicks * 1000.0) / Stopwatch.Frequency;
            return elapsedMs <= CycleCacheTtlMs;
        }

        private static DetectionStatus CloneStatus(DetectionStatus src)
        {
            DetectionStatus copy = new DetectionStatus();
            if (src == null)
            {
                return copy;
            }
            copy.State = src.State;
            copy.MethodUsed = src.MethodUsed;
            copy.Detail = src.Detail;
            copy.BatteryPercent = src.BatteryPercent;
            copy.MatchedProfileName = src.MatchedProfileName;
            return copy;
        }

        private static HidProfile[] BuildProfiles()
        {
            return new HidProfile[]
            {
                // --- HyperX (HP 0x03F0 & Kingston 0x0951) ---
                new HidProfile(
                    "hyperx_cloud_alpha_wireless",
                    "HyperX Cloud Alpha Wireless",
                    "HyperX",
                    0x03F0, 0x098D,
                    new ushort[] { 0xFF43 },
                    31, 31, 31, 31,
                    ProtocolKind.HyperXCloudAlpha,
                    new string[] { "alpha" }),

                new HidProfile(
                    "hyperx_cloud_3_wireless",
                    "HyperX Cloud III Wireless",
                    "HyperX",
                    0x03F0, 0x05B7,
                    new ushort[] { 0xFF13 },
                    5, 2, 0, 0,
                    ProtocolKind.HyperXCloud3,
                    new string[] { "cloud iii", "cloud 3" }),

                new HidProfile(
                    "hyperx_cloud_2_wireless_hp",
                    "HyperX Cloud II Wireless (HP)",
                    "HyperX",
                    0x03F0, 0x018B,
                    new ushort[] { 0xFF90, 0xFF13 },
                    8, 4, 0, 0,
                    ProtocolKind.HyperXCloud2,
                    new string[] { "cloud ii", "cloud 2" }),

                new HidProfile(
                    "hyperx_cloud_2_wireless_kingston",
                    "HyperX Cloud II Wireless (Kingston)",
                    "HyperX",
                    0x0951, 0x1718,
                    new ushort[] { 0xFF90, 0xFF13 },
                    8, 4, 0, 0,
                    ProtocolKind.HyperXCloud2,
                    new string[] { "cloud ii", "cloud 2" }),

                new HidProfile(
                    "hyperx_cloud_flight_16c4",
                    "HyperX Cloud Flight Wireless",
                    "HyperX",
                    0x0951, 0x16C4,
                    null,
                    5, 20, 0, 0,
                    ProtocolKind.HyperXCloudFlight,
                    new string[] { "flight" }),

                new HidProfile(
                    "hyperx_cloud_flight_1723",
                    "HyperX Cloud Flight Wireless",
                    "HyperX",
                    0x0951, 0x1723,
                    null,
                    5, 20, 0, 0,
                    ProtocolKind.HyperXCloudFlight,
                    new string[] { "flight" }),

                // --- SteelSeries (0x1038) ---
                new HidProfile(
                    "steelseries_arctis_nova_7",
                    "SteelSeries Arctis Nova 7",
                    "SteelSeries",
                    0x1038, 0x2202,
                    new ushort[] { 0xFFC0 },
                    5, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisNova7,
                    new string[] { "nova 7" }),

                new HidProfile(
                    "steelseries_arctis_nova_7x",
                    "SteelSeries Arctis Nova 7X",
                    "SteelSeries",
                    0x1038, 0x2206,
                    new ushort[] { 0xFFC0 },
                    5, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisNova7,
                    new string[] { "nova 7x", "nova 7" }),

                new HidProfile(
                    "steelseries_arctis_nova_7p",
                    "SteelSeries Arctis Nova 7P",
                    "SteelSeries",
                    0x1038, 0x220A,
                    new ushort[] { 0xFFC0 },
                    5, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisNova7,
                    new string[] { "nova 7p", "nova 7" }),

                new HidProfile(
                    "steelseries_arctis_7_plus",
                    "SteelSeries Arctis 7+",
                    "SteelSeries",
                    0x1038, 0x220E,
                    new ushort[] { 0xFFC0 },
                    5, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisNova7,
                    new string[] { "arctis 7+", "7+" }),

                new HidProfile(
                    "steelseries_arctis_7_2017",
                    "SteelSeries Arctis 7 (2017)",
                    "SteelSeries",
                    0x1038, 0x1260,
                    null,
                    3, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisLegacy,
                    new string[] { "arctis 7" }),

                new HidProfile(
                    "steelseries_arctis_7_2019",
                    "SteelSeries Arctis 7 (2019)",
                    "SteelSeries",
                    0x1038, 0x12AD,
                    null,
                    3, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisLegacy,
                    new string[] { "arctis 7" }),

                new HidProfile(
                    "steelseries_arctis_1_wireless",
                    "SteelSeries Arctis 1 Wireless",
                    "SteelSeries",
                    0x1038, 0x12B3,
                    null,
                    3, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctisLegacy,
                    new string[] { "arctis 1" }),

                new HidProfile(
                    "steelseries_arctis_9_12c2",
                    "SteelSeries Arctis 9",
                    "SteelSeries",
                    0x1038, 0x12C2,
                    null,
                    3, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctis9,
                    new string[] { "arctis 9" }),

                new HidProfile(
                    "steelseries_arctis_9_12c4",
                    "SteelSeries Arctis 9",
                    "SteelSeries",
                    0x1038, 0x12C4,
                    null,
                    3, 2, 0, 0,
                    ProtocolKind.SteelSeriesArctis9,
                    new string[] { "arctis 9" }),

                // --- Corsair (0x1B1C) ---
                new HidProfile(
                    "corsair_void_pro_0a14",
                    "Corsair Void Pro Wireless",
                    "Corsair",
                    0x1B1C, 0x0A14,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "void" }),

                new HidProfile(
                    "corsair_void_wireless_0a16",
                    "Corsair Void Wireless",
                    "Corsair",
                    0x1B1C, 0x0A16,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "void" }),

                new HidProfile(
                    "corsair_void_pro_0a1a",
                    "Corsair Void Pro Wireless",
                    "Corsair",
                    0x1B1C, 0x0A1A,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "void" }),

                new HidProfile(
                    "corsair_hs70_wireless",
                    "Corsair HS70 Wireless",
                    "Corsair",
                    0x1B1C, 0x0A38,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "hs70" }),

                new HidProfile(
                    "corsair_hs70_pro_wireless",
                    "Corsair HS70 Pro Wireless",
                    "Corsair",
                    0x1B1C, 0x0A4F,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "hs70" }),

                new HidProfile(
                    "corsair_void_rgb_elite",
                    "Corsair Void RGB Elite Wireless",
                    "Corsair",
                    0x1B1C, 0x0A51,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "void" }),

                new HidProfile(
                    "corsair_void_elite",
                    "Corsair Void Elite Wireless",
                    "Corsair",
                    0x1B1C, 0x0A55,
                    new ushort[] { 0xFFC5, 0xFF00 },
                    5, 2, 0, 0,
                    ProtocolKind.CorsairVoid,
                    new string[] { "void" }),

                new HidProfile(
                    "corsair_hs80_wireless",
                    "Corsair HS80 RGB Wireless",
                    "Corsair",
                    0x1B1C, 0x0A6B,
                    new ushort[] { 0xFF42 },
                    6, 4, 0, 0,
                    ProtocolKind.CorsairHs80Receiver,
                    new string[] { "hs80" }),

                // --- Logitech G HID++ 2.0 (0x046D) ---
                new HidProfile(
                    "logitech_g_pro_x_wireless",
                    "Logitech G Pro X Wireless",
                    "Logitech",
                    0x046D, 0x0ABA,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "pro x" }),

                new HidProfile(
                    "logitech_g733",
                    "Logitech G733 LIGHTSPEED",
                    "Logitech",
                    0x046D, 0x0AB5,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "g733" }),

                new HidProfile(
                    "logitech_g535",
                    "Logitech G535 LIGHTSPEED",
                    "Logitech",
                    0x046D, 0x0AC4,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "g535" }),

                new HidProfile(
                    "logitech_g935",
                    "Logitech G935 Wireless",
                    "Logitech",
                    0x046D, 0x0A87,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "g935" }),

                new HidProfile(
                    "logitech_g533",
                    "Logitech G533 Wireless",
                    "Logitech",
                    0x046D, 0x0A66,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "g533" }),

                new HidProfile(
                    "logitech_g933",
                    "Logitech G933 Wireless",
                    "Logitech",
                    0x046D, 0x0A5B,
                    new ushort[] { 0xFF43, 0xFF00 },
                    20, 20, 0, 0,
                    ProtocolKind.LogitechHidPP,
                    new string[] { "g933" })
            };
        }

        public List<HidDongleInfo> ScanSupportedDongles()
        {
            List<HidDongleInfo> results = new List<HidDongleInfo>();
            lock (_sync)
            {
                if (_disposed)
                {
                    return results;
                }

                List<string> paths = EnumerateHidDevicePaths();
                Dictionary<string, HidDongleInfo> foundByProfile =
                    new Dictionary<string, HidDongleInfo>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < paths.Count; i++)
                {
                    string path = paths[i];
                    ushort vid;
                    ushort pid;
                    ushort usagePage;
                    ushort inLen;
                    ushort outLen;

                    if (!TryGetDeviceMetadata(path, out vid, out pid, out usagePage, out inLen, out outLen))
                    {
                        continue;
                    }

                    HidProfile profile = MatchProfile(vid, pid, usagePage, inLen, outLen);
                    if (profile == null)
                    {
                        continue;
                    }

                    if (foundByProfile.ContainsKey(profile.ProfileId))
                    {
                        continue;
                    }

                    HidDongleInfo info = new HidDongleInfo();
                    info.ProfileId = profile.ProfileId;
                    info.DisplayName = profile.DisplayName;
                    info.Brand = profile.Brand;
                    info.VendorId = vid;
                    info.ProductId = pid;
                    info.DevicePath = path;

                    foundByProfile[profile.ProfileId] = info;
                    results.Add(info);
                }

                _lastScanByProfile.Clear();
                foreach (KeyValuePair<string, HidDongleInfo> kv in foundByProfile)
                {
                    _lastScanByProfile[kv.Key] = kv.Value;
                }
            }

            return results;
        }

        public DetectionStatus QueryDongle(string profileId)
        {
            DetectionStatus status = new DetectionStatus();
            status.MethodUsed = MethodHid;
            status.State = HeadsetConnectionState.Unknown;

            lock (_sync)
            {
                if (_disposed)
                {
                    status.Detail = Loc.T("hid.detector_closed");
                    return status;
                }

                HidProfile profile = FindProfileById(profileId);
                if (profile == null && string.IsNullOrEmpty(profileId))
                {
                    List<HidDongleInfo> detected = ScanSupportedDongles();
                    if (detected.Count > 0)
                    {
                        profile = FindProfileById(detected[0].ProfileId);
                    }
                }

                if (profile == null)
                {
                    status.Detail = Loc.T("hid.profile_not_found");
                    return status;
                }

                status.MatchedProfileName = profile.DisplayName;

                HidDongleInfo dongle;
                if (!_lastScanByProfile.TryGetValue(profile.ProfileId, out dongle))
                {
                    ScanSupportedDongles();
                    _lastScanByProfile.TryGetValue(profile.ProfileId, out dongle);
                }

                if (dongle == null)
                {
                    CloseHandleForProfile(profile.ProfileId);
                    status.State = HeadsetConnectionState.Disconnected;
                    status.Detail = Loc.F("hid.dongle_not_connected", profile.DisplayName);
                    return status;
                }

                CachedHandle cached = GetOrOpenHandle(profile.ProfileId, dongle.DevicePath);
                if (cached == null)
                {
                    status.State = HeadsetConnectionState.Unknown;
                    status.Detail = Loc.F("hid.open_failed", profile.DisplayName);
                    return status;
                }

                bool ioFatal;
                DetectionStatus queried = ExecuteProtocolQuery(cached, profile, out ioFatal);
                queried.MethodUsed = MethodHid;
                queried.MatchedProfileName = profile.DisplayName;

                if (ioFatal)
                {
                    cached.ConsecutiveErrors++;
                    if (cached.ConsecutiveErrors >= 1)
                    {
                        CloseHandleForProfile(profile.ProfileId);
                        _lastScanByProfile.Remove(profile.ProfileId);
                    }
                }
                else
                {
                    cached.ConsecutiveErrors = 0;
                }

                return queried;
            }
        }

        public DetectionStatus DetectHeadset(AppConfig cfg)
        {
            DetectionStatus status = new DetectionStatus();
            if (cfg == null)
            {
                status.State = HeadsetConnectionState.Unknown;
                status.MethodUsed = MethodWindows;
                status.Detail = Loc.T("hid.empty_config");
                return status;
            }

            if (cfg.PriorityDevices != null && cfg.PriorityDevices.Count > 0)
            {
                return DetectDevice(cfg.PriorityDevices[0]);
            }

            PriorityDeviceRule legacy = new PriorityDeviceRule();
            legacy.DeviceId = cfg.HeadsetDeviceId ?? "";
            legacy.NameFallback = cfg.HeadsetNameFallback ?? "";
            legacy.DetectionMode = cfg.DetectionMode;
            legacy.HidProfileId = cfg.HidProfileId ?? "";
            legacy.Enabled = true;
            return DetectDevice(legacy);
        }

        public DetectionStatus DetectDevice(PriorityDeviceRule rule)
        {
            return DetectDeviceInternal(rule, null, false);
        }

        public DetectionStatus DetectMicDevice(PriorityDeviceRule rule)
        {
            return DetectDeviceInternal(rule, null, true);
        }

        private DetectionStatus DetectDeviceInternal(PriorityDeviceRule rule, List<HidDongleInfo> preScanned, bool isCapture)
        {
            DetectionStatus status = new DetectionStatus();
            if (rule == null)
            {
                status.State = HeadsetConnectionState.Unknown;
                status.MethodUsed = MethodWindows;
                status.Detail = Loc.T("hid.empty_rule");
                return status;
            }

            if (!rule.Enabled)
            {
                status.State = HeadsetConnectionState.Unknown;
                status.MethodUsed = GetModeLabel(rule.DetectionMode);
                status.Detail = Loc.T("hid.disabled");
                return status;
            }

            if (rule.DetectionMode == DetectionMode.AlwaysActive)
            {
                status.MethodUsed = MethodAlwaysActive;
                bool? active = isCapture
                    ? AudioEngine.IsCaptureEndpointActive(rule.DeviceId, rule.NameFallback)
                    : AudioEngine.IsEndpointActive(rule.DeviceId, rule.NameFallback);
                if (active.HasValue && active.Value)
                {
                    status.State = HeadsetConnectionState.Connected;
                    status.Detail = Loc.T("hid.always_active_ok");
                }
                else
                {
                    status.State = HeadsetConnectionState.Disconnected;
                    status.Detail = Loc.T("hid.always_active_missing");
                }
                return status;
            }

            if (rule.DetectionMode == DetectionMode.WindowsEndpoint)
            {
                return DetectEndpointViaWindows(rule.DeviceId, rule.NameFallback, isCapture);
            }

            if (rule.DetectionMode == DetectionMode.HidDongle)
            {
                string targetProfile = rule.HidProfileId ?? "";
                if (string.IsNullOrEmpty(targetProfile))
                {
                    List<HidDongleInfo> dongles = preScanned != null ? preScanned : GetCycleDongles();
                    if (dongles.Count == 0)
                    {
                        status.State = HeadsetConnectionState.Disconnected;
                        status.MethodUsed = MethodHid;
                        status.Detail = Loc.T("hid.no_dongle");
                        return status;
                    }
                    targetProfile = dongles[0].ProfileId;
                }
                return QueryDongleCached(targetProfile);
            }

            // DetectionMode.Auto:
            // Prefer exact HidProfileId if set and detected; otherwise match dongle keywords against NameFallback.
            List<HidDongleInfo> scanned = preScanned != null ? preScanned : GetCycleDongles();
            HidDongleInfo matched = null;

            if (!string.IsNullOrEmpty(rule.HidProfileId))
            {
                for (int i = 0; i < scanned.Count; i++)
                {
                    if (string.Equals(scanned[i].ProfileId, rule.HidProfileId, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = scanned[i];
                        break;
                    }
                }
            }

            if (matched == null && !string.IsNullOrEmpty(rule.NameFallback))
            {
                for (int i = 0; i < scanned.Count; i++)
                {
                    HidProfile p = FindProfileById(scanned[i].ProfileId);
                    if (p != null && MatchesHeadsetName(p, rule.NameFallback))
                    {
                        matched = scanned[i];
                        break;
                    }
                }
            }

            if (matched != null)
            {
                return QueryDongleCached(matched.ProfileId);
            }

            // Seamless fallback for Bluetooth, 3.5mm jack, wired USB, or unplugged dongle.
            return DetectEndpointViaWindows(rule.DeviceId, rule.NameFallback, isCapture);
        }

        public EvaluationResult EvaluatePriority(AppConfig cfg, string currentDefaultDeviceId)
        {
            if (cfg == null)
            {
                EvaluationResult empty = new EvaluationResult();
                empty.Reason = Loc.T("reason.empty_config");
                return empty;
            }
            return EvaluatePriorityInternal(
                cfg.PriorityDevices,
                cfg.ConditionalRules,
                currentDefaultDeviceId,
                false,
                cfg.LockedOutputDeviceId,
                cfg.LockedOutputNameFallback);
        }

        public EvaluationResult EvaluateMicPriority(AppConfig cfg, string currentDefaultMicId)
        {
            if (cfg == null)
            {
                EvaluationResult empty = new EvaluationResult();
                empty.Reason = Loc.T("reason.empty_config");
                return empty;
            }
            return EvaluatePriorityInternal(
                cfg.MicPriorityDevices,
                cfg.MicConditionalRules,
                currentDefaultMicId,
                true,
                cfg.LockedMicDeviceId,
                cfg.LockedMicNameFallback);
        }

        private EvaluationResult EvaluatePriorityInternal(
            List<PriorityDeviceRule> priorities,
            List<ConditionalRule> conditions,
            string currentDefaultDeviceId,
            bool isCapture,
            string lockedDeviceId,
            string lockedNameFallback)
        {
            EvaluationResult result = new EvaluationResult();
            bool hasLock = !string.IsNullOrEmpty(lockedDeviceId) || !string.IsNullOrEmpty(lockedNameFallback);

            if (!hasLock && (priorities == null || priorities.Count == 0))
            {
                result.Reason = isCapture ? Loc.T("mic.none_configured") : Loc.T("reason.no_devices");
                return result;
            }

            string currentId = currentDefaultDeviceId ?? "";
            string currentName = "";

            AudioDeviceInfo defaultEp = isCapture
                ? AudioEngine.GetDefaultCaptureEndpoint(0)
                : AudioEngine.GetDefaultEndpoint(0);
            if (string.IsNullOrEmpty(currentId) && defaultEp != null)
            {
                currentId = defaultEp.Id ?? "";
                currentName = defaultEp.FriendlyName ?? "";
            }
            else if (!string.IsNullOrEmpty(currentId))
            {
                if (defaultEp != null && string.Equals(defaultEp.Id, currentId, StringComparison.OrdinalIgnoreCase))
                {
                    currentName = defaultEp.FriendlyName ?? "";
                }
                else
                {
                    AudioDeviceInfo ep = isCapture
                        ? AudioEngine.FindCaptureEndpoint(currentId, null, false)
                        : AudioEngine.FindEndpoint(currentId, null, false);
                    if (ep != null)
                    {
                        currentName = ep.FriendlyName ?? "";
                    }
                }
            }

            // Enrich currentName from matching priority rule when endpoint lookup returned nothing
            if (string.IsNullOrEmpty(currentName) && !string.IsNullOrEmpty(currentId) && priorities != null)
            {
                for (int i = 0; i < priorities.Count; i++)
                {
                    PriorityDeviceRule pr = priorities[i];
                    if (pr != null && !string.IsNullOrEmpty(pr.DeviceId) &&
                        string.Equals(pr.DeviceId, currentId, StringComparison.OrdinalIgnoreCase))
                    {
                        currentName = pr.NameFallback ?? "";
                        break;
                    }
                }
            }

            // Reuse cycle-cached HID scan (shared between outputs and mics within 1200ms TTL / BeginPollCycle)
            List<HidDongleInfo> scannedDongles = GetCycleDongles();

            // Evaluate every PriorityDeviceRule in order so UI still displays live device states
            if (priorities != null)
            {
                for (int i = 0; i < priorities.Count; i++)
                {
                    PriorityDeviceRule pr = priorities[i];
                    DeviceLiveState live = new DeviceLiveState();
                    live.Rule = pr;
                    if (pr == null)
                    {
                        DetectionStatus nullSt = new DetectionStatus();
                        nullSt.State = HeadsetConnectionState.Unknown;
                        nullSt.Detail = Loc.T("hid.invalid_rule");
                        live.Status = nullSt;
                    }
                    else if (!pr.Enabled)
                    {
                        DetectionStatus disabledSt = new DetectionStatus();
                        disabledSt.State = HeadsetConnectionState.Unknown;
                        disabledSt.MethodUsed = GetModeLabel(pr.DetectionMode);
                        disabledSt.Detail = Loc.T("hid.disabled");
                        live.Status = disabledSt;
                    }
                    else
                    {
                        live.Status = DetectDeviceInternal(pr, scannedDongles, isCapture);
                    }
                    result.Devices.Add(live);
                }
            }

            // Step 0: Strict Device Lock (always wins unconditionally with REAL power state; never falls back)
            if (hasLock)
            {
                DeviceLiveState matchedLock = FindPriorityState(result.Devices, lockedDeviceId, lockedNameFallback);
                PriorityDeviceRule lockRule;
                DetectionStatus lockStatus;
                if (matchedLock != null && matchedLock.Rule != null)
                {
                    lockRule = matchedLock.Rule;
                    // Evaluate real hardware/endpoint state (even if rule is disabled)
                    PriorityDeviceRule probeRule = new PriorityDeviceRule();
                    probeRule.DeviceId = !string.IsNullOrEmpty(lockedDeviceId) ? lockedDeviceId : lockRule.DeviceId;
                    probeRule.NameFallback = !string.IsNullOrEmpty(lockedNameFallback) ? lockedNameFallback : lockRule.NameFallback;
                    probeRule.DetectionMode = lockRule.DetectionMode;
                    probeRule.HidProfileId = lockRule.HidProfileId;
                    probeRule.Enabled = true;
                    lockStatus = DetectDeviceInternal(probeRule, scannedDongles, isCapture);

                    matchedLock.BlockedByCondition = false;
                    matchedLock.BlockReason = "";
                    matchedLock.Status = lockStatus;
                }
                else
                {
                    lockRule = new PriorityDeviceRule();
                    lockRule.DeviceId = lockedDeviceId ?? "";
                    lockRule.NameFallback = lockedNameFallback ?? "";
                    lockRule.DetectionMode = DetectionMode.Auto;
                    lockRule.Enabled = true;
                    lockStatus = DetectDeviceInternal(lockRule, scannedDongles, isCapture);
                }

                // Never fall through to any other device while locked
                result.Winner = lockRule;
                result.WinnerStatus = lockStatus;
                result.Reason = Loc.T("reason.locked");
                return result;
            }

            if (result.Devices.Count == 0)
            {
                result.Reason = hasLock
                    ? Loc.T("lock.unavailable")
                    : (isCapture ? Loc.T("mic.none_configured") : Loc.T("reason.no_devices"));
                return result;
            }

            // Step A: Check enabled ForceOverride rules in order
            if (conditions != null && conditions.Count > 0)
            {
                for (int i = 0; i < conditions.Count; i++)
                {
                    ConditionalRule cr = conditions[i];
                    if (cr == null || !cr.Enabled || cr.Condition != ConditionType.ForceOverride)
                    {
                        continue;
                    }

                    if (!MatchesDevice(cr.ReferenceDeviceId, cr.ReferenceNameFallback, currentId, currentName))
                    {
                        continue;
                    }

                    string refLabel = FormatDeviceLabel(cr.ReferenceNameFallback, currentName, cr.ReferenceDeviceId);
                    DeviceLiveState matchedPriority = FindPriorityState(result.Devices, cr.TargetDeviceId, cr.TargetNameFallback);

                    if (matchedPriority != null)
                    {
                        if (matchedPriority.Rule != null && matchedPriority.Rule.Enabled &&
                            matchedPriority.Status != null && matchedPriority.Status.State == HeadsetConnectionState.Connected)
                        {
                            bool isCurrent = MatchesDevice(matchedPriority.Rule.DeviceId, matchedPriority.Rule.NameFallback, currentId, currentName);
                            string blockReason;
                            if (!isCurrent && IsBlockedByDoNotOverride(conditions, matchedPriority.Rule.DeviceId, matchedPriority.Rule.NameFallback, currentId, currentName, out blockReason))
                            {
                                matchedPriority.BlockedByCondition = true;
                                matchedPriority.BlockReason = blockReason;
                                continue;
                            }

                            result.Winner = matchedPriority.Rule;
                            result.WinnerStatus = matchedPriority.Status;
                            result.Reason = Loc.F("reason.force_override", refLabel);
                            return result;
                        }
                    }
                    else
                    {
                        // Target is not in priority list; check live availability via Auto detection
                        PriorityDeviceRule tempRule = new PriorityDeviceRule();
                        tempRule.DeviceId = cr.TargetDeviceId ?? "";
                        tempRule.NameFallback = cr.TargetNameFallback ?? "";
                        tempRule.DetectionMode = DetectionMode.Auto;
                        tempRule.Enabled = true;

                        DetectionStatus tempStatus = DetectDeviceInternal(tempRule, scannedDongles, isCapture);
                        if (tempStatus != null && tempStatus.State == HeadsetConnectionState.Connected)
                        {
                            bool isCurrent = MatchesDevice(tempRule.DeviceId, tempRule.NameFallback, currentId, currentName);
                            string blockReason;
                            if (!isCurrent && IsBlockedByDoNotOverride(conditions, tempRule.DeviceId, tempRule.NameFallback, currentId, currentName, out blockReason))
                            {
                                continue;
                            }

                            result.Winner = tempRule;
                            result.WinnerStatus = tempStatus;
                            result.Reason = Loc.F("reason.force_override", refLabel);
                            return result;
                        }
                    }
                }
            }

            // Step B: Iterate enabled PriorityDevices 0..N-1
            bool anyBlocked = false;
            bool anyUnknown = false;

            for (int i = 0; i < result.Devices.Count; i++)
            {
                DeviceLiveState live = result.Devices[i];
                if (live.Rule == null || !live.Rule.Enabled || live.Status == null)
                {
                    continue;
                }

                if (live.Status.State == HeadsetConnectionState.Unknown)
                {
                    anyUnknown = true;
                    continue;
                }

                if (live.Status.State != HeadsetConnectionState.Connected)
                {
                    continue;
                }

                bool isCurrent = MatchesDevice(live.Rule.DeviceId, live.Rule.NameFallback, currentId, currentName);
                if (!isCurrent && conditions != null && conditions.Count > 0)
                {
                    string doNotOverrideReason;
                    if (IsBlockedByDoNotOverride(conditions, live.Rule.DeviceId, live.Rule.NameFallback, currentId, currentName, out doNotOverrideReason))
                    {
                        live.BlockedByCondition = true;
                        live.BlockReason = doNotOverrideReason;
                        anyBlocked = true;
                        continue;
                    }

                    bool hasOnlySwitchFrom = false;
                    bool matchedAllowedRef = false;
                    for (int c = 0; c < conditions.Count; c++)
                    {
                        ConditionalRule cr = conditions[c];
                        if (cr == null || !cr.Enabled || cr.Condition != ConditionType.OnlySwitchFrom)
                        {
                            continue;
                        }
                        if (MatchesDevice(cr.TargetDeviceId, cr.TargetNameFallback, live.Rule.DeviceId, live.Rule.NameFallback))
                        {
                            hasOnlySwitchFrom = true;
                            if (MatchesDevice(cr.ReferenceDeviceId, cr.ReferenceNameFallback, currentId, currentName))
                            {
                                matchedAllowedRef = true;
                            }
                        }
                    }

                    if (hasOnlySwitchFrom && !matchedAllowedRef)
                    {
                        live.BlockedByCondition = true;
                        live.BlockReason = Loc.T("block.only_switch_from");
                        anyBlocked = true;
                        continue;
                    }
                }

                result.Winner = live.Rule;
                result.WinnerStatus = live.Status;
                result.Reason = Loc.F("reason.priority", (i + 1).ToString());
                return result;
            }

            if (anyBlocked)
            {
                result.Reason = Loc.T("reason.all_blocked");
            }
            else if (anyUnknown)
            {
                result.Reason = Loc.T("reason.unknown_only");
            }
            else
            {
                result.Reason = Loc.T("reason.none_connected");
            }
            return result;
        }

        private static bool MatchesDevice(string idA, string nameA, string idB, string nameB)
        {
            bool hasIdA = !string.IsNullOrEmpty(idA);
            bool hasIdB = !string.IsNullOrEmpty(idB);
            if (hasIdA && hasIdB)
            {
                return string.Equals(idA, idB, StringComparison.OrdinalIgnoreCase);
            }

            if (!string.IsNullOrEmpty(nameA) && !string.IsNullOrEmpty(nameB))
            {
                if (string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                if (nameA.IndexOf(nameB, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
                if (nameB.IndexOf(nameA, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static DeviceLiveState FindPriorityState(List<DeviceLiveState> states, string deviceId, string nameFallback)
        {
            for (int i = 0; i < states.Count; i++)
            {
                PriorityDeviceRule r = states[i].Rule;
                if (r != null && MatchesDevice(r.DeviceId, r.NameFallback, deviceId, nameFallback))
                {
                    return states[i];
                }
            }
            return null;
        }

        private static bool IsBlockedByDoNotOverride(
            List<ConditionalRule> conditions,
            string targetId,
            string targetName,
            string currentId,
            string currentName,
            out string blockReason)
        {
            blockReason = "";
            for (int i = 0; i < conditions.Count; i++)
            {
                ConditionalRule cr = conditions[i];
                if (cr == null || !cr.Enabled || cr.Condition != ConditionType.DoNotOverride)
                {
                    continue;
                }
                if (!MatchesDevice(cr.TargetDeviceId, cr.TargetNameFallback, targetId, targetName))
                {
                    continue;
                }
                if (MatchesDevice(cr.ReferenceDeviceId, cr.ReferenceNameFallback, currentId, currentName))
                {
                    string refLabel = FormatDeviceLabel(cr.ReferenceNameFallback, currentName, cr.ReferenceDeviceId);
                    blockReason = Loc.F("block.do_not_override", refLabel);
                    return true;
                }
            }
            return false;
        }

        private static string FormatDeviceLabel(string primaryName, string fallbackName, string id)
        {
            if (!string.IsNullOrEmpty(primaryName))
            {
                return primaryName;
            }
            if (!string.IsNullOrEmpty(fallbackName))
            {
                return fallbackName;
            }
            return id ?? "";
        }

        private static string GetModeLabel(DetectionMode mode)
        {
            switch (mode)
            {
                case DetectionMode.WindowsEndpoint:
                    return MethodWindows;
                case DetectionMode.HidDongle:
                    return MethodHid;
                case DetectionMode.AlwaysActive:
                    return MethodAlwaysActive;
                default:
                    return Loc.T("mode.auto");
            }
        }

        private DetectionStatus DetectEndpointViaWindows(string deviceId, string nameFallback, bool isCapture)
        {
            DetectionStatus status = new DetectionStatus();
            status.MethodUsed = MethodWindows;

            bool? active = isCapture
                ? AudioEngine.IsCaptureEndpointActive(deviceId, nameFallback)
                : AudioEngine.IsEndpointActive(deviceId, nameFallback);
            if (!active.HasValue)
            {
                status.State = HeadsetConnectionState.Unknown;
                status.Detail = Loc.T("hid.win_not_found");
            }
            else if (active.Value)
            {
                status.State = HeadsetConnectionState.Connected;
                status.Detail = Loc.T("hid.win_active");
            }
            else
            {
                status.State = HeadsetConnectionState.Disconnected;
                status.Detail = Loc.T("hid.win_disconnected");
            }

            return status;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;

                foreach (KeyValuePair<string, CachedHandle> kv in _handleCache)
                {
                    if (kv.Value != null && kv.Value.Handle != null && !kv.Value.Handle.IsInvalid)
                    {
                        kv.Value.Handle.Dispose();
                    }
                }
                _handleCache.Clear();
                _lastScanByProfile.Clear();
                _cycleScan = null;
                _cycleQueryCache.Clear();
                _cycleTimestamp = 0;
            }
        }

        // ------------------------------------------------------------------
        // Profile matching helpers
        // ------------------------------------------------------------------

        private static HidProfile FindProfileById(string profileId)
        {
            if (string.IsNullOrEmpty(profileId))
            {
                return null;
            }

            for (int i = 0; i < SupportedProfiles.Length; i++)
            {
                if (string.Equals(SupportedProfiles[i].ProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    return SupportedProfiles[i];
                }
            }

            return null;
        }

        private static HidProfile MatchProfile(
            ushort vid,
            ushort pid,
            ushort usagePage,
            ushort inLen,
            ushort outLen)
        {
            HidProfile fallback = null;

            for (int i = 0; i < SupportedProfiles.Length; i++)
            {
                HidProfile p = SupportedProfiles[i];
                if (p.VendorId != vid || p.ProductId != pid)
                {
                    continue;
                }

                if (p.ExactInputLen > 0 && inLen != p.ExactInputLen)
                {
                    continue;
                }
                if (p.ExactOutputLen > 0 && outLen != p.ExactOutputLen)
                {
                    continue;
                }
                if (p.MinInputLen > 0 && inLen < p.MinInputLen)
                {
                    continue;
                }
                if (p.MinOutputLen > 0 && outLen < p.MinOutputLen)
                {
                    continue;
                }

                if (p.UsagePages != null && p.UsagePages.Length > 0)
                {
                    bool pageMatch = false;
                    for (int j = 0; j < p.UsagePages.Length; j++)
                    {
                        if (p.UsagePages[j] == usagePage)
                        {
                            pageMatch = true;
                            break;
                        }
                    }

                    if (!pageMatch)
                    {
                        continue;
                    }

                    return p;
                }

                // Vendor-defined collection preference when profile accepts any vendor page >= 0xFF00
                if (usagePage >= 0xFF00)
                {
                    return p;
                }

                if (fallback == null)
                {
                    fallback = p;
                }
            }

            return fallback;
        }

        private static bool MatchesHeadsetName(HidProfile profile, string headsetNameFallback)
        {
            if (profile == null || string.IsNullOrEmpty(headsetNameFallback))
            {
                return false;
            }

            string nameLower = headsetNameFallback.ToLowerInvariant();
            string brandLower = (profile.Brand ?? "").ToLowerInvariant();

            if (!string.IsNullOrEmpty(brandLower) && nameLower.IndexOf(brandLower, StringComparison.Ordinal) >= 0)
            {
                if (profile.MatchKeywords == null || profile.MatchKeywords.Length == 0)
                {
                    return true;
                }

                for (int i = 0; i < profile.MatchKeywords.Length; i++)
                {
                    string kw = profile.MatchKeywords[i].ToLowerInvariant();
                    if (nameLower.IndexOf(kw, StringComparison.Ordinal) >= 0)
                    {
                        return true;
                    }
                }
            }

            // Fallback: check distinctive display name substring
            string displayLower = (profile.DisplayName ?? "").ToLowerInvariant();
            if (!string.IsNullOrEmpty(displayLower) && nameLower.IndexOf(displayLower, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            return false;
        }

        // ------------------------------------------------------------------
        // Protocol implementations (verified bytes only)
        // ------------------------------------------------------------------

        private DetectionStatus ExecuteProtocolQuery(CachedHandle ch, HidProfile profile, out bool ioFatal)
        {
            ioFatal = false;
            switch (profile.Protocol)
            {
                case ProtocolKind.HyperXCloudAlpha:
                    return QueryHyperXCloudAlpha(ch, out ioFatal);
                case ProtocolKind.HyperXCloud3:
                    return QueryHyperXCloud3(ch, out ioFatal);
                case ProtocolKind.HyperXCloud2:
                    return QueryHyperXCloud2(ch, out ioFatal);
                case ProtocolKind.HyperXCloudFlight:
                    return QueryHyperXCloudFlight(ch, out ioFatal);
                case ProtocolKind.SteelSeriesArctisLegacy:
                    return QuerySteelSeriesArctisLegacy(ch, false, out ioFatal);
                case ProtocolKind.SteelSeriesArctis9:
                    return QuerySteelSeriesArctisLegacy(ch, true, out ioFatal);
                case ProtocolKind.SteelSeriesArctisNova7:
                    return QuerySteelSeriesNova7(ch, out ioFatal);
                case ProtocolKind.CorsairVoid:
                    return QueryCorsairVoid(ch, out ioFatal);
                case ProtocolKind.CorsairHs80Receiver:
                    return QueryCorsairHs80(ch, out ioFatal);
                case ProtocolKind.LogitechHidPP:
                    return QueryLogitechHidPP(ch, out ioFatal);
                default:
                    DetectionStatus st = new DetectionStatus();
                    st.State = HeadsetConnectionState.Unknown;
                    st.Detail = Loc.T("hid.unsupported_protocol");
                    return st;
            }
        }

        // HyperX Cloud Alpha Wireless (0x03F0:0x098D, UsagePage 0xFF43, In=31, Out=31)
        // Connection query: 21 BB 03 -> resp[0..2]==21 BB 03, resp[3]==0x02 ON / 0x01 OFF
        // Battery query:    21 BB 0B -> resp[0..2]==21 BB 0B, resp[3]==0..100%
        private DetectionStatus QueryHyperXCloudAlpha(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x21;
            req[1] = 0xBB;
            req[2] = 0x03;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 4 && b[0] == 0x21 && b[1] == 0xBB && b[2] == 0x03;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error_alpha") : Loc.T("hid.no_resp_alpha");
                return st;
            }

            if (resp[3] == 0x01)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            if (resp[3] == 0x02)
            {
                st.State = HeadsetConnectionState.Connected;
                st.Detail = Loc.T("hid.on_24ghz");

                // Query battery level (best effort; do not downgrade Connected state on battery timeout)
                bool batFatal;
                byte[] batReq = new byte[ch.OutputLength];
                batReq[0] = 0x21;
                batReq[1] = 0xBB;
                batReq[2] = 0x0B;

                byte[] batResp = SendAndWaitMatching(ch, batReq, delegate(byte[] b, int len)
                {
                    return len >= 4 && b[0] == 0x21 && b[1] == 0xBB && b[2] == 0x0B;
                }, out batFatal);

                if (batResp != null && batResp[3] <= 100)
                {
                    st.BatteryPercent = batResp[3];
                    st.Detail = Loc.F("hid.on_battery", batResp[3]);
                }

                return st;
            }

            st.State = HeadsetConnectionState.Unknown;
            st.Detail = Loc.F("hid.unexpected_state", resp[3]);
            return st;
        }

        // HyperX Cloud III Wireless (0x03F0:0x05B7, UsagePage 0xFF13)
        // Battery/status query: Report ID 0x66, cmd 0x89 -> resp[0..1]==66 89, resp[4]==battery % (0..100; >100 disconnected)
        private DetectionStatus QueryHyperXCloud3(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x66;
            req[1] = 0x89;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 5 && b[0] == 0x66 && b[1] == 0x89;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_cloud3");
                return st;
            }

            byte pct = resp[4];
            if (pct > 100)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_out_of_range");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;
            st.BatteryPercent = pct;
            st.Detail = Loc.F("hid.on_battery", pct);
            return st;
        }

        // HyperX Cloud II Wireless (HP 0x03F0:0x018B / Kingston 0x0951:0x1718)
        // Query: 06 FF BB 02 -> resp[5..6] voltage mV, resp[7] battery %
        private DetectionStatus QueryHyperXCloud2(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x06;
            req[1] = 0xFF;
            req[2] = 0xBB;
            req[3] = 0x02;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 8 && b[0] == 0x06 && b[1] == 0xFF && b[2] == 0xBB && b[3] == 0x02;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_cloud2");
                return st;
            }

            int mv = (resp[5] << 8) | resp[6];
            byte pct = resp[7];

            if (pct == 0 && mv == 0)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;
            if (pct <= 100)
            {
                st.BatteryPercent = pct;
                st.Detail = Loc.F("hid.on_battery", pct);
            }
            else
            {
                st.Detail = Loc.T("hid.on_24ghz");
            }
            return st;
        }

        // HyperX Cloud Flight Wireless (0x0951:0x16C4 / 0x1723)
        // Query: 21 FF 05 (20+ bytes) -> resp[3..4] BE battery voltage in mV (0 = disconnected)
        private DetectionStatus QueryHyperXCloudFlight(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x21;
            req[1] = 0xFF;
            req[2] = 0x05;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 5 && b[0] == 0x21 && b[1] == 0xFF && b[2] == 0x05;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_flight");
                return st;
            }

            int mv = (resp[3] << 8) | resp[4];
            if (mv <= 0)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;
            int pct = EstimateLiPoPercent(mv);
            st.BatteryPercent = pct;
            st.Detail = Loc.F("hid.on_battery_mv", pct, mv);
            return st;
        }

        // SteelSeries Arctis 7 (2017/2019), Arctis 1 Wireless, Arctis 9
        // Connection query: 06 14 -> resp[2]: 0x01 off, 0x03 on
        // Battery query:    06 18 -> resp[2] battery (legacy) or power state 0/1 (Arctis 9)
        private DetectionStatus QuerySteelSeriesArctisLegacy(CachedHandle ch, bool isArctis9, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x06;
            req[1] = 0x14;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 3 && b[0] == 0x06 && b[1] == 0x14;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_steelseries");
                return st;
            }

            if (resp[2] == 0x01)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            if (resp[2] == 0x03)
            {
                st.State = HeadsetConnectionState.Connected;
                st.Detail = Loc.T("hid.on_24ghz");

                if (!isArctis9)
                {
                    bool batFatal;
                    byte[] batReq = new byte[ch.OutputLength];
                    batReq[0] = 0x06;
                    batReq[1] = 0x18;

                    byte[] batResp = SendAndWaitMatching(ch, batReq, delegate(byte[] b, int len)
                    {
                        return len >= 3 && b[0] == 0x06 && b[1] == 0x18;
                    }, out batFatal);

                    if (batResp != null && batResp[2] <= 100)
                    {
                        st.BatteryPercent = batResp[2];
                        st.Detail = Loc.F("hid.on_battery", batResp[2]);
                    }
                }

                return st;
            }

            st.State = HeadsetConnectionState.Unknown;
            st.Detail = Loc.F("hid.unexpected_ss", resp[2]);
            return st;
        }

        // SteelSeries Arctis Nova 7 / 7X / 7P & Arctis 7+ (UsagePage 0xFFC0)
        // Out: 0x00, 0xB0 (padded to OutputLength)
        // In (after stripping optional leading Report ID 0x00):
        //   payload[2] = battery (0..4 discrete on Gen1, or 0..100 on newer FW)
        //   payload[3] = state (0 = offline, non-zero = connected/charging)
        private DetectionStatus QuerySteelSeriesNova7(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x00;
            req[1] = 0xB0;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                int off = (len >= 5 && b[0] == 0x00) ? 1 : 0;
                return (len - off) >= 4;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_nova");
                return st;
            }

            int offset = (resp.Length >= 5 && resp[0] == 0x00) ? 1 : 0;
            byte batRaw = resp[offset + 2];
            byte connState = resp[offset + 3];

            if (connState == 0x00)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;
            int? pct = null;
            if (batRaw <= 4)
            {
                pct = batRaw * 25;
            }
            else if (batRaw <= 100)
            {
                pct = batRaw;
            }

            if (pct.HasValue)
            {
                st.BatteryPercent = pct.Value;
                st.Detail = Loc.F("hid.on_battery", pct.Value);
            }
            else
            {
                st.Detail = Loc.T("hid.on_24ghz");
            }

            return st;
        }

        // Corsair Void / Void Pro / Void Elite / HS70 / HS70 Pro
        // Out: 0xC9, 0x64
        // In:  0x64, 0x00, <level>, 0xB1, <status>
        //      status 0 = disconnected, 1/2/4/5 = connected/charging; level & 0x7F = battery %
        private DetectionStatus QueryCorsairVoid(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0xC9;
            req[1] = 0x64;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 5 && b[0] == 0x64 && b[1] == 0x00;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_corsair");
                return st;
            }

            byte level = (byte)(resp[2] & 0x7F);
            byte state = resp[4];

            if (state == 0x00)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_standby");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;
            if (level <= 100)
            {
                st.BatteryPercent = level;
                string suffix = (state == 4 || state == 5) ? Loc.T("hid.charging_suffix") : "";
                st.Detail = Loc.F("hid.on_battery_state", level, suffix);
            }
            else
            {
                st.Detail = Loc.T("hid.on_24ghz");
            }

            return st;
        }

        // Corsair HS80 RGB Wireless Receiver (0x1B1C:0x0A6B, UsagePage 0xFF42, Bragi)
        // Out: 0x02, 0x09, 0x02, 0x0F (64-byte payload)
        // In:  0x01, <ch>, 0x02, 0x00, <lo>, <hi> (LE uint16 tenths of percent 0..1000)
        private DetectionStatus QueryCorsairHs80(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            byte[] req = new byte[ch.OutputLength];
            req[0] = 0x02;
            req[1] = 0x09;
            req[2] = 0x02;
            req[3] = 0x0F;

            byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
            {
                return len >= 6 && b[0] == 0x01 && b[2] == 0x02 && b[3] == 0x00;
            }, out ioFatal);

            if (resp == null)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = ioFatal ? Loc.T("hid.io_error") : Loc.T("hid.no_resp_hs80");
                return st;
            }

            int tenths = resp[4] | (resp[5] << 8);
            if (tenths == 0 || tenths > 1000)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_invalid");
                return st;
            }

            int pct = tenths / 10;
            st.State = HeadsetConnectionState.Connected;
            st.BatteryPercent = pct;
            st.Detail = Loc.F("hid.on_battery", pct);
            return st;
        }

        // Logitech G HID++ 2.0 (Report ID 0x11, 20 bytes)
        // Dynamically resolves battery feature via Root (0x0000):
        //   0x1004 (Unified Battery) -> fn 0x01: params[0]=%, params[2]=charging status
        //   0x1000 (Battery Status)  -> fn 0x00: params[0]=%, params[2]=charging status
        //   0x1001 (Battery Voltage) -> fn 0x00: params[0..1] BE mV
        //   0x1F20 (ADC Measurement) -> fn 0x00: params[0..1] BE mV
        private DetectionStatus QueryLogitechHidPP(CachedHandle ch, out bool ioFatal)
        {
            DetectionStatus st = new DetectionStatus();
            ioFatal = false;

            if (!ch.HidPpProbed)
            {
                byte[] candidateDevIdx = new byte[] { 0xFF, 0x01 };
                ushort[] candidateFeatures = new ushort[] { 0x1004, 0x1000, 0x1001, 0x1F20 };

                for (int d = 0; d < candidateDevIdx.Length && ch.HidPpBatteryFeatureIndex == 0; d++)
                {
                    byte devIdx = candidateDevIdx[d];
                    for (int f = 0; f < candidateFeatures.Length; f++)
                    {
                        ushort fid = candidateFeatures[f];
                        byte swId = NextSwId();
                        byte[] req = new byte[ch.OutputLength];
                        req[0] = 0x11;
                        req[1] = devIdx;
                        req[2] = 0x00; // Root feature
                        req[3] = (byte)(0x00 | swId); // GetFeature(fid)
                        req[4] = (byte)((fid >> 8) & 0xFF);
                        req[5] = (byte)(fid & 0xFF);

                        byte expectedSw = swId;
                        byte expectedDev = devIdx;
                        byte[] resp = SendAndWaitMatching(ch, req, delegate(byte[] b, int len)
                        {
                            if (len < 7 || b[0] != 0x11 || b[1] != expectedDev)
                            {
                                return false;
                            }
                            // Error frame (0x8F / 0xFF)
                            if (b[2] == 0x8F || b[2] == 0xFF)
                            {
                                return true;
                            }
                            return b[2] == 0x00 && (b[3] & 0x0F) == expectedSw;
                        }, out ioFatal);

                        if (ioFatal)
                        {
                            st.State = HeadsetConnectionState.Unknown;
                            st.Detail = Loc.T("hid.io_error_logitech");
                            return st;
                        }

                        if (resp == null)
                        {
                            continue;
                        }

                        if (resp[2] == 0x8F || resp[2] == 0xFF)
                        {
                            // Resource error (0x09) typically means headset is offline/asleep
                            if (resp[5] == 0x09)
                            {
                                st.State = HeadsetConnectionState.Disconnected;
                                st.Detail = Loc.T("hid.off_logitech_sleep");
                                return st;
                            }
                            continue;
                        }

                        byte fIdx = resp[4];
                        if (fIdx != 0x00)
                        {
                            ch.HidPpProbed = true;
                            ch.HidPpDeviceIndex = devIdx;
                            ch.HidPpBatteryFeatureId = fid;
                            ch.HidPpBatteryFeatureIndex = fIdx;
                            break;
                        }
                    }
                }

                if (!ch.HidPpProbed)
                {
                    // No response from headset over receiver usually means it is powered off / asleep
                    st.State = HeadsetConnectionState.Disconnected;
                    st.Detail = Loc.T("hid.off_logitech_no_resp");
                    return st;
                }
            }

            // Query discovered battery feature
            byte querySw = NextSwId();
            byte fn = (ch.HidPpBatteryFeatureId == 0x1004) ? (byte)0x10 : (byte)0x00;
            byte[] qReq = new byte[ch.OutputLength];
            qReq[0] = 0x11;
            qReq[1] = ch.HidPpDeviceIndex;
            qReq[2] = ch.HidPpBatteryFeatureIndex;
            qReq[3] = (byte)(fn | querySw);

            byte qDev = ch.HidPpDeviceIndex;
            byte qFidx = ch.HidPpBatteryFeatureIndex;
            byte[] qResp = SendAndWaitMatching(ch, qReq, delegate(byte[] b, int len)
            {
                if (len < 7 || b[0] != 0x11 || b[1] != qDev)
                {
                    return false;
                }
                if (b[2] == 0x8F || b[2] == 0xFF)
                {
                    return true;
                }
                return b[2] == qFidx && (b[3] & 0x0F) == querySw;
            }, out ioFatal);

            if (ioFatal)
            {
                st.State = HeadsetConnectionState.Unknown;
                st.Detail = Loc.T("hid.io_error_logitech");
                return st;
            }

            if (qResp == null)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_logitech_range");
                return st;
            }

            if (qResp[2] == 0x8F || qResp[2] == 0xFF)
            {
                st.State = HeadsetConnectionState.Disconnected;
                st.Detail = Loc.T("hid.off_logitech_sleep");
                return st;
            }

            st.State = HeadsetConnectionState.Connected;

            if (ch.HidPpBatteryFeatureId == 0x1004 || ch.HidPpBatteryFeatureId == 0x1000)
            {
                byte pct = qResp[4];
                byte chargeStatus = qResp[6];
                if (pct > 0 && pct <= 100)
                {
                    st.BatteryPercent = pct;
                    string suffix = (chargeStatus == 0x01 || chargeStatus == 0x02) ? Loc.T("hid.charging_suffix") : "";
                    st.Detail = Loc.F("hid.on_battery_state", pct, suffix);
                }
                else
                {
                    st.Detail = Loc.T("hid.on_logitech");
                }
            }
            else
            {
                // 0x1001 Battery Voltage / 0x1F20 ADC Measurement: big-endian mV at params[0..1] (bytes 4..5)
                int mv = (qResp[4] << 8) | qResp[5];
                if (mv > 2500 && mv < 5000)
                {
                    int pct = EstimateLiPoPercent(mv);
                    st.BatteryPercent = pct;
                    st.Detail = Loc.F("hid.on_battery_mv", pct, mv);
                }
                else
                {
                    st.Detail = Loc.T("hid.on_logitech");
                }
            }

            return st;
        }

        private byte NextSwId()
        {
            _hidPpSwId++;
            if (_hidPpSwId > 0x0F || _hidPpSwId == 0)
            {
                _hidPpSwId = 1;
            }
            return _hidPpSwId;
        }

        private static int EstimateLiPoPercent(int millivolts)
        {
            if (millivolts >= 4150) return 100;
            if (millivolts <= 3450) return 0;
            int pct = (int)Math.Round(((millivolts - 3450) * 100.0) / 700.0);
            if (pct < 0) return 0;
            if (pct > 100) return 100;
            return pct;
        }

        // ------------------------------------------------------------------
        // Overlapped HID I/O (500ms timeout + CancelIoEx + safe pinned buffers)
        // ------------------------------------------------------------------

        private delegate bool ReportMatcher(byte[] buffer, int length);

        private byte[] SendAndWaitMatching(
            CachedHandle ch,
            byte[] outputBuffer,
            ReportMatcher matcher,
            out bool ioFatal)
        {
            ioFatal = false;
            Stopwatch sw = Stopwatch.StartNew();

            int writeTimeout = IoTimeoutMs;
            int writeErr;
            if (!WriteOverlapped(ch.Handle, outputBuffer, writeTimeout, out writeErr))
            {
                ioFatal = IsFatalDeviceError(writeErr);
                return null;
            }

            while (sw.ElapsedMilliseconds < IoTimeoutMs)
            {
                int remaining = IoTimeoutMs - (int)sw.ElapsedMilliseconds;
                if (remaining < 20)
                {
                    remaining = 20;
                }

                byte[] inputBuffer = new byte[ch.InputLength];
                int bytesRead;
                int readErr;
                if (!ReadOverlapped(ch.Handle, inputBuffer, remaining, out bytesRead, out readErr))
                {
                    if (readErr == ERROR_OPERATION_ABORTED)
                    {
                        // Timed out waiting for a matching packet
                        return null;
                    }
                    ioFatal = IsFatalDeviceError(readErr);
                    return null;
                }

                if (bytesRead > 0 && matcher(inputBuffer, bytesRead))
                {
                    return inputBuffer;
                }
            }

            return null;
        }

        private static bool IsFatalDeviceError(int errorCode)
        {
            return errorCode == ERROR_DEVICE_NOT_CONNECTED
                || errorCode == ERROR_INVALID_HANDLE
                || errorCode == ERROR_FILE_NOT_FOUND
                || errorCode == ERROR_BAD_COMMAND
                || errorCode == ERROR_GEN_FAILURE;
        }

        private static bool WriteOverlapped(
            SafeFileHandle handle,
            byte[] data,
            int timeoutMs,
            out int lastError)
        {
            lastError = ERROR_SUCCESS;
            IntPtr ovPtr = IntPtr.Zero;
            GCHandle pinned = new GCHandle();
            ManualResetEvent waitEvent = null;

            try
            {
                waitEvent = new ManualResetEvent(false);
                int ovSize = Marshal.SizeOf(typeof(NativeOverlapped));
                ovPtr = Marshal.AllocHGlobal(ovSize);
                for (int i = 0; i < ovSize; i++)
                {
                    Marshal.WriteByte(ovPtr, i, 0);
                }

                NativeOverlapped ov = new NativeOverlapped();
                ov.EventHandle = waitEvent.SafeWaitHandle.DangerousGetHandle();
                Marshal.StructureToPtr(ov, ovPtr, false);

                pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                uint written = 0;
                bool ok = WriteFile(handle, pinned.AddrOfPinnedObject(), (uint)data.Length, out written, ovPtr);
                if (ok)
                {
                    return true;
                }

                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    lastError = err;
                    return false;
                }

                if (waitEvent.WaitOne(timeoutMs))
                {
                    bool resOk = GetOverlappedResult(handle, ovPtr, out written, false);
                    if (!resOk)
                    {
                        lastError = Marshal.GetLastWin32Error();
                    }
                    return resOk;
                }

                // Timeout: cancel pending I/O and wait for completion before releasing pinned buffer
                CancelIoEx(handle, ovPtr);
                uint dummy;
                GetOverlappedResult(handle, ovPtr, out dummy, true);
                lastError = ERROR_OPERATION_ABORTED;
                return false;
            }
            finally
            {
                if (pinned.IsAllocated)
                {
                    pinned.Free();
                }
                if (ovPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(ovPtr);
                }
                if (waitEvent != null)
                {
                    waitEvent.Close();
                }
            }
        }

        private static bool ReadOverlapped(
            SafeFileHandle handle,
            byte[] buffer,
            int timeoutMs,
            out int bytesRead,
            out int lastError)
        {
            bytesRead = 0;
            lastError = ERROR_SUCCESS;
            IntPtr ovPtr = IntPtr.Zero;
            GCHandle pinned = new GCHandle();
            ManualResetEvent waitEvent = null;

            try
            {
                waitEvent = new ManualResetEvent(false);
                int ovSize = Marshal.SizeOf(typeof(NativeOverlapped));
                ovPtr = Marshal.AllocHGlobal(ovSize);
                for (int i = 0; i < ovSize; i++)
                {
                    Marshal.WriteByte(ovPtr, i, 0);
                }

                NativeOverlapped ov = new NativeOverlapped();
                ov.EventHandle = waitEvent.SafeWaitHandle.DangerousGetHandle();
                Marshal.StructureToPtr(ov, ovPtr, false);

                pinned = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                uint read = 0;
                bool ok = ReadFile(handle, pinned.AddrOfPinnedObject(), (uint)buffer.Length, out read, ovPtr);
                if (ok)
                {
                    bytesRead = (int)read;
                    return true;
                }

                int err = Marshal.GetLastWin32Error();
                if (err != ERROR_IO_PENDING)
                {
                    lastError = err;
                    return false;
                }

                if (waitEvent.WaitOne(timeoutMs))
                {
                    bool resOk = GetOverlappedResult(handle, ovPtr, out read, false);
                    if (resOk)
                    {
                        bytesRead = (int)read;
                        return true;
                    }
                    lastError = Marshal.GetLastWin32Error();
                    return false;
                }

                // Timeout: cancel pending I/O and drain before unpinning
                CancelIoEx(handle, ovPtr);
                uint dummy;
                GetOverlappedResult(handle, ovPtr, out dummy, true);
                lastError = ERROR_OPERATION_ABORTED;
                return false;
            }
            finally
            {
                if (pinned.IsAllocated)
                {
                    pinned.Free();
                }
                if (ovPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(ovPtr);
                }
                if (waitEvent != null)
                {
                    waitEvent.Close();
                }
            }
        }

        // ------------------------------------------------------------------
        // Handle cache & SetupAPI enumeration
        // ------------------------------------------------------------------

        private CachedHandle GetOrOpenHandle(string profileId, string devicePath)
        {
            CachedHandle existing;
            if (_handleCache.TryGetValue(profileId, out existing))
            {
                if (existing != null
                    && existing.Handle != null
                    && !existing.Handle.IsInvalid
                    && !existing.Handle.IsClosed
                    && string.Equals(existing.DevicePath, devicePath, StringComparison.OrdinalIgnoreCase))
                {
                    return existing;
                }
                CloseHandleForProfile(profileId);
            }

            SafeFileHandle handle = CreateFile(
                devicePath,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);

            if (handle == null || handle.IsInvalid)
            {
                if (handle != null)
                {
                    handle.Dispose();
                }
                return null;
            }

            ushort vid;
            ushort pid;
            ushort usagePage;
            ushort inLen;
            ushort outLen;
            if (!TryGetHandleMetadata(handle, out vid, out pid, out usagePage, out inLen, out outLen)
                || inLen == 0
                || outLen == 0)
            {
                handle.Dispose();
                return null;
            }

            CachedHandle ch = new CachedHandle();
            ch.DevicePath = devicePath;
            ch.Handle = handle;
            ch.InputLength = inLen;
            ch.OutputLength = outLen;
            ch.UsagePage = usagePage;
            ch.ConsecutiveErrors = 0;

            _handleCache[profileId] = ch;
            return ch;
        }

        private void CloseHandleForProfile(string profileId)
        {
            CachedHandle existing;
            if (_handleCache.TryGetValue(profileId, out existing))
            {
                if (existing != null && existing.Handle != null && !existing.Handle.IsInvalid)
                {
                    existing.Handle.Dispose();
                }
                _handleCache.Remove(profileId);
            }
        }

        private static List<string> EnumerateHidDevicePaths()
        {
            List<string> paths = new List<string>();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);

            IntPtr deviceInfoSet = SetupDiGetClassDevs(
                ref hidGuid,
                null,
                IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);

            if (deviceInfoSet == INVALID_HANDLE_VALUE || deviceInfoSet == IntPtr.Zero)
            {
                return paths;
            }

            try
            {
                int index = 0;
                while (true)
                {
                    SP_DEVICE_INTERFACE_DATA interfaceData = new SP_DEVICE_INTERFACE_DATA();
                    interfaceData.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));

                    if (!SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, (uint)index, ref interfaceData))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == ERROR_NO_MORE_ITEMS)
                        {
                            break;
                        }
                        break;
                    }

                    uint requiredSize = 0;
                    SetupDiGetDeviceInterfaceDetail(
                        deviceInfoSet,
                        ref interfaceData,
                        IntPtr.Zero,
                        0,
                        out requiredSize,
                        IntPtr.Zero);

                    if (requiredSize > 0)
                    {
                        IntPtr detailPtr = Marshal.AllocHGlobal((int)requiredSize);
                        try
                        {
                            int cbSize = (IntPtr.Size == 8) ? 8 : 6;
                            Marshal.WriteInt32(detailPtr, cbSize);

                            if (SetupDiGetDeviceInterfaceDetail(
                                deviceInfoSet,
                                ref interfaceData,
                                detailPtr,
                                requiredSize,
                                out requiredSize,
                                IntPtr.Zero))
                            {
                                IntPtr strPtr = new IntPtr(detailPtr.ToInt64() + 4);
                                string path = Marshal.PtrToStringUni(strPtr);
                                if (!string.IsNullOrEmpty(path))
                                {
                                    paths.Add(path);
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(detailPtr);
                        }
                    }

                    index++;
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(deviceInfoSet);
            }

            return paths;
        }

        private static bool TryGetDeviceMetadata(
            string devicePath,
            out ushort vid,
            out ushort pid,
            out ushort usagePage,
            out ushort inLen,
            out ushort outLen)
        {
            vid = 0;
            pid = 0;
            usagePage = 0;
            inLen = 0;
            outLen = 0;

            // Use desiredAccess = 0 (metadata query only) so scanning never collides with vendor apps
            SafeFileHandle handle = CreateFile(
                devicePath,
                0,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (handle == null || handle.IsInvalid)
            {
                if (handle != null)
                {
                    handle.Dispose();
                }
                return false;
            }

            using (handle)
            {
                return TryGetHandleMetadata(handle, out vid, out pid, out usagePage, out inLen, out outLen);
            }
        }

        private static bool TryGetHandleMetadata(
            SafeFileHandle handle,
            out ushort vid,
            out ushort pid,
            out ushort usagePage,
            out ushort inLen,
            out ushort outLen)
        {
            vid = 0;
            pid = 0;
            usagePage = 0;
            inLen = 0;
            outLen = 0;

            HIDD_ATTRIBUTES attrs = new HIDD_ATTRIBUTES();
            attrs.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
            if (!HidD_GetAttributes(handle, ref attrs))
            {
                return false;
            }

            vid = attrs.VendorID;
            pid = attrs.ProductID;

            IntPtr preparsedData;
            if (!HidD_GetPreparsedData(handle, out preparsedData) || preparsedData == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                HIDP_CAPS caps;
                int ntStatus = HidP_GetCaps(preparsedData, out caps);
                if (ntStatus != 0x00110000) // HIDP_STATUS_SUCCESS
                {
                    return false;
                }

                usagePage = caps.UsagePage;
                inLen = caps.InputReportByteLength;
                outLen = caps.OutputReportByteLength;
                return true;
            }
            finally
            {
                HidD_FreePreparsedData(preparsedData);
            }
        }

        // ------------------------------------------------------------------
        // Native structs & P/Invoke declarations
        // ------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [DllImport("hid.dll", SetLastError = true)]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = true)]
        private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

        [DllImport("hid.dll", SetLastError = false)]
        private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(
            ref Guid classGuid,
            string enumerator,
            IntPtr hwndParent,
            uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInterfaces(
            IntPtr deviceInfoSet,
            IntPtr deviceInfoData,
            ref Guid interfaceClassGuid,
            uint memberIndex,
            ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(
            IntPtr deviceInfoSet,
            ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
            IntPtr deviceInterfaceDetailData,
            uint deviceInterfaceDetailDataSize,
            out uint requiredSize,
            IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(
            SafeFileHandle hFile,
            IntPtr lpBuffer,
            uint nNumberOfBytesToWrite,
            out uint lpNumberOfBytesWritten,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(
            SafeFileHandle hFile,
            IntPtr lpBuffer,
            uint nNumberOfBytesToRead,
            out uint lpNumberOfBytesRead,
            IntPtr lpOverlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetOverlappedResult(
            SafeFileHandle hFile,
            IntPtr lpOverlapped,
            out uint lpNumberOfBytesTransferred,
            bool bWait);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);
    }
}
