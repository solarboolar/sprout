#!/usr/bin/env python3
"""Draws every Sprout sprite from code.

Sprout is our own character: a small clay pot with a face and a plant growing out
of it. This script is the single source of the art. It writes, under work/assets/:

  sprites/pack.json                      the manifest that makes the folder a sprite pack
  sprites/<stage>/<mood>.svg + .png      32x32 character sprites (4 stages x 5 moods)
  sprites/cosmetics/<unlock>.svg + .png  what each streak unlock looks like
  sprites/tray/<taskbar>/<mood>-<size>.svg + .png, and <mood>.ico
                                         tray icons at 16/20/24/32 px for light and
                                         dark taskbars
  app/sprout.ico                         the app's own icon: Sprout.exe, its shortcuts
                                         and the installer
  contact-sheet.png                      everything side by side

The SVGs are the editable sources: one <g> per part (pot, face, plant, ...), one
<path> per colour, one unit per pixel. The PNGs are exact exports of the same pixels.
A re-run overwrites every file, so change the art here, or stop regenerating a
sprite once it has been redrawn by hand.

Run from anywhere:  python3 work/assets/tools/make_sprites.py
Needs Python 3.9+ and Pillow 10.1+. The same script and Pillow version always
write the same bytes. This script is not part of the .NET solution.
"""

from __future__ import annotations

import argparse
import json
import math
import os
from typing import Callable, Dict, Iterable, List, Optional, Tuple

from PIL import Image, ImageDraw, ImageFont

STAGES = ["seed", "sprout", "sapling", "bloom"]
MOODS = ["thriving", "wilted", "scorched", "drowsy", "rootbound"]
MOOD_LABELS = {
    "thriving": "Thriving",
    "wilted": "Wilted",
    "scorched": "Scorched",
    "drowsy": "Drowsy",
    "rootbound": "Root-bound",
}
TRAY_SIZES = [16, 20, 24, 32]
SIZE = 32

# --------------------------------------------------------------------------- palette

OUTLINE = "#2b2233"
WHITE = "#ffffff"

POTS = {
    # light, mid, dark, rim highlight, pattern colour (or None)
    "terracotta": dict(light="#ec9a68", mid="#d67b4c", dark="#b05d3a", rim="#f7b488", pattern=None),
    "speckled": dict(light="#8fc3d9", mid="#6aa5c4", dark="#4d82a6", rim="#b5dcea", pattern="#f4fbff"),
    "striped": dict(light="#fbf0d3", mid="#f0dfb4", dark="#cdb98a", rim="#fffaea", pattern="#e2685f"),
}
LEAVES = {
    "green": dict(light="#9be06f", mid="#5fbf4b", dark="#34913f", deep="#1f6b33", stem="#3f9b46", stem_dark="#2c7a3a"),
    "mint": dict(light="#b4f1d8", mid="#6fd6b4", dark="#3ba58f", deep="#24786b", stem="#44a98f", stem_dark="#2f8374"),
    "amber": dict(light="#ffe07a", mid="#f6b93c", dark="#d08a22", deep="#9a611a", stem="#b9942f", stem_dark="#8f6f22"),
}
WILTED_LEAF = dict(light="#d3d27a", mid="#a9ac56", dark="#7c8442", deep="#596231", stem="#8f9a4c", stem_dark="#6d783c")
SCORCH = dict(light="#ffb347", mid="#f0792e", dark="#c4472a")
FLOWERS = {
    "blossom": dict(petal="#ff9db0", petal_dark="#e8718c", deep="#b84a6a", centre="#ffd84a"),
    "daisy": dict(petal="#ffffff", petal_dark="#d4dcec", deep="#8f9bb8", centre="#ffc533"),
}
SOIL = "#5a3a2a"
SOIL_LIGHT = "#7a5238"
SEED = "#e9cf9c"
SEED_DARK = "#c49f66"
BLUSH = "#ff8f8f"
BLUSH_HOT = "#f2553f"
TONGUE = "#ef6b6b"
ROOT = "#c99a62"
ROOT_DARK = "#9a6f42"
SWEAT = "#6cc5f5"
SWEAT_LIGHT = "#c7ecff"
ZED = "#8a93dd"
SPARK = "#f7b92e"
HEAT = "#f0792e"


def _rgb(hex_colour: str) -> Tuple[int, int, int]:
    h = hex_colour.lstrip("#")
    return int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16)


def _hex(rgb: Iterable[float]) -> str:
    return "#" + "".join(f"{max(0, min(255, round(c))):02x}" for c in rgb)


def mix(a: str, b: str, amount: float) -> str:
    """Blend colour a towards b (0 = a, 1 = b)."""
    ra, rb = _rgb(a), _rgb(b)
    return _hex(ra[i] + (rb[i] - ra[i]) * amount for i in range(3))


def sleepy(colour: str) -> str:
    """Drowsy look: dimmer and cooler, like a room with the light turned down."""
    r, g, b = _rgb(colour)
    grey = 0.3 * r + 0.59 * g + 0.11 * b
    r, g, b = (c + (grey - c) * 0.22 for c in (r, g, b))
    return mix(_hex((r, g, b)), "#3f4a86", 0.20)


# --------------------------------------------------------------------------- canvas


