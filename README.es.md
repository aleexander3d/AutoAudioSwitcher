# AutoAudioSwitcher

[Read in English](README.md)

[![Descargar AutoAudioSwitcher.exe](https://img.shields.io/badge/Descargar-AutoAudioSwitcher.exe_(%C3%9Altima_versi%C3%B3n)-2563EB?style=for-the-badge&logo=windows)](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/AutoAudioSwitcher.exe) [![Manuales y Releases](https://img.shields.io/badge/Releases_y_Manuales_PDF-v1.0.0-1E3A5F?style=for-the-badge)](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest)

> ¿Buscas el `.exe` listo para usar? Usa el botón de arriba (o **Releases** a la derecha) — el botón verde **Code -> Download ZIP** de GitHub solo descarga el código fuente.

Windows sigue marcando los receptores USB de 2.4 GHz como "conectados" aunque apagues los cascos. Por eso nunca vuelve solo a los altavoces, Discord se queda pillado en otra salida y al enchufar un mando (por ejemplo el de la Play) te roba el audio predeterminado.

AutoAudioSwitcher es un único `.exe` portable de ~243 KB que consulta el estado real de encendido del casco por HID (o usa el estado nativo de Windows en Bluetooth y cable) y cambia automáticamente tanto la salida de audio como el micrófono predeterminados.

Sin instalador, sin servicios en segundo plano, sin permisos de administrador y sin programas pesados del fabricante. Funciona a la vez que NGENUITY, SteelSeries GG, G HUB e iCUE sin dar conflictos.

## Descarga

- [AutoAudioSwitcher.exe](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/AutoAudioSwitcher.exe) (portable, Windows 10/11 x64, 243 KB)
- [Manual_AutoAudioSwitcher.pdf](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/Manual_AutoAudioSwitcher.pdf) (manual de referencia en español, 7 páginas)
- [Manual_AutoAudioSwitcher_EN.pdf](https://github.com/aleexander3d/AutoAudioSwitcher/releases/latest/download/Manual_AutoAudioSwitcher_EN.pdf) (manual de referencia en inglés, 7 páginas)
- [Todas las versiones](https://github.com/aleexander3d/AutoAudioSwitcher/releases)

Verificación de `v1.0.0`:
- SHA-256: `9bd94f242601b91f345ce45a3867922d877f57773a28cdce49e443b79364dd44`
- [Informe en VirusTotal](https://www.virustotal.com/gui/file/9bd94f242601b91f345ce45a3867922d877f57773a28cdce49e443b79364dd44)

### Aviso sobre Windows SmartScreen

Al ser una utilidad gratuita de código abierto sin certificado comercial de firma de código, la primera vez que lo abras Windows puede mostrar el aviso "Windows protegió su PC". Pulsa **Más información -> Ejecutar de todas formas**. Todo el código está en este repositorio y puedes compilarlo tú mismo en una línea con el compilador de .NET que ya trae Windows.

## Capturas

| Salidas | Micrófonos | Reglas |
| :---: | :---: | :---: |
| ![Pestaña Salidas](docs/outputs.png) | ![Pestaña Micrófonos](docs/microphones.png) | ![Pestaña Reglas](docs/rules.png) |

## Qué hace

- **Listas de prioridad para salidas y micrófonos** — el audio pasa al primer dispositivo encendido de arriba a abajo. Deja tus altavoces o un micro de mesa abajo del todo como respaldo.
- **Bloqueo estricto de dispositivo (candado)** — pulsa el candado en cualquier salida o micrófono para fijarlo siempre. Aunque se encienda otro equipo o Windows intente cambiarlo por fuera, AutoAudioSwitcher lo mantiene fijo (mostrando igualmente su estado real de encendido/apagado).
- **Reglas condicionales en lenguaje claro** — excepciones opcionales tanto para salidas como para micrófonos (por ejemplo: *"Si ya suenan los altavoces Realtek, no cambiar a Pixel Buds"*, o *"Pixel Buds siempre reemplaza a HyperX"*).
- **29 perfiles HID 2.4 GHz verificados** — lee encendido/apagado real y batería cuando el firmware la reporta:
  - **HyperX:** Cloud Alpha Wireless, Cloud III Wireless, Cloud II Wireless (HP / Kingston), Cloud Flight Wireless
  - **SteelSeries:** Arctis Nova 7 / 7X / 7P, Arctis 7+, Arctis 7 (2017 / 2019), Arctis 1 Wireless, Arctis 9
  - **Corsair:** Void Pro / Wireless / Elite, HS70 / HS70 Pro, HS80 RGB Wireless
  - **Logitech G (HID++ 2.0):** G Pro X Wireless, G733, G535, G935, G533, G933
- **Bluetooth, USB con cable y jack de 3.5 mm** — usa automáticamente el estado nativo de Windows cuando no hay dongle HID compatible.
- **Comunicaciones y limpieza de apps fijadas** — cambia también el rol de Comunicaciones (Discord / Teams) y borra las apps atadas a una salida en el mezclador de volumen o EarTrumpet (botón *Restablecer apps* o `--reset-apps`).
- **Atajo global, avisos e idioma** — alterna entre las 2 primeras salidas con `Ctrl + Alt + A` (configurable), aviso opcional en bandeja al cambiar, selector instantáneo Español / Inglés (`Auto`, `Español`, `English`), ayudas al pasar el cursor y autoguardado en `config.ini`.

## Compilar desde el código fuente

Solo usa el compilador de .NET Framework 4.x que ya viene incluido en Windows 10/11:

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

GitHub Actions (`.github/workflows/release.yml`) ejecuta este mismo comando automáticamente al publicar una etiqueta de versión (`v*`).

## Opciones por línea de comandos

| Parámetro | Descripción |
| --- | --- |
| `--status` | Muestra dongles HID detectados, evaluación en vivo de salidas y micros, bloqueos y endpoints |
| `--reset-apps` | Restablece todas las apps fijadas manualmente en el mezclador de volumen de Windows |
| `--show-ui` | Abre la ventana de configuración al arrancar |
| `--tab=<nombre>` | Abre una pestaña concreta (`outputs`, `mics`, `rules`, `settings`) |
| `--lang=es\|en\|auto` | Fuerza el idioma para esa ejecución |

## Notas

- La configuración se guarda en `config.ini` junto al ejecutable (o en `%AppData%\AutoAudioSwitcher\config.ini` si la carpeta es de solo lectura).
- Cerrar la ventana (`x`) la minimiza a la bandeja del sistema. Usa **Salir** desde el icono junto al reloj para cerrarla por completo.
- Si una app concreta como Discord sigue saliendo por otro sitio, pon su salida en **Predeterminado** y pulsa **Restablecer apps** una vez.

## Licencia

[MIT](LICENSE)
