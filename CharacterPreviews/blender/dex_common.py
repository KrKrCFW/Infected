"""Shared helpers for the DEX character build: materials, primitives, mesh tubes."""
import bpy
import math
from math import pi, sin, cos, radians
from mathutils import Vector, Matrix, Quaternion, Euler

MATS = {}


def srgb(c):
    c = c / 255.0
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def rgb(hexstr, mul=1.0):
    s = hexstr.lstrip("#")
    r, g, b = (int(s[i:i + 2], 16) for i in (0, 2, 4))
    return (srgb(r) * mul, srgb(g) * mul, srgb(b) * mul)


def make_mat(name, hexcolor, rough=0.6, metal=0.0, emit=None, emit_strength=0.0, mul=1.0):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    col = rgb(hexcolor, mul)
    bsdf.inputs["Base Color"].default_value = (*col, 1.0)
    bsdf.inputs["Roughness"].default_value = rough
    bsdf.inputs["Metallic"].default_value = metal
    if emit is not None:
        bsdf.inputs["Emission Color"].default_value = (*rgb(emit, 1.0), 1.0)
        bsdf.inputs["Emission Strength"].default_value = emit_strength
    m.diffuse_color = (*col, 1.0)
    MATS[name] = m
    return m


def sgnpow(x, e):
    return math.copysign(abs(x) ** e, x)


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


# --------------------------------------------------------------------------- geometry registry