class Canvas:
    """A grid of pixels. Each pixel remembers its colour and which part drew it."""

    def __init__(self, width: int, height: Optional[int] = None):
        self.w = width
        self.h = height or width
        self.px: Dict[Tuple[int, int], Tuple[str, str]] = {}

    def put(self, x: int, y: int, colour: str, part: str) -> None:
        if 0 <= x < self.w and 0 <= y < self.h:
            self.px[(x, y)] = (colour, part)

    def part_at(self, x: int, y: int) -> Optional[str]:
        pixel = self.px.get((x, y))
        return pixel[1] if pixel else None

    def rect(self, x0: int, y0: int, x1: int, y1: int, colour: str, part: str) -> None:
        for y in range(y0, y1 + 1):
            for x in range(x0, x1 + 1):
                self.put(x, y, colour, part)

    def dots(self, points: Iterable[Tuple[int, int]], colour: str, part: str) -> None:
        for x, y in points:
            self.put(x, y, colour, part)

    def bitmap(self, x0: int, y0: int, rows: List[str], colours: Dict[str, str], part: str) -> None:
        """Stamp an ASCII drawing. '.' is empty; other characters look up a colour."""
        for dy, row in enumerate(rows):
            for dx, ch in enumerate(row):
                if ch != ".":
                    self.put(x0 + dx, y0 + dy, colours[ch], part)

    def outline(self, colour: str, part: str = "outline") -> None:
        """Wrap everything drawn so far in a one-pixel outline."""
        edge = set()
        for (x, y) in self.px:
            for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
                if (nx, ny) not in self.px:
                    edge.add((nx, ny))
        for x, y in edge:
            self.put(x, y, colour, part)

    def stamp(self, shape: "Canvas", edge: str, over: Iterable[str]) -> None:
        """Lay another canvas on top. Where it covers pixels of the parts in `over`, it gets
        a one-pixel edge so overlapping leaves stay readable; the outer silhouette is untouched."""
        parts = set(over)
        for (x, y) in list(shape.px):
            for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
                if (nx, ny) not in shape.px and self.part_at(nx, ny) in parts:
                    self.put(nx, ny, edge, self.part_at(nx, ny) or "plant")
        for (x, y), (colour, part) in shape.px.items():
            self.put(x, y, colour, part)

    def shift(self, dx: int, dy: int) -> None:
        moved = {(x + dx, y + dy): v for (x, y), v in self.px.items()
                 if 0 <= x + dx < self.w and 0 <= y + dy < self.h}
        self.px = moved

    def recolour(self, fn: Callable[[str], str]) -> None:
        for key, (colour, part) in list(self.px.items()):
            self.px[key] = (fn(colour), part)

    # ----- curved shapes: a line with a width that can change along its length

    def ribbon(self, pts: List[Tuple[float, float]], radius: Callable[[float], float],
               shade: Callable[[float, float], str], part: str) -> None:
        """Fill a quadratic curve (3 points) or straight line (2 points) of varying width.

        radius(t) is the half-width at t in 0..1; shade(t, side) picks the colour, where
        side is how far the pixel sits above (+) or below (-) the centre line.
        """
        samples = []
        n = 48
        for i in range(n + 1):
            t = i / n
            if len(pts) == 2:
                (ax, ay), (bx, by) = pts
                x, y = ax + (bx - ax) * t, ay + (by - ay) * t
                tx, ty = bx - ax, by - ay
            else:
                (ax, ay), (cx, cy), (bx, by) = pts
                u = 1 - t
                x = u * u * ax + 2 * u * t * cx + t * t * bx
                y = u * u * ay + 2 * u * t * cy + t * t * by
                tx = 2 * u * (cx - ax) + 2 * t * (bx - cx)
                ty = 2 * u * (cy - ay) + 2 * t * (by - cy)
            length = math.hypot(tx, ty) or 1.0
            # Normal pointing up the screen, so "side" is positive on the lit side.
            nx, ny = -ty / length, tx / length
            if ny > 0 or (ny == 0 and nx > 0):
                nx, ny = -nx, -ny
            samples.append((t, x, y, nx, ny, radius(t)))

        xs = [s[1] for s in samples]
        ys = [s[2] for s in samples]
        reach = max(s[5] for s in samples) + 1
        for py in range(int(min(ys) - reach), int(max(ys) + reach) + 1):
            for px in range(int(min(xs) - reach), int(max(xs) + reach) + 1):
                cx, cy = px + 0.5, py + 0.5
                best = None
                for t, x, y, nx, ny, r in samples:
                    d = math.hypot(cx - x, cy - y) - r
                    if best is None or d < best[0]:
                        best = (d, t, (cx - x) * nx + (cy - y) * ny)
                if best is not None and best[0] <= 0:
                    self.put(px, py, shade(best[1], best[2]), part)

    # ----- output

    def to_image(self, scale: int = 1) -> Image.Image:
        img = Image.new("RGBA", (self.w, self.h), (0, 0, 0, 0))
        for (x, y), (colour, _) in self.px.items():
            img.putpixel((x, y), _rgb(colour) + (255,))
        if scale != 1:
            img = img.resize((self.w * scale, self.h * scale), Image.NEAREST)
        return img

    def to_svg(self, title: str) -> str:
        order: List[str] = []
        groups: Dict[str, Dict[str, List[Tuple[int, int]]]] = {}
        for (x, y), (colour, part) in sorted(self.px.items(), key=lambda kv: (kv[0][1], kv[0][0])):
            if part not in groups:
                groups[part] = {}
                order.append(part)
            groups[part].setdefault(colour, []).append((x, y))
        layer_order = ["outline", "pot", "soil", "roots", "plant", "flower", "face", "extras"]
        order.sort(key=lambda p: layer_order.index(p) if p in layer_order else len(layer_order))

        out = [
            '<?xml version="1.0" encoding="UTF-8"?>',
            f'<svg xmlns="http://www.w3.org/2000/svg" width="{self.w}" height="{self.h}" '
            f'viewBox="0 0 {self.w} {self.h}" shape-rendering="crispEdges">',
            f"  <title>{title}</title>",
            "  <desc>Original pixel art for Sprout. One unit is one pixel. "
            "Generated by work/assets/tools/make_sprites.py.</desc>",
        ]
        for part in order:
            out.append(f'  <g id="{part}">')
            for colour in sorted(groups[part]):
                runs = []
                cells = sorted(groups[part][colour], key=lambda c: (c[1], c[0]))
                i = 0
                while i < len(cells):
                    x, y = cells[i]
                    width = 1
                    while i + width < len(cells) and cells[i + width] == (x + width, y):
                        width += 1
                    runs.append(f"M{x} {y}h{width}v1h-{width}z")
                    i += width
                out.append(f'    <path fill="{colour}" d="{"".join(runs)}"/>')
            out.append("  </g>")
        out.append("</svg>")
        return "\n".join(out) + "\n"


