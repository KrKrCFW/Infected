# DEX — The Mechanic

Rigged, skinned and animated Unity character built from the "MODEL 1: DEX (THE MECHANIC)" reference. Built procedurally in Blender 4.3.2, exported to FBX, imported and wired for Unity 2022.3 Built-in Render Pipeline.

## Use in your project

1. Drag `Assets/Characters/Dex/Dex.prefab` into a scene (root object name `Dex`, ~2.0 m tall, origin at the feet, faces +Z).
2. It already carries:
   - `Animator` with `Dex.controller` (states `Idle`, `Walk`, `Run`, `Work`; parameters `MoveSpeed` float, `Working` bool)
   - `DexCharacterDriver` — auto-drives locomotion from the transform's planar velocity, or accepts manual pose calls
   - `LensFlashlight` point/spot light parented to the `device` bone, aimed along the gadget barrel
   - 34 Standard materials under `Assets/Characters/Dex/Materials/` (emissive lens, indicator mapped with lens)
3. Standalone demo: open `Assets/Scenes/DexShowcase.unity` and press Play. Keys `1`–`4` pin Idle/Walk/Run/Work, `0` resumes the auto cycle.

## Clips (30 fps, looped)

| Clip | Length | Notes |
|---|---|---|
| `Idle` | 2.00 s | breathing, worried glances, antenna wobble |
| `Walk` | 1.00 s | careful two-handed carry, kid stride |
| `Run` | 0.67 s | faster stride, forward lean, bigger antenna whip |
| `Work` | 1.50 s | leans in and fiddles with the gadget |

## Driver API

```csharp
using Infected;

var dex = GetComponent<DexCharacterDriver>();

// Auto mode (default): move the transform, Idle/Walk/Run follow planar speed.
// Speed > 0.12 m/s enters Walk, > 3.0 m/s enters Run; SetWorking latches Work while standing still.
dex.SetWorking(true);   // stand at a workbench
dex.SetWorking(false);

// Manual mode: cutscenes, showcase, scripted animation.
dex.DriveManual(DexCharacterDriver.DexPose.Work);
dex.DriveManual(1.8f, false);   // explicit planar speed (m/s)
dex.ResumeAutoDrive();
```

When you supply your own locomotion (CharacterController, bot navigator), call `DriveManual(speed, working)` every frame or leave `driveFromTransform` on and only move the transform.

## Rig

- Bone hierarchy: `root → hips → spine → chest → neck → head → (jaw, antenna)`; `chest → shoulder.L/R → upperarm → forearm → hand`; `hand.R → device`; `hips → thigh.L/R → shin → foot`.
- Rigid vertex-group skinning (each part 100% to one bone), 23 bones, one skinned mesh (`Dex_Mesh`), 34 material slots.
- The `device` bone carries the entire homemade flashlight gadget; the lens glow material is `Dex_DeviceLens`.
- Head/eyes/goggles/hair/antenna all part of the `head` bone; `jaw` is poseable separately.

## Source + rebuild

- Blender generator: `CharacterPreviews/blender/build_dex.py` (with `dex_common.py`, `dex_head.py`, `dex_torso.py`, `dex_arms.py`, `dex_legs.py`). Run with Blender 4.3:
  `blender.exe -b -P CharacterPreviews/blender/build_dex.py` → writes `Dex.fbx`, `dex.blend`, `renders/dex_*.png`.
- Unity wiring: `Assets/Editor/DexAssetBuilder.cs`.
  - Menu: **Infected → Dex → Rebuild Character Asset** / **Render Previews** / **Validate Character Asset**.
  - Batch rebuild + validate + previews:
    `Unity.exe -batchmode -quit -projectPath <project> -executeMethod Infected.EditorTools.DexAssetBuilder.RebuildAll -logFile Logs/dex-rebuild.log`
- Note: material colors live in two mirrored tables (`dex_common.py` `setup_materials()` and `DexAssetBuilder.MaterialTable`). Edit both when retinting.

## Previews

- Blender Cycles renders: `CharacterPreviews/blender/renders/dex_{front,threequarter,side,back}.png`
- Unity renders (Standard shader, sampled clips): `CharacterPreviews/previews/02_dex_{hero,front,walk,run,run_side,work}.png`
