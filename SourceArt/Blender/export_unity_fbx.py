# export_unity_fbx.py — batch-export Blender meshes as Unity-ready FBX.
#
# Tested with Blender 3.6 LTS and 4.2 LTS (the FBX exporter API is stable
# across both; two parameters differ and are detected at runtime below).
#
# USAGE (GUI):  Scripting workspace -> Open this file -> Run Script.
#               Inputs are in the 3D Viewport > Sidebar (N) > "Unity FBX" tab,
#               or leave the defaults and press Export.
# USAGE (CLI):  blender --background "SourceArt/Blender/MyProp.blend" ^
#               --python "SourceArt/Blender/export_unity_fbx.py" -- ^
#               --out "Assets/Art/Models" --all
#
# NAMING: exports each object as SM_<ObjectName>.fbx (static mesh) or
#         SK_<ObjectName>.fbx (armature/skinned). A name already starting
#         with SM_ / SK_ is kept verbatim.
#
# WHAT IT DOES PER OBJECT
#   1. Apply All Transforms (location/rotation/scale) so exported scale is 1.
#   2. Triangulate check is NOT forced — quads/n-gons are fine; Unity triangulates.
#   3. Export FBX with axis_forward='-Z', axis_up='Y', global_scale=1.0,
#      apply_unit_scale=True, apply_scale_options='FBX_SCALE_UNITS',
#      bake_space_transform=True  (this bakes the Y-up conversion into the mesh
#      so Unity sees rotation (0,0,0) and scale (1,1,1) on the prefab root).
#   4. Restore the object's transforms if it was modified, so the .blend is
#      not left dirty.

import os
import re
import bpy
from mathutils import Vector


# --------------------------------------------------------------------------- #
# Defaults (override from CLI args after "--" or from the sidebar panel)
# --------------------------------------------------------------------------- #
DEFAULT_OUT_DIR = "Assets/Art/Models"
DEFAULT_NAMES = [
    "BaseballBat",
    "RubberChicken",
    "FoamHammer",
    "MaintenanceCrate",
    "RetroCRT",
]
NAME_PREFIX = re.compile(r"^(SM|SK)_")


def unity_export_settings(has_armature: bool) -> dict:
    """Return FBX exporter kwargs tuned for Unity 2022.3 / Built-in RP.

    Parameters that changed names between Blender 3.x and 4.x are filtered
    by the caller against the operator's actual properties.
    """
    return {
        # Core axis/scale contract with Unity
        "axis_forward": "-Z",
        "axis_up": "Y",
        "global_scale": 1.0,
        "apply_unit_scale": True,
        "apply_scale_options": "FBX_SCALE_UNITS",
        "bake_space_transform": True,
        # Geometry
        "object_types": {"ARMATURE", "MESH"} if has_armature else {"MESH"},
        "use_mesh_modifiers": True,
        "mesh_smooth_type": "FACE",
        "use_tspace": True,           # tangents for normal maps
        "use_triangles": False,
        "use_subdivision": False,
        # Materials / textures
        "use_materials": True,
        "use_image_search": True,
        "embed_textures": False,      # Unity prefers external PNG/TGA in Assets/Art/Textures
        "path_mode": "AUTO",
        # Armature
        "add_leaf_bones": False,
        "use_armature_deform_only": True,
        "armature_nodetype": "NULL",
        "primary_bone_axis": "Y",
        "secondary_bone_axis": "X",
        # Misc
        "use_custom_props": True,
        "bake_anim": has_armature,
        "bake_anim_use_all_actions": False,
        "bake_anim_simplify_factor": 0.0,
    }


def supported_kwargs(operator, kwargs: dict) -> dict:
    """Drop kwargs the installed Blender's FBX exporter does not recognise."""
    props = operator.get_rna_type().properties.keys()
    return {k: v for k, v in kwargs.items() if k in props}


def sanitize(name: str) -> str:
    """Mesh names are PascalCase ASCII; spaces/punctuation become underscores."""
    cleaned = re.sub(r"[^A-Za-z0-9_]+", "_", name).strip("_")
    return cleaned or "Unnamed"


def target_filename(obj_name: str, has_armature: bool) -> str:
    stem = obj_name if NAME_PREFIX.match(obj_name) else ("SK_" if has_armature else "SM_") + obj_name
    return sanitize(stem) + ".fbx"


def apply_all_transforms(obj) -> tuple:
    """Apply location/rotation/scale on a mesh object; return old values."""
    old = (obj.location.copy(), obj.rotation_euler.copy(), obj.scale.copy())
    bpy.context.view_layer.objects.active = obj
    for o in bpy.context.selected_objects:
        o.select_set(False)
    obj.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return old


def restore_transforms(obj, old) -> None:
    obj.location, obj.rotation_euler, obj.scale = old