# --------------------------------------------------------------------------- the pot

POT_ROWS = {
    # y: (first x, last x) of the clay, before the outline is added
    20: (7, 24), 21: (7, 24),
    22: (9, 22), 23: (9, 22), 24: (9, 22), 25: (9, 22),
    26: (10, 21), 27: (10, 21), 28: (10, 21),
    29: (11, 20),
}


def draw_pot(c: Canvas, pot: str, hot: bool = False) -> None:
    p = dict(POTS[pot])
    if hot:  # Scorched: the clay itself glows warm
        for key in ("light", "mid", "dark", "rim"):
            p[key] = mix(p[key], "#ff5a3c", 0.28)
    c.rect(9, 19, 22, 19, SOIL, "soil")
    c.dots([(11, 19), (14, 19), (19, 19)], SOIL_LIGHT, "soil")
    for y, (x0, x1) in POT_ROWS.items():
        for x in range(x0, x1 + 1):
            colour = p["mid"]
            if x <= x0 + 1:
                colour = p["light"]
            elif x >= x1 - 1:
                colour = p["dark"]
            if y == 20:
                colour = p["rim"] if x < x1 - 1 else p["mid"]
            elif y == 21:
                colour = p["light"] if x < x1 - 1 else p["dark"]
            elif y == 22:
                colour = p["dark"] if x > x0 + 1 else p["mid"]  # shadow under the rim
            elif y == 29:
                colour = p["dark"]
            c.put(x, y, colour, "pot")
    if p["pattern"] and pot == "speckled":
        c.dots([(10, 24), (21, 23), (15, 28), (11, 27), (20, 27), (16, 22), (22, 25)], p["pattern"], "pot")
    if p["pattern"] and pot == "striped":
        for x in range(10, 22):
            c.put(x, 28, p["pattern"], "pot")
        for x in range(8, 24):
            c.put(x, 21, p["pattern"], "pot")


def draw_face(c: Canvas, mood: str) -> None:
    eye = OUTLINE
    if mood == "thriving":
        for ex in (12, 18):
            c.rect(ex, 23, ex + 1, 24, eye, "face")
            c.put(ex, 23, WHITE, "face")
        c.dots([(14, 26), (17, 26), (15, 27), (16, 27)], eye, "face")
        c.dots([(10, 26), (11, 26), (20, 26), (21, 26)], BLUSH, "face")
    elif mood == "wilted":
        c.dots([(13, 23), (12, 24), (13, 24), (11, 25)], eye, "face")
        c.dots([(18, 23), (18, 24), (19, 24), (20, 25)], eye, "face")
        c.dots([(15, 26), (16, 26), (14, 27), (17, 27)], eye, "face")
    elif mood == "scorched":
        c.dots([(11, 23), (12, 24), (13, 24), (11, 25)], eye, "face")
        c.dots([(20, 23), (19, 24), (18, 24), (20, 25)], eye, "face")
        c.rect(15, 26, 16, 27, eye, "face")
        c.dots([(15, 27), (16, 27)], TONGUE, "face")
        c.rect(10, 26, 11, 27, BLUSH_HOT, "face")
        c.rect(20, 26, 21, 27, BLUSH_HOT, "face")
    elif mood == "drowsy":
        c.rect(11, 24, 13, 24, eye, "face")
        c.rect(18, 24, 20, 24, eye, "face")
        c.dots([(15, 26), (16, 26)], eye, "face")
        c.dots([(10, 26), (21, 26)], BLUSH, "face")
    elif mood == "rootbound":
        for ex in (12, 18):
            c.rect(ex, 23, ex + 1, 25, eye, "face")
            c.put(ex, 23, WHITE, "face")
        c.rect(15, 27, 16, 28, eye, "face")
        c.dots([(10, 26), (21, 26)], BLUSH, "face")


ROOT_LIFT = 3  # Root-bound: the roots have pushed the whole pot this far off the ground


def draw_roots(c: Canvas) -> None:
    """Root-bound: fine roots hang out of the drainage hole and out of cracks in the
    sides. Call after the pot has been lifted and outlined: roots have no outline."""
    def strand(points, fork=()):
        c.dots(points, ROOT, "roots")
        c.dots(fork, ROOT_DARK, "roots")

    # out of the bottom
    strand([(12, 28), (12, 29), (11, 30), (10, 31), (9, 31)], [(13, 30), (13, 31)])
    strand([(15, 28), (15, 29), (15, 30), (16, 31)])
    strand([(17, 28), (18, 29), (18, 30), (19, 31)], [(17, 30)])
    strand([(20, 28), (21, 29), (22, 30), (23, 31), (24, 31)], [(21, 30), (21, 31)])
    # through the cracked sides, sagging to the ground
    strand([(23, 24), (24, 24), (25, 25), (25, 26), (26, 27), (27, 28), (27, 29), (28, 30), (29, 30)],
           [(26, 29), (26, 30), (25, 31)])
    strand([(8, 25), (7, 25), (6, 26), (6, 27), (5, 28), (4, 29), (4, 30), (3, 31), (2, 31)],
           [(7, 28), (7, 29), (6, 30)])
    # where they break through, the clay has cracked
    c.dots([(22, 22), (21, 21), (22, 23)], OUTLINE, "pot")
    c.dots([(9, 23), (10, 22), (9, 24)], OUTLINE, "pot")
    c.dots([(22, 24)], ROOT, "roots")
    c.dots([(9, 25)], ROOT, "roots")


