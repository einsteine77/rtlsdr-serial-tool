# RTL-SDR Serial Tool for Windows

A simple Windows program for changing the serial number stored in the EEPROM of RTL2832U-based SDR dongles
(RTL-SDR Blog, Nooelec, generic "RTL2838UHIDIR" sticks and others).

It's the point-and-click version of `rtl_eeprom -s`. It lists every dongle, highlights duplicate serials,
and writes a new serial with an automatic backup and read-back verification.

## Why change the serial?

Most RTL-SDR dongles ship with the same serial, usually `00000001`. With several dongles plugged in, programs
can't tell them apart reliably, and the numbering can change whenever you reboot or replug. Give each dongle a
unique serial and programs such as SDRTrunk, rtl_tcp, rtl_fm, dump1090 and SDR# can always pick the right one,
no matter which USB port it's in.

## Features

- **Single portable exe:** both 64-bit and 32-bit `rtlsdr.dll` are built in, so there's nothing to install.
- **Lists all connected dongles** and highlights duplicate serials.
- **Suggest unique** fills in the next free serial (`00000002`, `00000003`, …). You can also type your own,
  e.g. `ADSB1090` or `P25CTL01`.
- **Automatic backup:** the full 256-byte EEPROM is saved to a `.bin` file before every write.
- **Read-back verification** after every write.
- **Restore backup** writes any saved `.bin` dump back to a dongle.
- **Only the text changes:** the manufacturer, product and serial strings are rewritten using the same layout as
  `rtl_eeprom`. The VID/PID, config flags and IR data stay as they were.
- **Live length check:** the maximum serial length depends on the manufacturer and product strings
  (11 characters with the stock "Realtek / RTL2838UHIDIR" strings), and the tool shows it as you type.
- **Optional editing** of the manufacturer and product strings, plus an option to initialize a blank or
  invalid EEPROM with the standard Realtek layout.

## Download

Get `RtlSerialTool-exe.zip` from the [Releases](../../releases) page, then extract it and run
`RtlSerialTool.exe`.

The exe is not code-signed, so Windows SmartScreen may warn you the first time. Click **More info → Run
anyway**, or right-click the zip → **Properties** → tick **Unblock** before you extract it.

**Requirements:** Windows 10 or 11. It uses the .NET Framework 4.x that comes with Windows.

## How to use