class Builder:
    """Collects mesh parts, each rigidly weighted to one bone, then joins them."""

    def __init__(self):
        self.parts = []

    def _finish(self, obj, name, mat, bone, smooth=True):
        obj.name = name
        obj.data.name = name
        obj.data.materials.clear()
        obj.data.materials.append(MATS[mat])
        if smooth:
            for p in obj.data.polygons:
                p.use_smooth = True
        vg = obj.vertex_groups.new(name=bone)
        vg.add(list(range(len(obj.data.vertices))), 1.0, "REPLACE")
        self.parts.append((obj, bone))
        return obj

    @staticmethod
    def _bake(obj, loc=(0, 0, 0), rot=(0, 0, 0), scale=(1, 1, 1)):
        if isinstance(scale, (int, float)):
            scale = (scale, scale, scale)
        if isinstance(rot, Quaternion):
            R = rot.to_matrix().to_4x4()
        elif isinstance(rot, Matrix):
            R = rot.to_4x4()
        else:
            R = Euler(rot, "XYZ").to_matrix().to_4x4()
        S = Matrix.Diagonal((scale[0], scale[1], scale[2], 1.0))
        obj.data.transform(Matrix.Translation(Vector(loc)) @ R @ S)
        obj.data.update()

    def sphere(self, name, mat, bone, loc, scale, rot=(0, 0, 0), seg=32, rings=20):
        bpy.ops.mesh.primitive_uv_sphere_add(segments=seg, ring_count=rings, radius=1.0)
        obj = bpy.context.object
        self._bake(obj, loc, rot, scale)
        return self._finish(obj, name, mat, bone)

    def cube(self, name, mat, bone, loc, size, rot=(0, 0, 0), bevel=0.015, seg=3):
        bpy.ops.mesh.primitive_cube_add(size=1.0)
        obj = bpy.context.object
        obj.data.transform(Matrix.Diagonal((size[0], size[1], size[2], 1.0)))
        if bevel > 0:
            mod = obj.modifiers.new("bev", "BEVEL")
            mod.width = min(bevel, min(size) * 0.45)
            mod.segments = seg
            mod.limit_method = "ANGLE"
            mod.angle_limit = radians(40)
            mod.harden_normals = True
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier=mod.name)
        self._bake(obj, loc, rot)
        out = self._finish(obj, name, mat, bone, smooth=True)
        if bevel > 0:
            mod = out.modifiers.new("wn", "WEIGHTED_NORMAL")
            mod.keep_sharp = True
            mod.weight = 60
            bpy.context.view_layer.objects.active = out
            bpy.ops.object.modifier_apply(modifier=mod.name)
        return out

    def cylinder(self, name, mat, bone, loc, radius, depth, rot=(0, 0, 0), scale=(1, 1, 1),
                 vertices=32, bevel=0.0, smooth=True):
        bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth)
        obj = bpy.context.object
        if bevel > 0:
            mod = obj.modifiers.new("bev", "BEVEL")
            mod.width = bevel
            mod.segments = 2
            mod.limit_method = "ANGLE"
            mod.angle_limit = radians(40)
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier=mod.name)
        self._bake(obj, loc, rot, scale)
        return self._finish(obj, name, mat, bone, smooth)

    def cone(self, name, mat, bone, loc, r1, r2, depth, rot=(0, 0, 0), scale=(1, 1, 1), vertices=32):
        bpy.ops.mesh.primitive_cone_add(vertices=vertices, radius1=r1, radius2=r2, depth=depth)
        obj = bpy.context.object
        self._bake(obj, loc, rot, scale)
        return self._finish(obj, name, mat, bone)

    def torus(self, name, mat, bone, loc, major, minor, rot=(0, 0, 0), scale=(1, 1, 1),
              major_seg=48, minor_seg=16):
        bpy.ops.mesh.primitive_torus_add(major_radius=major, minor_radius=minor,
                                         major_segments=major_seg, minor_segments=minor_seg)
        obj = bpy.context.object
        self._bake(obj, loc, rot, scale)
        return self._finish(obj, name, mat, bone)

    def capsule(self, name, mat, bone, p1, p2, r1, r2=None, seg=24):
        """Rounded limb segment between two points; radii at each end."""
        p1, p2 = Vector(p1), Vector(p2)
        r2 = r1 if r2 is None else r2
        axis = p2 - p1
        length = axis.length
        mid = (p1 + p2) * 0.5
        q = Vector((0, 0, 1)).rotation_difference(axis.normalized())
        self.cylinder(name + "_shaft", mat, bone, mid, (r1 + r2) * 0.5, length, q, vertices=seg, smooth=True)
        self.sphere(name + "_a", mat, bone, p1, (r1, r1, r1), seg=seg, rings=16)
        self.sphere(name + "_b", mat, bone, p2, (r2, r2, r2), seg=seg, rings=16)

    def tube(self, name, mat, bone, pts, radii, resolution=8, bevel_res=4, cyclic=False, kind="NURBS"):
        curve = bpy.data.curves.new(name, "CURVE")
        curve.dimensions = "3D"
        curve.resolution_u = resolution
        curve.bevel_depth = 1.0
        curve.bevel_resolution = bevel_res
        curve.use_fill_caps = not cyclic
        sp = curve.splines.new(kind)
        n = len(pts)
        if isinstance(radii, (int, float)):
            radii = [radii] * n
        if kind == "NURBS":
            sp.points.add(n - 1)
            for p, co, r in zip(sp.points, pts, radii):
                p.co = (co[0], co[1], co[2], 1.0)
                p.radius = r
            sp.order_u = min(4, n)
            sp.use_endpoint_u = True
            sp.use_cyclic_u = cyclic
        else:
            sp.points.add(n - 1)
            for p, co, r in zip(sp.points, pts, radii):
                p.co = (co[0], co[1], co[2], 1.0)
                p.radius = r
            sp.use_cyclic_u = cyclic
        obj = bpy.data.objects.new(name, curve)
        bpy.context.collection.objects.link(obj)
        bpy.context.view_layer.objects.active = obj
        for o in bpy.context.selected_objects:
            o.select_set(False)
        obj.select_set(True)
        bpy.ops.object.convert(target="MESH")
        obj = bpy.context.object
        return self._finish(obj, name, mat, bone)

    def superellipsoid(self, name, mat, bone, loc, radii, e1=0.85, e2=0.9, profile=None,
                       rot=(0, 0, 0), segU=48, segV=32):
        rx, ry, rz = radii
        verts, faces = [], []
        cols = segU + 1
        for iv in range(segV + 1):
            v = -pi / 2 + pi * iv / segV
            cv = sgnpow(cos(v), e1)
            sv = sgnpow(sin(v), e1)
            kx = kz = 1.0
            if profile is not None:
                k = profile(sv)
                if isinstance(k, (tuple, list)):
                    kx, kz = k
                else:
                    kx = kz = k
            for iu in range(segU + 1):
                u = -pi + 2 * pi * iu / segU
                verts.append((rx * cv * sgnpow(cos(u), e2) * kx,
                              ry * cv * sgnpow(sin(u), e2) * kz,
                              rz * sv))
        for iv in range(segV):
            for iu in range(segU):
                a = iv * cols + iu
                b, c, d = a + 1, a + cols, a + cols + 1
                faces.append((a, c, b, b, c, d))
        mesh = bpy.data.meshes.new(name)
        mesh.from_pydata(verts, [], faces)
        mesh.validate()
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        bpy.context.collection.objects.link(obj)
        self._bake(obj, loc, rot)
        return self._finish(obj, name, mat, bone)

    def join_all(self, name):
        for o in bpy.context.selected_objects:
            o.select_set(False)
        objs = [p[0] for p in self.parts]
        for o in objs:
            o.select_set(True)
        active = objs[0]
        bpy.context.view_layer.objects.active = active
        bpy.ops.object.join()
        joined = bpy.context.object
        joined.name = name
        joined.data.name = name
        # keep vertex groups, drop unused ones later
        return joined


