# CONTROLADOR RGB PARA TECLADOS SKYLOONG GK75 DE TEMU

App nativa de Windows para controlar la iluminación RGB del teclado **Skyloong GK75 Q2 (ANSI)** por USB, hablando directamente el protocolo **VIA raw-HID** (`0xFF60/0x61`, canal `rgb_matrix`). Sin navegador, sin servidor local, sin dependencias externas.

![Vista Luces](capturas/luces-oscuro.png)

## Capturas

| Luces (tema oscuro) | Luces (tema claro) |
|---|---|
| ![Luces oscuro](capturas/luces-oscuro.png) | ![Luces claro](capturas/luces-claro.png) |

| Efectos | Escenas |
|---|---|
| ![Efectos](capturas/efectos.png) | ![Escenas](capturas/escenas.png) |

| Info | Efectos (Ciclo total) |
|---|---|
| ![Info](capturas/info.png) | ![Efectos ciclo total](capturas/efectos-ciclo-total.png) |

| Brillo al 50% | Color naranja · velocidad 25% |
|---|---|
| ![Brillo 50%](capturas/luces-brillo-50.png) | ![Color naranja](capturas/luces-naranja.png) |

## Características

- **Nativa**: WinForms sobre .NET Framework 4.x (incluido en Windows 10/11). Un solo `.exe` autocontenido de ~65 KB.
- **4 vistas**: Luces (teclado en vivo, anillo de brillo, color, velocidad), Efectos (los 23 del JSON de VIA), Escenas (9 presets), Info.
- **Tema claro / oscuro** (se recuerda en `%APPDATA%\GK75Studio\settings.ini`).
- **Guardado automático** en la EEPROM del teclado, 0,9 s después del último cambio.
- **Conexión automática**: lee el estado actual del teclado al abrir y reintenta cada 2,4 s si no lo encuentra.
- **Vista previa animada** del layout 75% ANSI con el color, el brillo y la velocidad reales.

## Uso

1. Descarga [`GK75-RGB.exe`](GK75-RGB.exe) (o desde [Releases](../../releases)).
2. Conecta el teclado por USB y haz doble clic en el `.exe`.
3. Listo: detecta el teclado y lee su estado. Si no conecta, cierra VIA, GK6X/GK6XPlus, SignalRGB u otra app que lo esté usando y pulsa **Conectar**.

## Protocolo

| Dato | Valor |
|---|---|
| VID / PID | `0x1EA7` / `0x6077` |
| Interfaz | Usage Page `0xFF60`, Usage `0x61`, reportes de 32 bytes |
| Canal | `rgb_matrix` = `3` |
| Comandos | SET = `0x07`, GET = `0x08`, SAVE = `0x09` |
| Valores | brillo = `1`, efecto = `2`, velocidad = `3`, color (hue, sat) = `4` (0–255) |

El firmware hace eco de cada comando; la app abre la colección HID con `FILE_FLAG_OVERLAPPED` y lee la respuesta tras cada escritura.

## Compilar

Requiere el compilador de .NET Framework incluido en Windows (`%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`):

```bat
compilar.bat
```

o directamente:

```bat
csc /nologo /codepage:65001 /target:winexe /optimize+ /out:GK75-RGB.exe /win32icon:icon.ico GK75Studio.cs
```

## Archivos

| Archivo | Descripción |
|---|---|
| `GK75Studio.cs` | Código fuente completo (UI GDI+, controlador HID, datos de efectos/escenas) |
| `GK75-RGB.exe` | Binario compilado |
| `compilar.bat` | Script de compilación |
| `icon.ico` | Icono de la aplicación |
| `capturas/` | Capturas de pantalla |

## Límites conocidos

- **Control global**: el firmware QMK+VIA de esta placa (keycodes `qmk_lighting`) solo expone efecto, brillo, velocidad y color por zonas. El color por tecla individual requiere otro firmware (p. ej. Vial-QMK con `VIALRGB_ENABLE`).
- La vista previa es una aproximación; el efecto real lo ejecuta el teclado.
- `Apagado` ignora color y velocidad; `Lluvia jellybean` y `Lluvia digital` ignoran el color (igual que en VIA).
- Solo una app puede usar la interfaz raw-HID a la vez. QMK redondea el brillo al leerlo (255 se muestra como 253).
- Probado con un GK75 Q2 ANSI real (STM32F103) en Windows 11.