1. **Driver:** each dongle must use the **WinUSB** driver. If you already use it with SDR#, SDRTrunk or
   rtl_tcp, it does. If not, install it with [Zadig](https://zadig.akeo.ie/) on **Bulk-In, Interface 0**.
2. **Close every program that uses the dongles:** SDRTrunk, SDR#, rtl_tcp, dump1090, monitoring tools and so on.
   An open dongle can't be programmed.
3. **Start `RtlSerialTool.exe`.** Rows with duplicate serials are highlighted.
4. **Select a dongle,** enter a new serial (or click **Suggest unique**), then click **Write serial** and confirm.
5. **Unplug the dongle and plug it back in.** The new serial only shows up after it reconnects.

Tip: when you have several identical dongles, plug in one at a time. Then you know exactly which physical stick
you're renaming, and you can label it.

## Backups and restore

Before every write, the current EEPROM is saved as `rtlsdr_<serial>_<date>_<time>.bin` in:

- an `eeprom-backups` folder next to the exe, or
- `%LOCALAPPDATA%\RtlSerialTool\eeprom-backups` if the exe's folder isn't writable.

**Back up EEPROM** saves a copy without changing anything. **Restore backup...** writes a saved dump back to the
selected dongle and verifies it. **Open backup folder** opens the folder in Explorer.

## Choosing serials

- Stick to letters and digits. Plain ASCII is required, and spaces are best avoided.
- Make them unique and descriptive: `ADSB1090`, `ACARS01`, `NOAA137`, `P25CTL01`, `P25VC02`.
- Many tools can choose a dongle by serial. For example, `rtl_tcp -d ADSB1090` and `rtl_fm -d NOAA137` work with
  librtlsdr's device search, and SDRTrunk shows each tuner's serial in its tuner list.

## Troubleshooting

| Message / symptom | Fix |
|---|---|
| "Could not open the dongle (code -6 … busy)" | Another program has the dongle open. Close it and click **Refresh list**. |
| "code -12 … not supported" or product shows "(could not read…)" | The dongle isn't on the WinUSB driver. Install it with Zadig. |
| "This dongle has no EEPROM" | Some very cheap clones have no EEPROM, so their serial can't be changed. |
| "Verification failed" | The EEPROM may be write-protected. A backup was saved, so you can use **Restore backup...** if needed. |
| "EEPROM content is blank or not in the standard format" | Tick **Initialize blank/invalid EEPROM** to write a standard Realtek layout (0BDA:2838). A backup is saved first. |
| New serial doesn't show in other programs | Unplug and replug the dongle. |
| "rtlsdr.dll … is not 64-bit / 32-bit" | Remove the `rtlsdr.dll` you placed next to the exe. The built-in copy will be used. |

## How it works

The tool calls `librtlsdr` directly (`rtlsdr_read_eeprom` / `rtlsdr_write_eeprom`). The RTL2832U EEPROM layout
is:

| Bytes | Contents |
|---|---|
| `0x00–0x01` | Signature `0x28 0x32` |
| `0x02–0x05` | USB VID and PID (little-endian) |
| `0x06` | `0xA5` = serial string present |
| `0x07–0x08` | Config flags (remote wake-up, IR) |
| `0x09–0x4D` | USB string descriptors: manufacturer, product, serial (UTF-16LE) |
| `0x4E…` | IR receiver configuration |

Only the string area (and the "serial present" byte) is changed. librtlsdr writes only the bytes that differ,
which keeps EEPROM wear to a minimum.

When the program starts, it unpacks the embedded `rtlsdr.dll` that matches the process (x64 or x86) to
`%LOCALAPPDATA%\RtlSerialTool\lib\` and loads it. If you place your own `rtlsdr.dll` next to the exe, that one
is used instead.

## Building from source

There's no need for Visual Studio. Windows already includes the C# compiler from .NET Framework 4.x.

1. Clone or download this repository.
2. Double-click `build.bat`.
3. `RtlSerialTool.exe` is created in the repository folder, with `lib\x64\rtlsdr.dll` and `lib\x86\rtlsdr.dll`
   embedded.

The code is a single file, `src/RtlSerialTool.cs`, written for C# 5 so it compiles with the built-in `csc.exe`.
It can also be built on Linux with Mono:

```
mcs -langversion:5 -nostdlib -noconfig -target:winexe -platform:anycpu \
  -r:/usr/lib/mono/4.0-api/mscorlib.dll -r:/usr/lib/mono/4.0-api/System.dll \
  -r:/usr/lib/mono/4.0-api/System.Core.dll -r:/usr/lib/mono/4.0-api/System.Drawing.dll \
  -r:/usr/lib/mono/4.0-api/System.Windows.Forms.dll \
  -resource:lib/x64/rtlsdr.dll,rtlsdr_x64.dll -resource:lib/x86/rtlsdr.dll,rtlsdr_x86.dll \
  -out:RtlSerialTool.exe src/RtlSerialTool.cs
```

## License and credits

- This program is licensed under the **GNU General Public License v2.0** (see [LICENSE](LICENSE)), the same
  license as the library it embeds.
- `rtlsdr.dll` comes from the [RTL-SDR Blog driver release v1.3.6](https://github.com/rtlsdrblog/rtl-sdr-blog)
  (based on osmocom librtlsdr), and is GPL-2.0. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- The EEPROM format handling follows osmocom's `rtl_eeprom`.

Changing EEPROM contents is at your own risk. The tool backs up and verifies every write, but keep your backups.

---

[![Buy Me a Coffee](https://img.shields.io/badge/Buy%20me%20a%20coffee-FFDD00?logo=buymeacoffee&logoColor=black)](https://buymeacoffee.com/jmedinacs)
