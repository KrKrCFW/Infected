"""Builds DEX (The Mechanic) as a rigged, animated, Unity-ready character.

Run:  blender.exe -b -P CharacterPreviews/blender/build_dex.py -- [--no-render]
Outputs: Dex.fbx, dex.blend, renders/*.png
Blender 4.3, Z-up, character faces -Y (becomes +Z forward after FBX import in Unity).
"""
import bpy
import os
import sys
import time
from math import pi, sin, cos, radians
from mathutils import Vector, Matrix, Quaternion

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import dex_common as C
from dex_common import Builder, setup_materials, MATS
import dex_head
import dex_torso
import dex_arms
import dex_legs

OUT_FBX = os.path.join(HERE, "Dex.fbx")
OUT_BLEND = os.path.join(HERE, "dex.blend")
RENDER_DIR = os.path.join(HERE, "renders")
os.makedirs(RENDER_DIR, exist_ok=True)

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
DO_RENDER = "--no-render" not in ARGS


def log(msg):
    print(f"[DEX] {msg}", flush=True)


# --------------------------------------------------------------------------- bones

def bone_specs():
    S = dex_arms.SHOULDER_L
    E = dex_arms.ELBOW_L
    W = dex_arms.WRIST_L
    SR = dex_arms.SHOULDER_R
    ER = dex_arms.ELBOW_R
    WR = dex_arms.WRIST_R
    return [
        ("root", (0, 0, 0), (0, 0, 0.12), None),
        ("hips", (0, 0, 0.615), (0, 0, 0.755), "root"),
        ("spine", (0, 0, 0.755), (0, 0, 0.885), "hips"),
        ("chest", (0, 0, 0.885), (0, 0, 1.045), "spine"),
        ("neck", (0, 0, 1.045), (0, 0, 1.125), "chest"),
        ("head", (0, 0, 1.125), (0, 0, 1.58), "neck"),
        ("jaw", (0, -0.11, 1.215), (0, -0.215, 1.155), "head"),
        ("antenna", (0.125, 0.035, 1.67), (0.225, -0.012, 1.99), "head"),
        ("shoulder.L", (0.06, 0, 1.01), tuple(S), "chest"),
        ("upperarm.L", tuple(S), tuple(E), "shoulder.L"),
        ("forearm.L", tuple(E), tuple(W), "upperarm.L"),
        ("hand.L", tuple(W), tuple(dex_arms.PALM_L), "forearm.L"),
        ("shoulder.R", (-0.06, 0, 1.01), tuple(SR), "chest"),
        ("upperarm.R", tuple(SR), tuple(ER), "shoulder.R"),
        ("forearm.R", tuple(ER), tuple(WR), "upperarm.R"),
        ("hand.R", tuple(WR), (-0.090, -0.322, 0.800), "forearm.R"),
        ("device", tuple(dex_arms.GRIP), tuple(dex_arms.GRIP + dex_arms.D_AXIS * 0.25), "hand.R"),
        ("thigh.L", (0.106, 0, 0.625), (0.106, 0, 0.405), "hips"),
        ("shin.L", (0.106, 0, 0.405), (0.106, 0, 0.145), "thigh.L"),
        ("foot.L", (0.106, 0, 0.145), (0.106, -0.18, 0.060), "shin.L"),
        ("thigh.R", (-0.106, 0, 0.625), (-0.106, 0, 0.405), "hips"),
        ("shin.R", (-0.106, 0, 0.405), (-0.106, 0, 0.145), "thigh.R"),
        ("foot.R", (-0.106, 0, 0.145), (-0.106, -0.18, 0.060), "shin.R"),
    ]


def build_armature():
    arm_data = bpy.data.armatures.new("DexRig")
    arm_obj = bpy.data.objects.new("DexRig", arm_data)
    bpy.context.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    for o in bpy.context.selected_objects:
        o.select_set(False)
    arm_obj.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    for name, head, tail, parent in bone_specs():
        eb = arm_data.edit_bones.new(name)
        eb.head = Vector(head)
        eb.tail = Vector(tail)
        eb.roll = 0.0
        if parent:
            eb.parent = arm_data.edit_bones[parent]
            eb.use_connect = False
    bpy.ops.object.mode_set(mode="OBJECT")
    arm_obj.show_in_front = True
    arm_obj.data.display_type = "OCTAHEDRAL"
    return arm_obj


