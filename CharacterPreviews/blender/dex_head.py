"""DEX head: skull, face, worried expression, swept quiff, brass goggles, antenna."""
import math
from math import pi, sin, cos, radians
from mathutils import Vector
from dex_common import sgnpow, clamp

HEAD_C = Vector((0.0, 0.0, 1.33))
HEAD_R = (0.275, 0.255, 0.278)
HEAD_E1 = 0.86
HEAD_E2 = 0.92


def head_profile(t):
    return 1.0 + 0.022 * t - 0.062 * (max(0.0, -t) ** 1.8)


def head_surf_y(x, z):
    """Front (-Y) surface of the skull at (x, z)."""
    sv = clamp((z - HEAD_C.z) / HEAD_R[2], -0.999, 0.999)
    cv = sgnpow(cos(math.asin(sv)), HEAD_E1)
    prof = head_profile(sv)
    denom = HEAD_R[0] * cv * prof
    nx = clamp(x / denom, -0.999, 0.999) if denom > 1e-5 else 0.0
    yy = -HEAD_R[1] * prof * cv * sgnpow(math.sqrt(max(0.0, 1.0 - abs(nx) ** (2.0 / HEAD_E2))), HEAD_E2 * 0.5)
    return HEAD_C.y + yy


# cheeks sit proud of the skull; used to glue freckles/smudges onto their surface
CHEEKS = [(s * 0.118, 1.228, 0.070, 0.088, 0.071) for s in (-1, 1)]


def cheek_surf_y(x, z):
    best = None
    for cx, cz, ry, rx, rz in CHEEKS:
        u = (x - cx) / rx
        w = (z - cz) / rz
        q = 1.0 - u * u - w * w
        if q > 0:
            y = (head_surf_y(cx, cz) + 0.024) - ry * math.sqrt(q)
            best = y if best is None else min(best, y)
    return best if best is not None else head_surf_y(x, z)


