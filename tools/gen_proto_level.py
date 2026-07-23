#!/usr/bin/env python3
"""Generates Content/Levels/proto.mdscene — the roguelike world-run prototype.

ONE-SHOT BOOTSTRAP: re-running this OVERWRITES the scene file. Once the world is
being edited in the in-game editor (MONODREAMS_EDITOR=1 + Save), the .mdscene is
the source of truth and this script is only the original design-intent record.

ONE OPEN WORLD (~6400px wide, free to explore, follow camera): spawn at the LEFT
edge, exit at the RIGHT edge, the WORLD BOSS at the center guarding a gate that
only opens when it dies. Terrain is jump/wall-jump platforming (no hook): ground
stretches broken by thorn pits, platform chains (rises <= 100px), two tower
climbs with high-value chest perches. The scene authors CANDIDATE chest spots
(18 — the runtime deals 3 high / 5 medium / 10 low across them semi-randomly)
and ENEMY SPAWN POINTS (7 walkers, 5 flyers, 3 lungers + the boss); live chests,
items, and enemies are runtime state, re-dealt every run.

Scene schema: MonoDreams native v3. All quads are the white content pixel
(Textures/pixel, 4x4) tinted per entity; transforms are CENTERED. Camera zoom 1.
"""
import base64
import json
import os

# Palette (keep in sync with Gmtk2026.Core/Gameplay/Palette.cs)
SOLID = [96, 112, 144, 255]
THORN = [198, 60, 74, 255]
GATE = [168, 118, 186, 255]
GOAL = [101, 184, 131, 210]  # premultiplied (straight-alpha renders near-additive)
SPAWN = [40, 40, 40, 40]     # premultiplied
CHEST_SPOT = [150, 152, 164, 255]   # retinted by tier at runtime
ENEMY_SPOT = [30, 32, 40, 60]       # faint marker; live enemies are runtime entities

SOLID_L, HAZARD_L, GOAL_L, ENEMY_L, ENEMYSOLID_L = 0, 1, 2, 3, 4

entities = []


def num(v):
    f = float(v)
    return int(f) if f.is_integer() else round(f, 3)


def vec(x, y):
    return [num(x), num(y)]


def transform(cx, cy):
    return {"position": vec(cx, cy), "rotation": 0, "scale": [1, 1], "origin": [0, 0]}


def sprite(w, h, color, depth):
    # SpriteInfoDto.Color is byte[] — System.Text.Json reads/writes byte[] as a BASE64 STRING.
    return {
        "assetKey": "Textures/pixel",
        "source": [0, 0, 4, 4],
        "size": vec(w, h),
        "color": base64.b64encode(bytes(color)).decode("ascii"),
        "origin": [2, 2],
        "offset": [0, 0],
        "target": 0,  # RenderTargetID.Main
        "layerDepth": depth,
        "ySortOffset": 0,
        "ySortDepthBias": 0,
    }


def collider(w, h, layers, passive=True):
    return {"size": vec(w, h), "activeLayers": layers, "passive": passive, "enabled": True}


def add(components):
    entities.append({"id": len(entities), "components": dict(sorted(components.items()))})


def solid(name, x0, top, w, h):
    cx, cy = x0 + w / 2, top + h / 2
    add({
        "core.EntityInfo": {"type": "Solid", "name": name},
        "core.Transform": transform(cx, cy),
        "core.BoxCollider": collider(w, h, [SOLID_L, ENEMYSOLID_L]),
        "core.SpriteInfo": sprite(w, h, SOLID, 0.45),
    })


def thorn(name, x0, top, w, h, inset=8):
    cx, cy = x0 + w / 2, top + h / 2
    add({
        "core.EntityInfo": {"type": "Thorn", "name": name},
        "core.Transform": transform(cx, cy),
        "core.BoxCollider": collider(max(4, w - inset), max(4, h - inset), [HAZARD_L]),
        "core.SpriteInfo": sprite(w, h, THORN, 0.5),
        "gmtk.Hazard": {},
    })


