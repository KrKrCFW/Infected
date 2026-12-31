"""DEX legs: baggy denim coverall trousers, knee patches, chunky steel-toe work boots."""
from math import radians
from mathutils import Vector

LEG_X = 0.106
HIP_Z = 0.625
KNEE_Z = 0.405
CUFF_Z = 0.205
ANKLE_Z = 0.145


def build_legs(B):
    for side, s in (("L", 1), ("R", -1)):
        x = s * LEG_X
        thigh = f"thigh.{side}"
        shin = f"shin.{side}"
        foot = f"foot.{side}"

        # baggy trouser legs (slightly tapered, rounded at joints)
        B.capsule(f"thigh_{side}", "Dex_Denim", thigh, (x, 0.0, HIP_Z), (x, 0.0, KNEE_Z), 0.101, 0.093, seg=30)
        B.sphere(f"knee_joint_{side}", "Dex_Denim", thigh, (x, 0.0, KNEE_Z), (0.094, 0.095, 0.094), seg=28, rings=18)
        B.capsule(f"shin_{side}", "Dex_Denim", shin, (x, 0.0, KNEE_Z), (x, 0.0, CUFF_Z), 0.093, 0.091, seg=30)
        # rolled trouser cuff at the boot top
        B.capsule(f"cuff_{side}", "Dex_DenimLight", shin, (x, 0.0, CUFF_Z + 0.010), (x, 0.0, 0.172), 0.097, 0.095, seg=30)
        B.torus(f"cuff_upper_{side}", "Dex_DenimDark", shin, (x, 0.0, CUFF_Z + 0.012), 0.093, 0.011,
                major_seg=36, minor_seg=10)
        B.torus(f"cuff_lower_{side}", "Dex_DenimDark", shin, (x, 0.0, 0.175), 0.094, 0.011,
                major_seg=36, minor_seg=10)

        # knee patches + grime
        B.cube(f"knee_patch_{side}", "Dex_DenimLight", shin, (x, -0.080, 0.372),
               (0.118, 0.032, 0.120), rot=(radians(-3), 0, radians(s * 3)), bevel=0.030, seg=3)
        for name, loc, scale, mat in [
            (f"thigh_dirt_{side}", (x + s * 0.024, -0.086, 0.488), (0.042, 0.006, 0.052), "Dex_DenimDirt"),
            (f"shin_dirt_{side}", (x - s * 0.018, -0.087, 0.292), (0.040, 0.006, 0.040), "Dex_DenimDirt"),
            (f"knee_dirt_{side}", (x + s * 0.018, -0.094, 0.365), (0.030, 0.006, 0.036), "Dex_DenimDirt"),
            (f"thigh_dirt_b_{side}", (x - s * 0.030, -0.088, 0.545), (0.026, 0.006, 0.032), "Dex_DenimDirt"),
        ]:
            B.sphere(name, mat, thigh if "thigh" in name else shin, loc, scale, seg=20, rings=12)
        # side seam
        B.tube(f"trouser_seam_{side}", "Dex_DenimDark", thigh,
               [(x + s * 0.098, 0.012, 0.610), (x + s * 0.096, 0.008, 0.500), (x + s * 0.093, 0.006, 0.420)],
               [0.006, 0.006, 0.006], resolution=8, bevel_res=3, kind="NURBS")

        # ---------------- chunky steel-toe work boot ----------------
        B.cube(f"boot_sole_{side}", "Dex_BootSole", foot, (x, -0.055, 0.032), (0.176, 0.292, 0.062),
               bevel=0.040, seg=4)
        # heel block and toe bumper add chunk
        B.cube(f"boot_heel_{side}", "Dex_BootSole", foot, (x, 0.060, 0.020), (0.168, 0.095, 0.040),
               bevel=0.020, seg=3)
        B.superellipsoid(f"boot_upper_{side}", "Dex_BootUpper", foot, (x, -0.030, 0.104),
                         (0.088, 0.132, 0.094), 0.74, 0.76, segU=36, segV=24)
        B.superellipsoid(f"boot_toe_{side}", "Dex_BootSteel", foot, (x, -0.146, 0.086),
                         (0.086, 0.078, 0.068), 0.78, 0.82, segU=36, segV=24)
        # ankle shaft
        B.capsule(f"boot_shaft_{side}", "Dex_BootUpper", foot, (x, 0.010, 0.105), (x, 0.006, 0.198), 0.074, 0.068, seg=28)
        B.torus(f"boot_collar_{side}", "Dex_LeatherDark", foot, (x, 0.006, 0.198), 0.066, 0.014,
                major_seg=32, minor_seg=12)
        # tongue + laces
        B.cube(f"boot_tongue_{side}", "Dex_LeatherLight", foot, (x, -0.074, 0.150),
               (0.086, 0.034, 0.110), rot=(radians(16), 0, 0), bevel=0.014, seg=3)
        for i, lz in enumerate((0.122, 0.144, 0.166, 0.188)):
            B.tube(f"boot_lace_{side}_{i}", "Dex_Lace", foot,
                   [(x - 0.040, -0.103 + i * 0.007, lz), (x, -0.126 + i * 0.007, lz + 0.004),
                    (x + 0.040, -0.103 + i * 0.007, lz)],
                   [0.007, 0.008, 0.007], resolution=6, bevel_res=3, kind="NURBS")
            for es in (-1, 1):
                B.sphere(f"boot_eyelet_{side}_{i}_{es}", "Dex_Metal", foot,
                         (x + es * 0.044, -0.106 + i * 0.007, lz), (0.008, 0.006, 0.008), seg=12, rings=8)
        # scuffs on toe cap and heel
        B.sphere(f"boot_scuff_{side}", "Dex_LeatherScuff", foot, (x + s * 0.045, -0.186, 0.094),
                 (0.028, 0.016, 0.020), rot=(0, 0, radians(s * 22)), seg=16, rings=10)
        B.sphere(f"boot_scuff2_{side}", "Dex_LeatherScuff", foot, (x - s * 0.040, -0.060, 0.130),
                 (0.024, 0.016, 0.022), seg=16, rings=10)
        # tread lugs under the sole
        for i in range(4):
            B.cube(f"boot_tread_{side}_{i}", "Dex_BootSole", foot, (x, -0.150 + i * 0.065, 0.005),
                   (0.172, 0.032, 0.012), bevel=0.006, seg=2)