# --------------------------------------------------------------------------- the plant


def leaf_shade(pal: dict, scorched: bool) -> Callable[[float, float], str]:
    def shade(t: float, side: float) -> str:
        if scorched and t > 0.80:
            return SCORCH["dark"] if side < 0 else SCORCH["mid"]
        if scorched and t > 0.58:
            return SCORCH["mid"] if side < 0 else SCORCH["light"]
        if side > 0.45:
            return pal["light"]
        if side < -0.45:
            return pal["dark"]
        return pal["mid"]
    return shade


def leaf(c: Canvas, base: Tuple[float, float], angle: float, length: float, width: float,
         pal: dict, droop: float = 0.0, scorched: bool = False) -> None:
    """One pointed leaf. angle is in degrees up from horizontal (negative points down);
    90 < angle < 270 points left. droop bends the tip towards the ground."""
    a = math.radians(angle)
    bx, by = base
    tipx = bx + math.cos(a) * length
    tipy = by - math.sin(a) * length + droop
    midx = bx + math.cos(a) * length * 0.55
    midy = by - math.sin(a) * length * 0.55 - droop * 0.35
    one = Canvas(c.w, c.h)
    one.ribbon([(bx, by), (midx, midy), (tipx, tipy)],
               lambda t: max(0.42, width * math.sin(math.pi * (t ** 0.8)) ** 0.75),
               leaf_shade(pal, scorched), "plant")
    c.stamp(one, pal["deep"], ["plant"])


def stem(c: Canvas, pts: List[Tuple[float, float]], pal: dict, radius: float = 1.0) -> None:
    c.ribbon(pts, lambda t: radius,
             lambda t, side: pal["stem"] if side >= 0 else pal["stem_dark"], "plant")


def flower(c: Canvas, cx: int, cy: int, kind: str, facing_down: bool = False) -> None:
    f = FLOWERS[kind]
    rows = [
        "..pp.pp..",
        ".pppPppp.",
        "pppPyPppp",
        ".pPyyyPp.",
        "pppPyPppp",
        ".pppPppp.",
        "..pp.pp..",
    ]
    if facing_down:
        rows = [
            "..PPPPP..",
            ".pPyyyPp.",
            "ppPPyPPpp",
            "ppp.P.ppp",
            ".p.....p.",
        ]
    one = Canvas(c.w, c.h)
    one.bitmap(cx - 4, cy - (3 if not facing_down else 1), rows,
               {"p": f["petal"], "P": f["petal_dark"], "y": f["centre"]}, "flower")
    c.stamp(one, f["deep"], ["plant"])


def draw_plant(c: Canvas, stage: str, mood: str, leaf_kind: str, flower_kind: str) -> None:
    pal = WILTED_LEAF if mood == "wilted" else LEAVES[leaf_kind]
    scorched = mood == "scorched"
    wilted = mood == "wilted"
    drowsy = mood == "drowsy"
    X = 16.0  # centre line of the pot
    SOIL_Y = 19.5

    def pair(y: float, length: float, width: float, up: float, droop: float = 0.0) -> None:
        """Two leaves either side of the stem at height y. up is the angle above horizontal."""
        leaf(c, (X + 0.6, y), up, length, width, pal, droop, scorched)
        leaf(c, (X - 0.6, y), 180 - up, length, width, pal, droop, scorched)

    if stage == "seed":
        # A seed resting in the soil with its first green tip.
        c.bitmap(13, 16, [".SSSSs.", "SSSSSSs", "SSSSSss"], {"S": SEED, "s": SEED_DARK}, "plant")
        c.dots([(14, 17), (15, 16)], mix(SEED, WHITE, 0.55), "plant")
        if wilted:
            c.dots([(16, 15), (16, 14), (17, 13), (18, 13)], pal["stem"], "plant")
            c.dots([(19, 14), (19, 15), (20, 15)], pal["mid"], "plant")
            c.put(20, 16, pal["dark"], "plant")
        elif drowsy:
            c.dots([(16, 15), (16, 14), (16, 13)], pal["stem"], "plant")
            c.dots([(17, 13), (18, 13), (19, 14)], pal["light"], "plant")
            c.dots([(15, 13), (14, 13), (13, 14)], pal["mid"], "plant")
        else:
            c.dots([(16, 15), (16, 14), (16, 13)], pal["stem"], "plant")
            c.dots([(17, 12), (18, 11), (17, 11), (18, 12)], pal["light"], "plant")
            c.dots([(15, 12), (14, 11), (15, 11), (14, 12)], pal["mid"], "plant")
            if scorched:
                c.dots([(18, 11), (14, 11)], SCORCH["mid"], "plant")
                c.dots([(18, 12), (14, 12)], SCORCH["light"], "plant")
        return

    if stage == "sprout":
        if wilted:
            stem(c, [(X, SOIL_Y), (X, 13.5), (X + 2.5, 13.0)], pal)
            leaf(c, (X + 2.6, 13.2), -55, 6.0, 1.9, pal, 1.0)
            leaf(c, (X - 0.4, 14.2), 215, 6.0, 1.9, pal, 2.0)
        elif drowsy:
            stem(c, [(X, SOIL_Y), (X, 13.5)], pal)
            pair(14.2, 6.5, 2.0, 12, 2.6)
        else:
            stem(c, [(X, SOIL_Y), (X, 12.5)], pal)
            pair(13.2, 6.5, 2.1, 38)
        return

    if stage == "sapling":
        if wilted:
            stem(c, [(X, SOIL_Y), (X - 0.5, 8.0), (X + 4.0, 8.0)], pal)
            leaf(c, (X + 0.6, 14.5), -42, 6.0, 1.9, pal, 2.0)
            leaf(c, (X - 0.6, 12.0), 222, 7.0, 2.1, pal, 2.5)
            leaf(c, (X + 1.5, 8.6), -100, 5.0, 1.7, pal, 0.5)
            leaf(c, (X + 4.0, 8.2), -60, 6.5, 2.0, pal, 1.0)
        elif drowsy:
            stem(c, [(X, SOIL_Y), (X, 8.5)], pal)
            pair(16.0, 7.2, 2.0, 10, 2.6)
            pair(10.6, 6.0, 1.8, 14, 2.4)
            leaf(c, (X, 9.0), 62, 3.6, 1.3, pal, 1.2)
        else:
            stem(c, [(X, SOIL_Y), (X, 7.5)], pal)
            pair(16.4, 7.6, 2.0, 24)
            pair(10.8, 6.0, 1.8, 36)
            leaf(c, (X, 8.2), 90, 4.4, 1.4, pal, 0, scorched)
        return

    # bloom
    if wilted:
        stem(c, [(X, SOIL_Y), (X - 0.5, 6.5), (X + 5.0, 7.0)], pal)
        leaf(c, (X - 0.6, 15.2), 218, 6.0, 1.9, pal, 2.0)
        leaf(c, (X + 0.6, 12.5), -40, 6.5, 2.0, pal, 2.2)
        leaf(c, (X - 0.6, 10.5), 224, 7.0, 2.1, pal, 2.5)
        flower(c, int(X + 6), 9, flower_kind, facing_down=True)
    elif drowsy:
        stem(c, [(X, SOIL_Y), (X - 0.3, 9.0), (X + 1.6, 7.6)], pal)
        pair(16.4, 7.2, 2.0, 10, 2.6)
        pair(12.0, 5.6, 1.7, 14, 2.4)
        flower(c, int(X + 2), 6, flower_kind)
    else:
        short = 2 if mood == "rootbound" else 0  # cramped: it has no room left to grow
        stem(c, [(X, SOIL_Y), (X, 8.5 + short)], pal)
        pair(16.6, 7.6, 2.0, 22)
        pair(12.6 + short * 0.5, 5.4, 1.7, 30)
        flower(c, int(X), 5 + short, flower_kind)
        if scorched:  # the petals singe too
            for (x, y), (colour, part) in list(c.px.items()):
                if part == "flower" and colour == FLOWERS[flower_kind]["petal"] and (y <= 3 or x <= 12 or x >= 19):
                    c.put(x, y, mix(colour, SCORCH["mid"], 0.55), part)


