# AutoAudioSwitcher

[Leer en español](README.es.md)

[![Download AutoAudioSwitcher.exe](https://img.shields.io/badge/Download-AutoAudioSwitcher.exe_(Latest)-2563EB?style=for-the-badge&logo=windows)](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/AutoAudioSwitcher.exe) [![Manuals & Releases](https://img.shields.io/badge/Releases_%26_PDF_Manuals-v1.0.0-1E3A5F?style=for-the-badge)](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest)

> Looking for the ready-to-run `.exe`? Use the button above (or **Releases** on the right) — GitHub's green **Code -> Download ZIP** button only contains source code.

Windows keeps 2.4 GHz wireless headset dongles marked as "connected" even when the headset is turned off. Because of that, it never switches back to your speakers on its own, Discord stays stuck on the wrong device, and plugging in a controller can hijack your default output.

AutoAudioSwitcher is a single ~243 KB portable `.exe` that checks the real power state of your headset directly over HID (or uses Windows endpoint state for Bluetooth and wired devices) and switches both your default playback device and microphone automatically.

No installer, no background service, no admin rights, and no vendor bloatware required. It runs alongside NGENUITY, SteelSeries GG, G HUB, and iCUE without conflicts.

## Download

- [AutoAudioSwitcher.exe](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/AutoAudioSwitcher.exe) (portable, Windows 10/11 x64, 243 KB)
- [Manual_AutoAudioSwitcher_EN.pdf](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/Manual_AutoAudioSwitcher_EN.pdf) (English reference manual, 7 pages)
- [Manual_AutoAudioSwitcher.pdf](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/Manual_AutoAudioSwitcher.pdf) (Spanish reference manual, 7 pages)
- [All releases](https://github.com/aleexander3d/AutoAudioSwitcher/releases)

Verification for `v1.0.0`:
- SHA-256: `9bd94f242601b91f345ce45a3867922d877f57773a28cdce49e443b79364dd44`
- [VirusTotal scan report](https://www.virustotal.com/gui/file/9bd94f242601b91f345ce45a3867922d877f57773a28cdce49e443b79364dd44)

### Windows SmartScreen note

Because this is a free open-source tool without a paid commercial Code Signing certificate, Windows SmartScreen may show "Windows protected your PC" the first time you run it. Click **More info -> Run anyway**. All source code is in this repository and you can compile it yourself in one line with the built-in .NET compiler.

## Screenshots

| Outputs | Microphones | Rules |
| :---: | :---: | :---: |
| ![Outputs tab](docs/outputs.png) | ![Microphones tab](docs/microphones.png) | ![Rules tab](docs/rules.png) |

## What it does

- **Priority lists for outputs and microphones** — audio moves to the first powered-on device from top to bottom. Keep speakers or a desk mic at the bottom as fallback.
- **Strict device lock** — click the padlock icon on any output or microphone to keep it locked permanently. Even if another device connects or powers on, or Windows tries to switch it externally, AutoAudioSwitcher keeps it selected (while still showing its real on/off status).
- **Plain-language conditional rules** — optional exceptions for either outputs or mics (for example: *"If Realtek speakers are playing, don't switch to Pixel Buds"*, or *"Pixel Buds always takes over from HyperX"*).
- **29 verified 2.4 GHz HID profiles** — reads real on/off state and battery level where the firmware reports it:
  - **HyperX:** Cloud Alpha Wireless, Cloud III Wireless, Cloud II Wireless (HP / Kingston), Cloud Flight Wireless
  - **SteelSeries:** Arctis Nova 7 / 7X / 7P, Arctis 7+, Arctis 7 (2017 / 2019), Arctis 1 Wireless, Arctis 9
  - **Corsair:** Void Pro / Wireless / Elite, HS70 / HS70 Pro, HS80 RGB Wireless
  - **Logitech G (HID++ 2.0):** G Pro X Wireless, G733, G535, G935, G533, G933
- **Bluetooth, USB wired, and 3.5 mm jack** — falls back automatically to native Windows device state detection.
- **Communications & pinned-app reset** — switches the Windows Communications role (Discord / Teams) and clears per-app overrides stuck in Volume Mixer or EarTrumpet (`Reset pinned apps` button or `--reset-apps`).
- **Global hotkey, notifications, bilingual UI** — cycle your top two outputs with `Ctrl + Alt + A` (configurable), optional balloon notification on switch, instant English / Spanish UI (`Auto`, `Español`, `English`), hover tooltips on every control, and instant auto-save to `config.ini`.

## Build from source

Uses only the .NET Framework 4.x compiler already included in Windows 10/11:

```powershell
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
& $csc /nologo /target:winexe /optimize+ /warn:4 `
  /win32icon:app.ico `
  /r:System.Windows.Forms.dll `
  /r:System.Drawing.dll `
  /r:"$wpf\PresentationFramework.dll" `
  /r:"$wpf\PresentationCore.dll" `
  /r:"$wpf\WindowsBase.dll" `
  /r:System.Xaml.dll `
  /out:AutoAudioSwitcher.exe *.cs
```

GitHub Actions (`.github/workflows/release.yml`) runs this exact command automatically when a version tag (`v*`) is pushed.

## CLI flags

| Flag | Description |
| --- | --- |
| `--status` | Print detected HID dongles, live output/mic priority evaluation, lock status, and endpoints |
| `--reset-apps` | Clear all per-app audio output overrides in the Windows Volume Mixer |
| `--show-ui` | Open the settings window on launch |
| `--tab=<name>` | Open a specific tab (`outputs`, `mics`, `rules`, `settings`) |
| `--lang=en\|es\|auto` | Override display language for the current invocation |

## Notes

- Your settings are stored in `config.ini` next to the executable (or `%AppData%\AutoAudioSwitcher\config.ini` if the folder is read-only).
- Closing the window (`x`) minimizes it to the system tray. Use **Exit** from the tray menu to close it completely.
- If a specific app like Discord stays on the wrong device, set its output inside the app to **Default** and use **Reset pinned apps** once.

## License

[MIT](LICENSE)
