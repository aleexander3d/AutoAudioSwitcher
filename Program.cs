using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace AutoAudioSwitcher
{
    internal static class Program
    {
        private const string SingleInstanceMutexName = "AutoAudioSwitcher_SingleInstance";
        private const string ShowWindowEventName = "AutoAudioSwitcher_ShowWindow";
        private const int ATTACH_PARENT_PROCESS = -1;
        private const int STD_OUTPUT_HANDLE = -11;
        private const uint FILE_TYPE_UNKNOWN = 0x0000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint GetFileType(IntPtr hFile);

        private static string L(string es, string en)
        {
            return Loc.IsEnglish ? en : es;
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool cliStatus = false;
            bool cliResetApps = false;
            bool showUi = false;
            string initialTab = null;
            string langOverride = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    if (string.Equals(a, "--status", StringComparison.OrdinalIgnoreCase))
                    {
                        cliStatus = true;
                    }
                    else if (string.Equals(a, "--reset-apps", StringComparison.OrdinalIgnoreCase))
                    {
                        cliResetApps = true;
                    }
                    else if (string.Equals(a, "--show-ui", StringComparison.OrdinalIgnoreCase))
                    {
                        showUi = true;
                    }
                    else if (a.StartsWith("--tab=", StringComparison.OrdinalIgnoreCase))
                    {
                        initialTab = a.Substring(6).Trim();
                        showUi = true;
                    }
                    else if (a.StartsWith("--lang=", StringComparison.OrdinalIgnoreCase))
                    {
                        string val = a.Substring(7).Trim().ToLowerInvariant();
                        if (val == "en" || val == "es" || val == "auto")
                        {
                            langOverride = val;
                        }
                    }
                }
            }

            if (cliStatus)
            {
                EnsureConsoleAttached();
                return RunStatusCli(langOverride);
            }

            if (cliResetApps)
            {
                EnsureConsoleAttached();
                return RunResetAppsCli(langOverride);
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                EventWaitHandle showEvent = null;
                ManualResetEvent exitWait = null;
                Thread wakeThread = null;

                try
                {
                    showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

                    if (!createdNew)
                    {
                        showEvent.Set();
                        return 0;
                    }

                    System.Windows.Forms.Application.EnableVisualStyles();
                    System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);

                    AppConfig cfg = ConfigStore.Load();
                    Loc.SetLanguage(!string.IsNullOrEmpty(langOverride) ? langOverride : cfg.Language);

                    System.Windows.Application wpfApp = new System.Windows.Application();
                    wpfApp.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                    using (TrayController controller = new TrayController(wpfApp, cfg))
                    {
                        exitWait = new ManualResetEvent(false);
                        EventWaitHandle localShowEvent = showEvent;
                        ManualResetEvent localExitWait = exitWait;
                        TrayController localController = controller;

                        wakeThread = new Thread(delegate()
                        {
                            WaitHandle[] handles = new WaitHandle[] { localShowEvent, localExitWait };
                            while (true)
                            {
                                int idx = WaitHandle.WaitAny(handles);
                                if (idx == 0)
                                {
                                    localController.ShowSettingsWindow();
                                }
                                else
                                {
                                    break;
                                }
                            }
                        });
                        wakeThread.IsBackground = true;
                        wakeThread.Name = "AutoAudioSwitcher_ShowListener";
                        wakeThread.Start();

                        if (!cfg.HasCompletedSetup || showUi)
                        {
                            controller.ShowSettingsWindow(initialTab);
                        }

                        wpfApp.Run();
                    }

                    if (exitWait != null) exitWait.Set();
                    if (wakeThread != null && wakeThread.IsAlive) wakeThread.Join(500);
                }
                finally
                {
                    if (exitWait != null) exitWait.Dispose();
                    if (showEvent != null) showEvent.Dispose();
                    if (createdNew)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }

            return 0;
        }

        private static void EnsureConsoleAttached()
        {
            try
            {
                IntPtr hStdOut = GetStdHandle(STD_OUTPUT_HANDLE);
                if (hStdOut == IntPtr.Zero || hStdOut == new IntPtr(-1) || GetFileType(hStdOut) == FILE_TYPE_UNKNOWN)
                {
                    AttachConsole(ATTACH_PARENT_PROCESS);
                }
            }
            catch { }
        }

        private static int RunStatusCli(string langOverride)
        {
            AppConfig cfg = ConfigStore.Load();
            Loc.SetLanguage(!string.IsNullOrEmpty(langOverride) ? langOverride : cfg.Language);

            Console.WriteLine(L("=== Estado de AutoAudioSwitcher ===", "=== AutoAudioSwitcher Status ==="));
            Console.WriteLine(L("Idioma efectivo: ", "Effective language: ") + Loc.EffectiveLanguage +
                " (" + L("config: ", "configured: ") + Loc.ConfiguredLanguage + ")");
            Console.WriteLine(L("Ruta de configuraci\u00F3n: ", "Config path: ") + ConfigStore.GetConfigPath());
            Console.WriteLine("HasCompletedSetup: " + cfg.HasCompletedSetup);
            Console.WriteLine("AutoSwitchEnabled: " + cfg.AutoSwitchEnabled);
            Console.WriteLine("AutoSwitchMic: " + cfg.AutoSwitchMic);
            Console.WriteLine("SwitchCommunications: " + cfg.SwitchCommunications);
            Console.WriteLine("AutoResetPinnedApps: " + cfg.AutoResetPinnedApps);
            Console.WriteLine("PollIntervalMs: " + cfg.PollIntervalMs);
            Console.WriteLine("HotkeyPreset: " + (string.IsNullOrEmpty(cfg.HotkeyPreset) ? "None" : cfg.HotkeyPreset));
            Console.WriteLine("ShowSwitchNotifications: " + cfg.ShowSwitchNotifications);
            Console.WriteLine("LockedOutput: " + FormatLock(cfg.LockedOutputNameFallback, cfg.LockedOutputDeviceId));
            Console.WriteLine("LockedMic: " + FormatLock(cfg.LockedMicNameFallback, cfg.LockedMicDeviceId));
            Console.WriteLine(L("Inicio con Windows: ", "Startup enabled: ") + ConfigStore.IsStartupEnabled());
            Console.WriteLine();

            AudioDeviceInfo defConsole = AudioEngine.GetDefaultEndpoint(0);
            AudioDeviceInfo defComm = AudioEngine.GetDefaultEndpoint(2);
            AudioDeviceInfo defMic = null;
            AudioDeviceInfo defMicComm = null;
            try
            {
                defMic = AudioEngine.GetDefaultCaptureEndpoint(0);
                defMicComm = AudioEngine.GetDefaultCaptureEndpoint(2);
            }
            catch { }

            string curRenderId = defConsole != null ? (defConsole.Id ?? "") : "";
            string curCaptureId = defMic != null ? (defMic.Id ?? "") : "";

            using (HidDetector detector = new HidDetector())
            {
                detector.BeginPollCycle();

                Console.WriteLine(L("--- Dongles HID compatibles ---", "--- Supported HID Dongles ---"));
                List<HidDongleInfo> dongles = detector.ScanSupportedDongles();
                if (dongles == null || dongles.Count == 0)
                {
                    Console.WriteLine(L("  (ninguno detectado)", "  (none detected)"));
                }
                else
                {
                    for (int i = 0; i < dongles.Count; i++)
                    {
                        HidDongleInfo d = dongles[i];
                        Console.WriteLine(string.Format(
                            "  [{0}] {1} ({2}) VID=0x{3:X4} PID=0x{4:X4}",
                            d.ProfileId, d.DisplayName, d.Brand, d.VendorId, d.ProductId));
                        try
                        {
                            DetectionStatus q = detector.QueryDongle(d.ProfileId);
                            if (q != null)
                            {
                                string bat = q.BatteryPercent.HasValue ? (q.BatteryPercent.Value + "%") : "(n/a)";
                                Console.WriteLine(string.Format(
                                    L("      En vivo: Estado={0} | Bater\u00EDa={1} | Detalle={2}",
                                      "      Live: State={0} | Battery={1} | Detail={2}"),
                                    q.State, bat, q.Detail ?? ""));
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine(L("      En vivo: Error de consulta: ", "      Live: Query error: ") + ex.Message);
                        }
                    }
                }
                Console.WriteLine();

                EvaluationResult outEval = detector.EvaluatePriority(cfg, curRenderId);
                PrintEvaluationSection(
                    L("--- Salidas: Prioridad ---", "--- Outputs: Priority ---"),
                    L("--- Salidas: Reglas ---", "--- Outputs: Rules ---"),
                    L("--- Salidas: Ganador ---", "--- Outputs: Winner ---"),
                    outEval,
                    cfg.ConditionalRules);

                EvaluationResult micEval = detector.EvaluateMicPriority(cfg, curCaptureId);
                Console.WriteLine(L("--- Micr\u00F3fonos: AutoSwitchMic = ", "--- Microphones: AutoSwitchMic = ") + cfg.AutoSwitchMic + " ---");
                PrintEvaluationSection(
                    L("--- Micr\u00F3fonos: Prioridad ---", "--- Microphones: Priority ---"),
                    L("--- Micr\u00F3fonos: Reglas ---", "--- Microphones: Rules ---"),
                    L("--- Micr\u00F3fonos: Ganador ---", "--- Microphones: Winner ---"),
                    micEval,
                    cfg.MicConditionalRules);
            }

            Console.WriteLine(L("--- Dispositivos predeterminados de Windows ---", "--- Default Audio Endpoints ---"));
            Console.WriteLine(L("  Salida consola (0):           ", "  Render console (0):           ") + (defConsole != null ? defConsole.FriendlyName : L("(ninguna)", "(none)")));
            Console.WriteLine(L("  Salida comunicaciones (2):    ", "  Render communications (2):    ") + (defComm != null ? defComm.FriendlyName : L("(ninguna)", "(none)")));
            Console.WriteLine(L("  Micr\u00F3fono consola (0):        ", "  Capture console (0):          ") + (defMic != null ? defMic.FriendlyName : L("(ninguno)", "(none)")));
            Console.WriteLine(L("  Micr\u00F3fono comunicaciones (2): ", "  Capture communications (2):   ") + (defMicComm != null ? defMicComm.FriendlyName : L("(ninguno)", "(none)")));
            Console.WriteLine();

            PrintEndpointsList(
                L("--- Endpoints de reproducci\u00F3n (Activos + Desconectados) ---", "--- Render Endpoints (Active + Unplugged) ---"),
                AudioEngine.GetRenderEndpoints(true));

            PrintEndpointsList(
                L("--- Endpoints de captura / micr\u00F3fonos (Activos + Desconectados) ---", "--- Capture Endpoints / Microphones (Active + Unplugged) ---"),
                AudioEngine.GetCaptureEndpoints(true));

            return 0;
        }

        private static string FormatLock(string name, string id)
        {
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(id))
            {
                return L("(ninguno)", "(none)");
            }
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id))
            {
                return name + " [" + id + "]";
            }
            return !string.IsNullOrEmpty(name) ? name : id;
        }

        private static void PrintEvaluationSection(
            string listTitle,
            string rulesTitle,
            string winnerTitle,
            EvaluationResult eval,
            List<ConditionalRule> rules)
        {
            Console.WriteLine(listTitle);
            if (eval != null && eval.Devices != null && eval.Devices.Count > 0)
            {
                for (int i = 0; i < eval.Devices.Count; i++)
                {
                    DeviceLiveState ds = eval.Devices[i];
                    PriorityDeviceRule r = ds != null ? ds.Rule : null;
                    DetectionStatus st = ds != null ? ds.Status : null;
                    if (r == null) continue;

                    string enabledTag = r.Enabled ? "ON " : "OFF";
                    string name = !string.IsNullOrEmpty(r.NameFallback) ? r.NameFallback : r.DeviceId;
                    string modeStr = r.DetectionMode.ToString();
                    if (r.DetectionMode == DetectionMode.HidDongle && !string.IsNullOrEmpty(r.HidProfileId))
                    {
                        modeStr += " (" + r.HidProfileId + ")";
                    }
                    string stateStr = st != null ? st.State.ToString() : "Unknown";
                    string batStr = (st != null && st.BatteryPercent.HasValue) ? (st.BatteryPercent.Value + "%") : "n/a";
                    string methodStr = (st != null && !string.IsNullOrEmpty(st.MethodUsed)) ? st.MethodUsed : "";
                    string detailStr = (st != null && !string.IsNullOrEmpty(st.Detail)) ? st.Detail : "";

                    Console.WriteLine(string.Format(
                        L("  #{0} [{1}] {2} | Modo={3}", "  #{0} [{1}] {2} | Mode={3}"),
                        i + 1, enabledTag, name, modeStr));
                    Console.WriteLine(string.Format(
                        L("      Estado={0} | Bater\u00EDa={1} | M\u00E9todo={2} | Bloqueado={3}{4}",
                          "      State={0} | Battery={1} | Method={2} | Blocked={3}{4}"),
                        stateStr,
                        batStr,
                        methodStr,
                        ds.BlockedByCondition,
                        ds.BlockedByCondition && !string.IsNullOrEmpty(ds.BlockReason) ? (" (" + ds.BlockReason + ")") : ""));
                    if (!string.IsNullOrEmpty(detailStr)) Console.WriteLine(L("      Detalle: ", "      Detail: ") + detailStr);
                    if (!string.IsNullOrEmpty(r.DeviceId)) Console.WriteLine("      Id: " + r.DeviceId);
                }
            }
            else
            {
                Console.WriteLine(L("  (ninguno configurado)", "  (none configured)"));
            }
            Console.WriteLine();

            Console.WriteLine(rulesTitle);
            if (rules == null || rules.Count == 0)
            {
                Console.WriteLine(L("  (ninguna configurada)", "  (none configured)"));
            }
            else
            {
                for (int i = 0; i < rules.Count; i++)
                {
                    ConditionalRule cr = rules[i];
                    string tName = !string.IsNullOrEmpty(cr.TargetNameFallback) ? cr.TargetNameFallback : cr.TargetDeviceId;
                    string rName = !string.IsNullOrEmpty(cr.ReferenceNameFallback) ? cr.ReferenceNameFallback : cr.ReferenceDeviceId;
                    Console.WriteLine(string.Format("  #{0} [{1}] {2} -> {3} -> {4}", i + 1, cr.Enabled ? "ON " : "OFF", tName, cr.Condition, rName));
                }
            }
            Console.WriteLine();

            Console.WriteLine(winnerTitle);
            if (eval != null)
            {
                string winnerName = (eval.Winner != null)
                    ? (!string.IsNullOrEmpty(eval.Winner.NameFallback) ? eval.Winner.NameFallback : eval.Winner.DeviceId)
                    : L("(ninguno)", "(none)");
                Console.WriteLine(L("  Ganador: ", "  Winner: ") + winnerName);
                Console.WriteLine("  WinnerId: " + (eval.Winner != null ? (eval.Winner.DeviceId ?? "") : ""));
                Console.WriteLine(L("  Motivo: ", "  Reason: ") + (eval.Reason ?? ""));
                if (eval.WinnerStatus != null)
                {
                    string bat = eval.WinnerStatus.BatteryPercent.HasValue ? (eval.WinnerStatus.BatteryPercent.Value + "%") : "(n/a)";
                    Console.WriteLine(string.Format(
                        L("  Estado: {0} | M\u00E9todo: {1} | Bater\u00EDa: {2}", "  State: {0} | Method: {1} | Battery: {2}"),
                        eval.WinnerStatus.State, eval.WinnerStatus.MethodUsed ?? "", bat));
                    if (!string.IsNullOrEmpty(eval.WinnerStatus.Detail)) Console.WriteLine(L("  Detalle: ", "  Detail: ") + eval.WinnerStatus.Detail);
                }
            }
            else
            {
                Console.WriteLine(L("  (evaluaci\u00F3n nula)", "  (null evaluation returned)"));
            }
            Console.WriteLine();
        }

        private static void PrintEndpointsList(string title, List<AudioDeviceInfo> endpoints)
        {
            Console.WriteLine(title);
            if (endpoints == null || endpoints.Count == 0)
            {
                Console.WriteLine(L("  (ninguno)", "  (none)"));
            }
            else
            {
                for (int i = 0; i < endpoints.Count; i++)
                {
                    AudioDeviceInfo e = endpoints[i];
                    string state = e.IsActive ? "ACTIVE   " : "UNPLUGGED";
                    string flags = "";
                    if (e.IsDefaultConsole) flags += " [DEF]";
                    if (e.IsDefaultComm) flags += " [COMM]";
                    Console.WriteLine(string.Format("  [{0}] {1}{2}", state, e.FriendlyName, flags));
                    Console.WriteLine("      Id: " + e.Id);
                }
            }
            Console.WriteLine();
        }

        private static int RunResetAppsCli(string langOverride)
        {
            AppConfig cfg = ConfigStore.Load();
            Loc.SetLanguage(!string.IsNullOrEmpty(langOverride) ? langOverride : cfg.Language);

            string msg;
            bool ok = AudioEngine.ClearAllPersistedAppEndpoints(out msg);
            Console.WriteLine(msg);
            return ok ? 0 : 1;
        }
    }
}
