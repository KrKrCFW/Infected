"""
Agent Office — 2D top-down dev-studio sim (Pygame).
Run:  pip install pygame-ce    then    python agent_office.py

Single file, no external assets. You are the Head Admin: walk the studio,
manage 5 AI agents, squash bugs, and ship the build.
"""

import math
import random
import sys

import pygame

# ----------------------------------------------------------------------------
# Config
# ----------------------------------------------------------------------------
OFFICE_W, OFFICE_H = 960, 640      # logical size of the office canvas
PANEL_W = 340                      # right-hand HUD width
WIN_W, WIN_H = OFFICE_W + PANEL_W, OFFICE_H
FPS = 60
TOPWALL = 72                       # height of the back wall
TARGET_PTS = 1500                  # build points needed to ship (shown as 0..100%)

# Agents: desk anchor is the chair position, speed is base pts/sec.
AGENT_DEFS = [
    dict(id="mica", name="Mica", role="Gameplay", color=(90, 169, 255),  skin=(242, 201, 160), hair=(43, 43, 58),  desk=(190, 190), speed=6.4),
    dict(id="juno", name="Juno", role="Art",      color=(255, 126, 182), skin=(232, 180, 140), hair=(122, 59, 46), desk=(480, 190), speed=5.6),
    dict(id="rex",  name="Rex",  role="Audio",    color=(87, 217, 138),  skin=(201, 143, 107), hair=(31, 47, 58),  desk=(770, 190), speed=5.0),
    dict(id="nova", name="Nova", role="Systems",  color=(255, 200, 87),  skin=(245, 208, 176), hair=(217, 217, 227), desk=(335, 430), speed=6.0),
    dict(id="pip",  name="Pip",  role="QA",       color=(180, 140, 255), skin=(141, 90, 59),  hair=(17, 17, 24),  desk=(625, 430), speed=5.4),
]

TASK_POOL = [
    "Player movement", "Dash & double jump", "Enemy AI patrol", "Boss phase script",
    "Save & load system", "Level 1 blockout", "Boss sprite sheet", "Forest tileset",
    "UI icons & HUD", "Main theme loop", "Sword swing SFX", "Hit feedback polish",
    "Camera shake tune", "Menu screen", "Playtest level 2", "Fix collision jank",
    "Vsync stutter pass",
]
PROJECT_NAMES = [
    "STARFALL", "NEON HOLLOW", "DEEP ROOTS", "IRON TIDE", "ECHO PRIME", "VOID BLOOM",
    "SOLAR DRIFT", "CRIMSON FORGE", "LUNAR GARDEN", "PALE CIRCUIT", "TURBO SIGNAL", "EMBER TIDE",
]

COFFEE_SPOT = (88, 168)            # where the coffee counter sits
PLAYER_START = (480, 330)
PLAYER_R = 10
PLAYER_SPEED = 220.0               # px/sec

# Palette
C_BG = (8, 11, 18)
C_FLOOR_A = (21, 27, 42)
C_FLOOR_B = (18, 23, 38)
C_WALL = (27, 34, 52)
C_PANEL = (15, 20, 34)
C_CARD = (20, 26, 44)
C_BORDER = (40, 52, 82)
C_TEXT = (230, 236, 246)
C_MUTED = (127, 138, 163)
C_GOLD = (251, 191, 36)
C_CYAN = (56, 189, 248)
C_GREEN = (87, 217, 138)
C_RED = (255, 95, 110)
C_ORANGE = (255, 159, 90)

# Obstacles the player cannot walk through (x, y, w, h)
OBSTACLES = []
for _d in AGENT_DEFS:
    OBSTACLES.append((_d["desk"][0] - 82, _d["desk"][1] + 2, 164, 48))   # desks
OBSTACLES += [
    (18, 78, 116, 52),    # coffee counter
    (896, 256, 46, 80),   # server rack
    (892, 112, 30, 30),   # top-right plant
    (32, 566, 32, 30),    # bottom-left plant
    (892, 566, 32, 30),   # bottom-right plant
]

# ----------------------------------------------------------------------------
# Small helpers
# ----------------------------------------------------------------------------
def clamp(v, a, b):
    return max(a, min(b, v))


def fmt_time(sec):
    sec = max(0.0, sec)
    return f"{int(sec // 60)}:{int(sec % 60):02d}"


def phase_name(pct):
    if pct >= 100:
        return "Shipped"
    if pct < 25:
        return "Prototype"
    if pct < 50:
        return "Alpha"
    if pct < 75:
        return "Beta"
    return "Polish"


def rects_overlap(a, b):
    return a[0] < b[0] + b[2] and a[0] + a[2] > b[0] and a[1] < b[1] + b[3] and a[1] + a[3] > b[1]


def can_stand(x, y, r=PLAYER_R):
    """True if a circle at (x, y) fits inside the walkable floor."""
    if x < 18 + r or x > OFFICE_W - 18 - r or y < TOPWALL + 12 + r or y > OFFICE_H - 18 - r:
        return False
    box = (x - r, y - r, r * 2, r * 2)
    for o in OBSTACLES:
        if rects_overlap(box, o):
            return False
    return True


