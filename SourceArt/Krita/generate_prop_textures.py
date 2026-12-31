"""generate_prop_textures.py — procedural albedo textures for the first-person props.

Pure stdlib (no PIL / numpy). Writes 1024x1024 RGB 8-bit PNGs to Assets/Art/Textures/:
  - T_BaseballBat_Albedo.png    taped honey-wood bat (grip wrap, tape repair band, grain, scuffs)
  - T_RubberChicken_Albedo.png  bright glossy yellow rubber with sheen and soft speckle
  - T_FoamHammer_Albedo.png     vibrant cyan closed-cell foam with pores and scuff lines

Run:
    python SourceArt/Krita/generate_prop_textures.py
"""

import math
import os
import random
import struct
import zlib

SIZE = 1024
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "Art", "Textures")


def clamp01(v):
    return 0.0 if v < 0.0 else (1.0 if v > 1.0 else v)


def lerp(a, b, t):
    return a + (b - a) * t


def mix3(a, b, t):
    t = clamp01(t)
    return (lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t))


def smoothstep(e0, e1, x):
    if e0 == e1:
        return 0.0 if x < e0 else 1.0
    t = clamp01((x - e0) / (e1 - e0))
    return t * t * (3.0 - 2.0 * t)


# Deterministic value noise on a wrapped integer lattice.
def _hash(ix, iy, seed):
    h = (ix * 374761393 + iy * 668265263 + seed * 144665) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((h ^ (h >> 16)) & 0xFFFFFF) / float(0xFFFFFF)


def vnoise(x, y, period, seed):
    x = (x % period)
    y = (y % period)
    x0 = int(math.floor(x)) % period
    y0 = int(math.floor(y)) % period
    x1 = (x0 + 1) % period
    y1 = (y0 + 1) % period
    fx = x - math.floor(x)
    fy = y - math.floor(y)
    fx = fx * fx * (3.0 - 2.0 * fx)
    fy = fy * fy * (3.0 - 2.0 * fy)
    a = _hash(x0, y0, seed)
    b = _hash(x1, y0, seed)
    c = _hash(x0, y1, seed)
    d = _hash(x1, y1, seed)
    return lerp(lerp(a, b, fx), lerp(c, d, fx), fy)


def fbm(u, v, base_period, octaves, seed):
    total = 0.0
    amp = 0.5
    norm = 0.0
    period = base_period
    for o in range(octaves):
        total += vnoise(u * period, v * period, period, seed + o * 17) * amp
        norm += amp
        amp *= 0.5
        period *= 2
    return total / norm


def write_png(name, pixels):
    """pixels: flat bytes of RGB rows (size*size*3)."""
    path = os.path.join(OUT_DIR, name)
    raw = bytearray()
    stride = SIZE * 3
    for y in range(SIZE):
        raw.append(0)  # filter type None
        raw.extend(pixels[y * stride:(y + 1) * stride])

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", SIZE, SIZE, 8, 2, 0, 0, 0)  # 8-bit RGB
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", ihdr) + chunk(b"IDAT", zlib.compress(bytes(raw), 7)) + chunk(b"IEND", b"")
    with open(path, "wb") as f:
        f.write(png)
    print(f"[Texture] {name}: {SIZE}x{SIZE} RGB, {len(png) / 1024:.1f} KB")
    return path


# --------------------------------------------------------------------------- #
# 1. Baseball bat — taped honey wood
# --------------------------------------------------------------------------- #