# --------------------------------------------------------------------------- animation helpers

def reset_pose(arm):
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.location = (0, 0, 0)
        pb.rotation_quaternion = (1, 0, 0, 0)
        pb.scale = (1, 1, 1)


def set_rot(arm, bone, pitch=0.0, roll=0.0, yaw=0.0):
    """Degrees about armature-space X (pitch), Y (roll), Z (yaw), converted into bone-local basis."""
    pb = arm.pose.bones[bone]
    b = pb.bone.matrix_local.to_quaternion()
    qw = (Quaternion(Vector((0, 0, 1)), radians(yaw)) @
          Quaternion(Vector((0, 1, 0)), radians(roll)) @
          Quaternion(Vector((1, 0, 0)), radians(pitch)))
    pb.rotation_quaternion = b.inverted() @ qw @ b


def set_loc(arm, bone, delta):
    pb = arm.pose.bones[bone]
    b = pb.bone.matrix_local.to_quaternion()
    pb.location = b.inverted() @ Vector(delta)


def bake_action(arm, name, frames, sampler):
    reset_pose(arm)
    if arm.animation_data is None:
        arm.animation_data_create()
    act = bpy.data.actions.new(name)
    arm.animation_data.action = act
    for f in frames:
        bpy.context.scene.frame_set(f)
        reset_pose(arm)
        sampler(f)
        for pb in arm.pose.bones:
            pb.keyframe_insert("rotation_quaternion", frame=f)
            if pb.name in ("hips", "root"):
                pb.keyframe_insert("location", frame=f)
    act.use_fake_user = True
    # linear interpolation keeps loop rhythm even and exports predictably
    for fc in act.fcurves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"
    log(f"action {name}: frames {frames[0]}..{frames[-1]}, fcurves {len(act.fcurves)}")
    return act


