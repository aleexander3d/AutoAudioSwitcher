using System;
using System.Collections.Generic;

namespace AutoAudioSwitcher
{
    public enum HeadsetConnectionState
    {
        Unknown = 0,
        Disconnected = 1,
        Connected = 2
    }

    public enum DetectionMode
    {
        Auto = 0,
        WindowsEndpoint = 1,
        HidDongle = 2,
        AlwaysActive = 3
    }

    public enum ConditionType
    {
        DoNotOverride = 0,
        OnlySwitchFrom = 1,
        ForceOverride = 2
    }

    public sealed class AudioDeviceInfo
    {
        public string Id;
        public string FriendlyName;
        public bool IsActive;
        public bool IsDefaultConsole;
        public bool IsDefaultComm;

        public AudioDeviceInfo()
        {
            this.Id = "";
            this.FriendlyName = "";
            this.IsActive = false;
            this.IsDefaultConsole = false;
            this.IsDefaultComm = false;
        }

        public override string ToString()
        {
            return this.FriendlyName;
        }
    }

    public sealed class HidDongleInfo
    {
        public string ProfileId;
        public string DisplayName;
        public string Brand;
        public ushort VendorId;
        public ushort ProductId;
        public string DevicePath;

        public HidDongleInfo()
        {
            this.ProfileId = "";
            this.DisplayName = "";
            this.Brand = "";
            this.VendorId = 0;
            this.ProductId = 0;
            this.DevicePath = "";
        }

        public override string ToString()
        {
            return this.DisplayName;
        }
    }

    public sealed class DetectionStatus
    {
        public HeadsetConnectionState State;
        public string MethodUsed;
        public string Detail;
        public int? BatteryPercent;
        public string MatchedProfileName;

        public DetectionStatus()
        {
            this.State = HeadsetConnectionState.Unknown;
            this.MethodUsed = "";
            this.Detail = "";
            this.BatteryPercent = null;
            this.MatchedProfileName = "";
        }
    }

    public sealed class PriorityDeviceRule
    {
        public string DeviceId;
        public string NameFallback;
        public DetectionMode DetectionMode;
        public string HidProfileId;
        public bool Enabled;

        public PriorityDeviceRule()
        {
            this.DeviceId = "";
            this.NameFallback = "";
            this.DetectionMode = DetectionMode.Auto;
            this.HidProfileId = "";
            this.Enabled = true;
        }
    }

    public sealed class ConditionalRule
    {
        public string TargetDeviceId;
        public string TargetNameFallback;
        public ConditionType Condition;
        public string ReferenceDeviceId;
        public string ReferenceNameFallback;
        public bool Enabled;

        public ConditionalRule()
        {
            this.TargetDeviceId = "";
            this.TargetNameFallback = "";
            this.Condition = ConditionType.DoNotOverride;
            this.ReferenceDeviceId = "";
            this.ReferenceNameFallback = "";
            this.Enabled = true;
        }
    }

    public sealed class DeviceLiveState
    {
        public PriorityDeviceRule Rule;
        public DetectionStatus Status;
        public bool BlockedByCondition;
        public string BlockReason;

        public DeviceLiveState()
        {
            this.Rule = null;
            this.Status = null;
            this.BlockedByCondition = false;
            this.BlockReason = "";
        }
    }

    public sealed class EvaluationResult
    {
        public PriorityDeviceRule Winner;
        public DetectionStatus WinnerStatus;
        public string Reason;
        public List<DeviceLiveState> Devices;

        public EvaluationResult()
        {
            this.Winner = null;
            this.WinnerStatus = null;
            this.Reason = "";
            this.Devices = new List<DeviceLiveState>();
        }
    }

    public sealed class AppConfig
    {
        public string HeadsetDeviceId;
        public string HeadsetNameFallback;
        public string SpeakersDeviceId;
        public string SpeakersNameFallback;
        public DetectionMode DetectionMode;
        public string HidProfileId;
        public bool SwitchCommunications;
        public bool AutoResetPinnedApps;
        public int PollIntervalMs;
        public bool AutoSwitchEnabled;
        public bool HasCompletedSetup;
        public string Language;
        public bool AutoSwitchMic;
        public string PrimaryMicDeviceId;
        public string PrimaryMicNameFallback;
        public string FallbackMicDeviceId;
        public string FallbackMicNameFallback;
        public string HotkeyPreset;
        public bool ShowSwitchNotifications;
        public string LockedOutputDeviceId;
        public string LockedOutputNameFallback;
        public string LockedMicDeviceId;
        public string LockedMicNameFallback;
        public List<PriorityDeviceRule> PriorityDevices;
        public List<ConditionalRule> ConditionalRules;
        public List<PriorityDeviceRule> MicPriorityDevices;
        public List<ConditionalRule> MicConditionalRules;

        public AppConfig()
        {
            this.HeadsetDeviceId = "";
            this.HeadsetNameFallback = "";
            this.SpeakersDeviceId = "";
            this.SpeakersNameFallback = "";
            this.DetectionMode = DetectionMode.Auto;
            this.HidProfileId = "";
            this.SwitchCommunications = true;
            this.AutoResetPinnedApps = false;
            this.PollIntervalMs = 1500;
            this.AutoSwitchEnabled = true;
            this.HasCompletedSetup = false;
            this.Language = "auto";
            this.AutoSwitchMic = false;
            this.PrimaryMicDeviceId = "";
            this.PrimaryMicNameFallback = "";
            this.FallbackMicDeviceId = "";
            this.FallbackMicNameFallback = "";
            this.HotkeyPreset = "Ctrl+Alt+A";
            this.ShowSwitchNotifications = false;
            this.LockedOutputDeviceId = "";
            this.LockedOutputNameFallback = "";
            this.LockedMicDeviceId = "";
            this.LockedMicNameFallback = "";
            this.PriorityDevices = new List<PriorityDeviceRule>();
            this.ConditionalRules = new List<ConditionalRule>();
            this.MicPriorityDevices = new List<PriorityDeviceRule>();
            this.MicConditionalRules = new List<ConditionalRule>();
        }
    }
}