def make_bat():
    pix = bytearray(SIZE * SIZE * 3)
    wood_light = (0.88, 0.64, 0.32)
    wood_mid = (0.74, 0.48, 0.21)
    wood_dark = (0.46, 0.27, 0.11)
    tape_light = (0.90, 0.82, 0.64)
    tape_dark = (0.62, 0.52, 0.36)
    grip_light = (0.26, 0.16, 0.09)
    grip_dark = (0.11, 0.07, 0.04)

    for y in range(SIZE):
        v = y / (SIZE - 1.0)          # 0 top .. 1 bottom in image space (PNG row 0 is top)
        for x in range(SIZE):
            u = x / (SIZE - 1.0)
            # Wood grain: warped vertical bands + fine fibres.
            warp = 0.035 * math.sin(v * 9.0 + 1.3) + 0.018 * math.sin(v * 23.0 + u * 5.0)
            grain = 0.5 + 0.5 * math.sin((u + warp) * 72.0 + 4.0 * fbm(u, v, 6, 3, 3))
            grain2 = fbm(u, v, 64, 3, 11)
            fine = 0.5 + 0.5 * math.sin((u * 1.4 + warp) * 190.0)
            tone = clamp01(grain * 0.55 + grain2 * 0.30 + fine * 0.15)
            col = mix3(wood_dark, wood_mid, clamp01(tone * 1.35))
            col = mix3(col, wood_light, clamp01((tone - 0.52) * 1.8))
            # Two knots with dark rings.
            for kx, ky, kr in ((0.32, 0.40, 0.045), (0.68, 0.76, 0.035)):
                dx = (u - kx)
                dy = (v - ky) * 0.55
                d = math.sqrt(dx * dx + dy * dy)
                if d < kr * 2.4:
                    ring = 0.5 + 0.5 * math.sin(d / kr * 16.0)
                    col = mix3(col, (0.30, 0.17, 0.07), clamp01((1.0 - d / (kr * 2.4)) * 0.85 * (0.55 + 0.45 * ring)))
            # Light scuff scratches along the grain.
            sc = vnoise(u * 40.0, v * 260.0, 40, 41)
            if sc > 0.80:
                col = mix3(col, (0.96, 0.86, 0.62), (sc - 0.80) * 2.6)
            # Pale repair tape band across the barrel zone (image v 0.33..0.45): two overlapping wraps.
            band = smoothstep(0.330, 0.342, v) * (1.0 - smoothstep(0.438, 0.450, v))
            if band > 0.0:
                wrap = 0.5 + 0.5 * math.sin((u * 4.0 - v * 46.0) * math.pi)
                weave = 0.5 + 0.5 * math.sin(u * 160.0 * math.pi) * 0.35 + 0.2 * (fbm(u, v, 40, 2, 7) - 0.5)
                tape = mix3(tape_dark, tape_light, clamp01(0.30 + wrap * 0.45 + weave * 0.45))
                seam = 1.0 - smoothstep(0.0, 0.012, abs(v - 0.390))  # overlapping edge line
                tape = mix3(tape, (0.48, 0.38, 0.24), seam * 0.55)
                rim = 1.0 - smoothstep(0.0, 0.014, min(v - 0.330, 0.450 - v))
                col = mix3(col, tape, band)
                col = mix3(col, (0.34, 0.21, 0.09), clamp01(rim) * 0.5)
            # Dark grip tape wrap in the handle zone (image v 0.76..1.0).
            grip = smoothstep(0.752, 0.768, v)
            if grip > 0.0:
                wrap = 0.5 + 0.5 * math.sin((u * 3.0 + v * 54.0) * math.pi)
                ridge = 0.5 + 0.5 * math.sin(v * 58.0 * math.pi)
                g = mix3(grip_dark, grip_light, clamp01(wrap * 0.5 + ridge * 0.45))
                # thin paler tape edge lines at the wrap boundaries
                seam = 1.0 - smoothstep(0.0, 0.035, abs(math.sin((v * 16.0) * math.pi * 0.5)))
                g = mix3(g, (0.36, 0.25, 0.15), seam * 0.35)
                col = mix3(col, g, grip)
            # Gentle vertical light falloff so highlights read under the flashlight.
            shade = 0.92 + 0.10 * (1.0 - abs(v - 0.42) * 1.2)
            i = (y * SIZE + x) * 3
            pix[i] = int(clamp01(col[0] * shade) * 255)
            pix[i + 1] = int(clamp01(col[1] * shade) * 255)
            pix[i + 2] = int(clamp01(col[2] * shade) * 255)
    return write_png("T_BaseballBat_Albedo.png", pix)


# --------------------------------------------------------------------------- #
# 2. Rubber chicken — bright glossy yellow rubber
# --------------------------------------------------------------------------- #

