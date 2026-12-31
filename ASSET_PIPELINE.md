# Infected — External Asset Pipeline

Source art lives **outside `Assets/`**. Only finished, import-ready exports go into Unity.
Heavy working files (`.blend`, `.kra`, `.aup3`) stay in `SourceArt/` and are tracked with **Git LFS**.

```
Infected/
├─ SourceArt/
│  ├─ Blender/    *.blend working files (props, weapons, vents, characters)
│  │               export_unity_fbx.py helper
│  ├─ Krita/      *.kra working files (textures, decals, UI icons, posters)
│  └─ Audacity/   *.aup3 projects (SFX / voice editing)
├─ Assets/
│  ├─ Art/
│  │  ├─ Models/   *.fbx  (imported, ready for scenes/prefabs)
│  │  ├─ Textures/ *.png  (albedo / normal / mask maps)
│  │  └─ UI/       *.png  (icons, HUD sprites, posters)
│  └─ Audio/
│     └─ SFX/      *.wav / *.ogg
├─ .gitignore
├─ .gitattributes  (LFS rules for fbx, blend, kra, png, wav, ogg, mp3, psd, tga, exr)
└─ ASSET_PIPELINE.md  (this file)
```

Naming rules for every file that enters `Assets/`:
- Models: `SM_<PropName>.fbx` (static mesh), `SK_<CharName>.fbx` (skinned character), `T_<Name>_<Map>.png` (texture)
- Audio: `SFX_<Name>.wav` / `SFX_<Name>.ogg`, `AMB_<Name>.ogg`
- No spaces, no version suffixes (`_final`, `_v2`), no uppercase extensions.

---

## 0. Installed tools on this machine

| Tool | Version | Executable |
|---|---|---|
| Blender (portable) | 5.3.1 | `C:\Users\haema\AppData\Local\Programs\Blender\blender.exe` |
| Krita | 5.3.5 | `C:\Program Files\Krita (x64)\bin\krita.exe` |
| Audacity (portable) | 4.0.2 | `C:\Users\haema\AppData\Local\Programs\Audacity\bin\Audacity4.exe` |

`export_unity_fbx.py` was verified against Blender 5.3.1 (`SM_BaseballBat.fbx` exported clean).

## 1. Blender → Unity

**Target:** Blender 3.6 LTS, 4.2 LTS or 5.3. Built-in Render Pipeline, Standard shader, scale 1 unit = 1 metre.

### Contract

| Setting | Value |
|---|---|
| Unit scale | Metric, Scale `1.0` (1 BU = 1 m) |
| Axis | `-Z Forward`, `Y Up` (Unity convention) |
| Transforms | Applied before export — `Ctrl+A → All Transforms` |
| Object origin | Pivot at base-centre for props, feet-centre for characters |
| Rotation on export | `(0, 0, 0)` in Unity, scale `(1, 1, 1)` |
| Static mesh | `SM_PropName` |
| Skinned mesh | `SK_CharName` (armature named `Armature`, single root) |
| Poly budget | Props ≤ 5k tris, hero props ≤ 15k, characters ≤ 25k |

### Manual export (copy-paste steps)

1. Select **only** the mesh(es) to export.
2. `Ctrl+A → All Transforms` (or `Object → Apply → All Transforms`).
3. Verify `N` panel: Location `0,0,0`, Rotation `0,0,0`, Scale `1,1,1` for static props.
4. Rename the object following the convention: `SM_PropName` / `SK_CharName`.
5. `File → Export → FBX (.fbx)`.
6. In the FBX panel set exactly:
   - Path Mode: **Copy**, Include: **Selected Objects** (tick `Limit to: Selected Objects`)
   - Transform: Scale `1.0`, Apply Scalings **FBX Units Scale**, Forward **-Z Forward**, Up **Y Up**, tick **Apply Unit**, tick **Use Space Transform**
   - Geometry: Smoothing **Face**, tick **Tangents**, tick **Apply Modifiers** (and Triangulate only if a mesh has n-gons Unity renders badly)
   - Armature (characters only): untick `Add Leaf Bones`, Armature Node **Null**
   - Bake Animation: off for static, on only for characters with clips
   - Path Mode: **Auto**; do **not** embed textures (Unity reads PNG from `Assets/Art/Textures/`)
