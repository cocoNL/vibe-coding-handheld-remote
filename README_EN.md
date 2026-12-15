# vibe-coding-handheld-remote

<p>
  <a href="README.md">简体中文</a> | <b>English</b>
</p>

Turn a **Xiaomi Bluetooth Voice Remote (`RC001-MS`)** into a **one-handed voice dictation & radial shortcut controller** on Windows 11 for desktop AI coding harnesses such as **Antigravity** and **Codex Desktop**:

- **Push-to-Talk Voice Dictation**: While an Antigravity or Codex prompt box is focused, **hold the top-right Voice button and speak, then release to stop**. The bridge streams live decoded BLE audio into a virtual microphone and automatically triggers the target app's built-in dictation shortcut; press the center **OK** button (native `Enter`) to send the prompt.
- **Non-Intrusive Microphone Switching**: Temporarily switches the Windows default recording device to VB-Cable only while the Voice button is held, and immediately restores your physical microphone on release—leaving meetings and voice calls undisturbed.
- **On-Demand Auto-Start & Auto-Stop (`VibeWatcher.exe`)**: Does not launch `VibeRemote.exe` at boot. Instead, a silent watcher automatically starts the tray bridge only when **both** conditions are true: **(Antigravity or Codex is running) AND (the remote is connected over Bluetooth)**. When both apps exit completely (or the remote disconnects past the grace window), the bridge shuts down cleanly and removes its tray icon.
- **Global Liquid Glass Multi-Wheel Radial HUD**: Works across any foreground app whenever the bridge is active:
  - **Red Power button** → **`Backspace`** (supports hold-to-repeat; matched specifically by `VK 0xFF / scan 0x5E` with zero conflict against laptop keyboard keys).
  - **Menu button (`≡`)** → Toggles a Per-Monitor HiDPI frosted **Liquid Glass** 4-sector radial HUD without stealing focus. In Normal Mode, trigger sector shortcuts repeatedly via D-pad or by **hovering (blue highlight) and clicking any sector directly with the mouse**; dismiss by pressing Menu again or clicking the top-right circular **`×`** button. Drag the center hub with the mouse to reposition the entire HUD, drag the bottom-left resize handle to scale proportionally (with the wheel's top-right corner pinned as the fixed anchor and dynamic font scaling), and minimize/restore the right-side guide card into a compact floating badge.
  - **Home button (`⌂`)** → Short-press while the wheel is open (or left-click the bottom `轮盘 x/x` pill in either Normal or Edit mode) to cycle through wheels (`Wheel 1/2`, `Wheel 2/2`, …); **hold for 1.5s to toggle Edit Mode**. In Edit Mode you can record any **keyboard key/chord** or **mouse action** (Left/Right/Middle click, Wheel Up/Down, Side Buttons X1/X2, plus modifier + mouse combos like `Ctrl + Wheel Up`), hold any direction for 1.5s to clear a slot, or hold Menu for 1.5s once all wheels are full to dynamically create a new wheel (empty wheels are automatically removed when you leave or close them).
- **100% Driverless & Zero Dependencies**: Pure native Windows C# compiled directly with the built-in .NET Framework `csc.exe`—no kernel filter driver, no Test Signing mode, and no external SDK/runtime required.

---

## Hardware & Button Layout

<p align="center">
  <img src="assets/remote.jpg" alt="Xiaomi Bluetooth Voice Remote RC001-MS" width="260" />
  <br />
  <sub>Xiaomi Bluetooth Voice Remote (Metal NFC edition, model <code>RC001-MS</code>, 2× AAA batteries)</sub>
</p>

Top-to-bottom physical button mapping:

- **Top-Left (Red Power `⏻`)**: Mapped globally to **`Backspace`** (hold-to-repeat enabled; suppresses Windows power/sleep actions).
- **Top-Right (Voice `🎙`)**: **Hold to dictate, release to transcribe** in Antigravity / Codex; streams 16 kHz audio from the built-in mic over BLE ATVV v1.0.
- **Upper Ring (D-Pad + Center OK)**: Center button sends native **`Enter`** (send/confirm). Up/Down/Left/Right trigger or record radial sectors when the wheel is open, and behave as normal arrow keys when closed.
- **Lower-Left Column (top to bottom)**:
  - **Back (`<`)**: Dropped by Windows `kbdhid.sys` in driverless mode (unmapped).
  - **Home (`⌂`)**: Short-press cycles wheels while open; **hold ≥ 1.5s** enters/exits Edit Mode (native `Home` key suppressed).
  - **Menu (`≡`)**: Short-press toggles the Liquid Glass radial wheel; in Edit Mode with all existing wheels filled, **hold ≥ 1.5s** to add a new blank wheel.
- **Lower-Right Column (Volume `+ / -` & `TV`)**: Volume keys are dropped by `kbdhid.sys` in driverless mode; `TV` sends the hardware backtick (`` ` ``) and is left untouched to avoid colliding with your laptop keyboard.

---

## Verified Environment

- **Remote Hardware**: Xiaomi Bluetooth Voice Remote, model `RC001-MS` (Metal NFC edition, 2× AAA batteries; Bluetooth name `小米蓝牙语音遥控器`, VID `2717` / PID `32B8`)
- **Operating System**: Windows 11 x64 (tested on a 3K 200% HiDPI display with built-in WinRT BLE GATT + .NET Framework `csc.exe`)
- **Tested Desktop Clients**:
  - **Antigravity** (`Antigravity.exe`): Automatically triggers `Ctrl+M` (`Record Audio`)
  - **Codex Desktop** (Windows Store `OpenAI.Codex`, foreground process `ChatGPT.exe`): Automatically triggers `Ctrl+Shift+D` (`Dictate`)

---

## Quick Reference

| Button | Context | Action |
|---|---|---|
| **Voice (Top-Right)** | Antigravity / Codex active | Hold to dictate, release to finish (suppresses stray `F5`) |
| **OK (D-Pad Center)** | Global | Native `Enter` (send prompt / confirm) |
| **Power (Top-Left Red)** | Global | `Backspace` (hold-to-repeat delete; never sleeps/powers off PC) |
| **Menu (`≡`)** | Normal Mode | Short-press to open Wheel 1 / short-press again to close |
| **Menu (`≡`)** | Edit Mode | Short-press to close & return to Normal Mode; **hold ≥ 1.5s when all wheels are full** to add & switch to a new blank wheel |
| **Home (`⌂`)** | Wheel open | Short-press to cycle wheels (both Normal & Edit modes); **hold ≥ 1.5s** to toggle Edit Mode |
| **D-Pad (↑ ↓ ← →)** | Wheel Normal Mode | Trigger the bound sector action repeatedly (`Wheel Up/Down` supports smooth hold-to-scroll; wheel stays open until dismissed) |
| **D-Pad (↑ ↓ ← →)** | Wheel Edit Mode | Short-press to **record a keyboard or mouse binding** (single key, combo, mouse buttons, scroll wheel, or modifier+mouse; auto-saved to `config.json`; press any D-pad key before recording to cancel); **hold ≥ 1.5s** to clear that slot |

> **Default Wheel Layout**:
> - **Wheel 1/2**: Up `Ctrl + A` | Right `Ctrl + C` | Down `Ctrl + V` | Left `Ctrl + Z`
> - **Wheel 2/2**: Up `Ctrl + X` | Right `Ctrl + Y` | Down `Ctrl + S` | Left *(empty)*
> - **Automatic Empty-Wheel Cleanup**: Any wheel left completely empty (whether newly added or cleared in Edit Mode) is automatically deleted upon switching wheels, exiting Edit Mode, or closing the HUD (at least 1 wheel is always kept).

---

## First-Time Setup

### 1. Pair the Remote over Bluetooth
1. Open Windows **Settings → Bluetooth & devices → Add device → Bluetooth**.
2. Hold **Home (`⌂`) + Menu (`≡`)** together for ~3–5 seconds until the remote enters pairing mode.
3. Select **小米蓝牙语音遥控器** from the Bluetooth list to pair.

### 2. Install VB-Cable Virtual Audio Device
1. Download the free Windows [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) (`VBCABLE_Driver_Pack`).
2. **Extract the entire ZIP first**, right-click **`VBCABLE_Setup_x64.exe`** → **Run as administrator** → click **Install Driver**.
3. If Windows switches your default speaker or microphone to VB-Cable after installation, run `VibeRemote.exe --restore-audio` to restore your physical devices in one command.

---

## Build & Daily Usage

### 1. Build
```bat
build.bat
```
Invokes Windows' built-in `csc.exe` to compile `VibeRemote.exe` and `VibeWatcher.exe` in ~1 second.

### 2. Recommended Daily Usage: On-Demand Auto-Start
- **Enable**: Double-click **`install-autostart.bat`** (adds the windowless `VibeWatcher.exe` to your user Startup folder—no admin privileges needed. `VibeRemote.exe` stays off at boot and launches automatically only when Antigravity/Codex is open and the remote is connected).
- **Disable**: Double-click **`uninstall-autostart.bat`**.

### 3. Manual Launch & Diagnostics
- **`start-tray.vbs`**: Launch the silent tray bridge manually (no console window)
- **`stop.bat`**: Gracefully stop `VibeRemote.exe` and ensure default audio devices are restored
- **`start.bat`**: Run in a foreground console for live logs (supports `--list-audio` / `--restore-audio` / `--debug-keys` / `--dump` / `--mic-only`)

---

## Project Structure

```text
├── assets/
│   └── remote.jpg           # Reference photo of the remote hardware
├── src/
│   ├── Program.cs           # Entry point, DPI awareness, dictation state machine, single-instance lock & graceful exit IPC
│   ├── BleAtvvClient.cs     # BLE GATT connection, ATVV v1.0 handshake, IMA ADPCM decoder, declip/low-pass/AGC, auto-reconnect
│   ├── AudioBridge.cs       # VB-Cable waveOut streaming, Windows default audio endpoint switch & restore
│   ├── InputBridge.cs       # Low-level keyboard & on-demand mouse hooks (recording/replay, radial routing, Power->Backspace, scoped F5 swallow)
│   ├── RadialController.cs  # Multi-wheel state machine (Edit Mode, 1.5s hold progress, key/mouse persistence, empty-wheel cleanup)
│   ├── RadialMenuOverlay.cs # Per-Monitor HiDPI frosted Liquid Glass radial HUD (drag-to-move, close button, fixed-anchor resize, guide minimize)
│   ├── TrayIcon.cs          # System tray status icon, context menu, and overlay UI thread host
│   ├── Watcher.cs           # Lightweight windowless VibeWatcher daemon (dual-condition on-demand start/stop)
│   └── Config.cs            # config.json loader & formatted persistence
├── config.json              # Runtime & wheel configuration (auto-updated by Edit Mode)
├── build.bat                # One-click build for VibeRemote.exe + VibeWatcher.exe
├── install-autostart.bat    # Register VibeWatcher in user Startup and start immediately
├── uninstall-autostart.bat  # Remove Startup entry and stop both watcher and bridge
├── start-tray.vbs           # Manual silent tray launcher
├── start.bat                # Foreground console launcher for debugging
├── stop.bat                 # Graceful shutdown & audio restore
├── README.md                # Simplified Chinese documentation
├── README_EN.md             # English documentation
└── LICENSE                  # MIT License
```

---

## Credits & License

- Released under the **MIT License**.
- Xiaomi Bluetooth Voice Remote BLE ATVV v1.0 protocol parameters and real-time IMA ADPCM decoding pipeline draw inspiration from the MIT-licensed project [QL-4/RemoteMapper](https://github.com/QL-4/RemoteMapper).
- Virtual audio routing relies on the third-party freeware [VB-Audio Virtual Cable](https://vb-audio.com/Cable/) (driver files are not bundled; please download from the official site).
