"""build_priority_props.py — generate the 5 priority low-poly props and save their .blend sources.

Run headless with Blender 5.3.1:
    blender --background --factory-startup --python SourceArt/Blender/build_priority_props.py

Each prop is built from primitives, joined into one static mesh named after the prop
(export_unity_fbx.py turns that into SM_<PropName>.fbx), recentered so the pivot is
base-centre, and saved to SourceArt/Blender/<PropName>.blend.

Units: 1 Blender unit = 1 metre, Z up in Blender (exported -Z Forward / Y Up by the helper).
Pivot: base-centre for every prop (minimum Z and XY bounds centred on the origin).
"""

import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
TEX_DIR = os.path.abspath(os.path.join(HERE, "..", "..", "Assets", "Art", "Textures"))


def attach_albedo(mat, filename):
    """Wire an external albedo PNG (Assets/Art/Textures) into the Principled Base Color."""
    path = os.path.join(TEX_DIR, filename)
    if not os.path.exists(path):
        print(f"[BuildProps] WARN albedo missing: {path}")
        return
    img = bpy.data.images.load(path, check_existing=True)
    try:
        img.colorspace_settings.name = "sRGB"
    except Exception:
        pass
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf is None:
        return
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = img
    tex.interpolation = "Linear"
    tex.location = (-320, 220)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])


# --------------------------------------------------------------------------- #
# Helpers
# --------------------------------------------------------------------------- #

def reset_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.unit_settings.system = "METRIC"
    bpy.context.scene.unit_settings.scale_length = 1.0


