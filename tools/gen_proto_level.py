#!/usr/bin/env python3
"""Generates Content/Levels/proto.mdscene — the ADVE cycle arena.

ONE-SHOT BOOTSTRAP: re-running this OVERWRITES the scene file. Once the world is
being edited in the in-game editor (MONODREAMS_EDITOR=1 + Save), the .mdscene is
the source of truth and this script is only the original design-intent record.

THE ARENA (no left-to-right progression any more — the countdown cycle is the
game). A single bounded room, ~240x100 cells of 8px, read as ONE space: a floor,
a ceiling, and 10 staggered platform tiers you circulate through while the clock
runs down. Every tier OVERLAPS its neighbours horizontally, so any platform can
be climbed to from the one below without a diagonal that physics can't make.

Fit rules (the player is 8x18; both enemies are 8x14):
  - tiers sit 9 cells apart and platforms are 2 thick  -> 7 cells (56px) of
    clearance under every platform: everything passes with room to spare
  - same-tier gaps are <= 12 cells (96px), inside the 112px horizontal reach
  - nothing is 1 cell wide; every opening is at least 6 cells across

Terrain = 8px cells (egordorichev's adve pack, Content/Art/Terrain/Adve.png)
painted into ONE indexed layer. Autotile rules come from GameplayLayers.BlockRules
(mirrored below in block_rules()).
"""
import base64
import json
import os

CELL = 8
SOLID_L, HAZARD_L, GOAL_L, ENEMY_L, ENEMYSOLID_L = 0, 1, 2, 3, 4

ADVE = "file:Art/Terrain/Adve.png"
DIRT, MOSS, STONE, DARK, SNOW, COPPER, LAVA, WATER = 1, 2, 3, 4, 5, 6, 7, 8
BASES = {DIRT: (1, 1), MOSS: (1, 8), STONE: (9, 1), DARK: (9, 8), SNOW: (1, 15), COPPER: (9, 15)}

SLICES = {
    "sprig-a": (8, 0, 8, 8), "sprig-b": (16, 0, 8, 8), "pebbles": (32, 0, 8, 8),
    "mushroom-red": (40, 0, 8, 8), "fence": (72, 0, 32, 8), "flower-white": (24, 56, 8, 8),
    "candy-cane": (16, 112, 8, 8), "pine-tree": (24, 112, 8, 8), "beam": (136, 16, 40, 16),
    "rope-fall": (168, 32, 8, 24), "lava-fall": (184, 24, 8, 40), "pot": (168, 64, 8, 8),
    "coin": (176, 64, 8, 8), "ladder": (136, 96, 8, 24), "shackle": (144, 96, 8, 8),
    "torch": (152, 96, 8, 8), "sign": (160, 96, 8, 8), "debris": (152, 104, 24, 16),
}

SPAWN_COLOR = [40, 40, 40, 40]
CHEST_COLOR = [150, 152, 164, 255]
ENEMY_COLOR = [30, 32, 40, 60]

# ---- arena frame ------------------------------------------------------------
W0, W1 = 0, 239          # inner span, cells
FLOOR_Y = 0              # floor SURFACE row
CEIL_Y = -92             # ceiling underside row (cells CEIL_Y-3..CEIL_Y are solid)
TIERS = [-9 - 9 * i for i in range(9)]   # -9 .. -81, 9 cells apart

entities = []
cells = {}


def block_rules(cx, cy):
    """Mirror of GameplayLayers.BlockRules — one adve 5x5 block frame at (cx,cy)."""
    c = lambda dc, dr: f"{cx + dc},{cy + dr}"
    return (f"0:{c(0,0)} 1:{c(0,4)} 2:{c(0,0)} 3:{c(0,4)} 4:{c(0,0)} "
            f"5:{c(0,1)}|{c(0,2)}|{c(0,3)} 6:{c(0,0)} 7:{c(0,1)}|{c(0,2)}|{c(0,3)} "
            f"8:{c(4,0)} 9:{c(4,4)} 10:{c(1,0)}|{c(2,0)}|{c(3,0)} "
            f"11:{c(1,4)}|{c(2,4)}|{c(3,4)} 12:{c(4,0)} 13:{c(4,1)}|{c(4,2)}|{c(4,3)} "
            f"14:{c(1,0)}|{c(2,0)}|{c(3,0)} "
            f"15:{c(1,1)}|{c(2,1)}|{c(3,1)}|{c(1,2)}|{c(2,2)}|{c(3,2)}|{c(1,3)}|{c(2,3)}|{c(3,3)}")