7. Export to `D:\ProjectsKrKr\Games_Lab\Infected\Assets\Art\Models\SM_PropName.fbx`.

### Helper script (optional, this folder)

`SourceArt/Blender/export_unity_fbx.py` batch-exports meshes with all of the above baked in.

- **GUI:** Blender → Scripting workspace → Open `SourceArt/Blender/export_unity_fbx.py` → Run Script → 3D Viewport `N` → **Unity FBX** tab → choose output folder → *Export Selected / Named*.
- **CLI:**

```bat
"C:\Program Files\Blender Foundation\Blender 4.2\blender.exe" --background "SourceArt\Blender\MaintenanceCrate.blend" --python "SourceArt\Blender\export_unity_fbx.py" -- --out "Assets\Art\Models" --all
```

Pass specific objects with `--names "MaintenanceCrate,RetroCRT"` instead of `--all`, or `--selection` to use the saved selection.
Default output folder is `Assets/Art/Models`.

### Unity import check (after the FBX lands)

1. Select the FBX in Unity → Inspector: Scale Factor `1`, Check `Convert Units`, `Bake Axis Conversion` **off** (already baked), Normals **Import**, Tangents **Calculate Mikktspace**, Blend Shape Normals **Calculate**.
2. Drag into a scene: root should show Rotation `(0,0,0)`, Scale `(1,1,1)`.
3. Materials: extract or use `SM_*` materials in `Assets/Art/Models/` — assign **Standard** shader, slot the texture maps from §2.
4. Colliders are added in the scene builder / prefab, never authored in the FBX.

### First 5 props to replace primitive cubes (in priority order)

| # | Asset | Unity target | Source file |
|---|---|---|---|
| 1 | `BaseballBat` | `SM_BaseballBat.fbx` | `SourceArt/Blender/BaseballBat.blend` |
| 2 | `RubberChicken` | `SM_RubberChicken.fbx` | `SourceArt/Blender/RubberChicken.blend` |
| 3 | `FoamHammer` | `SM_FoamHammer.fbx` | `SourceArt/Blender/FoamHammer.blend` |
| 4 | `MaintenanceCrate` | `SM_MaintenanceCrate.fbx` | `SourceArt/Blender/MaintenanceCrate.blend` |
| 5 | `RetroCRT` | `SM_RetroCRT.fbx` | `SourceArt/Blender/RetroCRT.blend` |

Each `.blend` goes in `SourceArt/Blender/`, each export in `Assets/Art/Models/` with its textures in `Assets/Art/Textures/`.

---

## 2. Krita → Unity

**Target:** Krita 5.x. Standard shader = **Metallic workflow**.

### Texture sizes

| Use | Size | Notes |
|---|---|---|
| Small props, decals, icons | `512×512` | mip-mapped, uncompressed enough |
| Standard props, walls, floors | `1024×1024` | default for this project |
| Hero assets, characters, posters | `2048×2048` | only when the asset is seen close-up |
| Rule | power-of-two only | 64, 128, 256, 512, 1024, 2048, 4096 |

### Tiling / seamless workflow (Krita)

1. Canvas size power-of-two (1024 or 2048), no transparency needed for surface maps.
2. Enable **Wrap Around Mode** (`W`) while painting.
3. Offset test before export: `Layer → Transform → Offset…` set X/Y to half the canvas; seams become visible in the centre — fix, then undo the offset.
4. Export with the same UV layout across all maps: `T_<Name>_Albedo.png`, `T_<Name>_Normal.png`, `T_<Name>_Mask.png` (and `_AO.png` if separate).

### Unity Standard shader map packing

