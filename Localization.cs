using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutoAudioSwitcher
{
    public static class Loc
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, string> _es = BuildSpanish();
        private static readonly Dictionary<string, string> _en = BuildEnglish();
        private static string _configuredLanguage = "auto";
        private static string _effectiveLanguage = "es";

        static Loc()
        {
            SetLanguage("auto");
        }

        public static string EffectiveLanguage
        {
            get
            {
                lock (_sync)
                {
                    return _effectiveLanguage;
                }
            }
        }

        public static string ConfiguredLanguage
        {
            get
            {
                lock (_sync)
                {
                    return _configuredLanguage;
                }
            }
        }

        public static bool IsEnglish
        {
            get
            {
                lock (_sync)
                {
                    return string.Equals(_effectiveLanguage, "en", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        public static void SetLanguage(string langCode)
        {
            string normalized = "auto";
            if (!string.IsNullOrEmpty(langCode))
            {
                string trimmed = langCode.Trim().ToLowerInvariant();
                if (trimmed == "es" || trimmed == "en" || trimmed == "auto")
                {
                    normalized = trimmed;
                }
            }

            string effective;
            if (normalized == "auto")
            {
                string uiLang = "en";
                try
                {
                    uiLang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
                }
                catch
                {
                    uiLang = "en";
                }
                effective = (uiLang == "es") ? "es" : "en";
            }
            else
            {
                effective = normalized;
            }

            lock (_sync)
            {
                _configuredLanguage = normalized;
                _effectiveLanguage = effective;
            }
        }

        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return "";
            }

            bool useEnglish;
            lock (_sync)
            {
                useEnglish = string.Equals(_effectiveLanguage, "en", StringComparison.OrdinalIgnoreCase);
            }

            string value;
            if (useEnglish)
            {
                if (_en.TryGetValue(key, out value))
                {
                    return value;
                }
                if (_es.TryGetValue(key, out value))
                {
                    return value;
                }
            }
            else
            {
                if (_es.TryGetValue(key, out value))
                {
                    return value;
                }
                if (_en.TryGetValue(key, out value))
                {
                    return value;
                }
            }

            return key;
        }

        public static string F(string key, params object[] args)
        {
            string format = T(key);
            if (args == null || args.Length == 0)
            {
                return format;
            }
            try
            {
                return string.Format(format, args);
            }
            catch
            {
                return format;
            }
        }

        private static Dictionary<string, string> BuildSpanish()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Modes
            d["mode.auto"] = "Auto";
            d["mode.windows"] = "Windows (Bluetooth / Cable)";
            d["mode.hid"] = "HID 2.4 GHz";
            d["mode.always_active"] = "Siempre activo";

            // Conditions
            d["cond.do_not_override"] = "No interrumpir si suena";
            d["cond.only_switch_from"] = "Solo cambiar desde";
            d["cond.force_override"] = "Priorizar siempre sobre";

            // Evaluation reasons
            d["reason.empty_config"] = "Configuración vacía.";
            d["reason.no_devices"] = "Sin dispositivos configurados.";
            d["reason.force_override"] = "Regla: Priorizar sobre {0}";
            d["reason.priority"] = "Prioridad #{0}";
            d["reason.all_blocked"] = "Dispositivos conectados bloqueados por condiciones.";
            d["reason.unknown_only"] = "Sin dispositivo conectado confirmado (estado desconocido).";
            d["reason.none_connected"] = "Ningún dispositivo prioritario conectado.";

            // Block reasons
            d["block.do_not_override"] = "No interrumpir {0}";
            d["block.only_switch_from"] = "Solo cambia desde dispositivo permitido";

            // HID & Detection
            d["hid.detector_closed"] = "Detector HID cerrado.";
            d["hid.profile_not_found"] = "Perfil HID no encontrado o sin dongle conectado.";
            d["hid.dongle_not_connected"] = "Dongle no conectado ({0}).";
            d["hid.open_failed"] = "No se pudo abrir HID ({0}).";
            d["hid.empty_config"] = "Configuración vacía.";
            d["hid.empty_rule"] = "Regla de dispositivo vacía.";
            d["hid.invalid_rule"] = "Regla inválida.";
            d["hid.disabled"] = "Deshabilitado";
            d["hid.always_active_ok"] = "Siempre activo (disponible en Windows).";
            d["hid.always_active_missing"] = "Salida no disponible en Windows.";
            d["hid.no_dongle"] = "No se detectó ningún dongle 2.4 GHz compatible.";
            d["hid.win_not_found"] = "Dispositivo no encontrado en Windows.";
            d["hid.win_active"] = "Endpoint de audio activo en Windows.";
            d["hid.win_disconnected"] = "Endpoint de audio desconectado en Windows.";
            d["hid.unsupported_protocol"] = "Protocolo HID no soportado.";
            d["hid.io_error_alpha"] = "Error de E/S HID (¿dongle desconectado?).";
            d["hid.io_error"] = "Error de E/S HID.";
            d["hid.io_error_logitech"] = "Error de E/S HID (Logitech).";
            d["hid.no_resp_alpha"] = "Sin respuesta del dongle HyperX Alpha.";
            d["hid.no_resp_cloud3"] = "Sin respuesta del dongle HyperX Cloud III.";
            d["hid.no_resp_cloud2"] = "Sin respuesta del dongle HyperX Cloud II.";
            d["hid.no_resp_flight"] = "Sin respuesta del dongle HyperX Cloud Flight.";
            d["hid.no_resp_steelseries"] = "Sin respuesta del dongle SteelSeries.";
            d["hid.no_resp_nova"] = "Sin respuesta del dongle SteelSeries Nova.";
            d["hid.no_resp_corsair"] = "Sin respuesta del dongle Corsair.";
            d["hid.no_resp_hs80"] = "Sin respuesta del receptor Corsair HS80.";
            d["hid.off_standby"] = "Cascos apagados (dongle en espera).";
            d["hid.off_out_of_range"] = "Cascos apagados o fuera de alcance.";
            d["hid.off_invalid"] = "Cascos apagados o sin lectura válida.";
            d["hid.off_logitech_sleep"] = "Cascos apagados o en reposo (Logitech HID++).";
            d["hid.off_logitech_no_resp"] = "Cascos apagados o sin respuesta (Logitech HID++).";
            d["hid.off_logitech_range"] = "Cascos apagados o fuera de alcance (Logitech HID++).";
            d["hid.on_24ghz"] = "Cascos encendidos (2.4 GHz).";
            d["hid.on_battery"] = "Cascos encendidos · Batería {0}%";
            d["hid.on_battery_mv"] = "Cascos encendidos · Batería ~{0}% ({1} mV)";
            d["hid.on_battery_state"] = "Cascos encendidos · Batería {0}%{1}";
            d["hid.on_logitech"] = "Cascos encendidos (Logitech HID++).";
            d["hid.charging_suffix"] = " (cargando)";
            d["hid.unexpected_state"] = "Estado HID inesperado: 0x{0:X2}";
            d["hid.unexpected_ss"] = "Estado SteelSeries inesperado: 0x{0:X2}";

            // AudioEngine
            d["audio.no_device"] = "No se ha configurado ningún dispositivo.";
            d["audio.device_inactive"] = "El dispositivo \"{0}\" no está activo.";
            d["audio.device_not_found"] = "No se encontró el dispositivo \"{0}\".";
            d["audio.already_active"] = "Ya estaba activo: {0}";
            d["audio.policy_resolve_fail"] = "No se pudo resolver IPolicyConfig.";
            d["audio.policy_create_fail"] = "No se pudo crear IPolicyConfig.";
            d["audio.err_console"] = "Error al establecer eConsole (HRESULT 0x{0:X8}).";
            d["audio.err_multimedia"] = "Error al establecer eMultimedia (HRESULT 0x{0:X8}).";
            d["audio.err_comm"] = "Error al establecer eCommunications (HRESULT 0x{0:X8}).";
            d["audio.switched_to"] = "Salida cambiada a: {0}";
            d["audio.switch_error"] = "Error al cambiar dispositivo: {0}";
            d["audio.win_create_string_fail"] = "WindowsCreateString falló (HRESULT 0x{0:X8}).";
            d["audio.ro_factory_fail"] = "RoGetActivationFactory no compatible (HRESULT 0x{0:X8}).";
            d["audio.cast_21h2_fail"] = "No se pudo convertir IAudioPolicyConfigFactory (21H2+).";
            d["audio.cast_downlevel_fail"] = "No se pudo convertir IAudioPolicyConfigFactory (Downlevel).";
            d["audio.clear_fail"] = "ClearAllPersistedApplicationDefaultEndpoints falló ({0}, HRESULT 0x{1:X8}).";
            d["audio.clear_ok"] = "Apps fijadas restablecidas correctamente ({0}).";
            d["audio.clear_error"] = "Error al restablecer apps fijadas: {0}";

            // v3.0 Mic, Hotkey & Notifications
            d["audio.no_mic_device"] = "No se ha configurado ningún micrófono.";
            d["audio.mic_switched_to"] = "Micrófono cambiado a: {0}";
            d["mic.auto_switch"] = "Cambiar también el micrófono";
            d["mic.primary"] = "Micrófono con cascos";
            d["mic.fallback"] = "Micrófono con altavoces";
            d["hotkey.label"] = "Atajo rápido de teclado";
            d["hotkey.none"] = "Desactivado";
            d["hotkey.ctrl_alt_a"] = "Ctrl + Alt + A";
            d["hotkey.ctrl_shift_a"] = "Ctrl + Shift + A";
            d["hotkey.ctrl_alt_s"] = "Ctrl + Alt + S";
            d["hotkey.register_fail"] = "No se pudo registrar el atajo {0}.";
            d["notify.on_switch"] = "Notificación al cambiar de salida";
            d["notify.title"] = "AutoAudioSwitcher";
            d["notify.switched"] = "Audio → {0}";
            d["notify.switched_battery"] = "Audio → {0} ({1}%)";

            // v4.0 Microphone priority & rules
            d["tab.outputs"] = "Salidas";
            d["tab.mics"] = "Micrófonos";
            d["mic.priority_title"] = "Prioridad de micrófonos";
            d["mic.priority_desc"] = "El micrófono pasa automáticamente al primero encendido, de arriba a abajo.";
            d["mic.rules_title"] = "Reglas de micrófonos";
            d["mic.add"] = "Añadir micrófono";
            d["mic.none_configured"] = "Sin micrófonos configurados.";
            d["mic.auto_toggle"] = "Cambio automático de micrófono";
            d["mic.status_active"] = "En uso";
            d["mic.status_off"] = "Apagado";
            d["mic.status_fallback"] = "Respaldo · Siempre disponible";
            d["notify.mic_switched"] = "Mic → {0}";
            d["notify.mic_switched_battery"] = "Mic → {0} ({1}%)";

            // Device Lock
            d["reason.locked"] = "Fijado siempre";
            d["lock.output_banner"] = "Fijado siempre: {0} — No cambiará a ningún otro dispositivo.";
            d["lock.mic_banner"] = "Fijado siempre: {0} — No cambiará a ningún otro micrófono.";
            d["lock.unlock"] = "Desbloquear";
            d["lock.pin"] = "Fijar siempre";
            d["lock.pin_menu"] = "Fijar siempre (no cambiar a otro)";
            d["lock.unpin_menu"] = "Desbloquear";
            d["lock.pin_tooltip"] = "Fijar siempre: bloquea este dispositivo para no cambiar nunca a ningún otro.";
            d["lock.unpin_tooltip"] = "Desbloquear: volver al cambio automático por prioridad.";
            d["lock.unavailable"] = "Dispositivo fijado no disponible en Windows.";

            return d;
        }

        private static Dictionary<string, string> BuildEnglish()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // Modes
            d["mode.auto"] = "Auto";
            d["mode.windows"] = "Windows (Bluetooth / Wired)";
            d["mode.hid"] = "HID 2.4 GHz";
            d["mode.always_active"] = "Always active";

            // Conditions
            d["cond.do_not_override"] = "Do not interrupt when active";
            d["cond.only_switch_from"] = "Only switch from";
            d["cond.force_override"] = "Always prioritize over";

            // Evaluation reasons
            d["reason.empty_config"] = "Empty configuration.";
            d["reason.no_devices"] = "No devices configured.";
            d["reason.force_override"] = "Rule: Prioritize over {0}";
            d["reason.priority"] = "Priority #{0}";
            d["reason.all_blocked"] = "Connected devices blocked by rules.";
            d["reason.unknown_only"] = "No confirmed connected device (unknown state).";
            d["reason.none_connected"] = "No priority device connected.";

            // Block reasons
            d["block.do_not_override"] = "Do not interrupt {0}";
            d["block.only_switch_from"] = "Only switches from allowed device";

            // HID & Detection
            d["hid.detector_closed"] = "HID detector closed.";
            d["hid.profile_not_found"] = "HID profile not found or dongle not connected.";
            d["hid.dongle_not_connected"] = "Dongle not connected ({0}).";
            d["hid.open_failed"] = "Could not open HID ({0}).";
            d["hid.empty_config"] = "Empty configuration.";
            d["hid.empty_rule"] = "Empty device rule.";
            d["hid.invalid_rule"] = "Invalid rule.";
            d["hid.disabled"] = "Disabled";
            d["hid.always_active_ok"] = "Always active (available in Windows).";
            d["hid.always_active_missing"] = "Output unavailable in Windows.";
            d["hid.no_dongle"] = "No compatible 2.4 GHz dongle detected.";
            d["hid.win_not_found"] = "Device not found in Windows.";
            d["hid.win_active"] = "Audio endpoint active in Windows.";
            d["hid.win_disconnected"] = "Audio endpoint disconnected in Windows.";
            d["hid.unsupported_protocol"] = "Unsupported HID protocol.";
            d["hid.io_error_alpha"] = "HID I/O error (dongle unplugged?).";
            d["hid.io_error"] = "HID I/O error.";
            d["hid.io_error_logitech"] = "HID I/O error (Logitech).";
            d["hid.no_resp_alpha"] = "No response from HyperX Alpha dongle.";
            d["hid.no_resp_cloud3"] = "No response from HyperX Cloud III dongle.";
            d["hid.no_resp_cloud2"] = "No response from HyperX Cloud II dongle.";
            d["hid.no_resp_flight"] = "No response from HyperX Cloud Flight dongle.";
            d["hid.no_resp_steelseries"] = "No response from SteelSeries dongle.";
            d["hid.no_resp_nova"] = "No response from SteelSeries Nova dongle.";
            d["hid.no_resp_corsair"] = "No response from Corsair dongle.";
            d["hid.no_resp_hs80"] = "No response from Corsair HS80 receiver.";
            d["hid.off_standby"] = "Headset off (dongle on standby).";
            d["hid.off_out_of_range"] = "Headset off or out of range.";
            d["hid.off_invalid"] = "Headset off or no valid reading.";
            d["hid.off_logitech_sleep"] = "Headset off or asleep (Logitech HID++).";
            d["hid.off_logitech_no_resp"] = "Headset off or no response (Logitech HID++).";
            d["hid.off_logitech_range"] = "Headset off or out of range (Logitech HID++).";
            d["hid.on_24ghz"] = "Headset on (2.4 GHz).";
            d["hid.on_battery"] = "Headset on · Battery {0}%";
            d["hid.on_battery_mv"] = "Headset on · Battery ~{0}% ({1} mV)";
            d["hid.on_battery_state"] = "Headset on · Battery {0}%{1}";
            d["hid.on_logitech"] = "Headset on (Logitech HID++).";
            d["hid.charging_suffix"] = " (charging)";
            d["hid.unexpected_state"] = "Unexpected HID state: 0x{0:X2}";
            d["hid.unexpected_ss"] = "Unexpected SteelSeries state: 0x{0:X2}";

            // AudioEngine
            d["audio.no_device"] = "No device configured.";
            d["audio.device_inactive"] = "Device \"{0}\" is not active.";
            d["audio.device_not_found"] = "Device \"{0}\" was not found.";
            d["audio.already_active"] = "Already active: {0}";
            d["audio.policy_resolve_fail"] = "Could not resolve IPolicyConfig.";
            d["audio.policy_create_fail"] = "Could not create IPolicyConfig.";
            d["audio.err_console"] = "Failed to set eConsole (HRESULT 0x{0:X8}).";
            d["audio.err_multimedia"] = "Failed to set eMultimedia (HRESULT 0x{0:X8}).";
            d["audio.err_comm"] = "Failed to set eCommunications (HRESULT 0x{0:X8}).";
            d["audio.switched_to"] = "Switched output to: {0}";
            d["audio.switch_error"] = "Failed to switch device: {0}";
            d["audio.win_create_string_fail"] = "WindowsCreateString failed (HRESULT 0x{0:X8}).";
            d["audio.ro_factory_fail"] = "RoGetActivationFactory not supported (HRESULT 0x{0:X8}).";
            d["audio.cast_21h2_fail"] = "Failed to cast IAudioPolicyConfigFactory (21H2+).";
            d["audio.cast_downlevel_fail"] = "Failed to cast IAudioPolicyConfigFactory (Downlevel).";
            d["audio.clear_fail"] = "ClearAllPersistedApplicationDefaultEndpoints failed ({0}, HRESULT 0x{1:X8}).";
            d["audio.clear_ok"] = "Pinned apps reset successfully ({0}).";
            d["audio.clear_error"] = "Failed to reset pinned apps: {0}";

            // v3.0 Mic, Hotkey & Notifications
            d["audio.no_mic_device"] = "No microphone configured.";
            d["audio.mic_switched_to"] = "Microphone switched to: {0}";
            d["mic.auto_switch"] = "Also switch microphone";
            d["mic.primary"] = "Headset microphone";
            d["mic.fallback"] = "Speaker microphone";
            d["hotkey.label"] = "Global hotkey";
            d["hotkey.none"] = "Off";
            d["hotkey.ctrl_alt_a"] = "Ctrl + Alt + A";
            d["hotkey.ctrl_shift_a"] = "Ctrl + Shift + A";
            d["hotkey.ctrl_alt_s"] = "Ctrl + Alt + S";
            d["hotkey.register_fail"] = "Could not register hotkey {0}.";
            d["notify.on_switch"] = "Notify on audio switch";
            d["notify.title"] = "AutoAudioSwitcher";
            d["notify.switched"] = "Audio → {0}";
            d["notify.switched_battery"] = "Audio → {0} ({1}%)";

            // v4.0 Microphone priority & rules
            d["tab.outputs"] = "Outputs";
            d["tab.mics"] = "Microphones";
            d["mic.priority_title"] = "Microphone priority";
            d["mic.priority_desc"] = "Input automatically switches to the first powered-on mic, top to bottom.";
            d["mic.rules_title"] = "Microphone rules";
            d["mic.add"] = "Add microphone";
            d["mic.none_configured"] = "No microphones configured.";
            d["mic.auto_toggle"] = "Auto-switch microphone";
            d["mic.status_active"] = "In use";
            d["mic.status_off"] = "Off";
            d["mic.status_fallback"] = "Fallback · Always available";
            d["notify.mic_switched"] = "Mic → {0}";
            d["notify.mic_switched_battery"] = "Mic → {0} ({1}%)";

            // Device Lock
            d["reason.locked"] = "Locked";
            d["lock.output_banner"] = "Locked: {0} — Will never switch to any other device.";
            d["lock.mic_banner"] = "Locked: {0} — Will never switch to any other microphone.";
            d["lock.unlock"] = "Unlock";
            d["lock.pin"] = "Lock device";
            d["lock.pin_menu"] = "Lock device (never switch away)";
            d["lock.unpin_menu"] = "Unlock";
            d["lock.pin_tooltip"] = "Lock device: keep this device permanently and never switch to another.";
            d["lock.unpin_tooltip"] = "Unlock: resume automatic priority switching.";
            d["lock.unavailable"] = "Locked device is unavailable in Windows.";

            return d;
        }
    }
}