# --------------------------------------------------------------------------- extras


def draw_extras(c: Canvas, mood: str) -> None:
    if mood == "thriving":
        spark = [".s.", "sSs", ".s."]
        pal = {"s": SPARK, "S": WHITE}
        c.bitmap(3, 9, spark, pal, "extras")
        c.bitmap(26, 5, spark, pal, "extras")
        c.put(28, 14, SPARK, "extras")
    elif mood == "scorched":
        drop = [".b.", "bwb", "bbb", ".b."]
        pal = {"b": SWEAT, "w": SWEAT_LIGHT}
        c.bitmap(26, 20, drop, pal, "extras")
        c.bitmap(3, 23, drop, pal, "extras")
        # heat shimmer rising either side
        c.dots([(4, 14), (5, 13), (4, 12), (5, 11)], HEAT, "extras")
        c.dots([(27, 13), (28, 12), (27, 11), (28, 10)], HEAT, "extras")
    elif mood == "drowsy":
        c.bitmap(23, 9, ["zzz", ".z.", "zzz"], {"z": ZED}, "extras")
        c.bitmap(26, 2, ["zzzz", "..z.", ".z..", "zzzz"], {"z": ZED}, "extras")


# --------------------------------------------------------------------------- sprites


def make_sprite(stage: str, mood: str, pot: str = "terracotta", leaf_kind: str = "green",
                flower_kind: str = "blossom") -> Canvas:
    c = Canvas(SIZE)
    draw_pot(c, pot, hot=(mood == "scorched"))
    draw_plant(c, stage, mood, leaf_kind, flower_kind)
    draw_face(c, mood)
    if mood == "drowsy":
        c.recolour(sleepy)
    if mood == "rootbound":
        c.shift(0, -ROOT_LIFT)
    c.outline(OUTLINE)
    if mood == "rootbound":
        draw_roots(c)
    draw_extras(c, mood)
    return c


COSMETICS = {
    # unlock id (as in GrowthRules.cs) -> (file name, display name, make_sprite options)
    "pot.speckled": ("pot-speckled", "Speckled pot", dict(pot="speckled")),
    "pot.striped": ("pot-striped", "Striped pot", dict(pot="striped")),
    "leaf.mint": ("leaf-mint", "Mint leaves", dict(leaf_kind="mint")),
    "leaf.amber": ("leaf-amber", "Amber leaves", dict(leaf_kind="amber")),
    "flower.daisy": ("flower-daisy", "Daisy", dict(flower_kind="daisy")),
}


# --------------------------------------------------------------------------- tray icons

TRAY_OUTLINES = {
    "light": OUTLINE,     # for light taskbars: a dark edge
    "dark": "#f6f1e4",    # for dark taskbars: a pale edge, so the shape never melts away
}