def num(v):
    f = float(v)
    return int(f) if f.is_integer() else round(f, 3)


def vec(x, y):
    return [num(x), num(y)]


def b64(color):
    return base64.b64encode(bytes(color)).decode("ascii")


def transform(cx, cy):
    return {"position": vec(cx, cy), "rotation": 0, "scale": [1, 1], "origin": [0, 0]}


def quad(w, h, color, depth):
    return {"assetKey": "Textures/pixel", "source": [0, 0, 4, 4], "size": vec(w, h),
            "color": b64(color), "origin": [2, 2], "offset": [0, 0], "target": 0,
            "layerDepth": depth, "ySortOffset": 0, "ySortDepthBias": 0}


def add(components, parent=None):
    entry = {"components": dict(sorted(components.items()))}
    if parent is None:
        entry["id"] = len(entities)
    else:
        entry["parent"] = parent
    entities.append({k: entry[k] for k in ("id", "parent", "components") if k in entry})
    return len(entities) - 1


def layer(name, order, extra=None):
    components = {
        "core.EntityInfo": {"type": "Layer", "name": name},
        "core.Transform": transform(0, 0),
        "core.SceneLayer": {"order": order, "visible": True, "locked": False, "screenSpace": False},
    }
    if extra:
        components.update(extra)
    return add(components)


def fill(x0, x1, y0, y1, v):
    for x in range(x0, x1 + 1):
        for y in range(y0, y1 + 1):
            cells[(x, y)] = v


def row(x0, x1, y, v):
    fill(x0, x1, y, y, v)


def prop(name, cx, cy):
    sx, sy, w, h = SLICES[name]
    return {
        "core.EntityInfo": {"type": "Prop", "name": name},
        "core.SpriteInfo": {"assetKey": f"{ADVE}#{name}", "source": [sx, sy, w, h], "size": [w, h],
                            "color": "/////w==", "origin": [0, 0], "offset": [0, 0], "target": 0,
                            "layerDepth": 0.375, "ySortOffset": 0, "ySortDepthBias": 0},
        "core.Transform": transform(cx * CELL, cy * CELL),
    }


def chest_spot(name, cx, surface):
    add({"core.EntityInfo": {"type": "ChestSpot", "name": name},
         "core.Transform": transform(cx * CELL + 4, surface * CELL - 11),
         "core.SpriteInfo": quad(26, 22, CHEST_COLOR, 0.55),
         "gmtk.ChestSpawn": {}})


ENEMY_HALF = {"skeleton": 7, "skull": 7}  # half the body collider (EnemySprites.Collider)


def enemy_on(name, cx, surface, kind):
    """A grounded enemy standing on the surface row `surface`."""
    add({"core.EntityInfo": {"type": "EnemySpawn", "name": name},
         "core.Transform": transform(cx * CELL + 4, surface * CELL - ENEMY_HALF[kind]),
         "core.SpriteInfo": quad(18, 18, ENEMY_COLOR, 0.3),
         "gmtk.EnemySpawn": {"kind": kind}})


def enemy_at(name, cx, cy, kind):
    """An airborne enemy (the flying skull)."""
    add({"core.EntityInfo": {"type": "EnemySpawn", "name": name},
         "core.Transform": transform(cx * CELL + 4, cy * CELL + ENEMY_HALF[kind]),
         "core.SpriteInfo": quad(18, 18, ENEMY_COLOR, 0.3),
         "gmtk.EnemySpawn": {"kind": kind}})