def build_actions(arm):
    # ---------------- Idle: 2 s loop, breathing, worried glances, antenna wobble ----------------
    IDLE_N = 60

    def idle(f):
        t = 2 * pi * (f - 1) / IDLE_N
        s, s2 = sin(t), sin(2 * t)
        set_loc(arm, "hips", (0, 0, 0.005 * s2 + 0.002 * s))
        set_rot(arm, "hips", pitch=0.6 * s, roll=1.3 * s, yaw=1.0 * sin(t + 0.4))
        set_rot(arm, "spine", pitch=1.2 * sin(t + 0.3), roll=0.8 * s)
        set_rot(arm, "chest", pitch=1.8 * sin(t + 0.5), yaw=-1.8 * sin(t + 0.2), roll=-0.6 * s)
        set_rot(arm, "neck", yaw=1.4 * sin(t * 0.5 + 0.2), pitch=-0.8 * sin(t + 0.5))
        set_rot(arm, "head", pitch=-1.4 * sin(t + 0.5) + 0.7 * s2, roll=1.6 * sin(t + 0.9),
                yaw=3.8 * sin(t * 0.5 + 0.2))
        set_rot(arm, "jaw", pitch=2.4 + 1.7 * sin(t + 0.2))
        set_rot(arm, "antenna", pitch=5.5 * sin(t + 0.9), roll=4.5 * sin(2 * t + 0.4))
        set_rot(arm, "upperarm.L", pitch=1.4 * sin(t + 0.5), roll=0.8 * s2)
        set_rot(arm, "upperarm.R", pitch=1.2 * sin(t + 0.9), roll=-0.8 * s2)
        set_rot(arm, "forearm.L", pitch=0.8 * sin(t + 0.8))
        set_rot(arm, "forearm.R", pitch=0.7 * sin(t + 1.1))
        set_rot(arm, "hand.L", roll=1.2 * sin(t + 0.3))
        set_rot(arm, "hand.R", roll=-1.0 * sin(t + 0.7))
        set_rot(arm, "device", roll=1.2 * sin(t + 0.6), yaw=0.8 * s2)
        set_rot(arm, "thigh.L", pitch=0.5 * s, roll=-0.6 * s)
        set_rot(arm, "thigh.R", pitch=-0.5 * s, roll=-0.6 * s)
        set_rot(arm, "shin.L", pitch=0.6 * s)
        set_rot(arm, "shin.R", pitch=-0.4 * s)
        set_rot(arm, "foot.L", pitch=-0.8 * s)
        set_rot(arm, "foot.R", pitch=0.6 * s)

    bake_action(arm, "Idle", list(range(1, IDLE_N + 2, 2)), idle)

    # ---------------- Walk: 1 s loop, careful two-handed carry, bouncy kid stride ----------------
    WALK_N = 30

    def gait(f, n, A, B, lean, bob, arm_amp, antenna_amp, jaw_amp):
        t = 2 * pi * (f - 1) / n
        s, c = sin(t), cos(t)
        s2 = sin(2 * t)
        set_loc(arm, "hips", (0, 0, -0.011 + bob * abs(c) + 0.004 * abs(s)))
        set_rot(arm, "hips", pitch=lean * 0.25, roll=3.0 * s, yaw=-5.0 * s)
        set_rot(arm, "spine", pitch=lean * 0.45, roll=-1.6 * s, yaw=2.0 * s)
        set_rot(arm, "chest", pitch=lean * 0.55, roll=-1.2 * s, yaw=5.0 * s)
        set_rot(arm, "neck", pitch=-lean * 0.35, yaw=-1.5 * s)
        set_rot(arm, "head", pitch=-lean * 0.55 + 1.2 * sin(2 * t + 0.5), roll=2.2 * s, yaw=-2.0 * s)
        set_rot(arm, "jaw", pitch=2.2 + jaw_amp * (0.6 + 0.5 * s2))
        set_rot(arm, "antenna", pitch=antenna_amp * sin(2 * t + 0.7), roll=antenna_amp * 0.8 * sin(2 * t + 0.1))
        # legs
        thL, thR = -A * s, A * s
        shL = B * (0.30 + 0.70 * max(0.0, c))
        shR = B * (0.30 + 0.70 * max(0.0, -c))
        set_rot(arm, "thigh.L", pitch=thL, roll=-1.5 * s)
        set_rot(arm, "thigh.R", pitch=thR, roll=-1.5 * s)
        set_rot(arm, "shin.L", pitch=shL)
        set_rot(arm, "shin.R", pitch=shR)
        set_rot(arm, "foot.L", pitch=-(thL + shL) * 0.72 - 6.0 * max(0.0, s))
        set_rot(arm, "foot.R", pitch=-(thR + shR) * 0.72 + 6.0 * max(0.0, -s))
        # arms keep cradling the gadget, with a small carry bounce
        set_rot(arm, "upperarm.L", pitch=-arm_amp * 0.5 * s2, roll=arm_amp * 0.35 * s)
        set_rot(arm, "upperarm.R", pitch=arm_amp * 0.5 * s2, roll=arm_amp * 0.35 * s)
        set_rot(arm, "forearm.L", pitch=arm_amp * 0.35 * sin(2 * t + 0.4))
        set_rot(arm, "forearm.R", pitch=-arm_amp * 0.35 * sin(2 * t + 0.4))
        set_rot(arm, "hand.L", roll=arm_amp * 0.30 * s2)
        set_rot(arm, "hand.R", roll=-arm_amp * 0.30 * s2)
        set_rot(arm, "device", roll=arm_amp * 0.4 * sin(2 * t + 0.2), yaw=arm_amp * 0.3 * s)
        # shoulders follow chest
        set_rot(arm, "shoulder.L", yaw=1.5 * s)
        set_rot(arm, "shoulder.R", yaw=1.5 * s)

    bake_action(arm, "Walk", list(range(1, WALK_N + 2)), lambda f: gait(f, WALK_N, 26.0, 34.0, 5.0, 0.020, 2.6, 8.0, 1.4))

    # ---------------- Run: faster, bigger stride, more lean ----------------
    RUN_N = 20
    bake_action(arm, "Run", list(range(1, RUN_N + 2)), lambda f: gait(f, RUN_N, 40.0, 58.0, 12.0, 0.034, 5.0, 15.0, 2.6))

    # ---------------- Work: 1.5 s loop, leaning in and fiddling with the gadget ----------------
    WORK_N = 45

    def work(f):
        t = 2 * pi * (f - 1) / WORK_N
        s, s2 = sin(t), sin(2 * t)
        set_loc(arm, "hips", (0, 0.006, -0.010 + 0.004 * s2))
        set_rot(arm, "hips", pitch=2.0 + 0.8 * s2, roll=1.2 * s)
        set_rot(arm, "spine", pitch=5.0 + 1.2 * s2, roll=-0.8 * s)
        set_rot(arm, "chest", pitch=8.0 + 1.8 * s2, yaw=2.2 * s, roll=-0.8 * s)
        set_rot(arm, "neck", pitch=-3.0, yaw=1.5 * s)
        set_rot(arm, "head", pitch=4.0 + 2.0 * sin(2 * t + 0.5), roll=2.5 * s, yaw=3.0 * sin(t + 0.3))
        set_rot(arm, "jaw", pitch=3.0 + 2.0 * s2)
        set_rot(arm, "antenna", pitch=7.5 * sin(2 * t + 0.8), roll=6.0 * sin(2 * t + 0.2))
        set_rot(arm, "upperarm.R", pitch=-9.0 + 4.5 * s2, roll=2.0 * s)
        set_rot(arm, "forearm.R", pitch=7.0 * sin(2 * t + 0.3), roll=-2.0 * s)
        set_rot(arm, "hand.R", pitch=3.0 * s2, roll=5.0 * s2)
        set_rot(arm, "upperarm.L", pitch=-6.0 + 3.0 * sin(2 * t + 0.9), roll=-1.8 * s)
        set_rot(arm, "forearm.L", pitch=5.0 * sin(2 * t + 0.9), roll=2.0 * s)
        set_rot(arm, "hand.L", pitch=-2.5 * s2, roll=-4.0 * s2)
        set_rot(arm, "device", pitch=4.0 + 4.0 * sin(2 * t + 0.4), roll=6.0 * s2, yaw=5.0 * sin(2 * t + 0.2))
        set_rot(arm, "thigh.L", pitch=-4.0, roll=-2.0)
        set_rot(arm, "thigh.R", pitch=-4.0, roll=2.0)
        set_rot(arm, "shin.L", pitch=6.0)
        set_rot(arm, "shin.R", pitch=6.0)
        set_rot(arm, "foot.L", pitch=-2.0)
        set_rot(arm, "foot.R", pitch=-2.0)

    bake_action(arm, "Work", list(range(1, WORK_N + 2)), work)
    arm.animation_data.action = None
    reset_pose(arm)
    bpy.context.scene.frame_set(1)