| Standard slot | Texture | Channel | Export notes |
|---|---|---|---|
| Albedo | `T_Name_Albedo.png` | RGB (A = transparency) | sRGB **on** in Unity; RGB 8-bit PNG |
| Normal | `T_Name_Normal.png` | RGB tangent-space OpenGL-style (green up) | sRGB **off**; Krita: `Filters → Other → Normalize`, or paint in 50% grey + overlay; import as **Normal map** |
| Metallic | `T_Name_Mask.png` | **R = Metallic** | 0 = dielectric (plastic, wood, concrete), 1 = metal |
| Smoothness | `T_Name_Mask.png` | **A = Smoothness** (= 1 − Roughness) | white = gloss, black = matte; sRGB **off** |
| Occlusion | `T_Name_AO.png` | RGB | optional AO pack; sRGB **off** |
| Emission | `T_Name_Emission.png` | RGB | only for CRT screens, lamps, signs |

Packing the Metallic + Smoothness mask in Krita:
1. Open `Mask.kra` with groups `R_Metallic` and `A_Smoothness`, each a greyscale paint layer.
2. Recombine before export: R = metallic layer, A = smoothness layer (or keep separate greyscale PNGs and let the Unity importer/Standard material pick the packed one).
3. Export `T_Name_Mask.png` as **PNG, 8-bit/channel RGB(A), uncompressed, sRGB**. In Unity Inspector: sRGB **off**, Alpha Is Transparency off, Compression High Quality.

### UI / poster export

- Export format **PNG-32**, straight alpha, no matte, canvas cropped to content bounds or exact power-of-two sprite size.
- Icons: `256×256` or `512×512`, transparent background, centred, safe margin ≥ 8 px.
- Posters: `1024×2048` or `2048×1024`; keep text inside a 64 px safe border.
- Krita: `File → Export…` → PNG → uncheck `Store alpha channel (transparency) as …` options that premultiply; use **PNG (alpha)**. Save a `.kra` to `SourceArt/Krita/`, the PNG to `Assets/Art/UI/` (UI) or `Assets/Art/Textures/` (decals/props).
- Unity UI import: Texture Type **Sprite (2D and UI)**, Alpha Is Transparency **on**, Mesh Type Full Rect, Filter Bilinear, Compression High Quality, Max Size matching canvas.

---

## 3. Audacity → Unity

**Target:** Audacity 3.4+. `SourceArt/Audacity/` holds `.aup3` projects; exports go to `Assets/Audio/SFX/`.

### Export specs

| Clip type | Channels | Sample rate | Format | Peak level | Trim |
|---|---|---|---|---|---|
| One-shot SFX (footsteps, clicks, bonk, squeak, boing, cough, USB, spark) | **Mono** | **44.1 kHz** | WAV 16-bit PCM (or OGG Vorbis q6) | Normalized to **-1 dB** peak | silence at head/tail removed |
| Ambient loops (generator hum, vent crawl, room tone) | Mono (or stereo if spatial width matters) | 44.1 kHz | OGG Vorbis q5–q6 (or WAV) | **-1 dB** peak for one-shots; loops -3 dB | exact loop boundaries, no fade at loop point |
| UI / stingers | Mono | 44.1 kHz | WAV | -1 dB | head silence removed, tail fade 10–20 ms |

### Copy-paste Audacity workflow

1. New project → `File → Save Project As…` → `SourceArt/Audacity/<Name>.aup3`.
2. Record / import raw audio at 44.1 kHz.
3. Trim head/tail silence: select clip region → `Ctrl+T` (`Edit → Remove Special → Trim Audio`); then `Effect → Fade Out` ≤ 20 ms on the tail to avoid clicks.
4. Normalize to -1 dB: `Effect → Volume and Compression → Normalize…` → tick *Remove DC offset*, Peak Amplitude **-1.0 dB**, untick *Normalize stereo channels independently*.
5. Mono: `Tracks → Mix → Mix Stereo Down to Mono` (or export `Channels: Mono`).
6. Sample rate: `Audio Setup → Audio Settings` project rate **44100 Hz**; export `File → Export Audio…` → WAV → **Signed 16-bit PCM**, `Format: WAV`, `Encoding: Signed 16-bit PCM`, channels **Mono**.
7. Export as `SFX_<Name>.wav` into `Assets/Audio/SFX/`.

