"""DEX torso: denim coveralls, red tee, belt, tool pouch, wrenches, tape roll."""
from math import radians
from mathutils import Vector
from dex_common import Quaternion


def torso_profile(t):
    return 1.0 + 0.065 * max(0.0, t) - 0.055 * (max(0.0, -t) ** 1.5)


def build_torso(B):
    # pelvis + lower abdomen (hips/spine)
    B.superellipsoid("pelvis", "Dex_Denim", "hips", (0.0, 0.0, 0.642), (0.186, 0.138, 0.108),
                     0.70, 0.74, segU=40, segV=26)
    B.superellipsoid("abdomen", "Dex_Denim", "spine", (0.0, 0.0, 0.745), (0.198, 0.144, 0.095),
                     0.72, 0.76, segU=40, segV=26)

    # main jacket body
    B.superellipsoid("torso", "Dex_Denim", "chest", (0.0, 0.0, 0.862), (0.228, 0.160, 0.206),
                     0.64, 0.74, profile=torso_profile, segU=48, segV=32)

    # red tee showing in the open collar (V shape: wide at the neck, narrow down the placket)
    B.sphere("shirt_red_top", "Dex_ShirtRed", "chest", (0.0, -0.133, 1.010), (0.072, 0.022, 0.050), seg=28, rings=18)
    B.sphere("shirt_red_low", "Dex_ShirtRed", "chest", (0.0, -0.140, 0.968), (0.030, 0.022, 0.046), seg=24, rings=16)
    B.cylinder("shirt_neck", "Dex_ShirtRed", "chest", (0.0, 0.0, 1.042), 0.064, 0.040, vertices=28)

    # collar: neck band + two folded lapels making a V
    B.torus("collar_band", "Dex_Denim", "chest", (0.0, 0.0, 1.040), 0.080, 0.023,
            rot=(0, 0, 0), scale=(1.0, 0.86, 0.80), major_seg=40, minor_seg=14)
    for s in (-1, 1):
        B.cube(f"lapel_{s}", "Dex_DenimLight", "chest", (s * 0.078, -0.149, 1.002),
               (0.086, 0.034, 0.168), rot=(radians(8), radians(-s * 21), radians(s * -14)),
               bevel=0.016, seg=3)
        B.cube(f"lapel_fold_{s}", "Dex_DenimDark", "chest", (s * 0.116, -0.132, 0.990),
               (0.034, 0.024, 0.146), rot=(radians(8), radians(-s * 25), radians(s * -16)),
               bevel=0.010, seg=2)

    # front placket + brass buttons
    B.cube("placket", "Dex_DenimLight", "chest", (0.0, -0.155, 0.835), (0.042, 0.024, 0.315),
           rot=(radians(-2), 0, 0), bevel=0.008, seg=2)
    for i, bz in enumerate((0.952, 0.872, 0.792, 0.716)):
        B.sphere(f"placket_button_{i}", "Dex_Brass", "chest", (0.0, -0.175, bz), (0.014, 0.010, 0.014), seg=18, rings=10)

    # chest pockets with flaps + buttons
    for s in (-1, 1):
        B.cube(f"pocket_{s}", "Dex_DenimLight", "chest", (s * 0.123, -0.151, 0.892),
               (0.086, 0.024, 0.082), rot=(radians(4), radians(s * 5), radians(s * -13)), bevel=0.014, seg=3)
        B.cube(f"pocket_flap_{s}", "Dex_DenimDark", "chest", (s * 0.123, -0.166, 0.928),
               (0.092, 0.020, 0.032), rot=(radians(8), radians(s * 5), radians(s * -13)), bevel=0.010, seg=2)
        B.sphere(f"pocket_button_{s}", "Dex_Brass", "chest", (s * 0.123, -0.180, 0.926), (0.012, 0.009, 0.012), seg=16, rings=10)

    # shoulder seams + small tan patch on the right sleeve
    for s in (-1, 1):
        B.cube(f"shoulder_seam_{s}", "Dex_DenimDark", "chest", (s * 0.185, -0.02, 1.025),
               (0.075, 0.13, 0.020), rot=(0, radians(s * 12), 0), bevel=0.008, seg=2)

    # dirt smears (flattened, low-contrast, hugging the cloth)
    for name, loc, scale in [
        ("torso_dirt_1", (0.105, -0.143, 0.742), (0.050, 0.005, 0.028)),
        ("torso_dirt_2", (-0.150, -0.110, 0.800), (0.030, 0.006, 0.042)),
        ("torso_dirt_3", (0.158, -0.088, 0.955), (0.032, 0.006, 0.022)),
    ]:
        B.sphere(name, "Dex_DenimDirt", "chest", loc, scale, seg=20, rings=12)

    # ---------------- heavy leather tool belt ----------------
    B.superellipsoid("belt", "Dex_Leather", "hips", (0.0, 0.0, 0.686), (0.203, 0.147, 0.036),
                     0.42, 0.68, segU=44, segV=18)
    B.cube("belt_buckle", "Dex_Brass", "hips", (0.0, -0.144, 0.686), (0.078, 0.034, 0.065), bevel=0.014, seg=3)
    B.cube("belt_buckle_in", "Dex_LeatherDark", "hips", (0.0, -0.158, 0.686), (0.046, 0.016, 0.036), bevel=0.008, seg=2)
    B.cube("belt_tongue", "Dex_Metal", "hips", (0.0, -0.168, 0.686), (0.050, 0.010, 0.010), bevel=0.004, seg=2)

    # viewer-left / character-right hip: leather tool pouch with wrenches
    B.cube("pouch", "Dex_Leather", "hips", (-0.194, -0.055, 0.596), (0.086, 0.105, 0.142),
           rot=(radians(4), radians(-7), radians(-8)), bevel=0.022, seg=3)
    B.cube("pouch_flap", "Dex_LeatherDark", "hips", (-0.201, -0.064, 0.652), (0.094, 0.112, 0.040),
           rot=(radians(4), radians(-7), radians(-8)), bevel=0.015, seg=3)
    B.sphere("pouch_stud", "Dex_Brass", "hips", (-0.218, -0.122, 0.648), (0.015, 0.010, 0.015), seg=16, rings=10)
    B.cube("pouch_strap", "Dex_LeatherDark", "hips", (-0.170, -0.045, 0.690), (0.040, 0.070, 0.080), bevel=0.012, seg=2)

    # big wrench (top head + shaft + bottom head) sticking out both ends of the pouch
    wx, wy = -0.232, -0.085
    B.cube("wrench_handle", "Dex_Metal", "hips", (wx, wy, 0.628), (0.024, 0.020, 0.225),
           rot=(0, radians(-4), 0), bevel=0.007, seg=2)
    for zc, flip in ((0.742, 1), (0.512, -1)):
        B.cube(f"wrench_head_{flip}", "Dex_Metal", "hips", (wx, wy, zc), (0.070, 0.024, 0.032), bevel=0.008, seg=2)
        for s in (-1, 1):
            B.cube(f"wrench_jaw_{flip}_{s}", "Dex_Metal", "hips", (wx + s * 0.026, wy, zc + flip * 0.024),
                   (0.020, 0.024, 0.052), rot=(0, radians(s * -10), 0), bevel=0.006, seg=2)
    # smaller second wrench
    wx2, wy2 = -0.176, -0.118
    B.cube("wrench2_handle", "Dex_MetalDark", "hips", (wx2, wy2, 0.642), (0.018, 0.016, 0.175),
           rot=(0, radians(7), 0), bevel=0.006, seg=2)
    B.cube("wrench2_head", "Dex_MetalDark", "hips", (wx2 + 0.006, wy2, 0.733), (0.050, 0.020, 0.028),
           rot=(0, radians(7), 0), bevel=0.007, seg=2)
    for s in (-1, 1):
        B.cube(f"wrench2_jaw_{s}", "Dex_MetalDark", "hips", (wx2 + 0.006 + s * 0.018, wy2, 0.756),
               (0.015, 0.020, 0.036), rot=(0, radians(7 + s * -10), 0), bevel=0.005, seg=2)
    # screwdriver handle poking out of the pouch
    B.cylinder("screwdriver_handle", "Dex_DeviceRim", "hips", (-0.165, -0.09, 0.700), 0.017, 0.070,
               rot=(radians(6), radians(-12), 0), vertices=20, bevel=0.006)
    B.cylinder("screwdriver_shaft", "Dex_Metal", "hips", (-0.160, -0.088, 0.660), 0.007, 0.075,
               rot=(radians(6), radians(-12), 0), vertices=12)

    # red wire loop hanging from belt front-left
    B.tube("wire_loop", "Dex_WireRed", "hips",
           [(-0.020, -0.158, 0.670), (-0.040, -0.170, 0.615), (-0.075, -0.165, 0.590),
            (-0.105, -0.150, 0.612), (-0.108, -0.150, 0.665)],
           [0.010, 0.010, 0.010, 0.010, 0.010], resolution=12, bevel_res=4, kind="NURBS")
    B.tube("wire_loop_b", "Dex_WireBlack", "hips",
           [(-0.035, -0.160, 0.668), (-0.060, -0.174, 0.628), (-0.092, -0.162, 0.605),
            (-0.118, -0.146, 0.628)],
           [0.008, 0.008, 0.008, 0.008], resolution=12, bevel_res=4, kind="NURBS")

    # viewer-right / character-left hip: yellow tape roll + small leather pouch
    tape_q = Quaternion(Vector((1, 0, 0)), radians(74)) @ Quaternion(Vector((0, 0, 1)), radians(18))
    B.torus("tape_roll", "Dex_TapeYellow", "hips", (0.212, -0.080, 0.575), 0.054, 0.024,
            rot=tape_q, scale=(1.0, 1.0, 1.0), major_seg=36, minor_seg=14)
    B.torus("tape_core", "Dex_TapeCore", "hips", (0.212, -0.080, 0.575), 0.031, 0.018,
            rot=tape_q, major_seg=32, minor_seg=12)
    B.cube("tape_hanger", "Dex_LeatherDark", "hips", (0.196, -0.036, 0.655), (0.030, 0.034, 0.080),
           rot=(0, radians(-12), radians(8)), bevel=0.010, seg=2)
    B.cube("hip_pouch", "Dex_Leather", "hips", (0.205, 0.030, 0.612), (0.070, 0.090, 0.115),
           rot=(radians(-4), radians(7), radians(8)), bevel=0.020, seg=3)
    B.cube("hip_pouch_flap", "Dex_LeatherDark", "hips", (0.208, 0.028, 0.657), (0.078, 0.096, 0.032),
           rot=(radians(-4), radians(7), radians(8)), bevel=0.012, seg=2)
    B.sphere("hip_pouch_stud", "Dex_Brass", "hips", (0.236, -0.010, 0.654), (0.013, 0.013, 0.013), seg=16, rings=10)