# --------------------------------------------------------------------------- assemble + export

def main():
    t0 = time.time()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    C.MATS.clear()
    setup_materials()
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0
    scene.render.fps = 30
    scene.frame_start = 1
    scene.frame_end = 61

    B = Builder()
    dex_head.build_head(B)
    dex_torso.build_torso(B)
    dex_arms.build_arms(B)
    dex_arms.build_device(B)
    dex_legs.build_legs(B)
    log(f"parts built: {len(B.parts)} ({time.time() - t0:.1f}s)")

    mesh_obj = B.join_all("Dex_Mesh")
    log(f"mesh joined: {len(mesh_obj.data.vertices)} verts, {len(mesh_obj.data.polygons)} polys, {len(mesh_obj.data.materials)} mats")

    arm_obj = build_armature()
    # keep only vertex groups that exist as bones
    bone_names = {b.name for b in arm_obj.data.bones}
    for vg in list(mesh_obj.vertex_groups):
        if vg.name not in bone_names:
            log(f"WARNING vertex group without bone: {vg.name}")
    # verify every vertex has a weight
    unw = sum(1 for v in mesh_obj.data.vertices if len(v.groups) == 0)
    if unw:
        log(f"WARNING {unw} unweighted vertices")

    mesh_obj.parent = arm_obj
    mesh_obj.matrix_parent_inverse = Matrix.Identity(4)
    mod = mesh_obj.modifiers.new("Armature", "ARMATURE")
    mod.object = arm_obj
    mod.use_vertex_groups = True

    # remove unused material slots to keep the FBX clean
    bpy.context.view_layer.objects.active = mesh_obj
    for o in bpy.context.selected_objects:
        o.select_set(False)
    mesh_obj.select_set(True)
    bpy.ops.object.material_slot_remove_unused()

    build_actions(arm_obj)

    # select mesh + armature and export FBX (animations as separate takes)
    for o in bpy.context.selected_objects:
        o.select_set(False)
    arm_obj.select_set(True)
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = arm_obj

    bpy.ops.export_scene.fbx(
        filepath=OUT_FBX,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        bake_space_transform=False,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        primary_bone_axis="Y",
        secondary_bone_axis="X",
        armature_nodetype="NULL",
        path_mode="AUTO",
        embed_textures=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=True,
        bake_anim_force_startend_keying=True,
        bake_anim_step=1.0,
        bake_anim_simplify_factor=0.0,
    )
    log(f"FBX exported: {OUT_FBX} ({os.path.getsize(OUT_FBX) / 1024:.0f} KB)")

    if DO_RENDER:
        render_previews(arm_obj)
    else:
        bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    log(f"done in {time.time() - t0:.1f}s")


