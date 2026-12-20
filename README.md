# Rust Night Gamma

[English](README.md) | [Русский](README.ru.md)

A tiny Windows tray utility that makes dark scenes in **Rust** easier to see by temporarily boosting the display gamma — toggled with one key.

Press **`ъ`** (the key to the right of **Х**; the same physical key as **`]`** on a US layout) while Rust is in focus. Press it again to restore the original colours.

![Rust Night Gamma icon](icon-preview.png)

> Not affiliated with or endorsed by Facepunch Studios. This is a display utility, not a game modification — see [Disclaimer](#disclaimer).

## Features

- **One-key night mode** — boosts shadow detail through the Windows display gamma ramp.
- **Works in fullscreen** — uses a low-level keyboard hook that also receives the key while Rust runs in exclusive fullscreen.
- **Rust only** — the key is intercepted only when `RustClient.exe` is the foreground process. In every other application the key works normally.
- **Never gets stuck on** — freeing the game focus (Alt+Tab) restores the original gamma automatically; returning to Rust re-enables it if you left night mode on. Exiting from the tray always restores the original colours.
- **Self-healing gamma** — if a fullscreen game resets the display ramp, the program notices and reapplies night mode within about two seconds.
- **Tray control** — right-click the tray icon to toggle, open settings, or exit.
- **Portable** — one `.exe`, one `.ini`, no installer, no admin rights, no background service.

## Download and use

1. Download `RustNightGamma-v2.0-windows.zip` from the **Releases** page.
2. Extract it into a normal local folder, for example `Documents\RustNightGamma` or `%LOCALAPPDATA%\RustNightGamma`.
   Do **not** run it from a restricted/sandboxed folder: Windows gives such processes a low integrity level and blocks their keyboard hooks.
3. Run `RustNightGamma.exe`. The program starts in the system tray (a golden crescent icon).
4. Start Rust. Press **`ъ`** (or **`]`**) to enable night mode; press again to disable it.
5. To quit, right-click the tray icon and choose **Выход (Exit)**.

No admin rights are required. The program is not added to autostart automatically; if you want that, put a shortcut to `RustNightGamma.exe` into `shell:startup`.

### Requirements

- Windows 10 or 11 (64-bit tested; AnyCPU build)
- .NET Framework 4.x (included with Windows 10/11)
- Rust (`RustClient.exe`)

## Configuration

`RustNightGamma.ini` sits next to the `.exe`:

| Key | Default | Meaning |
| --- | --- | --- |
| `Hotkey` | `ъ` | Key to toggle. Accepts ASCII names such as `Z`, `X`, `F8`, or `ъ` (also `]`). |
| `Modifiers` | `None` | `None`, `Alt`, `Ctrl`, `Shift`, `Win`, or a combination joined with `+`. |
| `Gamma` | `2.2` | Shadow boost strength. `1.0` = unchanged, higher = brighter; sensible range 1.8–2.8, max 4.0. |
| `TargetProcess` | `RustClient` | Executable name of the game that owns the hotkey. |
| `RestoreWhenInactive` | `true` | Restore normal gamma when leaving the game and reapply it on return. |

After editing the `.ini`, choose **Exit** in the tray menu and run the program again.

> The configured key is consumed while Rust is in focus — for example, you cannot type `ъ` in the in-game chat while the utility is running. If that bothers you, set `Modifiers=Alt` (gives `Alt+ъ`) or change the key to `F8`.

## How it works

- **Display:** `SetDeviceGammaRamp` is applied through the Windows display device contexts. The program stores the exact original ramps on startup and restores them byte-for-byte when toggled off, when Rust loses focus, and on normal exit. It never reads or writes Rust's memory, never injects a DLL, and never bypasses anti-cheat.
- **Keyboard:** `WH_KEYBOARD_LL` low-level keyboard hook. The hook returns "handled" only when the configured key is pressed, the foreground executable is `RustClient.exe`, and the configured modifiers match. Otherwise every key is passed through untouched.
- **Fullscreen recovery:** a 200 ms timer tracks the foreground process; about every two seconds it also reads the current ramp back and reapplies the night ramp if the game reset it.

## Build from source

Everything is in this repository: `Program.cs`, `make_icon.py`, `RustNightGamma.ico`.

```bat
REM 1. (optional) regenerate icon; requires Python 3 + Pillow + numpy
python make_icon.py

REM 2. build with the C# compiler that ships with .NET Framework 4.x
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:RustNightGamma.exe /win32icon:RustNightGamma.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Program.cs
```

## Tested

- Windows 11, NVIDIA GeForce RTX 3050 Laptop GPU, Rust.
- Self-test (`RustNightGamma.exe --selftest`): ramp accepted by the driver, `R[32] 8224 → 25512`, `R[128] 32896 → 47909`, original ramp restored exactly afterwards.
- Physical `ъ` presses: `TOGGLE_ON apply=True`, second press `TOGGLE_OFF restored=True`.
- Focus loss: `AUTO_RESTORE restored=True`; after a simulated fullscreen ramp reset: `RAMP_REAPPLIED ok=True`.

## Troubleshooting

- **Key does nothing** — make sure the program was started from a normal folder on the local drive with normal permissions (see step 2 above) and that Rust is the active foreground window. Another program might already own the chosen hotkey; try another key in the `.ini`.
- **Gamma looks unchanged in exclusive fullscreen** — some GPU/driver/game combinations ignore desktop gamma ramps in exclusive fullscreen. The utility keeps reapplying it; if it is still ignored, switch Rust to borderless/windowed fullscreen or use F12 (Steam screenshot).
- **Old icon after update** — press F5 on the desktop or restart Explorer.

## Disclaimer

This project only changes the desktop display gamma and listens for one keyboard key while Rust is focused. It does not modify game files, read game memory, inject code, or attempt to hide from anti-cheat.

However, Facepunch/Easy Anti-Cheat or individual server rules may treat any visibility enhancement as prohibited third-party software. Use at your own risk; no ban-free or "undetected" guarantee is made. If you publish forks or builds, do not market them as cheat-evasion tools.

## License

MIT — see [LICENSE](LICENSE). The icon and its generator (`make_icon.py`, `RustNightGamma.ico`, `icon-preview.png`) are original artwork created for this project and released under the same license.
