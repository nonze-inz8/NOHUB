## What's Changed

- **Removed built-in in-app antivirus / security scanner** due to frequent false positives and complaints. A one-time security notice is shown on first launch (with a 5-second `Apply` countdown). Basic SHA-256 checks for official NOHub registry downloads remain active.
- **Fixed BepInEx detection bug** where clicking **PLAY** could report *"BepInEx is not installed"* even when BepInEx was installed (`version.dll` proxy support, auto-repair of missing `doorstop_config.ini`, clearer error if `winhttp.dll` is missing).

Verify checksums in `SHA256SUMS.txt`.
