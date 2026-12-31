"""generate_unity_materials.py — author Unity Standard .mat assets for the weapon props.

Reads the Unity GUIDs from Assets/Art/Textures/T_*_Albedo.png.meta and writes Standard-shader
material YAML into Assets/Art/Materials/ so the SM_BaseballBat / SM_RubberChicken / SM_FoamHammer
materials use the generated albedo textures with bright, first-person-readable colours.

Run after generate_prop_textures.py and after Unity has imported the textures (meta GUIDs exist):
    python SourceArt/Krita/generate_unity_materials.py
"""

import os
import re

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TEX_DIR = os.path.join(ROOT, "Assets", "Art", "Textures")
MAT_DIR = os.path.join(ROOT, "Assets", "Art", "Materials")

# name, rgb, glossiness, metallic, albedo texture file (or None)
MATERIALS = [
    ("M_BatWood", (1.0, 0.96, 0.90), 0.50, 0.0, "T_BaseballBat_Albedo.png"),
    ("M_BatGrip", (0.24, 0.15, 0.09), 0.14, 0.0, None),
    ("M_BatCap", (0.93, 0.88, 0.76), 0.48, 0.0, None),
    ("M_ChickenRubber", (1.0, 0.98, 0.94), 0.72, 0.0, "T_RubberChicken_Albedo.png"),
    ("M_ChickenComb", (0.95, 0.10, 0.07), 0.50, 0.0, None),
    ("M_ChickenBeak", (1.00, 0.50, 0.04), 0.55, 0.0, None),
    ("M_ChickenEye", (0.02, 0.02, 0.02), 0.86, 0.0, None),
    ("M_ChickenFoot", (1.00, 0.55, 0.06), 0.50, 0.0, None),
    ("M_HammerFoam", (0.95, 0.97, 1.00), 0.22, 0.0, "T_FoamHammer_Albedo.png"),
    ("M_HammerBand", (1.00, 0.25, 0.62), 0.34, 0.0, None),
    ("M_HammerGrip", (0.06, 0.07, 0.09), 0.12, 0.0, None),
    ("M_HammerCap", (0.95, 0.95, 0.93), 0.28, 0.0, None),
]


def read_guid(meta_path):
    with open(meta_path, "r", encoding="utf-8", errors="ignore") as f:
        text = f.read()
    m = re.search(r"^guid:\s*([0-9a-f]{32})", text, re.M)
    if not m:
        raise RuntimeError("No guid in " + meta_path)
    return m.group(1)


TEMPLATE = """%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Shader: {{fileID: 46, guid: 0000000000000000f000000000000000, type: 0}}
  m_Parent: {{fileID: 0}}
  m_ModifiedSerializedProperties: 0
  m_ValidKeywords: []
  m_InvalidKeywords: []
  m_LightmapFlags: 4
  m_EnableInstancingVariants: 1
  m_DoubleSidedGI: 0
  m_CustomRenderQueue: -1
  stringTagMap: {{}}
  disabledShaderPasses: []
  m_LockedProperties: 
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs:
    - _BumpMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _DetailAlbedoMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _DetailMask:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _DetailNormalMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _EmissionMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _MainTex:
        m_Texture: {main_tex}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _MetallicGlossMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _OcclusionMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    - _ParallaxMap:
        m_Texture: {{fileID: 0}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    m_Ints: []
    m_Floats:
    - _BumpScale: 1
    - _Cutoff: 0.5
    - _DetailNormalMapScale: 1
    - _DstBlend: 0
    - _GlossMapScale: 1
    - _Glossiness: {glossiness}
    - _GlossyReflections: 1
    - _Metallic: {metallic}
    - _Mode: 0
    - _OcclusionStrength: 1
    - _Parallax: 0.02
    - _SmoothnessTextureChannel: 0
    - _SpecularHighlights: 1
    - _SrcBlend: 1
    - _UVSec: 0
    - _ZWrite: 1
    m_Colors:
    - _Color: {{r: {r}, g: {g}, b: {b}, a: 1}}
    - _EmissionColor: {{r: 0, g: 0, b: 0, a: 1}}
  m_BuildTextureStacks: []
"""


def main():
    os.makedirs(MAT_DIR, exist_ok=True)
    for name, rgb, gloss, metallic, tex in MATERIALS:
        if tex:
            guid = read_guid(os.path.join(TEX_DIR, tex + ".meta"))
            main_tex = "{fileID: 2800000, guid: %s, type: 3}" % guid
        else:
            main_tex = "{fileID: 0}"
        text = TEMPLATE.format(name=name, r=rgb[0], g=rgb[1], b=rgb[2], glossiness=gloss,
                               metallic=metallic, main_tex=main_tex)
        path = os.path.join(MAT_DIR, name + ".mat")
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(text)
        print(f"[Mat] {name}.mat  albedo={'yes' if tex else 'flat'}  gloss={gloss}")


if __name__ == "__main__":
    main()