### Loops (ambience / generator hum)

1. Trim so the clip length is an exact number of bars/cycles if tonal (e.g. 2.000 s at 44.1 kHz = 88,200 samples).
2. Find a zero-crossing at both ends: `Edit → Find Zero Crossings` (`Z`) before cutting start and end.
3. Crossfade the seam: duplicate the clip, place the copy 0.5 s before the end, apply a 0.5 s `Effect → Crossfade Clips` at the boundary; the loop point must not click.
4. In Unity: select the clip → Inspector → tick **Load In Background**, **Preload Audio Data**; set **Load Type: Compressed In Memory** (OGG) or Decompress On Load (short WAV); tick **Loop** for ambient clips or set loop in code (`AudioSource.loop = true`).
5. Test: play the loop 10× back-to-back, listen for a click or level jump at the seam.

### First 10 sounds to replace `SfxSynth`

`SfxSynth` currently synthesises 16 clips (see `Assets/Scripts/Audio/SfxId.cs`). Replace these 10 first, keeping the `SfxId` slot order unchanged:

| # | `SfxId` slot | File | Type | Length guide | Notes |
|---|---|---|---|---|---|
| 1 | 15 `FlashlightClick` | `SFX_FlashlightClick.wav` | one-shot mono | 0.08–0.15 s | sharp mechanical click, -1 dB |
| 2 | 8 `VentEnter` | `SFX_VentEnter.wav` | one-shot mono | 0.3–0.5 s | metal grate scrape/slide |
| 3 | 9 `VentTravel` | `SFX_VentTravel.wav` | one-shot or loop mono | 0.6–1.2 s | echoing crawl/rattle |
| 4 | 10 `VentExit` | `SFX_VentExit.wav` | one-shot mono | 0.3–0.5 s | hatch pop + shuffle |
| 5 | 11 `ItemPickup` | `SFX_ItemPickup.wav` | one-shot mono | 0.15–0.25 s | soft plastic grab |
| 6 | 6 `WireConnect` | `SFX_WireConnect.wav` | one-shot mono | 0.15–0.3 s | plug click + tiny spark |
| 7 | 1 `ContaminationStab` | `SFX_Contamination.wav` | one-shot mono | 0.3–0.6 s | wet squelch / low buzz |
| 8 | 7 `ErrorBuzz` | `SFX_ErrorBuzz.wav` | one-shot mono | 0.2–0.4 s | terminal reject buzz |
| 9 | 3 `HoldComplete` | `SFX_HoldComplete.wav` | one-shot mono | 0.2–0.3 s | positive confirm tick |
| 10 | — (new) `Amb_GeneratorHum` | `AMB_GeneratorHum.ogg` | seamless loop mono | 4–8 s | Maintenance generator, zero-crossing loop |

The remaining `SfxId` slots (`TaskComplete`, `HoldTick`, `UiOpen`, `UiClose`, `RoleSwitch`, `WinStinger`, `LoseStinger`) stay on `SfxSynth` until replaced; wire the new clips through `SfxDirector` without reordering the enum.

---

## 4. Git / LFS quick reference

```bash
git lfs install                       # once per machine
git lfs track "*.fbx"                 # .gitattributes already tracks the full list
git add .gitattributes
git commit -m "chore: asset pipeline scaffold, gitignore and LFS attributes"
```

- LFS-tracked files are pulled with `git lfs pull` after cloning.
- `SourceArt/` working files are tracked (LFS); `Library/`, `Temp/`, `Obj/`, `Builds/`, `Logs/`, `UserSettings/`, `.vs/`, `.idea/`, `*.csproj`, `*.sln` are ignored.
- `.meta` files under `Assets/` are always tracked — never hand-edit or delete them.