# --------------------------------------------------------------------------- materials

def setup_materials():
    """Few named materials, shared across parts. Aliases keep draw-call count sane."""
    make_mat("Dex_Skin", "#dfa07a", 0.56)
    make_mat("Dex_SkinMark", "#8b5a42", 0.74)          # freckles + grease smears
    make_mat("Dex_MouthLip", "#92564a", 0.52)          # lips, inner ears, nostrils, tongue
    make_mat("Dex_MouthInner", "#2b100e", 0.72)
    make_mat("Dex_Teeth", "#f3ecda", 0.25)
    # hair
    make_mat("Dex_Hair", "#603218", 0.50)
    make_mat("Dex_HairLight", "#81451f", 0.46)
    make_mat("Dex_HairDark", "#40200e", 0.56)
    # eyes
    make_mat("Dex_EyeWhite", "#f4efe2", 0.16)
    make_mat("Dex_IrisDark", "#33200f", 0.30)          # iris rim + eye outline
    make_mat("Dex_Iris", "#6b441f", 0.18)
    make_mat("Dex_Pupil", "#090807", 0.12)
    make_mat("Dex_Glint", "#ffffff", 0.1, emit="#ffffff", emit_strength=0.5)
    # clothing
    make_mat("Dex_Denim", "#2c4366", 0.78)
    make_mat("Dex_DenimLight", "#3a5780", 0.76)
    make_mat("Dex_DenimDark", "#20324e", 0.82)
    make_mat("Dex_DenimDirt", "#2f3b4a", 0.92)
    make_mat("Dex_ShirtRed", "#a52e29", 0.8)           # tee + red wires
    make_mat("Dex_PatchTan", "#9f7a4c", 0.85)
    # leather + metal
    make_mat("Dex_Leather", "#5b3925", 0.72)
    make_mat("Dex_LeatherDark", "#3b2416", 0.76)
    make_mat("Dex_LeatherScuff", "#94795c", 0.82)      # scuffs, laces, boot tongue
    make_mat("Dex_MetalDark", "#3a3c3f", 0.44, 0.72)   # frames, chip, device body
    make_mat("Dex_Metal", "#8a8d90", 0.32, 0.9)        # wrenches, steel toes, antenna
    make_mat("Dex_Brass", "#96733e", 0.38, 0.85)
    make_mat("Dex_DeviceRim", "#9a4c29", 0.58, 0.35)
    make_mat("Dex_GoggleGlass", "#142127", 0.08, 0.55)
    make_mat("Dex_GoggleGlint", "#bfd8e2", 0.06, 0.1, emit="#8fb7c7", emit_strength=0.3)
    make_mat("Dex_TapeYellow", "#cf9d28", 0.62)
    make_mat("Dex_BootSole", "#2c2c2b", 0.84)
    make_mat("Dex_DeviceTape", "#b29b77", 0.86)
    make_mat("Dex_DeviceLens", "#ffe3a4", 0.18, 0.0, emit="#ffdf9a", emit_strength=6.0)
    make_mat("Dex_PCB", "#397247", 0.62)
    make_mat("Dex_WireTeal", "#35a59b", 0.55)
    for alias, target in {
        "Dex_SkinWarm": "Dex_Skin", "Dex_SkinInner": "Dex_MouthLip",
        "Dex_Freckle": "Dex_SkinMark", "Dex_Smudge": "Dex_SkinMark", "Dex_SmudgeLight": "Dex_SkinMark",
        "Dex_Brow": "Dex_HairDark", "Dex_EyeRim": "Dex_IrisDark", "Dex_Tongue": "Dex_MouthLip",
        "Dex_LeatherLight": "Dex_LeatherScuff", "Dex_Lace": "Dex_LeatherScuff",
        "Dex_BootUpper": "Dex_Leather", "Dex_BootSteel": "Dex_Metal",
        "Dex_Chip": "Dex_MetalDark", "Dex_DeviceBody": "Dex_MetalDark",
        "Dex_BrassDark": "Dex_DeviceRim", "Dex_Copper": "Dex_Brass",
        "Dex_DeviceLensRim": "Dex_Brass", "Dex_Indicator": "Dex_DeviceLens",
        "Dex_TapeCore": "Dex_Metal", "Dex_WireBlack": "Dex_MetalDark", "Dex_WireRed": "Dex_ShirtRed",
    }.items():
        MATS[alias] = MATS[target]
