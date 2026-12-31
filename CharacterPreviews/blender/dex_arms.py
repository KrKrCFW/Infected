"""DEX arms, big leather work gloves, and the homemade flashlight gadget."""
from math import radians
from mathutils import Vector, Matrix, Quaternion
from dex_common import sin, cos

# Rest-pose joint positions (character faces -Y; +X is the character's left / viewer's right)
SHOULDER_R = Vector((-0.238, 0.000, 1.005))
ELBOW_R = Vector((-0.328, -0.075, 0.868))
WRIST_R = Vector((-0.178, -0.250, 0.806))
SHOULDER_L = Vector((0.238, 0.000, 1.005))
ELBOW_L = Vector((0.328, -0.080, 0.882))
WRIST_L = Vector((0.230, -0.272, 0.858))
PALM_L = Vector((0.165, -0.335, 0.832))

GRIP = Vector((-0.085, -0.330, 0.800))
D_AXIS = Vector((0.93, -0.20, 0.30)).normalized()
_dz = Vector((0.0, -0.15, 0.99))
_dz = (_dz - D_AXIS * _dz.dot(D_AXIS)).normalized()
_dy = _dz.cross(D_AXIS).normalized()
D_ROT = Matrix((D_AXIS, _dy, _dz)).transposed().to_quaternion()
X_ROT = D_ROT @ Quaternion(Vector((0, 1, 0)), radians(90))


def wp(x, y, z):
    """Device-local point -> world."""
    return GRIP + D_ROT @ Vector((x, y, z))


def ring(B, name, mat, bone, center, axis, major, minor):
    q = Vector((0, 0, 1)).rotation_difference(Vector(axis).normalized())
    return B.torus(name, mat, bone, center, major, minor, rot=q, major_seg=40, minor_seg=14)


