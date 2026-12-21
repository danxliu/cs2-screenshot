# cs2shot

Headless, decoupled Counter-Strike 2 screenshot renderer packaged as a single Windows executable. Renders custom shots from map/position/angle/item/crosshair/demo parameters **without launching CS2** — reading compiled Source 2 `.vpk` assets directly (or a minimal pruned per-map bundle built via `cs2shot bundle`).

Built on **`ValveResourceFormat.Renderer`** (MIT, OpenGL 4.6 via hidden Win32/WGL context), **`DemoFile.Game.Cs`**, **`SkiaSharp`**, and **`Spectre.Console.Cli`**.

## Measured Performance & Size (RTX 4070 SUPER)

| Metric | Value |
| --- | --- |
| Full CS2 `game/csgo` install | **63.27 GB** (`pak01`: 53.69 GB) |
| Mirage, Overpass and Shoots bundle (`--include-viewmodels`) | **5,458 MiB** (7,840 extracted shared files plus archives and settings) |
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

Both `setpos` and `setpos_exact` supply the player's feet position. Standing adds 64 units of eye height; `--stance crouching` adds 46. Use `--pos "x y z" --origin eye` for camera coordinates.

`--fov` overrides the **vertical** field of view. Without that override, the AWP uses 90° at 4:3 for hipfire, 40° for `--zoom 1`, and 10° for `--zoom 2`, following [CS2's weapon data](https://github.com/SteamDatabase/GameTracking-CS2/blob/04d3e4a67ac60168d0e79594c69a2116bb3b7278/game/csgo/pak01_dir/scripts/weapons.vdata#L1484-L1487). Both scoped views hide the weapon and arms. The overlay uses a stationary reticle and approximates the lens shading. `--show-crosshair false` hides the entire overlay while keeping the zoom.

> **Tip:** When passing negative pitch/yaw values, use `--ang="-25,-133,0"` (with `=` and commas) so CLI option parsing never treats `-25` as a flag.

### Identify a build or check a skybox
```powershell
cs2shot.exe render --map de_mirage --pos "1376 -304 -80" --origin eye --ang="-18,-124.23,0" --debug-watermark --sidecar --out sky.png
cs2shot.exe render --map de_mirage --pos "1376 -304 -80" --origin eye --ang="-18,-124.23,0" --no-sky --debug-watermark --sidecar --out no-sky.png
```

`--debug-watermark` stamps the executable's build commit in the upper right, independently of the HUD. It's off by default. Sidecars include `buildCommit` (full SHA or `unknown`), `buildDirty` (source/build files modified at build time, or `null` if unavailable) and `debugWatermark`. A dirty build can share its SHA with other builds that contain different local edits.

Use `--verbose` or the sidecar's `skybox` section to inspect the prefab, camera and scene count. `PassSelected` is inferred from the renderer's active view state. The sky may be occluded at the current camera position. `--no-sky` disables the 3D sky pass; a background sky can remain. `--no-post-process` and `--no-particles` control post-processing and scene particles.

### Batch render (keeps each map warm in VRAM)
```powershell
cs2shot.exe batch --input shots.jsonl --out-dir ./renders --benchmark
```

Use `batch --debug-watermark` to stamp every frame, or `output.debugWatermark` per line. Example `shots.jsonl`:

```jsonl
{"map":"de_mirage","camera":{"position":{"X":1376,"Y":-304,"Z":-80},"origin":"Eye","pitch":-3.3,"yaw":-147},"viewmodel":{"item":"weapon_awp","zoomLevel":2},"quality":{"enableSkybox":true,"enablePostProcess":true,"enableParticles":true},"output":{"path":"zoom.png","writeMetadataSidecar":true}}
{"demo":{"path":"match.dem","player":"0","tick":150},"viewmodel":{"leftHand":false},"output":{"path":"pov.png","debugWatermark":true}}
```

Demo requests inherit the recorded map, camera and supported viewmodel fields. Override the map, vertical FOV or individual viewmodel fields as needed. `--player` accepts a name, SteamID64 or zero-based slot. `--left-hand` and `--right-hand` override the recorded hand. Without `--tick` or `--round`, the renderer advances to tick 1000 or the end of a shorter recording.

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

# Show active utility at a demo tick
cs2shot.exe render --demo match.dem --tick 18300 --player 0 --show-utility true --out utility.png

# Decode a current CS2 crosshair share code (CS... format)
cs2shot.exe decode-crosshair "CS499DOyymr6K7oR4kBcAZTsPPsWkRtRtz34ws8Zk5bq9f"

# List available maps
cs2shot.exe maps

# Compare two screenshots (MAE, RMSE, PSNR, SSIM + optional diff heatmap)
cs2shot.exe diff a.png b.png --heatmap diff.png
```

`diff` computes luminance SSIM in Gaussian windows (11×11, σ=1.5, reduced for small images). Identical images have `"PsnrDb": "Infinity"`.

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

- `--show-utility true` uses CS2 groundfire particles and scorch materials. The renderer estimates the fill and perimeter from active burn positions, surface normals and available map collision. Flames share the inferno's age; scorch marks last while the patches burn. Smoke combines native particles with a depth-tested approximation of the volume from decoded initial voxels (a spherical fallback if unavailable). It does not reproduce the game's full fluid simulation or bullet holes. `--no-particles` disables both effects.

- Rebuild older bundles to include referenced sky archives, CS2 rendering settings, both teams and all supported viewmodel animation states. `bundle.json` lists unresolved `MissingReferences`. In the three-map test these were 212 bake-cache textures and 16 `.vgcxdata_c` references. Bundled and installed-asset renders can differ.
- Crosshair share codes use only the current dash-free `CS...` (`cs2-v1`) container. Legacy `CSGO-...` codes are intentionally unsupported.
