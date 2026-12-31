"""generate_sfx.py — synthesize the priority SFX replacements into Assets/Audio/SFX/.

Stdlib only (no numpy). Output contract per ASSET_PIPELINE.md §3:
  - mono, 44100 Hz, 16-bit PCM WAV
  - one-shots: -1.0 dBFS peak, trimmed head/tail, 12 ms tail fade to avoid clicks
  - AMB_GeneratorHum.wav: 6.0 s seamless loop (integer cycles), -3.0 dBFS per loop spec

Run:
    python SourceArt/Audacity/generate_sfx.py
"""

import array
import math
import os
import random
import wave

SR = 44100
TWO_PI = math.tau

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "Audio", "SFX")


def npcm(seconds):
    return int(round(seconds * SR))


def white_noise(n, rng):
    return [rng.uniform(-1.0, 1.0) for _ in range(n)]


def lowpass(x, cutoff):
    if cutoff >= SR * 0.5:
        return list(x)
    a = 1.0 - math.exp(-TWO_PI * cutoff / SR)
    y = 0.0
    out = []
    for v in x:
        y += a * (v - y)
        out.append(y)
    return out


def highpass(x, cutoff):
    lp = lowpass(x, cutoff)
    return [a - b for a, b in zip(x, lp)]


def bandpass(x, freq, q):
    """RBJ-style constant-peak-gain bandpass biquad."""
    w0 = TWO_PI * freq / SR
    alpha = math.sin(w0) / (2.0 * q)
    a0 = 1.0 + alpha
    b0 = alpha / a0
    b1 = 0.0
    b2 = -alpha / a0
    a1 = (-2.0 * math.cos(w0)) / a0
    a2 = (1.0 - alpha) / a0
    y = [0.0] * len(x)
    x1 = x2 = y1 = y2 = 0.0
    for i, v in enumerate(x):
        out = b0 * v + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1 = x1, v
        y2, y1 = y1, out
        y[i] = out
    return y


def mix(target, src, gain=1.0, offset=0):
    for i, v in enumerate(src):
        j = i + offset
        if 0 <= j < len(target):
            target[j] += v * gain


def decay_env(n, tau):
    return [math.exp(-i / (tau * SR)) for i in range(n)]


def attack_env(n, attack_seconds):
    a = max(1, int(attack_seconds * SR))
    out = []
    for i in range(n):
        if i < a:
            out.append(i / a)
        else:
            out.append(1.0)
    return out


def fade_tail(x, ms=12.0):
    n = max(1, int(SR * ms / 1000.0))
    n = min(n, len(x))
    start = len(x) - n
    for i in range(n):
        x[start + i] *= 1.0 - (i / (n - 1.0 if n > 1 else 1.0))
    return x


def normalize(x, db):
    peak = max(abs(v) for v in x) if x else 0.0
    if peak <= 1e-9:
        return x
    target = 10.0 ** (db / 20.0)
    scale = target / peak
    return [v * scale for v in x]


def write_wav(name, x, db=-1.0, tail_fade_ms=12.0):
    if tail_fade_ms > 0:
        x = fade_tail(x, tail_fade_ms)
    x = normalize(x, db)
    # 16-bit PCM
    pcm = array.array("h")
    for v in x:
        s = max(-1.0, min(1.0, v))
        pcm.append(int(round(s * 32767.0)))
    path = os.path.join(OUT_DIR, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())
    dur = len(pcm) / SR
    print(f"[SFX] {name}: {dur:.3f}s, {len(pcm)} frames, peak {db:+.1f} dB")
    return path


# --------------------------------------------------------------------------- #
# Generators
# --------------------------------------------------------------------------- #

def make_flashlight_click():
    rng = random.Random(15)
    n = npcm(0.11)
    out = [0.0] * n
    # Mechanical click: two ultra-short broadband snaps + tiny spring ring.
    for off, g, tau in ((0.0, 1.0, 0.0035), (0.018, 0.55, 0.006)):
        m = npcm(0.03)
        burst = white_noise(m, rng)
        burst = highpass(burst, 2200)
        env = decay_env(m, tau)
        mix(out, [b * e for b, e in zip(burst, env)], g, int(off * SR))
    ring = [math.sin(TWO_PI * 3100 * i / SR) * math.exp(-i / (0.018 * SR)) for i in range(npcm(0.05))]
    mix(out, ring, 0.22, int(0.002 * SR))
    return out