def build_arms(B):
    # ---------------- sleeves + bare forearms ----------------
    for side, s in (("R", -1), ("L", 1)):
        sh = SHOULDER_R if s < 0 else SHOULDER_L
        el = ELBOW_R if s < 0 else ELBOW_L
        wr = WRIST_R if s < 0 else WRIST_L
        B.sphere(f"shoulder_{side}", "Dex_Denim", f"upperarm.{side}", sh, (0.076, 0.074, 0.078), seg=28, rings=18)
        B.capsule(f"upper_sleeve_{side}", "Dex_Denim", f"upperarm.{side}", sh, el, 0.074, 0.067, seg=28)
        # rolled cuff at the elbow
        roll = el + (wr - el).normalized() * 0.008
        B.capsule(f"sleeve_roll_{side}", "Dex_DenimLight", f"upperarm.{side}",
                  el - (el - sh).normalized() * 0.022, roll + (wr - el).normalized() * 0.030, 0.074, 0.072, seg=28)
        ring(B, f"sleeve_roll_edge_{side}", "Dex_DenimDark", f"upperarm.{side}", roll, (wr - el), 0.070, 0.010)
        # bare forearm
        B.capsule(f"forearm_skin_{side}", "Dex_Skin", f"forearm.{side}", el, wr, 0.055, 0.049, seg=26)

    # tan patch on the right sleeve (viewer-left)
    B.cube("sleeve_patch", "Dex_PatchTan", "upperarm.R", (-0.286, -0.058, 0.945),
           (0.050, 0.045, 0.060), rot=(radians(-25), radians(-28), radians(18)), bevel=0.010, seg=2)

    # ---------------- right glove (grips the gadget body) ----------------
    arm_r = (WRIST_R - ELBOW_R).normalized()
    B.capsule("glove_cuff_R", "Dex_Leather", "hand.R", WRIST_R + arm_r * 0.075, WRIST_R - arm_r * 0.030, 0.064, 0.061, seg=28)
    ring(B, "glove_cuff_edge_R", "Dex_LeatherDark", "hand.R", WRIST_R - arm_r * 0.030, arm_r, 0.058, 0.013)
    ring(B, "glove_cuff_seam_R", "Dex_LeatherDark", "hand.R", WRIST_R + arm_r * 0.025, arm_r, 0.062, 0.008)
    B.sphere("glove_palm_R", "Dex_Leather", "hand.R", wp(-0.058, 0.038, -0.030), (0.072, 0.064, 0.068),
             rot=D_ROT, seg=30, rings=18)
    # four fingers wrapped over the top/front of the body
    for k in range(4):
        xf = -0.094 + k * 0.023
        pts = [wp(xf, 0.030, 0.045), wp(xf, -0.008, 0.062), wp(xf, -0.050, 0.040),
               wp(xf, -0.066, 0.000), wp(xf, -0.050, -0.036), wp(xf, -0.018, -0.052)]
        rad = [0.017, 0.018, 0.018, 0.017, 0.016, 0.013]
        B.tube(f"finger_R_{k}", "Dex_Leather", "hand.R", pts, rad, resolution=6, bevel_res=4, kind="NURBS")
    # thumb across the back of the body
    B.tube("thumb_R", "Dex_Leather", "hand.R",
           [wp(-0.088, 0.060, 0.004), wp(-0.060, 0.055, 0.046), wp(-0.026, 0.024, 0.060)],
           [0.022, 0.022, 0.016], resolution=6, bevel_res=4, kind="NURBS")
    # knuckle guard patch
    B.cube("glove_patch_R", "Dex_LeatherDark", "hand.R", wp(-0.070, 0.075, 0.020),
           (0.070, 0.020, 0.045), rot=D_ROT, bevel=0.010, seg=2)

    # ---------------- left glove (cradles the lamp head) ----------------
    arm_l = (WRIST_L - ELBOW_L).normalized()
    B.capsule("glove_cuff_L", "Dex_Leather", "hand.L", WRIST_L + arm_l * 0.080, WRIST_L - arm_l * 0.045, 0.066, 0.064, seg=28)
    ring(B, "glove_cuff_edge_L", "Dex_LeatherDark", "hand.L", WRIST_L - arm_l * 0.045, arm_l, 0.060, 0.014)
    ring(B, "glove_cuff_seam_L", "Dex_LeatherDark", "hand.L", WRIST_L + arm_l * 0.025, arm_l, 0.064, 0.009)
    B.sphere("glove_wrist_L", "Dex_Leather", "hand.L", WRIST_L - arm_l * 0.060, (0.062, 0.066, 0.060), seg=26, rings=16)
    B.sphere("glove_palm_L", "Dex_Leather", "hand.L", PALM_L, (0.078, 0.086, 0.066),
             rot=(0, radians(12), radians(-28)), seg=30, rings=18)
    # fingers curl around the side/bottom of the lamp head
    for k in range(4):
        xf = 0.178 + k * 0.024
        pts = [wp(xf, 0.084, -0.036), wp(xf, 0.060, -0.078), wp(xf, 0.018, -0.098),
               wp(xf, -0.030, -0.092), wp(xf, -0.064, -0.056)]
        rad = [0.017, 0.018, 0.018, 0.017, 0.013]
        B.tube(f"finger_L_{k}", "Dex_Leather", "hand.L", pts, rad, resolution=6, bevel_res=4, kind="NURBS")
    B.tube("thumb_L", "Dex_Leather", "hand.L",
           [wp(0.212, 0.058, -0.026), wp(0.188, 0.030, -0.068), wp(0.166, -0.014, -0.072)],
           [0.022, 0.021, 0.015], resolution=6, bevel_res=4, kind="NURBS")
    B.cube("glove_patch_L", "Dex_LeatherDark", "hand.L", (0.192, -0.366, 0.808),
           (0.070, 0.020, 0.045), rot=(radians(18), radians(12), radians(-28)), bevel=0.010, seg=2)