def build_head(B):
    skin = "Dex_Skin"
    # neck (parented to neck bone)
    B.capsule("neck", skin, "neck", (0, 0.01, 1.02), (0, 0.005, 1.13), 0.066, 0.064, seg=28)

    # skull, cheeks, chin
    B.superellipsoid("head_skull", skin, "head", HEAD_C, HEAD_R, HEAD_E1, HEAD_E2,
                     profile=head_profile, segU=56, segV=40)
    B.sphere("cheek_L", skin, "head", (0.118, head_surf_y(0.118, 1.228) + 0.024, 1.228), (0.088, 0.070, 0.071), seg=32, rings=20)
    B.sphere("cheek_R", skin, "head", (-0.118, head_surf_y(-0.118, 1.228) + 0.024, 1.228), (0.088, 0.070, 0.071), seg=32, rings=20)

    # ears
    for s in (-1, 1):
        B.sphere(f"ear_{s}", skin, "head", (s * 0.279, -0.022, 1.300), (0.062, 0.050, 0.088),
                 rot=(0, radians(s * -8), 0), seg=28, rings=18)
        B.sphere(f"ear_inner_{s}", "Dex_SkinInner", "head", (s * 0.300, -0.054, 1.300), (0.030, 0.030, 0.052),
                 rot=(0, radians(s * -8), 0), seg=24, rings=14)

    # ---------------- eyes: huge, wide, worried ----------------
    ex, ez = 0.104, 1.362
    for s in (-1, 1):
        x = s * ex
        ys = head_surf_y(x, ez)
        ey = ys - 0.024
        B.sphere(f"eye_rim_{s}", "Dex_EyeRim", "head", (x, ey + 0.014, ez + 0.004), (0.083, 0.030, 0.100), seg=32, rings=20)
        B.sphere(f"eye_white_{s}", "Dex_EyeWhite", "head", (x, ey, ez), (0.078, 0.052, 0.095), seg=40, rings=24)
        ix = x * 0.93
        B.sphere(f"iris_rim_{s}", "Dex_IrisDark", "head", (ix, ey - 0.047, ez - 0.004), (0.050, 0.020, 0.056), seg=32, rings=18)
        B.sphere(f"iris_{s}", "Dex_Iris", "head", (ix, ey - 0.053, ez - 0.004), (0.044, 0.016, 0.050), seg=32, rings=18)
        B.sphere(f"pupil_{s}", "Dex_Pupil", "head", (ix, ey - 0.062, ez - 0.002), (0.025, 0.012, 0.029), seg=28, rings=16)
        B.sphere(f"glint_a_{s}", "Dex_Glint", "head", (ix - 0.015, ey - 0.074, ez + 0.025), (0.013, 0.006, 0.014), seg=20, rings=12)
        B.sphere(f"glint_b_{s}", "Dex_Glint", "head", (ix + 0.013, ey - 0.072, ez - 0.021), (0.007, 0.004, 0.007), seg=16, rings=10)

    # ---------------- worried eyebrows ----------------
    for s in (-1, 1):
        pts, rad = [], []
        for bx, bz, br in [(0.038, 1.505, 0.016), (0.070, 1.515, 0.024), (0.112, 1.505, 0.026),
                           (0.150, 1.482, 0.021), (0.180, 1.460, 0.011)]:
            x = s * bx
            pts.append((x, head_surf_y(x, bz) - 0.008, bz))
            rad.append(br)
        B.tube(f"brow_{s}", "Dex_Brow", "head", pts, rad, resolution=12, bevel_res=5, kind="NURBS")

    # ---------------- nose ----------------
    ny = head_surf_y(0.0, 1.282)
    B.sphere("nose", "Dex_SkinWarm", "head", (0.0, ny - 0.024, 1.282), (0.062, 0.062, 0.050), seg=32, rings=20)
    for s in (-1, 1):
        B.sphere(f"nostril_{s}", "Dex_SkinInner", "head", (s * 0.024, ny - 0.070, 1.268), (0.011, 0.010, 0.008), seg=16, rings=10)

    # ---------------- freckles + grease smudges ----------------
    freckles = [(0.112, 1.256), (0.138, 1.270), (0.165, 1.248), (0.126, 1.232), (0.155, 1.228), (0.180, 1.266)]
    for s in (-1, 1):
        for fx, fz in freckles:
            x = s * fx
            y = cheek_surf_y(x, fz) - 0.002
            B.sphere(f"freckle_{s}_{fx:.3f}", "Dex_Freckle", "head", (x, y, fz), (0.0095, 0.0045, 0.0085), seg=14, rings=8)
    # smudges: viewer-right cheek / brow and a grease streak on the left temple
    for (sx, sz, rx, rz, mat) in [(0.188, 1.318, 0.030, 0.050, "Dex_Smudge"),
                                  (0.200, 1.292, 0.022, 0.036, "Dex_Smudge"),
                                  (-0.150, 1.478, 0.040, 0.025, "Dex_SmudgeLight")]:
        y = cheek_surf_y(sx, sz) if sz < 1.42 else head_surf_y(sx, sz)
        B.sphere(f"smudge_{sx:.3f}", mat, "head", (sx, y - 0.001, sz), (rx, 0.004, rz), seg=20, rings=12)

    # ---------------- mouth: wide open, grimacing, teeth showing ----------------
    my = head_surf_y(0.0, 1.168)
    B.sphere("mouth_inner", "Dex_MouthInner", "jaw", (0.0, my + 0.012, 1.164), (0.095, 0.040, 0.066), seg=32, rings=18)
    B.sphere("mouth_tongue", "Dex_Tongue", "jaw", (0.0, my - 0.022, 1.130), (0.050, 0.018, 0.019), seg=24, rings=12)
    B.cube("teeth", "Dex_Teeth", "head", (0.0, my - 0.026, 1.197), (0.104, 0.020, 0.036), bevel=0.014, seg=3)
    # upper/lower lips as thick worried curves
    for s in (-1, 1):
        B.sphere(f"mouth_corner_{s}", "Dex_MouthLip", "jaw", (s * 0.099, my - 0.004, 1.170), (0.018, 0.015, 0.024), seg=16, rings=10)
    upper = [(-0.101, head_surf_y(-0.101, 1.190) - 0.004, 1.190), (-0.050, head_surf_y(-0.050, 1.214) - 0.006, 1.214),
             (0.0, head_surf_y(0.0, 1.219) - 0.007, 1.219), (0.050, head_surf_y(0.050, 1.214) - 0.006, 1.214),
             (0.101, head_surf_y(0.101, 1.190) - 0.004, 1.190)]
    lower = [(-0.101, head_surf_y(-0.101, 1.176) - 0.004, 1.176), (-0.068, head_surf_y(-0.068, 1.132) - 0.010, 1.132),
             (0.0, head_surf_y(0.0, 1.110) - 0.012, 1.110), (0.068, head_surf_y(0.068, 1.132) - 0.010, 1.132),
             (0.101, head_surf_y(0.101, 1.176) - 0.004, 1.176)]
    B.tube("lip_upper", "Dex_MouthLip", "head", upper, [0.009, 0.012, 0.013, 0.012, 0.009], resolution=10, bevel_res=4)
    B.tube("lip_lower", "Dex_MouthLip", "jaw", lower, [0.009, 0.013, 0.015, 0.013, 0.009], resolution=10, bevel_res=4)

    build_hair(B)
    build_goggles(B)
    build_antenna(B)