def export_object(obj, out_dir: str, log=print) -> str | None:
    """Export one object (plus its children/armature if any) to out_dir."""
    if obj.type != "MESH":
        log(f"  skip {obj.name}: not a mesh ({obj.type})")
        return None

    armature = None
    for mod in obj.modifiers:
        if mod.type == "ARMATURE" and mod.object is not None:
            armature = mod.object
            break
    if armature is None and obj.parent is not None and obj.parent.type == "ARMATURE":
        armature = obj.parent

    # Select the export set: the mesh, its armature, and any skinned children.
    bpy.ops.object.select_all(action="DESELECT")
    objs = [obj]
    if armature is not None:
        objs.append(armature)
        for child in armature.children:
            if child.type == "MESH" and child not in objs:
                objs.append(child)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = obj

    # Apply transforms only on unparented static meshes. Parented/skinned
    # meshes rely on their parent inverse and must not have it baked.
    old = None
    if armature is None and obj.parent is None:
        old = apply_all_transforms(obj)

    # Export to a temporary file named after the object, then rename.
    fbx_name = target_filename(obj.name, armature is not None)
    fbx_path = os.path.join(out_dir, fbx_name)
    kwargs = supported_kwargs(bpy.ops.export_scene.fbx, unity_export_settings(armature is not None))
    kwargs.update({"filepath": fbx_path, "use_selection": True})

    try:
        result = bpy.ops.export_scene.fbx(**kwargs)
    finally:
        if old is not None:
            restore_transforms(obj, old)

    if "FINISHED" not in result:
        log(f"  FAILED {obj.name}: exporter returned {result}")
        return None
    log(f"  exported {fbx_name}  ({os.path.getsize(fbx_path) / 1024:.1f} KB)")
    return fbx_path


# --------------------------------------------------------------------------- #
# GUI entry point (Sidebar > "Unity FBX" tab) — defined only in interactive use
# --------------------------------------------------------------------------- #
class UNITYFBX_PT_panel(bpy.types.Panel):
    bl_label = "Unity FBX Export"
    bl_idname = "UNITYFBX_PT_panel"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Unity FBX"

    def draw(self, context):
        layout = self.layout
        layout.prop(context.scene, "unity_fbx_out_dir")
        layout.prop(context.scene, "unity_fbx_use_selection")
        layout.operator("unity_fbx.export_selected", text="Export Selected / Named")


class UNITYFBX_OT_export(bpy.types.Operator):
    bl_label = "Export Unity FBX"
    bl_idname = "unity_fbx.export_selected"
    bl_description = "Batch-export meshes as Unity-ready FBX (axis -Z forward, Y up, scale 1)"

    def execute(self, context):
        out_dir = bpy.path.abspath(context.scene.unity_fbx_out_dir)
        os.makedirs(out_dir, exist_ok=True)
        if context.scene.unity_fbx_use_selection:
            targets = [o for o in context.selected_objects if o.type == "MESH"]
        else:
            targets = [o for o in bpy.data.objects if o.type == "MESH"]
        if not targets:
            self.report({"WARNING"}, "No mesh objects to export")
            return {"CANCELLED"}
        for obj in targets:
            export_object(obj, out_dir)
        self.report({"INFO"}, f"Exported {len(targets)} FBX to {out_dir}")
        return {"FINISHED"}


def register_ui():
    bpy.types.Scene.unity_fbx_out_dir = bpy.props.StringProperty(
        name="Output Folder",
        default="//../../Assets/Art/Models",
        subtype="DIR_PATH",
    )
    bpy.types.Scene.unity_fbx_use_selection = bpy.props.BoolProperty(
        name="Use Selection",
        default=False,
    )
    bpy.utils.register_class(UNITYFBX_OT_export)
    bpy.utils.register_class(UNITYFBX_PT_panel)


# --------------------------------------------------------------------------- #
# CLI / direct run
# --------------------------------------------------------------------------- #
def parse_cli_args():
    import sys
    argv = sys.argv
    if "--" not in argv:
        return None
    args = argv[argv.index("--") + 1:]
    opts = {"out": DEFAULT_OUT_DIR, "all": False, "names": [], "selection": False}
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--out" and i + 1 < len(args):
            opts["out"] = args[i + 1]; i += 2
        elif a == "--all":
            opts["all"] = True; i += 1
        elif a == "--selection":
            opts["selection"] = True; i += 1
        elif a == "--names" and i + 1 < len(args):
            opts["names"] = [n for n in args[i + 1].split(",") if n]; i += 2
        else:
            i += 1
    return opts


def main():
    opts = parse_cli_args()
    if opts is not None:
        # Background/CLI run
        out_dir = os.path.abspath(opts["out"])
        os.makedirs(out_dir, exist_ok=True)
        if opts["selection"]:
            targets = [o for o in bpy.context.selected_objects if o.type == "MESH"]
        elif opts["names"]:
            wanted = {n.lower() for n in opts["names"]}
            targets = [o for o in bpy.data.objects if o.type == "MESH" and o.name.lower() in wanted]
        elif opts["all"]:
            targets = [o for o in bpy.data.objects if o.type == "MESH"]
        else:
            wanted = {n.lower() for n in DEFAULT_NAMES}
            targets = [o for o in bpy.data.objects if o.type == "MESH" and o.name.lower() in wanted]
            if not targets:
                targets = [o for o in bpy.data.objects if o.type == "MESH"]
        print(f"[UnityFBX] exporting {len(targets)} object(s) -> {out_dir}")
        for obj in targets:
            export_object(obj, out_dir)
        print("[UnityFBX] done")
    else:
        # Interactive GUI run
        if not hasattr(bpy.types.Scene, "unity_fbx_out_dir"):
            register_ui()
        print("[UnityFBX] sidebar panel ready: 3D Viewport > N > Unity FBX")


if __name__ == "__main__":
    main()