# ══ Shell ════════════════════════════════════════════════════════════════════
FLAVOR = [DIRT, MOSS, STONE, COPPER, DARK, SNOW]
fill(W0 - 4, W1 + 4, FLOOR_Y, FLOOR_Y + 7, DIRT)      # floor slab
fill(W0 - 4, W0 - 1, CEIL_Y - 3, FLOOR_Y + 7, STONE)  # left wall
fill(W1 + 1, W1 + 4, CEIL_Y - 3, FLOOR_Y + 7, STONE)  # right wall
fill(W0 - 4, W1 + 4, CEIL_Y - 3, CEIL_Y, STONE)       # ceiling

# Two shallow lava pans set into the floor (hazards, not pits — the floor stays walkable around them)
for lx in (52, 168):
    fill(lx, lx + 15, FLOOR_Y, FLOOR_Y + 1, DIRT)
    row(lx, lx + 15, FLOOR_Y, LAVA)

# ══ Tiers ════════════════════════════════════════════════════════════════════
# Platforms 56 wide with 12-cell gaps, each tier shifted 22 cells so consecutive
# tiers always overlap (a straight-up jump always has a landing) and the gaps
# never stack into an unclimbable column.
PLATFORMS = []          # (x0, x1, surface_row)
for i, y in enumerate(TIERS):
    shift = (i * 22) % 68
    x = W0 - shift
    while x <= W1:
        x0, x1 = max(W0, x), min(W1, x + 55)
        if x1 - x0 >= 8:
            fill(x0, x1, y, y + 1, FLAVOR[i % len(FLAVOR)])
            PLATFORMS.append((x0, x1, y))
        x += 68

# ══ Scene layers ═════════════════════════════════════════════════════════════
layer("Background", 0)

flavor_values = [
    (DIRT, "Dirt", [139, 87, 54, 255]), (MOSS, "Moss", [75, 125, 64, 255]),
    (STONE, "Stone", [130, 140, 160, 255]), (DARK, "Dark", [70, 75, 95, 255]),
    (SNOW, "Snow", [225, 230, 240, 255]), (COPPER, "Copper", [190, 105, 50, 255]),
]
values = [{"id": vid, "name": name, "color": b64(color),
           "activeLayers": [SOLID_L, ENEMYSOLID_L], "passive": True, "entityType": "Solid",
           "tilesetKey": ADVE, "tileSize": 8, "autotileRules": block_rules(*BASES[vid]),
           "layerDepth": 0.25}
          for vid, name, color in flavor_values]
values.append({"id": LAVA, "name": "Lava", "color": b64([230, 90, 40, 255]),
               "activeLayers": [HAZARD_L], "passive": True, "entityType": "Thorn",
               "tilesetKey": ADVE, "tileSize": 8, "autotileRules": "15:19,1|20,1", "layerDepth": 0.375})
values.append({"id": WATER, "name": "Water", "color": b64([60, 130, 220, 255]),
               "activeLayers": [], "passive": True, "entityType": "Water",
               "tilesetKey": ADVE, "tileSize": 8, "autotileRules": "15:17,1|18,1", "layerDepth": 0.375})

sorted_cells = sorted(cells.items(), key=lambda kv: (kv[0][1], kv[0][0]))
layer("Terrain", 1, extra={"core.TileGrid": {
    "cellSize": CELL, "values": values,
    "cells": [[x, y, v] for (x, y), v in sorted_cells]}})