def make_vent_enter():
    rng = random.Random(8)
    n = npcm(0.44)
    noise = white_noise(n, rng)
    scrape = bandpass(noise, 950, 1.1)
    ring = bandpass(noise, 2400, 4.0)
    out = [0.0] * n
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.035) * math.exp(-t / 0.22)
        wobble = 0.75 + 0.25 * math.sin(TWO_PI * 7.5 * t)
        out[i] = (scrape[i] * 1.0 + ring[i] * 0.55) * env * wobble
    # Low metal thunk at the slide start.
    thunk = [math.sin(TWO_PI * (95 * i / SR) * (1.0 - 0.3 * i / n)) * math.exp(-i / (0.07 * SR)) for i in range(n)]
    mix(out, thunk, 0.5, 0)
    return out


def make_vent_travel():
    rng = random.Random(9)
    n = npcm(0.95)
    out = [0.0] * n
    # Rattle clanks spaced through an echoing crawl.
    for idx, start in enumerate((0.0, 0.17, 0.31, 0.50, 0.66)):
        m = npcm(0.12)
        burst = highpass(white_noise(m, rng), 600)
        env = decay_env(m, 0.035)
        clank = [b * e for b, e in zip(burst, env)]
        tone = [math.sin(TWO_PI * (520 - idx * 35) * i / SR) * math.exp(-i / (0.022 * SR)) for i in range(m)]
        mix(out, clank, 0.8, int(start * SR))
        mix(out, tone, 0.35, int(start * SR))
    # Low rumble crawl bed.
    noise = lowpass(white_noise(n, rng), 420)
    for i in range(n):
        t = i / SR
        out[i] += noise[i] * 0.9 * math.sin(math.pi * t / 0.95)
    # Simple echo pass for hollow vent.
    echo = [0.0] * n
    d1, d2 = int(0.085 * SR), int(0.17 * SR)
    for i in range(n):
        e = 0.0
        if i >= d1:
            e += out[i - d1] * 0.42
        if i >= d2:
            e += out[i - d2] * 0.22
        echo[i] = e
    for i in range(n):
        out[i] += echo[i]
    return lowpass(out, 6500)


def make_vent_exit():
    rng = random.Random(10)
    n = npcm(0.40)
    out = [0.0] * n
    # Hatch pop: short low thump + click.
    m = npcm(0.16)
    pop = [math.sin(TWO_PI * (150 - 60 * i / m) * i / SR) * math.exp(-i / (0.045 * SR)) for i in range(m)]
    mix(out, pop, 1.0, 0)
    click = highpass(white_noise(npcm(0.03), rng), 1800)
    mix(out, [c * e for c, e in zip(click, decay_env(len(click), 0.006))], 0.7, 0)
    # Shuffle scrapes after the pop.
    for start, dur in ((0.08, 0.18), (0.18, 0.20)):
        m = npcm(dur)
        sc = bandpass(white_noise(m, rng), 1500, 0.8)
        env = [math.sin(math.pi * i / m) for i in range(m)]
        mix(out, [a * b for a, b in zip(sc, env)], 0.5, int(start * SR))
    return out


def make_item_pickup():
    rng = random.Random(11)
    n = npcm(0.20)
    noise = bandpass(white_noise(n, rng), 1700, 1.3)
    out = [0.0] * n
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.012) * math.exp(-t / 0.055)
        out[i] = noise[i] * env
        out[i] += math.sin(TWO_PI * (520 + 380 * min(1.0, t / 0.12)) * t) * 0.35 * math.exp(-t / 0.05)
    return out


def make_wire_connect():
    rng = random.Random(6)
    n = npcm(0.24)
    out = [0.0] * n
    # Plug click.
    m = npcm(0.05)
    click = highpass(white_noise(m, rng), 1600)
    mix(out, [c * e for c, e in zip(click, decay_env(m, 0.008))], 0.9, 0)
    # Tiny spark crackle.
    for _ in range(14):
        off = rng.randint(int(0.03 * SR), int(0.16 * SR))
        ln = rng.randint(int(0.0015 * SR), int(0.004 * SR))
        for k in range(ln):
            if off + k < n:
                out[off + k] += rng.uniform(-1, 1) * 0.5 * (1.0 - k / ln)
    tone = [math.sin(TWO_PI * 120 * i / SR) * math.exp(-i / (0.02 * SR)) for i in range(npcm(0.08))]
    mix(out, tone, 0.35, int(0.004 * SR))
    return out


def make_contamination():
    rng = random.Random(1)
    n = npcm(0.52)
    out = [0.0] * n
    noise = white_noise(n, rng)
    wet = bandpass(noise, 320, 2.6)
    for i in range(n):
        t = i / SR
        # Wet squelch: wobbling resonant noise + low buzz.
        wob = 0.5 + 0.5 * math.sin(TWO_PI * 13.0 * t)
        env = min(1.0, t / 0.02) * math.exp(-t / 0.22)
        buzz = math.sin(TWO_PI * 58.0 * t) * 0.5 + math.sin(TWO_PI * 116.5 * t) * 0.25
        out[i] = (wet[i] * (0.7 + 0.6 * wob) + buzz * 0.6) * env
    return lowpass(out, 4800)