def thorn_pit(name, x0, w):
    """A pit: thorns resting on a thin solid slab flush with y=0, so an invulnerable fall LANDS
    (and gets pricked out on grace expiry) instead of dropping out of the world."""
    solid(f"{name}Slab", x0, -16, w, 16)
    thorn(name, x0 + 4, -46, w - 8, 30, inset=6)


def gate(name, x0, top, w, h):
    """The boss gate: a solid wall that opens (collider disabled, dimmed) when the boss dies."""
    cx, cy = x0 + w / 2, top + h / 2
    add({
        "core.EntityInfo": {"type": "BossGate", "name": name},
        "core.Transform": transform(cx, cy),
        "core.BoxCollider": collider(w, h, [SOLID_L, ENEMYSOLID_L]),
        "core.SpriteInfo": sprite(w, h, GATE, 0.6),
        "gmtk.Gate": {},
    })


def chest_spot(name, x, surface_top):
    """A chest CANDIDATE resting on a surface; the runtime deals tiers across these."""
    add({
        "core.EntityInfo": {"type": "ChestSpot", "name": name},
        "core.Transform": transform(x, surface_top - 11),
        "core.SpriteInfo": sprite(26, 22, CHEST_SPOT, 0.55),
        "gmtk.ChestSpawn": {},
    })


def enemy_spawn(name, x, y, kind):
    add({
        "core.EntityInfo": {"type": "EnemySpawn", "name": name},
        "core.Transform": transform(x, y),
        "core.SpriteInfo": sprite(18, 18, ENEMY_SPOT, 0.3),
        "gmtk.EnemySpawn": {"kind": kind},
    })


def spawn(x, y):
    add({
        "core.EntityInfo": {"type": "PlayerSpawn", "name": "Spawn"},
        "core.Transform": transform(x, y),
        "core.SpriteInfo": sprite(26, 36, SPAWN, 0.3),
        "gmtk.PlayerSpawn": {},
    })


def goal(name, cx, cy, w, h):
    add({
        "core.EntityInfo": {"type": "Exit", "name": name},
        "core.Transform": transform(cx, cy),
        "core.BoxCollider": collider(w, h, [GOAL_L]),
        "core.SpriteInfo": sprite(w, h, GOAL, 0.4),
        "gmtk.Goal": {},
    })


def camera(x, y, zoom=1):
    add({
        "core.Camera": {"zoom": zoom},
        "core.EntityInfo": {"type": "Camera"},
        "core.Transform": transform(x, y),
    })


# ══ Shell + ground stretches (each stretch ONE solid — no walk seams; pits break them) ═
solid("LeftWall", 0, -800, 32, 800)
solid("Ground1", 32, -64, 868, 64)               # 32..900
thorn_pit("Pit1", 900, 160)
solid("Ground2", 1060, -64, 840, 64)             # 1060..1900
thorn_pit("Pit2", 1900, 180)
solid("Ground3", 2080, -64, 2320, 64)            # 2080..4400 — runs under the arena AND the gate
thorn_pit("Pit3", 4400, 200)
solid("Pit3Stone", 4470, -140, 60, 24)           # stepping stone across the wide pit
solid("Ground4", 4600, -64, 700, 64)             # 4600..5300
thorn_pit("Pit4", 5300, 160)
solid("Ground5", 5460, -64, 908, 64)             # 5460..6368
solid("RightWall", 6368, -800, 32, 800)

# ══ Left region: platform chains + the first tower (rises <= 100) ═════════════
solid("PlatA1", 500, -160, 140, 24)
solid("PlatA2", 700, -260, 140, 24)
solid("PlatB1", 1150, -180, 150, 24)
solid("PlatB2", 1400, -280, 150, 24)
solid("PlatB3", 1650, -380, 150, 24)
solid("PlatB4", 1420, -480, 140, 24)             # zig-zag up
solid("PlatB5", 1650, -580, 140, 24)             # tower top — a high chest lives here