decor_layer = layer("Decor", 2)
DECOR_ON = ["sprig-a", "sprig-b", "pebbles", "mushroom-red", "flower-white", "torch", "pot", "sign"]
for i, (x0, x1, y) in enumerate(PLATFORMS):
    add(prop(DECOR_ON[i % len(DECOR_ON)], x0 + 4, y - 1), parent=decor_layer)
    add(prop(DECOR_ON[(i + 3) % len(DECOR_ON)], x1 - 5, y - 1), parent=decor_layer)
    if i % 3 == 0:
        add(prop("ladder", (x0 + x1) // 2, y + 2), parent=decor_layer)   # hangs under the platform
for i in range(0, 240, 34):
    add(prop("fence" if i % 68 == 0 else "pebbles", i + 6, FLOOR_Y - 1), parent=decor_layer)

# ══ Markers ══════════════════════════════════════════════════════════════════
add({"core.EntityInfo": {"type": "PlayerSpawn", "name": "Spawn"},
     "core.Transform": transform(120 * CELL, -30),
     "core.SpriteInfo": quad(26, 36, SPAWN_COLOR, 0.3),
     "gmtk.PlayerSpawn": {}})

for i, (x0, x1, y) in enumerate(PLATFORMS[::3][:8]):
    chest_spot(f"Spot{i + 1:02d}", (x0 + x1) // 2, y)

# ══ Enemies — 54, tripled from the old 18, all tier 0 ═══════════════════════
# skeletons on the floors and skulls in the air, spread over the
# floor and every platform tier so the arena is populated top to bottom.
n = {"skeleton": 0, "skull": 0}


def spawn_on(kind, cx, surface):
    n[kind] += 1
    enemy_on(f"{kind}{n[kind]:02d}", cx, surface, kind)


def spawn_at(kind, cx, cy):
    n[kind] += 1
    enemy_at(f"{kind}{n[kind]:02d}", cx, cy, kind)


# floor dwellers
for cx in (16, 96, 140, 220):
    spawn_on("skeleton", cx, FLOOR_Y)
for cx in (36, 200):
    spawn_on("skeleton", cx, FLOOR_Y)
for cx in (76, 190):
    spawn_on("skeleton", cx, FLOOR_Y)

# platform dwellers — walk/lunge/hop across the tiers
for i, (x0, x1, y) in enumerate(PLATFORMS):
    mid = (x0 + x1) // 2
    if i % 3 == 0 and n["skeleton"] < 12:
        spawn_on("skeleton", mid, y)
    elif i % 3 == 1 and n["skeleton"] < 9:
        spawn_on("skeleton", mid, y)
    elif n["skeleton"] < 9:
        spawn_on("skeleton", mid, y)
    # skulls hover under every other platform
    if i % 2 == 0 and n["skull"] < 9:
        spawn_at("skull", mid + 10, y + 2)

# skulls patrol the open air between tiers
fly_spots = [(30, -14), (90, -23), (150, -14), (210, -32), (60, -41),
             (120, -50), (180, -41), (40, -59), (100, -68), (160, -59),
             (220, -77), (70, -77), (130, -86), (190, -86), (20, -50)]
for cx, cy in fly_spots:
    if n["skull"] < 15:
        spawn_at("skull", cx, cy)

add({"core.Camera": {"zoom": 2}, "core.EntityInfo": {"type": "Camera"},
     "core.Transform": transform(120 * CELL, -30)})

scene = {
    "version": 3,
    "layers": [
        {"name": "Cursor", "depth": [1, 1], "ySorted": False},
        {"name": "Foreground", "depth": [0.875, 0.875], "ySorted": False},
        {"name": "Effects", "depth": [0.75, 0.75], "ySorted": False},
        {"name": "Characters", "depth": [0.625, 0.625], "ySorted": False},
        {"name": "Markers", "depth": [0.5, 0.5], "ySorted": False},
        {"name": "Decor", "depth": [0.375, 0.375], "ySorted": False},
        {"name": "Terrain", "depth": [0.25, 0.25], "ySorted": False},
        {"name": "BackDecor", "depth": [0.125, 0.125], "ySorted": False},
        {"name": "Background", "depth": [0, 0], "ySorted": False},
    ],
    "sources": [],
    "entities": entities,
}

target = os.path.join(os.path.dirname(__file__), "..", "Gmtk2026.Core", "Content", "Levels", "proto.mdscene")
with open(target, "w") as f:
    json.dump(scene, f, indent=2)
    f.write("\n")
total = sum(n.values())
print(f"wrote {os.path.normpath(target)}: {len(entities)} entities, {len(cells)} cells, "
      f"{len(PLATFORMS)} platforms, {total} enemies {n}")
