# EZclicker
EZclicker is an easy-to-download and easy-to-use auto clicker!

### Features
| Feature | Description |
| --- | --- |
| **Custom CPS** | Set your own CPS in the range of 1-999 CPS! |
| **Hotkey and Hotbutton** | Use your mouse-buttons and keys to use as a hotkey! (Even includes the side mouse buttons) |
| **Emergency Escape** | Double-click `esc` to instantly stop the program |
| **Macros** | Record your keys and mouse buttons, then replay them with a hotkey |
| **Keys** | Auto-press or auto-hold any key, with adjustable rate, delays and hold time |
| **Multi-OS Compatibility** | Supports MacOS and Windows |
| **Easy To Download** | Get started in less than 5 minutes! |

### How To Download
**Windows:** Download `Windows/AutoClicker.exe` and double-click it. No install needed.

**MacOS:** Download the `macOS` folder, open Terminal in it and run `./build.sh` (requires Xcode Command Line Tools: `xcode-select --install`). Then open `EZclicker.app` and allow it under System Settings > Privacy & Security > Accessibility (and Input Monitoring).

### How To Use
1. Click the hotkey box, then press a key, a key combo (Ctrl/Shift/Alt + key), or a mouse button. It binds without starting the clicker.
2. Set your clicks per second (1-999), or pick the BedWars preset (150 CPS).
3. Press your hotkey, or the Start/Stop buttons, to begin and end clicking.
4. Use the Master switch to turn everything off, or double-click `esc` to stop instantly.

Clicks pause while your cursor is over the EZclicker window.

**Seeing less CPS than you set?** The status bar shows the rate Windows/macOS is really delivering. If it says something like `83 of 150/s (slow input)`, another program is slowing down input system-wide (mouse drivers and utilities, overlays, screen recorders, some antivirus). Every click has to pass through those programs one by one, so closing them is the only fix. EZclicker itself sends exactly what you set.

#### Duration and delays (Clicker and Keys tabs)
- **Stop after:** choose *Never*, a number of clicks (or presses on the Keys tab), or a number of seconds, and the program stops by itself when it's reached.
- **Start delay (ms):** how long to wait after you press Start before it begins. Default is 0.
- **End delay (ms):** how long it keeps going after you press Stop (or the limit is reached) before it actually stops. Default is 0. Double-click `esc` and the Master switch always stop instantly.

#### Macros tab
- Your macros are listed here. Hover a macro to get **Start** (green play), **Edit** (pencil) and **Delete** (red trash). Press **+** to create a new one.
- In the editor, press **Record**, switch to your game or app and do your actions, then double-click `esc` to stop. Presses and holds are recorded separately, and you can delete individual actions from the list.
- Give each macro a name, an optional hotkey, how many times to repeat it (0 = loop forever) and a playback speed.
- Hit **Save** when you're done.

#### Keys tab
- Pick a hotkey and the key you want to press.
- **Click mode:** set presses per second and how long each press is held.
- **Hold mode:** set how long to hold the key (0 = until you stop it) and the pause between holds.

Macros and Keys stop with the same double-click `esc`, and also respect the Master switch. Input is not sent while the EZclicker window is focused, so switch to your target window first.

(credits to CLAUDE!)
