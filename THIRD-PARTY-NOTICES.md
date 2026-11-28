# Third-party notices

## rtlsdr.dll (librtlsdr, RTL-SDR Blog build)

- Files: `lib/x64/rtlsdr.dll`, `lib/x86/rtlsdr.dll` (also embedded in `RtlSerialTool.exe`)
- Source: https://github.com/rtlsdrblog/rtl-sdr-blog, release v1.3.6 (`Release.zip`)
- Upstream: osmocom rtl-sdr, https://osmocom.org/projects/rtl-sdr
- License: GNU General Public License v2.0 (see `LICENSE`)
- Copyright: Steve Markgraf, Dimitri Stolnikov, Hoernchen, Kyle Keen and other librtlsdr contributors;
  RTL-SDR Blog for the modified build.
- These DLLs include libusb (LGPL-2.1), statically linked.

SHA-256 of the files as shipped:

```
9805b8c6195d12c43e670ea99462a62814e5953dfa8b3f113e3c9c702b0e5b54  lib/x64/rtlsdr.dll
b94f48cd2c27a785020242c027bdc1fb68a248b4ca26a73a4b5a9481d97790af  lib/x86/rtlsdr.dll
```

The complete corresponding source code is available from the RTL-SDR Blog repository above, at tag `v1.3.6`.