def build_device(B):
    bone = "device"
    # main body + rear cap
    B.cylinder("dev_body", "Dex_DeviceBody", bone, wp(0.0, 0.0, 0.0), 0.050, 0.215, rot=X_ROT, vertices=36, bevel=0.008)
    B.cylinder("dev_rear_cap", "Dex_MetalDark", bone, wp(-0.113, 0.0, 0.0), 0.054, 0.032, rot=X_ROT, vertices=36, bevel=0.010)
    ring(B, "dev_rear_ring", "Dex_DeviceRim", bone, wp(-0.094, 0.0, 0.0), D_AXIS, 0.052, 0.012)
    # tape wrap around the grip
    for i, tx in enumerate((-0.072, -0.040, -0.008, 0.024)):
        B.cylinder(f"dev_tape_{i}", "Dex_DeviceTape", bone, wp(tx, 0.0, 0.0), 0.0555, 0.030,
                   rot=X_ROT, vertices=36, bevel=0.006)
        ring(B, f"dev_tape_edge_{i}", "Dex_DeviceTape", bone, wp(tx + 0.015, 0.0, 0.0), D_AXIS, 0.054, 0.005)
    # neck + flared lamp head
    B.cylinder("dev_neck", "Dex_MetalDark", bone, wp(0.142, 0.0, 0.0), 0.040, 0.105, rot=X_ROT, vertices=32, bevel=0.006)
    ring(B, "dev_head_band", "Dex_MetalDark", bone, wp(0.140, 0.0, 0.0), D_AXIS, 0.048, 0.015)
    B.cone("dev_lamp_cone", "Dex_DeviceRim", bone, wp(0.195, 0.0, 0.0), 0.050, 0.090, 0.110, rot=X_ROT, vertices=40)
    ring(B, "dev_lamp_lip", "Dex_DeviceLensRim", bone, wp(0.250, 0.0, 0.0), D_AXIS, 0.087, 0.016)
    ring(B, "dev_reflector", "Dex_DeviceLensRim", bone, wp(0.238, 0.0, 0.0), D_AXIS, 0.070, 0.011)
    # glowing lens (domed disc)
    B.sphere("dev_lens", "Dex_DeviceLens", bone, wp(0.254, 0.0, 0.0), (0.076, 0.076, 0.020), rot=X_ROT, seg=36, rings=18)
    ring(B, "dev_lens_retainer", "Dex_MetalDark", bone, wp(0.246, 0.0, 0.0), D_AXIS, 0.080, 0.008)

    # exposed circuit board on top + copper coil + chips + LED
    B.cube("dev_pcb", "Dex_PCB", bone, wp(0.060, 0.0, 0.055), (0.108, 0.058, 0.012), rot=D_ROT, bevel=0.006, seg=2)
    B.cube("dev_chip_1", "Dex_Chip", bone, wp(0.035, -0.008, 0.065), (0.032, 0.026, 0.012), rot=D_ROT, bevel=0.004, seg=2)
    B.cube("dev_chip_2", "Dex_Chip", bone, wp(0.078, 0.012, 0.064), (0.020, 0.018, 0.010), rot=D_ROT, bevel=0.003, seg=2)
    B.torus("dev_coil", "Dex_Copper", bone, wp(0.102, -0.014, 0.068), 0.017, 0.006, rot=D_ROT, major_seg=26, minor_seg=10)
    B.sphere("dev_led", "Dex_Indicator", bone, wp(0.030, 0.018, 0.066), (0.009, 0.009, 0.009), seg=16, rings=10)
    B.sphere("dev_led2", "Dex_WireTeal", bone, wp(0.048, 0.020, 0.066), (0.007, 0.007, 0.007), seg=14, rings=8)

    # loose wires from the board to the lamp head
    B.tube("dev_wire_red", "Dex_WireRed", bone,
           [wp(0.105, -0.018, 0.064), wp(0.132, -0.040, 0.098), wp(0.158, -0.034, 0.105),
            wp(0.176, -0.018, 0.080), wp(0.198, -0.010, 0.060)],
           [0.0075] * 5, resolution=12, bevel_res=4, kind="NURBS")
    B.tube("dev_wire_teal", "Dex_WireTeal", bone,
           [wp(0.112, 0.014, 0.060), wp(0.142, 0.050, 0.090), wp(0.166, 0.040, 0.094),
            wp(0.182, 0.018, 0.070), wp(0.202, 0.010, 0.055)],
           [0.007] * 5, resolution=12, bevel_res=4, kind="NURBS")
    B.tube("dev_wire_black", "Dex_WireBlack", bone,
           [wp(0.012, 0.014, 0.060), wp(-0.030, 0.050, 0.050), wp(-0.074, 0.054, 0.026),
            wp(-0.088, 0.030, -0.012)],
           [0.0075] * 4, resolution=12, bevel_res=4, kind="NURBS")
    # side canister under the barrel
    B.cylinder("dev_canister", "Dex_BrassDark", bone, wp(0.015, 0.0, -0.064), 0.026, 0.105, rot=X_ROT, vertices=24, bevel=0.006)
    B.cylinder("dev_canister_cap", "Dex_Copper", bone, wp(0.074, 0.0, -0.064), 0.028, 0.022, rot=X_ROT, vertices=24, bevel=0.005)
    B.tube("dev_canister_strap", "Dex_DeviceTape", bone,
           [wp(-0.045, -0.035, -0.052), wp(-0.030, -0.030, -0.072), wp(0.000, -0.020, -0.084),
            wp(0.035, -0.010, -0.082)], [0.011, 0.011, 0.011, 0.011], resolution=10, bevel_res=4, kind="NURBS")