def make_tray(mood: str, size: int, taskbar: str) -> Canvas:
    """A simplified Sprout for the notification area: pot, two leaves and eyes, drawn
    for each size on its own pixel grid (not scaled down), so small sizes stay crisp."""
    s = size
    c = Canvas(s)
    unit = s / 16.0
    pot = dict(POTS["terracotta"])
    if mood == "scorched":
        for key in ("light", "mid", "dark", "rim"):
            pot[key] = mix(pot[key], "#ff5a3c", 0.30)
    leafpal = WILTED_LEAF if mood == "wilted" else LEAVES["green"]
    lift = max(2, round(s * 0.16)) if mood == "rootbound" else 0

    # --- pot
    rim_h = max(1, round(s * 0.09))
    rim_y = round(s * 0.5) - lift
    rim_x0 = round(s * 0.19)
    rim_x1 = s - 1 - rim_x0
    inset = max(1, round(unit))
    body_y0 = rim_y + rim_h
    body_y1 = s - 2 - lift
    for y in range(rim_y, rim_y + rim_h):
        for x in range(rim_x0, rim_x1 + 1):
            c.put(x, y, pot["rim"] if x < rim_x1 - inset + 1 else pot["mid"], "pot")
    for y in range(body_y0, body_y1 + 1):
        last = y == body_y1
        x0 = rim_x0 + inset + (1 if last else 0)
        x1 = rim_x1 - inset - (1 if last else 0)
        for x in range(x0, x1 + 1):
            colour = pot["mid"]
            if x < x0 + inset:
                colour = pot["light"]
            elif x > x1 - inset:
                colour = pot["dark"]
            if last and s >= 20:
                colour = pot["dark"]
            c.put(x, y, colour, "pot")

    # --- eyes
    e = max(1, round(s / 12))
    gap = 2 if s < 24 else 4
    eye_y = body_y0 + max(1, round((body_y1 - body_y0) * 0.3))
    left = (s // 2 - gap // 2 - e, s // 2 - gap // 2 - 1)
    right = (s // 2 + gap // 2, s // 2 + gap // 2 + e - 1)
    if mood == "drowsy":
        wide = max(2, e + 1)
        c.rect(left[1] - wide + 1, eye_y, left[1], eye_y, OUTLINE, "face")
        c.rect(right[0], eye_y, right[0] + wide - 1, eye_y, OUTLINE, "face")
    else:
        c.rect(left[0], eye_y, left[1], eye_y + e - 1, OUTLINE, "face")
        c.rect(right[0], eye_y, right[1], eye_y + e - 1, OUTLINE, "face")
        if e >= 2 and mood in ("thriving", "rootbound"):
            c.put(left[0], eye_y, WHITE, "face")
            c.put(right[0], eye_y, WHITE, "face")
    if s >= 24:  # room for a mouth
        my = eye_y + e + 1
        mx = s // 2 - 1
        if mood == "thriving":
            c.dots([(mx - 1, my), (mx + 2, my), (mx, my + 1), (mx + 1, my + 1)], OUTLINE, "face")
        elif mood == "wilted":
            c.dots([(mx, my), (mx + 1, my), (mx - 1, my + 1), (mx + 2, my + 1)], OUTLINE, "face")
        else:
            c.dots([(mx, my), (mx + 1, my)], OUTLINE, "face")

    # --- plant
    cx = s / 2.0
    base_y = rim_y + 0.5
    length = 0.42 * s
    width = 0.115 * s

    def tray_leaf(base, angle, droop=0.0, scorched=False, scale=1.0):
        one = Canvas(s)
        a = math.radians(angle)
        bx, by = base
        ln = length * scale
        tip = (bx + math.cos(a) * ln, by - math.sin(a) * ln + droop)
        mid = (bx + math.cos(a) * ln * 0.55, by - math.sin(a) * ln * 0.55 - droop * 0.35)

        def shade(t: float, side: float) -> str:
            if scorched and t > 0.72:
                return SCORCH["dark"]
            if scorched and t > 0.38:
                return SCORCH["mid"] if side < 0 else SCORCH["light"]
            if s < 20:
                return leafpal["light"] if side > 0 else leafpal["mid"]
            if side > 0.45:
                return leafpal["light"]
            return leafpal["dark"] if side < -0.45 * unit else leafpal["mid"]

        one.ribbon([base, mid, tip],
                   lambda t: max(0.45, width * scale * math.sin(math.pi * (t ** 0.8)) ** 0.75),
                   shade, "plant")
        c.stamp(one, leafpal["deep"], ["plant"])

    def tray_stem(top_y):
        r = 0.5 if s < 24 else 1.0
        c.ribbon([(cx, base_y), (cx, top_y)], lambda t: r,
                 lambda t, side: leafpal["stem"], "plant")

    if mood == "wilted":
        # the stem sags to one side and both leaves hang
        top = base_y - 0.27 * s
        r = 0.5 if s < 24 else 1.0
        c.ribbon([(cx, base_y), (cx - 0.02 * s, top), (cx + 0.11 * s, top - 0.02 * s)], lambda t: r,
                 lambda t, side: leafpal["stem"], "plant")
        tray_leaf((cx - 0.03 * s, top + 0.07 * s), 212, droop=0.09 * s, scale=0.74)
        tray_leaf((cx + 0.11 * s, top), -52, droop=0.03 * s, scale=0.78)
    elif mood == "drowsy":
        top = base_y - 0.20 * s
        tray_stem(top)
        tray_leaf((cx + 0.4, top + 0.3), 8, droop=0.10 * s, scale=0.9)
        tray_leaf((cx - 0.4, top + 0.3), 172, droop=0.10 * s, scale=0.9)
    else:
        scale = 0.88 if mood == "rootbound" else 1.0
        tray_stem(base_y - 0.10 * s)
        tray_leaf((cx + 0.3, base_y - 0.08 * s), 46, scorched=(mood == "scorched"), scale=scale)
        tray_leaf((cx - 0.3, base_y - 0.08 * s), 134, scorched=(mood == "scorched"), scale=scale)

    if mood == "drowsy":
        c.recolour(sleepy)
    c.outline(TRAY_OUTLINES[taskbar])

    # --- extras, drawn last and without an outline
    if mood == "rootbound":
        y0 = body_y1 + 2
        x0 = rim_x0 + inset + 1
        x1 = rim_x1 - inset - 1
        xs = [x0, (x0 + x1) // 2, x1] if s < 20 else [x0, x0 + (x1 - x0) // 3, x1 - (x1 - x0) // 3, x1]
        for x in xs:
            lean = -1 if x < s / 2 - 1 else (1 if x > s / 2 else 0)
            for k in range(s - y0):
                c.put(x + lean * ((k + 1) // 2), y0 + k, ROOT if taskbar == "dark" else ROOT_DARK, "roots")
        # side roots sagging from a crack
        c.dots([(rim_x1 - inset + 1 + k, body_y1 - 1 + k) for k in range(1, lift + 2)],
               ROOT if taskbar == "dark" else ROOT_DARK, "roots")
        c.dots([(rim_x0 + inset - 1 - k, body_y1 - 1 + k) for k in range(1, lift + 2)],
               ROOT if taskbar == "dark" else ROOT_DARK, "roots")
    elif mood == "scorched":
        d = max(1, round(unit))
        x = rim_x1 + 1 if s < 20 else rim_x1
        y = rim_y + rim_h + 1
        c.rect(x, y, x + d - 1, y + d, SWEAT, "extras")
        c.put(x, y - 1, SWEAT, "extras")
        if d > 1:
            c.put(x, y, SWEAT_LIGHT, "extras")
    elif mood == "drowsy":
        zed = ZED if taskbar == "light" else mix(ZED, WHITE, 0.35)
        if s < 24:
            c.bitmap(s - 4, 0, ["zzz", ".z.", "zzz"], {"z": zed}, "extras")
        else:
            c.bitmap(s - 6, 1, ["zzzz", "..z.", ".z..", "zzzz"], {"z": zed}, "extras")
    return c


# --------------------------------------------------------------------------- writing files


def save_sprite(canvas: Canvas, base: str, title: str) -> None:
    os.makedirs(os.path.dirname(base), exist_ok=True)
    with open(base + ".svg", "w", encoding="utf-8", newline="\n") as f:
        f.write(canvas.to_svg(title))
    canvas.to_image().save(base + ".png", optimize=False)


# pack.json makes the sprites folder a "sprite pack" the app loads at run time
# (SpritePack / SpriteLibrary in work/src/Sprout.Core/Growth). Swapping the art means
# swapping files in a pack folder; no code changes. Keep this in step with the paths below.
PACK_MANIFEST = {
    "formatVersion": 1,
    "name": "Sprout (built-in)",
    "author": "Sprout",
    "description": "The original potted-plant art. Copy this folder to start a pack of your own.",
    "spriteSize": SIZE,
    "sprite": "{stage}/{mood}.png",
    "tray": "tray/{taskbar}/{mood}-{size}.png",
    "trayIcon": "tray/{taskbar}/{mood}.ico",
    "traySizes": TRAY_SIZES,
    "cosmetic": "cosmetics/{unlock}.png",
}


def export_all(root: str) -> None:
    sprites = os.path.join(root, "sprites")
    for stage in STAGES:
        for mood in MOODS:
            save_sprite(make_sprite(stage, mood), os.path.join(sprites, stage, mood),
                        f"Sprout: {stage}, {MOOD_LABELS[mood]}")
    for unlock, (name, _, options) in COSMETICS.items():
        save_sprite(make_sprite("bloom", "thriving", **options), os.path.join(sprites, "cosmetics", name),
                    f"Sprout unlock: {unlock}")
    for taskbar in TRAY_OUTLINES:
        for mood in MOODS:
            frames = []
            for size in TRAY_SIZES:
                canvas = make_tray(mood, size, taskbar)
                save_sprite(canvas, os.path.join(sprites, "tray", taskbar, f"{mood}-{size}"),
                            f"Sprout tray icon: {MOOD_LABELS[mood]}, {size} px, for {taskbar} taskbars")
                frames.append(canvas.to_image())
            biggest = frames[-1]
            biggest.save(os.path.join(sprites, "tray", taskbar, f"{mood}.ico"), format="ICO",
                         sizes=[(n, n) for n in TRAY_SIZES], append_images=frames[:-1])
    with open(os.path.join(sprites, "pack.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(PACK_MANIFEST, f, indent=2)
        f.write("\n")
    save_app_icon(os.path.join(root, "app", "sprout.ico"))
    contact_sheet().save(os.path.join(root, "contact-sheet.png"), optimize=False)


# --------------------------------------------------------------------------- app icon

# The icon of Sprout.exe, its shortcuts and the installer. It lives outside sprites/ because
# it is compiled into the program: unlike a sprite pack, it can't be swapped at run time.
APP_ICON_SMALL = TRAY_SIZES      # these sizes reuse the tray icons, which were drawn for them
APP_ICON_LARGE = [48, 256]       # these are the character itself, in whole-number pixels


def app_icon_frames() -> List[Image.Image]:
    """One image per icon size, smallest first: the healthy Sprout-stage plant."""
    frames = [make_tray("thriving", size, "light").to_image() for size in APP_ICON_SMALL]
    sprite = make_sprite("sprout", "thriving")
    # Without the sparkles the plant can fill the icon.
    body = {xy: colour for xy, (colour, part) in sprite.px.items() if part != "extras"}
    xs = [x for x, _ in body]
    ys = [y for _, y in body]
    width, height = max(xs) - min(xs) + 1, max(ys) - min(ys) + 1
    for size in APP_ICON_LARGE:
        scale = size // max(width, height)
        small = Image.new("RGBA", (width, height), (0, 0, 0, 0))
        for (x, y), colour in body.items():
            small.putpixel((x - min(xs), y - min(ys)), _rgb(colour) + (255,))
        big = small.resize((width * scale, height * scale), Image.NEAREST)
        frame = Image.new("RGBA", (size, size), (0, 0, 0, 0))
        frame.alpha_composite(big, ((size - big.width) // 2, (size - big.height) // 2))
        frames.append(frame)
    return frames


def save_app_icon(path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    frames = app_icon_frames()
    # Plain bitmaps inside the .ico, not PNGs: every tool that reads icons understands those.
    frames[-1].save(path, format="ICO", bitmap_format="bmp",
                    sizes=[frame.size for frame in frames], append_images=frames[:-1])


# --------------------------------------------------------------------------- contact sheet

INK = (36, 31, 44)
PAPER = (250, 248, 243)
LIGHT_BG = (243, 243, 243)
DARK_BG = (32, 32, 32)
LIGHT_TASKBAR = (232, 238, 247)
DARK_TASKBAR = (28, 28, 30)


def _font(size: int) -> ImageFont.ImageFont:
    return ImageFont.load_default(size=size)


def contact_sheet() -> Image.Image:
    zoom = 4
    cell = SIZE * zoom + 16
    label_w = 118
    panel_w = label_w + 4 * cell + 12
    margin = 28
    width = margin * 2 + panel_w * 2 + 24

    grid_h = 34 + 5 * cell + 10
    tray_zoom = 4
    tray_row = 32 * tray_zoom + 18
    tray_h = 34 + 5 * tray_row + 10
    cosmetics_h = cell + 52
    height = margin + 82 + 36 + grid_h + 56 + tray_h + 56 + cosmetics_h + margin

    sheet = Image.new("RGBA", (width, height), PAPER + (255,))
    d = ImageDraw.Draw(sheet)
    d.text((margin, margin), "Sprout: character art", font=_font(30), fill=INK)
    d.text((margin, margin + 42), "Original pixel art, drawn by work/assets/tools/make_sprites.py. "
           "Sprites are 32x32, shown here at 4x.", font=_font(15), fill=(96, 90, 104))
    y = margin + 82

    def heading(text: str, at: int) -> None:
        d.text((margin, at), text, font=_font(20), fill=INK)

    def panel(x: int, top: int, h: int, bg, fg, caption: str) -> None:
        d.rounded_rectangle([x, top, x + panel_w, top + h], radius=10, fill=bg)
        d.text((x + 12, top + 9), caption, font=_font(13), fill=fg)

    # --- moods by stage
    heading("Every mood at every growth stage", y)
    y += 36
    for i, (bg, fg, caption) in enumerate([(LIGHT_BG, (90, 90, 96), "on a light background"),
                                           (DARK_BG, (190, 190, 196), "on a dark background")]):
        x = margin + i * (panel_w + 24)
        panel(x, y, grid_h, bg, fg, caption)
        for col, stage in enumerate(STAGES):
            d.text((x + label_w + col * cell + cell // 2, y + 18), stage.capitalize(),
                   font=_font(14), fill=fg, anchor="mm")
        for row, mood in enumerate(MOODS):
            ry = y + 34 + row * cell
            d.text((x + 14, ry + cell // 2), MOOD_LABELS[mood], font=_font(15), fill=fg, anchor="lm")
            for col, stage in enumerate(STAGES):
                sheet.alpha_composite(make_sprite(stage, mood).to_image(zoom),
                                      (x + label_w + col * cell + 8, ry + 8))
    y += grid_h + 20

    # --- tray icons
    heading("Tray icons: 16, 20, 24 and 32 px", y)
    y += 36
    for i, (taskbar, bg, fg, caption) in enumerate([
            ("light", LIGHT_TASKBAR, (70, 78, 92), "for light taskbars: real size, then 4x"),
            ("dark", DARK_TASKBAR, (196, 196, 204), "for dark taskbars: real size, then 4x")]):
        x = margin + i * (panel_w + 24)
        panel(x, y, tray_h, bg, fg, caption)
        for row, mood in enumerate(MOODS):
            ry = y + 34 + row * tray_row
            mid = ry + tray_row // 2
            d.text((x + 14, mid), MOOD_LABELS[mood], font=_font(15), fill=fg, anchor="lm")
            tx = x + label_w
            for size in TRAY_SIZES:  # real size, as on the taskbar
                sheet.alpha_composite(make_tray(mood, size, taskbar).to_image(), (tx, mid - size // 2))
                tx += size + 8
            tx += 14
            for size in TRAY_SIZES:
                big = make_tray(mood, size, taskbar).to_image(tray_zoom)
                sheet.alpha_composite(big, (tx, ry + tray_row - 9 - big.height))
                tx += big.width + 10
    y += tray_h + 20

    # --- unlocks
    heading("Streak unlocks (shown on Thriving, Bloom)", y)
    y += 36
    d.rounded_rectangle([margin, y, width - margin, y + cosmetics_h - 8], radius=10, fill=LIGHT_BG)
    looks = [("Starting look", "", {})] + [(label, unlock, opts) for unlock, (_, label, opts) in COSMETICS.items()]
    for i, (name, unlock, options) in enumerate(looks):
        x = margin + 40 + i * (cell + 92)
        sheet.alpha_composite(make_sprite("bloom", "thriving", **options).to_image(zoom), (x, y + 8))
        d.text((x + SIZE * zoom // 2, y + cell + 6), name, font=_font(14), fill=(70, 70, 78), anchor="mm")
        d.text((x + SIZE * zoom // 2, y + cell + 24), unlock, font=_font(12), fill=(130, 130, 138), anchor="mm")
    return sheet.convert("RGB")


def main() -> None:
    here = os.path.dirname(os.path.abspath(__file__))
    parser = argparse.ArgumentParser(description="Draw Sprout's sprites, tray icons and contact sheet.")
    parser.add_argument("--out", default=os.path.normpath(os.path.join(here, "..")),
                        help="assets folder to write into (default: work/assets)")
    args = parser.parse_args()
    export_all(args.out)
    print(f"Wrote sprites, tray icons, the app icon and contact-sheet.png under {args.out}")


if __name__ == "__main__":
    main()