def build_hair(B):
    # close-cropped sides + back cap
    B.sphere("hair_cap", "Dex_Hair", "head", (0.0, 0.045, 1.500), (0.283, 0.266, 0.190), seg=40, rings=24)
    B.sphere("hair_back", "Dex_HairDark", "head", (0.0, 0.105, 1.378), (0.256, 0.190, 0.225), seg=36, rings=22)
    for s in (-1, 1):
        B.sphere(f"hair_temple_{s}", "Dex_HairDark", "head", (s * 0.252, 0.006, 1.405), (0.038, 0.072, 0.102), seg=24, rings=16)
        B.sphere(f"hair_sideburn_{s}", "Dex_Hair", "head", (s * 0.254, -0.072, 1.336), (0.019, 0.032, 0.056), seg=20, rings=12)

    # big sculpted quiff: swept toward viewer-left (-X), up and back
    locks = [
        ("quiff_main", "Dex_Hair", [(-0.015, -0.155, 1.53), (-0.045, -0.175, 1.67), (-0.115, -0.16, 1.81),
                                    (-0.215, -0.08, 1.895), (-0.30, 0.03, 1.875)],
         [0.085, 0.105, 0.098, 0.066, 0.010]),
        ("quiff_left", "Dex_Hair", [(-0.10, -0.14, 1.54), (-0.165, -0.155, 1.65), (-0.255, -0.115, 1.755),
                                    (-0.34, -0.03, 1.79), (-0.375, 0.06, 1.75)],
         [0.072, 0.088, 0.078, 0.046, 0.009]),
        ("quiff_left_low", "Dex_HairLight", [(-0.145, -0.13, 1.535), (-0.215, -0.14, 1.62), (-0.295, -0.085, 1.69),
                                             (-0.355, -0.005, 1.70)],
         [0.055, 0.066, 0.052, 0.008]),
        ("quiff_center", "Dex_Hair", [(0.025, -0.115, 1.56), (0.032, -0.085, 1.725), (0.005, -0.015, 1.87),
                                      (-0.045, 0.07, 1.94), (-0.03, 0.15, 1.90)],
         [0.088, 0.096, 0.08, 0.048, 0.009]),
        ("quiff_right", "Dex_Hair", [(0.085, -0.13, 1.55), (0.145, -0.145, 1.67), (0.205, -0.10, 1.77),
                                     (0.265, -0.02, 1.82), (0.30, 0.075, 1.79)],
         [0.072, 0.088, 0.072, 0.042, 0.009]),
        ("quiff_right_hi", "Dex_HairLight", [(0.06, -0.10, 1.57), (0.10, -0.07, 1.71), (0.125, 0.005, 1.82),
                                             (0.10, 0.105, 1.875), (0.06, 0.17, 1.86)],
         [0.066, 0.072, 0.060, 0.038, 0.008]),
        ("quiff_back", "Dex_Hair", [(0.0, -0.01, 1.58), (0.02, 0.06, 1.725), (0.0, 0.14, 1.84),
                                    (-0.05, 0.215, 1.86), (-0.085, 0.265, 1.815)],
         [0.095, 0.095, 0.072, 0.040, 0.008]),
        ("quiff_back_r", "Dex_HairDark", [(0.15, -0.005, 1.535), (0.195, 0.055, 1.655), (0.185, 0.145, 1.76),
                                          (0.14, 0.235, 1.80)],
         [0.062, 0.072, 0.055, 0.009]),
        ("quiff_back_l", "Dex_HairDark", [(-0.17, 0.0, 1.535), (-0.215, 0.06, 1.645), (-0.22, 0.15, 1.735),
                                          (-0.175, 0.24, 1.77)],
         [0.062, 0.072, 0.055, 0.009]),
        # front forelock swoop across the brow, under the goggles
        ("forelock", "Dex_HairLight", [(0.145, -0.185, 1.535), (0.075, -0.235, 1.545), (-0.015, -0.255, 1.542),
                                       (-0.105, -0.235, 1.53), (-0.185, -0.175, 1.50)],
         [0.050, 0.062, 0.068, 0.055, 0.016]),
        ("forelock_b", "Dex_Hair", [(0.19, -0.145, 1.50), (0.205, -0.17, 1.45), (0.20, -0.15, 1.39)],
         [0.035, 0.03, 0.008]),
        # back-of-head locks breaking up the cap
        ("back_lock_c", "Dex_Hair", [(0.02, 0.155, 1.545), (0.01, 0.225, 1.46), (-0.02, 0.255, 1.36),
                                     (-0.05, 0.238, 1.265)],
         [0.062, 0.074, 0.060, 0.012]),
        ("back_lock_l", "Dex_Hair", [(-0.10, 0.14, 1.535), (-0.17, 0.19, 1.45), (-0.185, 0.22, 1.35),
                                     (-0.15, 0.222, 1.265)],
         [0.058, 0.070, 0.055, 0.012]),
        ("back_lock_r", "Dex_Hair", [(0.13, 0.13, 1.525), (0.19, 0.18, 1.44), (0.20, 0.215, 1.34),
                                     (0.165, 0.222, 1.265)],
         [0.058, 0.070, 0.055, 0.012]),
        ("back_lock_l2", "Dex_HairDark", [(-0.02, 0.195, 1.465), (-0.07, 0.245, 1.385), (-0.06, 0.248, 1.285)],
         [0.046, 0.052, 0.012]),
        ("back_lock_r2", "Dex_HairDark", [(0.07, 0.19, 1.465), (0.12, 0.24, 1.385), (0.11, 0.244, 1.285)],
         [0.046, 0.052, 0.012]),
        ("side_lock_l", "Dex_Hair", [(-0.20, 0.02, 1.55), (-0.265, 0.07, 1.48), (-0.27, 0.13, 1.36),
                                     (-0.235, 0.16, 1.27)],
         [0.050, 0.062, 0.050, 0.012]),
        ("side_lock_r", "Dex_Hair", [(0.21, 0.02, 1.55), (0.27, 0.07, 1.48), (0.272, 0.13, 1.36),
                                     (0.238, 0.16, 1.27)],
         [0.050, 0.062, 0.050, 0.012]),
    ]
    for name, mat, pts, rad in locks:
        B.tube(name, mat, "head", pts, rad, resolution=8, bevel_res=4, kind="NURBS")
    # curl tips: small tapered tufts at the quiff peaks
    B.tube("tuft_top", "Dex_HairLight", "head", [(-0.02, 0.02, 1.86), (0.02, 0.01, 1.925), (0.05, -0.02, 1.955)],
           [0.045, 0.030, 0.005], resolution=8, bevel_res=4)
    B.tube("tuft_left", "Dex_HairLight", "head", [(-0.23, -0.09, 1.80), (-0.31, -0.07, 1.865), (-0.37, -0.02, 1.85)],
           [0.040, 0.028, 0.005], resolution=8, bevel_res=4)


