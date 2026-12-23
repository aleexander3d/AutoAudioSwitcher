using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace AutoAudioSwitcher
{
    public static class ConfigStore
    {
        private const string ConfigFileName = "config.ini";
        private const string AppFolderName = "AutoAudioSwitcher";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AutoAudioSwitcher";
        private const int DefaultPollIntervalMs = 1500;
        private const int MinPollIntervalMs = 250;
        private const int MaxPollIntervalMs = 60000;

        private static readonly object _syncLock = new object();
        private static string _cachedConfigPath;

        public static string GetConfigPath()
        {
            lock (_syncLock)
            {
                if (!string.IsNullOrEmpty(_cachedConfigPath))
                {
                    return _cachedConfigPath;
                }

                string exeDir = GetExecutableDirectory();
                if (!string.IsNullOrEmpty(exeDir) && IsDirectoryWritable(exeDir))
                {
                    _cachedConfigPath = Path.Combine(exeDir, ConfigFileName);
                    return _cachedConfigPath;
                }

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string fallbackDir = Path.Combine(appData, AppFolderName);
                try
                {
                    if (!Directory.Exists(fallbackDir))
                    {
                        Directory.CreateDirectory(fallbackDir);
                    }
                }
                catch
                {
                }

                _cachedConfigPath = Path.Combine(fallbackDir, ConfigFileName);
                return _cachedConfigPath;
            }
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            string path = GetConfigPath();

            bool hasPriorityCount = false;
            int priorityCount = 0;
            Dictionary<int, PriorityDeviceRule> priorityMap = new Dictionary<int, PriorityDeviceRule>();

            bool hasRuleCount = false;
            int ruleCount = 0;
            Dictionary<int, ConditionalRule> ruleMap = new Dictionary<int, ConditionalRule>();

            bool hasMicPriorityCount = false;
            int micPriorityCount = 0;
            Dictionary<int, PriorityDeviceRule> micPriorityMap = new Dictionary<int, PriorityDeviceRule>();

            bool hasMicRuleCount = false;
            int micRuleCount = 0;
            Dictionary<int, ConditionalRule> micRuleMap = new Dictionary<int, ConditionalRule>();

            try
            {
                if (!File.Exists(path))
                {
                    return cfg;
                }

                string[] lines;
                lock (_syncLock)
                {
                    lines = File.ReadAllLines(path, Encoding.UTF8);
                }

                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line == null)
                    {
                        continue;
                    }

                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";") || trimmed.StartsWith("["))
                    {
                        continue;
                    }

                    int eqIndex = trimmed.IndexOf('=');
                    if (eqIndex <= 0)
                    {
                        continue;
                    }

                    string key = trimmed.Substring(0, eqIndex).Trim();
                    string value = trimmed.Substring(eqIndex + 1).Trim();

                    if (string.Equals(key, "PriorityCount", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(value, out n) && n >= 0)
                        {
                            hasPriorityCount = true;
                            priorityCount = n;
                        }
                    }
                    else if (key.StartsWith("Priority.", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyPrioritySetting(priorityMap, key, value);
                    }
                    else if (string.Equals(key, "RuleCount", StringComparison.OrdinalIgnoreCase))
                    {
                        int m;
                        if (int.TryParse(value, out m) && m >= 0)
                        {
                            hasRuleCount = true;
                            ruleCount = m;
                        }
                    }
                    else if (key.StartsWith("Rule.", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyConditionalRuleSetting(ruleMap, key, value);
                    }
                    else if (string.Equals(key, "MicPriorityCount", StringComparison.OrdinalIgnoreCase))
                    {
                        int mn;
                        if (int.TryParse(value, out mn) && mn >= 0)
                        {
                            hasMicPriorityCount = true;
                            micPriorityCount = mn;
                        }
                    }
                    else if (key.StartsWith("MicPriority.", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyPrioritySetting(micPriorityMap, key, value);
                    }
                    else if (string.Equals(key, "MicRuleCount", StringComparison.OrdinalIgnoreCase))
                    {
                        int mm;
                        if (int.TryParse(value, out mm) && mm >= 0)
                        {
                            hasMicRuleCount = true;
                            micRuleCount = mm;
                        }
                    }
                    else if (key.StartsWith("MicRule.", StringComparison.OrdinalIgnoreCase))
                    {
                        ApplyConditionalRuleSetting(micRuleMap, key, value);
                    }
                    else
                    {
                        ApplySetting(cfg, key, value);
                    }
                }
            }
            catch
            {
                return new AppConfig();
            }

            PopulatePriorityList(cfg.PriorityDevices, hasPriorityCount, priorityCount, priorityMap);
            PopulateConditionalRuleList(cfg.ConditionalRules, hasRuleCount, ruleCount, ruleMap);
            PopulatePriorityList(cfg.MicPriorityDevices, hasMicPriorityCount, micPriorityCount, micPriorityMap);
            PopulateConditionalRuleList(cfg.MicConditionalRules, hasMicRuleCount, micRuleCount, micRuleMap);

            // Automatic migration from v1 legacy Headset/Speakers fields
            if (!hasPriorityCount && cfg.PriorityDevices.Count == 0)
            {
                bool hasHeadset = !string.IsNullOrEmpty(cfg.HeadsetDeviceId) || !string.IsNullOrEmpty(cfg.HeadsetNameFallback);
                bool hasSpeakers = !string.IsNullOrEmpty(cfg.SpeakersDeviceId) || !string.IsNullOrEmpty(cfg.SpeakersNameFallback);
                if (hasHeadset)
                {
                    PriorityDeviceRule headsetRule = new PriorityDeviceRule();
                    headsetRule.DeviceId = cfg.HeadsetDeviceId ?? "";
                    headsetRule.NameFallback = cfg.HeadsetNameFallback ?? "";
                    headsetRule.DetectionMode = cfg.DetectionMode;
                    headsetRule.HidProfileId = cfg.HidProfileId ?? "";
                    headsetRule.Enabled = true;
                    cfg.PriorityDevices.Add(headsetRule);
                }
                if (hasSpeakers)
                {
                    PriorityDeviceRule speakersRule = new PriorityDeviceRule();
                    speakersRule.DeviceId = cfg.SpeakersDeviceId ?? "";
                    speakersRule.NameFallback = cfg.SpeakersNameFallback ?? "";
                    speakersRule.DetectionMode = DetectionMode.AlwaysActive;
                    speakersRule.HidProfileId = "";
                    speakersRule.Enabled = true;
                    cfg.PriorityDevices.Add(speakersRule);
                }
            }

            // Automatic migration from v3 legacy PrimaryMic/FallbackMic fields
            if (!hasMicPriorityCount && cfg.MicPriorityDevices.Count == 0)
            {
                bool hasPrimaryMic = !string.IsNullOrEmpty(cfg.PrimaryMicDeviceId) || !string.IsNullOrEmpty(cfg.PrimaryMicNameFallback);
                bool hasFallbackMic = !string.IsNullOrEmpty(cfg.FallbackMicDeviceId) || !string.IsNullOrEmpty(cfg.FallbackMicNameFallback);
                if (hasPrimaryMic)
                {
                    PriorityDeviceRule primaryMicRule = new PriorityDeviceRule();
                    primaryMicRule.DeviceId = cfg.PrimaryMicDeviceId ?? "";
                    primaryMicRule.NameFallback = cfg.PrimaryMicNameFallback ?? "";
                    primaryMicRule.DetectionMode = DetectionMode.Auto;
                    primaryMicRule.HidProfileId = "";
                    primaryMicRule.Enabled = true;
                    cfg.MicPriorityDevices.Add(primaryMicRule);
                }
                if (hasFallbackMic)
                {
                    PriorityDeviceRule fallbackMicRule = new PriorityDeviceRule();
                    fallbackMicRule.DeviceId = cfg.FallbackMicDeviceId ?? "";
                    fallbackMicRule.NameFallback = cfg.FallbackMicNameFallback ?? "";
                    fallbackMicRule.DetectionMode = DetectionMode.AlwaysActive;
                    fallbackMicRule.HidProfileId = "";
                    fallbackMicRule.Enabled = true;
                    cfg.MicPriorityDevices.Add(fallbackMicRule);
                }
            }

            return cfg;
        }

        public static void Save(AppConfig cfg)
        {
            if (cfg == null)
            {
                throw new ArgumentNullException("cfg");
            }

            string path = GetConfigPath();
            string dir = Path.GetDirectoryName(path);

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# AutoAudioSwitcher configuration");
            sb.AppendLine("HeadsetDeviceId=" + SanitizeValue(cfg.HeadsetDeviceId));
            sb.AppendLine("HeadsetNameFallback=" + SanitizeValue(cfg.HeadsetNameFallback));
            sb.AppendLine("SpeakersDeviceId=" + SanitizeValue(cfg.SpeakersDeviceId));
            sb.AppendLine("SpeakersNameFallback=" + SanitizeValue(cfg.SpeakersNameFallback));
            sb.AppendLine("DetectionMode=" + cfg.DetectionMode.ToString());
            sb.AppendLine("HidProfileId=" + SanitizeValue(cfg.HidProfileId));
            sb.AppendLine("SwitchCommunications=" + (cfg.SwitchCommunications ? "true" : "false"));
            sb.AppendLine("AutoResetPinnedApps=" + (cfg.AutoResetPinnedApps ? "true" : "false"));
            sb.AppendLine("PollIntervalMs=" + ClampPollInterval(cfg.PollIntervalMs).ToString());
            sb.AppendLine("AutoSwitchEnabled=" + (cfg.AutoSwitchEnabled ? "true" : "false"));
            sb.AppendLine("HasCompletedSetup=" + (cfg.HasCompletedSetup ? "true" : "false"));
            sb.AppendLine("Language=" + NormalizeLanguage(cfg.Language));
            sb.AppendLine("AutoSwitchMic=" + (cfg.AutoSwitchMic ? "true" : "false"));
            sb.AppendLine("PrimaryMicDeviceId=" + SanitizeValue(cfg.PrimaryMicDeviceId));
            sb.AppendLine("PrimaryMicNameFallback=" + SanitizeValue(cfg.PrimaryMicNameFallback));
            sb.AppendLine("FallbackMicDeviceId=" + SanitizeValue(cfg.FallbackMicDeviceId));
            sb.AppendLine("FallbackMicNameFallback=" + SanitizeValue(cfg.FallbackMicNameFallback));
            sb.AppendLine("HotkeyPreset=" + NormalizeHotkeyPreset(cfg.HotkeyPreset));
            sb.AppendLine("ShowSwitchNotifications=" + (cfg.ShowSwitchNotifications ? "true" : "false"));
            sb.AppendLine("LockedOutputDeviceId=" + SanitizeValue(cfg.LockedOutputDeviceId));
            sb.AppendLine("LockedOutputNameFallback=" + SanitizeValue(cfg.LockedOutputNameFallback));
            sb.AppendLine("LockedMicDeviceId=" + SanitizeValue(cfg.LockedMicDeviceId));
            sb.AppendLine("LockedMicNameFallback=" + SanitizeValue(cfg.LockedMicNameFallback));

            AppendPriorityList(sb, "Priority", cfg.PriorityDevices);
            AppendConditionalRuleList(sb, "Rule", cfg.ConditionalRules);
            AppendPriorityList(sb, "MicPriority", cfg.MicPriorityDevices);
            AppendConditionalRuleList(sb, "MicRule", cfg.MicConditionalRules);

            byte[] bytes = new UTF8Encoding(false).GetBytes(sb.ToString());

            lock (_syncLock)
            {
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = path + ".tmp";
                try
                {
                    using (FileStream fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }

                    if (File.Exists(path))
                    {
                        try
                        {
                            File.Replace(tempPath, path, null);
                        }
                        catch
                        {
                            File.Copy(tempPath, path, true);
                            TryDeleteFile(tempPath);
                        }
                    }
                    else
                    {
                        File.Move(tempPath, path);
                    }
                }
                catch
                {
                    TryDeleteFile(tempPath);
                    throw;
                }
            }
        }

        public static bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }

                    object raw = key.GetValue(RunValueName);
                    string val = raw as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetStartupEnabled(bool enabled)
        {
            if (enabled)
            {
                string exePath = GetExecutablePath();
                if (string.IsNullOrEmpty(exePath))
                {
                    return;
                }

                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key != null)
                    {
                        key.SetValue(RunValueName, "\"" + exePath + "\"", RegistryValueKind.String);
                    }
                }
            }
            else
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null)
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                }
            }
        }

        private static void ApplySetting(AppConfig cfg, string key, string value)
        {
            if (string.Equals(key, "HeadsetDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.HeadsetDeviceId = value;
            }
            else if (string.Equals(key, "HeadsetNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.HeadsetNameFallback = value;
            }
            else if (string.Equals(key, "SpeakersDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.SpeakersDeviceId = value;
            }
            else if (string.Equals(key, "SpeakersNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.SpeakersNameFallback = value;
            }
            else if (string.Equals(key, "DetectionMode", StringComparison.OrdinalIgnoreCase))
            {
                DetectionMode parsedMode;
                if (TryParseDetectionMode(value, out parsedMode))
                {
                    cfg.DetectionMode = parsedMode;
                }
            }
            else if (string.Equals(key, "HidProfileId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.HidProfileId = value;
            }
            else if (string.Equals(key, "SwitchCommunications", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.SwitchCommunications = b;
                }
            }
            else if (string.Equals(key, "AutoResetPinnedApps", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.AutoResetPinnedApps = b;
                }
            }
            else if (string.Equals(key, "PollIntervalMs", StringComparison.OrdinalIgnoreCase))
            {
                int ms;
                if (int.TryParse(value, out ms))
                {
                    cfg.PollIntervalMs = ClampPollInterval(ms);
                }
            }
            else if (string.Equals(key, "AutoSwitchEnabled", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.AutoSwitchEnabled = b;
                }
            }
            else if (string.Equals(key, "HasCompletedSetup", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.HasCompletedSetup = b;
                }
            }
            else if (string.Equals(key, "Language", StringComparison.OrdinalIgnoreCase))
            {
                cfg.Language = NormalizeLanguage(value);
            }
            else if (string.Equals(key, "AutoSwitchMic", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.AutoSwitchMic = b;
                }
            }
            else if (string.Equals(key, "PrimaryMicDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.PrimaryMicDeviceId = value;
            }
            else if (string.Equals(key, "PrimaryMicNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.PrimaryMicNameFallback = value;
            }
            else if (string.Equals(key, "FallbackMicDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.FallbackMicDeviceId = value;
            }
            else if (string.Equals(key, "FallbackMicNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.FallbackMicNameFallback = value;
            }
            else if (string.Equals(key, "HotkeyPreset", StringComparison.OrdinalIgnoreCase))
            {
                cfg.HotkeyPreset = NormalizeHotkeyPreset(value);
            }
            else if (string.Equals(key, "ShowSwitchNotifications", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    cfg.ShowSwitchNotifications = b;
                }
            }
            else if (string.Equals(key, "LockedOutputDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.LockedOutputDeviceId = value;
            }
            else if (string.Equals(key, "LockedOutputNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.LockedOutputNameFallback = value;
            }
            else if (string.Equals(key, "LockedMicDeviceId", StringComparison.OrdinalIgnoreCase))
            {
                cfg.LockedMicDeviceId = value;
            }
            else if (string.Equals(key, "LockedMicNameFallback", StringComparison.OrdinalIgnoreCase))
            {
                cfg.LockedMicNameFallback = value;
            }
        }

        private static bool TryParseBool(string value, out bool result)
        {
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase))
            {
                result = true;
                return true;
            }

            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "0", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "no", StringComparison.OrdinalIgnoreCase))
            {
                result = false;
                return true;
            }

            result = false;
            return false;
        }

        private static void ApplyPrioritySetting(Dictionary<int, PriorityDeviceRule> map, string key, string value)
        {
            // Expected: Priority.<index>.<field>
            int firstDot = key.IndexOf('.');
            if (firstDot < 0)
            {
                return;
            }
            int secondDot = key.IndexOf('.', firstDot + 1);
            if (secondDot <= firstDot + 1 || secondDot >= key.Length - 1)
            {
                return;
            }

            string indexStr = key.Substring(firstDot + 1, secondDot - firstDot - 1);
            int index;
            if (!int.TryParse(indexStr, out index) || index < 0)
            {
                return;
            }

            PriorityDeviceRule rule;
            if (!map.TryGetValue(index, out rule))
            {
                rule = new PriorityDeviceRule();
                map[index] = rule;
            }

            string field = key.Substring(secondDot + 1);
            if (string.Equals(field, "DeviceId", StringComparison.OrdinalIgnoreCase))
            {
                rule.DeviceId = value;
            }
            else if (string.Equals(field, "Name", StringComparison.OrdinalIgnoreCase))
            {
                rule.NameFallback = value;
            }
            else if (string.Equals(field, "Mode", StringComparison.OrdinalIgnoreCase))
            {
                DetectionMode parsedMode;
                if (TryParseDetectionMode(value, out parsedMode))
                {
                    rule.DetectionMode = parsedMode;
                }
            }
            else if (string.Equals(field, "HidProfile", StringComparison.OrdinalIgnoreCase))
            {
                rule.HidProfileId = value;
            }
            else if (string.Equals(field, "Enabled", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    rule.Enabled = b;
                }
            }
        }

        private static void ApplyConditionalRuleSetting(Dictionary<int, ConditionalRule> map, string key, string value)
        {
            // Expected: Rule.<index>.<field>
            int firstDot = key.IndexOf('.');
            if (firstDot < 0)
            {
                return;
            }
            int secondDot = key.IndexOf('.', firstDot + 1);
            if (secondDot <= firstDot + 1 || secondDot >= key.Length - 1)
            {
                return;
            }

            string indexStr = key.Substring(firstDot + 1, secondDot - firstDot - 1);
            int index;
            if (!int.TryParse(indexStr, out index) || index < 0)
            {
                return;
            }

            ConditionalRule rule;
            if (!map.TryGetValue(index, out rule))
            {
                rule = new ConditionalRule();
                map[index] = rule;
            }

            string field = key.Substring(secondDot + 1);
            if (string.Equals(field, "TargetId", StringComparison.OrdinalIgnoreCase))
            {
                rule.TargetDeviceId = value;
            }
            else if (string.Equals(field, "TargetName", StringComparison.OrdinalIgnoreCase))
            {
                rule.TargetNameFallback = value;
            }
            else if (string.Equals(field, "Condition", StringComparison.OrdinalIgnoreCase))
            {
                ConditionType parsedCond;
                if (TryParseConditionType(value, out parsedCond))
                {
                    rule.Condition = parsedCond;
                }
            }
            else if (string.Equals(field, "RefId", StringComparison.OrdinalIgnoreCase))
            {
                rule.ReferenceDeviceId = value;
            }
            else if (string.Equals(field, "RefName", StringComparison.OrdinalIgnoreCase))
            {
                rule.ReferenceNameFallback = value;
            }
            else if (string.Equals(field, "Enabled", StringComparison.OrdinalIgnoreCase))
            {
                bool b;
                if (TryParseBool(value, out b))
                {
                    rule.Enabled = b;
                }
            }
        }

        private static void AppendPriorityList(StringBuilder sb, string sectionName, List<PriorityDeviceRule> list)
        {
            List<PriorityDeviceRule> priorities = list ?? new List<PriorityDeviceRule>();
            int validCount = 0;
            for (int i = 0; i < priorities.Count; i++)
            {
                if (priorities[i] != null)
                {
                    validCount++;
                }
            }
            sb.AppendLine(sectionName + "Count=" + validCount.ToString());
            int idx = 0;
            for (int i = 0; i < priorities.Count; i++)
            {
                PriorityDeviceRule p = priorities[i];
                if (p == null)
                {
                    continue;
                }
                string prefix = sectionName + "." + idx.ToString() + ".";
                sb.AppendLine(prefix + "DeviceId=" + SanitizeValue(p.DeviceId));
                sb.AppendLine(prefix + "Name=" + SanitizeValue(p.NameFallback));
                sb.AppendLine(prefix + "Mode=" + p.DetectionMode.ToString());
                sb.AppendLine(prefix + "HidProfile=" + SanitizeValue(p.HidProfileId));
                sb.AppendLine(prefix + "Enabled=" + (p.Enabled ? "true" : "false"));
                idx++;
            }
        }

        private static void AppendConditionalRuleList(StringBuilder sb, string sectionName, List<ConditionalRule> list)
        {
            List<ConditionalRule> rules = list ?? new List<ConditionalRule>();
            int validCount = 0;
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i] != null)
                {
                    validCount++;
                }
            }
            sb.AppendLine(sectionName + "Count=" + validCount.ToString());
            int idx = 0;
            for (int i = 0; i < rules.Count; i++)
            {
                ConditionalRule r = rules[i];
                if (r == null)
                {
                    continue;
                }
                string prefix = sectionName + "." + idx.ToString() + ".";
                sb.AppendLine(prefix + "TargetId=" + SanitizeValue(r.TargetDeviceId));
                sb.AppendLine(prefix + "TargetName=" + SanitizeValue(r.TargetNameFallback));
                sb.AppendLine(prefix + "Condition=" + r.Condition.ToString());
                sb.AppendLine(prefix + "RefId=" + SanitizeValue(r.ReferenceDeviceId));
                sb.AppendLine(prefix + "RefName=" + SanitizeValue(r.ReferenceNameFallback));
                sb.AppendLine(prefix + "Enabled=" + (r.Enabled ? "true" : "false"));
                idx++;
            }
        }

        private static void PopulatePriorityList(
            List<PriorityDeviceRule> target,
            bool hasCount,
            int count,
            Dictionary<int, PriorityDeviceRule> map)
        {
            if (map.Count == 0)
            {
                return;
            }

            if (hasCount)
            {
                for (int i = 0; i < count; i++)
                {
                    PriorityDeviceRule rule;
                    if (map.TryGetValue(i, out rule) &&
                        (!string.IsNullOrEmpty(rule.DeviceId) || !string.IsNullOrEmpty(rule.NameFallback)))
                    {
                        target.Add(rule);
                    }
                }
            }
            else
            {
                List<int> keys = new List<int>(map.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                {
                    PriorityDeviceRule rule = map[keys[i]];
                    if (!string.IsNullOrEmpty(rule.DeviceId) || !string.IsNullOrEmpty(rule.NameFallback))
                    {
                        target.Add(rule);
                    }
                }
            }
        }

        private static void PopulateConditionalRuleList(
            List<ConditionalRule> target,
            bool hasCount,
            int count,
            Dictionary<int, ConditionalRule> map)
        {
            if (map.Count == 0)
            {
                return;
            }

            if (hasCount)
            {
                for (int i = 0; i < count; i++)
                {
                    ConditionalRule rule;
                    if (map.TryGetValue(i, out rule) &&
                        (!string.IsNullOrEmpty(rule.TargetDeviceId) || !string.IsNullOrEmpty(rule.TargetNameFallback)))
                    {
                        target.Add(rule);
                    }
                }
            }
            else
            {
                List<int> keys = new List<int>(map.Keys);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                {
                    ConditionalRule rule = map[keys[i]];
                    if (!string.IsNullOrEmpty(rule.TargetDeviceId) || !string.IsNullOrEmpty(rule.TargetNameFallback))
                    {
                        target.Add(rule);
                    }
                }
            }
        }

        private static bool TryParseConditionType(string value, out ConditionType cond)
        {
            int numeric;
            if (int.TryParse(value, out numeric))
            {
                if (Enum.IsDefined(typeof(ConditionType), numeric))
                {
                    cond = (ConditionType)numeric;
                    return true;
                }
            }

            try
            {
                object parsed = Enum.Parse(typeof(ConditionType), value, true);
                if (parsed is ConditionType)
                {
                    cond = (ConditionType)parsed;
                    return true;
                }
            }
            catch
            {
            }

            cond = ConditionType.DoNotOverride;
            return false;
        }

        private static bool TryParseDetectionMode(string value, out DetectionMode mode)
        {
            int numeric;
            if (int.TryParse(value, out numeric))
            {
                if (Enum.IsDefined(typeof(DetectionMode), numeric))
                {
                    mode = (DetectionMode)numeric;
                    return true;
                }
            }

            try
            {
                object parsed = Enum.Parse(typeof(DetectionMode), value, true);
                if (parsed is DetectionMode)
                {
                    mode = (DetectionMode)parsed;
                    return true;
                }
            }
            catch
            {
            }

            mode = DetectionMode.Auto;
            return false;
        }

        private static int ClampPollInterval(int ms)
        {
            if (ms <= 0)
            {
                return DefaultPollIntervalMs;
            }
            if (ms < MinPollIntervalMs)
            {
                return MinPollIntervalMs;
            }
            if (ms > MaxPollIntervalMs)
            {
                return MaxPollIntervalMs;
            }
            return ms;
        }

        private static string NormalizeLanguage(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "auto";
            }
            string lower = value.Trim().ToLowerInvariant();
            if (lower == "es" || lower == "en" || lower == "auto")
            {
                return lower;
            }
            return "auto";
        }

        private static string NormalizeHotkeyPreset(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "Ctrl+Alt+A";
            }
            string trimmed = value.Trim();
            if (string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "Off", StringComparison.OrdinalIgnoreCase))
            {
                return "None";
            }
            if (string.Equals(trimmed, "Ctrl+Alt+A", StringComparison.OrdinalIgnoreCase))
            {
                return "Ctrl+Alt+A";
            }
            if (string.Equals(trimmed, "Ctrl+Shift+A", StringComparison.OrdinalIgnoreCase))
            {
                return "Ctrl+Shift+A";
            }
            if (string.Equals(trimmed, "Ctrl+Alt+S", StringComparison.OrdinalIgnoreCase))
            {
                return "Ctrl+Alt+S";
            }
            return "Ctrl+Alt+A";
        }

        private static string SanitizeValue(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "";
            }
            return value.Replace("\r", " ").Replace("\n", " ");
        }

        private static string GetExecutablePath()
        {
            try
            {
                Assembly asm = Assembly.GetEntryAssembly();
                if (asm == null)
                {
                    asm = Assembly.GetExecutingAssembly();
                }
                if (asm != null && !string.IsNullOrEmpty(asm.Location))
                {
                    return asm.Location;
                }
            }
            catch
            {
            }

            try
            {
                return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            }
            catch
            {
                return "";
            }
        }

        private static string GetExecutableDirectory()
        {
            string exePath = GetExecutablePath();
            if (!string.IsNullOrEmpty(exePath))
            {
                return Path.GetDirectoryName(exePath);
            }

            return AppDomain.CurrentDomain.BaseDirectory;
        }

        private static bool IsDirectoryWritable(string dir)
        {
            string probePath = Path.Combine(dir, ".aas_write_test_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (FileStream fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
                File.Delete(probePath);
                return true;
            }
            catch
            {
                TryDeleteFile(probePath);
                return false;
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