def make_chicken():
    pix = bytearray(SIZE * SIZE * 3)
    hi = (1.00, 0.96, 0.36)
    mid = (1.00, 0.87, 0.06)
    lo = (0.96, 0.68, 0.02)

    for y in range(SIZE):
        v = y / (SIZE - 1.0)
        for x in range(SIZE):
            u = x / (SIZE - 1.0)
            # Soft sheen band: brighter across the middle, richer toward the edges.
            center = 1.0 - abs(u - 0.5) * 2.0
            sheen = smoothstep(0.15, 0.95, center) * (0.55 + 0.45 * math.sin(v * math.pi))
            col = mix3(mid, hi, sheen * 0.62)
            # Subtle warm depth near the bottom (v high) and top cap.
            col = mix3(col, lo, clamp01((v - 0.62) * 1.15) * 0.55)
            col = mix3(col, lo, clamp01((0.14 - v) * 3.2) * 0.35)
            # Rubber mottling: very soft tonal clouds, no dark dirt.
            cloud = fbm(u, v, 5, 4, 23) - 0.5
            col = mix3(col, hi, clamp01(cloud * 0.8 + 0.12) * 0.30)
            # Tiny injection-mould speckles (slightly lighter).
            s = _hash(int(u * SIZE) // 2, int(v * SIZE) // 2, 61)
            if s > 0.988:
                col = mix3(col, (1.0, 1.0, 0.72), 0.55)
            # Mold seam line down the center at u ~ 0.5 (very soft darker crease).
            seam = 1.0 - smoothstep(0.0, 0.012, abs(u - 0.5))
            col = mix3(col, lo, seam * 0.32)
            # Warm orange bounce at the very bottom edge (beak/feet reflected light).
            foot = smoothstep(0.86, 1.0, v)
            col = mix3(col, (1.0, 0.62, 0.08), foot * 0.30)
            i = (y * SIZE + x) * 3
            pix[i] = int(clamp01(col[0]) * 255)
            pix[i + 1] = int(clamp01(col[1]) * 255)
            pix[i + 2] = int(clamp01(col[2]) * 255)
    return write_png("T_RubberChicken_Albedo.png", pix)


# --------------------------------------------------------------------------- #
# 3. Foam hammer — vibrant cyan closed-cell foam
# --------------------------------------------------------------------------- #

def make_hammer():
    pix = bytearray(SIZE * SIZE * 3)
    light = (0.34, 0.86, 1.00)
    mid = (0.06, 0.62, 0.96)
    deep = (0.03, 0.40, 0.74)

    for y in range(SIZE):
        v = y / (SIZE - 1.0)
        for x in range(SIZE):
            u = x / (SIZE - 1.0)
            # Two-tone foam mottling.
            n1 = fbm(u, v, 6, 3, 31)
            col = mix3(deep, mid, clamp01(0.35 + n1 * 0.9))
            # Vertical highlight band so the head/barrel catches sunlight and flashlight.
            center = 1.0 - abs(u - 0.5) * 2.0
            col = mix3(col, light, smoothstep(0.25, 0.95, center) * 0.52)
            # Closed-cell pores: deterministic scattered dark/light dots.
            ix = int(u * SIZE)
            iy = int(v * SIZE)
            cell = _hash((ix // 3) * 13 + 7, (iy // 3) * 7 + 3, 71)
            if cell > 0.945:
                col = mix3(col, light, 0.50)
            elif cell < 0.075:
                col = mix3(col, deep, 0.55)
            # Fine foam grain speckle.
            g = _hash(ix // 2, iy // 2, 83)
            col = mix3(col, light if g > 0.5 else deep, 0.10)
            # Airy scuff streaks.
            sc = vnoise(u * 30.0, v * 90.0, 30, 97)
            if sc > 0.84:
                col = mix3(col, (0.86, 0.97, 1.0), (sc - 0.84) * 2.2)
            # Soft pink safety-band tint hint near the top/bottom edges (echoes the magenta bands).
            edge = smoothstep(0.90, 1.0, v) + smoothstep(0.10, 0.0, v)
            col = mix3(col, (0.98, 0.52, 0.82), clamp01(edge) * 0.28)
            i = (y * SIZE + x) * 3
            pix[i] = int(clamp01(col[0]) * 255)
            pix[i + 1] = int(clamp01(col[1]) * 255)
            pix[i + 2] = int(clamp01(col[2]) * 255)
    return write_png("T_FoamHammer_Albedo.png", pix)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    rng = random.Random(1234)  # keep deterministic module state
    _ = rng.random()
    make_bat()
    make_chicken()
    make_hammer()


if __name__ == "__main__":
    main()