# ----------------------------------------------------------------------------
# Game
# ----------------------------------------------------------------------------
class Game:
    def __init__(self, surface):
        self.screen = surface
        self.fonts = {}
        self.clock = pygame.time.Clock()
        self.run = 1
        self.bugs_squashed = 0
        self.bugs_by_admin = 0
        self.tasks_completed = 0
        self.shipped = False
        self.time = 0.0
        self.vis_t = 0.0
        self.project = dict(name=random.choice(PROJECT_NAMES), progress=0.0, target=TARGET_PTS, time=0.0)
        self.player = dict(x=PLAYER_START[0], y=PLAYER_START[1], walk=0.0, moving=False, facing=1)
        self.agents = []
        self._make_agents()
        self.bugs = []
        self.bug_timer = 6.0
        self.particles = []
        self.toasts = []           # (text, color, ttl)
        self.selected = None
        self.whip_t = 0.0
        self.whip_to = None
        self.whip_hit = False
        self.boost_btn = pygame.Rect(0, 0, 0, 0)
        self.sub_btn = pygame.Rect(0, 0, 0, 0)
        self.new_btn = pygame.Rect(0, 0, 0, 0)

    # ---------- setup ----------
    def _make_agents(self):
        old = {a["id"]: a for a in getattr(self, "agents", [])}
        self.agents = []
        for d in AGENT_DEFS:
            prev = old.get(d["id"])
            a = dict(d)
            a.update(
                level=prev["level"] if prev else 1,
                xp=prev["xp"] if prev else 0,
                tasks_done=prev["tasks_done"] if prev else 0,
                task=None, boost=0.0, boost_cd=0.0, sub_cd=0.0,
                subs=[], sub_seq=1, seed=random.random() * 10,
                slack=0.0, slack_cd=random.uniform(12, 22), whip_boost=0.0,
            )
            a["task"] = self._make_task(a)
            self.agents.append(a)

    def _make_task(self, a):
        name = random.choice([t for t in TASK_POOL if not a["task"] or t != a["task"]["name"]])
        return dict(name=name, work=random.uniform(20, 36), done=0.0)

    def new_project(self):
        """Start a fresh project, keeping every agent's level and xp."""
        self.run += 1
        names = [n for n in PROJECT_NAMES if n != self.project["name"]]
        self.project = dict(name=random.choice(names), progress=0.0, target=TARGET_PTS, time=0.0)
        self.shipped = False
        self.tasks_completed = 0
        self.bugs_squashed = 0
        self.bugs_by_admin = 0
        self.time = 0.0
        self.bugs = []
        self.bug_timer = 6.0
        self.particles = []
        self.selected = None
        for a in self.agents:
            a["task"] = self._make_task(a)
            a["boost"] = a["boost_cd"] = a["sub_cd"] = 0.0
            a["slack"] = a["whip_boost"] = 0.0
            a["slack_cd"] = random.uniform(12, 22)
            a["subs"] = []
        self.whip_t = 0.0
        self.toast(f"Run {self.run} started: {self.project['name']}", C_CYAN)

    # ---------- toasts & particles ----------
    def toast(self, text, color=C_CYAN, ttl=3.2):
        self.toasts.append([text, color, ttl])
        if len(self.toasts) > 5:
            self.toasts.pop(0)

    def burst(self, x, y, color, n=8, speed=90):
        for _ in range(n):
            ang = random.uniform(0, math.tau)
            sp = random.uniform(speed * 0.4, speed)
            self.particles.append(dict(
                x=x, y=y, vx=math.cos(ang) * sp, vy=math.sin(ang) * sp - 20,
                life=random.uniform(0.4, 0.8), max=0.8, color=color,
                size=random.uniform(2, 4),
            ))

    def float_text(self, text, x, y, color, size=12):
        self.particles.append(dict(x=x, y=y, vx=0, vy=-28, life=0.9, max=0.9,
                                   color=color, size=size, text=text))

    # ---------- agent stats ----------
    def rate(self, a):
        if a["slack"] > 0:
            return 0.0
        r = a["speed"] * (1 + 0.05 * (a["level"] - 1)) * (1.6 if a["boost"] > 0 else 1.0) * (1 + 0.45 * len(a["subs"]))
        if a["whip_boost"] > 0:
            r *= 1.5
        return r

    def speed_mult(self, a):
        if a["slack"] > 0:
            return 0.0
        m = (1 + 0.05 * (a["level"] - 1)) * (1.6 if a["boost"] > 0 else 1.0) * (1 + 0.45 * len(a["subs"]))
        if a["whip_boost"] > 0:
            m *= 1.5
        return m

    def selected_agent(self):
        return next((a for a in self.agents if a["id"] == self.selected), None)

    def agent_at(self, x, y):
        for a in self.agents:
            cx, cy = a["desk"]
            if abs(x - cx) <= 90 and cy - 46 <= y <= cy + 86:
                return a
        return None

    # ---------- actions ----------
    def select(self, agent_id):
        self.selected = agent_id

    def boost_agent(self, a):
        if not a or self.shipped or a["boost_cd"] > 0:
            return
        a["boost"] = 10.0
        a["boost_cd"] = 12.0
        self.toast(f"{a['name']} is wired on espresso — x1.6 for 10s", C_ORANGE)
        self.burst(a["desk"][0], a["desk"][1] - 10, C_ORANGE)

    def spawn_sub(self, a):
        if not a or self.shipped or a["sub_cd"] > 0 or len(a["subs"]) >= 2:
            return
        a["sub_seq"] += 1
        name = f"{a['name']}-{a['sub_seq']}"
        a["subs"].append(dict(name=name, t=0.0, life=15.0))
        a["sub_cd"] = 6.0
        self.toast(f"{a['name']} spawned subagent {name} (15s)", a["color"])
        self.burst(a["desk"][0], a["desk"][1] + 10, a["color"])

    # ---------- whip ----------
    def whip(self):
        """Swing the whip. Slacking agents in reach get cracked back to work (+50% for 8s)."""
        if self.shipped:
            return
        pl = self.player
        tgt = None
        best = 1e9
        for a in self.agents:
            d = math.hypot(pl["x"] - a["desk"][0], pl["y"] - (a["desk"][1] + 20))
            if d < best:
                best, tgt = d, a
        self.whip_t = 0.24
        self.whip_hit = False
        if tgt and best <= 135:
            self.whip_to = (tgt["desk"][0], tgt["desk"][1] - 8)
            if tgt["slack"] > 0:
                tgt["slack"] = 0.0
                tgt["whip_boost"] = 8.0
                tgt["slack_cd"] = random.uniform(16, 26)
                self.whip_hit = True
                self.toast(f"CRACK! {tgt['name']} is back to work — x1.5 for 8s", C_GOLD)
                self.burst(tgt["desk"][0], tgt["desk"][1] - 14, C_GOLD, 12)
                self.float_text("GET TO WORK!", tgt["desk"][0], tgt["desk"][1] - 58, C_GOLD, 12)
            else:
                self.toast(f"{tgt['name']} is already working", C_MUTED)
        else:
            self.whip_to = (pl["x"] + 64 * pl.get("facing", 1), pl["y"] - 18)
            self.whip_to = (self.whip_to[0], self.whip_to[1])
        self.selected = tgt["id"] if tgt and best <= 135 else self.selected

    # ---------- bugs ----------
    def spawn_bug(self):
        for _ in range(40):
            x = random.uniform(50, OFFICE_W - 50)
            y = random.uniform(TOPWALL + 50, OFFICE_H - 50)
            if not can_stand(x, y, 26):
                continue
            if math.hypot(x - self.player["x"], y - self.player["y"]) < 90:
                continue
            if any(math.hypot(x - b["x"], y - b["y"]) < 90 for b in self.bugs):
                continue
            self.bugs.append(dict(x=x, y=y, age=0.0, life=20.0, seed=random.random() * 10))
            self.toast("Glitch spotted on the floor — walk into it to squash!", C_RED)
            return

    def squash_bug(self, b):
        if b not in self.bugs:
            return
        self.bugs.remove(b)
        gain = 12
        self.bugs_squashed += 1
        self.bugs_by_admin += 1
        if not self.shipped:
            self.project["progress"] = min(self.project["target"], self.project["progress"] + gain)
        self.burst(b["x"], b["y"], C_RED, 10)
        self.float_text(f"+{gain}", b["x"], b["y"] - 22, C_GOLD, 13)
        self.toast(f"Head Admin squashed a glitch! +{gain} pts", C_RED)
        self._check_ship()

    # ---------- simulation ----------
    def complete_task(self, a):
        p = self.project
        work = a["task"]["work"]
        a["tasks_done"] += 1
        a["xp"] += work
        self.tasks_completed += 1
        if not self.shipped:
            p["progress"] = min(p["target"], p["progress"] + work)
        self.float_text(f"+{int(work)}", a["desk"][0], a["desk"][1] - 40, a["color"], 12)
        self.burst(a["desk"][0], a["desk"][1] - 12, a["color"], 6, 70)
        nl = 1 + int(a["xp"] // 70)
        if nl > a["level"]:
            a["level"] = nl
            self.toast(f"{a['name']} reached level {nl}!", C_GOLD)
            self.burst(a["desk"][0], a["desk"][1] - 18, C_GOLD, 14)
            self.float_text("LEVEL UP!", a["desk"][0], a["desk"][1] - 54, C_GOLD, 13)
        a["task"] = self._make_task(a)
        self._check_ship()

    def _check_ship(self):
        if not self.shipped and self.project["progress"] >= self.project["target"]:
            self.shipped = True
            self.project["progress"] = self.project["target"]
            self.bugs = []
            self.toast(f"{self.project['name']} SHIPPED!", C_GREEN, 6.0)
            for _ in range(70):
                self.particles.append(dict(
                    x=random.uniform(0, OFFICE_W), y=random.uniform(-120, 0),
                    vx=random.uniform(-50, 50), vy=random.uniform(60, 170),
                    life=random.uniform(2.5, 4.0), max=4.0, g=90,
                    color=random.choice([(90, 169, 255), (255, 126, 182), (87, 217, 138), (255, 200, 87), (180, 140, 255), (253, 224, 71)]),
                    size=random.uniform(4, 8), confetti=True,
                ))

    def update(self, dt):
        self.vis_t += dt
        if not self.shipped:
            self.time += dt
            self.project["time"] += dt

        for a in self.agents:
            a["boost"] = max(0.0, a["boost"] - dt)
            a["boost_cd"] = max(0.0, a["boost_cd"] - dt)
            a["sub_cd"] = max(0.0, a["sub_cd"] - dt)
            a["whip_boost"] = max(0.0, a["whip_boost"] - dt)
            for s in a["subs"]:
                s["t"] += dt
            a["subs"] = [s for s in a["subs"] if s["t"] < s["life"]]
            if self.shipped:
                continue
            # slack-off state: agent stops producing until the clock runs out or the whip lands
            if a["slack"] > 0:
                a["slack"] = max(0.0, a["slack"] - dt)
                if a["slack"] == 0.0:
                    a["slack_cd"] = random.uniform(16, 26)
                    self.toast(f"{a['name']} got back to work", C_GREEN)
                continue
            a["slack_cd"] -= dt
            if a["slack_cd"] <= 0 and a["boost"] <= 0 and a["whip_boost"] <= 0:
                a["slack"] = random.uniform(5, 8)
                self.toast(f"{a['name']} is slacking off — whip them [F]!", C_RED)
                continue
            a["task"]["done"] += self.rate(a) * dt
            if a["task"]["done"] >= a["task"]["work"]:
                self.complete_task(a)
        self.whip_t = max(0.0, self.whip_t - dt)

        # bug spawns
        if not self.shipped:
            self.bug_timer -= dt
            if self.bug_timer <= 0:
                self.bug_timer = random.uniform(8, 13)
                if len(self.bugs) < 3:
                    self.spawn_bug()
        for b in self.bugs[:]:
            b["age"] += dt
            if b["age"] >= b["life"]:
                self.bugs.remove(b)

        # player input: keyboard or click-to-walk target
        self.player["moving"] = False
        if not self.shipped:
            self._move_player(dt)

        # squash bugs by walking over them
        if not self.shipped:
            px, py = self.player["x"], self.player["y"]
            for b in self.bugs[:]:
                if math.hypot(px - b["x"], py - b["y"]) < 26:
                    self.squash_bug(b)

        # proximity auto-select
        near = None
        best = 1e9
        for a in self.agents:
            d = math.hypot(self.player["x"] - a["desk"][0], self.player["y"] - (a["desk"][1] + 30))
            if d < best:
                best, near = d, a
        if near and best < 92:
            self.selected = near["id"]

        # particles & toasts
        for p in self.particles:
            p["life"] -= dt
            p["x"] += p["vx"] * dt
            p["y"] += p["vy"] * dt
            p["vy"] += p.get("g", 40) * dt
        self.particles = [p for p in self.particles if p["life"] > 0]
        for t in self.toasts:
            t[2] -= dt
        self.toasts = [t for t in self.toasts if t[2] > 0]

    def _move_player(self, dt):
        pl = self.player
        keys = pygame.key.get_pressed()
        dx = dy = 0.0
        if keys[pygame.K_a] or keys[pygame.K_LEFT]:
            dx -= 1
        if keys[pygame.K_d] or keys[pygame.K_RIGHT]:
            dx += 1
        if keys[pygame.K_w] or keys[pygame.K_UP]:
            dy -= 1
        if keys[pygame.K_s] or keys[pygame.K_DOWN]:
            dy += 1
        if dx or dy:
            pl["target"] = None
        elif pl.get("target"):
            tx, ty = pl["target"]
            d = math.hypot(tx - pl["x"], ty - pl["y"])
            if d < 5:
                pl["target"] = None
            else:
                dx, dy = (tx - pl["x"]) / d, (ty - pl["y"]) / d
        if not (dx or dy):
            return
        ln = math.hypot(dx, dy)
        dx, dy = dx / ln, dy / ln
        step = PLAYER_SPEED * dt
        moved = False
        nx = pl["x"] + dx * step
        if can_stand(nx, pl["y"]):
            pl["x"] = nx
            moved = True
        ny = pl["y"] + dy * step
        if can_stand(pl["x"], ny):
            pl["y"] = ny
            moved = True
        if moved:
            pl["walk"] += dt * 13
            pl["moving"] = True
            if abs(dx) > 0.1:
                pl["facing"] = 1 if dx > 0 else -1
        if pl.get("target") and not moved:
            pl["target"] = None

    # ---------- input ----------
    def handle_event(self, ev):
        if ev.type == pygame.KEYDOWN:
            k = ev.key
            if self.shipped:
                if k in (pygame.K_RETURN, pygame.K_SPACE, pygame.K_n):
                    self.new_project()
                return
            if k in (pygame.K_e,):
                self.boost_agent(self.selected_agent())
            elif k in (pygame.K_q,):
                self.spawn_sub(self.selected_agent())
            elif k in (pygame.K_f, pygame.K_SPACE):
                self.whip()
            elif k == pygame.K_ESCAPE:
                self.selected = None
        elif ev.type == pygame.MOUSEBUTTONDOWN and ev.button == 3:
            if not self.shipped:
                self.whip()
        elif ev.type == pygame.MOUSEBUTTONDOWN and ev.button == 1:
            mx, my = ev.pos
            if self.shipped:
                if self.new_btn.collidepoint(mx, my):
                    self.new_project()
                return
            if mx < OFFICE_W:
                # click a bug -> squash it
                for b in self.bugs[:]:
                    if math.hypot(mx - b["x"], my - b["y"]) < 28:
                        self.squash_bug(b)
                        return
                # click an agent -> select
                a = self.agent_at(mx, my)
                if a:
                    self.selected = a["id"]
                    return
                # otherwise walk toward the click (if the spot is walkable)
                if can_stand(mx, my):
                    self.player["target"] = (mx, my)
            else:
                # HUD buttons
                a = self.selected_agent()
                if self.boost_btn.collidepoint(mx, my):
                    self.boost_agent(a)
                elif self.sub_btn.collidepoint(mx, my):
                    self.spawn_sub(a)

    # ------------------------------------------------------------------
    # Rendering
    # ------------------------------------------------------------------
    def font(self, size, bold=False):
        key = (size, bold)
        if key not in self.fonts:
            self.fonts[key] = pygame.font.SysFont("segoeui,arial", size, bold=bold)
        return self.fonts[key]

    def text(self, surf, s, x, y, size=13, color=C_TEXT, bold=False, anchor="topleft"):
        img = self.font(size, bold).render(s, True, color)
        r = img.get_rect(**{anchor: (x, y)})
        surf.blit(img, r)
        return r

    def draw(self):
        s = self.screen
        s.fill(C_BG)
        self.draw_room()
        self.draw_wall_stuff()
        self.draw_coffee()
        self.draw_server()
        # agents first, desks in front of their feet
        for a in sorted(self.agents, key=lambda a: a["desk"][1]):
            self._draw_agent_desk(a)
        # bugs
        for b in self.bugs:
            self._draw_bug(b)
        # player
        self._draw_player()
        self._draw_whip()
        # particles (clipped to office)
        self._draw_particles()
        # toasts on office
        self._draw_toasts()
        # HUD
        self.draw_panel()
        # win overlay
        if self.shipped:
            self.draw_ship_overlay()

    def draw_room(self):
        s = self.screen
        tile = 32
        for ty in range(TOPWALL, OFFICE_H, tile):
            for tx in range(0, OFFICE_W, tile):
                c = C_FLOOR_A if ((tx // tile + ty // tile) % 2 == 0) else C_FLOOR_B
                pygame.draw.rect(s, c, (tx, ty, tile, tile))
        # back wall
        pygame.draw.rect(s, C_WALL, (0, 0, OFFICE_W, TOPWALL))
        for x in range(0, OFFICE_W, 48):
            pygame.draw.rect(s, (34, 43, 66), (x, 0, 2, TOPWALL))
        pygame.draw.rect(s, (12, 17, 28), (0, TOPWALL - 6, OFFICE_W, 6))
        pygame.draw.rect(s, (42, 53, 80), (0, TOPWALL - 8, OFFICE_W, 2))
        # side + bottom walls
        pygame.draw.rect(s, (13, 19, 32), (0, TOPWALL, 16, OFFICE_H - TOPWALL))
        pygame.draw.rect(s, (13, 19, 32), (OFFICE_W - 16, TOPWALL, 16, OFFICE_H - TOPWALL))
        pygame.draw.rect(s, (13, 19, 32), (0, OFFICE_H - 16, OFFICE_W, 16))
        pygame.draw.rect(s, (36, 46, 70), (15, TOPWALL, 2, OFFICE_H - TOPWALL))
        pygame.draw.rect(s, (36, 46, 70), (OFFICE_W - 17, TOPWALL, 2, OFFICE_H - TOPWALL))
        pygame.draw.rect(s, (36, 46, 70), (0, OFFICE_H - 17, OFFICE_W, 2))
        # door mat
        pygame.draw.rect(s, (24, 34, 58), (444, OFFICE_H - 26, 72, 18))
        pygame.draw.rect(s, (43, 58, 94), (448, OFFICE_H - 23, 64, 12))

    def draw_wall_stuff(self):
        s = self.screen
        # HEAD ADMIN sign
        pygame.draw.rect(s, (23, 29, 47), (24, 14, 132, 38))
        pygame.draw.rect(s, C_GOLD, (24, 14, 132, 38), 1)
        self.text(s, "HEAD ADMIN", 90, 26, 12, C_GOLD, True, "center")
        self.text(s, "DEV CENTER / FLOOR 1", 90, 41, 8, C_MUTED, False, "center")

        # whiteboard with project, phase, live %
        p = self.project
        pct = min(100.0, p["progress"] / p["target"] * 100.0)
        x, y, w, h = 330, 10, 300, 52
        pygame.draw.rect(s, (11, 15, 25), (x - 4, y - 4, w + 8, h + 8))
        pygame.draw.rect(s, (232, 238, 247), (x, y, w, h))
        self.text(s, f"{p['name']} — {phase_name(pct)}", x + 10, y + 8, 11, (30, 42, 68), True)
        self.text(s, f"{int(pct)}%", x + w - 10, y + 8, 11, (30, 42, 68), True, "topright")
        pygame.draw.rect(s, (195, 205, 221), (x + 10, y + 26, w - 20, 9))
        fw = max(3, int((w - 20) * pct / 100))
        pygame.draw.rect(s, (59, 130, 246), (x + 10, y + 26, fw, 9))
        self.text(s, f"run {self.run} · {self.tasks_completed} tasks · {self.bugs_squashed} bugs",
                  x + 10, y + 39, 8, (91, 107, 132))

        # clock
        cx, cy, r = 876, 34, 17
        pygame.draw.rect(s, (11, 15, 25), (cx - r - 4, cy - r - 4, (r + 4) * 2, (r + 4) * 2))
        pygame.draw.circle(s, (232, 238, 247), (cx, cy), r)
        t = pygame.time.get_ticks() / 1000.0
        ma = t / 10.0 * math.tau - math.pi / 2
        pygame.draw.line(s, (30, 42, 68), (cx, cy), (cx + math.cos(ma) * 12, cy + math.sin(ma) * 12), 2)
        pygame.draw.circle(s, (30, 42, 68), (cx, cy), 2)

        self._draw_plant(907, 132)
        self._draw_plant(48, 594)
        self._draw_plant(908, 594)

    def _draw_plant(self, x, y):
        s = self.screen
        pygame.draw.rect(s, (0, 0, 0, 60), (x - 13, y + 1, 26, 5))
        pygame.draw.rect(s, (107, 67, 48), (x - 11, y - 10, 22, 13))
        pygame.draw.rect(s, (138, 90, 64), (x - 13, y - 14, 26, 5))
        pygame.draw.rect(s, (31, 107, 69), (x - 13, y - 26, 12, 9))
        pygame.draw.rect(s, (31, 107, 69), (x + 1, y - 26, 12, 9))
        pygame.draw.rect(s, (31, 107, 69), (x - 5, y - 34, 12, 12))
        pygame.draw.rect(s, (47, 143, 91), (x - 10, y - 24, 8, 5))
        pygame.draw.rect(s, (47, 143, 91), (x + 3, y - 30, 8, 6))

    def draw_coffee(self):
        s = self.screen
        t = self.vis_t
        pygame.draw.rect(s, (13, 18, 32), (18, 82, 120, 52))
        pygame.draw.rect(s, (58, 44, 34), (20, 84, 116, 44))
        pygame.draw.rect(s, (77, 58, 44), (20, 84, 116, 5))
        # machine
        pygame.draw.rect(s, (22, 29, 46), (30, 88, 42, 36))
        pygame.draw.rect(s, (57, 70, 95), (32, 90, 38, 30))
        pygame.draw.rect(s, (27, 36, 54), (36, 94, 30, 10))
        pygame.draw.rect(s, (232, 238, 247), (42, 108, 10, 12))
        led = (255, 94, 110) if int(t * 2) % 2 else (122, 42, 51)
        pygame.draw.rect(s, led, (65, 93, 3, 3))
        pygame.draw.rect(s, C_GREEN, (65, 99, 3, 3))
        # steam
        sw = int(math.sin(t * 3) * 2)
        pygame.draw.rect(s, (200, 208, 222), (45 + sw, 82, 2, 4))
        pygame.draw.rect(s, (200, 208, 222), (49 - sw, 79, 2, 4))
        # cups
        pygame.draw.rect(s, (232, 238, 247), (86, 110, 10, 4))
        pygame.draw.rect(s, (232, 238, 247), (88, 106, 10, 4))
        # label
        pygame.draw.rect(s, (14, 21, 36), (96, 86, 36, 14))
        self.text(s, "COFFEE", 114, 93, 8, C_GOLD, True, "center")

    def draw_server(self):
        s = self.screen
        x = 896
        pygame.draw.rect(s, (12, 17, 29), (x, 254, 46, 82))
        pygame.draw.rect(s, (26, 35, 56), (x + 3, 257, 40, 76))
        for i in range(6):
            y = 266 + i * 10
            pygame.draw.rect(s, (15, 22, 38), (x + 7, y, 32, 8))
            on = int(self.vis_t * (1.5 + i * 0.37) + i) % 2 == 0
            pygame.draw.rect(s, C_GREEN if on else (31, 58, 44), (x + 10, y + 3, 3, 3))
            on2 = int(self.vis_t * 3 + i) % 3 == 0
            pygame.draw.rect(s, C_GOLD if on2 else (42, 38, 26), (x + 16, y + 3, 3, 3))
            on3 = int(self.vis_t * 2.2 + i) % 3 != 0
            pygame.draw.rect(s, C_CYAN if on3 else (22, 40, 58), (x + 22, y + 3, 3, 3))

    def _char(self, x, y, color, skin, hair, scale=1.0, walking=False, walk_phase=0.0,
              blink=False, seated=False, typing_phase=0.0, happy=False):
        """Draw a simple blocky character with its feet at (x, y)."""
        s = self.screen
        x, y = int(x), int(y)
        step = math.sin(walk_phase) if walking else 0.0
        # shadow
        pygame.draw.rect(s, (8, 10, 16), (x - int(9 * scale), y - 2, int(18 * scale), 5))
        # legs
        l1 = max(0, step * 2 * scale)
        l2 = max(0, -step * 2 * scale)
        leg_h = int(8 * scale)
        leg_w = max(3, int(5 * scale))
        pygame.draw.rect(s, (26, 32, 48), (x - int(6 * scale), y - leg_h + int(l1), leg_w, leg_h - int(l1)))
        pygame.draw.rect(s, (26, 32, 48), (x + int(1 * scale), y - leg_h + int(l2), leg_w, leg_h - int(l2)))
        # body
        body_y = y - int(19 * scale)
        bw, bh = int(16 * scale), int(12 * scale)
        pygame.draw.rect(s, color, (x - bw // 2, body_y, bw, bh))
        hi = tuple(min(255, c + 60) for c in color)
        pygame.draw.rect(s, hi, (x - bw // 2, body_y, bw, max(2, int(2.5 * scale))))
        # hands
        if seated:
            hb = int(math.sin(typing_phase * 12) * 1.6) if True else 0
            hw, hh = max(3, int(6 * scale)), max(2, int(4 * scale))
            pygame.draw.rect(s, skin, (x - int(14 * scale), y - int(10 * scale) + hb, hw, hh))
            pygame.draw.rect(s, skin, (x + int(8 * scale), y - int(10 * scale) - hb, hw, hh))
        else:
            hw, hh = max(2, int(3 * scale)), max(3, int(4 * scale))
            pygame.draw.rect(s, skin, (x - int(11 * scale), body_y + int(5 * scale + step * 1.5), hw, hh))
            pygame.draw.rect(s, skin, (x + int(8 * scale), body_y + int(5 * scale - step * 1.5), hw, hh))
        # head
        head_y = body_y - int(14 * scale)
        hw2, hh2 = int(16 * scale), int(14 * scale)
        pygame.draw.rect(s, skin, (x - hw2 // 2, head_y, hw2, hh2))
        # hair cap
        pygame.draw.rect(s, hair, (x - hw2 // 2, head_y, hw2, max(2, int(5 * scale))))
        pygame.draw.rect(s, hair, (x - hw2 // 2, head_y, max(2, int(2.5 * scale)), int(9 * scale)))
        pygame.draw.rect(s, hair, (x + hw2 // 2 - max(2, int(2.5 * scale)), head_y, max(2, int(2.5 * scale)), int(9 * scale)))
        # eyes
        ey = head_y + int(7.5 * scale)
        if blink:
            pygame.draw.rect(s, (20, 24, 33), (x - int(5 * scale), ey + int(scale), max(2, int(3 * scale)), max(1, int(1.5 * scale))))
            pygame.draw.rect(s, (20, 24, 33), (x + int(2 * scale), ey + int(scale), max(2, int(3 * scale)), max(1, int(1.5 * scale))))
        else:
            pygame.draw.rect(s, (20, 24, 33), (x - int(5 * scale), ey, max(2, int(2 * scale)), int(3 * scale)))
            pygame.draw.rect(s, (20, 24, 33), (x + int(3 * scale), ey, max(2, int(2 * scale)), int(3 * scale)))
        # mouth
        mw = max(2, int((6 if happy else 4) * scale))
        pygame.draw.rect(s, (122, 58, 58), (x - mw // 2, head_y + int(11 * scale), mw, max(1, int(1.5 * scale))))

    def _draw_agent_desk(self, a):
        s = self.screen
        cx, cy = a["desk"]
        sel = self.selected == a["id"]
        t = self.vis_t

        if sel:
            glow = 0.55 + 0.35 * math.sin(t * 5)
            col = tuple(int(c * glow) for c in a["color"])
            pygame.draw.rect(s, col, (cx - 92, cy - 44, 184, 130), 2, border_radius=4)

        # subagents beside the desk
        for i, sub in enumerate(a["subs"]):
            sx = cx + (-116 if i == 0 else 116)
            sy = cy + 44
            bob = int(math.sin(t * 9 + i * 1.7 + a["seed"]) * 2)
            pygame.draw.ellipse(s, a["color"], (sx - 18, sy - 5, 36, 13), 1)
            self._char(sx, sy + bob, a["color"], a["skin"], a["hair"], 0.85,
                       walking=True, walk_phase=t * 12 + i * 2, blink=(t * 0.9 + a["seed"] + i) % 3.5 < 0.12)
            lp = max(0.0, 1.0 - sub["t"] / sub["life"])
            nw = self.font(9, True).size(sub["name"])[0] + 10
            pygame.draw.rect(s, (8, 12, 20), (sx - nw // 2, sy + 10, nw, 13))
            pygame.draw.rect(s, a["color"], (sx - nw // 2, sy + 10, nw, 1))
            self.text(s, sub["name"], sx, sy + 17, 9, (232, 237, 247), True, "center")
            pygame.draw.rect(s, (40, 50, 74), (sx - 12, sy + 26, 24, 4))
            pygame.draw.rect(s, a["color"], (sx - 12, sy + 26, max(1, int(24 * lp)), 4))

        # seated agent
        blink = (t * 0.8 + a["seed"]) % 4 < 0.12 or a["slack"] > 0
        self._char(cx, cy + 8, a["color"], a["skin"], a["hair"], 1.0,
                   blink=blink, seated=True, typing_phase=t + a["seed"])
        # espresso sparks
        if a["boost"] > 0:
            for i in range(3):
                ang = t * 4 + i * 2.1
                pygame.draw.rect(s, C_ORANGE, (int(cx + math.cos(ang) * 32), int(cy - 30 + math.sin(ang) * 6), 3, 3))

        # desk
        pygame.draw.rect(s, (0, 0, 0), (cx - 80, cy + 46, 160, 6))
        pygame.draw.rect(s, (42, 32, 25), (cx - 80, cy + 10, 160, 36))
        pygame.draw.rect(s, (60, 45, 35), (cx - 80, cy + 4, 160, 30))
        pygame.draw.rect(s, (88, 68, 52), (cx - 78, cy + 4, 156, 3))
        pygame.draw.rect(s, (70, 53, 40), (cx - 80, cy + 30, 160, 4))
        # keyboard
        pygame.draw.rect(s, (23, 30, 46), (cx - 24, cy + 14, 38, 9))
        for i in range(4):
            pygame.draw.rect(s, (43, 54, 80), (cx - 21 + i * 8, cy + 16, 5, 2))
        pygame.draw.rect(s, (43, 54, 80), (cx - 16, cy + 19, 22, 2))

        # monitor with live task progress
        mx, my = cx + 50, cy - 12
        pygame.draw.rect(s, (10, 14, 24), (mx - 24, my - 2, 48, 34))
        pygame.draw.rect(s, (35, 45, 68), (mx - 22, my, 44, 28))
        pygame.draw.rect(s, (11, 16, 28), (mx - 20, my + 2, 40, 24))
        p = a["task"]["done"] / a["task"]["work"] if a["task"] else 0.0
        p = clamp(p, 0.0, 1.0)
        for i in range(4):
            if i == 3 and int(t * 3 + a["seed"]) % 4 == 0:
                continue
            lw = 7 + ((i * 9 + int(a["seed"] * 3)) % 16)
            col = (110, 120, 145) if i % 2 else a["color"]
            pygame.draw.rect(s, col, (mx - 16, my + 5 + i * 4, int(lw * (0.35 + 0.65 * p)), 2))
        pygame.draw.rect(s, (40, 50, 74), (mx - 16, my + 22, 32, 3))
        pygame.draw.rect(s, a["color"], (mx - 16, my + 22, max(1, int(32 * p)), 3))
        # slackers: monitor sleeps with zZ, red label over the desk
        if a["slack"] > 0:
            pygame.draw.rect(s, (20, 10, 16), (mx - 20, my + 2, 40, 24))
            self.text(s, "z z", mx, my + 14, 11, C_RED, True, "center")
            if not sel:
                self.text(s, "SLACKING", cx, cy - 44, 9, C_RED, True, "center")
        pygame.draw.rect(s, (28, 36, 56), (mx - 5, my + 28, 10, 4))

        # name pill
        tag = a["name"] + (f"  Lv{a['level']}" if a["level"] > 1 else "")
        if a["subs"]:
            tag += f"  +{len(a['subs'])}"
        w = self.font(11, True).size(tag)[0] + 16
        pygame.draw.rect(s, (8, 12, 20), (cx - w // 2, cy + 52, w, 17))
        pygame.draw.rect(s, a["color"], (cx - w // 2, cy + 52, w, 1))
        pygame.draw.rect(s, a["color"], (cx - w // 2, cy + 68, w, 1))
        self.text(s, tag, cx, cy + 61, 11, C_TEXT, True, "center")
        pygame.draw.rect(s, (38, 46, 70), (cx - 38, cy + 74, 76, 5))
        pygame.draw.rect(s, a["color"], (cx - 38, cy + 74, max(1, int(76 * p)), 5))

        # boost timer bar
        if a["boost"] > 0:
            pygame.draw.rect(s, C_ORANGE, (cx - 38, cy + 81, max(1, int(76 * a["boost"] / 10)), 2))
        elif a["whip_boost"] > 0:
            pygame.draw.rect(s, C_GOLD, (cx - 38, cy + 81, max(1, int(76 * a["whip_boost"] / 8)), 2))

        # selected speech bubble
        if sel:
            txt = a["task"]["name"] if a["task"] else ""
            if a["slack"] > 0:
                txt = "SLACKING OFF — WHIP [F]!"
            elif a["boost"] > 0:
                txt = "BOOST " + txt
            elif a["whip_boost"] > 0:
                txt = "WHIPPED " + txt
            if len(txt) > 28:
                txt = txt[:27] + "..."
            bw = self.font(11, True).size(txt)[0] + 20
            by = cy - 60
            pygame.draw.rect(s, a["color"], (cx - bw // 2, by - 11, bw, 21))
            pygame.draw.rect(s, a["color"], (cx - 4, by + 10, 8, 4))
            pygame.draw.rect(s, a["color"], (cx - 2, by + 14, 4, 2))
            self.text(s, txt, cx, by, 11, (11, 15, 23), True, "center")

    def _draw_bug(self, b):
        s = self.screen
        t = self.vis_t
        x, y = int(b["x"]), int(b["y"])
        r = 21 + math.sin(t * 7 + b["seed"]) * 3
        pygame.draw.circle(s, (255, 60, 90), (x, y), int(r), 2)
        cols = [(255, 77, 94), (255, 45, 120), (255, 138, 61), (200, 30, 74)]
        flick = int(t * 14 + b["seed"]) % 3
        for i in range(6):
            sd = b["seed"] * 3 + i * 7.1
            ox = int(math.sin(int(t * 12 + i * 0.7) * 1.7 + sd) * 11) - 4
            oy = int(math.cos(int(t * 12 + i * 0.9) * 1.3 + sd) * 7) - 3
            w = 6 + ((i * 5 + int(sd)) % 10)
            h = 3 + ((i * 3 + int(sd)) % 6)
            pygame.draw.rect(s, cols[(i + flick) % len(cols)], (x + ox - w // 2, y + oy - h // 2, w, h))
        pygame.draw.rect(s, (26, 10, 18), (x - 7, y - 5, 14, 10))
        pygame.draw.rect(s, C_RED, (x - 5, y - 3, 3, 3))
        pygame.draw.rect(s, C_RED, (x + 2, y + 1, 3, 3))
        garbage = ["0x7F", "NaN", "ERR", "null"]
        self.text(s, garbage[int(t * 6 + b["seed"]) % len(garbage)], x - 22, y - 16, 8, (255, 130, 150), True, "center")
        self.text(s, "BUG!", x, y - 36, 10, (255, 107, 122), True, "center")
        rem = max(0.0, 1.0 - b["age"] / b["life"])
        pygame.draw.rect(s, (60, 30, 40), (x - 16, y + 26, 32, 4))
        pygame.draw.rect(s, C_RED, (x - 16, y + 26, max(1, int(32 * rem)), 4))

    def _draw_player(self):
        s = self.screen
        pl = self.player
        t = self.vis_t
        x, y = int(pl["x"]), int(pl["y"])
        # target marker
        if pl.get("target"):
            tx, ty = int(pl["target"][0]), int(pl["target"][1])
            r = int(5 + math.sin(t * 8) * 2)
            pygame.draw.rect(s, C_GOLD, (tx - r, ty - r, r * 2, r * 2), 2)
        # ring under feet
        pygame.draw.ellipse(s, C_GOLD, (x - 15, y - 4, 30, 11), 2)
        blink = (t * 0.8 + 1.3) % 4 < 0.12
        sc = 1.12
        self._char(x, y, C_GOLD, (242, 201, 160), (58, 42, 28), sc,
                   walking=pl["moving"], walk_phase=pl["walk"], blink=blink, happy=True)
        # crown
        top = y - int(33 * sc) - 3
        pygame.draw.rect(s, (253, 224, 71), (x - 9, top, 18, 6))
        pygame.draw.rect(s, (253, 224, 71), (x - 9, top - 6, 4, 7))
        pygame.draw.rect(s, (253, 224, 71), (x - 2, top - 7, 4, 8))
        pygame.draw.rect(s, (253, 224, 71), (x + 5, top - 6, 4, 7))
        pygame.draw.rect(s, (239, 68, 68), (x - 2, top + 2, 4, 3))
        # label
        lw = self.font(9, True).size("HEAD ADMIN")[0] + 12
        ly = top - 22
        pygame.draw.rect(s, (8, 12, 20), (x - lw // 2, ly, lw, 14))
        pygame.draw.rect(s, C_GOLD, (x - lw // 2, ly, lw, 1))
        pygame.draw.rect(s, C_GOLD, (x - lw // 2, ly + 13, lw, 1))
        self.text(s, "HEAD ADMIN", x, ly + 7, 9, (253, 224, 71), True, "center")

    def _draw_whip(self):
        if self.whip_t <= 0 or not self.whip_to:
            return
        s = self.screen
        pl = self.player
        k = 1.0 - self.whip_t / 0.24          # 0 -> 1 over the swing
        x0, y0 = pl["x"] + 10 * pl.get("facing", 1), pl["y"] - 16
        x1, y1 = self.whip_to
        # whip extends out then snaps back
        ext = k * 2 if k < 0.5 else (1 - k) * 2
        tx = x0 + (x1 - x0) * ext
        ty = y0 + (y1 - y0) * ext
        midx, midy = (x0 + tx) / 2, (y0 + ty) / 2 - 18 * math.sin(math.pi * ext)
        pts = []
        for i in range(9):
            t = i / 8
            px = (1 - t) ** 2 * x0 + 2 * (1 - t) * t * midx + t ** 2 * tx
            py = (1 - t) ** 2 * y0 + 2 * (1 - t) * t * midy + t ** 2 * ty
            pts.append((px, py))
        col = C_GOLD if self.whip_hit else (235, 235, 245)
        pygame.draw.lines(s, (60, 45, 20), False, [(int(a), int(b)) for a, b in pts], 4)
        pygame.draw.lines(s, col, False, [(int(a), int(b)) for a, b in pts], 2)
        if ext > 0.7:
            # crack flash at the tip
            r = int(7 + 5 * ext)
            for i in range(6):
                ang = i * math.pi / 3 + self.vis_t * 9
                pygame.draw.line(s, C_GOLD, (int(tx), int(ty)),
                                 (int(tx + math.cos(ang) * r), int(ty + math.sin(ang) * r)), 2)
            if self.whip_hit:
                self.text(s, "CRACK!", int(tx), int(ty) - 18, 12, C_GOLD, True, "center")

    def _draw_particles(self):
        s = self.screen
        for p in self.particles:
            al = max(0.0, p["life"] / p["max"])
            if "text" in p:
                self.text(s, p["text"], int(p["x"]), int(p["y"]), p.get("size", 12), p["color"], True, "center")
            elif p.get("confetti"):
                c = p["color"]
                pygame.draw.rect(s, tuple(int(v * (0.4 + 0.6 * al)) for v in c),
                                 (int(p["x"]), int(p["y"]), int(p["size"]), int(p["size"] * 0.6)))
            else:
                c = tuple(int(v * (0.4 + 0.6 * al)) for v in p["color"])
                sz = int(p["size"])
                pygame.draw.rect(s, c, (int(p["x"] - sz / 2), int(p["y"] - sz / 2), sz, sz))

    def _draw_toasts(self):
        s = self.screen
        y = OFFICE_H - 26
        for text, color, ttl in reversed(self.toasts):
            w = self.font(12, True).size(text)[0] + 22
            w = min(w, 520)
            x = 18
            pygame.draw.rect(s, (11, 16, 27), (x, y - 18, w, 24))
            pygame.draw.rect(s, color, (x, y - 18, 3, 24))
            self.text(s, text[:70], x + 11, y - 6, 12, C_TEXT, True, "midleft")
            y -= 28

    # ---------- panel ----------
    def draw_panel(self):
        s = self.screen
        x0 = OFFICE_W
        pygame.draw.rect(s, C_PANEL, (x0, 0, PANEL_W, WIN_H))
        pygame.draw.line(s, C_BORDER, (x0, 0), (x0, WIN_H))
        self.text(s, "AGENT OFFICE", x0 + 16, 14, 20, C_TEXT, True)
        self.text(s, "Head Admin Dev Center", x0 + 16, 38, 11, C_MUTED)

        # --- build progress card ---
        p = self.project
        pct = min(100.0, p["progress"] / p["target"] * 100.0)
        cy = 60
        self._card(x0 + 12, cy, PANEL_W - 24, 92)
        self.text(s, "BUILD PROGRESS", x0 + 24, cy + 10, 10, C_MUTED, True)
        self.text(s, phase_name(pct), x0 + PANEL_W - 24, cy + 10, 11, C_CYAN, True, "topright")
        bx, by, bw, bh = x0 + 24, cy + 30, PANEL_W - 48, 16
        pygame.draw.rect(s, (12, 17, 32), (bx, by, bw, bh), border_radius=4)
        if pct > 0:
            pygame.draw.rect(s, C_CYAN, (bx + 2, by + 2, max(2, int((bw - 4) * pct / 100)), bh - 4), border_radius=2)
        self.text(s, f"{pct:.0f}%", bx, by + bh + 6, 17, C_TEXT, True)
        self.text(s, f"{int(p['progress'])} / {p['target']} pts   ·   {p['name']}   ·   run {self.run}",
                  bx + bw, by + bh + 14, 10, C_MUTED, False, "topright")

        # --- stats card ---
        cy = 160
        self._card(x0 + 12, cy, PANEL_W - 24, 96)
        self.text(s, "STATS", x0 + 24, cy + 10, 10, C_MUTED, True)
        cells = [
            ("TIME", fmt_time(self.time)),
            ("TASKS DONE", str(self.tasks_completed)),
            ("BUGS SQUASHED", str(self.bugs_squashed)),
            ("TEAM LEVELS", str(sum(a["level"] for a in self.agents))),
        ]
        cw, ch = (PANEL_W - 24 - 24 - 8) // 2, 32
        for i, (label, val) in enumerate(cells):
            cx = x0 + 24 + (i % 2) * (cw + 8)
            yy = cy + 28 + (i // 2) * (ch + 6)
            pygame.draw.rect(s, (14, 20, 36), (cx, yy, cw, ch))
            self.text(s, val, cx + 8, yy + 4, 15, C_TEXT, True)
            self.text(s, label, cx + 8, yy + 20, 8, C_MUTED, True)

        # --- selected agent card ---
        cy = 264
        self._card(x0 + 12, cy, PANEL_W - 24, 300)
        a = self.selected_agent()
        if not a:
            self.text(s, "SELECTED AGENT", x0 + 24, cy + 10, 10, C_MUTED, True)
            lines = [
                "Walk up to a desk (or click one)",
                "to inspect an agent.",
                "",
                "E  /  click button  — Coffee Boost",
                "Q  /  click button  — Spawn helper",
                "F / SPACE / right-click — Whip",
                "",
                "Red bugs on the floor: walk into",
                "them to squash for +12 build pts.",
                "Slacking agents (z z): whip them",
                "back to work, +50% for 8s.",
            ]
            for i, ln in enumerate(lines):
                self.text(s, ln, x0 + 24, cy + 38 + i * 20, 12, C_MUTED if ln else C_MUTED)
            return

        self.text(s, "SELECTED AGENT", x0 + 24, cy + 10, 10, C_MUTED, True)
        pygame.draw.rect(s, a["color"], (x0 + 24, cy + 30, 14, 14))
        self.text(s, a["name"], x0 + 46, cy + 28, 16, C_TEXT, True)
        self.text(s, a["role"], x0 + 46, cy + 48, 11, C_MUTED)
        lv = f"Lv {a['level']}"
        lw = self.font(11, True).size(lv)[0] + 16
        pygame.draw.rect(s, (27, 39, 64), (x0 + PANEL_W - 24 - lw, cy + 28, lw, 20), border_radius=9)
        self.text(s, lv, x0 + PANEL_W - 24 - lw // 2, cy + 38, 11, C_GOLD, True, "center")

        ty = cy + 70
        if a["slack"] > 0:
            status = "SLACKING — WHIP THEM [F]!"
        elif a["boost"] > 0 or a["whip_boost"] > 0:
            status = "MOTIVATED"
        else:
            status = "WORKING"
        scol = C_RED if a["slack"] > 0 else (C_ORANGE if (a["boost"] > 0 or a["whip_boost"] > 0) else C_MUTED)
        self.text(s, f"TASK  ·  {status}", x0 + 24, ty, 9, scol, True)
        self.text(s, a["task"]["name"], x0 + 24, ty + 14, 12, C_TEXT, True)
        tp = clamp(a["task"]["done"] / a["task"]["work"], 0.0, 1.0)
        tx, tw = x0 + 24, PANEL_W - 48
        pygame.draw.rect(s, (12, 17, 32), (tx, ty + 34, tw, 7), border_radius=3)
        pygame.draw.rect(s, a["color"], (tx, ty + 34, max(2, int(tw * tp)), 7), border_radius=3)

        sy = cy + 128
        stats = [
            ("SPEED MULT", f"x{self.speed_mult(a):.2f}"),
            ("TASKS DONE", str(a["tasks_done"])),
            ("BOOST", f"{a['boost']:.1f}s" if a["boost"] > 0 else "ready" if a["boost_cd"] <= 0 else f"cd {a['boost_cd']:.1f}s"),
            ("HELPERS", f"{len(a['subs'])}/2"),
        ]
        cw = (PANEL_W - 48 - 18) // 4
        for i, (label, val) in enumerate(stats):
            cx = x0 + 24 + i * (cw + 6)
            pygame.draw.rect(s, (14, 20, 36), (cx, sy, cw, 40))
            col = C_ORANGE if (label == "BOOST" and a["boost"] > 0) else C_TEXT
            self.text(s, val, cx + cw // 2, sy + 14, 12, col, True, "center")
            self.text(s, label, cx + cw // 2, sy + 30, 7, C_MUTED, True, "center")

        # helper timers
        hy = sy + 50
        if a["subs"]:
            for sub in a["subs"]:
                self.text(s, f"{sub['name']}  —  {max(0.0, sub['life'] - sub['t']):.1f}s left",
                          x0 + 24, hy, 11, a["color"], True)
                hy += 16
        else:
            self.text(s, "Helpers add +45% speed each for 15s (max 2).", x0 + 24, hy, 10, C_MUTED)

        # buttons
        by = cy + 250
        self.boost_btn = pygame.Rect(x0 + 24, by, (PANEL_W - 48 - 8) // 2, 34)
        self.sub_btn = pygame.Rect(x0 + 24 + self.boost_btn.w + 8, by, self.boost_btn.w, 34)
        self._button(self.boost_btn, "COFFEE BOOST [E]", C_ORANGE, enabled=a["boost_cd"] <= 0 and not self.shipped)
        self._button(self.sub_btn, "SPAWN HELPER [Q]", a["color"], enabled=a["sub_cd"] <= 0 and len(a["subs"]) < 2 and not self.shipped)

        # hints
        y = 570
        self.text(s, "WASD / ARROWS  move    ·    CLICK  walk",
                  x0 + 16, y, 10, C_MUTED)
        self.text(s, "Walk near or click an agent to select",
                  x0 + 16, y + 16, 10, C_MUTED)
        self.text(s, "F / SPACE / right-click  —  swing whip",
                  x0 + 16, y + 32, 10, C_MUTED)
        self.text(s, "Whip slacking agents back to work",
                  x0 + 16, y + 48, 10, C_MUTED)

    def _card(self, x, y, w, h):
        pygame.draw.rect(self.screen, C_CARD, (x, y, w, h), border_radius=8)
        pygame.draw.rect(self.screen, C_BORDER, (x, y, w, h), 1, border_radius=8)

    def _button(self, rect, label, color, enabled=True):
        s = self.screen
        bg = (26, 36, 58) if enabled else (18, 24, 40)
        pygame.draw.rect(s, bg, rect, border_radius=7)
        pygame.draw.rect(s, color if enabled else (50, 60, 86), rect, 1, border_radius=7)
        self.text(s, label, rect.centerx, rect.centery, 10,
                  C_TEXT if enabled else (90, 100, 125), True, "center")

    # ---------- win screen ----------
    def draw_ship_overlay(self):
        s = self.screen
        ov = pygame.Surface((OFFICE_W, OFFICE_H), pygame.SRCALPHA)
        ov.fill((5, 8, 14, 190))
        s.blit(ov, (0, 0))
        cw, ch = 520, 360
        cx, cy = (OFFICE_W - cw) // 2, (OFFICE_H - ch) // 2
        pygame.draw.rect(s, (17, 24, 41), (cx, cy, cw, ch), border_radius=14)
        pygame.draw.rect(s, (43, 58, 92), (cx, cy, cw, ch), 2, border_radius=14)
        self.text(s, f"{self.project['name']} — SHIPPED!", OFFICE_W // 2, cy + 34, 24, C_GOLD, True, "center")
        self.text(s, f"Run {self.run}  ·  Head Admin Dev Center", OFFICE_W // 2, cy + 66, 12, C_MUTED, False, "center")
        stats = [
            ("BUILD TIME", fmt_time(self.project["time"])),
            ("TASKS DONE", str(self.tasks_completed)),
            ("BUGS SQUASHED", str(self.bugs_squashed)),
            ("TEAM LEVELS", str(sum(a["level"] for a in self.agents))),
        ]
        for i, (label, val) in enumerate(stats):
            sx = cx + 32 + (i % 2) * (cw // 2 - 16)
            sy = cy + 100 + (i // 2) * 74
            pygame.draw.rect(s, (13, 19, 34), (sx, sy, cw // 2 - 48, 60), border_radius=8)
            self.text(s, val, sx + (cw // 2 - 48) // 2, sy + 24, 22, C_GOLD, True, "center")
            self.text(s, label, sx + (cw // 2 - 48) // 2, sy + 46, 9, C_MUTED, True, "center")
        self.new_btn = pygame.Rect(cx + cw // 2 - 140, cy + ch - 76, 280, 42)
        pygame.draw.rect(s, (38, 64, 110), self.new_btn, border_radius=9)
        pygame.draw.rect(s, C_CYAN, self.new_btn, 2, border_radius=9)
        self.text(s, "START NEW PROJECT  [ENTER]", self.new_btn.centerx, self.new_btn.centery, 13, C_TEXT, True, "center")
        self.text(s, "Agent levels are kept.", OFFICE_W // 2, cy + ch - 18, 10, C_MUTED, False, "center")

    # ---------- loop ----------
    def run_loop(self, max_frames=None):
        frame = 0
        running = True
        while running:
            dt = min(0.05, self.clock.tick(FPS) / 1000.0)
            for ev in pygame.event.get():
                if ev.type == pygame.QUIT:
                    running = False
                else:
                    self.handle_event(ev)
            self.update(dt)
            self.draw()
            pygame.display.flip()
            frame += 1
            if max_frames is not None and frame >= max_frames:
                running = False


def main():
    pygame.init()
    pygame.display.set_caption("Agent Office — Head Admin Dev Center")
    screen = pygame.display.set_mode((WIN_W, WIN_H))
    Game(screen).run_loop()
    pygame.quit()


if __name__ == "__main__":
    main()