# --------------------------------------------------------------------------- studio previews

def make_camera(name, loc, target, lens=62.0):
    cam_data = bpy.data.cameras.new(name)
    cam_data.lens = lens
    cam = bpy.data.objects.new(name, cam_data)
    bpy.context.collection.objects.link(cam)
    cam.location = Vector(loc)
    cam.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return cam


def area_light(name, loc, target, energy, size, color=(1, 1, 1)):
    data = bpy.data.lights.new(name, "AREA")
    data.energy = energy
    data.size = size
    data.color = color
    obj = bpy.data.objects.new(name, data)
    bpy.context.collection.objects.link(obj)
    obj.location = Vector(loc)
    obj.rotation_euler = (Vector(target) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
    return obj


def render_previews(arm):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = True
    scene.cycles.max_bounces = 6
    scene.render.resolution_x = 760
    scene.render.resolution_y = 950
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.view_settings.view_transform = "AgX"
    scene.view_settings.exposure = -0.55
    try:
        scene.view_settings.look = "AgX - Punchy"
    except Exception:
        pass

    world = bpy.data.worlds.new("DexStudioWorld")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.42, 0.52, 0.64, 1.0)
    bg.inputs["Strength"].default_value = 0.35
    scene.world = world

    # floor
    bpy.ops.mesh.primitive_plane_add(size=16, location=(0, 0, 0))
    floor = bpy.context.object
    floor.name = "PreviewFloor"
    fm = bpy.data.materials.new("PreviewFloorMat")
    fm.use_nodes = True
    bsdf = fm.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (0.16, 0.21, 0.27, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.88
    floor.data.materials.append(fm)

    # studio lights
    area_light("Key", (2.6, -3.4, 3.4), (0, 0, 1.05), 540, 3.0, (1.0, 0.93, 0.84))
    area_light("Fill", (-3.2, -2.4, 2.2), (0, 0, 1.05), 150, 4.0, (0.78, 0.88, 1.0))
    area_light("Rim", (-1.6, 3.2, 3.4), (0, 0, 1.25), 460, 2.6, (0.64, 0.78, 1.0))
    # little warm glow at the gadget lens
    lens_world = dex_arms.wp(0.30, 0.0, 0.0)
    glow_data = bpy.data.lights.new("LensGlow", "POINT")
    glow_data.energy = 8.0
    glow_data.color = (1.0, 0.78, 0.45)
    glow_data.shadow_soft_size = 0.06
    glow = bpy.data.objects.new("LensGlow", glow_data)
    bpy.context.collection.objects.link(glow)
    glow.location = lens_world

    cams = {
        "dex_front": ((0.35, -4.5, 1.12), (0.02, 0, 0.99), 62),
        "dex_threequarter": ((-2.15, -3.95, 1.22), (0.0, 0, 0.99), 62),
        "dex_side": ((4.2, -0.6, 1.10), (0.0, 0, 0.99), 62),
        "dex_back": ((0.3, 4.4, 1.16), (0.0, 0, 0.99), 62),
    }
    scene.render.film_transparent = False
    for name, (loc, target, lens) in cams.items():
        cam = make_camera("Cam_" + name, loc, target, lens)
        scene.camera = cam
        scene.render.filepath = os.path.join(RENDER_DIR, name + ".png")
        t0 = time.time()
        bpy.ops.render.render(write_still=True)
        log(f"rendered {name}.png ({time.time() - t0:.1f}s)")
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)


if __name__ == "__main__":
    main()