def make_error_buzz():
    n = npcm(0.32)
    out = [0.0] * n
    for i in range(n):
        t = i / SR
        # Gated two-pulse terminal reject: 120 Hz saw-ish + 240 harmonic.
        phase = (t * 120.0) % 1.0
        saw = 2.0 * phase - 1.0
        sq = 1.0 if math.sin(TWO_PI * 120.0 * t) >= 0 else -1.0
        gate = 1.0
        if 0.13 <= t < 0.16:
            gate = 0.15
        env = min(1.0, t / 0.006) * min(1.0, (0.32 - t) / 0.03)
        out[i] = (saw * 0.45 + sq * 0.35 + math.sin(TWO_PI * 240.0 * t) * 0.2) * env * gate
    return bandpass_half(out, 700)


def bandpass_half(x, cutoff):
    return lowpass(x, cutoff)


def make_hold_complete():
    n = npcm(0.27)
    out = [0.0] * n
    for i in range(n):
        t = i / SR
        f = 640.0 + 360.0 * min(1.0, t / 0.12)
        env = min(1.0, t / 0.006) * math.exp(-t / 0.085)
        out[i] = (math.sin(TWO_PI * f * t) * 0.7 + math.sin(TWO_PI * f * 2.0 * t) * 0.2) * env
    return out


def make_task_complete():
    n = npcm(0.48)
    out = [0.0] * n
    for start, freq in ((0.0, 523.25), (0.11, 659.25), (0.22, 783.99), (0.33, 1046.5)):
        m = npcm(0.20)
        for i in range(m):
            t = i / SR
            env = min(1.0, t / 0.005) * math.exp(-t / 0.09)
            v = (math.sin(TWO_PI * freq * t) + 0.3 * math.sin(TWO_PI * freq * 2.0 * t)) * env
            j = int(start * SR) + i
            if j < n:
                out[j] += v * 0.5
    return out


def make_bonk():
    rng = random.Random(2)
    n = npcm(0.22)
    out = [0.0] * n
    # Thwack transient.
    m = npcm(0.05)
    burst = lowpass(highpass(white_noise(m, rng), 180), 2600)
    mix(out, [b * e for b, e in zip(burst, decay_env(m, 0.012))], 0.9, 0)
    # Wood modes.
    for freq, amp, tau in ((185.0, 1.0, 0.065), (410.0, 0.55, 0.045), (880.0, 0.3, 0.028), (1480.0, 0.16, 0.018)):
        for i in range(n):
            t = i / SR
            out[i] += math.sin(TWO_PI * freq * t) * amp * math.exp(-t / tau)
    return out


def make_squeak():
    n = npcm(0.34)
    out = [0.0] * n
    phase = 0.0
    for i in range(n):
        t = i / SR
        # Rubber squeak: upward pitch bend with squeaky vibrato and breathy edge.
        base = 820.0 + 620.0 * math.sin(math.pi * min(1.0, t / 0.30))
        freq = base * (1.0 + 0.06 * math.sin(TWO_PI * 38.0 * t))
        phase += TWO_PI * freq / SR
        env = min(1.0, t / 0.018) * min(1.0, (0.34 - t) / 0.05)
        out[i] = (math.sin(phase) * 0.8 + math.sin(phase * 2.0) * 0.22 + math.sin(phase * 3.0) * 0.1) * env
    return out


def make_boing():
    n = npcm(0.42)
    out = [0.0] * n
    phase = 0.0
    for i in range(n):
        t = i / SR
        # Springy decaying wobble.
        wobble = 1.0 + 0.28 * math.sin(TWO_PI * 12.0 * t) * math.exp(-t / 0.20)
        freq = 150.0 * wobble
        phase += TWO_PI * freq / SR
        env = min(1.0, t / 0.010) * math.exp(-t / 0.17)
        out[i] = (math.sin(phase) * 0.75 + math.sin(phase * 2.01) * 0.25 + math.sin(phase * 3.02) * 0.12) * env
    return out


def make_footstep():
    rng = random.Random(16)
    n = npcm(0.22)
    out = [0.0] * n
    # Heel thud.
    thud = [math.sin(TWO_PI * (78 - 30 * i / npcm(0.08)) * i / SR) * math.exp(-i / (0.03 * SR)) for i in range(npcm(0.10))]
    mix(out, thud, 1.0, 0)
    # Scuff: short band-limited noise.
    scuff = bandpass(white_noise(n, rng), 1250, 0.9)
    for i in range(n):
        t = i / SR
        out[i] += scuff[i] * 0.7 * min(1.0, t / 0.008) * math.exp(-t / 0.045)
    return lowpass(out, 4500)


