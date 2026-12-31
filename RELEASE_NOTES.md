## What's Changed

- **Automatic BepInEx Self-Repair on Play** — if `winhttp.dll`, `doorstop_config.ini`, or BepInEx files are misplaced inside `BepInEx\plugins\`, NOHub automatically moves them to the game root folder.
- **Automatic BepInEx Reinstall if Missing** — if `winhttp.dll` or `BepInEx\core\` was deleted (e.g. by antivirus or broken manual install), clicking **PLAY** automatically restores official BepInEx from the NOHub registry and launches the game.

Verify checksums in `SHA256SUMS.txt`.