def make_material(name, color, metallic=0.0, roughness=0.65, emission=None, emission_strength=0.0):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = (color[0], color[1], color[2], 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if emission is not None and "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (emission[0], emission[1], emission[2], 1.0)
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = emission_strength
    mat.diffuse_color = (color[0], color[1], color[2], 1.0)
    return mat


def finish_part(obj, material):
    obj.data.materials.clear()
    obj.data.materials.append(material)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return obj


def box(material, size, loc, rot=(0.0, 0.0, 0.0), name="part"):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = size
    return finish_part(obj, material)


def cyl(material, radius, depth, loc, rot=(0.0, 0.0, 0.0), vertices=12, name="part"):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    return finish_part(obj, material)


def cone(material, radius1, radius2, depth, loc, rot=(0.0, 0.0, 0.0), vertices=12, name="part"):
    bpy.ops.mesh.primitive_cone_add(vertices=vertices, radius1=radius1, radius2=radius2, depth=depth, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    return finish_part(obj, material)


def sphere(material, radius, loc, scale=(1.0, 1.0, 1.0), rot=(0.0, 0.0, 0.0), segments=12, rings=8, name="part"):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=segments, ring_count=rings, radius=radius, location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    return finish_part(obj, material)


def join_and_recenter(name, parts):
    bpy.ops.object.select_all(action="DESELECT")
    for part in parts:
        part.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    if len(parts) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = name
    obj.data.name = name

    mesh = obj.data
    xs = [v.co.x for v in mesh.vertices]
    ys = [v.co.y for v in mesh.vertices]
    zs = [v.co.z for v in mesh.vertices]
    cx = (min(xs) + max(xs)) * 0.5
    cy = (min(ys) + max(ys)) * 0.5
    min_z = min(zs)
    for v in mesh.vertices:
        v.co.x -= cx
        v.co.y -= cy
        v.co.z -= min_z

    # Consistent outward normals after the recentre.
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode="OBJECT")

    obj.location = (0.0, 0.0, 0.0)
    obj.rotation_euler = (0.0, 0.0, 0.0)
    obj.scale = (1.0, 1.0, 1.0)

    tris = sum(max(0, len(p.vertices) - 2) for p in mesh.polygons)
    dims = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    print(f"[BuildProps] {name}: verts={len(mesh.vertices)} polys={len(mesh.polygons)} tris={tris} "
          f"size=({dims[0]:.2f}, {dims[1]:.2f}, {dims[2]:.2f}) m")
    return obj


def save_blend(name):
    path = os.path.join(HERE, name + ".blend")
    bpy.ops.wm.save_as_mainfile(filepath=path, check_existing=False)
    print(f"[BuildProps] saved {path}")
    return path


# --------------------------------------------------------------------------- #
# 1. BaseballBat — wooden bat, 0.86 m, pivot at knob base
# --------------------------------------------------------------------------- #

def build_baseball_bat():
    reset_scene()
    # Colour polish: warm honey wood + pale taped band/grip so the bat reads under sun and flashlight.
    wood = make_material("M_BatWood", (0.82, 0.56, 0.27), roughness=0.40)
    attach_albedo(wood, "T_BaseballBat_Albedo.png")
    tape = make_material("M_BatGrip", (0.24, 0.15, 0.09), roughness=0.88)
    cap = make_material("M_BatCap", (0.93, 0.88, 0.76), roughness=0.50)

    parts = []
    # Knob + handle + tapered barrel + rounded end cap, all along +Z.
    parts.append(cyl(wood, 0.030, 0.022, (0, 0, 0.011), vertices=12, name="knob"))
    parts.append(cone(wood, 0.019, 0.022, 0.30, (0, 0, 0.172), vertices=12, name="handle"))
    parts.append(cone(wood, 0.022, 0.034, 0.50, (0, 0, 0.572), vertices=12, name="barrel"))
    parts.append(cone(wood, 0.034, 0.020, 0.035, (0, 0, 0.839), vertices=12, name="shoulder"))
    parts.append(sphere(wood, 0.020, (0, 0, 0.855), scale=(1.0, 1.0, 0.55), segments=12, rings=7, name="cap"))
    # Grip tape bands.
    for i in range(6):
        z = 0.040 + i * 0.036
        parts.append(cyl(tape, 0.0215, 0.028, (0, 0, z), vertices=12, name=f"tape_{i}"))
    # Barrel end ring.
    parts.append(cyl(cap, 0.0225, 0.006, (0, 0, 0.853), vertices=12, name="endring"))
    return join_and_recenter("BaseballBat", parts), "BaseballBat"


# --------------------------------------------------------------------------- #
# 2. RubberChicken — yellow rubber chicken prop, ~0.50 m, pivot base-centre
# --------------------------------------------------------------------------- #

def build_rubber_chicken():
    reset_scene()
    # Colour polish: bright saturated rubber-chicken yellow, glossy rubber, vivid beak/comb/feet.
    yellow = make_material("M_ChickenRubber", (1.00, 0.86, 0.05), roughness=0.28)
    attach_albedo(yellow, "T_RubberChicken_Albedo.png")
    red = make_material("M_ChickenComb", (0.95, 0.10, 0.07), roughness=0.45)
    orange = make_material("M_ChickenBeak", (1.00, 0.50, 0.04), roughness=0.40)
    black = make_material("M_ChickenEye", (0.02, 0.02, 0.02), roughness=0.15)
    foot = make_material("M_ChickenFoot", (1.00, 0.55, 0.06), roughness=0.45)

    parts = []
    # Body: upright-ish oval, wider than deep.
    parts.append(sphere(yellow, 0.13, (0, 0, 0.145), scale=(0.78, 0.95, 1.25), segments=14, rings=9, name="body"))
    # Neck + head.
    parts.append(cone(yellow, 0.050, 0.036, 0.14, (0, -0.035, 0.325), rot=(0.28, 0, 0), vertices=10, name="neck"))
    parts.append(sphere(yellow, 0.050, (0, -0.060, 0.405), scale=(0.95, 1.05, 1.0), segments=12, rings=8, name="head"))
    # Beak (two cones, pointing -Y forward).
    parts.append(cone(orange, 0.022, 0.004, 0.060, (0, -0.122, 0.407), rot=(-1.5708, 0, 0), vertices=8, name="beak_upper"))
    parts.append(cone(orange, 0.016, 0.003, 0.045, (0, -0.115, 0.391), rot=(-1.5708, 0, 0), vertices=8, name="beak_lower"))
    # Comb (3 red knobs) and wattle.
    for i, zz in enumerate((0.445, 0.465, 0.445)):
        parts.append(sphere(red, 0.017, (0, -0.075 + i * 0.018, zz), scale=(0.65, 1.0, 1.0), segments=8, rings=6, name=f"comb_{i}"))
    parts.append(sphere(red, 0.014, (0, -0.112, 0.370), scale=(0.8, 0.8, 1.2), segments=8, rings=6, name="wattle"))
    # Eyes.
    for sx in (-0.028, 0.028):
        parts.append(sphere(black, 0.008, (sx, -0.100, 0.420), segments=8, rings=6, name="eye"))
    # Wings (flattened ellipsoids).
    parts.append(sphere(yellow, 0.075, (-0.105, 0.015, 0.155), scale=(0.32, 1.15, 1.0), segments=10, rings=7, name="wing_l"))
    parts.append(sphere(yellow, 0.075, (0.105, 0.015, 0.155), scale=(0.32, 1.15, 1.0), segments=10, rings=7, name="wing_r"))
    # Tail fan pointing back/up.
    parts.append(cone(yellow, 0.055, 0.008, 0.13, (0, 0.125, 0.235), rot=(-0.9, 0, 0), vertices=8, name="tail"))
    # Feet.
    for sx in (-0.040, 0.040):
        parts.append(box(foot, (0.045, 0.085, 0.016), (sx, -0.030, 0.008), name="foot"))
        for toe in (-0.025, 0.0, 0.025):
            parts.append(box(foot, (0.012, 0.040, 0.012), (sx + toe * 0.6, -0.082, 0.007), name="toe"))
    return join_and_recenter("RubberChicken", parts), "RubberChicken"


# --------------------------------------------------------------------------- #
# 3. FoamHammer — toy foam mallet, 0.41 m tall, head along X
# --------------------------------------------------------------------------- #

def build_foam_hammer():
    reset_scene()
    # Colour polish: vibrant cyan foam + hot-pink safety bands so the mallet pops in hand.
    foam = make_material("M_HammerFoam", (0.06, 0.62, 0.96), roughness=0.82)
    attach_albedo(foam, "T_FoamHammer_Albedo.png")
    band = make_material("M_HammerBand", (1.00, 0.25, 0.62), roughness=0.75)
    grip = make_material("M_HammerGrip", (0.06, 0.07, 0.09), roughness=0.9)
    cap = make_material("M_HammerCap", (0.95, 0.95, 0.93), roughness=0.75)

    parts = []
    # Handle along +Z with grip wrap and pommel.
    parts.append(cyl(grip, 0.022, 0.115, (0, 0, 0.0575), vertices=12, name="grip"))
    parts.append(cyl(cap, 0.026, 0.014, (0, 0, 0.007), vertices=12, name="pommel"))
    parts.append(cyl(foam, 0.019, 0.23, (0, 0, 0.225), vertices=12, name="shaft"))
    # Head: cylinder along X plus rounded ends.
    parts.append(cyl(foam, 0.078, 0.30, (0, 0, 0.345), rot=(0, 1.5708, 0), vertices=14, name="head"))
    parts.append(sphere(foam, 0.078, (-0.150, 0, 0.345), scale=(0.35, 1.0, 1.0), segments=12, rings=8, name="head_end_l"))
    parts.append(sphere(foam, 0.078, (0.150, 0, 0.345), scale=(0.35, 1.0, 1.0), segments=12, rings=8, name="head_end_r"))
    # Orange bands near both ends.
    parts.append(cyl(band, 0.081, 0.034, (-0.095, 0, 0.345), rot=(0, 1.5708, 0), vertices=14, name="band_l"))
    parts.append(cyl(band, 0.081, 0.034, (0.095, 0, 0.345), rot=(0, 1.5708, 0), vertices=14, name="band_r"))
    # Collar where head meets handle.
    parts.append(cyl(grip, 0.032, 0.024, (0, 0, 0.300), vertices=12, name="collar"))
    return join_and_recenter("FoamHammer", parts), "FoamHammer"


# --------------------------------------------------------------------------- #
# 4. MaintenanceCrate — wooden crate + dark frame + metal fittings, 0.80 x 0.56 x 0.50 m
# --------------------------------------------------------------------------- #

def build_maintenance_crate():
    reset_scene()
    wood = make_material("M_CrateWood", (0.48, 0.31, 0.17), roughness=0.8)
    dark = make_material("M_CrateWoodDark", (0.28, 0.18, 0.10), roughness=0.85)
    metal = make_material("M_CrateMetal", (0.34, 0.36, 0.38), metallic=0.85, roughness=0.45)
    stencil = make_material("M_CrateStencil", (0.85, 0.82, 0.70), roughness=0.75)

    w, d, h = 0.80, 0.56, 0.50
    parts = []
    # Inner core body (gives solid volume between frame slats).
    parts.append(box(dark, (w - 0.06, d - 0.06, h - 0.05), (0, 0, h * 0.5), name="core"))
    # Horizontal slats on front/back/left/right (three rows each).
    for row in range(3):
        z = 0.095 + row * 0.155
        parts.append(box(wood, (w, 0.035, 0.130), (0, -d * 0.5 + 0.0175, z), name="slat_front"))
        parts.append(box(wood, (w, 0.035, 0.130), (0, d * 0.5 - 0.0175, z), name="slat_back"))
        parts.append(box(wood, (0.035, d, 0.130), (-w * 0.5 + 0.0175, 0, z), name="slat_left"))
        parts.append(box(wood, (0.035, d, 0.130), (w * 0.5 - 0.0175, 0, z), name="slat_right"))
    # Corner posts.
    for sx in (-1, 1):
        for sy in (-1, 1):
            parts.append(box(dark, (0.060, 0.060, h), (sx * (w * 0.5 - 0.030), sy * (d * 0.5 - 0.030), h * 0.5), name="post"))
    # Top lid planks + bottom rails.
    for i in range(4):
        y = -d * 0.5 + 0.08 + i * 0.14
        parts.append(box(wood, (w - 0.05, 0.125, 0.030), (0, y, h - 0.015), name="lid_plank"))
    parts.append(box(dark, (w, 0.050, 0.040), (0, -d * 0.5 + 0.025, 0.020), name="skid_front"))
    parts.append(box(dark, (w, 0.050, 0.040), (0, d * 0.5 - 0.025, 0.020), name="skid_back"))
    # Metal corner brackets (top and bottom).
    for sx in (-1, 1):
        for sy in (-1, 1):
            for z in (0.035, h - 0.035):
                parts.append(box(metal, (0.085, 0.085, 0.045), (sx * (w * 0.5 - 0.04), sy * (d * 0.5 - 0.04), z), name="bracket"))
    # Front latch plate + handle.
    parts.append(box(metal, (0.14, 0.020, 0.10), (0, -d * 0.5 - 0.006, h * 0.56), name="latch"))
    parts.append(box(metal, (0.09, 0.030, 0.020), (0, -d * 0.5 - 0.020, h * 0.56), name="latch_bar"))
    # Side carry handles.
    for sx in (-1, 1):
        parts.append(box(metal, (0.020, 0.16, 0.030), (sx * (w * 0.5 + 0.008), 0, h * 0.62), name="handle"))
    # Stencil label plate on front.
    parts.append(box(stencil, (0.26, 0.012, 0.12), (-0.15, -d * 0.5 - 0.004, h * 0.52), name="stencil_plate"))
    return join_and_recenter("MaintenanceCrate", parts), "MaintenanceCrate"


# --------------------------------------------------------------------------- #
# 5. RetroCRT — beige CRT monitor, front faces -Y, ~0.50 x 0.44 x 0.43 m
# --------------------------------------------------------------------------- #

def build_retro_crt():
    reset_scene()
    beige = make_material("M_CRTBeige", (0.72, 0.67, 0.56), roughness=0.6)
    beige_dark = make_material("M_CRTBeigeDark", (0.48, 0.45, 0.37), roughness=0.65)
    screen = make_material("M_CRTScreen", (0.05, 0.10, 0.10), roughness=0.15, emission=(0.08, 0.22, 0.20), emission_strength=0.6)
    metal = make_material("M_CRTMetal", (0.30, 0.31, 0.32), metallic=0.8, roughness=0.45)
    led = make_material("M_CRTLed", (0.20, 0.95, 0.35), roughness=0.3, emission=(0.20, 0.95, 0.35), emission_strength=2.0)

    parts = []
    # Pedestal base.
    parts.append(box(metal, (0.34, 0.30, 0.035), (0, 0.02, 0.0175), name="base"))
    parts.append(cyl(beige_dark, 0.10, 0.05, (0, 0.02, 0.060), vertices=14, name="neck"))
    # Main CRT housing (front slightly recessed/beveled by bezel boxes).
    parts.append(box(beige, (0.46, 0.38, 0.34), (0, 0.02, 0.25), name="housing"))
    parts.append(box(beige, (0.48, 0.05, 0.36), (0, -0.16, 0.255), name="front_bezel"))
    # Rear taper (classic CRT bulge).
    parts.append(box(beige_dark, (0.36, 0.12, 0.26), (0, 0.25, 0.25), name="rear_bulge"))
    parts.append(box(beige_dark, (0.26, 0.06, 0.18), (0, 0.33, 0.25), name="rear_vent"))
    # Screen glass inset.
    parts.append(box(screen, (0.34, 0.018, 0.25), (-0.02, -0.190, 0.27), name="screen"))
    # Screen inner bezel frame strips.
    parts.append(box(beige_dark, (0.37, 0.014, 0.02), (-0.02, -0.186, 0.405), name="bezel_top"))
    parts.append(box(beige_dark, (0.37, 0.014, 0.02), (-0.02, -0.186, 0.135), name="bezel_bottom"))
    parts.append(box(beige_dark, (0.02, 0.014, 0.28), (-0.205, -0.186, 0.27), name="bezel_left"))
    parts.append(box(beige_dark, (0.02, 0.014, 0.28), (0.165, -0.186, 0.27), name="bezel_right"))
    # Control panel: 3 knobs + power LED + brand strip.
    for i in range(3):
        parts.append(cyl(beige_dark, 0.014, 0.022, (0.10 + i * 0.04, -0.190, 0.085), rot=(1.5708, 0, 0), vertices=10, name=f"knob_{i}"))
    parts.append(box(led, (0.014, 0.012, 0.010), (0.185, -0.186, 0.085), name="led"))
    parts.append(box(metal, (0.12, 0.010, 0.012), (-0.13, -0.187, 0.085), name="brand_plate"))
    # Top vents.
    for i in range(5):
        parts.append(box(beige_dark, (0.26, 0.014, 0.006), (0, -0.05 + i * 0.045, 0.423), name="vent_slot"))
    # Front corner screws.
    for sx in (-0.205, 0.205):
        for z in (0.10, 0.42):
            parts.append(cyl(metal, 0.009, 0.010, (sx, -0.188, z), rot=(1.5708, 0, 0), vertices=8, name="screw"))
    return join_and_recenter("RetroCRT", parts), "RetroCRT"


# --------------------------------------------------------------------------- #
# Main
# --------------------------------------------------------------------------- #

BUILDERS = [
    build_baseball_bat,
    build_rubber_chicken,
    build_foam_hammer,
    build_maintenance_crate,
    build_retro_crt,
]


def main():
    for builder in BUILDERS:
        obj, name = builder()
        save_blend(name)
        print(f"[BuildProps] done {name}")


if __name__ == "__main__":
    main()