def make_cough():
    rng = random.Random(17)
    n = npcm(0.44)
    out = [0.0] * n
    noise = white_noise(n, rng)
    # Two throaty bursts with formant-ish bandpass.
    f1 = bandpass(noise, 480, 1.4)
    f2 = bandpass(noise, 1150, 2.2)
    f3 = bandpass(white_noise(n, rng), 2400, 2.6)
    for i in range(n):
        t = i / SR
        env = 0.0
        if 0.0 <= t < 0.16:
            env = math.sin(math.pi * t / 0.16) ** 1.4
        elif 0.19 <= t < 0.40:
            env = math.sin(math.pi * (t - 0.19) / 0.21) ** 1.3 * 0.85
        env *= 1.0 - 0.2 * (t / 0.44)
        grain = 0.7 + 0.3 * math.sin(TWO_PI * 57.0 * t)
        out[i] = (f1[i] * 0.85 + f2[i] * 0.6 + f3[i] * 0.25) * env * grain
    return out


def make_vent_crawl():
    rng = random.Random(18)
    n = npcm(1.00)
    noise = white_noise(n, rng)
    scrub = bandpass(noise, 700, 0.8)
    hiss = bandpass(noise, 2300, 1.5)
    out = [0.0] * n
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.04) * min(1.0, (1.0 - t) / 0.05)
        breathe = 0.65 + 0.35 * math.sin(TWO_PI * 2.0 * t)
        out[i] = (scrub[i] * 0.9 + hiss[i] * 0.35) * env * breathe
    # Light metal taps during the crawl.
    for start in (0.10, 0.34, 0.58, 0.80):
        m = npcm(0.07)
        tap = [math.sin(TWO_PI * 660 * i / SR) * math.exp(-i / (0.014 * SR)) for i in range(m)]
        mix(out, tap, 0.35, int(start * SR))
    return lowpass(out, 6000)


def make_generator_hum():
    # 6.0 s seamless loop; all partials are integer multiples of 1/6 Hz.
    dur = 6.0
    n = npcm(dur)
    out = [0.0] * n
    partials = (
        (50.0, 0.30),
        (100.0, 0.55),
        (200.0, 0.22),
        (300.0, 0.12),
        (400.0, 0.06),
    )
    for i in range(n):
        t = i / SR
        v = 0.0
        for freq, amp in partials:
            v += amp * math.sin(TWO_PI * freq * t)
        # Slow amplitude throb: 2 cycles over 6 s (zero-phase at boundaries).
        v *= 0.88 + 0.12 * math.sin(TWO_PI * (2.0 / dur) * t)
        out[i] = v
    # Short wrap crossfade so the last samples hand off into the first samples without a seam step.
    xf = npcm(0.010)
    for k in range(xf):
        w = k / float(xf)
        out[n - xf + k] = out[n - xf + k] * (1.0 - w) + out[k] * w
    return out


# --------------------------------------------------------------------------- #
# Main
# --------------------------------------------------------------------------- #

GENERATORS = [
    ("SFX_FlashlightClick.wav", make_flashlight_click, -1.0, 10.0),
    ("SFX_VentEnter.wav", make_vent_enter, -1.0, 12.0),
    ("SFX_VentTravel.wav", make_vent_travel, -1.0, 15.0),
    ("SFX_VentExit.wav", make_vent_exit, -1.0, 12.0),
    ("SFX_ItemPickup.wav", make_item_pickup, -1.0, 10.0),
    ("SFX_WireConnect.wav", make_wire_connect, -1.0, 10.0),
    ("SFX_Contamination.wav", make_contamination, -1.0, 15.0),
    ("SFX_ErrorBuzz.wav", make_error_buzz, -1.0, 10.0),
    ("SFX_HoldComplete.wav", make_hold_complete, -1.0, 15.0),
    ("SFX_TaskComplete.wav", make_task_complete, -1.0, 15.0),
    ("SFX_Bonk.wav", make_bonk, -1.0, 12.0),
    ("SFX_Squeak.wav", make_squeak, -1.0, 12.0),
    ("SFX_Boing.wav", make_boing, -1.0, 15.0),
    ("SFX_Footstep.wav", make_footstep, -1.0, 12.0),
    ("SFX_Cough.wav", make_cough, -1.0, 15.0),
    ("SFX_VentCrawl.wav", make_vent_crawl, -1.0, 15.0),
    ("AMB_GeneratorHum.wav", make_generator_hum, -3.0, 0.0),
]


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    for name, fn, db, fade in GENERATORS:
        write_wav(name, fn(), db=db, tail_fade_ms=fade)


if __name__ == "__main__":
    main()