def build_goggles(B):
    # leather strap around the head
    B.torus("goggle_strap", "Dex_LeatherDark", "head", (0.0, 0.012, 1.535), 1.0, 0.050,
            rot=(0, 0, 0), scale=(0.284, 0.264, 0.46), major_seg=56, minor_seg=12)
    # side buckles
    for s in (-1, 1):
        B.cube(f"goggle_buckle_{s}", "Dex_Brass", "head", (s * 0.262, -0.115, 1.54), (0.030, 0.042, 0.050),
               rot=(0, 0, radians(s * -24)), bevel=0.008, seg=2)
    # two big round brass/gunmetal frames pushed up onto the forehead
    for s in (-1, 1):
        cx = s * 0.112
        cy, cz = -0.268, 1.592
        tilt = (radians(78), 0, radians(s * -4))
        B.torus(f"goggle_frame_{s}", "Dex_MetalDark", "head", (cx, cy, cz), 0.082, 0.022,
                rot=tilt, major_seg=44, minor_seg=16)
        B.torus(f"goggle_frame_brass_{s}", "Dex_Brass", "head", (cx, cy - 0.012, cz + 0.003), 0.086, 0.008,
                rot=tilt, major_seg=44, minor_seg=10)
        B.torus(f"goggle_rim_inner_{s}", "Dex_Brass", "head", (cx, cy - 0.004, cz + 0.001), 0.063, 0.010,
                rot=tilt, major_seg=40, minor_seg=12)
        B.sphere(f"goggle_lens_{s}", "Dex_GoggleGlass", "head", (cx, cy, cz), (0.073, 0.073, 0.018),
                 rot=tilt, seg=40, rings=20)
        B.sphere(f"goggle_glint_{s}", "Dex_GoggleGlint", "head", (cx - 0.026, cy - 0.014, cz + 0.024),
                 (0.022, 0.008, 0.028), rot=tilt, seg=20, rings=12)
        # rivets around the frame
        for k in range(6):
            a = radians(k * 60 + 30)
            rx = cx + 0.084 * cos(a)
            rz = cz + 0.084 * sin(a) * 0.9
            B.sphere(f"goggle_rivet_{s}_{k}", "Dex_Brass", "head", (rx, cy - 0.019, rz), (0.010, 0.009, 0.010), seg=14, rings=8)
    # bridge between lenses
    B.tube("goggle_bridge", "Dex_MetalDark", "head",
           [(-0.036, -0.282, 1.594), (0.0, -0.296, 1.606), (0.036, -0.282, 1.594)],
           [0.016, 0.020, 0.016], resolution=10, bevel_res=5)
    B.sphere("goggle_bridge_stud", "Dex_Brass", "head", (0.0, -0.312, 1.607), (0.016, 0.012, 0.016), seg=18, rings=10)


def build_antenna(B):
    pts = [(0.125, 0.035, 1.67), (0.145, 0.032, 1.80), (0.175, 0.02, 1.885),
           (0.235, 0.0, 1.91), (0.225, -0.012, 1.995)]
    B.tube("antenna_rod", "Dex_Metal", "antenna", pts, [0.012, 0.011, 0.010, 0.009, 0.008],
           resolution=10, bevel_res=4, kind="NURBS")
    B.sphere("antenna_tip", "Dex_Metal", "antenna", (0.225, -0.012, 2.006), (0.023, 0.023, 0.023), seg=24, rings=14)
    B.cylinder("antenna_base", "Dex_MetalDark", "antenna", (0.125, 0.035, 1.675), 0.028, 0.055,
               rot=(0, radians(8), 0), vertices=24, bevel=0.006)
    B.torus("antenna_coil", "Dex_Brass", "antenna", (0.128, 0.035, 1.705), 0.022, 0.007,
            rot=(0, radians(8), 0), major_seg=24, minor_seg=10)