# ══ Center: approach + the BOSS ARENA (gate on its right side) ════════════════
solid("PlatC1", 2200, -200, 150, 24)
solid("PlatC2", 2450, -320, 150, 24)
solid("ArenaPillarL", 2950, -160, 60, 96)        # low cover inside the arena
solid("ArenaPillarR", 3400, -160, 60, 96)
gate("BossGate", 3560, -800, 40, 736)            # stands while the boss lives

# ══ Right region: more chains + the exit tower ════════════════════════════════
solid("PlatD1", 3800, -180, 150, 24)
solid("PlatD2", 4050, -300, 150, 24)
solid("PlatE1", 4800, -200, 150, 24)
solid("PlatE2", 5050, -300, 150, 24)
solid("PlatF1", 5600, -180, 150, 24)
solid("PlatF2", 5850, -280, 150, 24)
solid("PlatF3", 6100, -380, 150, 24)             # high chest by the exit

# ══ Chest candidate spots (18 — the runtime deals 3H/5M/10L across them) ══════
chest_spot("Spot01", 350, -64)
chest_spot("Spot02", 760, -260)
chest_spot("Spot03", 1180, -180)
chest_spot("Spot04", 1460, -280)
chest_spot("Spot05", 1710, -580)   # tower top
chest_spot("Spot06", 1550, -64)
chest_spot("Spot07", 2150, -64)
chest_spot("Spot08", 2260, -200)
chest_spot("Spot09", 2510, -320)
chest_spot("Spot10", 2900, -64)    # inside the arena
chest_spot("Spot11", 3480, -64)    # arena, by the gate
chest_spot("Spot12", 3700, -64)    # just past the gate
chest_spot("Spot13", 3860, -180)
chest_spot("Spot14", 4110, -300)
chest_spot("Spot15", 4900, -64)
chest_spot("Spot16", 4860, -200)
chest_spot("Spot17", 5910, -280)
chest_spot("Spot18", 6160, -380)   # high, by the exit

# ══ Enemy spawn points (7 walkers, 5 flyers, 3 lungers + the world boss) ══════
enemy_spawn("Walk1", 600, -78, "walker")
enemy_spawn("Walk2", 1300, -78, "walker")
enemy_spawn("Walk3", 1750, -78, "walker")
enemy_spawn("Walk4", 2400, -78, "walker")
enemy_spawn("Walk5", 3900, -78, "walker")
enemy_spawn("Walk6", 4800, -78, "walker")
enemy_spawn("Walk7", 5700, -78, "walker")
enemy_spawn("Fly1", 980, -360, "flyer")
enemy_spawn("Fly2", 1550, -520, "flyer")
enemy_spawn("Fly3", 2650, -420, "flyer")
enemy_spawn("Fly4", 4500, -380, "flyer")
enemy_spawn("Fly5", 5850, -460, "flyer")
enemy_spawn("Lunge1", 2700, -79, "lunger")       # guards the arena approach
enemy_spawn("Lunge2", 4250, -79, "lunger")       # behind the gate
enemy_spawn("Lunge3", 6000, -79, "lunger")       # by the exit
enemy_spawn("WorldBoss", 3200, -92, "boss")      # the arena's center

# ══ Edges: spawn (left) and exit (right) ══════════════════════════════════════
spawn(120, -100)
goal("WorldExit", 6290, -184, 80, 240)
camera(120, -100, zoom=1)

scene = {
    "version": 3,
    "layers": [
        {"name": "Cursor", "depth": [1, 1], "ySorted": False},
        {"name": "Sprites", "depth": [0.5, 0.5], "ySorted": False},
        {"name": "Background", "depth": [0, 0], "ySorted": False},
    ],
    "sources": [],
    "entities": entities,
}

target = os.path.join(os.path.dirname(__file__), "..", "Gmtk2026.Core", "Content", "Levels", "proto.mdscene")
with open(target, "w") as f:
    json.dump(scene, f, indent=2)
    f.write("\n")
print(f"wrote {os.path.normpath(target)}: {len(entities)} entities")
