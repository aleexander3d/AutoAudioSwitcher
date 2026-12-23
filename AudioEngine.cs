using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AutoAudioSwitcher
{
    public static class AudioEngine
    {
        private const int DataFlowRender = 0;
        private const int DataFlowCapture = 1;

        private const int RoleConsole = 0;
        private const int RoleMultimedia = 1;
        private const int RoleCommunications = 2;

        private const int DeviceStateActive = 1;
        private const int DeviceStateDisabled = 2;
        private const int DeviceStateNotPresent = 4;
        private const int DeviceStateUnplugged = 8;
        private const int DeviceStateAll = 0x0000000F;

        private const int StgmRead = 0;
        private const ushort VtLpwstr = 31;

        private const string AudioPolicyConfigClassName = "Windows.Media.Internal.AudioPolicyConfig";

        private static readonly Guid ClsidMMDeviceEnumerator = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        private static readonly Guid ClsidPolicyConfigClient = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");

        private static readonly Guid IidAudioPolicyConfig21H2 = new Guid("AB3D4648-E242-459F-B02F-541C70306324");
        private static readonly Guid IidAudioPolicyConfigDownlevel = new Guid("2A59116D-6C4F-45E0-A74F-707E3FEF9258");

        private static PROPERTYKEY PkeyDeviceFriendlyName = new PROPERTYKEY(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
        private static PROPERTYKEY PkeyDeviceDesc = new PROPERTYKEY(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 2);

        public static List<AudioDeviceInfo> GetRenderEndpoints(bool includeUnplugged = true)
        {
            return GetEndpointsByFlow(DataFlowRender, includeUnplugged);
        }

        public static List<AudioDeviceInfo> GetCaptureEndpoints(bool includeUnplugged = true)
        {
            return GetEndpointsByFlow(DataFlowCapture, includeUnplugged);
        }

        private static List<AudioDeviceInfo> GetEndpointsByFlow(int dataFlow, bool includeUnplugged)
        {
            List<AudioDeviceInfo> result = new List<AudioDeviceInfo>();
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;

            try
            {
                enumerator = CreateEnumerator();
                if (enumerator == null)
                {
                    return result;
                }

                string defaultConsoleId = GetDefaultEndpointIdInternal(enumerator, dataFlow, RoleConsole);
                string defaultCommId = GetDefaultEndpointIdInternal(enumerator, dataFlow, RoleCommunications);

                int stateMask = includeUnplugged ? (DeviceStateActive | DeviceStateUnplugged) : DeviceStateActive;
                int hr = enumerator.EnumAudioEndpoints(dataFlow, stateMask, out collection);
                if (hr != 0 || collection == null)
                {
                    return result;
                }

                uint count;
                if (collection.GetCount(out count) != 0)
                {
                    return result;
                }

                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device = null;
                    try
                    {
                        if (collection.Item(i, out device) != 0 || device == null)
                        {
                            continue;
                        }

                        AudioDeviceInfo info = ReadDeviceInfo(device, defaultConsoleId, defaultCommId);
                        if (info != null)
                        {
                            result.Add(info);
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(device);
                    }
                }
            }
            catch
            {
            }
            finally
            {
                SafeReleaseCom(collection);
                SafeReleaseCom(enumerator);
            }

            result.Sort(CompareDevices);
            return result;
        }

        public static bool? IsEndpointActive(string deviceId, string nameFallback)
        {
            return IsEndpointActiveByFlow(DataFlowRender, deviceId, nameFallback);
        }

        public static bool? IsCaptureEndpointActive(string deviceId, string nameFallback)
        {
            return IsEndpointActiveByFlow(DataFlowCapture, deviceId, nameFallback);
        }

        private static bool? IsEndpointActiveByFlow(int dataFlow, string deviceId, string nameFallback)
        {
            if (string.IsNullOrEmpty(deviceId) && string.IsNullOrEmpty(nameFallback))
            {
                return null;
            }

            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;

            try
            {
                enumerator = CreateEnumerator();
                if (enumerator == null)
                {
                    return null;
                }

                // 1. Exact Id lookup first (covers ACTIVE, DISABLED, NOTPRESENT, UNPLUGGED)
                if (!string.IsNullOrEmpty(deviceId))
                {
                    IMMDevice directDevice = null;
                    try
                    {
                        int hr = enumerator.GetDevice(deviceId, out directDevice);
                        if (hr == 0 && directDevice != null)
                        {
                            uint state;
                            if (directDevice.GetState(out state) == 0)
                            {
                                return state == (uint)DeviceStateActive;
                            }
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(directDevice);
                    }
                }

                // 2. Fallback: case-insensitive substring match across all endpoints for this dataFlow
                if (string.IsNullOrEmpty(nameFallback))
                {
                    return null;
                }

                if (enumerator.EnumAudioEndpoints(dataFlow, DeviceStateAll, out collection) != 0 || collection == null)
                {
                    return null;
                }

                uint count;
                if (collection.GetCount(out count) != 0)
                {
                    return null;
                }

                bool matchedAny = false;
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice device = null;
                    try
                    {
                        if (collection.Item(i, out device) != 0 || device == null)
                        {
                            continue;
                        }

                        string name = GetDeviceFriendlyName(device);
                        if (!string.IsNullOrEmpty(name) &&
                            name.IndexOf(nameFallback, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            matchedAny = true;
                            uint state;
                            if (device.GetState(out state) == 0 && state == (uint)DeviceStateActive)
                            {
                                return true;
                            }
                        }
                    }
                    finally
                    {
                        SafeReleaseCom(device);
                    }
                }

                if (matchedAny)
                {
                    return false;
                }
            }
            catch
            {
            }
            finally
            {
                SafeReleaseCom(collection);
                SafeReleaseCom(enumerator);
            }

            return null;
        }

        public static AudioDeviceInfo FindEndpoint(string deviceId, string nameFallback, bool activeOnly = false)
        {
            return FindEndpointByFlow(DataFlowRender, deviceId, nameFallback, activeOnly);
        }

        public static AudioDeviceInfo FindCaptureEndpoint(string deviceId, string nameFallback, bool activeOnly = false)
        {
            return FindEndpointByFlow(DataFlowCapture, deviceId, nameFallback, activeOnly);
        }

        private static AudioDeviceInfo FindEndpointByFlow(int dataFlow, string deviceId, string nameFallback, bool activeOnly)
        {
            if (string.IsNullOrEmpty(deviceId) && string.IsNullOrEmpty(nameFallback))
            {
                return null;
            }

            List<AudioDeviceInfo> endpoints = GetEndpointsByFlow(dataFlow, !activeOnly);

            // 1. Exact ID match
            if (!string.IsNullOrEmpty(deviceId))
            {
                for (int i = 0; i < endpoints.Count; i++)
                {
                    if (string.Equals(endpoints[i].Id, deviceId, StringComparison.OrdinalIgnoreCase))
                    {
                        return endpoints[i];
                    }
                }
            }

            // 2. Case-insensitive substring on FriendlyName (prefer active)
            if (!string.IsNullOrEmpty(nameFallback))
            {
                AudioDeviceInfo inactiveMatch = null;
                for (int i = 0; i < endpoints.Count; i++)
                {
                    AudioDeviceInfo ep = endpoints[i];
                    if (!string.IsNullOrEmpty(ep.FriendlyName) &&
                        ep.FriendlyName.IndexOf(nameFallback, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (ep.IsActive)
                        {
                            return ep;
                        }
                        if (inactiveMatch == null)
                        {
                            inactiveMatch = ep;
                        }
                    }
                }

                if (!activeOnly)
                {
                    return inactiveMatch;
                }
            }

            return null;
        }

        public static AudioDeviceInfo GetDefaultEndpoint(int role)
        {
            return GetDefaultEndpointByFlow(DataFlowRender, role);
        }

        public static AudioDeviceInfo GetDefaultCaptureEndpoint(int role)
        {
            return GetDefaultEndpointByFlow(DataFlowCapture, role);
        }

        private static AudioDeviceInfo GetDefaultEndpointByFlow(int dataFlow, int role)
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;

            try
            {
                enumerator = CreateEnumerator();
                if (enumerator == null)
                {
                    return null;
                }

                string defaultConsoleId = GetDefaultEndpointIdInternal(enumerator, dataFlow, RoleConsole);
                string defaultCommId = GetDefaultEndpointIdInternal(enumerator, dataFlow, RoleCommunications);

                int hr = enumerator.GetDefaultAudioEndpoint(dataFlow, role, out device);
                if (hr != 0 || device == null)
                {
                    return null;
                }

                return ReadDeviceInfo(device, defaultConsoleId, defaultCommId);
            }
            catch
            {
                return null;
            }
            finally
            {
                SafeReleaseCom(device);
                SafeReleaseCom(enumerator);
            }
        }

        public static bool SetDefaultEndpoint(string deviceId, string nameFallback, bool includeCommunications, out string message)
        {
            return SetDefaultEndpointByFlow(DataFlowRender, deviceId, nameFallback, includeCommunications, out message);
        }

        public static bool SetDefaultCaptureEndpoint(string deviceId, string nameFallback, bool includeCommunications, out string message)
        {
            return SetDefaultEndpointByFlow(DataFlowCapture, deviceId, nameFallback, includeCommunications, out message);
        }

        private static bool SetDefaultEndpointByFlow(int dataFlow, string deviceId, string nameFallback, bool includeCommunications, out string message)
        {
            bool isCapture = (dataFlow == DataFlowCapture);
            if (string.IsNullOrEmpty(deviceId) && string.IsNullOrEmpty(nameFallback))
            {
                message = isCapture ? Loc.T("audio.no_mic_device") : Loc.T("audio.no_device");
                return false;
            }

            AudioDeviceInfo target = FindEndpointByFlow(dataFlow, deviceId, nameFallback, true);
            if (target == null)
            {
                AudioDeviceInfo anyMatch = FindEndpointByFlow(dataFlow, deviceId, nameFallback, false);
                if (anyMatch != null)
                {
                    message = Loc.F("audio.device_inactive", anyMatch.FriendlyName);
                }
                else
                {
                    string label = !string.IsNullOrEmpty(nameFallback) ? nameFallback : deviceId;
                    message = Loc.F("audio.device_not_found", label);
                }
                return false;
            }

            AudioDeviceInfo currentConsole = GetDefaultEndpointByFlow(dataFlow, RoleConsole);
            AudioDeviceInfo currentMultimedia = GetDefaultEndpointByFlow(dataFlow, RoleMultimedia);
            AudioDeviceInfo currentComm = includeCommunications ? GetDefaultEndpointByFlow(dataFlow, RoleCommunications) : null;

            bool needConsole = currentConsole == null || !string.Equals(currentConsole.Id, target.Id, StringComparison.OrdinalIgnoreCase);
            bool needMultimedia = currentMultimedia == null || !string.Equals(currentMultimedia.Id, target.Id, StringComparison.OrdinalIgnoreCase);
            bool needComm = includeCommunications && (currentComm == null || !string.Equals(currentComm.Id, target.Id, StringComparison.OrdinalIgnoreCase));

            if (!needConsole && !needMultimedia && !needComm)
            {
                message = Loc.F("audio.already_active", target.FriendlyName);
                return true;
            }

            IPolicyConfig policyConfig = null;
            try
            {
                Type policyType = Type.GetTypeFromCLSID(ClsidPolicyConfigClient);
                if (policyType == null)
                {
                    message = Loc.T("audio.policy_resolve_fail");
                    return false;
                }

                policyConfig = Activator.CreateInstance(policyType) as IPolicyConfig;
                if (policyConfig == null)
                {
                    message = Loc.T("audio.policy_create_fail");
                    return false;
                }

                int hr = 0;
                if (needConsole)
                {
                    hr = policyConfig.SetDefaultEndpoint(target.Id, RoleConsole);
                    if (hr != 0)
                    {
                        message = Loc.F("audio.err_console", hr);
                        return false;
                    }
                }

                if (needMultimedia)
                {
                    hr = policyConfig.SetDefaultEndpoint(target.Id, RoleMultimedia);
                    if (hr != 0)
                    {
                        message = Loc.F("audio.err_multimedia", hr);
                        return false;
                    }
                }

                if (needComm)
                {
                    hr = policyConfig.SetDefaultEndpoint(target.Id, RoleCommunications);
                    if (hr != 0)
                    {
                        message = Loc.F("audio.err_comm", hr);
                        return false;
                    }
                }

                message = isCapture
                    ? Loc.F("audio.mic_switched_to", target.FriendlyName)
                    : Loc.F("audio.switched_to", target.FriendlyName);
                return true;
            }
            catch (Exception ex)
            {
                message = Loc.F("audio.switch_error", ex.Message);
                return false;
            }
            finally
            {
                SafeReleaseCom(policyConfig);
            }
        }

        public static bool ClearAllPersistedAppEndpoints(out string message)
        {
            IntPtr hstring = IntPtr.Zero;
            IntPtr factoryPtr = IntPtr.Zero;
            object factoryObj = null;

            try
            {
                int hrCreate = WindowsCreateString(AudioPolicyConfigClassName, AudioPolicyConfigClassName.Length, out hstring);
                if (hrCreate != 0 || hstring == IntPtr.Zero)
                {
                    message = Loc.F("audio.win_create_string_fail", hrCreate);
                    return false;
                }

                bool use21H2 = false;
                Guid iid = IidAudioPolicyConfig21H2;
                int hrFactory = RoGetActivationFactory(hstring, ref iid, out factoryPtr);
                if (hrFactory == 0 && factoryPtr != IntPtr.Zero)
                {
                    use21H2 = true;
                }
                else
                {
                    iid = IidAudioPolicyConfigDownlevel;
                    hrFactory = RoGetActivationFactory(hstring, ref iid, out factoryPtr);
                    if (hrFactory != 0 || factoryPtr == IntPtr.Zero)
                    {
                        message = Loc.F("audio.ro_factory_fail", hrFactory);
                        return false;
                    }
                }

                factoryObj = Marshal.GetObjectForIUnknown(factoryPtr);
                int hrClear;
                string variantLabel;

                if (use21H2)
                {
                    IAudioPolicyConfigFactory21H2 f21 = factoryObj as IAudioPolicyConfigFactory21H2;
                    if (f21 == null)
                    {
                        message = Loc.T("audio.cast_21h2_fail");
                        return false;
                    }
                    hrClear = f21.ClearAllPersistedApplicationDefaultEndpoints();
                    variantLabel = "21H2+";
                }
                else
                {
                    IAudioPolicyConfigFactoryDownlevel fDown = factoryObj as IAudioPolicyConfigFactoryDownlevel;
                    if (fDown == null)
                    {
                        message = Loc.T("audio.cast_downlevel_fail");
                        return false;
                    }
                    hrClear = fDown.ClearAllPersistedApplicationDefaultEndpoints();
                    variantLabel = "Downlevel";
                }

                if (hrClear != 0)
                {
                    message = Loc.F("audio.clear_fail", variantLabel, hrClear);
                    return false;
                }

                message = Loc.F("audio.clear_ok", variantLabel);
                return true;
            }
            catch (Exception ex)
            {
                message = Loc.F("audio.clear_error", ex.Message);
                return false;
            }
            finally
            {
                SafeReleaseCom(factoryObj);
                if (factoryPtr != IntPtr.Zero)
                {
                    Marshal.Release(factoryPtr);
                }
                if (hstring != IntPtr.Zero)
                {
                    WindowsDeleteString(hstring);
                }
            }
        }

        private static IMMDeviceEnumerator CreateEnumerator()
        {
            Type enumType = Type.GetTypeFromCLSID(ClsidMMDeviceEnumerator);
            if (enumType == null)
            {
                return null;
            }
            return Activator.CreateInstance(enumType) as IMMDeviceEnumerator;
        }

        private static string GetDefaultEndpointIdInternal(IMMDeviceEnumerator enumerator, int dataFlow, int role)
        {
            IMMDevice device = null;
            try
            {
                int hr = enumerator.GetDefaultAudioEndpoint(dataFlow, role, out device);
                if (hr != 0 || device == null)
                {
                    return "";
                }

                string id;
                if (device.GetId(out id) == 0 && id != null)
                {
                    return id;
                }
                return "";
            }
            catch
            {
                return "";
            }
            finally
            {
                SafeReleaseCom(device);
            }
        }

        private static AudioDeviceInfo ReadDeviceInfo(IMMDevice device, string defaultConsoleId, string defaultCommId)
        {
            string id;
            if (device.GetId(out id) != 0 || string.IsNullOrEmpty(id))
            {
                return null;
            }

            uint state = 0;
            device.GetState(out state);

            string friendlyName = GetDeviceFriendlyName(device);
            if (string.IsNullOrEmpty(friendlyName))
            {
                friendlyName = id;
            }

            AudioDeviceInfo info = new AudioDeviceInfo();
            info.Id = id;
            info.FriendlyName = friendlyName;
            info.IsActive = state == (uint)DeviceStateActive;
            info.IsDefaultConsole = !string.IsNullOrEmpty(defaultConsoleId) &&
                string.Equals(id, defaultConsoleId, StringComparison.OrdinalIgnoreCase);
            info.IsDefaultComm = !string.IsNullOrEmpty(defaultCommId) &&
                string.Equals(id, defaultCommId, StringComparison.OrdinalIgnoreCase);
            return info;
        }

        private static string GetDeviceFriendlyName(IMMDevice device)
        {
            IPropertyStore store = null;
            try
            {
                int hr = device.OpenPropertyStore(StgmRead, out store);
                if (hr != 0 || store == null)
                {
                    return "";
                }

                string name = ReadPropertyString(store, ref PkeyDeviceFriendlyName);
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }

                return ReadPropertyString(store, ref PkeyDeviceDesc);
            }
            catch
            {
                return "";
            }
            finally
            {
                SafeReleaseCom(store);
            }
        }

        private static string ReadPropertyString(IPropertyStore store, ref PROPERTYKEY key)
        {
            PROPVARIANT pv = new PROPVARIANT();
            try
            {
                int hr = store.GetValue(ref key, out pv);
                if (hr == 0 && pv.vt == VtLpwstr && pv.ptr != IntPtr.Zero)
                {
                    string s = Marshal.PtrToStringUni(pv.ptr);
                    if (s != null)
                    {
                        return s;
                    }
                }
                return "";
            }
            finally
            {
                PropVariantClear(ref pv);
            }
        }

        private static int CompareDevices(AudioDeviceInfo a, AudioDeviceInfo b)
        {
            if (a.IsActive != b.IsActive)
            {
                return a.IsActive ? -1 : 1;
            }
            return string.Compare(a.FriendlyName, b.FriendlyName, StringComparison.OrdinalIgnoreCase);
        }

        private static void SafeReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try
                {
                    Marshal.ReleaseComObject(obj);
                }
                catch
                {
                }
            }
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int WindowsCreateString(
            [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
            int length,
            out IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll", PreserveSig = true)]
        private static extern int RoGetActivationFactory(
            IntPtr activatableClassId,
            ref Guid iid,
            out IntPtr factory);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;

            public PROPERTYKEY(Guid fmtid, uint pid)
            {
                this.fmtid = fmtid;
                this.pid = pid;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPVARIANT
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public IntPtr ptr;
            public IntPtr ptr2;
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);

            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);

            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

            [PreserveSig]
            int RegisterEndpointNotificationCallback(IntPtr client);

            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport]
        [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig]
            int GetCount(out uint count);

            [PreserveSig]
            int Item(uint index, out IMMDevice device);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);

            [PreserveSig]
            int OpenPropertyStore(int stgmAccess, out IPropertyStore properties);

            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

            [PreserveSig]
            int GetState(out uint state);
        }

        [ComImport]
        [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig]
            int GetCount(out uint count);

            [PreserveSig]
            int GetAt(uint propIndex, out PROPERTYKEY key);

            [PreserveSig]
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);

            [PreserveSig]
            int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);

            [PreserveSig]
            int Commit();
        }

        [ComImport]
        [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig]
            int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr ppFormat);

            [PreserveSig]
            int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr ppFormat);

            [PreserveSig]
            int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);

            [PreserveSig]
            int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);

            [PreserveSig]
            int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);

            [PreserveSig]
            int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pmftPeriod);

            [PreserveSig]
            int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);

            [PreserveSig]
            int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr mode);

            [PreserveSig]
            int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);

            [PreserveSig]
            int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, IntPtr key, IntPtr pv);

            [PreserveSig]
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int role);

            [PreserveSig]
            int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
        }

        [ComImport]
        [Guid("AB3D4648-E242-459F-B02F-541C70306324")]
        [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        private interface IAudioPolicyConfigFactory21H2
        {
            [PreserveSig] int __incomplete__01();
            [PreserveSig] int __incomplete__02();
            [PreserveSig] int __incomplete__03();
            [PreserveSig] int __incomplete__04();
            [PreserveSig] int __incomplete__05();
            [PreserveSig] int __incomplete__06();
            [PreserveSig] int __incomplete__07();
            [PreserveSig] int __incomplete__08();
            [PreserveSig] int __incomplete__09();
            [PreserveSig] int __incomplete__10();
            [PreserveSig] int __incomplete__11();
            [PreserveSig] int __incomplete__12();
            [PreserveSig] int __incomplete__13();
            [PreserveSig] int __incomplete__14();
            [PreserveSig] int __incomplete__15();
            [PreserveSig] int __incomplete__16();
            [PreserveSig] int __incomplete__17();
            [PreserveSig] int __incomplete__18();
            [PreserveSig] int __incomplete__19();
            [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, IntPtr deviceId);
            [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, out IntPtr deviceId);
            [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
        }

        [ComImport]
        [Guid("2A59116D-6C4F-45E0-A74F-707E3FEF9258")]
        [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        private interface IAudioPolicyConfigFactoryDownlevel
        {
            [PreserveSig] int __incomplete__01();
            [PreserveSig] int __incomplete__02();
            [PreserveSig] int __incomplete__03();
            [PreserveSig] int __incomplete__04();
            [PreserveSig] int __incomplete__05();
            [PreserveSig] int __incomplete__06();
            [PreserveSig] int __incomplete__07();
            [PreserveSig] int __incomplete__08();
            [PreserveSig] int __incomplete__09();
            [PreserveSig] int __incomplete__10();
            [PreserveSig] int __incomplete__11();
            [PreserveSig] int __incomplete__12();
            [PreserveSig] int __incomplete__13();
            [PreserveSig] int __incomplete__14();
            [PreserveSig] int __incomplete__15();
            [PreserveSig] int __incomplete__16();
            [PreserveSig] int __incomplete__17();
            [PreserveSig] int __incomplete__18();
            [PreserveSig] int __incomplete__19();
            [PreserveSig] int SetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, IntPtr deviceId);
            [PreserveSig] int GetPersistedDefaultAudioEndpoint(uint processId, int flow, int role, out IntPtr deviceId);
            [PreserveSig] int ClearAllPersistedApplicationDefaultEndpoints();
        }
    }
}
