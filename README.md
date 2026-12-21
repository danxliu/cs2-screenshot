# cs2shot

Headless, decoupled Counter-Strike 2 screenshot renderer packaged as a single Windows executable. Renders custom shots from map/position/angle/item/crosshair/demo parameters **without launching CS2** — reading compiled Source 2 `.vpk` assets directly (or a minimal pruned per-map bundle built via `cs2shot bundle`).

Built on **`ValveResourceFormat.Renderer`** (MIT, OpenGL 4.6 via hidden Win32/WGL context), **`DemoFile.Game.Cs`**, **`SkiaSharp`**, and **`Spectre.Console.Cli`**.

## Measured Performance & Size (RTX 4070 SUPER)

| Metric | Value |
| --- | --- |
| Full CS2 `game/csgo` install | **63.27 GB** (`pak01`: 53.69 GB) |
| Pruned `de_mirage` bundle (`--include-viewmodels`) | **2.39 GB** (96.2% smaller, 4,265 shared files) |
| Cold map load + first frame (`de_mirage`, 1280×720) | **~1.7 s** load + **0.33–0.82 s** first frame |
| Warm same-map render (`cs2shot batch`, 1280×720) | **18.7 ms** (no viewmodel) / **115.8 ms** (viewmodel switch) |
| Warm same-map render (`cs2shot batch`, 1920×1080) | **23.4 ms** (~42 FPS) |

## Usage

### Single lineup screenshot with grenade & lineup reticle
```powershell
cs2shot.exe render `
  --map de_mirage `
  --pos "1376 -304 -80" --origin eye --ang="0,-133,0" `
  --item weapon_smokegrenade --team ct --viewmodel-fov 68 --viewmodel-offset "0 0 0" `
  --grenade-crosshair on --keep-user-crosshair true `
  --size 1920x1080 --out mirage_smoke.png
```

### Rifle screenshot with HUD & JSON sidecar
```powershell
cs2shot.exe render `
  --map de_mirage `
  --pos "1376 -304 -80" --origin eye --ang="0,-133,0" `
  --item weapon_ak47 --team t --viewmodel-fov 68 --viewmodel-offset "0 0 0" `
  --crosshair "CS499DOyymr6K7oR4kBcAZTsPPsWkRtRtz34ws8Zk5bq9f" `
  --show-hud true --sidecar --out mirage_ak47.png
```

### Paste a CS2 `getpos` / `setpos_exact` string
```powershell
cs2shot.exe render `
  --map de_dust2 `
  --setpos "setpos_exact 224 1656 64; setang_exact 0 -90 0" `
  --item weapon_awp --zoom 1 --out dust2_scoped.png
```

> **Tip:** When passing negative pitch/yaw values, use `--ang="-25,-133,0"` (with `=` and commas) so CLI option parsing never treats `-25` as a flag.

### Batch render (keeps each map warm in VRAM)
```powershell
cs2shot.exe batch --input shots.jsonl --out-dir ./renders --benchmark
```

### Create a minimal decoupled bundle (no 63 GB CS2 install needed at runtime)
```powershell
cs2shot.exe bundle --maps de_mirage --include-viewmodels --out ./bundles/mirage
cs2shot.exe render --assets ./bundles/mirage --map de_mirage --pos "1376 -304 -80" --origin eye --ang="0,-133,0" --item weapon_ak47 --out bundled.png
```

### Demo rendering & utility commands
```powershell
# Inspect demo header, tick rate, and player names
cs2shot.exe inspect-demo match.dem

# Render focal player POV at a specific tick (clean lineup style vs HUD)
cs2shot.exe render --demo match.dem --tick 48210 --player "PlayerName" --show-hud false --out clean.png
cs2shot.exe render --demo match.dem --tick 48210 --player "PlayerName" --show-hud true  --out hud.png

# Decode a current CS2 crosshair share code (CS... format)
cs2shot.exe decode-crosshair "CS499DOyymr6K7oR4kBcAZTsPPsWkRtRtz34ws8Zk5bq9f"

# List available maps
cs2shot.exe maps

# Compare two screenshots (MAE, RMSE, PSNR, SSIM + optional diff heatmap)
cs2shot.exe diff a.png b.png --heatmap diff.png
```

## Solution Structure

- `src/Cs2Shot.Core` — request schema, CS2 camera/FOV math, `setpos_exact` parser, `CrosshairShareCode` encoder/decoder (current CS2 `CS...` format only), `IWeaponAppearanceProvider` extension point for future skins, `Cs2AssetResolver`, `AssetBundler` (RERL dependency-closure walker).
- `src/Cs2Shot.Renderer` — hidden Win32/WGL OpenGL 4.6 context (`IGlContext`), `HeadlessRenderSession` wrapping `ValveResourceFormat.Renderer`, HDR+D32FS8 `MainFramebuffer` + post-processing resolve, CS2 first-person arms/weapon viewmodel pass with `wpn` bone sync & animgraph2 clip playback.
- `src/Cs2Shot.Overlay` — `SkiaSharp` CS2 crosshair, full-viewport grenade lineup reticle, sniper scope overlay, flash fade, minimal HUD, PNG/JPEG/WebP encoder.
- `src/Cs2Shot.Demo` — `DemoFile.Game.Cs` `.dem` state extractor (`IDemoStateProvider`).
- `src/Cs2Shot.Parity` — optional VConsole2 TCP client (live CS2 `-insecure`) + `ImageDiff` (MAE/RMSE/PSNR/SSIM).
- `src/Cs2Shot.Cli` — single-file CLI executable (`cs2shot.exe`).
- `tests/Cs2Shot.Tests` — xUnit tests for math, crosshair encoding/rendering, weapon resolution, and image diffing.

## Building & Publishing

Requires **.NET 11 SDK** (matching `ValveResourceFormat 21.2.7894`).

```powershell
dotnet build Cs2Shot.slnx -c Release
dotnet test Cs2Shot.slnx -c Release
dotnet publish src/Cs2Shot.Cli/Cs2Shot.Cli.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o ./dist
```

## Current v1 Scope & Roadmap

- **v1 (implemented):** Windows WGL headless OpenGL, direct `.vpk` & pruned bundle rendering, CS2 maps/lightmaps/PBR/shadows/post-processing, CS2 first-person arms + weapon/grenade/knife viewmodels (`idle`/`draw`/`inspect`/`pullpin`, `viewmodel_fov`, `viewmodel_offset`, left-hand), current CS2 `CS...` crosshair share-code decoding and encoding, grenade lineup reticle, sniper scope overlay, optional minimal HUD, `.dem` focal player POV extraction, JSONL batch mode, `cs2shot bundle`, `cs2shot diff` + VConsole2 client.
- **v1.1:** World player models (`--show-players`) and active smoke/molotov/projectile proxies (`--show-utility`) from demo snapshots.
- **v1.2:** Weapon skins (`PaintKitAppearanceProvider` implementing `IWeaponAppearanceProvider` for paint kits, wear float, pattern seed, stickers).
- **v1.3:** Linux headless `EglHeadlessContext` + optional HTTP/JSON warm daemon (`cs2shot serve`).

## Known Limitations

- `AssetBundler` currently misses a small set of optional/external assets (16 refs on `de_mirage`, e.g., `blue_noise_256` / `vpost` / prefab wires), causing minor contrast differences between full-CS2 and bundled renders.
- Crosshair share codes use only the current dash-free `CS...` (`cs2-v1`) container. Legacy `CSGO-...` codes are intentionally unsupported.
