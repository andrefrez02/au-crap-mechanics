#!/usr/bin/env python3
"""Models v2 (the game's style: 45 degree chamfers, recessed panels, port pockets with an octagonal frame, hexagonal
screws, cables, 8/12/16 sides). Block coordinates (centered, Y = up), sizes in metres. Each function returns
(fixed body, paintable part) as geo.Mesh. The port plugs are NOT here: they are the game's own meshes
(Port Input/Output/Power), which the prefab places at the port's position; here there's only the pocket where they fit (the plug is
0.07 and sits at face level, 0.02 inward, like on the game's parts)."""
import math, os
import numpy as np
from geo import Mesh, recess, centered_recess

# palette (RGBA vertex color copied from the game's parts)
BLACK, DARK, MEDIUM, BODY, LIGHT = (17, 17, 17, 0), (32, 32, 32, 54), (80, 80, 80, 54), (107, 107, 107, 54), (172, 172, 172, 54)
METAL = (200, 200, 200, 0)
PAINT = (64, 64, 64, 20)
RED, YELLOW = (176, 47, 47, 0), (211, 190, 59, 0)
LIGHT_COL = (230, 40, 30, 54)
GREEN_LIGHT = (40, 230, 70, 54)   # recoupler LED (lit)
YELLOW_LIGHT = (240, 170, 20, 54)
PISTON_LEDS = ((-0.09, "LedVerde"), (0.0, "LedAmarelo"), (0.09, "LedVermelho"))   # x of the 3 status LEDs on the +Z panel (0.12.1)
PISTON_LED_XS = {1.0: (-0.09, 0.0, 0.09), 0.5: (-0.01, 0.035, 0.08)}   # 0.20.0: on the mini the LEDs move to the right (the knob stays at real size); the plugin uses the same numbers
PISTON_GUIDE_REST = 0.0005   # 0.20.0: y scale of the hidden guide bar (the plugin stretches it)
PISTON_LED_Y, PISTON_LED_Z = -0.135, 0.224   # hidden (top 1 cm below the panel); the plugin pushes the current state's one 2.3 cm out
TIRE = (33, 33, 33, 54)

PORT_SIDE, PORT_DEPTH, PORT_RIN, PORT_RO = 0.112, 0.02, 0.044, 0.054
GAME_MESH_DIR = None   # the workspace's Assets/Game/Mesh folder (gen_prefabs sets it): only for the turret seat's preview/icon


def _shift(m, tris, d):
    for a, b, c, color in tris: m.tris.append((a + d, b + d, c + d, color))


# ------------------------------------------------------------------ common parts
def port_pocket(u, v):
    """Shallow square pocket where the game's plug fits (dark bottom)."""
    return centered_recess(u, v, PORT_SIDE, PORT_SIDE, PORT_DEPTH, BLACK, DARK)


def port_frame(m, axis_v, sign, plane, u, v):
    """Octagonal ring around the plug, from the bottom of the pocket up to the face level (like the frame of the game's decoupler)."""
    c = [0.0, 0.0, 0.0]; eu, ev = [(1, 2), (0, 2), (0, 1)][axis_v]
    c[axis_v] = plane - sign * PORT_DEPTH / 2; c[eu] = u; c[ev] = v
    m.ring(axis_v, c, PORT_RIN, PORT_RO, PORT_DEPTH, MEDIUM, n=8, rot0=math.pi / 8, chamfer=0.004)


def ports_on_face(c, ports, axis_v, sign, plane, frame=True):
    """Pockets (to pass to chamfered_box) + frames (on the body) of a face's ports. frame=False (0.22.0): only the pocket — for a
    port whose pocket goes past the face's edge (chamfered_box cuts the pocket at the edge; the frame would float)."""
    eu, ev = [(1, 2), (0, 2), (0, 1)][axis_v]
    rec = []
    for pos, d, t in (ports or []):
        if d // 2 != axis_v or (1 if d % 2 == 0 else -1) != sign: continue
        rec.append(port_pocket(pos[eu], pos[ev]))
        if frame: port_frame(c, axis_v, sign, plane, pos[eu], pos[ev])
    return rec


def screw_hole(m, center, axis_v, sign, r=0.016):
    """Screw 'hole': dark octagon almost at surface level (0.3 mm outward) — doesn't leave the block's box."""
    c = list(center); c[axis_v] += sign * 0.0003
    m.cylinder(axis_v, c, r, 0.0006, BLACK, n=8, rot0=math.pi / 8)


def pipe_socket(c, axis_v, sign, plane, u, v):
    """Octagonal plate with an octagonal hole (like the pipe socket of the game's tank), at face level, inside a shallow pocket."""
    eu, ev = [(1, 2), (0, 2), (0, 1)][axis_v]
    ctr = [0.0, 0.0, 0.0]; ctr[axis_v] = plane - sign * 0.012; ctr[eu] = u; ctr[ev] = v
    profile = [(0.055, 0), (0.09, 0), (0.09, 0.008), (0.082, 0.012), (0.055, 0.012)]
    if sign < 0: profile = [(r, -t) for r, t in profile]
    c.lathe(profile, axis_v, ctr, BODY, n=8, rot0=math.pi / 8, lids=False)
    cf = list(ctr); cf[axis_v] = plane - sign * 0.010
    c.cylinder(axis_v, cf, 0.055, 0.004, BLACK, n=8, rot0=math.pi / 8)
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        q = list(ctr); q[eu] = u + 0.085 * math.cos(a); q[ev] = v + 0.085 * math.sin(a); q[axis_v] += sign * 0.0005
        c.screw(q, axis_v, sign, 0.011, 0.007, LIGHT)
    return centered_recess(u, v, 0.2, 0.2, 0.012, MEDIUM, DARK)


# ------------------------------------------------------------------ motors
def motor(bounds=(1.0, 1.0, 1.0), fuel=False, ports=None):
    """Motor with bounds box (x, y, z); k = width (0.5 Small / 1 Medium / 1.5 Large) scales the details. ports: [(pos, direction, kind)]
    from gen_prefabs (all on the +X face). Paintable plate (the ports' pockets and, on the fuel one, the pipe socket), dark
    cradle, 16-sided body with fins, caps with screws, keyed shaft, junction box (electric) or cylinder head +
    exhaust (fuel), cables. 0.10.2 (form9): the fuel Small is 0.5 x 1 x 0.5 with the 4 ports in a 2x2 group beside
    the pipe socket (2-cell base); the electric Small stays the 0.5 cube."""
    c, p = Mesh(), Mesh()
    hx, hy, hz = bounds[0] / 2, bounds[1] / 2, bounds[2] / 2
    k = bounds[0]
    ct = 0.035 * k   # top chamfer of the plate
    ys = [pos[1] for pos, d, t in (ports or []) if d == 0]
    yb = max((0.26 if fuel else 0.18) * k - hy, (max(ys) + PORT_SIDE / 2 + ct + 0.008) if ys else -hy)
    if fuel: yb = max(yb, -hy + 0.125 + 0.10 + ct + 0.008)   # the pipe socket sits on the plate (bottom/-Z corner)
    room = hy - yb
    r = min(0.40 * k, hx - 0.05 * k, (room - 0.12 * k) / 2)
    # ---------------- base plate (paintable)
    rec_x = ports_on_face(c, ports, 0, 1, hx)
    zs = sorted(pos[2] for pos, d, t in (ports or []) if d == 0)
    if len(zs) >= 2:
        g = max((zs[i + 1] - zs[i], zs[i], zs[i + 1]) for i in range(len(zs) - 1))
        if g[0] > 0.35: rec_x.append(recess(ys[0] - 0.025, ys[0] + 0.025, g[1] + 0.09, g[2] - 0.09, 0.005, LIGHT, DARK))
    if fuel:
        rec_x.append(pipe_socket(c, 0, 1, hx, -hy + 0.125, -hz + 0.125))
    ym = (-hy + yb) / 2 - 0.01 * k; hgt = yb + hy
    groove = [centered_recess(ym, z, min(0.06 * k, hgt * 0.3), 0.03 * k, 0.012, BLACK, DARK) for z in [(-0.3 + 0.15 * i) * k for i in range(5)]]
    rec_minus_x = [centered_recess(ym, 0, min(0.09 * k, hgt * 0.45), 0.72 * k, 0.006, PAINT, DARK, groove)]
    if ys and yb - max(ys) > 0.20:
        # tall plate with the ports at the bottom (Small): ventilation grille on the +X face above the ports
        yg = (max(ys) + PORT_SIDE / 2 + yb - ct) / 2 + 0.01
        zg = (-hz + 0.25 + hz) / 2 if fuel else 0.0
        lg = (hz - (-hz + 0.25)) - 0.08 if fuel else 0.72 * k
        groove2 = [centered_recess(yg, zg + (-0.5 + 0.25 * i) * lg * 0.8, 0.06 * k, 0.03 * k, 0.012, BLACK, DARK) for i in range(5)]
        rec_x.append(centered_recess(yg, zg, 0.09 * k, lg, 0.006, PAINT, DARK, groove2))
    rec_low = [recess(-hx + 0.06 * k, -0.03 * k, -hz + 0.08 * k, hz - 0.08 * k, 0.012, PAINT, DARK),
                 recess(0.03 * k, hx - 0.06 * k, -hz + 0.08 * k, hz - 0.08 * k, 0.012, PAINT, DARK)]
    rec_z = [centered_recess(0, ym, 0.6 * k, min(0.07 * k, hgt * 0.35), 0.006, PAINT, DARK)]
    p.chamfered_box(-hx, hx, -hy, yb, -hz, hz, PAINT, top=ct, base=0.006 * k, vert=0.02 * k,
                      recesses={"+x": rec_x, "-y": rec_low, "-x": rec_minus_x, "+z": rec_z, "-z": rec_z})
    # ---------------- cradle (two dark frustums) with screws on the sides
    for z in (-0.20 * k, 0.20 * k):
        c.frustum(-(r + 0.04 * k), r + 0.04 * k, z - 0.075 * k, z + 0.075 * k, yb - 0.005, yb + r * 0.85, r * 0.5, DARK, inset_z=0.0)
        for x in (-(r - 0.06 * k), r - 0.06 * k):
            for sz in (-1, 1):
                c.screw((x, yb + 0.08 * k, z + sz * 0.075 * k), 2, sz, 0.02 * k, 0.012 * k, LIGHT)
    # ---------------- body (paintable): 16 sides; caps with 6 screws; keyed shaft; boss; 5 fins
    cy = yb + r; L = 0.72 * k
    p.cylinder(2, (0, cy, 0), r, L, PAINT, n=16, rot0=math.pi / 16, chamfer=0.035 * k)
    for sz in (-1, 1):
        c.cylinder(2, (0, cy, sz * (L / 2 + 0.025 * k)), r * 0.83, 0.05 * k, BODY, n=16, rot0=math.pi / 16, chamfer=0.012 * k)
        for i in range(6):
            a = math.pi / 6 + i * math.pi / 3
            c.screw((r * 0.67 * math.cos(a), cy + r * 0.67 * math.sin(a), sz * (L / 2 + 0.05 * k)), 2, sz, 0.018 * k, 0.012 * k, LIGHT)
    ze = -(L / 2 + 0.05 * k)
    c.cylinder(2, (0, cy, ze - 0.035 * k), 0.075 * k, 0.07 * k, METAL, n=12, chamfer=0.01 * k)
    c.box(-0.012 * k, 0.012 * k, cy + 0.06 * k, cy + 0.085 * k, ze - 0.062 * k, ze - 0.02 * k, DARK)   # key (shorter than the shaft: no coplanar face at the tip)
    c.cylinder(2, (0, cy, -ze + 0.015 * k), r * 0.42, 0.03 * k, DARK, n=16, rot0=math.pi / 16, chamfer=0.008 * k)
    for i in range(5):
        z = (-0.26 + 0.13 * i) * k
        c.ring(2, (0, cy, z), r - 0.02 * k, r + 0.045 * k, 0.022 * k, MEDIUM, n=16, rot0=math.pi / 16)
    top = cy + r * math.cos(math.pi / 16)
    yt = min(hy - 0.02 * k, top + 0.10 * k)
    # ---------------- on top
    if fuel:
        # cylinder head with 3 grooves and 4 screws
        c.chamfered_box(-0.24 * k, 0.10 * k, top - 0.10 * k, yt, -0.16 * k, 0.16 * k, DARK, c=0.015 * k,
                          recesses={"+y": [recess(-0.20 * k, 0.06 * k, -0.12 * k, 0.12 * k, 0.008 * k, MEDIUM, DARK,
                                                   [centered_recess(x, 0, 0.05 * k, 0.16 * k, 0.014 * k, BLACK, DARK) for x in (-0.15 * k, -0.07 * k, 0.01 * k)])]})
        for x in (-0.20 * k, 0.06 * k):
            for z in (-0.12 * k, 0.12 * k):
                c.screw((x, yt, z), 1, 1, 0.016 * k, 0.012 * k, LIGHT)
        # exhaust: leaves the cylinder head through -X, goes down and into a muffler lying on the plate (along Z), with two
        # clamps and the chrome tip coming out the back (-Z)
        ye = top + 0.02 * k; xe = -(hx - 0.08 * k); zex = 0.06 * k; ysil = yb + 0.05 * k; rs = 0.045 * k
        c.tube([(-0.23 * k, ye, zex), (xe, ye, zex), (xe, ysil + 0.02 * k, zex)], 0.028 * k, DARK, n=8)
        c.cylinder(2, (xe, ysil, -0.11 * k), rs, 0.64 * k, MEDIUM, n=12, chamfer=0.01 * k)
        c.cylinder(2, (xe, ysil, -(hz - 0.045 * k)), rs * 0.75, 0.05 * k, METAL, n=12, chamfer=0.006 * k)
        c.cylinder(2, (xe, ysil, -(hz - 0.022 * k)), rs * 0.55, 0.006 * k, BLACK, n=12)
        for z in (-0.34 * k, 0.06 * k):   # clamps outside the cradles' shadow (z +-0.125k..0.275k)
            c.ring(2, (xe, ysil, z), rs, rs + 0.008 * k, 0.03 * k, DARK, n=12)
            c.chamfered_box(xe - 0.05 * k, xe + 0.05 * k, yb - 0.005, ysil, z - 0.02 * k, z + 0.02 * k, DARK, c=0.006 * k)
        # terminal plate on the +X face of the cylinder head: the cables come out of it
        c.chamfered_box(0.10 * k, 0.13 * k, top - 0.02 * k, top + 0.07 * k, -0.09 * k, 0.09 * k, MEDIUM, c=0.006 * k)
        xtube = 0.12 * k
    else:
        cx, cz = 0.15 * k, 0.12 * k
        c.chamfered_box(-cx, cx, top - 0.05 * k, yt, -cz, cz, DARK, c=0.015 * k,
                          recesses={"+y": [recess(-cx + 0.035 * k, cx - 0.035 * k, -cz + 0.03 * k, cz - 0.03 * k, 0.008 * k, MEDIUM, DARK)]})
        for x in (-cx + 0.035 * k, cx - 0.035 * k):
            for z in (-cz + 0.03 * k, cz - 0.03 * k):
                c.screw((x, yt, z), 1, 1, 0.016 * k, 0.012 * k, LIGHT)
        xtube = cx
    # ---------------- cables: leave the box at the arc's level, wrap around the body (between the last fin and the cap) and go down
    # straight to a terminal on the plate
    ra = r + 0.055 * k; x1 = xtube + 0.03 * k
    a0 = math.degrees(math.acos(min(1.0, x1 / ra)))
    ytube = cy + ra * math.sin(math.radians(a0))
    ports_side = 1 if (zs and sum(zs) / len(zs) > 0) else -1
    for zc in (-(L / 2 - 0.02 * k), (L / 2 - 0.02 * k)):
        if zs and zs[-1] - zs[0] <= 0.2 and (zc > 0) != (ports_side > 0): continue   # a single port group: a single cable, on their side
        pts = [(xtube - 0.01 * k, ytube, zc * 0.3), (x1, ytube, zc)]
        ang = a0 - 15
        while ang > 8:
            a = math.radians(ang); pts.append((ra * math.cos(a), cy + ra * math.sin(a), zc)); ang -= 15
        pts.append((ra, cy, zc)); pts.append((ra, yb - 0.01, zc))
        c.tube(pts, 0.02 * k, DARK, n=8)
        xt = min(ra, hx - 0.045 * k)   # the terminal doesn't go past the +X face
        c.chamfered_box(xt - 0.04 * k, xt + 0.04 * k, yb - 0.005, yb + 0.06 * k, zc - 0.045 * k, zc + 0.045 * k, MEDIUM, c=0.008 * k)
    return c, p


# ------------------------------------------------------------------ piston (0.5 quarter: base glues at the bottom, top loose)
PISTON_HEAD_POS, PISTON_ROD_POS, PISTON_ROD_REST = (0, 0.225, 0), (0, 0.105, 0), 0.095   # the plugin (JointSystem.cs) uses the same numbers


def piston(bands, ports=None, s=1.0, guide=False):
    """s = block scale (1 = 0.5 m; 0.5 = Mini Piston of 0.25 m, 0.20.0). The ports' pockets, the knob and the LEDs stay at
    real size (they are game parts / clickable); the rest scales. guide (0.20.0): extra renderer "Guide" = a 1 m bar along
    +Y from the top face (the game's glass, y scale 0 at rest) — the plugin stretches it to the stroke when H is on."""
    c, p = Mesh(), Mesh()
    h = 0.25 * s
    rec_x = ports_on_face(c, ports, 0, 1, h)
    rec_side = [centered_recess(-0.135 * s, 0, 0.13 * s, 0.36 * s, 0.006 * s, PAINT, DARK,
                                 [centered_recess(-0.135 * s, z * s, 0.09 * s, 0.02 * s, 0.012 * s, BLACK, DARK) for z in (-0.12, -0.06, 0, 0.06, 0.12)])]
    rec_z = [centered_recess(0, -0.135 * s, 0.36 * s, 0.11 * s, 0.006 * s, PAINT, DARK, [centered_recess(0, -0.135 * s, 0.3 * s, 0.05 * s, 0.008 * s, MEDIUM, DARK)])]
    # 0.22.0: pass-through ports (slip ring); 0.22.1 (Andre: "the ports that are parallel to each other (in an L) don't connect properly ...
    # the ideal is to put the ports on the side opposite the other ports"): on the -X face (opposite the input/power), in place of the ventilation grille
    rec_xn = ports_on_face(c, ports, 0, -1, -h)
    # 0.20.0: on the mini the plate goes up to y = 0 (the port's pocket, 0.112, didn't fit in a 0.115 plate) and the chamfers are smaller
    yp = -0.02 * s if s >= 1 else 0.0
    ct, cb, cv = (0.02 * s, 0.006 * s, 0.015 * s) if s >= 1 else (0.004, 0.003, 0.0075)
    p.chamfered_box(-h, h, -h, yp, -h, h, PAINT, top=ct, base=cb, vert=cv,
                      recesses={"+x": rec_x, "-x": rec_xn or rec_side, "+z": rec_z, "-z": rec_z,
                                "-y": [centered_recess(0, 0, 0.36 * s, 0.36 * s, 0.01 * s, PAINT, DARK)]})
    # cylinder sleeve: dark octagon with bands (1/2/3 = piston 2/4/8; 0.20.0: 3 on the single piston) and a flange with 4 screws
    c.lathe([(0.18 * s, yp), (0.20 * s, yp + 0.02 * s), (0.20 * s, 0.09 * s), (0.185 * s, 0.105 * s)], 1, (0, 0, 0), DARK, n=8, rot0=math.pi / 8)
    for i in range(bands):
        c.ring(1, (0, (0.02 + i * 0.03) * s, 0), 0.20 * s, 0.212 * s, 0.014 * s, LIGHT, n=8, rot0=math.pi / 8)
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        c.screw((0.155 * s * math.cos(a), 0.105 * s, 0.155 * s * math.sin(a)), 1, 1, 0.014 * s, 0.01 * s, LIGHT)
    # (0.22.2, Andre: "that weird little thing, remove it": the hydraulic hose is gone)
    # 0.11.0: rod and head are SEPARATE renderers (the plugin stretches the rod and raises the head together with the block above):
    # head = plate centered on its own origin, placed at (0, 0.225, 0); rod = 1 m cylinder (y 0..1) placed at the sleeve's mouth
    # (0, 0.105, 0) with y scale = 0.095 at rest (PostTransformMatrix in the game). Everything x s on the mini.
    hdr = Mesh()
    hdr.chamfered_box(-0.2 * s, 0.2 * s, -0.025 * s, 0.025 * s, -0.2 * s, 0.2 * s, MEDIUM, c=0.012 * s,
                        recesses={"+y": [centered_recess(x * s, z * s, 0.036 * s, 0.036 * s, 0.006 * s, BLACK, DARK) for x in (-0.15, 0.15) for z in (-0.15, 0.15)]
                                  + [centered_recess(0, 0, 0.16 * s, 0.16 * s, 0.004 * s, BODY, DARK)]})
    rod = Mesh()
    rod.cylinder(1, (0, 0.5, 0), 0.06 * s, 1.0, METAL, n=12)
    extras_ = [("Head", hdr, tuple(v * s for v in PISTON_HEAD_POS), (1, 1, 1)), ("Rod", rod, tuple(v * s for v in PISTON_ROD_POS), (1, PISTON_ROD_REST * s, 1))]
    kx, ky = PISTON_KNOB_S[s]
    extras_.append(knob_panel(c, (kx, ky, h - 0.006 * s), 1))   # 0.19.2: stroke knob
    # 0.12.1 (Andre: "show something visual on the pistons"): 3 status LEDs on the +Z panel — green = active, yellow = guide (parallel to
    # another piston), red = welded (it would close a loop / held by another path). Hidden; the plugin pushes out the state's one.
    zf = h - 0.014 * s   # bottom of the recessed panel (+Z)
    ly = PISTON_LED_Y * s
    for x, sfx in zip(PISTON_LED_XS[s], ("LedVerde", "LedAmarelo", "LedVermelho")):
        color = GREEN_LIGHT if sfx == "LedVerde" else YELLOW_LIGHT if sfx == "LedAmarelo" else LIGHT_COL
        c.ring(2, (x, ly, zf + 0.002 * s), 0.012 * s, 0.018 * s, 0.004 * s, BLACK, n=10)
        c.cylinder(2, (x, ly, zf + 0.0005 * s), 0.012 * s, 0.001 * s, BLACK, n=10)
        led = Mesh(); led.cylinder(2, (0, 0, 0), 0.011 * s, 0.016 * s, color, n=10, chamfer=0.002 * s)
        extras_.append((sfx, led, (x, ly, PISTON_LED_Z * s), (1, 1, 1)))
    if guide:
        g = Mesh(); side = 0.03 * s
        g.box(-side, side, 0.0, 1.0, -side, side, LIGHT)
        extras_.append(("Guide", g, (0, h, 0), (1, PISTON_GUIDE_REST, 1)))
    return c, p, extras_


def piston_tip():
    """0.20.0: Piston End (0.25 m): a block that marks how far the piston goes. Glues on all 6 faces. 0.22.1 (Andre: "too simple, change it
    a bit so it looks more original"): at the bottom a thick octagonal plate (where the rod's head rests) with the dark socket in the middle and
    4 screws; on the 4 sides a recessed panel with 3 dark ribs; on top a recessed cross target with the center pin."""
    c, p = Mesh(), Mesh()
    h = 0.125
    side = [centered_recess(0, 0, 0.19, 0.19, 0.004, PAINT, DARK, [centered_recess(u, 0, 0.018, 0.15, 0.006, BLACK, DARK) for u in (-0.05, 0.0, 0.05)])]
    cross_ = [centered_recess(0, 0, 0.19, 0.03, 0.004, DARK, DARK), centered_recess(0, 0, 0.03, 0.19, 0.004, DARK, DARK)]
    p.chamfered_box(-h, h, -h, h, -h, h, PAINT, c=0.01,
                      recesses={"-y": [centered_recess(0, 0, 0.23, 0.23, 0.016, DARK, DARK)], "+y": cross_,
                                "+x": side, "-x": side, "+z": side, "-z": side})
    # octagonal plate inside the bottom recess (1.6 cm): nothing goes past the block's box; dark socket and light ring at its bottom
    c.cylinder(1, (0, -h + 0.010, 0), 0.105, 0.012, MEDIUM, n=8, rot0=math.pi / 8, chamfer=0.003)
    c.ring(1, (0, -h + 0.0015, 0), 0.05, 0.075, 0.003, LIGHT, n=8, rot0=math.pi / 8)
    c.cylinder(1, (0, -h + 0.001, 0), 0.05, 0.002, BLACK, n=8, rot0=math.pi / 8)
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        c.screw((0.088 * math.cos(a), -h + 0.004, 0.088 * math.sin(a)), 1, -1, 0.009, 0.0035, LIGHT)
    # pin at the center of the target (on top)
    c.cylinder(1, (0, h - 0.004 + 0.002, 0), 0.012, 0.004, LIGHT, n=8, rot0=math.pi / 8)
    return c, p, []


def slip_ring(ports=None, w=0.5):
    """0.22.0 Slip Ring; 0.22.4 (Andre: "do it like the logic blocks, 2x1x2 ... normal and mini, both work for both parts, it's just to
    align better"): PLATE w x 0.125 x w (normal 0.5 = like the mini solar panel; mini 0.25 = like the logic blocks). Glues on all 6
    faces, goes on the moving piece. 4 pass-through ports, 2 on each opposite side (ports 1-2 on -X, 3-4 on +X). Top and bottom, the
    contact disc (dark cap with 3 light tracks, the same on both sides so it can be flipped); on the +-Z faces a light band."""
    c, p = Mesh(), Mesh()
    hx, hy = w / 2, 0.0625; k = w / 0.5
    band = [centered_recess(0, 0, 0.36 * k, 0.05, 0.003, PAINT, DARK, [centered_recess(0, 0, 0.3 * k, 0.018, 0.003, LIGHT, DARK)])]
    rec = {"-x": ports_on_face(c, ports, 0, -1, -hx), "+x": ports_on_face(c, ports, 0, 1, hx), "+z": band, "-z": band,
           "+y": [centered_recess(0, 0, 0.44 * k, 0.44 * k, 0.002, PAINT, DARK)], "-y": [centered_recess(0, 0, 0.44 * k, 0.44 * k, 0.002, PAINT, DARK)]}
    p.chamfered_box(-hx, hx, -hy, hy, -hx, hx, PAINT, c=0.004, recesses=rec)
    for sy in (1, -1):
        y = sy * (hy - 0.002)   # bottom of the face's recess
        # 0.42.5 (Andre: "a bit of z-fighting at the base of the slip ring on the new models"): the dark disc's face and the tracks' faces
        # were 0.5 mm apart — hidden while a block is glued on the ring, seen on the Arm Bearings with ring (the plate's faces show round the
        # stem and between the cheeks). The disc is 0.5 mm thick now and the tracks / centre stand 1.5 mm on it (still flush with the plate)
        c.cylinder(1, (0, y + sy * 0.00025, 0), 0.2 * k, 0.0005, DARK, n=16, rot0=math.pi / 16)
        for r0 in (0.065, 0.11, 0.155):
            c.ring(1, (0, y + sy * 0.00125, 0), r0 * k, (r0 + 0.02) * k, 0.0015, LIGHT, n=16, rot0=math.pi / 16)
        c.cylinder(1, (0, y + sy * 0.00125, 0), 0.025 * k, 0.0015, BLACK, n=8, rot0=math.pi / 8)
        for i in range(4):
            a = math.pi / 4 + i * math.pi / 2
            c.screw((0.185 * k * math.cos(a), y + sy * 0.00025, 0.185 * k * math.sin(a)), 1, sy, 0.008 * max(k, 0.75), 0.00175, LIGHT)
    return c, p, []


def piston_end(w=0.5):
    """0.22.4 (Andre: "do the same for the piston end, exactly the same"): Piston End as a PLATE w x 0.125 x w (normal 0.5 / mini 0.25), works with
    both pistons. Glues on all 6 faces. At the bottom (-Y, the face looking at the piston) the octagonal socket with 4 screws inside a dark
    recess; on top the cross target with the center pin; on the sides a panel with 3 ribs."""
    c, p = Mesh(), Mesh()
    hx, hy = w / 2, 0.0625; k = w / 0.5
    side = [centered_recess(0, 0, 0.38 * k, 0.07, 0.003, PAINT, DARK, [centered_recess(u * k, 0, 0.03 * k, 0.05, 0.004, BLACK, DARK) for u in (-0.1, 0.0, 0.1)])]
    cross_ = [centered_recess(0, 0, 0.38 * k, 0.04 * k, 0.003, DARK, DARK), centered_recess(0, 0, 0.04 * k, 0.38 * k, 0.003, DARK, DARK)]
    p.chamfered_box(-hx, hx, -hy, hy, -hx, hx, PAINT, c=0.004,
                      recesses={"-y": [centered_recess(0, 0, 0.44 * k, 0.44 * k, 0.012, DARK, DARK)], "+y": cross_,
                                "+x": side, "-x": side, "+z": side, "-z": side})
    c.cylinder(1, (0, -hy + 0.0075, 0), 0.2 * k, 0.009, MEDIUM, n=8, rot0=math.pi / 8, chamfer=0.002)   # socket plate (inside the recess)
    c.ring(1, (0, -hy + 0.0015, 0), 0.1 * k, 0.15 * k, 0.003, LIGHT, n=8, rot0=math.pi / 8)
    c.cylinder(1, (0, -hy + 0.001, 0), 0.1 * k, 0.002, BLACK, n=8, rot0=math.pi / 8)
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        c.screw((0.175 * k * math.cos(a), -hy + 0.0035, 0.175 * k * math.sin(a)), 1, -1, 0.012 * k, 0.003, LIGHT)
    c.cylinder(1, (0, hy - 0.003 + 0.0015, 0), 0.02 * k, 0.003, LIGHT, n=8, rot0=math.pi / 8)   # target pin
    return c, p, []


# ------------------------------------------------------------------ bearing (0.5 quarter: base glues at the bottom, top loose and turns)
# 0.23.0 (Andre: "add a data output ... on the side that has the knob but the opposite side, and move the LED more to the side ...
# the LED moves more to the center, it sits between the knob and the new data output ... a switch ... on the right of the knob"):
# the bearing's +Z panel now has, from left to right (seen from outside, +X on the left): the angle OUTPUT (port, cell
# +X of the bottom row), lock LED, servo knob and the degrees / -1..1 SWITCH. On the mini it doesn't all fit on one face: the output and the
# LED go to the +Z panel (with the knob) and the switch goes to the -Z face, in place of the second LED (which is gone).
BEARING_LED = (0.025, -0.16)   # (x, y) of the lock LED on the +Z panel (0.17.0; the plugin looks for this position)
BEARING_KNOB = (-0.12, -0.16)   # 0.19.2: servo angle knob (10..360 degrees, continuous), +Z panel
BEARING_SWITCH = (-0.205, -0.16)   # 0.23.0: switch of the angle output (on = degrees, off = -1..1)
PISTON_KNOB = (-0.12, -0.135)   # 0.19.2: stroke knob (10..100 %), +Z panel
PISTON_KNOB_S = {1.0: PISTON_KNOB, 0.5: (-0.07, -0.0675)}   # 0.20.0: Mini Piston (knob at real size)
BEARING_KNOB_S = {1.0: BEARING_KNOB, 0.5: (-0.065, -0.08)}; BEARING_LED_S = {1.0: BEARING_LED, 0.5: (0.065, -0.08)}   # 0.20.0: Mini Bearing
# 0.23.0: on the mini the two free cells are on the -X side, so the angle output goes to the -Z face (next to the pass-through one) and the
# +Z panel gets the LED (+X edge), switch (middle) and knob — the switch doesn't fit on the right of the knob on a 0.25 block.
BEARING_SWITCH_S = {1.0: BEARING_SWITCH, 0.5: (0.010, -0.08)}
BEARING_PANEL_S = {1.0: (-0.0625, 0.345), 0.5: (-0.010, 0.190)}
# 0.32.0 (a player, via Andre: "set the bearing's maximum and minimum angle separately"): a second knob = the servo's MIN side (how far a
# signal of -1 turns; the old knob is the MAX side, signal +1). Bearing: on the +Z panel between the LED and the max knob (seen from outside,
# +X on the left: output, LED, MIN, MAX, switch). Mini: the +Z panel is full, so it goes on the -X face (+X in the M version), centred on the
# base. The plugin tells the two knobs apart by position (Knobs.IsMinKnob).
# 0.32.10: the SPEED knob (this bearing's own servo speed; 0 = the config's), on the +X face (-X in the M version), centred in z. The plugin
# tells it from the others by position (Knobs.Role).
BEARING_SPEED_Y = {1.0: -0.16, 0.5: -0.0625}
BEARING_KNOB_MIN = (-0.042, -0.16)
MINI_KNOB_MIN_YZ = (-0.0625, -0.0625)   # 0.33.0: off the centre (was z 0) — the -X face's other cell is the side input
# 0.33.0 (a player, via Andre: "shift the connection ports to the side"; Andre: "a switch that opens the back ports or the side one ... the
# port that is not open closes"): ONE more servo input on the -X face, an input SWITCH on the +X face next to the SPEED knob (down = the
# bottom inputs, up = the side input) and two lids the plugin slides over the closed side (JointInputs.cs).
BEARING_SPEED_Z = -0.0625               # the SPEED knob moves off the centre (was z 0): the switch takes the other half
BEARING_SPRING_Z = -0.0625              # 0.38.13: the SPRING knob, -X face (the plain Bearing only, for now)
BEARING_COIL_Y = -0.045                 # 0.38.13: the torsion coil around the track (shown with the spring on)
ARM_COIL_Y = -0.09                      # 0.38.19: the Arm Bearing's coil, just above its lower base (the plugin finds both heights)
BEARING_INSW = {1.0: (-0.16, 0.0625), 0.5: (-0.0625, 0.0625)}   # (y, z) of the input switch on the +X face
LID_HIDE = 0.03                         # how far inside the block an open port's lid waits (behind the pocket's bottom, 2 cm deep)
def port_lid(m, axis_v, sign, at=(0.0, 0.0, 0.0)):
    """0.33.0: cap over a closed port — an octagon a little wider than the port's frame, 0.8 mm proud of the face (the plug's top is level
    with the face) and 3.2 mm into the pocket, with a dark dot in the middle. `at` = the port's point on the face, in the lid's own space."""
    c = list(at); c[axis_v] += sign * -0.0012
    m.cylinder(axis_v, c, 0.056, 0.004, MEDIUM, n=8, rot0=math.pi / 8, chamfer=0.0006)
    t = list(at); t[axis_v] += sign * 0.0008
    screw_hole(m, t, axis_v, sign, 0.013)
# 0.40.0 (Andre: "the blocks with more than 4 knobs and switches, where the model suffered to fit them: those leave the model, the Wrench
# has them; one switch, one knob stays, that is still vanilla"): suffixes of the controls NOT drawn on the model being built (set per block in
# models(); the helpers below then draw nothing and give None, which models() drops). Their values live on in knobs.txt under the same keys.
DROP = set()
def switch_side(c, pos, axis_v, scl=1.0, sfx="SwitchIn"):
    """0.33.0: switch_panel on a +-X face (axis_v = +1 face +X / -1 face -X): the rod is modeled along X (out of the face) and the prefab
    tilts it in Z — down = off, up = on."""
    if sfx in DROP: return None   # 0.40.0: this control left the model (the Wrench has it)
    x, y, z = pos
    lu, lv = 0.055 * scl, 0.034 * scl
    c.box(*sorted((x - axis_v * 0.004 * scl, x + axis_v * 0.0008)), y - lv / 2, y + lv / 2, z - lu / 2, z + lu / 2, DARK)
    c.box(*sorted((x - axis_v * 0.007 * scl, x + axis_v * 0.0004)), y - lv / 2 + 0.006 * scl, y + lv / 2 - 0.006 * scl, z - lu / 2 + 0.006 * scl, z + lu / 2 - 0.006 * scl, BLACK)
    sw = Mesh()
    sw.box(*sorted((axis_v * 0.004 * scl, axis_v * 0.019 * scl)), -0.0055 * scl, 0.0055 * scl, -0.009 * scl, 0.009 * scl, LIGHT)
    sw.box(*sorted((-axis_v * 0.002 * scl, axis_v * 0.006 * scl)), -0.008 * scl, 0.008 * scl, -0.011 * scl, 0.011 * scl, MEDIUM)
    return (sfx, sw, (x, y, z), (1, 1, 1), (0, 0, 0))
def knob_side(c, pos, axis_v, r=0.02, h=0.016, sfx="KnobMin"):
    """0.32.0: knob_panel on a +-X face (axis_v = +1 face +X / -1 face -X). The game turns it in X (_rotationMin (-150,0,0) / _rotationMax
    (150,0,0)); the pointer line is up (+Y) in the middle of the travel, like knob_panel's."""
    if sfx in DROP: return None   # 0.40.0: this control left the model (the Wrench has it)
    x, y, z = pos
    c.ring(0, (x + axis_v * 0.0008, y, z), r + 0.004, r + 0.011, 0.0016, DARK, n=16)
    knob = Mesh()
    knob.cylinder(0, (axis_v * 0.007, 0, 0), r, h, MEDIUM, n=12, chamfer=0.002)
    xt = axis_v * (0.007 + h / 2)
    knob.box(min(xt, xt + axis_v * 0.001), max(xt, xt + axis_v * 0.001), 0.003, r - 0.0025, -0.0022, 0.0022, LIGHT)
    return (sfx, knob, (x, y, z), (1, 1, 1), (0, 0, 0))   # (center x, width) of the +Z panel: makes room for the switch and gets out from under the output's pocket
def knob_panel(c, pos, axis_v, n_marks=0, r=0.02, h=0.016, sfx="Knob"):
    """0.19.2: knob lying on a vertical panel (axis = +1 panel +Z / -1 panel -Z): ring of marks on the panel + the knob (extra "Knob").
    0.19.3 (Andre: "the knob on the bearing is inside the model"): the game's EPC_Actionable_Knob WRITES the knob's rotation
    (lerp from _rotationMin to _rotationMax), so the rest rotation (90,0,0) was discarded and the knob had its axis in +Y, inside
    the block. Now the mesh is already modeled along Z (out of the panel) and the game turns it in Z: _rotationMin (0,0,-150) /
    _rotationMax (0,0,150) (gen_prefabs), without a rest rotation."""
    if sfx in DROP: return None   # 0.40.0: this control left the model (the Wrench has it)
    x, y, z = pos
    c.ring(2, (x, y, z + axis_v * 0.0008), r + 0.004, r + 0.011, 0.0016, DARK, n=16)
    knob = Mesh()
    knob.cylinder(2, (0, 0, axis_v * 0.007), r, h, MEDIUM, n=12, chamfer=0.002)
    zt = axis_v * (0.007 + h / 2)
    knob.box(-0.0022, 0.0022, 0.003, r - 0.0025, min(zt, zt + axis_v * 0.001), max(zt, zt + axis_v * 0.001), LIGHT)   # pointer line (up in the middle of the travel)
    return (sfx, knob, (x, y, z), (1, 1, 1), (0, 0, 0))
def switch_panel(c, pos, axis_v, scl=1.0, sfx="Switch"):
    """0.23.0: two-position switch on a vertical panel (axis = +1 panel +Z / -1 panel -Z). It's the game's ActionableToggle — the
    same as the Datameter's Input Switch and the mini thruster's reverse button: the game writes the rod's pose (_buttonTransformOn/Off),
    so the rod is modeled along Z (out of the panel) and the prefab tilts it in X."""
    if sfx in DROP: return None   # 0.40.0: this control left the model (the Wrench has it)
    x, y, z = pos
    lu, lv = 0.055 * scl, 0.034 * scl
    c.box(x - lu / 2, x + lu / 2, y - lv / 2, y + lv / 2, z - axis_v * 0.004 * scl, z + axis_v * 0.0008, DARK)
    c.box(x - lu / 2 + 0.006 * scl, x + lu / 2 - 0.006 * scl, y - lv / 2 + 0.006 * scl, y + lv / 2 - 0.006 * scl,
            z - axis_v * 0.007 * scl, z + axis_v * 0.0004, BLACK)
    sw = Mesh()
    # (the rod starts INSIDE the foot so no faces are left touching — check_mesh)
    sw.box(-0.009 * scl, 0.009 * scl, -0.0055 * scl, 0.0055 * scl, *sorted((axis_v * 0.004 * scl, axis_v * 0.019 * scl)), color=LIGHT)
    sw.box(-0.011 * scl, 0.011 * scl, -0.008 * scl, 0.008 * scl, *sorted((-axis_v * 0.002 * scl, axis_v * 0.006 * scl)), color=MEDIUM)
    return (sfx, sw, (x, y, z), (1, 1, 1), (0, 0, 0))


GYRO_GREEN = (56, 168, 96, 54)   # 0.19.14: Gyro Bearing ring
BEARING_RING_Y = 0.1875   # 0.31.36: centre of the built-in ring plate of SC_BearingRing (block y 0.125..0.25); the plugin (RingVisual.RingY) looks for the two ring renderers at (0, this, 0)
def bearing(ports=None, spin=False, s=1.0, ring=False, spring=False):
    """s = scale (1 = 0.5 m; 0.5 = Mini Bearing / Mini Gyro Bearing of 0.25 m, 0.20.0 — a single input, knob and LED at real size).
    ring (0.31.36, Andre: "a bearing with the slip ring built in", s = 1 only): the still disc stops at y 0.124 and the top quarter of the
    block (y 0.125..0.25) is a Slip Ring plate (slip_ring(), the same look as SC_SlipRing) with the 4 ring ports on its +-X faces. The plate
    is two EXTRA renderers ("Ring", "RingPaint", the last two, placed at (0, BEARING_RING_Y, 0)): the plugin draws them (and the 4 plugs)
    turned with the piece on top. A hidden still core inside the plate gives that row its collider (the plate itself turns: no hull)."""
    c, p = Mesh(), Mesh()
    h = 0.25 * s
    rec_y = ports_on_face(c, ports, 1, -1, -h)   # the inputs are on the bottom face
    # 0.22.0 (Andre: "add more ports to the bearing ... on the sides, keep the 4 bottom ports that are only for movement intact,
    # and add 4 more on the side opposite the knob"): PASS-THROUGH ports (slip ring) on the -Z face of the base. On the bearing they fit in the bottom
    # row (the base only goes up to y -0.04); the -Z panel and LED go away (the lock LED stays only on the +Z panel). On the mini the base is 8.5 cm
    # tall: the pocket (11.2 cm) is cut at the top of the base — the plug sticks out a bit, out of the track's way.
    rec_zn = ports_on_face(c, ports, 2, -1, -h, frame=s >= 1)
    rec_zp = ports_on_face(c, ports, 2, 1, h, frame=s >= 1)   # 0.23.0: angle output on the knob's face
    # 0.33.0: the side input, on the -X face (only the base's own ports: the ring plate's +-X ports are drawn by slip_ring())
    rec_xn = ports_on_face(c, [q for q in (ports or []) if q[0][1] < 0], 0, -1, -h, frame=s >= 1)
    side = [centered_recess(-0.16 * s, 0, 0.09 * s, 0.32 * s, 0.006 * s, PAINT, DARK, [centered_recess(-0.16 * s, z * s, 0.05 * s, 0.02 * s, 0.012 * s, BLACK, DARK) for z in (-0.1, -0.05, 0, 0.05, 0.1)])]
    # 0.22.0: on the mini the base rises from -0.04 to -0.025 (the side port's plug, 7 cm, fits inside) and the track gets 2 cm
    # 0.22.2 (Andre: "make the mini bearing's base just a little taller"): on the mini the base goes up to y 0 (the side port's pocket, down to -0.0065, fits
    # entirely) and the disc starts 4 mm above (y0d); the track sits in those 4 mm
    base_top = -0.08 * s if s >= 1 else 0.0
    y0d = -0.01 * s if s >= 1 else 0.004
    # 0.32.0: on the mini the -X face gets the panel of the MIN knob instead of the vents
    side_mx = side if s >= 1 else [centered_recess(MINI_KNOB_MIN_YZ[0], MINI_KNOB_MIN_YZ[1], 0.075, 0.075, 0.006 * s, PAINT, DARK)]
    # 0.33.0: with the side input the bearing's -X vents shrink to the half the port leaves free (3 slots); the mini's MIN knob shares the face
    if rec_xn and s >= 1 and spring: side_mx = rec_xn + [centered_recess(-0.16, BEARING_SPRING_Z, 0.09, 0.09, 0.006, PAINT, DARK)]   # 0.38.13: the panel of the input switch (0.38.14; the SPRING knob went to +X)
    elif rec_xn and s >= 1: side_mx = rec_xn + [centered_recess(-0.16, -0.0925, 0.09, 0.125, 0.006, PAINT, DARK, [centered_recess(-0.16, z, 0.05, 0.02, 0.012, BLACK, DARK) for z in (-0.1325, -0.0925, -0.0525)])]
    elif rec_xn: side_mx = rec_xn + side_mx
    # 0.32.10 (a player, via Andre: "the bearing settings should be on it"): the +X face gets the SPEED knob's panel — on the bearing the vent panel
    # keeps its two outer slots, on the mini a square panel like the MIN knob's on the other side
    sy_ = BEARING_SPEED_Y[s]
    # 0.33.0: one panel for the SPEED knob (z -0.0625) and the input switch (z +0.0625); on the bearing the two outer vent slots stay
    side_px = ([centered_recess(sy_, 0, 0.09, 0.32, 0.006, PAINT, DARK, [centered_recess(sy_, z, 0.05, 0.02, 0.012, BLACK, DARK) for z in (-0.135, 0.135)])] if s >= 1
               else [centered_recess(sy_, 0.0, 0.075, 0.2, 0.006 * s, PAINT, DARK)])
    p.chamfered_box(-h, h, -h, base_top, -h, h, PAINT, top=0.015 * s, base=0.006 * s, vert=0.015 * s,
                      recesses={"-y": rec_y, "+x": side_px, "-x": side_mx,
                                "+z": rec_zp + [centered_recess(BEARING_PANEL_S[s][0], -0.16 * s, BEARING_PANEL_S[s][1], 0.09 * s, 0.006 * s, PAINT, DARK)],
                                "-z": rec_zn})
    # track: dark outer ring, inner ring, balls in the middle (from the top of the base to the disc: y -0.08..-0.01 on the bearing; -0.025..-0.005 on the mini)
    yp0, yp1 = base_top, y0d; ypc, yph = (yp0 + yp1) / 2, yp1 - yp0
    c.ring(1, (0, ypc, 0), 0.20 * s, 0.245 * s, yph, DARK, n=16, rot0=math.pi / 16, chamfer=min(0.008 * s, yph * 0.2))
    c.ring(1, (0, ypc, 0), 0.10 * s, 0.185 * s, yph, BODY, n=16, rot0=math.pi / 16, chamfer=min(0.006 * s, yph * 0.2))
    for i in range(12):
        a = 2 * math.pi * i / 12
        c.sphere((0.1925 * s * math.cos(a), -0.02 * s if s >= 1 else ypc, 0.1925 * s * math.sin(a)), 0.02 * s if s >= 1 else 0.004, LIGHT, n=8, m=4)
    # top disc (paintable) + dark cap with screw holes and a hub
    if ring:
        # 0.31.36: short disc (top at y 0.124, 1 mm under the ring plate); no screw holes and no hub (the plate covers them)
        yt = 0.124
        p.lathe([(0.19, y0d), (0.225, y0d + 0.03), (0.225, yt - 0.05), (0.205, yt - 0.03)], 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16)
        c.cylinder(1, (0, yt - 0.015, 0), 0.215, 0.03, MEDIUM, n=16, rot0=math.pi / 16, chamfer=0.008)
        # hidden still core (y 0.128..0.2475, r 0.20: inside the plate — its port pockets end at |x| 0.23, its top/bottom recesses at
        # y 0.248 / 0.127): only there so gen_meshes.hulls gives the ring row a collider that does not turn
        c.cylinder(1, (0, 0.18775, 0), 0.20, 0.1195, BLACK, n=16, rot0=math.pi / 16)
    else:
        p.lathe([(0.19 * s, y0d), (0.225 * s, y0d + 0.03 * s), (0.225 * s, 0.20 * s), (0.205 * s, 0.22 * s)], 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16)
        c.cylinder(1, (0, 0.235 * s, 0), 0.215 * s, 0.03 * s, MEDIUM, n=16, rot0=math.pi / 16, chamfer=0.008 * s)
        for i in range(6):
            a = math.pi / 6 + i * math.pi / 3
            screw_hole(c, (0.16 * s * math.cos(a), 0.25 * s, 0.16 * s * math.sin(a)), 1, 1, 0.016 * s)
        c.cylinder(1, (0, 0.2503 * s, 0), 0.06 * s, 0.0006, BODY, n=8, rot0=math.pi / 8)
    if ring: spin_arrows(c, 0.2255, 0.047, wid=0.009)   # 0.31.36: the arrows fit on what is left of the disc's side (y 0.02..0.074)
    elif spin:
        # 0.19.14: Gyro Bearing — instead of the arrows, a green ring on the side of the disc (the horizon line) and one on the track:
        # the top side aims by itself to stay level, it has no turning "direction"
        c.ring(1, (0, 0.11 * s, 0), 0.2255 * s, 0.2295 * s, 0.014 * s, GYRO_GREEN, n=16, rot0=math.pi / 16)
        c.ring(1, (0, (-0.045 + 0.036) * s if s >= 1 else yp1 - 0.001, 0), 0.20 * s, 0.245 * s, 0.006 * s if s >= 1 else 0.0015, GYRO_GREEN, n=16, rot0=math.pi / 16)
    else: spin_arrows(c, 0.2255 * s, 0.11 * s, wid=0.009 * s)
    # 0.17.0 (Andre: "lock the bearings and show the locked bearing visually"): red LED on the base's +Z/-Z panels (like the
    # recoupler's): hidden 2 cm inside, the plugin pushes it out when its shaft network locks (opposite signals)
    # 0.23.0: a single LED (on the +Z panel, between the angle output and the knob); on the mini the second LED left so the switch fits on the -Z face
    extras_ = []
    lx, ly = BEARING_LED_S[s]
    zf = h - 0.006 * s
    c.ring(2, (lx, ly, zf + 0.002 * s), 0.012 * s, 0.02 * s, 0.004 * s, BLACK, n=8, rot0=math.pi / 8)
    c.cylinder(2, (lx, ly, zf + 0.0005 * s), 0.012 * s, 0.001 * s, BLACK, n=8, rot0=math.pi / 8)
    led = Mesh(); led.cylinder(2, (0, 0, 0), 0.011 * s, 0.016 * s, LIGHT_COL, n=8, rot0=math.pi / 8, chamfer=0.003 * s)
    extras_.append(("LedA", led, (lx, ly, zf - 0.02 * s), (1, 1, 1)))
    kx, ky = BEARING_KNOB_S[s]
    extras_.append(knob_panel(c, (kx, ky, h - 0.006 * s), 1))   # 0.19.2: servo angle knob
    sx, sy = BEARING_SWITCH_S[s]
    extras_.append(switch_panel(c, (sx, sy, h - 0.006 * s), 1, 1.0 if s >= 1 else 0.85))
    # 0.32.0: the MIN knob (after the switch: the extras before it keep their order)
    if s >= 1: extras_.append(knob_panel(c, (BEARING_KNOB_MIN[0], BEARING_KNOB_MIN[1], h - 0.006 * s), 1, sfx="KnobMin"))
    else: extras_.append(knob_side(c, (-(h - 0.006 * s), MINI_KNOB_MIN_YZ[0], MINI_KNOB_MIN_YZ[1]), -1))
    extras_.append(knob_side(c, (h - 0.006 * s, BEARING_SPEED_Y[s], BEARING_SPEED_Z), 1, sfx="KnobSpeed"))   # 0.32.10: the SPEED knob (+X face; before the ring extras)
    # 0.33.0: the input switch (+X face) and the two lids. LidSide rests CLOSED on the side input (the switch starts on the bottom inputs);
    # LidDown — one cap per bottom input — rests hidden LID_HIDE inside the block. The plugin slides them (JointInputs.cs).
    side_in = [q for q in (ports or []) if q[1] == 1 and q[0][1] < 0]
    if side_in:
        # 0.38.14 (Andre: "put the side port's switch next to the side port, take the knob to the other side"): on the Bearing with the SPRING
        # knob the input switch sits on the -X face, by the side input, and the SPRING knob on the +X face where the switch was
        if spring and s >= 1: extras_.append(switch_side(c, (-(h - 0.006), BEARING_INSW[s][0], BEARING_SPRING_Z), -1, 1.0))   # 0.38.19: + Gyro Bearing and Bearing with Slip Ring
        else: extras_.append(switch_side(c, (h - 0.006 * s, BEARING_INSW[s][0], BEARING_INSW[s][1]), 1, 1.0 if s >= 1 else 0.85))
        lid = Mesh(); port_lid(lid, 0, -1)
        extras_.append(("LidSide", lid, (-h, side_in[0][0][1], side_in[0][0][2]), (1, 1, 1)))
        down = Mesh()
        for q in ports:
            if q[1] == 3: port_lid(down, 1, -1, (q[0][0], 0.0, q[0][2]))
        extras_.append(("LidDown", down, (0.0, -h + LID_HIDE, 0.0), (1, 1, 1)))
    if spring and s >= 1:
        # 0.38.13 (Andre: "a spring mode on the bearings, with the suspension built into the block when it is on"): the SPRING knob on the -X face
        # (where the vents were, mirroring the SPEED knob) and a torsion coil around the track, drawn only while the spring is on (the plugin
        # hides it otherwise). The coil sits at (0, BEARING_COIL_Y, 0); the plugin finds it there.
        extras_.append(knob_side(c, (h - 0.006, -0.16, BEARING_INSW[s][1]), 1, sfx="KnobSpring"))
        coil = Mesh(); R, rw, turns, L = 0.2475, 0.0025, 4.0, 0.06
        n = int(turns * 24); pts = []
        for k in range(n + 1):
            t = k / n; a = 2 * math.pi * turns * t
            pts.append((R * math.cos(a), -L / 2 + rw + (L - 2 * rw) * t, R * math.sin(a)))
        coil.tube(pts, rw, SPRING, n=6, elbows=False)
        extras_.append(("Coil", coil, (0.0, BEARING_COIL_Y, 0.0), (1, 1, 1)))
    if ring:
        # 0.31.36: the ring plate = slip_ring() as it is, with the +-X ports brought to the plate's own space. Two extras, ALWAYS the last two.
        rb, rp, _ = slip_ring([((q[0], q[1] - BEARING_RING_Y, q[2]), d, t) for q, d, t in (ports or []) if d in (0, 1) and q[1] > 0], 0.5)   # 0.33.0: q[1] > 0 = the ring plate's own ports, not the base's side input
        extras_.append(("Ring", rb, (0, BEARING_RING_Y, 0), (1, 1, 1)))
        extras_.append(("RingPaint", rp, (0, BEARING_RING_Y, 0), (1, 1, 1)))
    return c, p, extras_


# ------------------------------------------------------------------ 0.36.0 Arm Bearing (Andre: "a new bearing, with the 'head' coming out
# to the sides, like a T ... it is basically two bearings in one, only with a moving stem at a set angle"; his form: the stem stands upright
# in the garage and leans towards the block's front, 4x4x4 if it fits, the pass-through ports the bearing already has, everything the
# bearing accepts, normal + M). The BASE is the Bearing's (same ports, panels, knobs, switches, LED and lids at the same places, so the
# plugin finds them the same way) but 2.5 cm lower. On it a yoke: two cheeks and a pedestal. The ARM — hub, post and the head (the disc and
# cap of a bearing, a bit smaller) — is two extras at the pivot (0, ARM_PIVOT_Y, 0) that ArmBearing.cs turns about X. With the arm upright
# the head's face is the block's top face (on the grid, to glue blocks). -X cheek: the arm's input (z +) and its angle output (z -);
# +X cheek: the arm's MAX (z +) and MIN (z -) knobs.
# What swings — the head and whatever is glued on it — stays at 0.19 m or more from the pivot axis along the arm; the cheeks and the
# pedestal stay inside that, so only the base's own top edge limits a wide load (a 0.5 m block on the head reaches about 70 degrees).
ARM_PIVOT_Y = 0.0   # 0.37.1 (Andre: "the arm bearing clipping its neighbour joint"): was 0.06, so at 90 degrees the head's face stopped 6 cm INSIDE the block's own cell and a wide load cut into the base and into whatever sat under it. At the centre the arm is 0.25 long: leaned 90 degrees the load sits exactly where it would if glued to the side face
ARM_LEN = 0.25 - ARM_PIVOT_Y
ARM_BASE_TOP = -0.105
ARM_PORT_Y = 0.0625
ARM_KNOB_Y = 0.0625
ARM_VIS_Y = 0.004   # 0.37.1: where the two arm renderers sit (the plugin finds them by this height: at 0 they would be mistaken for the body); their meshes are modeled this much lower, so at rest the drawing is exact
ARM_HEAD_R = 0.098   # 0.37.1: the head's radius (was 0.152): lying at 90 degrees it must stay above the base's top (ARM_BASE_TOP)
ARM_CHEEK = (0.19, 0.155, 0.125)   # the cheeks: inner |x|, top y, half width in z
RING_ARM_CHEEK_TOP = 0.118   # 0.42.4: with the built-in ring the cheeks stop under the ring plate (which starts at y 0.125)
def ring_plate(ports, extras_):
    """0.42.4 (2Cent: "the slip ring positioned inside the arm bearing (or any other type of bearing)"): the ring plate of the Bearing with
    Slip Ring — slip_ring() as it is, the +-X ports of the top quarter brought to the plate's own space — as two extras ("Ring",
    "RingPaint") at (0, BEARING_RING_Y, 0), ALWAYS the last two. The plugin (RingVisual) finds them by that place and draws them with the
    head: turned on the Bearing, turned and leaned on the Arm Bearings (the pivot is the block's centre)."""
    rb, rp, _ = slip_ring([((q[0], q[1] - BEARING_RING_Y, q[2]), d, t) for q, d, t in (ports or []) if d in (0, 1) and q[1] > 0.1], 0.5)
    extras_.append(("Ring", rb, (0, BEARING_RING_Y, 0), (1, 1, 1)))
    extras_.append(("RingPaint", rp, (0, BEARING_RING_Y, 0), (1, 1, 1)))
def arm_bearing(ports=None, ring=False):
    c, p = Mesh(), Mesh()
    h, s = 0.25, 1.0
    base_ports = [q for q in (ports or []) if q[0][1] < 0]
    arm_ports = [q for q in (ports or []) if 0 < q[0][1] < 0.1]   # 0.42.4: the ring plate's own ports (y 0.1875) are drawn by ring_plate()
    rec_y = ports_on_face(c, base_ports, 1, -1, -h)
    rec_zn = ports_on_face(c, base_ports, 2, -1, -h)
    rec_zp = ports_on_face(c, base_ports, 2, 1, h)
    rec_xn = ports_on_face(c, base_ports, 0, -1, -h)
    side = [centered_recess(-0.16, 0, 0.09, 0.32, 0.006, PAINT, DARK, [centered_recess(-0.16, z, 0.05, 0.02, 0.012, BLACK, DARK) for z in (-0.1, -0.05, 0, 0.05, 0.1)])]
    side_mx = side
    if rec_xn: side_mx = rec_xn + [centered_recess(-0.16, BEARING_SPRING_Z, 0.09, 0.09, 0.006, PAINT, DARK)]   # 0.38.19: the input switch's panel (the SPRING knob took its place on +X)
    sy_ = BEARING_SPEED_Y[s]
    side_px = [centered_recess(sy_, 0, 0.09, 0.32, 0.006, PAINT, DARK, [centered_recess(sy_, z, 0.05, 0.02, 0.012, BLACK, DARK) for z in (-0.135, 0.135)])]
    rec_xp = ports_on_face(c, base_ports, 0, 1, h)   # 0.41.0: the arm's ports moved down to the +X face
    if rec_xp: side_px = rec_xp
    p.chamfered_box(-h, h, -h, ARM_BASE_TOP, -h, h, PAINT, top=0.005, base=0.006, vert=0.015,
                      recesses={"-y": rec_y, "+x": side_px, "-x": side_mx,
                                "+z": rec_zp + [centered_recess(BEARING_PANEL_S[s][0], -0.16, BEARING_PANEL_S[s][1], 0.09, 0.006, PAINT, DARK)],
                                "-z": rec_zn})
    # the yoke
    xi, yt, zc = ARM_CHEEK
    if ring: yt = RING_ARM_CHEEK_TOP
    rec_arm = ports_on_face(c, arm_ports, 0, -1, -h)
    p.chamfered_box(-h, -xi, ARM_BASE_TOP - 0.001, yt, -zc, zc, PAINT, top=0.035, base=0.0, vert=0.012, recesses={"-x": rec_arm})
    p.chamfered_box(xi, h, ARM_BASE_TOP - 0.001, yt, -zc, zc, PAINT, top=0.035, base=0.0, vert=0.012,
                    recesses={"+x": [centered_recess(ARM_KNOB_Y, 0, 0.075, 0.2, 0.006, PAINT, DARK)] if "KnobArmMax" not in DROP else []})
    c.chamfered_box(-xi, xi, ARM_BASE_TOP - 0.001, ARM_PIVOT_Y - 0.062, -0.085, 0.085, DARK, top=0.012, base=0.0, vert=0.01)       # pedestal under the hub
    for zz in (-0.17, 0.17):                                                                                          # two rails on the base's top
        c.chamfered_box(-0.2, 0.2, ARM_BASE_TOP - 0.001, ARM_BASE_TOP + 0.012, zz - 0.02, zz + 0.02, BODY, top=0.004, base=0.0, vert=0.004)
    for sx in (-1, 1):                                                                                                # the pin's nuts, inside the cheeks
        c.cylinder(0, (sx * (xi - 0.004), ARM_PIVOT_Y, 0), 0.036, 0.008, LIGHT, n=6)
    extras_ = []
    lx, ly = BEARING_LED_S[s]
    zf = h - 0.006
    c.ring(2, (lx, ly, zf + 0.002), 0.012, 0.02, 0.004, BLACK, n=8, rot0=math.pi / 8)
    c.cylinder(2, (lx, ly, zf + 0.0005), 0.012, 0.001, BLACK, n=8, rot0=math.pi / 8)
    led = Mesh(); led.cylinder(2, (0, 0, 0), 0.011, 0.016, LIGHT_COL, n=8, rot0=math.pi / 8, chamfer=0.003)
    extras_.append(("LedA", led, (lx, ly, zf - 0.02), (1, 1, 1)))
    kx, ky = BEARING_KNOB_S[s]
    extras_.append(knob_panel(c, (kx, ky, h - 0.006), 1))
    sx_, sy2 = BEARING_SWITCH_S[s]
    extras_.append(switch_panel(c, (sx_, sy2, h - 0.006), 1, 1.0))
    extras_.append(knob_panel(c, (BEARING_KNOB_MIN[0], BEARING_KNOB_MIN[1], h - 0.006), 1, sfx="KnobMin"))
    extras_.append(knob_side(c, (h - 0.006, BEARING_SPEED_Y[s], BEARING_SPEED_Z), 1, sfx="KnobSpeed"))
    side_in = [q for q in base_ports if q[1] == 1]
    if side_in:
        extras_.append(switch_side(c, (-(h - 0.006), BEARING_INSW[s][0], BEARING_SPRING_Z), -1, 1.0))   # 0.38.19: by the side input, like the Bearing's
        lid = Mesh(); port_lid(lid, 0, -1)
        extras_.append(("LidSide", lid, (-h, side_in[0][0][1], side_in[0][0][2]), (1, 1, 1)))
        down = Mesh()
        for q in base_ports:
            if q[1] == 3: port_lid(down, 1, -1, (q[0][0], 0.0, q[0][2]))
        extras_.append(("LidDown", down, (0.0, -h + LID_HIDE, 0.0), (1, 1, 1)))
    # 0.38.19: the SPRING knob (+X face, where the input switch was) and a torsion coil just above the lower base (it shows through
    # between the cheeks and the rails; drawn only with the spring on)
    extras_.append(knob_side(c, (h - 0.006, -0.16, BEARING_INSW[s][1]), 1, sfx="KnobSpring"))
    coil = Mesh(); R, rw, turns, Lc = 0.2475, 0.0025, 2.0, 0.03
    n = int(turns * 24); pts = []
    for k in range(n + 1):
        t = k / n; a = 2 * math.pi * turns * t
        pts.append((R * math.cos(a), -Lc / 2 + rw + (Lc - 2 * rw) * t, R * math.sin(a)))
    coil.tube(pts, rw, SPRING, n=6, elbows=False)
    extras_.append(("Coil", coil, (0.0, ARM_COIL_Y, 0.0), (1, 1, 1)))
    # the arm's own knobs (+X cheek)
    extras_.append(knob_side(c, (h - 0.006, ARM_KNOB_Y, 0.0625), 1, sfx="KnobArmMax"))
    extras_.append(knob_side(c, (h - 0.006, ARM_KNOB_Y, -0.0625), 1, sfx="KnobArmMin"))
    # the arm, in the pivot's own space (y up along the arm): ALWAYS the last two extras
    L = ARM_LEN
    am = Mesh()
    am.cylinder(0, (0, 0, 0), 0.05, 2 * xi - 0.03, DARK, n=16, chamfer=0.006)                     # hub on the pin
    for sx in (-1, 1): am.ring(0, (sx * (xi - 0.04), 0, 0), 0.05, 0.06, 0.02, MEDIUM, n=16, chamfer=0.003)
    am.cylinder(1, (0, (0.03 + L - 0.07) / 2, 0), 0.048, L - 0.07 - 0.03, BODY, n=16, chamfer=0.004)   # post
    am.ring(1, (0, 0.066, 0), 0.048, 0.056, 0.012, MEDIUM, n=16, chamfer=0.002)
    if not ring:   # 0.42.4: with the built-in ring the plate is the head's face (the cap would sit in the plate's top)
        am.cylinder(1, (0, L - 0.015, 0), ARM_HEAD_R, 0.03, MEDIUM, n=16, rot0=math.pi / 16, chamfer=0.008)       # cap: its top is the head's face
        for i in range(6):
            a = math.pi / 6 + i * math.pi / 3
            screw_hole(am, (0.07 * math.cos(a), L, 0.07 * math.sin(a)), 1, 1, 0.011)
        am.cylinder(1, (0, L + 0.0003, 0), 0.036, 0.0006, BODY, n=8, rot0=math.pi / 8)
    ap = Mesh()
    ap.lathe([(0.05, L - 0.085), (ARM_HEAD_R + 0.006, L - 0.055), (ARM_HEAD_R + 0.006, L - 0.03), (ARM_HEAD_R - 0.008, L - 0.028)], 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16)
    am2, ap2 = Mesh(), Mesh(); am2.merge(am, (0, -ARM_VIS_Y, 0)); ap2.merge(ap, (0, -ARM_VIS_Y, 0))
    extras_.append(("Arm", am2, (0.0, ARM_PIVOT_Y + ARM_VIS_Y, 0.0), (1, 1, 1)))
    extras_.append(("ArmPaint", ap2, (0.0, ARM_PIVOT_Y + ARM_VIS_Y, 0.0), (1, 1, 1)))
    if ring: ring_plate(ports, extras_)
    return c, p, extras_



# ------------------------------------------------------------------ 0.38.20 Arm Bearing 3-Axis (Andre's form: D1 b "a ball (joystick)", D2 a
# two inputs with MAX/MIN each, D3 two angle outputs, D4 the SPRING knob counts for all 3 turns, D5 "Arm Bearing 3-Axis", D6 normal + M).
# The Bearing's base, taller: its lower row (y -0.1875) keeps everything the Bearing has at the same places (4 inputs underneath, 4
# pass-through on -Z, the +Z panel, SPEED + SPRING on +X, side input + its switch on -X); the upper row (y -0.0625) holds the stem's own:
# -X the forward/back input (z +) and its angle output (z -), -Z the sideways input (x -) and its output (x +), +X the FORWARD (z +) and
# BACK (z -) knobs, +Z the RIGHT (x +) and LEFT (x -) knobs. On top a cup with the ball; the stem rises from the ball (two extras at the
# pivot, the last two, turned by the plugin about X and Z).
ARM3_BASE_TOP = -0.08   # 0.41.0: the Bearing's height (was 0: a second row for the stem's ports and knobs)
ARM3_PIVOT_Y = 0.0
ARM3_ROW2 = -0.0625
ARM3_BALL_R = 0.072
def arm3_bearing(ports=None, ring=False):
    c, p = Mesh(), Mesh()
    h, s = 0.25, 1.0
    base_ports = [q for q in (ports or []) if q[0][1] < -0.1]
    arm_ports = [q for q in (ports or []) if -0.1 < q[0][1] < 0.1]   # 0.42.4: not the ring plate's (y 0.1875, ring_plate())
    allp = base_ports + arm_ports
    rec_y = ports_on_face(c, allp, 1, -1, -h)
    rec_zn = ports_on_face(c, allp, 2, -1, -h)
    rec_zp = ports_on_face(c, allp, 2, 1, h)
    rec_xn = ports_on_face(c, allp, 0, -1, -h)
    sy_ = BEARING_SPEED_Y[s]; y2 = ARM3_ROW2
    side_px = ports_on_face(c, allp, 0, 1, h)   # 0.41.0: the stem's forward/back ports
    side_mx = rec_xn + [centered_recess(-0.16, BEARING_SPRING_Z, 0.09, 0.09, 0.006, PAINT, DARK)]
    p.chamfered_box(-h, h, -h, ARM3_BASE_TOP, -h, h, PAINT, top=0.01, base=0.006, vert=0.015,
                      recesses={"-y": rec_y, "+x": side_px, "-x": side_mx,
                                "+z": rec_zp + [centered_recess(BEARING_PANEL_S[s][0], -0.16, BEARING_PANEL_S[s][1], 0.09, 0.006, PAINT, DARK)],
                                "-z": rec_zn})
    # the cup (still, on the base) and the coil around it
    c.lathe([(0.105, ARM3_BASE_TOP - 0.001), (0.13, ARM3_BASE_TOP + 0.004), (0.12, ARM3_BASE_TOP + 0.04), (0.075, ARM3_BASE_TOP + 0.052)], 1, (0, 0, 0), DARK, n=24)   # 0.41.0: taller (the ball stays at the block's centre)
    c.ring(1, (0, ARM3_BASE_TOP + 0.002, 0), 0.13, 0.17, 0.004, MEDIUM, n=24, chamfer=0.001)
    for i in range(8):
        a = math.pi / 8 + i * math.pi / 4
        screw_hole(c, (0.15 * math.cos(a), ARM3_BASE_TOP + 0.0045, 0.15 * math.sin(a)), 1, 1, 0.008)
    extras_ = []
    lx, ly = BEARING_LED_S[s]
    zf = h - 0.006
    c.ring(2, (lx, ly, zf + 0.002), 0.012, 0.02, 0.004, BLACK, n=8, rot0=math.pi / 8)
    c.cylinder(2, (lx, ly, zf + 0.0005), 0.012, 0.001, BLACK, n=8, rot0=math.pi / 8)
    led = Mesh(); led.cylinder(2, (0, 0, 0), 0.011, 0.016, LIGHT_COL, n=8, rot0=math.pi / 8, chamfer=0.003)
    extras_.append(("LedA", led, (lx, ly, zf - 0.02), (1, 1, 1)))
    kx, ky = BEARING_KNOB_S[s]
    extras_.append(knob_panel(c, (kx, ky, h - 0.006), 1))
    sx_, sy2 = BEARING_SWITCH_S[s]
    extras_.append(switch_panel(c, (sx_, sy2, h - 0.006), 1, 1.0))
    extras_.append(knob_panel(c, (BEARING_KNOB_MIN[0], BEARING_KNOB_MIN[1], h - 0.006), 1, sfx="KnobMin"))
    extras_.append(knob_side(c, (h - 0.006, BEARING_SPEED_Y[s], BEARING_SPEED_Z), 1, sfx="KnobSpeed"))
    side_in = [q for q in base_ports if q[1] == 1]
    if side_in:
        extras_.append(switch_side(c, (-(h - 0.006), BEARING_INSW[s][0], BEARING_SPRING_Z), -1, 1.0))
        lid = Mesh(); port_lid(lid, 0, -1)
        extras_.append(("LidSide", lid, (-h, side_in[0][0][1], side_in[0][0][2]), (1, 1, 1)))
        down = Mesh()
        for q in base_ports:
            if q[1] == 3: port_lid(down, 1, -1, (q[0][0], 0.0, q[0][2]))
        extras_.append(("LidDown", down, (0.0, -h + LID_HIDE, 0.0), (1, 1, 1)))
    extras_.append(knob_side(c, (h - 0.006, -0.16, BEARING_INSW[s][1]), 1, sfx="KnobSpring"))
    coil = Mesh(); R, rw, turns, Lc = 0.1425, 0.0025, 2.0, 0.026
    n = int(turns * 24); pts = []
    for k in range(n + 1):
        t = k / n; a = 2 * math.pi * turns * t
        pts.append((R * math.cos(a), -Lc / 2 + rw + (Lc - 2 * rw) * t, R * math.sin(a)))
    coil.tube(pts, rw, SPRING, n=6, elbows=False)
    extras_.append(("Coil", coil, (0.0, ARM3_COIL_Y, 0.0), (1, 1, 1)))
    # the stem's four knobs (upper row): +X forward/back, +Z right/left
    extras_.append(knob_side(c, (h - 0.006, y2, 0.0625), 1, sfx="KnobArmMax"))
    extras_.append(knob_side(c, (h - 0.006, y2, -0.0625), 1, sfx="KnobArmMin"))
    extras_.append(knob_panel(c, (0.0625, y2, h - 0.006), 1, sfx="KnobArm2Max"))
    extras_.append(knob_panel(c, (-0.0625, y2, h - 0.006), 1, sfx="KnobArm2Min"))
    # the stem with the ball, in the pivot's own space (y up along the stem): ALWAYS the last two extras
    L = 0.25 - ARM3_PIVOT_Y
    am = Mesh()
    am.sphere((0, 0, 0), ARM3_BALL_R, MEDIUM, n=16, m=10)
    am.cylinder(1, (0, (ARM3_BALL_R - 0.01 + L - 0.07) / 2, 0), 0.045, L - 0.07 - ARM3_BALL_R + 0.01, BODY, n=16, chamfer=0.004)   # post
    am.ring(1, (0, ARM3_BALL_R + 0.02, 0), 0.045, 0.053, 0.012, MEDIUM, n=16, chamfer=0.002)
    if not ring:   # 0.42.4: with the built-in ring the plate is the head's face (the cap would sit in the plate's top)
        am.cylinder(1, (0, L - 0.015, 0), ARM_HEAD_R, 0.03, MEDIUM, n=16, rot0=math.pi / 16, chamfer=0.008)       # cap: its top is the head's face
        for i in range(6):
            a = math.pi / 6 + i * math.pi / 3
            screw_hole(am, (0.07 * math.cos(a), L, 0.07 * math.sin(a)), 1, 1, 0.011)
        am.cylinder(1, (0, L + 0.0003, 0), 0.036, 0.0006, BODY, n=8, rot0=math.pi / 8)
    ap = Mesh()
    ap.lathe([(0.05, L - 0.085), (ARM_HEAD_R + 0.006, L - 0.055), (ARM_HEAD_R + 0.006, L - 0.03), (ARM_HEAD_R - 0.008, L - 0.028)], 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16)
    am2, ap2 = Mesh(), Mesh(); am2.merge(am, (0, -ARM_VIS_Y, 0)); ap2.merge(ap, (0, -ARM_VIS_Y, 0))
    extras_.append(("Arm", am2, (0.0, ARM3_PIVOT_Y + ARM_VIS_Y, 0.0), (1, 1, 1)))
    extras_.append(("ArmPaint", ap2, (0.0, ARM3_PIVOT_Y + ARM_VIS_Y, 0.0), (1, 1, 1)))
    if ring: ring_plate(ports, extras_)
    return c, p, extras_
ARM3_COIL_Y = ARM3_BASE_TOP + 0.017   # 0.41.0 (was 0.017)   # 0.38.20: the 3-Axis coil, around the cup (the plugin's BearingCoil looks for it at this height too)

def spin_arrows(c, r, y, n=3, arc=50, wid=0.009, color=LIGHT):
    """0.12.14 (Andre: "make the servo/bearing thing visual"): discreet little arrows on the side of the top disc, in the direction
    the top side turns with a POSITIVE signal: counter-clockwise seen from above (from +X to +Z — in Unity, Y axis up, that's
    the negative turn by the right-hand rule, which is what Crap Mechanics' motor/servo do with a signal > 0). In the mirrored version
    (V) the mesh is drawn mirrored (scale -1 in X), so the arrow becomes clockwise — and the plugin reverses the M bearing's turn."""
    import numpy as _np
    rr = r + 0.003
    def P(a, yy): return (rr * math.cos(a), yy, rr * math.sin(a))
    for k in range(n):
        a0 = math.radians(k * 360.0 / n + 20); a1 = a0 + math.radians(arc); steps = 6
        for i in range(steps):
            u0 = a0 + (a1 - a0) * i / steps; u1 = a0 + (a1 - a0) * (i + 1) / steps
            c.quad_(P(u0, y - wid / 2), P(u1, y - wid / 2), P(u1, y + wid / 2), P(u0, y + wid / 2), color, center=(0, y, 0))
        tip = a1 + math.radians(9)
        c.tri(P(a1, y - wid * 1.6), P(a1, y + wid * 1.6), P(tip, y), color, center=(0, y, 0))


# ------------------------------------------------------------------ recoupler (0.5 quarter; glues on all 6 faces; the bottom face recouples to the decoupler)
RECOUPLER_LED = (0.12, 0.19)        # (x, y) of the LED on the +Z/-Z faces; hidden 2 cm inside (rest), out when it couples
RECOUPLER_LED_DEPTH = 0.02


def recoupler(ports=None):
    """Mirror of the game's decoupler (they sit face to face): 16-sided round mouth at the bottom, with 4 big pins
    and 4 small ones in place of its 4 big and 4 small holes; 0.25 square neck; frustum widening up to the top
    cap (paintable). The port is on the top band, +X face (0.10.2)."""
    c, p = Mesh(), Mesh()
    h = 0.25
    # mouth: 16-sided disc (r 0.2415 like the game's), bottom recessed 6 mm (black) where the pins sit, flush with the face
    rb, rd = 0.20, 0.2415
    c.lathe([(rb, -h + 0.006), (rb, -h), (rd - 0.01, -h), (rd, -h + 0.01), (rd, -0.14), (rd - 0.01, -0.13)], 1, (0, 0, 0), BODY,
            n=16, rot0=math.pi / 16, colors=[BLACK, BODY, BODY, BODY, BODY])
    for sx in (-1, 1):
        for sz in (-1, 1):
            c.cylinder(1, (sx * 0.10, -h + 0.003, sz * 0.10), 0.055, 0.006, LIGHT, n=8, rot0=math.pi / 8)
    for ang in range(4):
        a = ang * math.pi / 2
        c.cylinder(1, (0.165 * math.cos(a), -h + 0.003, 0.165 * math.sin(a)), 0.022, 0.006, LIGHT, n=6)
    # dark collar at the base of the neck
    c.ring(1, (0, -0.125, 0), 0.15, 0.185, 0.03, DARK, n=16, rot0=math.pi / 16, chamfer=0.004)   # goes 1 cm into the mouth
    # square neck + widening frustum + top cap (paintable), cap with a recessed panel and 4 screws inside it
    p.chamfered_box(-0.125, 0.125, -0.13, -0.0075, -0.125, 0.125, PAINT, top=0.0, base=0.0, vert=0.01)
    p.frustum(-0.125, 0.125, -0.125, 0.125, -0.0075, 0.125, -0.125, PAINT)
    # 0.10.2 (Andre): the port is on the top band (y 0.1875), on the +X face; smaller chamfers there so the pocket fits
    rec_x = ports_on_face(c, ports, 0, 1, h) + [centered_recess(0.19, -0.04, 0.06, 0.26, 0.006, MEDIUM, DARK)]
    rec_xn = ports_on_face(c, ports, 0, -1, -h)   # 0.22.0: 4 pass-through ports (slip ring) on the top band of the -X face
    p.chamfered_box(-h, h, 0.125, h, -h, h, PAINT, top=0.006, base=0.0, vert=0.006,
                      recesses={"+y": [centered_recess(0, 0, 0.40, 0.40, 0.010, PAINT, DARK)],
                                "+x": rec_x,
                                "-x": rec_xn,
                                "+z": [centered_recess(0, 0.19, 0.34, 0.06, 0.006, MEDIUM, DARK)],
                                "-z": [centered_recess(0, 0.19, 0.34, 0.06, 0.006, MEDIUM, DARK)]})
    for sx in (-1, 1):
        for sz in (-1, 1):
            c.screw((sx * 0.17, h - 0.010, sz * 0.17), 1, 1, 0.016, 0.008, LIGHT)
    # 4 dark ribs on the frustum's corners (from the collar to the cap)
    for sx in (-1, 1):
        for sz in (-1, 1):
            m = Mesh()
            m.frustum(-0.02, 0.02, -0.02, 0.02, -0.01, 0.12, -0.02, DARK)
            _shift(c, m.tris, [sx * 0.125, 0, sz * 0.125])
    # 0.11.2 (Andre: "a little detail when the recoupler and the decoupler are locked"): black socket on the panel of the faces
    # +Z and -Z, with a green LED (extra renderer) that sits 2 cm inside (off/hidden) and comes out when it couples
    lx, ly = RECOUPLER_LED
    extras_ = []
    for sz, sfx in ((1, "LedA"), (-1, "LedB")):
        zf = sz * (h - 0.006)   # bottom of the recessed panel
        c.ring(2, (sz * lx, ly, zf + sz * 0.002), 0.012, 0.02, 0.004, BLACK, n=8, rot0=math.pi / 8)      # ring 4 mm out of the panel
        c.cylinder(2, (sz * lx, ly, zf + sz * 0.0005), 0.012, 0.001, BLACK, n=8, rot0=math.pi / 8)      # "hole" 1 mm outward (nothing coplanar)
        led = Mesh(); led.cylinder(2, (0, 0, 0), 0.011, 0.016, GREEN_LIGHT, n=8, rot0=math.pi / 8, chamfer=0.003)
        extras_.append((sfx, led, (sz * lx, ly, zf - sz * RECOUPLER_LED_DEPTH), (1, 1, 1)))
    return c, p, extras_


# ------------------------------------------------------------------ beacon (0.25, the Wireless Transmitter's size; uses 5 P/s)
# 0.11.1: wedge console like the transmitter; 0.11.2 (Andre): "it's too big, make it the transmitter's size, just a slightly
# bigger antenna, without the red tip, without a label". 0.25 block; the antenna goes up above the block (like the transmitter's rods).
BEACON_H = 0.125                     # half block
BEACON_BASE_TOP = -BEACON_H + 0.05  # top of the paintable plate (5 cm)
BEACON_BACK, BEACON_FRONT = 0.09, 0.045   # lid height: back half flat (y BACK), front half goes down to FRONT
BEACON_MID = 0.095                  # half width of the wedge
BEACON_TILT = math.degrees(math.atan2(BEACON_BACK - BEACON_FRONT, BEACON_MID))   # tilt of the front half (degrees)
BEACON_ANTENNA_TOP = 0.34            # antenna tip (above the 0.25 block: y up to 0.125 + 0.215)
BEACON_KNOB = (-0.045, BEACON_BACK - 0.003, 0.045)   # 0.17.0: icon knob, in the recess of the flat lid (+Z side, away from the antenna)
def _beacon_display():
    """display point (origin of the lit icon, 0.6 mm above the bottom of the dark panel) and the normal of the tilted lid, in the block."""
    i = math.radians(BEACON_TILT); sn, cs = math.sin(i), math.cos(i)
    lx, ly, lz = 0.0, -0.003 + 0.0006, -0.03                      # in the lid's frame (before rotating)
    x = lx * cs + ly * sn; y = -lx * sn + ly * cs                    # rotate(2, -TILT)
    return (x + BEACON_MID / 2, y + (BEACON_BACK + BEACON_FRONT) / 2, lz), (sn, cs, 0.0)
BEACON_ICON_P0, BEACON_ICON_N = _beacon_display()
BEACON_ICON_HIDE = 0.004         # icon off: 4 mm (+1 mm per icon) inside the lid


def _rotate_z(p, degs):
    a = math.radians(degs); cs, sn = math.cos(a), math.sin(a)
    return np.array([p[0] * cs - p[1] * sn, p[0] * sn + p[1] * cs, p[2]])


def beacon(ports=None):
    c, p = Mesh(), Mesh()
    h = BEACON_H
    yb = BEACON_BASE_TOP
    # L-shaped paintable base: 5 cm plate + back wall (x -0.125..-0.095, up to y 0) with the power port on the -X face (the port's
    # cell is 0.125 tall: it needs a wall up to y 0 so the plug isn't left in the air)
    xw = -BEACON_MID
    rec_x = ports_on_face(c, ports, 0, -1, -h)
    p.chamfered_box(-h, xw, -h, 0.0, -h, h, PAINT, c=0.004, recesses={"-x": rec_x, "+y": [centered_recess((-h + xw) / 2, 0, 0.018, 0.21, 0.003, PAINT, DARK)]})
    p.chamfered_box(xw, h, -h, yb, -h, h, PAINT, top=0.006, base=0.004, vert=0.004,
                      recesses={"+y": [centered_recess((xw + h) / 2, 0, 0.19, 0.21, 0.003, PAINT, DARK)]})
    for sx in (0.108, -0.078):
        for sz in (-1, 1):
            c.screw((sx, yb, sz * 0.108), 1, 1, 0.007, 0.004, LIGHT)
    # console: back half with the flat lid, front half tilted (Andre: "half on the diagonal and half flat").
    # The body (BODY) sits 6 mm below the light lids so nothing is coplanar.
    m = BEACON_MID; yt, yf = BEACON_BACK - 0.006, BEACON_FRONT - 0.006
    xa = -m - 0.002   # back face of the console 2 mm inside the wall (nothing coplanar with the plate)
    b = [np.array(q, float) for q in ((xa, yb - 0.01, -m), (m, yb - 0.01, -m), (m, yb - 0.01, m), (xa, yb - 0.01, m))]
    t = [np.array(q, float) for q in ((xa, yt, -m), (0, yt, -m), (m, yf, -m), (m, yf, m), (0, yt, m), (xa, yt, m))]
    ctr = np.array([0, (yb + yt) / 2, 0])
    c.quad_(t[0], t[1], t[4], t[5], BODY, center=ctr); c.quad_(t[1], t[2], t[3], t[4], BODY, center=ctr)   # flat + tilted lid
    c.quad_(b[0], b[1], b[2], b[3], BODY, center=ctr)                                                        # bottom
    c.quad_(b[0], b[1], t[2], t[0], BODY, nrm=(0, 0, -1)); c.tri(t[0], t[2], t[1], BODY, nrm=(0, 0, -1))   # -Z side (pentagon)
    c.quad_(b[3], b[2], t[3], t[5], BODY, nrm=(0, 0, 1)); c.tri(t[5], t[3], t[4], BODY, nrm=(0, 0, 1))     # +Z side
    c.quad_(b[1], b[2], t[3], t[2], BODY, nrm=(1, 0, 0)); c.quad_(b[3], b[0], t[0], t[5], BODY, nrm=(-1, 0, 0))   # front / back
    # flat lid (back) with the antennas' bases; tilted lid (front) with a dark panel, LED and grille
    lid = Mesh()
    lid.chamfered_box(-m - 0.003, 0.003, BEACON_BACK - 0.012, BEACON_BACK, -m - 0.003, m + 0.003, LIGHT, c=0.004,
                          recesses={"+y": [centered_recess(-0.045, 0.0, 0.07, 0.15, 0.003, LIGHT, DARK)]})
    _shift(c, lid.tris, [0, 0, 0])
    L = math.hypot(m, BEACON_BACK - BEACON_FRONT) / 2
    lid = Mesh()
    lid.chamfered_box(-L, L + 0.003, -0.012, 0.0, -m - 0.003, m + 0.003, LIGHT, c=0.004,
                          recesses={"+y": [centered_recess(0.0, -0.03, 0.07, 0.10, 0.003, DARK, DARK),        # dark panel
                                           centered_recess(0.0, 0.055, 0.026, 0.026, 0.003, BLACK, DARK),      # led
                                           centered_recess(-0.03, 0.07, 0.024, 0.036, 0.003, MEDIUM, DARK,
                                                            [centered_recess(-0.03, z, 0.018, 0.005, 0.003, BLACK, DARK) for z in (0.061, 0.07, 0.079)])]})
    lid.cylinder(1, (0.0, 0.0, 0.055), 0.008, 0.006, LIGHT_COL, n=8, rot0=math.pi / 8)
    lid.rotate(2, -BEACON_TILT)
    _shift(c, lid.tris, [m / 2, (BEACON_BACK + BEACON_FRONT) / 2, 0])
    # antenna: dark mast at the back (-Z side), 2 rings, light tip (no lamp)
    xm, zm = -0.05, -0.04
    y0, y1 = 0.02, BEACON_ANTENNA_TOP
    c.cylinder(1, (xm, (y0 + y1) / 2, zm), 0.01, y1 - y0, DARK, n=8, chamfer=0.002)
    c.cylinder(1, (xm, BEACON_BACK + 0.012, zm), 0.018, 0.03, MEDIUM, n=8, rot0=math.pi / 8, chamfer=0.003)   # antenna base
    for y in (0.16, 0.25):
        c.ring(1, (xm, y, zm), 0.01, 0.016, 0.012, MEDIUM, n=8)
    c.sphere((xm, y1 + 0.012, zm), 0.014, LIGHT, n=8, m=4)
    # 0.17.0 (Andre: "on the beacon model's little display I choose which icon to show, with a knob of its own"): the second rod is gone;
    # in its place, a game knob (EPC_Actionable_Knob, 3 positions: waves / car / ship) with a ring of marks around it. The tilted lid's dark
    # panel became a display: 3 icons (extra renderers) hidden inside the lid; the plugin pushes out the chosen one.
    kx, ky, kz = BEACON_KNOB
    c.ring(1, (kx, ky + 0.0008, kz), 0.019, 0.026, 0.0016, DARK, n=16)
    for a in (-60, 0, 60):   # marks of the 3 positions
        t = Mesh(); t.rotated_box(1, math.radians(a + 90), (0.006, 0.002, 0.0016), 0.023, LIGHT); _shift(c, t.tris, np.array([kx, ky + 0.0012, kz]))
    knob = Mesh()
    knob.cylinder(1, (0, 0.007, 0), 0.016, 0.014, MEDIUM, n=12, chamfer=0.002)
    knob.box(-0.0022, 0.0022, 0.0141, 0.0151, 0.002, 0.0145, LIGHT)   # pointer line (rest = -Z... the game turns it in Y)
    extras_ = [("Knob", knob, (kx, ky, kz), (1, 1, 1))]
    for k in range(3):
        m_ = icon_display(k)
        m_.rotate(2, -BEACON_TILT)
        pos = np.array(BEACON_ICON_P0) - np.array(BEACON_ICON_N) * (BEACON_ICON_HIDE + 0.001 * k)
        extras_.append(("Icon%d" % k, m_, tuple(float(v) for v in pos), (1, 1, 1)))
    return c, p, extras_


def icon_display(k):
    """0.17.0: icon of the beacon's display on the lid's plane (x = down the ramp, z = across; y = normal), centered on the origin.
    Whoever looks from the front (from +x) sees 'up' = -x and 'right' = -z. 0 = waves (the radar icon), 1 = car, 2 = ship."""
    m = Mesh(); color = GREEN_LIGHT; n = (0, 1, 0)
    def P(u, v): return (-v, 0.0, -u)
    def ret(u0, u1, v0, v1): m.quad_(P(u0, v0), P(u1, v0), P(u1, v1), P(u0, v1), color, nrm=n)
    def disc(u, v, r, sides=12):
        for i in range(sides):
            a0, a1 = 2 * math.pi * i / sides, 2 * math.pi * (i + 1) / sides
            m.tri(P(u, v), P(u + r * math.cos(a0), v + r * math.sin(a0)), P(u + r * math.cos(a1), v + r * math.sin(a1)), color, nrm=n)
    def arc(r, wid, a0, a1, steps=8):
        for i in range(steps):
            b0 = a0 + (a1 - a0) * i / steps; b1 = a0 + (a1 - a0) * (i + 1) / steps
            ri, re = r - wid / 2, r + wid / 2
            m.quad_(P(ri * math.cos(b0), ri * math.sin(b0)), P(re * math.cos(b0), re * math.sin(b0)),
                   P(re * math.cos(b1), re * math.sin(b1)), P(ri * math.cos(b1), ri * math.sin(b1)), color, nrm=n)
    if k == 0:   # ((( . )))
        disc(0, 0, 0.0055)
        for side in (0.0, math.pi):
            for r in (0.013, 0.021):
                arc(r, 0.0035, side - math.radians(45), side + math.radians(45))
    elif k == 1:   # car from the side
        ret(-0.024, 0.024, -0.004, 0.006)
        m.quad_(P(-0.014, 0.006), P(0.012, 0.006), P(0.006, 0.015), P(-0.010, 0.015), color, nrm=n)
        disc(-0.014, -0.006, 0.0062); disc(0.014, -0.006, 0.0062)
    else:   # ship (rocket pointing up)
        ret(-0.0055, 0.0055, -0.014, 0.010)
        m.tri(P(-0.0055, 0.010), P(0.0055, 0.010), P(0, 0.024), color, nrm=n)
        m.tri(P(-0.0055, -0.014), P(-0.0055, -0.002), P(-0.015, -0.017), color, nrm=n)
        m.tri(P(0.0055, -0.014), P(0.0055, -0.002), P(0.015, -0.017), color, nrm=n)
        m.quad_(P(-0.003, -0.019), P(0.003, -0.019), P(0.003, -0.015), P(-0.003, -0.015), LIGHT_COL, nrm=n)
    return m


# ------------------------------------------------------------------ wheels (Y axis, width 0.5)
def wheel(diam, offroad_):
    c, p = Mesh(), Mesh()
    R = diam / 2; W = 0.46
    # tire: lathe with grooves on the tread and chamfered shoulders
    rp = R - (0.06 if offroad_ else 0.0)
    profile = [(rp - 0.12, -W / 2), (rp - 0.035, -W / 2), (rp, -W / 2 + 0.05)]
    nb = 6; t0, t1 = -W / 2 + 0.05, W / 2 - 0.05
    for i in range(nb + 1):
        t = t0 + (t1 - t0) * i / nb
        if 0 < i < nb:
            profile += [(rp, t - 0.012), (rp - 0.02, t - 0.012), (rp - 0.02, t + 0.012), (rp, t + 0.012)]
    # 0.19.3 (Andre: "transparent line between the tire and the body, on both sides"): the tire's hole was open on the inside, and
    # between the edge of the dish/cap (y 0.19..0.215) and the tire's side (y 0.23) you could see the back of the tread. Closes the hole.
    profile += [(rp, t1), (rp - 0.035, W / 2), (rp - 0.12, W / 2), (rp - 0.12, -W / 2)]
    c.lathe(profile, 1, (0, 0, 0), TIRE, n=32, lids=False)
    if offroad_:   # studs around, alternating
        n = max(12, int(round(2 * math.pi * rp / 0.19)))
        for i in range(n):
            side = 1 if i % 2 == 0 else -1
            m = Mesh(); m.rotated_box(1, 2 * math.pi * i / n, (0.07, 0.085, 0.24), rp + 0.02, TIRE)
            _shift(c, m.tris, [0, side * 0.09, 0])
    # 0.12.14 (Andre: "the wheels should have a right side to fit"): only the INNER side (-Y, the one touching the bearing) glues.
    # Outer side (+Y): deep paintable rim (dish) with 8 spokes, 6 screws and a hubcap. Inner side (-Y): plain paintable
    # cap + dark mounting flange with 4 studs — you can tell from afar which side goes on the axle.
    ra = rp - 0.125
    # 0.19.3: the edge of the dish/cap (16 sides) goes 3 cm into the tire (32 sides) — before, between the chords of the two polygons, there were gaps
    plate = [(0.09, 0.14), (0.14, 0.14), (ra - 0.05, 0.20), (ra, 0.215), (ra + 0.03, 0.19)]
    p.lathe(list(reversed(plate)), 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16, lids=False)   # from outside in (normal +Y)
    for i in range(8):
        m = Mesh(); m.rotated_box(1, math.pi / 8 + 2 * math.pi * i / 8, (ra - 0.16, 0.05, 0.03), 0.09 + (ra - 0.16) / 2, PAINT)
        _shift(p, m.tris, [0, 0.185, 0])
    for i in range(6):
        a = math.pi / 6 + i * math.pi / 3
        c.screw((0.065 * math.cos(a), 0.22, 0.065 * math.sin(a)), 1, 1, 0.012, 0.01, LIGHT)
    c.cylinder(1, (0, 0.232, 0), 0.05, 0.012, LIGHT, n=12, chamfer=0.004)   # hubcap
    inside = [(0.10, -0.205), (ra, -0.205), (ra + 0.03, -0.19)]
    p.lathe(inside, 1, (0, 0, 0), PAINT, n=16, rot0=math.pi / 16, lids=False)   # plain inner cap (normal -Y)
    c.cylinder(1, (0, -0.215, 0), 0.17, 0.02, DARK, n=16, rot0=math.pi / 16, chamfer=0.004)   # mounting flange
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        c.screw((0.13 * math.cos(a), -0.225, 0.13 * math.sin(a)), 1, -1, 0.014, 0.012, LIGHT)
    c.cylinder(1, (0, 0, 0), 0.10, 0.44, DARK, n=12, chamfer=0.012)
    c.cylinder(1, (0, 0, 0), 0.035, 0.46, LIGHT, n=8, chamfer=0.006)
    return c, p


# ------------------------------------------------------------------ small tanks (1x2x1, Y = up, front = +Z)
TANK_WHITE = (223, 223, 223, 108)   # body color of the game's tanks
GREEN_LINE, BLUE_LINE = (0, 121, 0, 0), (61, 138, 206, 0)


def tank(line):
    """16-sided capsule with domes (like the game's tanks) and two BANDS like the game's (measurements of the Oxygen Tank
    Paintable): at the back (-Z) it's a thin-walled square frame (0.05) with diagonal plates on the two back corners, and at the
    front (+Z) the iron follows the cylinder's geometry (half-moon r 0.445..0.5 joining the side walls at z 0).
    Bands at y 0.5..0.75 and -0.75..-0.5, it glues by them (back face). Octagonal pipe nozzle on the bottom band
    (cell x 0..0.25 / y -0.75..-0.5, it leaves the half-moon up to z 0.5), colored line (green/blue), dark seams on the
    domes. The gauge (with the data port inside) and the valve are the game's own: the prefab puts them at
    (0, -0.3125, 0.5) and (-0.12, -0.625, 0.466) (on the half-moon, on the nozzle's side)."""
    c, p = Mesh(), Mesh()
    R, y0, y1, hc = 0.44, -0.70, 0.70, 0.27
    bottom = [(R * math.cos(math.radians(a)), y0 - hc * math.sin(math.radians(a))) for a in range(90, -1, -15)]
    top = [(R * math.cos(math.radians(a)), y1 + hc * math.sin(math.radians(a))) for a in range(0, 91, 15)]
    c.lathe(bottom + top, 1, (0, 0, 0), TANK_WHITE, n=16, rot0=math.pi / 16, lids=False)
    for y in (y0, y1):
        c.ring(1, (0, y, 0), R - 0.002, R + 0.004, 0.012, DARK, n=16, rot0=math.pi / 16)
    c.ring(1, (0, -0.42, 0), R - 0.002, R + 0.006, 0.02, line, n=16, rot0=math.pi / 16)
    e = 0.05   # wall thickness
    for ya, yb in ((-0.75, -0.5), (0.5, 0.75)):
        yc = (ya + yb) / 2
        p.chamfered_box(-0.5, 0.5, ya, yb, -0.5, -0.5 + e, PAINT, vert=0.012)        # back wall
        p.box(-0.5, -0.5 + e, ya, yb, -0.5 + e, 0.0, PAINT)                            # sides, up to where the half-moon joins
        p.box(0.5 - e, 0.5, ya, yb, -0.5 + e, 0.0, PAINT)
        p.arc(1, (0, yc, 0), 0.5 - e - 0.005, 0.5, yb - ya, -math.pi / 2, math.pi / 2, PAINT, n=16)   # half-moon at the front
        for ang in (3 * math.pi / 4, 5 * math.pi / 4):   # diagonal plates only on the back corners
            m = Mesh(); m.rotated_box(1, ang, (0.02, 0.40, yb - ya - 0.002), 0.46, PAINT)
            _shift(p, m.tris, [0, yc, 0])
        for sx in (-1, 1):
            c.screw((sx * 0.475, yb, -0.475), 1, 1, 0.014, 0.01, LIGHT)
            c.screw((sx * 0.33, yb, math.sqrt(0.4725 ** 2 - 0.33 ** 2)), 1, 1, 0.014, 0.01, LIGHT)
    # octagonal pipe nozzle: leaves the half-moon of the bottom band up to the face (z 0.5), with the dark hole
    zb = 0.42
    c.lathe([(0.055, 0), (0.105, 0), (0.115, 0.01), (0.115, 0.5 - zb - 0.008), (0.107, 0.5 - zb), (0.055, 0.5 - zb)], 2, (0.125, -0.625, zb), BODY, n=8, rot0=math.pi / 8, lids=False)
    c.cylinder(2, (0.125, -0.625, 0.5 - 0.008), 0.055, 0.004, BLACK, n=8, rot0=math.pi / 8)
    return c, p


# ------------------------------------------------------------------ 0.11.2: steering wheel (a block of its own: small base at the back/bottom,
# column on the DIAGONAL, tilted rim perpendicular to the column) and pedals (a block of its own, 2 levers, only the stepping action)
WHEEL_BASE = (-0.125, 0.125, -0.25, -0.125, 0.0, 0.25)   # 0.19.2 (Andre): small 2x1x2 box (0.25 x 0.125 x 0.25) at the bottom/back corner
# 0.19.3 (Andre, drawing): the column leaves the CENTER OF THE TOP FACE of the small box, tilted toward the player (-Z), with the wheel at the tip,
# perpendicular to it; a single data output, on the back face (+Z), in the end cell. No lip.
WHEEL_COLUMN0 = (0, -0.125, 0.125)   # where the column enters the small box: center of the top face (black socket, like a port)
WHEEL_ELEV = 55.0                    # column elevation (degrees above horizontal, rising toward -Z)
WHEEL_COLUMN_L = 0.21                # column length up to the hub
WHEEL_HUB = (0.0, WHEEL_COLUMN0[1] + WHEEL_COLUMN_L * math.sin(math.radians(WHEEL_ELEV)), WHEEL_COLUMN0[2] - WHEEL_COLUMN_L * math.cos(math.radians(WHEEL_ELEV)))
WHEEL_TILT = math.degrees(math.atan2(WHEEL_HUB[1] - WHEEL_COLUMN0[1], WHEEL_COLUMN0[2] - WHEEL_HUB[2]))   # rim tilt (= column elevation)
PEDAL_PIVOT_X, PEDAL_PIVOT_Y, PEDAL_PIVOT_Z = 0.12, -0.20, -0.13   # hinges of the 2 pedals at (+-X, Y, Z)
PEDAL_REST = 38.0                 # pedal tilt at rest (degrees above horizontal)
PEDAL_TRAVEL = 24.0                   # step on = turns PEDAL_TRAVEL degrees down (0..1, a single action)
PEDAL_BASE = (-0.25, 0.25, -0.25, -0.12, 0.0, 0.25)   # the outputs' box (back half of the block)


def steering_wheel(ports=None):
    """0.19.3 (Andre, drawing): small paintable 2x1x2 box at the bottom/back corner; the dark column leaves the center of the top face through a
    black socket (looks like a port), tilted WHEEL_ELEV degrees toward the player (-Z); the rim (a game lever: turns in Z +-90, tilted
    WHEEL_TILT in X) sits at the tip, perpendicular to the column. A single data output, on the back face (+Z). The lever's mesh is
    centered on its own origin (XY plane, normal Z; the -Z side is the player's)."""
    c, p, lev = Mesh(), Mesh(), Mesh()
    x0, x1, y0, y1, z0, z1 = WHEEL_BASE
    rec_z = ports_on_face(c, ports, 2, 1, z1)
    p.chamfered_box(x0, x1, y0, y1, z0, z1, PAINT, top=0.008, base=0.006, vert=0.008, recesses={"+z": rec_z})
    for sx in (-1, 1):
        for sz in (-1, 1):
            c.screw((sx * 0.1, y1, (z0 + z1) / 2 + sz * 0.1), 1, 1, 0.007, 0.004, LIGHT)
    p0, p1 = np.array(WHEEL_COLUMN0), np.array(WHEEL_HUB)
    d = p1 - p0; d /= np.linalg.norm(d)
    # socket on the top face (black, like a port's plug): ring + dark bottom (the tilted column passes with room to spare)
    c.ring(1, (p0[0], y1 + 0.004, p0[2]), 0.042, 0.056, 0.008, BLACK, n=12, rot0=math.pi / 12)
    c.cylinder(1, (p0[0], y1 + 0.0035, p0[2]), 0.043, 0.005, DARK, n=12, rot0=math.pi / 12)
    c.cylinder_between(p0 - d * 0.02, p1 - d * 0.03, 0.03, DARK, n=12)     # column (starts inside the socket)
    c.cylinder_between(p1 - d * 0.085, p1 - d * 0.06, 0.038, MEDIUM, n=12)    # collar near the hub
    c.cylinder_between(p1 - d * 0.035, p1 - d * 0.005, 0.045, DARK, n=12)  # boss behind the rim
    lev.ring(2, (0, 0, 0), 0.142, 0.175, 0.034, TIRE, n=16, rot0=math.pi / 16, chamfer=0.007)
    for ang in (0.0, math.pi, 1.5 * math.pi):
        lev.rotated_box(2, ang, (0.125, 0.034, 0.02), 0.085, LIGHT)
    lev.cylinder(2, (0, 0, 0), 0.05, 0.05, LIGHT, n=12, chamfer=0.006)
    lev.cylinder(2, (0, 0, -0.026), 0.025, 0.004, BLACK, n=8, rot0=math.pi / 8)
    return c, p, [("Lever", lev, WHEEL_HUB, (1, 1, 1), (WHEEL_TILT, 0, 0))]   # tilted rim (perpendicular to the column)


def _rotate_x(p, degs):
    a = math.radians(degs); cs, sn = math.cos(a), math.sin(a)
    return np.array([p[0], p[1] * cs - p[2] * sn, p[1] * sn + p[2] * cs])


def pedal_capsule():
    """Click capsule of the pedal's lever (relative to the pivot, at rest): along the pad."""
    a = _rotate_x((0, 0.018, 0.05), -PEDAL_REST); b = _rotate_x((0, 0.018, 0.25), -PEDAL_REST)
    return tuple(float(v) for v in a), tuple(float(v) for v in b), 0.07


def pedal_click_box():
    """0.12.2 (pedal = a game button): click box along the pad, relative to the pivot, turned with it (offset, rot, scale)."""
    c = _rotate_x((0, 0.018, 0.145), -PEDAL_REST)
    return tuple(float(v) for v in c), (-PEDAL_REST, 0, 0), (0.17, 0.05, 0.27)


def pedal(ports=None):
    """0.12.1 (Andre): a single output (left pressed down = -1, right pressed down = +1) and a tilted base like the beacon — a wedge
    going down toward the front, so the pedal pressed down lies on top of it without the box showing. At the back, a paintable wall with the output (+Z).
    At the front, low rails + a crossbar with the hinges; floor pedals (pad at PEDAL_REST degrees, step on = +PEDAL_TRAVEL)."""
    c, p = Mesh(), Mesh()
    x0, x1 = -0.25, 0.25
    zp0, zp1 = 0.19, 0.25               # back wall (with the output)
    yb, ytf, ytt = -0.25, -0.225, -0.10  # floor, top of the wedge at the front (z 0) and at the back (z 0.19)
    rec_z = ports_on_face(c, ports, 2, 1, zp1)
    p.chamfered_box(x0, x1, yb, ytt + 0.005, zp0, zp1, PAINT, top=0.01, base=0.004, vert=0.004,
                      recesses={"+z": rec_z, "+y": [centered_recess(0, (zp0 + zp1) / 2, 0.40, 0.03, 0.004, PAINT, DARK)]})
    # wedge (paintable): prism with the tilted top, from z 0 to zp0
    # 0.19.3 (Andre: "on the pedal, between the diagonal part and the little box at the end" transparent): the wedge stopped 2 mm before the box and
    # had no back face — through the gap (and the box's chamfer) you saw the back. Now it goes 4 mm into the box and is closed.
    zw0, zw1 = 0.0, zp0 + 0.004
    b = [(x0 + 0.004, yb, zw0), (x1 - 0.004, yb, zw0), (x1 - 0.004, yb, zw1), (x0 + 0.004, yb, zw1)]
    t = [(x0 + 0.004, ytf, zw0), (x1 - 0.004, ytf, zw0), (x1 - 0.004, ytt, zw1), (x0 + 0.004, ytt, zw1)]
    ctr = (0, (yb + ytt) / 2, (zw0 + zw1) / 2)
    p.quad_(b[0], b[1], b[2], b[3], PAINT, center=ctr); p.quad_(t[0], t[1], t[2], t[3], PAINT, center=ctr)
    p.quad_(b[0], b[1], t[1], t[0], PAINT, center=ctr); p.quad_(b[1], b[2], t[2], t[1], PAINT, center=ctr); p.quad_(b[3], b[0], t[0], t[3], PAINT, center=ctr)
    p.quad_(b[2], b[3], t[3], t[2], PAINT, center=ctr)
    # dark anti-slip stripes on the tilted top (1 mm above)
    ang = math.atan2(ytt - ytf, zw1 - zw0)
    for k in range(4):
        u = 0.03 + k * 0.045
        zc, yc = zw0 + u * math.cos(ang) + 0.0, ytf + u * math.sin(ang) + 0.002
        strip_ = Mesh(); strip_.box(-0.20, 0.20, -0.004, 0.004, -0.008, 0.008, DARK)
        strip_.rotate(0, -math.degrees(ang)); _shift(c, strip_.tris, np.array([0, yc, zc + 0.10]))
    for sx in (-1, 1):
        c.screw((sx * 0.22, ytt + 0.005, 0.22), 1, 1, 0.011, 0.006, LIGHT)
    py, pz = PEDAL_PIVOT_Y, PEDAL_PIVOT_Z
    for sx in (-1, 1):   # rails: from the crossbar to the wedge (1 mm above the block's floor)
        c.chamfered_box(sx * 0.225 - 0.018, sx * 0.225 + 0.018, -0.249, -0.23, pz + 0.05, zw0 + 0.01, DARK, c=0.004)
    c.chamfered_box(-0.245, 0.245, -0.25, -0.215, pz - 0.05, pz + 0.05, DARK, c=0.004,
                      recesses={"+y": [centered_recess(0, pz, 0.06, 0.06, 0.003, BLACK, DARK)]})
    extras_ = []
    for sx, sfx in ((-1, "LeverL"), (1, "LeverR")):
        px = sx * PEDAL_PIVOT_X
        for side in (-1, 1):   # hinge lugs
            xo = px + side * 0.095
            c.chamfered_box(xo - 0.012, xo + 0.012, -0.215, py + 0.03, pz - 0.035, pz + 0.035, DARK, c=0.004)
        c.cylinder(0, (px, py, pz), 0.012, 0.23, LIGHT, n=8)   # pin
        lev = Mesh()
        lev.cylinder(0, (0, 0, 0), 0.022, 0.16, DARK, n=10)
        lev.chamfered_box(-0.03, 0.03, -0.012, 0.012, 0.0, 0.06, DARK, c=0.003)
        lev.chamfered_box(-0.08, 0.08, 0.008, 0.028, 0.02, 0.27, DARK, c=0.005,
                             recesses={"+y": [centered_recess(0, z, 0.13, 0.016, 0.006, BLACK, DARK) for z in (0.08, 0.12, 0.16, 0.20, 0.24)]})
        lev.rotate(0, -PEDAL_REST)
        extras_.append((sfx, lev, (px, py, pz), (1, 1, 1)))
    return c, p, extras_


# ------------------------------------------------------------------ turret seat (0.12.1, Andre: "like Scrap Mechanic's Turret Seat")
# Block 1.5 x 2.0 x 1.5 (3 x 4 x 3 quarters of 0.5 — aligned to the frames' grid). Square BASE that STAYS STILL (y -1..-0.5) with the output
# on the back side (-Z; the seat starts facing +Z). On top of it, the assembly that TURNS around the pivot (center of a quarter,
# TURRET_PIVOT): the game's seat, ring, back arc, armrests with the triggers and the 4 0.5 x 0.5 support plates (left,
# right, top, back) flush with the block's faces at rest. The assembly is drawn around the pivot (extra renderers placed at the
# pivot); the plugin turns the drawing and whatever is glued to the plates becomes a physics piece held at the pivot. Nothing that turns goes beyond
# TURRET_RADIUS from the pivot, so it never hits the base.
TURRET_BOUNDS = (2.5, 2.5, 1.5)     # 0.12.6 (Andre): 5 x 5 x 3 frame quarters (0.5) — the center falls in the middle of the middle quarter
TURRET_PIVOT = (0.0, 0.0, 0.0)       # block center = center of the middle quarter of each face
TURRET_EXTRA = (0.0, 0.01, 0.0)     # where the turning renderers sit (off the origin; mesh shifted back to the pivot)
TURRET_MARK = (0.0137, 0.0271, 0.0419)   # invisible renderer that identifies the turret (plugin: JointSystem.IsTurret)
TURRET_RADIUS = 1.125                      # free sphere around the pivot (top of the base = pivot - 1.125)
TURRET_R, TURRET_TUBE = 1.045, 0.055     # round ring (0.12.4: 0.66/0.035 — everything x1.58)
TURRET_ARC_Z = 0.62                     # semi-axis of the back arc in depth (the block stays at 1.5)
TURRET_HUB = 0.15                        # radius of the hubs that join the ring to the plates
TURRET_PLATE = 0.04                      # support plate thickness
TURRET_PLATE_SIDE, TURRET_PLATE_TOP = 0.25, 0.25   # half sides: ALL the plates = 1 frame quarter (0.5 x 0.5)
TURRET_BASE_Y = (-1.25, -1.125)          # still base, 1 cell thick (the same)
TURRET_BASE_SIDE = 1.5                   # base plate 1.5 x 1.5 (the same)
# 0.25.0 (Andre: "three knobs ... so I can set its maximum angle in each dimension ... front part of the base"): on the +Z face
# of the base, to the right of the 4 pass-through ports, in a 1.8 cm recess (the knob doesn't go past the face, nor the collision hull):
# yaw (0..180 degrees, 180 = free) / pitch up (0..135) / pitch down (0..135). The plugin finds the three by their X position.
TURRET_KNOB_XS = (0.575, 0.455, 0.335)   # facing the +Z face, +X is on the left: reading left to right = yaw, up, down
TURRET_KNOB_Y = -1.1875
TURRET_KNOB_DEPTH = 0.018
TURRET_KNOB_SUF = ("Knob", "KnobUp", "KnobDown")
TURRET_KNOB_DEFAULT = (1.0, 1.0, round(30.0 / 135.0, 4))   # = what the turret did before: free yaw, 135 up, 30 down
TURRET_PITCH_MAX = 135.0                 # look up until the top plate is ~5 cm from the base (worked out in 0.12.6)
# the tick of the game's seat (SCTick_Seat) puts the Upper at y -0.775 (height 0) ignoring the prefab's _position; the plugin
# (JointSystem.SeatHeights) rewrites the Upper's LocalTransform = TURRET_UPPER before the TransformSystemGroup (garage and simulation).
TURRET_UPPER = (0.0, -0.85, 0.02)    # 0.12.9: the adjustment Andre made in the game (banco_ajuste_v2 = 0;-0.35;0.02) went into the model
TURRET_PEDESTAL = (0.0, 0.0213, 0.0)  # 0.12.9: extra "Pedestal" (plate + rod): the plugin moves it together with the seat adjustment
TURRET_SLEEVE = 0.14                   # fixed sleeve at the bottom of the rim where the pedestal's rod slides (height adjustment without a hole)
TURRET_SEAT = (0.0, TURRET_UPPER[1] + 0.775, TURRET_UPPER[2])   # offset applied to the whole game SC_Seat (its Upper sits at y -0.775)
TURRET_TRIGGER = (0.36, -0.135, 0.247)   # pivot of the triggers (+-X, at the tip of the armrests), they turn in X 0..TURRET_TRIGGER_TRAVEL
TURRET_ARM = (0.30, 0.42, -0.27, -0.15, -0.23, 0.30)   # right armrest (x0,x1,y0,y1,z0,z1); left one mirrored
TURRET_TRIGGER_TRAVEL = 20.0
# 0.22.0 (Andre: "the turret seat goes in too, add the ports to its base, one set on each side matching that side's
# plate"): 4 sets of 4 pass-through ports without a kind on the sides of the BASE (y -1.1875, the base's cell), in the plates' order:
# 0-3 -X (left plate), 4-7 +X (right), 8-11 -Z (back), 12-15 +Z (= the top plate, which has no side of its own). (0.12.2: no output, no triggers)
TURRET_PORTS = ([((-0.6875, -1.1875, z), 1, 5) for z in (-0.1875, -0.0625, 0.0625, 0.1875)] + [((0.6875, -1.1875, z), 0, 5) for z in (-0.1875, -0.0625, 0.0625, 0.1875)]
                 + [((x, -1.1875, -0.6875), 5, 5) for x in (-0.1875, -0.0625, 0.0625, 0.1875)] + [((x, -1.1875, 0.6875), 4, 5) for x in (-0.1875, -0.0625, 0.0625, 0.1875)]
                 # 0.32.0 (Andre: "two outputs on the front of the turret seat, blue, both together in the same corner"): left / right mouse button
                 # (1 while pressed, seated and aiming), on the +Z face of the base at the -X corner (seen from the front: right of the 4
                 # pass-through ports; left button on the left). LAST in the list: the pass-through ones keep their index (SlipRings.NOutputs = 2).
                 + [((-0.5625, -1.1875, 0.6875), 4, 1), ((-0.6875, -1.1875, 0.6875), 4, 1)])   # 0.22.2: kind 5 (colorless plug, like the Frame Quarter With Ports)   # 6.25 cm into the base's face (0.75)


def _mark():
    """0.12.5: tiny mesh (it keeps normal scale, but it's a 1 mm triangle hidden inside the base)."""
    m = Mesh(); m.tri(np.array([0, 0, 0.0]), np.array([0.001, 0, 0]), np.array([0, 0, 0.001]), DARK); return m


def _torus(m, axis_v, center, R, r, color, n=36, k=10, ang0=0.0, ang1=2 * math.pi, lids=False, R2=None):
    """Arc tube (partial torus): circle of radius R around the axis (0/1/2) going through center, tube of radius r.
    Angle in the plane perpendicular to the axis (axis 2: 0 = +X, pi/2 = +Y; axis 0: 0 = +Y, pi/2 = +Z). R2: ellipse (semi-axis in the 2nd direction)."""
    c = np.array(center, float); a1, a2 = [(1, 2), (2, 0), (0, 1)][axis_v]
    e = np.zeros(3); e[axis_v] = 1
    Rb = R if R2 is None else R2

    def rad(u):
        q = np.zeros(3); q[a1] = Rb * math.cos(u); q[a2] = R * math.sin(u); q /= np.linalg.norm(q); return q

    def ctr(u):
        q = np.zeros(3); q[a1] = R * math.cos(u); q[a2] = Rb * math.sin(u); return q

    def P(u, v): return c + ctr(u) + rad(u) * (r * math.cos(v)) + e * (r * math.sin(v))
    for i in range(n):
        u0, u1 = ang0 + (ang1 - ang0) * i / n, ang0 + (ang1 - ang0) * (i + 1) / n
        for j in range(k):
            v0, v1 = 2 * math.pi * j / k, 2 * math.pi * (j + 1) / k
            nrm = rad((u0 + u1) / 2) * math.cos((v0 + v1) / 2) + e * math.sin((v0 + v1) / 2)
            m.quad_(P(u0, v0), P(u1, v0), P(u1, v1), P(u0, v1), color, nrm=nrm)
    if lids and (ang1 - ang0) < 2 * math.pi - 1e-6:
        for ang, s in ((ang0, -1), (ang1, 1)):
            tg = np.zeros(3); tg[a1] = -math.sin(ang) * s; tg[a2] = math.cos(ang) * s
            cc = c + ctr(ang)
            for j in range(k):
                v0, v1 = 2 * math.pi * j / k, 2 * math.pi * (j + 1) / k
                m.tri(cc, P(ang, v0), P(ang, v1), color, nrm=tg)


def turret(ports=None):
    """(still base: body, paintable; extras = [Moving (dark), MovingPaint (plates)]; preview = the game's seat)."""
    c, p = Mesh(), Mesh()
    hx, hz = TURRET_BOUNDS[0] / 2, TURRET_BOUNDS[2] / 2
    hb = TURRET_BASE_SIDE / 2
    yb0, yb1 = TURRET_BASE_Y
    # ---- still base (paintable), 1 cell thick, 1.5 x 1.5 in the middle of the bottom
    # 0.19.2 (Andre: "the turret seat is ugly — keep the plates, just make it prettier"): base with a big chamfer and a framed
    # recess; turntable in 2 rings (dark + light), a crown of screws, corners with fixing plates
    # 0.22.0 (Andre): pass-through ports (slip ring) on the 4 sides of the BASE, one set per plate (-X left, +X right, -Z back,
    # +Z = top plate). The base is 12.5 cm: so the pocket (11.2 cm) fits, the base's top/bottom chamfers got smaller (0.035 -> 0.006)
    p.chamfered_box(-hb, hb, yb0, yb1, -hb, hb, PAINT, top=0.006, base=0.004, vert=0.05,
                      recesses={"+y": [centered_recess(0, 0, 1.34, 1.34, 0.006, PAINT, DARK, [centered_recess(0, 0, 1.24, 1.24, 0.004, MEDIUM, DARK)])],
                                "-x": ports_on_face(c, ports, 0, -1, -hb), "+x": ports_on_face(c, ports, 0, 1, hb),
                                "-z": ports_on_face(c, ports, 2, -1, -hb),
                                "+z": ports_on_face(c, ports, 2, 1, hb) + [centered_recess(sum(TURRET_KNOB_XS) / 3, TURRET_KNOB_Y, max(TURRET_KNOB_XS) - min(TURRET_KNOB_XS) + 0.1, 0.09, TURRET_KNOB_DEPTH, MEDIUM, DARK)]})
    c.ring(1, (0, yb1 - 0.010 + 0.014, 0), 0.36, 0.66, 0.028, DARK, n=48, chamfer=0.006)   # turntable (still): dark ring
    c.ring(1, (0, yb1 - 0.010 + 0.034, 0), 0.42, 0.58, 0.012, LIGHT, n=48, chamfer=0.004)    # light band on top
    for k in range(16):
        a = 2 * math.pi * (k + 0.5) / 16
        c.screw((0.63 * math.cos(a), yb1 - 0.010 + 0.028, 0.63 * math.sin(a)), 1, 1, 0.011, 0.006, LIGHT)
    for sx in (-1, 1):
        for sz in (-1, 1):
            # 0.19.3: the plates were at 0.70 (they went past the base's chamfer and floated); now at 0.66, buried below the recess
            c.chamfered_box(sx * 0.66 - 0.05, sx * 0.66 + 0.05, yb1 - 0.011, yb1 + 0.010, sz * 0.66 - 0.05, sz * 0.66 + 0.05, MEDIUM, c=0.004)   # fixing plates on the corners
            c.screw((sx * 0.66, yb1 + 0.010, sz * 0.66), 1, 1, 0.014, 0.007, LIGHT)
    # ---- what turns: drawn around the pivot (origin = pivot). 0.12.6: block 2.5 x 2.5 x 1.5 (5 x 5 x 3 frame quarters of 0.5);
    # plates = the middle quarter of each face (0.5 x 0.5), bigger round rim, elliptic back arc (the depth stays 1.5)
    mv0, mp0 = Mesh(), Mesh()
    R, rt = TURRET_R, TURRET_TUBE
    _torus(mv0, 2, (0, 0, 0), R, rt, DARK, n=72, k=14)                                                   # ring (X-Y plane), smoother
    # (0.19.3: the "trim" of 0.19.2 was a torus entirely INSIDE the tube — invisible — removed)
    _torus(mv0, 0, (0, 0, 0), R, rt, DARK, n=36, k=14, ang0=-math.pi, ang1=0.0, R2=TURRET_ARC_Z)        # back arc (Y-Z, z < 0)
    pl = TURRET_PLATE; lim = hx; limy = TURRET_BOUNDS[1] / 2 - TURRET_PIVOT[1]; limz = hz; rh = TURRET_HUB
    def hub(axis_v, c0, c1):
        """joining hub: thinner dark cylinder + chamfered flange where it touches the tube + flange where it touches the plate"""
        # 0.19.3 (z-fighting): the middle cylinder went end to end and its caps coincided with the flanges'; now it only
        # joins one flange to the other. The screws were inside the plate (invisible): now on the flange's face turned toward the tube.
        d = 1 if c1 > c0 else -1
        f_in = [0.0, 0.0, 0.0]; f_in[axis_v] = c0 + d * 0.03
        mv0.cylinder(axis_v, tuple(f_in), rh * 1.12, 0.06, DARK, n=20, chamfer=0.015)        # flange on the tube
        f_out = [0.0, 0.0, 0.0]; f_out[axis_v] = c1 - d * 0.025
        mv0.cylinder(axis_v, tuple(f_out), rh * 1.05, 0.05, DARK, n=20, chamfer=0.012)       # flange on the plate
        mid = [0.0, 0.0, 0.0]; mid[axis_v] = (c0 + d * 0.05 + c1 - d * 0.04) / 2; length = abs(c1 - c0) - 0.09
        mv0.cylinder(axis_v, tuple(mid), rh * 0.8, length, MEDIUM, n=20, chamfer=0.012)
        for k in range(6):   # screws on the face of the plate's flange (tube side)
            a = 2 * math.pi * k / 6
            pp = [0.0, 0.0, 0.0]; a1, a2 = [(1, 2), (2, 0), (0, 1)][axis_v]
            pp[axis_v] = f_out[axis_v] - d * 0.025; pp[a1] = rh * 0.92 * math.cos(a); pp[a2] = rh * 0.92 * math.sin(a)
            mv0.screw(tuple(pp), axis_v, -d, 0.011, 0.006, LIGHT)
    for sx in (-1, 1):   # hubs: from the tube to the plate
        hub(0, sx * (R - rt - 0.01), sx * (lim - pl + 0.001))
    hub(1, R - rt - 0.01, limy - pl + 0.001)
    hub(2, -(TURRET_ARC_Z - rt - 0.01), -(limz - pl + 0.001))
    a, b = TURRET_PLATE_SIDE, TURRET_PLATE_TOP   # half sides (a = the bigger one, 0.5; b = 0.25)
    for (x0, x1, y0, y1, z0, z1, axis_v, sn, w, h) in ((-lim, -lim + pl, -a, a, -b, b, 0, 1, 0.4, 0.4), (lim - pl, lim, -a, a, -b, b, 0, -1, 0.4, 0.4),
                                                     (-a, a, limy - pl, limy, -b, b, 1, -1, 0.4, 0.4), (-a, a, -a, a, -limz, -limz + pl, 2, 1, 0.4, 0.4)):
        key_ = ("+" if sn > 0 else "-") + "xyz"[axis_v]
        cu, cv = [(y0 + y1) / 2, (x0 + x1) / 2, (x0 + x1) / 2][axis_v], [(z0 + z1) / 2, (z0 + z1) / 2, (y0 + y1) / 2][axis_v]
        mp0.chamfered_box(x0, x1, y0, y1, z0, z1, PAINT, c=0.012, recesses={key_: [centered_recess(cu, cv, w, h, 0.006, PAINT, DARK, [centered_recess(cu, cv, w - 0.08, h - 0.08, 0.004, MEDIUM, DARK)])]})
        for su in (-1, 1):   # screws on the 4 corners of the plate (outer side)
            for sv in (-1, 1):
                pp = [0.0, 0.0, 0.0]; a1, a2 = [(1, 2), (2, 0), (0, 1)][axis_v]
                pp[axis_v] = (x1, y1, z1)[axis_v] if sn > 0 else (x0, y0, z0)[axis_v]   # inner face (the outer one touches the neighboring block and stays plain)
                pp[a1] = cu + su * (w / 2 + 0.03); pp[a2] = cv + sv * (h / 2 + 0.03)
                mv0.screw(tuple(pp), axis_v, sn, 0.012, 0.005, LIGHT)
    # seat pedestal + plate. 0.12.9 (Andre: "this little foot stays inside the model"): the plate sat at the model's height and the
    # seat went down with the adjustment -> the plate went through the seat. Now plate + rod are a separate extra (Pedestal) that the plugin
    # moves together with the seat; the rod slides inside a fixed sleeve at the bottom of the rim (goes up/down ~15 cm without opening a hole).
    yu = TURRET_UPPER[1] - TURRET_PIVOT[1]; zu = TURRET_UPPER[2] - TURRET_PIVOT[2]
    mv0.cylinder(1, (0, -R + TURRET_SLEEVE / 2, zu), 0.085, TURRET_SLEEVE, DARK, n=20, chamfer=0.01)    # sleeve (turns with the rim)
    mv0.cylinder(1, (0, -R + TURRET_SLEEVE - 0.009, zu), 0.098, 0.024, MEDIUM, n=20, chamfer=0.006)      # collar on top of the sleeve (0.19.3: 3 mm above — its top coincided with the sleeve's = z-fighting)
    pd0 = Mesh()
    pd0.cylinder_between((0, -R - 0.02, zu), (0, yu + 0.02, zu), 0.062, DARK, n=16)                    # rod
    pd0.cylinder(1, (0, yu - 0.05, zu), 0.08, 0.03, MEDIUM, n=16, chamfer=0.006)                        # collar under the plate
    pd0.chamfered_box(-0.20, 0.20, yu - 0.02, yu + 0.015, zu - 0.22, zu + 0.12, MEDIUM, c=0.012,
                        recesses={"+y": [centered_recess(0, zu - 0.05, 0.30, 0.24, 0.004, MEDIUM, DARK)]})   # plate under the seat
    # the extras sit at TURRET_EXTRA (1 cm above the pivot): the plugin doesn't turn children at the block's origin, and the pivot is now the origin
    d = np.array(TURRET_PIVOT, float) - np.array(TURRET_EXTRA, float)
    mv, mp = Mesh(), Mesh(); _shift(mv, mv0.tris, d); _shift(mp, mp0.tris, d)
    pd = Mesh(); _shift(pd, pd0.tris, np.array(TURRET_PIVOT, float) - np.array(TURRET_PEDESTAL, float))
    extras_ = [("Moving", mv, TURRET_EXTRA, (1, 1, 1)), ("MovingPaint", mp, TURRET_EXTRA, (1, 1, 1)),
              ("Pedestal", pd, TURRET_PEDESTAL, (1, 1, 1)),
              ("Mark", _mark(), TURRET_MARK, (1, 1, 1))]   # 0.12.5: invisible mark = the plugin recognizes the turret even in the garage
    for kx, sfx in zip(TURRET_KNOB_XS, TURRET_KNOB_SUF):   # 0.25.0: the 3 limit knobs (yaw / pitch up / pitch down)
        extras_.append(knob_panel(c, (kx, TURRET_KNOB_Y, hb - TURRET_KNOB_DEPTH), 1, sfx=sfx))
    # preview: the game's seat meshes (picture/icon only)
    preview = None
    if GAME_MESH_DIR:
        preview = Mesh()
        try:
            import export_glb
            for fpath, pos, color, rot in (("Seat Upper.asset", TURRET_UPPER, BODY, (0, 0, 0)), ("Seat Upper Paintable.asset", TURRET_UPPER, (205, 205, 205, 20), (0, 0, 0)),
                                       ):
                path_ = os.path.join(GAME_MESH_DIR, fpath)
                if not os.path.exists(path_): continue
                vpos, vnrm, vcor, idx = export_glb.read_mesh(path_)
                P0 = np.array(pos, float)
                for k in range(0, len(idx), 3):
                    a, b, cc = [P0 + rot_unity(np.array(vpos[idx[k + i]]), rot) for i in range(3)]
                    preview.tris.append((a, b, cc, color))
        except Exception as ex:
            print("preview of the game's seat:", ex)
    return c, p, extras_, preview


TRANSM_ANTENNA = (0.044, 0.081)    # (x, z) of the base of the game's right antenna; the detail goes to the back/left top corner
TRANSM_DETAIL = (-0.088, 0.088)  # (x, z) of the detail (globe / gear): free corner of the lid (the screen goes up to x -0.073, z 0.054)
TRANSM_TOP = -0.01               # top of the base of the game's transmitter
TRANSM_HOLE = (0.03, 0.0815, 0.0225)   # 0.22.4: hexagonal holes in the lid of the game's paintable base (x +-, z, vertex radius)
GRAY_T, LIGHT_T = (83, 83, 83, 0), (208, 208, 208, 0)   # colors of the antennas of the game's transmitter
def transmitter_body(detail):
    """0.22.1/0.22.2 (Andre: "both will have only the right antenna, and on the opposite side ... a single detail"; "remove that black rectangle,
    keep just the little antenna and the little ball, and keep them apart"): the transmitter's RENDERER (the game's antennas come stuck in a single mesh)
    becomes a mesh of our own: the right antenna like the game's and, at the back/left corner of the lid, the detail ("globe" or "gear").
    0.22.4 (Andre: "it was left cut there and you can see what's behind the hole"): the game's paintable base has 2 hexagonal HOLES in the lid
    (x +-0.03, z 0.0815, radius 0.0225) where the antennas' bases go in — both bases are back (the left one closed, without an antenna).
    The paintable base, the screen, the label and the LED are still the game's (prefab)."""
    c = Mesh(); y1 = TRANSM_TOP
    for bx in (-TRANSM_HOLE[0], TRANSM_HOLE[0]):   # hexagonal bases (they close the holes; vertex toward +-Z like the hole)
        c.cylinder(1, (bx, y1 - 0.002 + 0.006, TRANSM_HOLE[1]), TRANSM_HOLE[2], 0.012, GRAY_T, n=6, rot0=math.pi / 6, chamfer=0.003)
    c.cylinder(1, (-TRANSM_HOLE[0], y1 + 0.0105, TRANSM_HOLE[1]), 0.008, 0.002, BLACK, n=6, rot0=math.pi / 6)   # blind hole in place of the antenna that left
    ax, az = TRANSM_HOLE[0], TRANSM_HOLE[1]
    p0 = (ax, y1 + 0.01, az); p1 = (ax + 0.022, 0.098, az + 0.01)
    c.cylinder_between(p0, p1, 0.0045, LIGHT_T, n=8)
    c.sphere(p1, 0.009, LIGHT_T, n=8, m=4)
    dx, dz = TRANSM_DETAIL
    c.cylinder(1, (dx, y1 + 0.005, dz), 0.012, 0.01, GRAY_T, n=8, rot0=math.pi / 8, chamfer=0.002)   # octagonal base (like the antenna's)
    if detail == "globe":
        r = 0.019; cy = y1 + 0.01 + 0.03 + r
        c.cylinder(1, (dx, y1 + 0.01 + 0.015, dz), 0.0045, 0.03, LIGHT_T, n=8)                     # rod
        c.merge(globe((dx, cy, dz), r))
    else:
        r = 0.026; cy = y1 + 0.01 + 0.006 + r
        c.cylinder(1, (dx, y1 + 0.01 + 0.003, dz), 0.008, 0.006, LIGHT_T, n=8)                     # axle pin
        c.merge(gear((dx, cy, dz), r))
    return c


def gear(center, r=0.026, teeth=10, thick=0.01):
    """0.22.2 (Andre: "this little thing has to become a pretty gear"): gear with trapezoidal teeth (a real outline),
    upright (axis in Z, facing the player), with a hole and a hub. Flat faces + outer wall + hole wall."""
    m = Mesh(); x, cy, z = center
    rr = r * 0.78; rf = r * 0.28   # root of the teeth, hole
    pts = []
    for i in range(teeth):
        a0 = 2 * math.pi * i / teeth; da = 2 * math.pi / teeth
        for f, rad in ((0.0, rr), (0.18, r), (0.5, r), (0.68, rr)):
            pts.append((a0 + f * da, rad))
    def P(a, rad, zz): return (x + rad * math.cos(a), cy + rad * math.sin(a), zz)
    z0, z1 = z - thick / 2, z + thick / 2
    n = len(pts)
    for k in range(n):
        (a, ra), (b, rb) = pts[k], pts[(k + 1) % n]
        for zz, sg in ((z1, 1), (z0, -1)):   # faces (ring between the hole and the outline)
            m.quad_(P(a, rf, zz), P(a, ra, zz), P(b, rb, zz), P(b, rf, zz), GRAY_T, nrm=(0, 0, sg))
        m.quad_(P(a, ra, z0), P(b, rb, z0), P(b, rb, z1), P(a, ra, z1), GRAY_T, center=(x, cy, z))      # outer wall
        m.quad_(P(a, rf, z0), P(b, rf, z0), P(b, rf, z1), P(a, rf, z1), GRAY_T, center=(x, cy, z + 1))  # hole wall (normal inward)
    m.ring(2, (x, cy, z), rf * 0.45, rf, thick + 0.004, LIGHT_T, n=8)   # light hub
    return m


def globe(center, r=0.02):
    """0.22.1 (Andre: "a little internet globe icon to say that it's global"): light sphere with a dark equator and 2 meridians."""
    m = Mesh(); x, cy, z = center
    m.sphere((x, cy, z), r, LIGHT_T, n=16, m=8)
    for axis_v in (0, 1, 2):
        m.ring(axis_v, (x, cy, z), r - 0.0015, r + 0.002, 0.003, GRAY_T, n=16)   # equator (Y) and 2 meridians (X, Z)
    return m



def transmitter():
    """0.16.0: Shaft Transmitter = copy of the game's SC_WirelessTransmitter. 0.22.2: the antennas' renderer becomes a mesh of our own (transmitter_body: right antenna + gear);
    paintable base, screen, label and LED stay the game's (the icon's preview shows the game's)."""
    return transmitter_body("gear"), Mesh(), [], screen_number(game_preview(["Wireless Transmitter Body Paintable.asset", "Wireless Transmitter Indicator.asset",
                                                                       "Wireless Transmitter Actionable.asset", "Wireless Transmitter Label.asset"],
                                                                      1.0, {"Wireless Transmitter Body Paintable.asset": (70, 72, 78, 0), "Wireless Transmitter Label.asset": (70, 72, 78, 0)}))



# ------------------------------------------------------------------ 0.18.0: Single Cell Battery (2x4x2 cells = 0.25 x 0.5 x 0.25)
# Andre: "a battery that takes only 2x4x2, like the game's small battery but taking just one of its cells". A model of our own in the style
# of the game's small battery (colors taken from its meshes): dark base, yellow body, dark band, paintable lid with 1 window.
# The charge indicator is the game's bar (Small Rechargeable Battery Indicator, extra renderer) on the -Z face's panel.
BAT_YELLOW, BAT_DARK1, BAT_DARK2, BAT_LID = (210, 117, 3, 108), (31, 31, 31, 0), (44, 44, 44, 0), (119, 119, 119, 20)
CELL_INDICATOR = (-0.057, 0.0, -0.1085)   # position of the bar (grows in +x from here; the game scales x by the charge)
def cell(ports=None):
    c, p = Mesh(), Mesh()
    hx, hz, b = 0.125, 0.125, 0.112
    c.chamfered_box(-hx, hx, -0.25, -0.215, -hz, hz, BAT_DARK2, c=0.006)                     # base
    rec_z = ports_on_face(c, ports, 2, -1, -b) + [centered_recess(0.0, 0.0, 0.13, 0.05, 0.004, BAT_DARK1, BAT_DARK2)]
    c.chamfered_box(-b, b, -0.215, 0.09, -b, b, BAT_YELLOW, vert=0.006, recesses={"-z": rec_z,
                      "+x": [centered_recess(-0.06, z, 0.006, 0.17, 0.003, BAT_DARK1, BAT_DARK1) for z in (-0.04, 0.04)],
                      "-x": [centered_recess(-0.06, z, 0.006, 0.17, 0.003, BAT_DARK1, BAT_DARK1) for z in (-0.04, 0.04)]})
    for sx in (-1, 1):
        for sz in (-1, 1):
            e = b + 0.002   # corner bracket 2 mm out of the body (nothing coplanar)
            x0, x1 = (b - 0.012, e) if sx > 0 else (-e, -b + 0.012); z0, z1 = (b - 0.012, e) if sz > 0 else (-e, -b + 0.012)
            c.box(x0, x1, -0.215, 0.09, z0, z1, BAT_DARK2)
    c.chamfered_box(-0.118, 0.118, 0.09, 0.106, -0.118, 0.118, BAT_DARK1, c=0.003)            # dark band
    p.chamfered_box(-0.12, 0.12, 0.106, 0.25, -0.12, 0.12, BAT_LID, top=0.02, base=0.004, vert=0.01,
                      recesses={"+y": [centered_recess(0.0, 0.0, 0.11, 0.11, 0.004, BAT_YELLOW, BAT_DARK2)]})
    screw_hole(c, (0.085, 0.25, 0.085), 1, 1, 0.009)
    return c, p


def game_preview(files, scale=1.0, paint_it=None):
    """0.18.0: preview (icon only) from the game's meshes (GAME_MESH_DIR), with a scale; paint_it = {file: color} for the paintable parts."""
    preview = Mesh()
    if not GAME_MESH_DIR: return preview
    try:
        import export_glb
        for fpath in files:
            path_ = os.path.join(GAME_MESH_DIR, fpath)
            if not os.path.exists(path_): print("preview: missing", fpath); continue
            vpos, vnrm, vcor, idx = export_glb.read_mesh(path_)
            color = (paint_it or {}).get(fpath)
            for k in range(0, len(idx), 3):
                a, b, cc = [np.array(vpos[idx[k + i]], float) * np.array(scale if isinstance(scale, tuple) else (scale,) * 3, float) for i in range(3)]
                preview.tris.append((a, b, cc, color or (tuple(vcor[idx[k]]) if vcor else (120, 120, 120, 0))))
    except Exception as ex:
        print("preview:", ex)
    return preview


def screen_number(preview, text="0", color=(25, 25, 25, 0)):
    """0.19.0 (Andre: "both transmitters have a buggy model in the inventory — without a number on the little display"): the icon is drawn here,
    without the game's 3D text. Draws the channel number (7 segments) lying on the screen, where the game writes it (RendererText3D: x 0.0496,
    z -0.0441, right/bottom aligned, y just above the screen)."""
    seg = {"0": "abcdef", "1": "bc", "2": "abged", "3": "abgcd", "4": "fgbc", "5": "afgcd", "6": "afgedc", "7": "abc", "8": "abcdefg", "9": "abcdfg"}
    h, w, t, y = 0.058, 0.032, 0.0085, -0.0150
    x1 = 0.0496
    for ci, ch in enumerate(reversed(text)):
        xd = x1 - ci * (w + 0.008); xe = xd - w; z0 = -0.0441; z1 = z0 + h; zm = (z0 + z1) / 2
        bars = {"a": (xe, xd, z1 - t, z1), "d": (xe, xd, z0, z0 + t), "g": (xe, xd, zm - t / 2, zm + t / 2),
                  "f": (xe, xe + t, zm, z1), "e": (xe, xe + t, z0, zm), "b": (xd - t, xd, zm, z1), "c": (xd - t, xd, z0, zm)}
        for sgm in seg.get(ch, ""):
            xa, xb, za, zb = bars[sgm]
            p00, p10, p11, p01 = [np.array(v, float) for v in ((xa, y, za), (xb, y, za), (xb, y, zb), (xa, y, zb))]
            for tri in ((p00, p11, p10), (p00, p01, p11), (p00, p10, p11), (p00, p11, p01)):   # both sides
                preview.tris.append(tri + (color,))
    return preview


def mini_thruster():
    """0.18.0: Mini Electric Thruster = copy of the game's SC_SmallElectricThruster at scale 0.5 (the prefab uses the game's meshes)."""
    return Mesh(), Mesh(), [], game_preview(["Small Electric Thruster Body.asset", "Small Electric Thruster Body Paintable.asset", "Small Electric Thruster Ignition.asset"],
                                             0.5, {"Small Electric Thruster Body Paintable.asset": (150, 145, 135, 0)})




def radio_():
    """0.18.0: Long Range Transmitter. 0.22.2: the antennas' renderer becomes a mesh of our own (transmitter_body: right antenna + globe);
    paintable base, screen, label and LED stay the game's (the icon's preview shows the game's)."""
    return transmitter_body("globe"), Mesh(), [], screen_number(game_preview(["Wireless Transmitter Body Paintable.asset", "Wireless Transmitter Indicator.asset",
                                                                       "Wireless Transmitter Actionable.asset", "Wireless Transmitter Label.asset"],
                                                                      1.0, {"Wireless Transmitter Body Paintable.asset": (60, 62, 68, 0), "Wireless Transmitter Label.asset": (60, 62, 68, 0)}))


def turret_capsule():
    """Click capsule of the trigger (relative to its pivot, at rest): along the handle."""
    return (0.0, 0.02, 0.012), (0.0, 0.10, 0.06), 0.04


# ------------------------------------------------------------------ table
# (electric box, fuel box). 0.10.2 (form9): fuel Small = 4x8x4 cells (0.5 x 1 x 0.5), electric Small = 0.5 cube
MOTORS = {"Small": ((0.5, 0.5, 0.5), (0.5, 1.0, 0.5)), "Medium": ((1.0, 1.0, 1.0), (1.0, 1.0, 1.0)), "Large": ((1.5, 1.5, 1.5), (1.5, 1.5, 1.5))}
WHEELS = {"SC_WheelSportsSmall": (1.0, False), "SC_WheelSportsMedium": (1.5, False), "SC_WheelSportsLarge": (2.0, False),
         "SC_WheelOffroadSmall": (1.0, True), "SC_WheelOffroadMedium": (1.5, True), "SC_WheelOffroadLarge": (2.0, True)}


# 0.31.28 (seal redo, Andre 22/11: "the grid of the minis is all wrong", "the normal one did not fit my gate"): (name, cross-section, length;
# None = corner). Normal = the game's pipes (SC_PipeFull/Half/Quarter: 0.25 x 0.25, length 1 / 0.5 / 0.25 along Z, pivot at the centre);
# mini = the same proportions on the MicroFrames grid (0.125 x 0.125, length 0.5 / 0.25 / 0.125 along Z, like SC_MFA1x4 / 1x2 / 1x1).
SEALS = [("SC_RubberSeal4", 0.25, 1.0), ("SC_RubberSeal2", 0.25, 0.5), ("SC_RubberSeal1", 0.25, 0.25), ("SC_RubberSealCorner", 0.25, None),
         ("SC_MiniRubberSeal4", 0.125, 0.5), ("SC_MiniRubberSeal2", 0.125, 0.25), ("SC_MiniRubberSeal1", 0.125, 0.125), ("SC_MiniRubberSealCorner", 0.125, None)]


def parts(mod):
    """(body, paintable, extras) of an item of models(); extras = [(suffix, mesh, pos, scale)] (separate renderers)."""
    return (mod[0], mod[1], mod[2] if len(mod) > 2 else [])


def rot_unity(p, rot):
    """Applies Unity's Euler rotation (x, y, z degrees; order Z, then X, then Y — R = Ry.Rx.Rz) to a point."""
    x, y, z = rot
    q = np.array(p, float)
    for axis_v, g in ((2, z), (0, x), (1, y)):
        if not g: continue
        a = math.radians(g); cs, sn = math.cos(a), math.sin(a); a1, a2 = [(1, 2), (2, 0), (0, 1)][axis_v]
        r = q.copy(); r[a1] = q[a1] * cs - q[a2] * sn; r[a2] = q[a1] * sn + q[a2] * cs; q = r
    return q


def with_extras(mod):
    """Body with the extra renderers applied at their rest position/rotation/scale (for the preview, checking and .glb).
    extras = [(suffix, mesh, pos, scale[, Unity Euler rot])]."""
    body, paint_, extras_ = parts(mod)
    if not extras_: return body
    c = Mesh(); c.tris = list(body.tris)
    for ex in extras_:
        sfx, m, pos, scl = ex[:4]; rot = ex[4] if len(ex) > 4 else (0, 0, 0)
        if (sfx or "").startswith("Glass"): continue   # 0.33.1e: the game's glass (translucent in the game) would hide what is under it here
        for a, b, cc, color in m.tris:
            c.tris.append(tuple(rot_unity(np.array(v, float) * np.array(scl, float), rot) + np.array(pos, float) for v in (a, b, cc)) + (color,))
    return c



# ------------------------------------------------------------------ 0.15.0 Drive Shaft (Andre: "a cable of its own for the motor")
def axis_icon():
    """Only for the inventory picture: a piece of steel shaft (the real cable uses the meshes of the game's plasma cable, painted iron)."""
    c, p = Mesh(), Mesh()
    c.cylinder(2, (0, 0, 0), 0.030, 0.25, METAL, n=12)
    for z in (-0.09, 0.0, 0.09):
        c.cylinder(2, (0, 0, z), 0.042, 0.012, LIGHT, n=12, chamfer=0.003)
    c.cylinder(2, (0, 0, -0.118), 0.05, 0.014, MEDIUM, n=6)
    c.cylinder(2, (0, 0, 0.118), 0.05, 0.014, MEDIUM, n=6)
    return c, p


def differential(ports=None):
    """Differential 0.25 (2x2x2 cells): 4 shaft inputs on the -X face (0.17.0; 1 before), 4 outputs on the +X face. Paintable housing with a round gear
    cover on top (teeth around it) and screws."""
    c, p = Mesh(), Mesh()
    h = 0.125
    rec_mx = ports_on_face(c, ports, 0, -1, -h); rec_px = ports_on_face(c, ports, 0, 1, h)
    p.chamfered_box(-h, h, -h, h, -h, h, PAINT, top=0.012, base=0.006, vert=0.01, recesses={"-x": rec_mx, "+x": rec_px})
    # crown (gear) on top: dark disc + 16 teeth + light hub
    c.cylinder(1, (0, h + 0.0003, 0), 0.085, 0.0006, DARK, n=16, rot0=math.pi / 16)
    for i in range(16):
        a = 2 * math.pi * i / 16
        t = Mesh(); t.rotated_box(1, a, (0.016, 0.013, 0.0024), 0.083, MEDIUM); _shift(c, t.tris, np.array([0.0, h + 0.0009, 0.0]))
    c.cylinder(1, (0, h + 0.0006, 0), 0.034, 0.0012, LIGHT, n=8, rot0=math.pi / 8)
    for sx in (-1, 1):
        for sz in (-1, 1):
            screw_hole(c, (sx * 0.1, h, sz * 0.1), 1, 1, 0.008)
    return c, p


def reverser(ports=None):
    """Shaft Reverser 0.25 x 0.125 x 0.25 (2x1x2 cells, like the math blocks): input on the -Z face, output on the +Z. On top,
    two curved arrows in opposite directions (the turn comes out reversed)."""
    c, p = Mesh(), Mesh()
    hx, hy, hz = 0.125, 0.0625, 0.125
    rec_mz = ports_on_face(c, ports, 2, -1, -hz); rec_pz = ports_on_face(c, ports, 2, 1, hz)
    p.chamfered_box(-hx, hx, -hy, hy, -hz, hz, PAINT, top=0.008, base=0.004, vert=0.008, recesses={"-z": rec_mz, "+z": rec_pz})
    y = hy + 0.0004; wid = 0.010
    def arrow(cx, clockwise):
        r = 0.045; a0, a1 = (math.radians(200), math.radians(-60)) if clockwise else (math.radians(-20), math.radians(240))
        steps = 10
        def P(a, rr): return (cx + rr * math.cos(a), y, rr * math.sin(a))
        for i in range(steps):
            u0 = a0 + (a1 - a0) * i / steps; u1 = a0 + (a1 - a0) * (i + 1) / steps
            c.quad_(P(u0, r - wid / 2), P(u1, r - wid / 2), P(u1, r + wid / 2), P(u0, r + wid / 2), LIGHT, center=(cx, y - 1, 0))
        d = math.copysign(math.radians(22), a1 - a0)
        c.tri(P(a1, r - wid * 1.8), P(a1, r + wid * 1.8), P(a1 + d, r), LIGHT, center=(cx, y - 1, 0))
    arrow(-0.058, False); arrow(0.058, True)
    return c, p

SOLAR_PORT_X = -0.1875   # power port of the mini solar panel (gen_prefabs.mini_solar): x -0.1875, z +-0.1875, facing +-Z
SOLAR_BLUE, SOLAR_GRID = (25, 21, 70, 220), (32, 32, 32, 54)   # colors of the game's solar panel cells / grid
def mini_solar(ports=None):
    """0.22.5 (Andre: "it's still ugly, it became a pile of hacks in the model - and it's black instead of following the model's color"): the mini solar
    panel stops being the game's stretched mesh (x 0.5 / z 0.25, which deformed the corner bracket) and becomes a model of our own, drawn for the
    0.5 x 0.125 x 0.5 size: paintable tray with a rim, 4 one-cell corner brackets on the corners (the two on -X carry the power ports,
    with a pocket + frame like the other blocks), and 6 x 6 blue cells with a dark grid (the game's panel colors)."""
    c, p = Mesh(), Mesh()
    h = 0.25; yb, yt = -0.0625, -0.02   # tray; the corner brackets (only where there's a port) go up to the top of the block
    # 0.22.6 (Andre: "z-fighting ... and the little bit on the other two corners that have no port - remove it"): only the 2 corner brackets of the ports (-X);
    # the tray sits 2 mm inside the block's faces (the corner brackets and the rims stay flush with the faces: nothing coplanar with the tray)
    e = 0.002; b = 0.02; cz = 0.03   # tray inset, rim width, corner bracket bottom
    p.chamfered_box(-h + e, h - e, yb + 0.001, yt, -h + e, h - e, PAINT, top=0.0, base=0.004, vert=0.004)   # bottom 1 mm above the corner brackets'
    p.chamfered_box(-h, -h + b, yt, 0.0, -h + cz, h - cz, PAINT, c=0.003)            # -X rim (between the corner brackets)
    p.chamfered_box(h - b, h, yt, 0.0, -h, h, PAINT, c=0.003)                        # +X rim (whole)
    for sz in (-1, 1):                                                                 # +-Z rims (from the corner bracket to the +X rim)
        p.chamfered_box(-h + 0.125, h - b, yt, 0.0, sz * h - (b if sz > 0 else 0), sz * h + (0 if sz > 0 else b), PAINT, c=0.003)
    for sz in (-1, 1):   # the ports' corner brackets: one cell (0.125) in X, 3 cm in Z, from the bottom to the top of the block
        z0, z1 = (-h, -h + cz) if sz < 0 else (h - cz, h)
        face_ = "+z" if sz > 0 else "-z"
        rec = ports_on_face(p, [pp for pp in (ports or []) if (pp[0][2] < 0) == (sz < 0)], 2, sz, sz * h)
        p.chamfered_box(-h, -h + 0.125, yb, 0.0625, z0, z1, PAINT, c=0.003, recesses={face_: rec} if rec else None)
    # cells: 6 x 6 inside the rim, on the tray (dark grid underneath, blue cells 1 mm above)
    i0, i1 = -h + b + 0.004, h - b - 0.004; z0, z1 = -h + b + 0.004, h - b - 0.004
    c.box(i0, i1, yt, yt + 0.002, z0, z1, SOLAR_GRID)
    n = 6; dx, dz = (i1 - i0) / n, (z1 - z0) / n; g = 0.004
    for a in range(n):
        for k in range(n):
            c.box(i0 + a * dx + g, i0 + (a + 1) * dx - g, yt + 0.002, yt + 0.003, z0 + k * dz + g, z0 + (k + 1) * dz - g, SOLAR_BLUE)
    return c, p, []


# ------------------------------------------------------------------ 0.31.28 Rubber Seal (Andre: "visual simples, parecido com as rodas")
# Straight piece s x s x L (length along Z, like the game's pipes) or corner s x s x s. Mounting face -Y (thin paintable base, the face that
# glues); the rest is dark rubber (the wheels' TIRE). On +Y the LIP: a plain rubber fin, SEAL_LIP[s] = (height past the face, thickness),
# centred in X, the whole length — the visual is exactly the collision box the plugin keeps (RubberSeal.cs), so what the player sees
# covering a gap is what blocks the air.
# Corner (seal redo, Andre: "the L must turn INWARD, into the opening, not out to the sides"): it sits in the inside corner of the opening,
# glued on -Y AND -X (the two walls); its lip is one L over the two opposite faces, +Y and +X, thin in Z, through the outer corner
# (h + lip, h + lip) — the same height and thickness as the straight pieces' lips, so it lines up with them (see revisao/seal2_impl.md).
SEAL_LIP = {0.25: (0.03, 0.04), 0.125: (0.02, 0.025)}
SEAL_BASE = {0.25: 0.016, 0.125: 0.01}
def seal_lip_boxes(s, w=None):
    """Lip boxes ((x0, x1), (y0, y1), (z0, z1)) in block coordinates; w = length (None = corner). Shared with gen_prefabs (colliders)."""
    lh, lw = SEAL_LIP[s]; h = s / 2; t = lw / 2
    if w is not None: return [((-t, t), (h, h + lh), (-w / 2, w / 2))]
    return [((-h, h + lh), (h, h + lh), (-t, t)),    # arm over the +Y face, out to the outer corner
            ((h, h + lh), (-h, h), (-t, t))]         # arm over the +X face (no overlap with the first)
SEAL_SLABS = 8   # 0.31.30: the body's collider in 8 layers away from the glued face(s), so the plugin can make the layers nearest the lip soft
def seal_body_boxes(s, w=None):
    """0.31.30 ([Cheats] rubber_seal_solid_percent): the body as SEAL_SLABS boxes ((x0, x1), (y0, y1), (z0, z1)). Straight: layers along Y from the
    glued face (-Y). Corner: L-shaped layers away from its two walls (-X, -Y) — layer k = the square [-h, t(k+1)]^2 minus [-h, t(k)]^2, as two boxes.
    Each box's nearest edge to the glue sits at k/SEAL_SLABS of the block (RubberSeal.cs reads that as the box's depth)."""
    h = s / 2; hz = (w if w is not None else s) / 2; t = [-h + s * k / SEAL_SLABS for k in range(SEAL_SLABS + 1)]
    if w is not None: return [((-h, h), (t[k], t[k + 1]), (-hz, hz)) for k in range(SEAL_SLABS)]
    r = [((-h, t[1]), (-h, t[1]), (-hz, hz))]
    for k in range(1, SEAL_SLABS):
        r.append(((t[k], t[k + 1]), (-h, t[k + 1]), (-hz, hz)))    # the layer's column on the +X side
        r.append(((-h, t[k]), (t[k], t[k + 1]), (-hz, hz)))        # the layer's row on the +Y side
    return r
# 0.31.30 (Andre: "deixa tudo pintável... todas as cores mais escuras que o normal, pra diferenciar o vermelho de um frame do vermelho da
# borracha"): the whole seal is paintable (no fixed body). The game's paint is the chosen colour times the paintable mesh's vertex grey (its
# own paintables use 255 / 218 / 179 / 119 / 64 and 31 for darker details; the frames have no vertex colour = 255). The rubber uses 110
# (about 43 % of a frame's brightness) and the glue base 72; alpha 54 = the matte of the game's rubber-like parts (TIRE, Pipe Corner Paintable).
SEAL_PAINT, SEAL_PAINT_BASE = (110, 110, 110, 54), (72, 72, 72, 54)
SEAL_GROOVE = (86, 86, 86, 54)   # 0.38.6: the seals' grooves
def rubber_seal(s, w=None):
    c, p = Mesh(), Mesh()
    h = s / 2; hz = (w if w is not None else s) / 2
    tb = SEAL_BASE[s]
    p.box(-h, h, -h, -h + tb, -hz, hz, SEAL_PAINT_BASE)                         # mounting base -Y (glue face)
    if w is None:
        p.box(-h, -h + tb, -h + tb, h, -hz, hz, SEAL_PAINT_BASE)                # corner: second base, -X (glue face)
        p.box(-h + tb, h, -h + tb, h, -hz, hz, SEAL_PAINT)                      # rubber body
    else:
        p.box(-h, h, -h + tb, h, -hz, hz, SEAL_PAINT)                           # rubber body (plain: the lips of two pieces meet flush)
    for (x0, x1), (y0, y1), (z0, z1) in seal_lip_boxes(s, w):
        p.box(x0, x1, y0, y1, z0, z1, SEAL_PAINT)                               # lip
    # 0.38.6 (Andre: "a light texture on the seal, to match the other rubbers of the mod"): fine grooves along the length — a darker line on
    # each side of the body and of the lip, 0.3 mm proud (the straight pieces; the corner stays plain)
    if w is not None:
        lh, lw = SEAL_LIP[s]
        for sx in (-1, 1):
            for y in (-h + tb + (s - tb) / 3, -h + tb + 2 * (s - tb) / 3):
                p.box(*sorted((sx * h, sx * (h + 0.0003))), y - 0.0012, y + 0.0012, -hz, hz, SEAL_GROOVE)
            p.box(*sorted((sx * lw / 2, sx * (lw / 2 + 0.0003))), h + lh * 0.45, h + lh * 0.55, -hz, hz, SEAL_GROOVE)
    return c, p, []



# ------------------------------------------------------------------ 0.37.0 Rubber Tiles (2Cent via Andre, 16/12: "rubber tiles ... tipo o material
# dos nossos wheels off road, só que com os formatos basicos do micro frame ... e os frames normal do jogo, nenhum curvado agora, tirando a
# primeira curva simples"). Plain dark rubber (the seals' SEAL_PAINT), all paintable, a small chamfer. The grip comes from the plugin
# (RubberTiles.cs: the offroad wheels' friction, "the highest wins"). Shapes measured on the MicroFrames (A plates one cell thick, C ramp)
# and on the game's frames (A full, B ramp): nothing is curved in either, so "the simple curve" = the ramp (form A2).
# (name, bounds (x, y, z), ramp, mass): mass = the frame of the same shape (form A3: micro 1.375 kg per cell, half that for the ramp;
# the game's Frame A / Half A / Quarter A = 25 / 17 / 11, Frame B / Half B / Quarter C = 17 / 12 / 8). The big ones lie flat (0.5 m tall).
# A ramp: full faces = bottom (-Y) and back (-Z), the slope runs from the top of the back to the front of the bottom, length along X.
RUBBER = [("SC_RubberTile1x1", (0.125, 0.125, 0.125), False, 1.375), ("SC_RubberTile1x2", (0.125, 0.125, 0.25), False, 2.75),
          ("SC_RubberTile1x4", (0.125, 0.125, 0.5), False, 5.5), ("SC_RubberTile2x2", (0.25, 0.125, 0.25), False, 5.5),
          ("SC_RubberTile2x4", (0.25, 0.125, 0.5), False, 11.0), ("SC_RubberTile4x4", (0.5, 0.125, 0.5), False, 22.0),
          ("SC_RubberRamp1x1", (0.125, 0.125, 0.125), True, 0.6875), ("SC_RubberRamp1x2", (0.25, 0.125, 0.125), True, 1.375),
          ("SC_RubberRamp1x4", (0.5, 0.125, 0.125), True, 2.75),
          ("SC_RubberBlock8x8x4", (1.0, 0.5, 1.0), False, 25.0), ("SC_RubberBlock4x8x4", (0.5, 0.5, 1.0), False, 17.0),
          ("SC_RubberBlock4x4x4", (0.5, 0.5, 0.5), False, 11.0),
          ("SC_RubberRamp8x8x4", (1.0, 0.5, 1.0), True, 17.0), ("SC_RubberRamp4x8x4", (0.5, 0.5, 1.0), True, 12.0),
          ("SC_RubberRamp4x4x4", (0.5, 0.5, 0.5), True, 8.0)]
def rubber_ramp_areas(b):
    """Glue polygons of a ramp: bottom, back and the two triangles (the slope glues nothing, like the game's Frame B)."""
    hx, hy, hz = b[0] / 2, b[1] / 2, b[2] / 2
    return [[(hx, -hy, -hz), (-hx, -hy, -hz), (-hx, -hy, hz), (hx, -hy, hz)],
            [(-hx, -hy, -hz), (hx, -hy, -hz), (hx, hy, -hz), (-hx, hy, -hz)],
            [(hx, -hy, -hz), (hx, -hy, hz), (hx, hy, -hz)], [(-hx, -hy, -hz), (-hx, -hy, hz), (-hx, hy, -hz)]]
# 0.37.8 (Andre, on the tiny relief chevrons of 0.37.6: "could not see it at all; do something like the print, on top and underneath, a
# little mark you can see, a bit darker than the model"; his print = two zigzag stripes across the plate, each a "W" running from edge to
# edge): the block is a plain box in the paint colour with straight sides to the edges, and on the TOP and the BOTTOM (on a ramp: the slope
# and the bottom) one or two flat zigzag stripes a shade darker, flush with the face (the face sits RUBBER_FILM inside the box, the stripe
# on it). Each stripe runs across the whole face and starts and ends at the same height, so tiles side by side carry it on with no break.
# Two V's across a face of 0.5 m or more, one on a smaller face; two stripes on a face 0.25 m or more deep, one on a smaller one.
RUBBER_FILM = 0.0005
RUBBER_MARK = (80, 80, 80, 54)   # the stripes: a shade darker than SEAL_PAINT (110)
def rubber_marks(p, o, eu, ev, Lu, Lv, n):
    """Zigzag stripes on a face: corner o (on the face), unit vectors eu (along the stripes) and ev (across them), the face's size Lu x Lv,
    outward normal n."""
    kv = 2 if Lv >= 0.249 else 1
    ku = 2 if Lu >= 0.499 else 1
    slot = Lv / kv
    A, t = min(0.2 * slot, 0.05), min(0.06 * slot, 0.016)       # how deep the V's are, how thick the stripe
    for i in range(kv):
        c0 = slot * (i + 0.5) + A / 2                             # the stripe's ends; the V's bottoms are A lower
        us = [Lu * j / (2 * ku) for j in range(2 * ku + 1)]       # edge, bottom, top, bottom ... edge
        vs = [c0 - (A if j % 2 else 0.0) for j in range(2 * ku + 1)]
        for j in range(2 * ku):
            P = lambda u, v: o + eu * u + ev * v
            q = [P(us[j], vs[j] - t / 2), P(us[j + 1], vs[j + 1] - t / 2), P(us[j + 1], vs[j + 1] + t / 2), P(us[j], vs[j] + t / 2)]
            p.quad_(q[0] + n * RUBBER_FILM, q[1] + n * RUBBER_FILM, q[2] + n * RUBBER_FILM, q[3] + n * RUBBER_FILM, RUBBER_MARK, nrm=n)
def rubber_ramp_hull(b):
    """The ramp's collider: the plain wedge (gen_meshes would otherwise make one hull per lug)."""
    m = Mesh(); hx, hy, hz = b[0] / 2, b[1] / 2, b[2] / 2; ctr = (0, -hy / 3, -hz / 3)
    A0, B0, C0, A1, B1, C1 = (-hx, -hy, -hz), (-hx, -hy, hz), (-hx, hy, -hz), (hx, -hy, -hz), (hx, -hy, hz), (hx, hy, -hz)
    m.quad_(A0, A1, B1, B0, (120, 120, 120, 0), center=ctr); m.quad_(A0, C0, C1, A1, (120, 120, 120, 0), center=ctr); m.quad_(B0, B1, C1, C0, (120, 120, 120, 0), center=ctr)
    m.tri(A0, B0, C0, (120, 120, 120, 0), center=ctr); m.tri(A1, B1, C1, (120, 120, 120, 0), center=ctr)
    return m
HULL_OVERRIDE = {name: rubber_ramp_hull(b) for name, b, ramp, _ in RUBBER if ramp}


# ------------------------------------------------------------------ 0.38.21 Rail Wheel (Andre: "a 50 cm wheel ... a gate with a track and the
# little wheel inside"; his answers: a rail wheel with two flanges, like the other wheels (passive, on a Bearing), no track block). 0.5 m
# cube, axis Y like every wheel: tread r 0.20 between two flanges r 0.25 (0.045 thick), so a rail up to 0.375 wide (3 MicroFrame cells) runs
# between them with ~1 cm each side. Glue only on the inner face (-Y). Colliders: the three cylinders (the wheel rolls on the tread, the
# flanges keep it on the rail).
# 0.38.22 (Andre, with a picture: "make the wheel a bit shorter and the flange bigger, I think it will derail too easily"): the wheel is
# 0.375 long (was 0.5), the tread r 0.16 (flanges 9 cm deep, were 5), 0.29 between the flanges (a 2-cell 0.25 rail + 2 cm a side). The
# block stays 0.5 on the axle: a 2-cell rail is centred on a cell LINE, so the wheel is centred in the block (on the line between its 2nd
# and 3rd cells) and a 6 cm axle stub takes it to the glue face (-Y).
RAIL_TREAD_R, RAIL_FLANGE_R, RAIL_FLANGE_T, RAIL_H = 0.16, 0.25, 0.0425, 0.1875
def rail_wheel():
    c, p = Mesh(), Mesh()
    h = RAIL_H; yf = h - RAIL_FLANGE_T
    c.ring(1, (0, 0, 0), 0.125, RAIL_TREAD_R, 2 * yf, LIGHT, n=32, chamfer=0.003)                                  # tread
    for s in (-1, 1): c.ring(1, (0, s * (yf + RAIL_FLANGE_T / 2), 0), 0.125, RAIL_FLANGE_R, RAIL_FLANGE_T, MEDIUM, n=32, chamfer=0.008)   # flanges
    p.cylinder(1, (0, 0, 0), 0.13, 0.05, PAINT, n=24, chamfer=0.004)                                             # web (paintable)
    for i in range(6):
        a = math.pi / 6 + i * math.pi / 3
        for s in (-1, 1): c.cylinder(1, (0.09 * math.cos(a), s * 0.0255, 0.09 * math.sin(a)), 0.022, 0.002, BLACK, n=12)   # lightening holes
    c.cylinder(1, (0, 0, 0), 0.05, 2 * h - 0.002, DARK, n=16, chamfer=0.004)                                      # hub
    c.cylinder(1, (0, -(0.25 + h) / 2, 0), 0.085, 0.25 - h, DARK, n=16, chamfer=0.004)                              # axle stub to the glue face
    c.ring(1, (0, -0.25 + 0.006, 0), 0.085, 0.12, 0.012, MEDIUM, n=16, chamfer=0.002)                               # mounting flange
    for i in range(4):
        a = math.pi / 4 + i * math.pi / 2
        screw_hole(c, (0.03 * math.cos(a), h, 0.03 * math.sin(a)), 1, 1, 0.007)
    return c, p
# 0.39.0: the WRENCH (an inventory tool: Wrench.cs) — lying flat, along Z, inside 0.25 x 0.125 x 0.625. Open-end jaw at +Z, ring end at -Z,
# a rubber grip in the middle (paintable, the mod's orange by default).
def _prism(m, poly, y0, y1, color):
    """Convex polygon (x, z) pairs, counter-clockwise seen from +Y, extruded from y0 to y1."""
    P0 = [np.array([x, y0, z]) for x, z in poly]; P1 = [np.array([x, y1, z]) for x, z in poly]
    n = len(poly); c0 = sum(P0) / n; c1 = sum(P1) / n; ctr = (c0 + c1) / 2
    for k in range(1, n - 1):
        m.tri(P1[0], P1[k + 1], P1[k], color, nrm=np.array([0, 1.0, 0]))
        m.tri(P0[0], P0[k], P0[k + 1], color, nrm=np.array([0, -1.0, 0]))
    for k in range(n):
        j = (k + 1) % n; m.quad_(P0[k], P0[j], P1[j], P1[k], color, center=ctr)
# 0.42.0 (Andre: "improve the wrench's model"): a real combination wrench — an open end with flat parallel jaws turned 15 degrees, a ring
# end with a 12-point star inside, a flat shank with raised edges (a channel down the middle), tapered necks, and a rubber grip with
# raised bands and collars (paintable: the rack's copy is orange). Length along Z, flat in XZ, 0.65 m.
STEEL, STEEL_DARK, STEEL_EDGE = (176, 178, 182, 54), (128, 130, 134, 54), (205, 207, 210, 54)
def wrench():
    c, p = Mesh(), Mesh()
    t, ts = 0.022, 0.016                                     # head and shank thickness
    # shank with raised edges
    c.chamfered_box(-0.02, 0.02, -ts / 2, ts / 2, -0.205, 0.17, STEEL_DARK, c=0.003)
    for sx in (-1, 1):
        x0, x1 = sorted((sx * 0.0135, sx * 0.0225))
        c.chamfered_box(x0, x1, -ts / 2 - 0.0025, ts / 2 + 0.0025, -0.2, 0.165, STEEL, c=0.002)
    # tapered necks
    _prism(c, [(-0.0225, 0.15), (0.0225, 0.15), (0.05, 0.205), (-0.05, 0.205)], -t / 2, t / 2, STEEL)
    _prism(c, [(-0.034, -0.226), (0.034, -0.226), (0.0225, -0.18), (-0.0225, -0.18)], -t / 2, t / 2, STEEL)
    # open end: jaws 0.068 apart (flat and parallel), turned 15 degrees
    h = Mesh(); w2, ro = 0.034, 0.085
    h.arc(1, (0, 0, 0), w2, ro, t, math.radians(90), math.radians(270), STEEL, n=20)
    for sx in (-1, 1):
        pr = [(w2, 0.0), (ro, 0.0), (ro * math.sin(math.radians(70)), ro * math.cos(math.radians(70))),
              (ro * math.sin(math.radians(55)), ro * math.cos(math.radians(55))), (0.052, 0.061), (w2, 0.056)]
        _prism(h, [(sx * x, z) for x, z in (pr if sx > 0 else pr[::-1])], -t / 2, t / 2, STEEL)
        xa, xb = sorted((sx * w2, sx * (w2 + 0.004)))
        h.box(xa, xb, -t / 2 - 0.0008, t / 2 + 0.0008, 0.004, 0.052, STEEL_EDGE)   # bright worn jaw faces
    h.rotate(1, 15)
    c.merge(h, (0, 0, 0.255))
    # ring end with a 12-point star
    rz, ri, re = -0.272, 0.034, 0.06
    c.ring(1, (0, 0, rz), ri, re, t, STEEL, n=36, chamfer=0.004)
    for k in range(12):
        a0, a1 = 2 * math.pi * k / 12, 2 * math.pi * (k + 1) / 12; am = (a0 + a1) / 2
        q0 = (ri * 1.002 * math.sin(a0), rz + ri * 1.002 * math.cos(a0)); q1 = (ri * 1.002 * math.sin(a1), rz + ri * 1.002 * math.cos(a1))
        tip = (0.0275 * math.sin(am), rz + 0.0275 * math.cos(am))
        _prism(c, [q1, q0, tip], -t / 2 + 0.0015, t / 2 - 0.0015, STEEL_DARK)
    # rubber grip: sleeve, raised bands, collars
    p.chamfered_box(-0.027, 0.027, -0.0135, 0.0135, -0.13, 0.09, PAINT, c=0.006)
    for z in (-0.1, -0.07, -0.04, -0.01, 0.02, 0.05):
        p.chamfered_box(-0.0285, 0.0285, -0.015, 0.015, z - 0.005, z + 0.005, PAINT, c=0.004)
    for z0, z1 in ((-0.142, -0.124), (0.084, 0.102)):
        p.chamfered_box(-0.0305, 0.0305, -0.017, 0.017, z0, z1, PAINT, c=0.005)
    return c, p
# 0.39.1: the WRENCH RACK (Andre: "I want to put the wrench inside the ship to use it in the simulation like the phone") — a plate with two
# clips and the Wrench lying on it; the Wrench is the rack's toggle (like the Phone Dock's phone): a tap of E in flight takes it.
WRACK_PIVOT = (0.0, -0.029, 0.0)
def wrench_rack():
    c, p = Mesh(), Mesh()
    p.chamfered_box(-0.115, 0.115, -0.0625, -0.0505, -0.36, 0.36, PAINT, top=0.004, base=0.002, vert=0.01)          # plate
    for z in (-0.13, 0.115):
        for x in (-0.05, 0.05): c.box(x - 0.006, x + 0.006, -0.0505, -0.012, z - 0.012, z + 0.012, DARK)          # clip posts
    for k in range(4):
        x, z = (0.09 if k % 2 else -0.09), (0.33 if k < 2 else -0.33)
        screw_hole(c, (x, -0.0505, z), 1, 1, 0.006)
    wb, wp = wrench()
    w = Mesh(); w.merge(wb)
    for a_, b_, c_, _ in wp.tris: w.tris.append((a_, b_, c_, (226, 118, 28, 54)))   # the grip in the mod's orange (a toggle is not paintable)
    return c, p, [("wrench", w, WRACK_PIVOT, (1, 1, 1), (0, 0, 0))]
def _rail_hull():
    hs = []
    h = RAIL_H; yf = h - RAIL_FLANGE_T
    for (r, y0, y1) in ((0.12, -0.25, -h), (RAIL_FLANGE_R, -h, -yf), (RAIL_TREAD_R, -yf, yf), (RAIL_FLANGE_R, yf, h)):
        m = Mesh(); m.cylinder(1, (0, (y0 + y1) / 2, 0), r, y1 - y0, (120, 120, 120, 0), n=24); hs.append(m)
    return hs
HULL_OVERRIDE["SC_WheelRail"] = _rail_hull()   # a list: one collider per cylinder   # gen_meshes: these blocks' one collider hull
# 0.38.6 (Andre, a photo of a coin-pattern rubber mat: "use this reference on every side"): round studs in a grid on EVERY face, two per
# 0.125 cell each way (the grid starts at the face's corner, so it carries on from one tile to the next), RUBBER_COIN_H proud of the face;
# the face sits that much inside the box, so nothing leaves the cell. The stud tops a touch lighter and their walls darker than the rubber,
# so they show from afar (a 2 mm relief alone did not show in the game, 0.37.6).
RUBBER_COIN_SP, RUBBER_COIN_R, RUBBER_COIN_H = 0.0625, 0.016, 0.002
RUBBER_COIN_TOP, RUBBER_COIN_WALL = (122, 122, 122, 54), (70, 70, 70, 54)
def rubber_coins(p, o, eu, ev, Lu, Lv, n, inside=None):
    """Studs on a face: corner o (on the face), unit vectors eu / ev along it, size Lu x Lv, outward normal n; inside(u, v) = False skips a
    stud (the triangles of a ramp)."""
    sp, r, hgt = RUBBER_COIN_SP, RUBBER_COIN_R, RUBBER_COIN_H
    nu, nv = int(round(Lu / sp)), int(round(Lv / sp))
    ang = [math.pi / 6 + k * math.pi / 3 for k in range(6)]
    for i in range(nu):
        for j in range(nv):
            u, v = (i + 0.5) * sp, (j + 0.5) * sp
            if u + r > Lu + 1e-9 or v + r > Lv + 1e-9: continue
            if inside is not None and not inside(u, v): continue
            c = o + eu * u + ev * v
            ring = [c + eu * (r * math.cos(t)) + ev * (r * math.sin(t)) for t in ang]
            top = [q + n * hgt for q in ring]
            for k in range(1, 5): p.tri(top[0], top[k], top[k + 1], RUBBER_COIN_TOP, nrm=n)
            for k in range(6):
                q0, q1 = ring[k], ring[(k + 1) % 6]; out = (q0 + q1) / 2 - c
                p.quad_(q0, q1, top[(k + 1) % 6], top[k], RUBBER_COIN_WALL, nrm=out)
def rubber_tile(b, ramp):
    c, p = Mesh(), Mesh()
    hx, hy, hz = b[0] / 2, b[1] / 2, b[2] / 2
    d = RUBBER_COIN_H
    X, Y, Z = np.array((1.0, 0, 0)), np.array((0, 1.0, 0)), np.array((0, 0, 1.0))
    if not ramp:
        p.box(-hx + d, hx - d, -hy + d, hy - d, -hz + d, hz - d, SEAL_PAINT)
        rubber_coins(p, np.array((-hx, hy - d, -hz)), X, Z, b[0], b[2], Y)            # top
        rubber_coins(p, np.array((-hx, -hy + d, -hz)), X, Z, b[0], b[2], -Y)          # bottom
        rubber_coins(p, np.array((-hx, -hy, hz - d)), X, Y, b[0], b[1], Z)            # +Z
        rubber_coins(p, np.array((-hx, -hy, -hz + d)), X, Y, b[0], b[1], -Z)          # -Z
        rubber_coins(p, np.array((hx - d, -hy, -hz)), Z, Y, b[2], b[1], X)            # +X
        rubber_coins(p, np.array((-hx + d, -hy, -hz)), Z, Y, b[2], b[1], -X)          # -X
        return c, p, []
    # the wedge, every face RUBBER_COIN_H inside the ramp's own shape (bottom -Y, back -Z, the slope, the two triangles at +-X)
    L = math.hypot(b[1], b[2]); n = np.array((0, b[2] / L, b[1] / L))
    y0, zb, xs = -hy + d, -hz + d, hx - d
    yt = hy - d * (1 + n[2]) / n[1]                                   # top of the back, on the slope moved d inward
    zf = -hz + (-d - n[1] * (d - 2 * hy)) / n[2]                      # front of the bottom, on the same plane
    ctr = (0, -hy / 3, -hz / 3)
    A0, B0, C0 = (-xs, y0, zb), (-xs, y0, zf), (-xs, yt, zb)
    A1, B1, C1 = (xs, y0, zb), (xs, y0, zf), (xs, yt, zb)
    p.quad_(A0, A1, B1, B0, SEAL_PAINT, center=ctr); p.quad_(A0, C0, C1, A1, SEAL_PAINT, center=ctr); p.quad_(B0, B1, C1, C0, SEAL_PAINT, center=ctr)
    p.tri(A0, B0, C0, SEAL_PAINT, center=ctr); p.tri(A1, B1, C1, SEAL_PAINT, center=ctr)
    rubber_coins(p, np.array((-hx, y0, -hz)), X, Z, b[0], zf + hz, -Y)                 # bottom
    rubber_coins(p, np.array((-hx, -hy, zb)), X, Y, b[0], yt + hy, -Z)                 # back
    ev = np.array(B0, float) - np.array(C0, float); Ls = np.linalg.norm(ev); ev = ev / Ls
    rubber_coins(p, np.array((-hx, C0[1], C0[2])), X, ev, b[0], Ls, n)                 # the slope
    # the triangles: a stud only where it is whole inside (z from the back, y from the bottom: under the line from (yt at the back) to (zf at y0))
    def tri_in(u, v):
        zz, yy = u, v; m = RUBBER_COIN_R + 0.002
        return (yy + m) <= (yt + hy) * (1 - (zz + m) / (zf + hz)) + 1e-9
    rubber_coins(p, np.array((xs, -hy, -hz)), Z, Y, zf + hz, yt + hy, X, tri_in)       # +X
    rubber_coins(p, np.array((-xs, -hy, -hz)), Z, Y, zf + hz, yt + hy, -X, tri_in)     # -X
    return c, p, []


# ------------------------------------------------------------------ 0.38.0 Circuit Chip (Andre: "a block 4x4x4 with a minified version of the
# circuit inside"; form B6: "a glass cube, with a standard base of the mod for knobs, ports etc. if needed"). A 0.5 m case: the mod's base
# (paint) at the bottom, four corner posts and a top frame, and a glass case between them ("GlassCase": the game's glass); the miniature
# of the circuit stands on the floor of the case (Chip.cs).
CHIP_FLOOR = -0.125   # 0.38.3: the base is exactly the bottom row of cells (the ports' cells)
# 0.38.3 (Andre: "4 data inputs, 4 outputs, 2 power in or out, never two ports on the same corner"; "on the side put the two power ones
# together"): inputs on the back (-Z), outputs on the front (+Z), the two power ports side by side in the middle of the +X face. The back and
# front rows use the corner cells; the +X face uses only its two middle cells, so no cell holds two ports. Chip.cs reads them in this order.
# 0.38.5 (Andre: the rings stood out of the base, "a gap", no port names, the pin did not connect): a port's position is the CENTRE of its
# cell, not the face (the game's and the other blocks' convention: Gyroscope z 0.1875 on a 0.25 face) — the game looks for the port box at
# the cell, for the cable end and for the name shown while a cable is laid.
CHIP_PORTS = ([((x, -0.1875, -0.1875), 5, 0) for x in (-0.1875, -0.0625, 0.0625, 0.1875)] +
              [((x, -0.1875, 0.1875), 4, 1) for x in (-0.1875, -0.0625, 0.0625, 0.1875)])
# 0.38.6 (Andre: the power ports did nothing — "take them out and add a scale knob"; "a switch that turns off all the logic of the
# miniature, three angle knobs with the switches, and x / y / z position knobs by the ports"; the decoration switch becomes a 3-way
# VIEW knob: normal / only the base with the ports / everything transparent): one row on each side face of the base, at the ports' height.
#   -X: LOGIC switch (on = the circuit runs in flight), VIEW knob, YAW, PITCH, ROLL knobs (the miniature's angles, -180..180 in 15 degree steps)
#   +X: X, Y, Z knobs (the miniature's place, -20..20 cm in 1 cm steps) and SCALE (between [Chip] mini_scale_min and max, 5 % steps)
# Chip.cs finds each control by its pivot (these positions). The posts and the top frame are an extra paintable renderer ("FramePaint", at
# y CHIP_FRAME_Y with the mesh that much lower) so the VIEW knob can hide them with the glass.
CHIP_ROW_Y = -0.1875
CHIP_LOGIC_SW = (-0.244, CHIP_ROW_Y, -0.19)
CHIP_KNOBS_MX = [("KnobView", -0.105), ("KnobYaw", -0.02), ("KnobPitch", 0.065), ("KnobRoll", 0.15)]
CHIP_KNOBS_PX = [("KnobX", -0.1875), ("KnobY", -0.0625), ("KnobZ", 0.0625), ("KnobScale", 0.1875)]
CHIP_FRAME_Y = 0.002
def circuit_chip(ports=None):
    c, p = Mesh(), Mesh()
    h = 0.25; f = CHIP_FLOOR
    ports = ports or CHIP_PORTS
    p.chamfered_box(-h, h, -h, f, -h, h, PAINT, top=0.006, base=0.006, vert=0.012,
                    recesses={"-z": ports_on_face(c, ports, 2, -1, -h, frame=False), "+z": ports_on_face(c, ports, 2, 1, h, frame=False),
                              "-x": [centered_recess(CHIP_LOGIC_SW[1], CHIP_LOGIC_SW[2], 0.05, 0.065, 0.006, PAINT, DARK)],
                              "-y": [centered_recess(0, 0, 0.4, 0.4, 0.008, PAINT, DARK)]})
    fp = Mesh(); dy = -CHIP_FRAME_Y
    for sx in (-1, 1):                                                   # corner posts and the top frame (extra "FramePaint")
        for sz in (-1, 1):
            fp.chamfered_box(sx * h - (0.035 if sx > 0 else 0), sx * h + (0.035 if sx < 0 else 0), f - 0.001 + dy, h + dy, sz * h - (0.035 if sz > 0 else 0), sz * h + (0.035 if sz < 0 else 0), PAINT, c=0.004)
    for sz in (-1, 1):
        fp.chamfered_box(-h + 0.034, h - 0.034, h - 0.03 + dy, h + dy, sz * h - (0.03 if sz > 0 else 0), sz * h + (0.03 if sz < 0 else 0), PAINT, c=0.004)
        fp.chamfered_box(sz * h - (0.03 if sz > 0 else 0), sz * h + (0.03 if sz < 0 else 0), h - 0.03 + dy, h + dy, -h + 0.034, h - 0.034, PAINT, c=0.004)
    # 0.38.1: the floor and the glass stop short of the posts' inner faces; the glass gets the dome's fix (y scale CHIP_GLASS_SY, mesh taller)
    c.box(-0.213, 0.213, f - 0.001, f + 0.006, -0.213, 0.213, DARK)          # the floor of the case
    glass = Mesh(); glass.box(-0.2125, 0.2125, 0.0, (h - 0.03 - f) / CHIP_GLASS_SY, -0.2125, 0.2125, LIGHT)
    ex = [("GlassCase", glass, (0.0, f, 0.0), (1, CHIP_GLASS_SY, 1)), switch_side(c, CHIP_LOGIC_SW, -1, sfx="SwitchLogic")]
    ex += [knob_side(c, (-h, CHIP_ROW_Y, z), -1, sfx=n) for n, z in CHIP_KNOBS_MX]
    ex += [knob_side(c, (h, CHIP_ROW_Y, z), 1, sfx=n) for n, z in CHIP_KNOBS_PX]
    ex.append(("FramePaint", fp, (0.0, CHIP_FRAME_Y, 0.0), (1, 1, 1)))
    return c, p, ex
# 0.38.3 Chip Pins (Andre: "put the pins, and for power too"): one cell; one port on the -Z face (data in/out, or power) and the game's knob
# on top: the data pin's 4 positions are PIN 1..4 (0.38.4: in or out by its wire — fed by the circuit = the chip's output, feeding it = the
# chip's input), the power pin's 2 positions POWER 1 and 2. Chip.cs maps them on the chip's ports.
PIN_KNOB = (0.0, 0.0625, 0.012)
def chip_pin(power):
    c, p = Mesh(), Mesh()
    h = 0.0625
    port = [((0.0, 0.0, 0.0), 5, 2 if power else 3)]   # 0.38.5: the cell's centre (was on the face)
    p.chamfered_box(-h, h, -h, h, -h, h, PAINT, c=0.006, recesses={"-z": ports_on_face(c, port, 2, -1, -h, frame=False)})
    col = (220, 60, 50, 54) if power else (64, 140, 230, 54)
    c.box(-0.05, 0.05, h - 0.0005, h + 0.0004, -0.058, -0.04, col)          # a colour strip on top, by the port: red = power, blue = data
    return c, p, [knob_a(PIN_KNOB, "Knob")]
CHIP_GLASS_SY = 0.999
GOLD_PIN = (196, 150, 62, 54)


# ------------------------------------------------------------------ 0.32.0 remote control, delivery 1 (Andre, 22/11)
# Remote Computer: a PC tower 0.5 (X) x 1.25 (Y) x 0.75 (Z). Narrow faces = front (+Z: power, main channel display, status LED) and
# back (-Z: 10 rows). Big sides: +X = side panel with a frame, -X = two fan grilles. Every clickable thing is a game actionable
# (gen_prefabs): channel displays = EPC_Actionable_Lever like the Wireless Transmitter's (100 steps, drag), switches = ActionableToggle,
# LEDs = renderers with the LED mark (the plugin paints them). The digits on the displays are the game's 3D text (the plugin writes them).
RC_BOUNDS = (0.5, 1.25, 0.75)
RC_HX, RC_HY, RC_HZ = 0.25, 0.625, 0.375
RC_PANEL_DEPTH, RC_PLATE = 0.006, 0.002          # panel recess in the case, dark plate on its bottom
RC_ZB = -(RC_HZ - RC_PANEL_DEPTH + RC_PLATE)      # back control plane (front of the back plates): -0.371
RC_ZF = -RC_ZB                                    # front control plane: +0.371
RC_ROWS = 10
RC_ROW_Y = tuple(round(0.6875 - 0.125 * n, 4) for n in range(1, RC_ROWS + 1))   # row 1 at the top (y 0.5625) .. row 10 (y -0.5625)
# back face, seen from behind (+X on the viewer's right): number | display | DEST | TYPE | VALUE | DIRECTION | LED | data port
# 0.31.35 (Andre: a 4th switch per row, DIRECTION = output / input): the 4 switches 48 mm apart, the LED a little to the right
RC_X_NUM, RC_X_DISP, RC_X_DST, RC_X_TYP, RC_X_VAL, RC_X_DIR, RC_X_LED, RC_X_PORT = -0.236, -0.155, -0.083, -0.035, 0.013, 0.061, 0.100, 0.1875
RC_DIR_UP, RC_DIR_DOWN = (235, 200, 20, 0), (40, 120, 230, 0)   # DIRECTION ticks in the game's port colours: up = input (yellow), down = output (blue)
RC_ROW_LCD = (0.074, 0.050)                       # row display (LCD) w x h
RC_MAIN_Y, RC_MAIN_X, RC_MAIN_LED_X = 0.465, 0.025, -0.150   # front: main display centre, status LED (viewer's right = -X)
RC_MAIN_LCD = (0.130, 0.090)
RC_LCD_DEPTH = 0.003                              # the LCD sticks out 3 mm from its plate; the 3D text sits 0.4 mm above it
RC_LED_R, RC_LED_H, RC_LED_OUT = 0.0058, 0.0035, 0.0012   # LED: radius, length, centre 1.2 mm out of the plate
RC_SWITCH_SCL = 0.8
RC_PORT_POWER = ((0.1875, -0.5625, 0.3125), 4, 2)                       # index 0: power (red), front, bottom cell on the viewer's left
RC_PORT_ROWS = [((RC_X_PORT, y, -0.3125), 5, 3) for y in RC_ROW_Y]      # indices 1..10: data in/out (blue + yellow; 0.31.35: the row's DIRECTION switch decides), back, row N = index N
RC_PORTS = [RC_PORT_POWER] + RC_PORT_ROWS
# 0.31.36 (Andre: "the mirrored version of the computer is missing"): "SC_RemoteComputer M" (V in the garage). The CASE is mirrored in X:
# every port on the other side (x -> -x, same order: index 0 = power, row N = index N), the fans and the side panel swap sides, the row
# plates sit on the other side of the port column. The CONTROLS are not mirrored: a panel must not read backwards, so each row's group
# (number, display, DESTINATION, TYPE, VALUE, DIRECTION, LED) keeps its left-to-right order and is only moved along X by RC_M_DX to sit on
# the mirrored plate; the front panel (CH, display, LED) stays as it is. Nothing is drawn with a negative scale: the painted digits, the
# "CH" and the 3D texts read normally. It is a model of its own (remote_computer(mirrored=True)), not gen_prefabs.mirror().
RC_M_DX = round((RC_HX - 0.006) - (RC_X_PORT - 0.0625 - 0.004), 4)       # 0.123: plate [-0.244, 0.121] -> [-0.121, 0.244]
RC_PORTS_M = [((-p_[0], p_[1], p_[2]), d_, t_) for p_, d_, t_ in RC_PORTS]
LCD = (150, 170, 140, 54)                         # light grey-green LCD (the digits are dark 3D text)
LED_WHITE = (235, 235, 235, 0)                    # LED renderers: white vertex colour, the plugin paints the colour (CRPUnlit material)


def seg_text(c, text, x0, y0, z, h, sign, color=LIGHT, w=None, t=None, step=None):
    """Small 7-segment glyphs (digits, C, H) lying on a face of normal (0, 0, sign), 0.6 mm proud. (x0, y0) = bottom corner of the FIRST
    character on the viewer's left; the text runs to the viewer's right (+X on a -Z face, -X on a +Z face)."""
    seg = {"0": "abcdef", "1": "bc", "2": "abged", "3": "abgcd", "4": "fgbc", "5": "afgcd", "6": "afgedc", "7": "abc", "8": "abcdefg", "9": "abcdfg",
           "C": "adef", "H": "bcefg"}
    w = w or h * 0.5; t = t or h * 0.14; step = step or w + h * 0.16
    r = -sign   # viewer's right along X
    za, zb_ = sorted((z, z + sign * 0.0006))
    for i, ch in enumerate(text):
        xl = x0 + r * i * step; xr = xl + r * w
        xa, xb = min(xl, xr), max(xl, xr)
        y1 = y0 + h; ym = y0 + h / 2
        # segments in "viewer" coordinates: left/right mapped onto xa/xb by the side
        L, R = (xa, xa + t) if r > 0 else (xb - t, xb), (xb - t, xb) if r > 0 else (xa, xa + t)
        bars = {"a": (xa, xb, y1 - t, y1), "d": (xa, xb, y0, y0 + t), "g": (xa, xb, ym - t / 2, ym + t / 2),
                "f": (L[0], L[1], ym, y1), "e": (L[0], L[1], y0, ym), "b": (R[0], R[1], ym, y1), "c": (R[0], R[1], y0, ym)}
        for s_ in seg.get(ch, ""):
            a0, a1, b0, b1 = bars[s_]
            c.box(a0, a1, b0, b1, za, zb_, color)


def _rc_lcd(lw, lh, sign):
    """LCD of a channel display (the lever's renderer), pivot on the plate: box w x h, RC_LCD_DEPTH out of the plate (normal (0,0,sign))."""
    m = Mesh()
    za, zb_ = sorted((0.0, sign * RC_LCD_DEPTH))
    m.box(-lw / 2, lw / 2, -lh / 2, lh / 2, za, zb_, LCD)
    return m


def _rc_bezel(c, x, y, z, lw, lh, sign, rim=0.005, hgt=0.004):
    """Frame (body) around a display, on the plate."""
    za, zb_ = sorted((z, z + sign * hgt))
    X0, X1, Y0, Y1 = x - lw / 2 - rim, x + lw / 2 + rim, y - lh / 2 - rim, y + lh / 2 + rim
    c.box(X0, X1, Y1 - rim, Y1, za, zb_, MEDIUM); c.box(X0, X1, Y0, Y0 + rim, za, zb_, MEDIUM)
    c.box(X0, X0 + rim, Y0 + rim, Y1 - rim, za, zb_, MEDIUM); c.box(X1 - rim, X1, Y0 + rim, Y1 - rim, za, zb_, MEDIUM)


def _rc_switch(c, x, y, z, sign, scl=RC_SWITCH_SCL, ticks=None):
    """Base of a two-position switch on a plate of normal (0,0,sign) (body) + the rod (returned: the toggle's renderer, pivot on the plate).
    The rod sticks out along the normal; the prefab tilts it +-20 degrees in X (on = up)."""
    lu, lv = 0.050 * scl, 0.032 * scl
    za, zb_ = sorted((z, z + sign * 0.002))
    c.box(x - lu / 2, x + lu / 2, y - lv / 2, y + lv / 2, za, zb_, MEDIUM)                                   # foot plate
    za, zb_ = sorted((z + sign * 0.002, z + sign * 0.0025))
    c.box(x - 0.012 * scl, x + 0.012 * scl, y - 0.0075 * scl, y + 0.0075 * scl, za, zb_, BLACK)               # slot
    for yy in (y + lv / 2 + 0.004, y - lv / 2 - 0.004):                                                       # up / down ticks
        za, zb_ = sorted((z, z + sign * 0.0006)); c.box(x - 0.004, x + 0.004, yy - 0.0012, yy + 0.0012, za, zb_, (ticks or (LIGHT, MEDIUM))[0 if yy > y else 1])   # ticks = (up, down) colours
    sw = Mesh()
    sw.box(-0.010 * scl, 0.010 * scl, -0.0065 * scl, 0.0065 * scl, *sorted((sign * 0.001, sign * 0.0055)), color=MEDIUM)   # pivot nub
    sw.box(-0.0068 * scl, 0.0068 * scl, -0.0045 * scl, 0.0045 * scl, *sorted((sign * 0.0045, sign * 0.0195)), color=LIGHT)  # rod
    return sw


def _rc_led_socket(c, x, y, z, sign):
    c.ring(2, (x, y, z + sign * 0.001), RC_LED_R + 0.0004, RC_LED_R + 0.0045, 0.002, BLACK, n=12)


def remote_computer(ports=None, mirrored=False):
    """mirrored (0.31.36) = the "SC_RemoteComputer M" model: see RC_M_DX. The normal model is built exactly as before."""
    c, p = Mesh(), Mesh()
    hx, hy, hz = RC_HX, RC_HY, RC_HZ
    ch = 0.006   # case chamfers (small: the corner port pockets must stay inside the faces)
    dx = RC_M_DX if mirrored else 0.0                       # the rows' controls: moved, never mirrored
    # ---- back face (-Z): one dark plate per row, the output port beside it at face level
    rec_back = ports_on_face(c, ports, 2, -1, -hz)
    rec_front = ports_on_face(c, ports, 2, 1, hz)
    px0, px1 = -hx + ch, RC_X_PORT - 0.0625 - 0.004         # row plate x: case edge .. 4 mm before the port cell
    if mirrored: px0, px1 = -px1, -px0                      # the port column is on -X: 4 mm after the port cell .. the other case edge
    for y in RC_ROW_Y:
        rec_back.append(recess(px0, px1, y - 0.054, y + 0.054, RC_PANEL_DEPTH, PAINT, DARK))
    # ---- front face (+Z): main panel (display + LED), two drive bays, a vented panel, the power port
    mp = (-0.21, 0.21, RC_MAIN_Y - 0.085, RC_MAIN_Y + 0.085)
    rec_front.append(recess(mp[0], mp[1], mp[2], mp[3], RC_PANEL_DEPTH, PAINT, DARK))
    for yb in (0.30, 0.225):
        rec_front.append(centered_recess(0.0, yb, 0.40, 0.06, 0.004, PAINT, DARK, [centered_recess(0.0, yb - 0.008, 0.30, 0.008, 0.003, BLACK, DARK)]))
    slots = [centered_recess(0.0, y, 0.36, 0.012, 0.004, BLACK, DARK) for y in np.arange(-0.40, 0.125, 0.04)]
    rec_front.append(recess(-0.21, 0.21, -0.43, 0.15, 0.004, PAINT, DARK, slots))
    # ---- +X: side panel with a frame (window) ; -X: two fan grilles ; top: vent slots
    rec_px = [centered_recess(0.0, 0.0, 1.12, 0.62, 0.008, PAINT, DARK, [centered_recess(0.0, 0.0, 1.00, 0.50, 0.004, DARK, MEDIUM)])]
    rec_nx = [centered_recess(yy, 0.0, 0.33, 0.33, 0.010, BLACK, DARK) for yy in (0.25, -0.25)]
    rec_top = [centered_recess(0.0, z, 0.36, 0.014, 0.004, BLACK, DARK) for z in (-0.20, -0.16, -0.12, 0.12, 0.16, 0.20)]
    p.chamfered_box(-hx, hx, -hy, hy, -hz, hz, PAINT, top=ch, base=ch, vert=ch,
                    recesses={"-z": rec_back, "+z": rec_front, "+x": rec_nx if mirrored else rec_px, "-x": rec_px if mirrored else rec_nx, "+y": rec_top})   # (both side layouts are symmetric about the face's centre lines)
    extras_ = []
    plate_back = -hz + RC_PANEL_DEPTH          # recess bottom (-0.369); plate in front of it up to RC_ZB
    # ---- rows
    for n, y in enumerate(RC_ROW_Y, start=1):
        c.box(px0 + 0.003, px1 - 0.003, y - 0.051, y + 0.051, RC_ZB, plate_back - 0.0002, DARK)
        seg_text(c, str(n), RC_X_NUM + dx, y - 0.013, RC_ZB, 0.026, -1)
        lw, lh = RC_ROW_LCD
        _rc_bezel(c, RC_X_DISP + dx, y, RC_ZB, lw, lh, -1)
        extras_.append(("ch_r%d" % n, _rc_lcd(lw, lh, -1), (RC_X_DISP + dx, y, RC_ZB), (1, 1, 1), (0, 0, 0), "LcdRow"))
        for key, x in (("dst", RC_X_DST + dx), ("typ", RC_X_TYP + dx), ("val", RC_X_VAL + dx), ("dir", RC_X_DIR + dx)):
            extras_.append(("%s_r%d" % (key, n), _rc_switch(c, x, y, RC_ZB, -1, ticks=(RC_DIR_UP, RC_DIR_DOWN) if key == "dir" else None), (x, y, RC_ZB), (1, 1, 1), (0, 0, 0), "SwitchBack"))
        _rc_led_socket(c, RC_X_LED + dx, y, RC_ZB, -1)
        extras_.append(("led_r%d" % n, _rc_led(), (RC_X_LED + dx, y, RC_ZB - RC_LED_OUT), (1, 1, 1), (0, 0, 0), "Led"))
    # ---- front: main panel
    c.box(mp[0] + 0.003, mp[1] - 0.003, mp[2] + 0.003, mp[3] - 0.003, hz - RC_PANEL_DEPTH + 0.0002, RC_ZF, DARK)
    lw, lh = RC_MAIN_LCD
    _rc_bezel(c, RC_MAIN_X, RC_MAIN_Y, RC_ZF, lw, lh, 1, rim=0.007, hgt=0.005)
    extras_.append(("ch_main", _rc_lcd(lw, lh, 1), (RC_MAIN_X, RC_MAIN_Y, RC_ZF), (1, 1, 1), (0, 0, 0), "LcdMain"))
    seg_text(c, "CH", 0.192, RC_MAIN_Y - 0.014, RC_ZF, 0.028, 1)
    _rc_led_socket(c, RC_MAIN_LED_X, RC_MAIN_Y, RC_ZF, 1)
    extras_.append(("led_main", _rc_led(), (RC_MAIN_LED_X, RC_MAIN_Y, RC_ZF + RC_LED_OUT), (1, 1, 1), (0, 0, 0), "Led"))
    # ---- +X frame: 4 thumb screws in the frame's corners (0.31.36: the side decoration in a mesh of its own, mirrored in X for the M)
    d = Mesh()
    for yy in (-0.53, 0.53):
        for zz in (-0.28, 0.28):
            d.screw((hx - 0.008, yy, zz), 0, 1, 0.012, 0.005, LIGHT)
    # ---- -X fans: hub + 7 blades on the black bottom, grille rings + cross bars in front
    xb = -hx + 0.010
    for yy in (0.25, -0.25):
        d.cylinder(0, (xb - 0.003, yy, 0.0), 0.035, 0.006, DARK, n=16)
        for k in range(7):
            blade = Mesh(); blade.rotated_box(0, 2 * math.pi * k / 7, (0.09, 0.026, 0.002), 0.08, DARK)
            _shift(d, blade.tris, np.array([xb - 0.002, yy, 0.0]))
        for r_ in (0.055, 0.095, 0.135):
            d.ring(0, (xb - 0.0075, yy, 0.0), r_ - 0.004, r_, 0.003, MEDIUM, n=24)
        for ang in (math.pi / 4, 3 * math.pi / 4):
            bar = Mesh(); bar.rotated_box(0, ang, (0.29, 0.006, 0.003), 0.0, MEDIUM)
            _shift(d, bar.tris, np.array([xb - 0.0075, yy, 0.0]))
        for sy in (-1, 1):
            for sz in (-1, 1):
                screw_hole(d, (-hx, yy + sy * 0.185, sz * 0.185), 0, -1, 0.008)
    if mirrored: d.mirror(0)
    c.tris.extend(d.tris)
    return c, p, extras_


def _rc_led():
    led = Mesh(); led.cylinder(2, (0, 0, 0), RC_LED_R, RC_LED_H, LED_WHITE, n=10, chamfer=0.001)
    return led


# Phone Dock: a small wireless-charger stand (0.25 block) with a smartphone resting on it, screen facing -Z (the cockpit side, like the
# steering wheel and the pedals). The phone is the renderer of a game ActionableToggle (the game outlines it and shows the hint when aimed at;
# the plugin opens the phone screen on a short E). Both toggle poses are the same: clicking never moves the phone.
DOCK_TILT = 22.0                       # phone leaning back (degrees from vertical)
DOCK_PIVOT = (0.0, -0.090, -0.030)     # bottom-centre of the phone's screen = the toggle's pivot
DOCK_PHONE = (0.078, 0.162, 0.0085)    # w, h, thickness
DOCK_BASE = (-0.10, 0.10, -0.125, -0.105, -0.10, 0.10)
PHONE_BODY, PHONE_GLASS = (40, 42, 48, 54), (8, 10, 16, 80)


def _dock_frame_to_block(m):
    m.rotate(0, DOCK_TILT); return m


def dock_click_box():
    """(offset, rotation, scale) of the phone toggle's click box, relative to the pivot: a slab over the screen, 4 mm in front of it."""
    w, h, t = DOCK_PHONE
    a = math.radians(DOCK_TILT)
    yv, zv = h / 2, -0.004
    return ((0.0, round(yv * math.cos(a) - zv * math.sin(a), 5), round(yv * math.sin(a) + zv * math.cos(a), 5)), (DOCK_TILT, 0.0, 0.0), (w + 0.006, h + 0.006, 0.014))


def phone_dock(ports=None):
    c, p = Mesh(), Mesh()
    x0, x1, y0, y1, z0, z1 = DOCK_BASE
    p.chamfered_box(x0, x1, y0, y1, z0, z1, PAINT, top=0.006, base=0.002, vert=0.012)
    c.cylinder(1, (0.07, y1 + 0.0004, -0.07), 0.004, 0.0008, GREEN_LIGHT, n=8)   # little "charging" dot (decoration) on the front-right corner
    w, h, t = DOCK_PHONE
    P = np.array(DOCK_PIVOT, float)
    # stand (body, in the phone's frame: x across, y up the plane, z = behind the screen), then tilted and moved to the pivot
    st = Mesh()
    st.chamfered_box(-0.048, 0.048, -0.006, 0.150, t + 0.0003, t + 0.012, MEDIUM, c=0.003)           # charging pad behind the phone
    st.ring(2, (0.0, 0.07, t + 0.0003), 0.022, 0.026, 0.0006, DARK, n=16)                                 # coil ring (seen only around the phone)
    st.chamfered_box(-0.046, 0.046, -0.016, 0.0, -0.011, t + 0.010, DARK, c=0.002)                       # ledge the phone stands on
    st.box(-0.046, 0.046, 0.0, 0.006, -0.011, -0.0065, DARK)                                             # front lip
    _dock_frame_to_block(st); _shift(c, st.tris, P)
    # two legs from the pad's back down to the base, and a foot block under the ledge
    a = math.radians(DOCK_TILT)
    def to_block(v): return P + np.array([v[0], v[1] * math.cos(a) - v[2] * math.sin(a), v[1] * math.sin(a) + v[2] * math.cos(a)])
    for xl in (-0.03, 0.03):
        top = to_block((xl, 0.12, t + 0.011))
        c.cylinder_between(top, np.array([xl, y1 - 0.002, top[2] + 0.035]), 0.006, MEDIUM, n=8)
    lo = to_block((0.0, -0.016, 0.0))
    c.chamfered_box(-0.05, 0.05, y1 - 0.002, lo[1] + 0.004, lo[2] - 0.016, lo[2] + 0.03, MEDIUM, c=0.003)
    # the phone (the toggle's renderer), pivot = P
    ph = Mesh()
    ph.chamfered_box(-w / 2, w / 2, 0.0, h, 0.0, t, PHONE_BODY, c=0.0025)
    ph.box(-w / 2 + 0.0025, w / 2 - 0.0025, 0.004, h - 0.004, -0.0004, 0.0, PHONE_GLASS)                 # glass
    ph.cylinder(2, (0.0, h - 0.009, -0.0006), 0.0022, 0.0004, BLACK, n=8)                                # punch-hole camera
    cols = [(70, 120, 200, 54), (90, 180, 120, 54), (210, 160, 60, 54), (200, 80, 80, 54)]
    for i in range(4):                                                                                    # app icons
        for j in range(4):
            xx = -0.024 + 0.016 * i; yy = 0.050 + 0.018 * j
            ph.box(xx - 0.0055, xx + 0.0055, yy - 0.0055, yy + 0.0055, -0.0008, -0.0004, cols[(i + j) % 4])
    ph.box(-0.020, 0.020, h - 0.040, h - 0.028, -0.0008, -0.0004, (190, 195, 205, 54))                    # clock
    ph.box(-0.012, 0.012, 0.010, 0.012, -0.0008, -0.0004, (150, 150, 155, 54))                            # home bar
    ph.chamfered_box(-w / 2 + 0.006, -w / 2 + 0.030, h - 0.036, h - 0.006, t, t + 0.0025, (60, 62, 68, 54), c=0.002)   # camera bump (back)
    for yy in (h - 0.014, h - 0.028):
        ph.cylinder(2, (-w / 2 + 0.018, yy, t + 0.0027), 0.005, 0.0006, BLACK, n=10)
    _dock_frame_to_block(ph)
    return c, p, [("phone", ph, tuple(float(v) for v in P), (1, 1, 1), (0, 0, 0))]


# ------------------------------------------------------------------ pilot seat (0.32.0)
# Andre (a player building a mech: "I just need to read the mouse movements"): the game's SC_Seat as it is (gen_prefabs.pilot_seat copies its
# GameObjects: Lower, Piston, Upper, height lever), plus two consoles of our own. Front console (on the plate, +Z edge, one cell tall): the 4
# OUTPUTS on its front face (mouse yaw, mouse pitch, button 1, button 2) and, on its top, the two range knobs and the angle / speed switch.
# Right armrest (+X: the right hand of whoever sits facing +Z), fixed on the plate: the two physical buttons (the game's EPC_Actionable_Button,
# bindable from the seat like any button). The plugin (PilotSeat.cs) finds the actionables by these positions.
PILOT_BOUNDS = (1.0, 2.0, 1.0)
PILOT_CONSOLE = (-0.25, 0.25, -1.0, -0.875, 0.375, 0.5)   # x0, x1, y0, y1, z0, z1
PILOT_PORTS = [((0.1875, -0.9375, 0.4375), 4, 1), ((0.0625, -0.9375, 0.4375), 4, 1), ((-0.0625, -0.9375, 0.4375), 4, 1), ((-0.1875, -0.9375, 0.4375), 4, 1)]
PILOT_KNOB_YAW = (0.17, 0.4375)     # (x, z) on the console's top
PILOT_KNOB_PITCH = (0.075, 0.4375)
PILOT_SWITCH = (-0.04, 0.4375)
# 0.32.1 (Andre, with the astronaut sitting: "the pilot seat's arm can go further forward"): the armrest, its post and the buttons 0.15 m toward +Z
PILOT_ARM = (0.385, 0.475, -0.505, -0.445, -0.10, 0.37)   # armrest bar (x0, x1, y0, y1, z0, z1)
PILOT_POST = (0.40, 0.46, -0.96, -0.505, 0.09, 0.21)
# 0.32.3 (Andre: "add the other arm and put one button on each arm"): the left armrest is the right one mirrored in X; button 1 (red) on the
# right armrest, button 2 (blue) on the left one, both where the hand rests
PILOT_BUTTONS = ((0.43, 0.27), (-0.43, 0.27))   # (x, z) of button 1 (right arm) and button 2 (left arm), on the armrests' tops
PILOT_BUTTON_TRAVEL = 0.006
BUTTON_RED, BUTTON_BLUE = (190, 55, 45, 30), (50, 105, 200, 30)


def knob_top(c, pos, r=0.02, h=0.016, sfx="Knob"):
    """0.32.0: knob lying on a horizontal panel (axis +Y), like knob_panel; the game turns it in Y (_rotationMin (0,-150,0) / _rotationMax
    (0,150,0)); the pointer line points to +Z in the middle of the travel."""
    x, y, z = pos
    c.ring(1, (x, y + 0.0008, z), r + 0.004, r + 0.011, 0.0016, DARK, n=16)
    knob = Mesh()
    knob.cylinder(1, (0, 0.007, 0), r, h, MEDIUM, n=12, chamfer=0.002)
    yt = 0.007 + h / 2
    knob.box(-0.0022, 0.0022, yt, yt + 0.001, 0.003, r - 0.0025, LIGHT)
    return (sfx, knob, (x, y, z), (1, 1, 1), (0, 0, 0))


def switch_top(c, pos, scl=1.0, sfx="Switch"):
    """0.32.0: switch_panel on a horizontal panel: the rod stands along +Y, the prefab tilts it in X (on / off)."""
    x, y, z = pos
    lu, lv = 0.055 * scl, 0.034 * scl
    c.box(x - lu / 2, x + lu / 2, y - 0.004 * scl, y + 0.0008, z - lv / 2, z + lv / 2, DARK)
    c.box(x - lu / 2 + 0.006 * scl, x + lu / 2 - 0.006 * scl, y - 0.007 * scl, y + 0.0004, z - lv / 2 + 0.006 * scl, z + lv / 2 - 0.006 * scl, BLACK)
    sw = Mesh()
    sw.box(-0.009 * scl, 0.009 * scl, 0.004 * scl, 0.019 * scl, -0.0055 * scl, 0.0055 * scl, LIGHT)
    sw.box(-0.011 * scl, 0.011 * scl, -0.002 * scl, 0.006 * scl, -0.008 * scl, 0.008 * scl, MEDIUM)
    return (sfx, sw, (x, y, z), (1, 1, 1), (0, 0, 0))


def pilot_seat(ports=None):
    """(body, paintable, extras = 2 knobs + switch + 2 buttons, preview = the game's seat). Only the two consoles are ours."""
    c, p = Mesh(), Mesh()
    x0, x1, y0, y1, z0, z1 = PILOT_CONSOLE
    top_rec = [centered_recess(0.065, 0.4375, 0.34, 0.09, 0.006, PAINT, DARK)]
    p.chamfered_box(x0, x1, y0, y1, z0, z1, PAINT, top=0.01, base=0.0, vert=0.01,
                    recesses={"+z": ports_on_face(c, ports or PILOT_PORTS, 2, 1, z1), "+y": top_rec})
    yk = y1 - 0.006
    extras_ = [knob_top(c, (PILOT_KNOB_YAW[0], yk, PILOT_KNOB_YAW[1]), sfx="KnobYaw"),
               knob_top(c, (PILOT_KNOB_PITCH[0], yk, PILOT_KNOB_PITCH[1]), sfx="KnobPitch"),
               switch_top(c, (PILOT_SWITCH[0], yk, PILOT_SWITCH[1]))]
    # both armrests (0.32.3: the left one = the right one mirrored): post + bar (paintable), a dark pad on top with the button's well
    for sx in (1, -1):
        q = PILOT_POST; x0, x1 = sorted((sx * q[0], sx * q[1])); p.chamfered_box(x0, x1, q[2], q[3], q[4], q[5], PAINT, top=0.0, base=0.0, vert=0.008)
        a = PILOT_ARM; x0, x1 = sorted((sx * a[0], sx * a[1])); p.chamfered_box(x0, x1, a[2], a[3], a[4], a[5], PAINT, c=0.01)
        c.box(x0 + 0.008, x1 - 0.008, a[3], a[3] + 0.002, a[4] + 0.02, a[5] - 0.02, DARK)
    a = PILOT_ARM
    for i, (bx, bz) in enumerate(PILOT_BUTTONS):
        c.ring(1, (bx, a[3] + 0.0025, bz), 0.019, 0.026, 0.001, BLACK, n=12)
        b = Mesh(); b.cylinder(1, (0, 0.007, 0), 0.018, 0.012, BUTTON_RED if i == 0 else BUTTON_BLUE, n=12, chamfer=0.003)
        extras_.append(("Button%d" % (i + 1), b, (bx, a[3] + 0.002, bz), (1, 1, 1), (0, 0, 0)))
    preview = None
    if GAME_MESH_DIR:
        preview = Mesh()
        try:
            import export_glb
            for fpath, pos, color in (("Seat Lower.asset", (0, -1, 0), BODY), ("Seat Upper.asset", (0, -0.775, 0), BODY),
                                      ("Seat Upper Paintable.asset", (0, -0.775, 0), (205, 205, 205, 20)), ("Seat Lever.asset", (0.1379, -0.815, 0), BODY)):
                path_ = os.path.join(GAME_MESH_DIR, fpath)
                if not os.path.exists(path_): continue
                vpos, vnrm, vcor, idx = export_glb.read_mesh(path_)
                P0 = np.array(pos, float)
                for k in range(0, len(idx), 3):
                    preview.tris.append(tuple(P0 + np.array(vpos[idx[k + i]]) for i in range(3)) + (color,))
        except Exception as ex:
            print("preview of the game's seat (pilot):", ex)
    return c, p, extras_, preview


def square_mask(c, y, r, half, color, n=48):
    """0.32.1: a flat plate (facing +Y) filling a square well of side 2*half, with a round window of radius r in the middle. n multiple of 8,
    so the square's corners fall on segment boundaries."""
    def circ(a): return np.array([r * math.sin(a), y, r * math.cos(a)])
    def sq(a):
        dx, dz = math.sin(a), math.cos(a); t = half / max(abs(dx), abs(dz)); return np.array([dx * t, y, dz * t])
    for k in range(n):
        a0, a1 = 2 * math.pi * k / n, 2 * math.pi * (k + 1) / n
        c.quad_(circ(a0), sq(a0), sq(a1), circ(a1), color, nrm=(0, 1, 0))


# ------------------------------------------------------------------ gyroscope sensor (0.32.0; 0.32.1 = inputs instead of switch/button, live attitude display)
# Andre ("the angle that is missing from the game's Gyro-Line" — its yaw, and its use in space): a 0.5 x 0.25 x 0.5 box that reads its own
# orientation from the physics (no sum: nothing drifts). +Z = forward, +Y = up, in whatever way it is mounted.
# 0.32.1 (Andre: "instead of the switch it could be an input too, then the button and the switch go away, the drawing gets bigger ... the static
# drawing is too ugly, it could draw the ship's angle in real time like the Gyro-Line does"): no actionables. +Z face, bottom row: pitch, roll,
# yaw (degrees) and the RESET input; top row: pitch, roll and yaw speed (degrees/s) and the MODE input (0 = gravity, 1 = free). Power on -Z.
# On top: an attitude indicator. Under a dark mask with a round window, the "Horizon" disc (sky half +Z, ground half -Z, horizon line and a
# small pitch ladder) that the plugin turns with the roll and slides with the pitch; on the mask's band, the "Heading" marker that the plugin
# turns with the yaw; a fixed orange aircraft symbol in the middle and a forward arrow on the top plate (+Z). GyroSensor.cs finds the two
# moving renderers by these positions (GYRO_HORIZON_Y / GYRO_HEADING_Y, on the block's vertical axis).
GYRO_BOUNDS = (0.5, 0.25, 0.5)
GYRO_PORTS = [((0.1875, -0.0625, 0.1875), 4, 1), ((0.0625, -0.0625, 0.1875), 4, 1), ((-0.0625, -0.0625, 0.1875), 4, 1), ((-0.1875, -0.0625, 0.1875), 4, 0),
              ((0.1875, 0.0625, 0.1875), 4, 1), ((0.0625, 0.0625, 0.1875), 4, 1), ((-0.0625, 0.0625, 0.1875), 4, 1), ((-0.1875, 0.0625, 0.1875), 4, 0),
              ((0.1875, -0.0625, -0.1875), 5, 2)]
GYRO_RECESS = 0.34          # square well on the top (side), centred on the block
GYRO_RECESS_DEPTH = 0.03
GYRO_WIN_R = 0.131          # the mask's round window
GYRO_DISC_R = 0.154         # the horizon disc: covers the window when slid (0.154 - 0.022 >= 0.131) and stays inside the main body, in front of the knob shelf (0.154 + 0.022 < 0.18)
GYRO_PITCH_SLIDE = 0.022
GYRO_HORIZON_Y = 0.125 - 0.016
GYRO_HEADING_Y = 0.125 - 0.0014   # 0.32.6: the heading mark rides on top of the bezel
GYRO_SKY, GYRO_GROUND, GYRO_ORANGE = (70, 125, 190, 54), (125, 85, 50, 54), (235, 130, 30, 54)
# 0.32.4 (Andre, with the gyroscope on a vertical panel: "its default position should be changeable, a knob on top, and knobs for its starting
# angles, like the game's radar and Gyro-Line"): 4 knobs — MOUNT (how it is mounted: 6 presets) and YAW / PITCH / ROLL offsets.
# 0.32.5 (Andre: "all the knobs in one row on top, closer to the power input"): one row along the back (-Z, the power port's side).
# 0.32.6 (Andre, with the game's radar and Gyro-Line next to it: "can the knob be identical? ... nicer detail, curves, bevels, vanilla level"):
# the knobs ARE the game's (mesh "Knob A", by marker; KNOB_A_GUID in gen_prefabs) and sit like on the Gyro-Line: on a shelf whose top is
# at the Gyro-Line's top height (0.095), pivot 0.0074 above it, so they end inside the block's box. GyroSensor.cs finds them by these positions.
GYRO_SHELF_Y = 0.095
GYRO_SHELF_Z = -0.18        # the shelf goes from the back face to here
GYRO_KNOB_Y = GYRO_SHELF_Y + 0.0074
GYRO_KNOB_Z = -0.215
GYRO_KNOBS = (("KnobMount", -0.18, GYRO_KNOB_Z), ("KnobYaw", -0.06, GYRO_KNOB_Z), ("KnobPitch", 0.06, GYRO_KNOB_Z), ("KnobRoll", 0.18, GYRO_KNOB_Z))
KNOB_A_DARK, KNOB_A_WHITE = (42, 42, 42, 0), (234, 234, 234, 0)


def knob_a(pos, sfx):
    """0.32.6: stand-in for the game's "Knob A" (octagon, radius 0.026, from 7 mm under the pivot to 20 mm above, white pointer to +Z) — only the
    inventory picture uses it: in the prefab the renderer points to the game's own mesh."""
    k = Mesh()
    k.cylinder(1, (0, 0.0065, 0), 0.0259, 0.027, KNOB_A_DARK, n=8, rot0=math.pi / 8, chamfer=0.004)
    y = 0.0202
    k.tri(np.array([-0.0075, y, 0.002]), np.array([0.0, y, 0.0279]), np.array([0.0075, y, 0.002]), KNOB_A_WHITE, nrm=(0, 1, 0))
    k.quad_(np.array([-0.0075, y, 0.002]), np.array([0.0075, y, 0.002]), np.array([0.004, y, -0.004]), np.array([-0.004, y, -0.004]), KNOB_A_WHITE, nrm=(0, 1, 0))
    return (sfx, k, tuple(pos), (1, 1, 1), (0, 0, 0))


def gyroscope(ports=None):
    c, p = Mesh(), Mesh()
    hx, hy, hz = [b / 2 for b in GYRO_BOUNDS]
    ports = ports or GYRO_PORTS
    side = [centered_recess(-0.012, 0.115, 0.15, 0.13, 0.006, DARK, DARK), centered_recess(-0.012, -0.045, 0.15, 0.11, 0.006, DARK, DARK)]   # (y, z): two sunk panels, like the Gyro-Line's sides
    # the main body (front, the display) and the lower shelf at the back with the knobs
    p.chamfered_box(-hx, hx, -hy, hy, GYRO_SHELF_Z, hz, PAINT, c=0.012,
                    recesses={"+z": ports_on_face(c, ports, 2, 1, hz), "+x": side, "-x": side,
                              "+y": [centered_recess(0, 0, GYRO_RECESS, GYRO_RECESS, GYRO_RECESS_DEPTH, BLACK, DARK)]})
    shelf_side = [centered_recess(-0.025, -0.215, 0.11, 0.045, 0.005, DARK, DARK)]
    p.chamfered_box(-hx, hx, -hy, GYRO_SHELF_Y, -hz, GYRO_SHELF_Z + 0.04, PAINT, c=0.012,
                    recesses={"-z": ports_on_face(c, ports, 2, -1, -hz), "+x": shelf_side, "-x": shelf_side})
    ym = hy - 0.008
    square_mask(c, ym, GYRO_WIN_R, GYRO_RECESS / 2, DARK)                                   # the mask over the well, with the round window
    R = GYRO_WIN_R                                                                           # the bezel: a raised ring with a slanted inner lip
    c.lathe([(R, 0.0), (R + 0.021, 0.0), (R + 0.016, 0.006), (R + 0.004, 0.006), (R, 0.0)], 1, (0, ym, 0), MEDIUM, n=48, lids=False,
            colors=[DARK, MEDIUM, BODY, LIGHT])
    yb = ym + 0.0063
    for k in range(-3, 4):                                                                  # bank marks on the bezel, every 30 degrees around the front
        a = k * math.pi / 6
        rr0, rr1 = R + 0.006, R + (0.015 if k == 0 else 0.013)
        u = np.array([math.sin(a), 0, math.cos(a)]); t = np.array([math.cos(a), 0, -math.sin(a)]) * (0.0022 if k == 0 else 0.0013)
        P0, P1 = u * rr0 + np.array([0, yb, 0]), u * rr1 + np.array([0, yb, 0])
        c.quad_(P0 - t, P1 - t, P1 + t, P0 + t, BLACK, nrm=(0, 1, 0))
    for sx in (-1, 1):                                                                      # 4 screws on the mask's corners
        for sz in (-1, 1):
            c.cylinder(1, (sx * 0.152, ym + 0.0008, sz * 0.152), 0.0075, 0.0016, LIGHT, n=8, rot0=math.pi / 8)
            c.box(sx * 0.152 - 0.005, sx * 0.152 + 0.005, ym + 0.0016, ym + 0.0019, sz * 0.152 - 0.001, sz * 0.152 + 0.001, BLACK)
    ya = hy - 0.012                                                                         # the fixed aircraft symbol (orange), above the disc
    c.box(-0.075, -0.022, ya - 0.0015, ya + 0.0015, -0.004, 0.004, GYRO_ORANGE)
    c.box(0.022, 0.075, ya - 0.0015, ya + 0.0015, -0.004, 0.004, GYRO_ORANGE)
    c.box(-0.022, -0.016, ya - 0.0015, ya + 0.0015, -0.018, 0.004, GYRO_ORANGE)
    c.box(0.016, 0.022, ya - 0.0015, ya + 0.0015, -0.018, 0.004, GYRO_ORANGE)
    c.cylinder(1, (0, ya, 0), 0.006, 0.003, GYRO_ORANGE, n=10)
    az = hz - 0.04                                                                          # forward arrow on the front strip (+Z), in a dark inlay
    c.box(-0.05, 0.05, hy - 0.0002, hy + 0.0003, az - 0.026, az + 0.026, DARK)
    c.tri(np.array([-0.022, hy + 0.0008, az - 0.016]), np.array([0, hy + 0.0008, az + 0.018]), np.array([0.022, hy + 0.0008, az - 0.016]), LIGHT, nrm=(0, 1, 0))
    # the moving parts: the horizon disc (turned by the roll, slid by the pitch) and the heading marker (turned by the yaw)
    hzn = Mesh()
    Rd = GYRO_DISC_R
    hzn.arc(1, (0, 0, 0), 0.0005, Rd, 0.002, -math.pi / 2, math.pi / 2, GYRO_SKY, n=24)
    hzn.arc(1, (0, 0, 0), 0.0005, Rd, 0.002, math.pi / 2, 3 * math.pi / 2, GYRO_GROUND, n=24)
    hzn.box(-Rd + 0.01, Rd - 0.01, 0.001, 0.0016, -0.0025, 0.0025, LIGHT)                  # the horizon line
    for zz, w in ((0.025, 0.03), (0.05, 0.045), (-0.025, 0.03), (-0.05, 0.045)):              # pitch ladder
        hzn.box(-w / 2, w / 2, 0.001, 0.0016, zz - 0.0012, zz + 0.0012, LIGHT)
    hdg = Mesh()
    r0, r1 = R + 0.004, R + 0.017
    hdg.tri(np.array([0, 0.0005, r0]), np.array([0.009, 0.0005, r1]), np.array([-0.009, 0.0005, r1]), GYRO_ORANGE, nrm=(0, 1, 0))
    hdg.tri(np.array([0, -0.0003, r0]), np.array([0.009, -0.0003, r1]), np.array([-0.009, -0.0003, r1]), GYRO_ORANGE, nrm=(0, -1, 0))
    extras_ = [("Horizon", hzn, (0.0, GYRO_HORIZON_Y, 0.0), (1, 1, 1), (0, 0, 0)), ("Heading", hdg, (0.0, GYRO_HEADING_Y, 0.0), (1, 1, 1), (0, 0, 0))]
    for sfx, kx, kz in GYRO_KNOBS:
        extras_.append(knob_a((kx, GYRO_KNOB_Y, kz), sfx))
    return c, p, extras_


# ------------------------------------------------------------------ reaction wheel (0.32.0; 0.32.1 = a 4x1x4 plate with a flywheel that turns)
# Andre ("both are cool to have"). 0.32.1 (Andre: "the 4x4 block doesn't match and has too much empty space ... 2x2x2, 2x4x1 or 4x4x1"): a
# 0.5 x 0.125 x 0.5 plate like the Slip Ring, glue on all 6 faces. +Z edge: inputs pitch, yaw, roll (-1..1 of the maximum torque, block axes:
# +Z forward, +Y up) and the output (how full the flywheel is, -1..1, the fullest axis); power on the -Z edge. On top, in a round well, the
# "Flywheel" (an extra renderer on the block's axis) that ReactionWheel.cs spins as fast as the flywheel is full (direction = its sign).
WHEEL_BOUNDS = (0.5, 0.125, 0.5)
WHEEL_PORTS = [((0.1875, 0.0, 0.1875), 4, 0), ((0.0625, 0.0, 0.1875), 4, 0), ((-0.0625, 0.0, 0.1875), 4, 0), ((-0.1875, 0.0, 0.1875), 4, 1),
               ((0.1875, 0.0, -0.1875), 5, 2)]
WHEEL_FLY_Y = 0.0625 - 0.009
# 0.32.8 (Andre: "two switches so the reaction wheel locks at any angle"): on the -Z edge, next to the power port, two switches — PITCH hold
# (x -0.0625) and YAW hold (x -0.1875). On = the wheel holds that axis where it was when switched on (its input is then ignored). ReactionWheel.cs
# finds them by these positions.
WHEEL_SWITCHES = (("SwitchPitch", -0.0625), ("SwitchYaw", -0.1875))


def reaction_wheel(ports=None):
    c, p = Mesh(), Mesh()
    hx, hy = 0.25, 0.0625
    ports = ports or WHEEL_PORTS
    rec = {"+z": ports_on_face(c, ports, 2, 1, hx), "-z": ports_on_face(c, ports, 2, -1, -hx) + [centered_recess(-0.125, 0.0, 0.23, 0.09, 0.004, DARK, DARK)],
           "+y": [centered_recess(0, 0, 0.42, 0.42, 0.018, BLACK, DARK)]}
    p.chamfered_box(-hx, hx, -hy, hy, -hx, hx, PAINT, c=0.006, recesses=rec)
    extras_ = [switch_panel(c, (sx, 0.0, -hx + 0.004), -1, sfx=sfx) for sfx, sx in WHEEL_SWITCHES]   # 0.32.8: the hold switches
    yt = hy - 0.003
    square_mask(c, yt, 0.19, 0.21, DARK)                                        # the well's mask, round window
    c.ring(1, (0, yt + 0.0004, 0), 0.19, 0.197, 0.0008, MEDIUM, n=40)        # rim
    for i in range(4):                                                         # 4 screws on the mask's corners
        a = math.pi / 4 + i * math.pi / 2
        c.cylinder(1, (0.205 * math.cos(a), yt + 0.0005, 0.205 * math.sin(a)), 0.006, 0.001, LIGHT, n=8, rot0=math.pi / 8)
    c.cylinder(1, (0, hy - 0.017, 0), 0.03, 0.004, MEDIUM, n=12)              # the bearing under the hub
    fw = Mesh()                                                                # the flywheel: rim, web with 6 holes, hub
    fw.ring(1, (0, 0, 0), 0.15, 0.185, 0.008, LIGHT, n=36)
    fw.cylinder(1, (0, -0.001, 0), 0.15, 0.003, MEDIUM, n=36)
    for i in range(6):
        a = i * math.pi / 3
        fw.cylinder(1, (0.095 * math.cos(a), 0.0008, 0.095 * math.sin(a)), 0.026, 0.0014, BLACK, n=12)
    fw.cylinder(1, (0, 0.002, 0), 0.032, 0.006, DARK, n=12)
    fw.box(-0.004, 0.004, 0.005, 0.0062, 0.0, 0.03, LIGHT)                    # a mark on the hub (shows the spin)
    fw.box(-0.005, 0.005, 0.0016, 0.0022, 0.152, 0.183, BUTTON_RED)           # a red mark on the rim (shows the spin)
    return c, p, [("Flywheel", fw, (0.0, WHEEL_FLY_Y, 0.0), (1, 1, 1), (0, 0, 0))] + extras_


# ------------------------------------------------------------------ 0.33.1 Suspension (a player via Andre: "something like a spring, for shock
# absorption"; Andre: "a suspension, with two attachments, one at each end, very much like Scrap Mechanic's"). 0.5 m block: the base glues at
# the bottom, the top face is loose (like the piston) and rides on an orange coil spring around a damper. The plugin (Suspension.cs) moves the
# "Head" (top plate + damper rod) and stretches the "Coil" (PostTransformMatrix) by how far the spring is pressed. Stiffness knob on the +Z face.
SUSP_HEAD_Y, SUSP_COIL_Y, SUSP_COIL_REST = 0.475, -0.308, 0.746   # the plugin uses the same numbers
SUSP_BOUNDS = (0.5, 1.0, 0.5)      # 0.33.1c (Andre: "it has to be long vertically ... 4 wide and long, 8 tall"): one tall spring around the damper
SUSP_KNOB = (0.0, -0.41)
SUSP_SOLID_TOP = 0.2               # 0.33.3: the collider ends here (rest height of the plate 0.5 - travel 0.30); the plugin sweeps the rest
SPRING = (222, 112, 36, 54)


def suspension():
    # 0.33.1d (Andre: "better, but too square"): everything round — a round mounting flange, a round housing with ribs, a round top plate
    c, p = Mesh(), Mesh()
    hx, h, top = 0.25, 0.5, -0.32
    fl = -0.47                                                              # top of the mounting flange
    p.lathe([(0.0, -h), (0.236, -h), (0.245, -h + 0.009), (0.245, fl - 0.006), (0.236, fl), (0.0, fl)], 1, (0, 0, 0), PAINT, n=32, lids=False)   # flange
    p.lathe([(0.0, fl), (0.196, fl), (0.208, fl + 0.012), (0.208, top - 0.014), (0.192, top), (0.0, top)], 1, (0, 0, 0), PAINT, n=32, lids=False)   # housing
    for i in range(16):                                                     # ribs around the housing
        a = 2 * math.pi * i / 16
        c.cylinder_between((0.209 * math.cos(a), fl + 0.025, 0.209 * math.sin(a)), (0.209 * math.cos(a), top - 0.025, 0.209 * math.sin(a)), 0.006, DARK, n=6)
    for i in range(8):                                                      # bolts on the flange
        a = math.pi / 8 + i * math.pi / 4
        c.screw((0.226 * math.cos(a), fl, 0.226 * math.sin(a)), 1, 1, 0.011, 0.006, LIGHT)
    # the knob on a small flat boss at the front (+Z)
    c.box(-0.06, 0.06, SUSP_KNOB[1] - 0.05, SUSP_KNOB[1] + 0.05, 0.19, hx - 0.006, PAINT)
    c.cylinder(1, (0, top + 0.006, 0), 0.17, 0.012, MEDIUM, n=24, chamfer=0.003)      # lower spring seat
    # 0.35.0 (Andre: "the suspension has a z-fighting glitch"): the damper body ended at y 0, the same plane as the top of its collar —
    # two faces in one plane flicker. The body now stops 4 mm under the collar's top
    c.cylinder(1, (0, (top + 0.012 - 0.004) / 2, 0), 0.065, -(top + 0.012) - 0.004, DARK, n=16, chamfer=0.005)   # damper body (up to y -0.004)
    c.ring(1, (0, -0.006, 0), 0.038, 0.072, 0.012, LIGHT, n=16, chamfer=0.002)
    for yb in (-0.2, -0.1):                                                 # two bands on the damper body
        c.ring(1, (0, yb, 0), 0.065, 0.069, 0.01, MEDIUM, n=16)
    extras_ = [knob_panel(c, (SUSP_KNOB[0], SUSP_KNOB[1], hx - 0.006), 1)]
    # coil: built at its real rest length, then squeezed to 1 m tall in y (the plugin's PostTransformMatrix scales it back by SUSP_COIL_REST,
    # so the wire is round at rest)
    coil = Mesh(); R, rw, turns, L = 0.135, 0.015, 8.0, SUSP_COIL_REST
    n = int(turns * 20); pts = []
    for k in range(n + 1):
        t = k / n; a = 2 * math.pi * turns * t
        pts.append((R * math.cos(a), rw + (L - 2 * rw) * t, R * math.sin(a)))
    coil.tube(pts, rw, SPRING, n=8, elbows=False)
    coil.tris = [tuple(np.array([v[0], v[1] / L, v[2]]) for v in tr[:3]) + (tr[3],) for tr in coil.tris]
    extras_.append(("Coil", coil, (0.0, SUSP_COIL_Y, 0.0), (1, SUSP_COIL_REST, 1)))
    # head: a round top plate (flush with the block's top face at rest) with bolts and a centre cap, the upper spring seat and the damper rod
    hd = Mesh()
    # 0.35.0 (z-fighting): the coloured ring and the centre cap were 1 mm films lying on the plate (and 1.5 mm above the block's top
    # face, inside whatever is glued there). The plate's top is now 5 mm lower and they are real 5 mm rings, flush with the top face
    hd.lathe([(0.0, -0.025), (0.222, -0.025), (0.236, -0.013), (0.236, 0.008), (0.222, 0.020), (0.0, 0.020)], 1, (0, 0, 0), MEDIUM, n=32, lids=False)
    hd.ring(1, (0, 0.0225, 0), 0.12, 0.2, 0.005, BODY, n=32, chamfer=0.0015)
    hd.cylinder(1, (0, 0.0225, 0), 0.05, 0.005, DARK, n=16, chamfer=0.0015)
    for i in range(6):
        a = i * math.pi / 3
        hd.screw((0.16 * math.cos(a), 0.020, 0.16 * math.sin(a)), 1, 1, 0.012, 0.005, LIGHT)
    hd.cylinder(1, (0, -0.031, 0), 0.17, 0.012, MEDIUM, n=24, chamfer=0.003)
    hd.cylinder(1, (0, -0.037 - 0.22, 0), 0.032, 0.44, METAL, n=12)
    extras_.append(("Head", hd, (0.0, SUSP_HEAD_Y, 0.0), (1, 1, 1)))
    return c, p, extras_


# ------------------------------------------------------------------ 0.33.1 Stabilizer (Andre: "the Zelda stabilizer, only it uses a lot of
# power, a big heavy block as if it had a magnetic field"; 0.33.1b: "still too small" -> 12x6x12). 1.5 x 0.75 x 1.5, glue on all 6 faces.
# A copper toroidal coil wound with dark straps around a core column, four pylons, and on top the "Rotor" (an extra on the axis) that
# Stabilizer.cs spins while the field is up. +Z edge, bottom row: STRENGTH input, EFFORT output, power.
STAB_K = 1.5
STAB_BOUNDS = (1.5, 0.75, 1.5)
STAB_PORTS = [((-0.3125, -0.3125, 0.6875), 4, 0), ((0.0625, -0.3125, 0.6875), 4, 1), ((0.4375, -0.3125, 0.6875), 4, 2),
              ((-0.3125, -0.3125, -0.6875), 5, 0), ((0.0625, -0.3125, -0.6875), 5, 0), ((0.4375, -0.3125, -0.6875), 5, 0)]   # 0.37.1: PITCH target, ROLL target, HEADING (on -Z)
STAB_SWITCH = (-0.5625, -0.275)   # 0.37.1: the HOLD HEADING switch on the -Z face (x, y); Stabilizer.cs finds it by this position
STAB_TOP = -0.175                    # top of the base plate
STAB_DOME_Y, STAB_DOME_R = -0.135, 0.4   # the glass dome: a hemisphere on the dome floor
STAB_GYRO_Y = 0.055                  # centre of the gimbal (GimbalOuter sits here, GimbalInner 4 mm and Rotor 8 mm above: Stabilizer.cs tells them apart by that)
STAB_LED_Y = 0.031                   # the light ring on top of the coil ring
STAB_DOME_SY = 0.999                 # the dome's y scale in the prefab (its mesh is that much flatter)
STAB_TILT_MAX = 33.0                 # degrees the gimbal can lean inside the dome
COPPER, FIELD, GOLD = (190, 104, 44, 54), (86, 200, 236, 54), (196, 150, 62, 54)


def stabilizer(ports=None, port_frames=True):
    """0.33.1e (Andre: "much better model ... very sci-fi but without looking fake; too simple and silly today"; he picked sketch 1 = the
    superconducting ring + the glass dome + the gyroscope): a ring of 12 coil segments (copper windings and dark cryostat segments, gold
    clamps between them) around a glass dome; under the dome a compass gimbal — outer ring on two posts (turns about X), inner ring with a
    vertical hoop (turns about Z inside the outer one) and the rotor — that Stabilizer.cs keeps LEVEL while the block leans, with the rotor
    spinning by the effort. On the coil ring a light ring (LED material) glows with the effort. Four capacitor canisters in the corners feed
    the ring. Extras: GimbalOuter, GimbalInner, Rotor, led_ring, GlassDome (the game's glass; not drawn in the icon)."""
    c, p = Mesh(), Mesh()
    k = STAB_K
    hx, hy = STAB_BOUNDS[0] / 2, STAB_BOUNDS[1] / 2
    top = STAB_TOP; yv = (-hy + top) / 2
    ports = ports or STAB_PORTS
    slots = (-0.54, -0.45, -0.36, -0.27, 0.27, 0.36, 0.45, 0.54)
    side = lambda: [centered_recess(yv, 0, 0.1, 1.3, 0.006, PAINT, DARK, [centered_recess(yv, z, 0.06, 0.04, 0.012, BLACK, DARK) for z in slots])]
    rec = {"+z": ports_on_face(c, ports, 2, 1, hx, frame=port_frames), "+x": side(), "-x": side(),
           "-z": ports_on_face(c, ports, 2, -1, -hx, frame=port_frames),   # 0.37.1: the vents made room for the three target inputs and the switch
           "-y": [centered_recess(0, 0, 1.26, 1.26, 0.012, PAINT, DARK)],
           "+y": [centered_recess(0, 0, 1.4, 1.4, 0.006, PAINT, DARK)]}
    p.chamfered_box(-hx, hx, -hy, top, -hx, hx, PAINT, top=0.02, base=0.01, vert=0.03, recesses=rec)
    # ---- the coil ring: 12 segments on a cradle
    RT, rt, ty = 0.56, 0.1, top + 0.1
    arc = lambda r, y, a0, a1, n: [(r * math.cos(a0 + (a1 - a0) * i / n), y, r * math.sin(a0 + (a1 - a0) * i / n)) for i in range(n + 1)]
    for i in range(12):
        a0 = 2 * math.pi * i / 12 + 0.035; a1 = 2 * math.pi * (i + 1) / 12 - 0.035
        if i % 2 == 0:
            c.tube(arc(RT, ty, a0, a1, 6), rt, COPPER, n=14, elbows=False)
            for j in range(1, 6):                                              # winding grooves
                a = a0 + (a1 - a0) * j / 6
                c.tube(arc(RT, ty, a - 0.006, a + 0.006, 1), rt + 0.003, DARK, n=14, elbows=False)
        else:
            c.tube(arc(RT, ty, a0, a1, 6), rt, DARK, n=14, elbows=False)       # cryostat segment
            am = (a0 + a1) / 2
            c.tube(arc(RT, ty, am - 0.05, am + 0.05, 2), rt + 0.008, MEDIUM, n=14, elbows=False)
            c.cylinder(1, (RT * math.cos(am), ty + rt + 0.012, RT * math.sin(am)), 0.03, 0.016, LIGHT, n=10)   # service cap
        ag = 2 * math.pi * i / 12                                              # gold clamp between two segments, on a foot
        c.tube(arc(RT, ty, ag - 0.03, ag + 0.03, 2), rt + 0.012, GOLD, n=14, elbows=False)
        fx, fz = RT * math.cos(ag), RT * math.sin(ag)
        c.cylinder(1, (fx, (top + ty - rt) / 2 - 0.0, fz), 0.05, max(0.01, ty - rt - top + 0.02), MEDIUM, n=8)
    # ---- four capacitor canisters in the corners, piped to the ring
    for sx in (-1, 1):
        for sz in (-1, 1):
            px, pz = sx * 0.63, sz * 0.63
            c.cylinder(1, (px, top + 0.11, pz), 0.075, 0.22, MEDIUM, n=14, chamfer=0.012)
            for yb in (0.05, 0.17): c.ring(1, (px, top + yb, pz), 0.075, 0.082, 0.02, GOLD, n=14)
            c.cylinder(1, (px, top + 0.226, pz), 0.04, 0.012, FIELD, n=12)
            a = math.atan2(pz, px)
            c.tube([(px, top + 0.16, pz), (px - 0.07 * math.cos(a), top + 0.16, pz - 0.07 * math.sin(a)), ((RT + rt * 0.7) * math.cos(a), ty + rt * 0.5, (RT + rt * 0.7) * math.sin(a))], 0.016, BLACK, n=6)
    # ---- the dome floor, its rim and the two gimbal posts
    y0 = STAB_DOME_Y; gy = STAB_GYRO_Y
    c.cylinder(1, (0, (top + y0) / 2, 0), 0.44, y0 - top, DARK, n=32, chamfer=0.006)
    c.ring(1, (0, y0 + 0.01, 0), STAB_DOME_R - 0.012, STAB_DOME_R + 0.02, 0.02, LIGHT, n=40)       # the dome's seat
    for i in range(12):
        a = 2 * math.pi * (i + 0.5) / 12
        c.screw(((STAB_DOME_R + 0.004) * math.cos(a), y0 + 0.02, (STAB_DOME_R + 0.004) * math.sin(a)), 1, 1, 0.008, 0.004, MEDIUM)
    c.ring(1, (0, y0 + 0.002, 0), 0.2, 0.32, 0.004, MEDIUM, n=32)                                   # floor plate rings
    c.cylinder(1, (0, y0 + 0.004, 0), 0.08, 0.008, FIELD, n=20)
    R1, R2, RR = 0.26, 0.215, 0.15
    for sx in (-1, 1):
        c.box(sx * 0.31 - 0.022, sx * 0.31 + 0.022, y0, gy + 0.03, -0.035, 0.035, MEDIUM)            # post
        c.cylinder_between((sx * 0.29, gy, 0), (sx * 0.333, gy, 0), 0.02, GOLD, n=10)                # bearing cap
    # ---- extras
    circ = lambda r, axis, n=36: [((r * math.cos(2 * math.pi * i / n), 0.0, r * math.sin(2 * math.pi * i / n)) if axis == 1 else
                                   (r * math.cos(2 * math.pi * i / n), r * math.sin(2 * math.pi * i / n), 0.0)) for i in range(n + 1)]
    go = Mesh()                                                                 # outer gimbal: ring in XZ, pivot pins along X
    go.tube(circ(R1, 1), 0.016, GOLD, n=8, elbows=False)
    for sx in (-1, 1): go.cylinder_between((sx * R1, 0, 0), (sx * 0.295, 0, 0), 0.011, LIGHT, n=8)
    gi = Mesh(); d = -0.004                                                     # inner gimbal: ring in XZ, pins along Z, a vertical hoop holding the rotor's axle
    gi.tube([(x, y + d, z) for x, y, z in circ(R2, 1)], 0.013, LIGHT, n=8, elbows=False)
    for sz in (-1, 1): gi.cylinder_between((0, d, sz * R2), (0, d, sz * (R1 - 0.004)), 0.01, GOLD, n=8)
    gi.tube([(x, y + d, z) for x, y, z in circ(0.172, 2)], 0.009, LIGHT, n=6, elbows=False)
    for sy in (-1, 1): gi.cylinder(1, (0, d + sy * 0.166, 0), 0.02, 0.018, GOLD, n=10)
    ro = Mesh(); d = -0.008                                                     # rotor: heavy disc with a field band, axle, marks that show the spin
    ro.cylinder(1, (0, d, 0), RR, 0.06, DARK, n=28, chamfer=0.014)
    ro.ring(1, (0, d, 0), RR, RR + 0.008, 0.026, FIELD, n=28)
    ro.cylinder(1, (0, d, 0), 0.016, 0.32, METAL, n=10)
    ro.cylinder(1, (0, d, 0), 0.05, 0.084, MEDIUM, n=14, chamfer=0.008)
    for i in range(3):
        a = 2 * math.pi * i / 3
        for sy in (-1, 1): ro.cylinder(1, (0.1 * math.cos(a), d + sy * 0.0303, 0.1 * math.sin(a)), 0.022, 0.0008, GOLD, n=10)
    led = Mesh(); led.ring(1, (0, 0, 0), RT - 0.016, RT + 0.016, 0.012, LED_WHITE, n=48)
    # 0.33.1f (Andre: "the dome follows the player instead of staying on the block"): drawn with scale 1 the game's glass came out at the
    # world's origin (where the player is). The piston's guide bar — the same glass, and it draws in place — has a y scale that is not 1, which
    # makes the game keep a full matrix for the renderer instead of a rotation + position pair. So the dome is modeled STAB_DOME_SY times
    # flatter and scaled back by it in the prefab: the same shape, with a full matrix.
    dome = Mesh(); R = STAB_DOME_R; m = 12
    dome.lathe([(R * math.cos(math.pi / 2 * i / m), R * math.sin(math.pi / 2 * i / m) / STAB_DOME_SY) for i in range(m + 1)], 1, (0, 0, 0), LIGHT, n=36, lids=False)
    return c, p, [("GimbalOuter", go, (0.0, gy, 0.0), (1, 1, 1), (0, 0, 0)), ("GimbalInner", gi, (0.0, gy + 0.004, 0.0), (1, 1, 1), (0, 0, 0)),
                  ("Rotor", ro, (0.0, gy + 0.008, 0.0), (1, 1, 1), (0, 0, 0)), ("led_ring", led, (0.0, STAB_LED_Y, 0.0), (1, 1, 1)),
                  ("GlassDome", dome, (0.0, STAB_DOME_Y + 0.02, 0.0), (1, STAB_DOME_SY, 1)),
                  switch_panel(c, (STAB_SWITCH[0], STAB_SWITCH[1], -hx + 0.004), -1, sfx="SwitchHold")]   # 0.37.1: HOLD HEADING


# 0.36.1 (Andre: "I also want a mini version of the stabilizer"): Mini Stabilizer, the Stabilizer at half size — 6x3x6 cells
# (0.75 x 0.375 x 0.75 m). The same model scaled by 0.5, with the three ports at their REAL size: the model is built in a space twice as
# big (ports and their pockets doubled) and then everything is halved. The base is 10 cm tall and a port's cell 12.5: the pockets are cut
# at the base's top edge, without the frame ring (as on the Mini Bearing). The extras sit at half their height — the few-millimetre steps
# the plugin tells the gimbal's three pieces apart by are halved too (Stabilizer.cs goes by the block's scale).
MINI_STAB_S = 0.5
MINI_STAB_BOUNDS = (0.75, 0.375, 0.75)
MINI_STAB_PORTS = [((-0.1875, -0.125, 0.3125), 4, 0), ((-0.0625, -0.125, 0.3125), 4, 1), ((0.0625, -0.125, 0.3125), 4, 2),
                   ((-0.1875, -0.125, -0.3125), 5, 0), ((-0.0625, -0.125, -0.3125), 5, 0), ((0.0625, -0.125, -0.3125), 5, 0)]   # 0.37.1
def mini_stabilizer(ports=None):
    global PORT_SIDE, PORT_DEPTH, PORT_RIN, PORT_RO
    s = MINI_STAB_S
    saved = (PORT_SIDE, PORT_DEPTH, PORT_RIN, PORT_RO)
    PORT_SIDE, PORT_DEPTH, PORT_RIN, PORT_RO = [v / s for v in saved]
    try: c, p, ex = stabilizer([((q[0] / s, q[1] / s, q[2] / s), d, t) for q, d, t in (ports or MINI_STAB_PORTS)], port_frames=False)
    finally: PORT_SIDE, PORT_DEPTH, PORT_RIN, PORT_RO = saved
    def half(m):
        r = Mesh(); r.tris = [tuple(np.array(v, float) * s for v in tr[:3]) + (tr[3],) for tr in m.tris]; return r
    out = [(x[0], half(x[1]), tuple(v * s for v in x[2]), x[3]) + tuple(x[4:]) for x in ex]
    return half(c), half(p), out


# ------------------------------------------------------------------ 0.43.0 Gravity Generator (Andre: "something like the wind shield generator, only
# a gravity generator ... to build a claw machine, billiards, basketball") and the Balls. 1 x 0.75 x 1 m (8x6x8 cells), glue on all 6 faces.
# A base with four curved claws around a glowing core and two tilted rings that turn against each other (GravityGen.cs, faster with the field);
# "led_field" is a cube of 1 m edges, only its edges, that the plugin stretches to the size of the area while the Wrench is in the hand.
GRAV_BOUNDS = (1.0, 0.75, 1.0)
GRAV_PORTS = [((-0.3125, -0.3125, 0.4375), 4, 0), ((-0.1875, -0.3125, 0.4375), 4, 0), ((0.0625, -0.3125, 0.4375), 4, 1), ((0.3125, -0.3125, 0.4375), 4, 2)]   # AREA, GRAVITY, field, power
GRAV_TOP = -0.175
GRAV_CORE_Y = 0.10                   # core 0.10, ring A +4 mm, ring B +8 mm, the area's edges +12 mm: GravityGen.cs tells them apart by that
GRAV_BLUE = (92, 120, 236, 54)


def _shifted(m, dy):
    """the same mesh with its origin dy higher (an extra renderer that sits at +dy and draws where the model was built)"""
    r = Mesh(); r.merge(m, (0, -dy, 0)); return r


GRAV_WELL = lambda r: 0.045 - 0.00605 / (r - 0.0322)          # height of the well's surface over the base's top, at radius r (a 1/r well)
GRAV_WELL_R = (0.435, 0.385, 0.335, 0.29, 0.25, 0.212, 0.178, 0.148, 0.122, 0.101, 0.084, 0.07)


def gravity_generator(ports=None):
    """0.43.0b (Andre: "the models are very ugly" — he picked the gravity well): a dish whose grid sinks to a black mass in the middle, a rim
    round it and four low emitters on the corners. Extras: "led_core" = the grid's lines, the glow under the mass and the emitters' tips (the
    plugin colours them: blue = pulls, orange = pushes, brighter = stronger); "RingA"/"RingB" = marbles that orbit in the well while it works;
    "led_field" = the edges of the area."""
    c, p = Mesh(), Mesh()
    ports = ports or GRAV_PORTS
    hx, hy = GRAV_BOUNDS[0] / 2, GRAV_BOUNDS[1] / 2; top = GRAV_TOP; yv = (-hy + top) / 2; gy = GRAV_CORE_Y
    side = lambda: [centered_recess(yv, 0, 0.1, 0.8, 0.006, PAINT, DARK, [centered_recess(yv, z, 0.06, 0.04, 0.012, BLACK, DARK) for z in (-0.3, -0.2, -0.1, 0.1, 0.2, 0.3)])]
    back = [centered_recess(0, yv, 0.8, 0.1, 0.006, PAINT, DARK, [centered_recess(x, yv, 0.04, 0.06, 0.012, BLACK, DARK) for x in (-0.3, -0.2, -0.1, 0.1, 0.2, 0.3)])]
    # the pit under the well's throat (the dish covers it: it only takes the base's top face out of the way where the well goes below it)
    rec = {"+z": ports_on_face(c, ports, 2, 1, hx), "+x": side(), "-x": side(), "-z": back,
           "-y": [centered_recess(0, 0, 0.8, 0.8, 0.012, PAINT, DARK)], "+y": [centered_recess(0, 0, 0.46, 0.46, 0.14, BLACK, BLACK)]}
    p.chamfered_box(-hx, hx, -hy, top, -hx, hx, PAINT, top=0.02, base=0.01, vert=0.03, recesses=rec)
    R0 = 0.47; rs = GRAV_WELL_R; ys = [top + GRAV_WELL(r) for r in rs]
    # ---- rim
    c.ring(1, (0, top + 0.03, 0), rs[0], R0, 0.06, LIGHT, n=48, chamfer=0.012)
    for i in range(16):
        a = 2 * math.pi * (i + 0.5) / 16
        c.screw(((R0 - 0.0175) * math.cos(a), top + 0.06, (R0 - 0.0175) * math.sin(a)), 1, 1, 0.009, 0.005, MEDIUM)
    # ---- the well: bands that get darker towards the throat
    cols = [MEDIUM, DARK]
    for i in range(len(rs) - 1):
        c.lathe([(rs[i], ys[i]), (rs[i + 1], ys[i + 1])], 1, (0, 0, 0), cols[i % 2] if i < 8 else BLACK, n=48, lids=False)   # r going down = facing up
    # ---- the mass: a black ball that hangs in the throat
    c.sphere((0, top - 0.02, 0), 0.085, BLACK, n=28, m=16)
    c.ring(1, (0, top - 0.02, 0), 0.085, 0.097, 0.012, GOLD, n=28)
    # ---- four low emitters on the corners
    for sx in (-1, 1):
        for sz in (-1, 1):
            c.cylinder(1, (sx * 0.425, top + 0.012, sz * 0.425), 0.062, 0.024, LIGHT, n=14, chamfer=0.006)
            c.cylinder(1, (sx * 0.425, top + 0.06, sz * 0.425), 0.046, 0.08, MEDIUM, n=14, chamfer=0.008)
            c.ring(1, (sx * 0.425, top + 0.062, sz * 0.425), 0.046, 0.052, 0.014, GOLD, n=14)
    # ---- extras
    core = Mesh()
    for i in range(1, len(rs) - 1):                                               # contour lines
        core.ring(1, (0, ys[i] + 0.0025, 0), rs[i] - 0.005, rs[i], 0.005, LED_WHITE, n=48)
    for i in range(8):                                                            # the grid's spokes
        a = 2 * math.pi * i / 8
        core.tube([(r * math.cos(a), y + 0.004, r * math.sin(a)) for r, y in zip(rs, ys)], 0.0035, LED_WHITE, n=4, elbows=False)
    core.cylinder(1, (0, ys[-1] + 0.002, 0), rs[-1], 0.004, LED_WHITE, n=24)      # the glow under the mass
    for sx in (-1, 1):
        for sz in (-1, 1): core.cylinder(1, (sx * 0.425, top + 0.105, sz * 0.425), 0.03, 0.012, LED_WHITE, n=14, chamfer=0.003)
    ra, rb = Mesh(), Mesh()
    for m, r, n, br, col in ((ra, 0.30, 3, 0.022, LIGHT), (rb, 0.19, 2, 0.018, GOLD)):   # marbles in orbit
        for i in range(n):
            a = 2 * math.pi * i / n + 0.4
            m.sphere((r * math.cos(a), top + GRAV_WELL(r) + br * 0.9, r * math.sin(a)), br, col, n=12, m=8)
    fld = Mesh(); h, e = 0.5, 0.004
    for u in (-h, h):
        for v in (-h, h):
            fld.box(-h, h, u - e, u + e, v - e, v + e, LED_WHITE); fld.box(u - e, u + e, -h, h, v - e, v + e, LED_WHITE); fld.box(u - e, u + e, v - e, v + e, -h, h, LED_WHITE)
    # (a tiny, uneven scale: nothing is seen until the plugin stretches it, and the game then keeps a full matrix for the renderer, which the plugin needs to stretch it, like the piston's rod)
    return c, p, [("led_core", _shifted(core, gy), (0.0, gy, 0.0), (1, 1, 1)), ("RingA", _shifted(ra, gy + 0.004), (0.0, gy + 0.004, 0.0), (1, 1, 1), (0, 0, 0)),
                  ("RingB", _shifted(rb, gy + 0.008), (0.0, gy + 0.008, 0.0), (1, 1, 1), (0, 0, 0)), ("led_field", fld, (0.0, gy + 0.012, 0.0), (0.002, 0.0015, 0.002))]


BALLS = {"SC_BallSmall": 0.25, "SC_BallMedium": 0.5, "SC_BallLarge": 1.0, "SC_BallTiny": 0.125}   # 0.43.0: + a 12.5 cm one (pool, mini golf): one cell, so two side by side touch
# (it was 6 cm in a 0.125 m cell; Andre: they could not be put touching each other for the break — "make the little ball bigger")
BALL_CELL = {}                                              # (a block bigger than its ball: none now)
BALL_LOOKS = ("LookPool", "LookFootball", "LookBasket")     # the Wrench's "Look" (GravityGen.cs BallLook): 0, 1, 2
BALL_LOOK_OF = {0.25: 0, 0.5: 1, 1.0: 2, 0.125: 0}                    # the look each size comes with
BALL_LOOK_Y = 0.001                                         # look k sits (k + 1) mm above the ball's centre: the plugin tells them apart by that
BALL_HIDDEN = 0.001                                         # scale of the looks that are not shown
BALL_WHITE = (228, 228, 228, 54)
BALL_UP, BALL_IN = 1.012, 0.975                             # a look's patches stand 1.2 % over the sphere; their edges go down into it


def _sub_tris(tris, n):
    N = lambda v: v / np.linalg.norm(v)
    for _ in range(n):
        o = []
        for a, b, c in tris:
            ab, bc, ca = N(a + b), N(b + c), N(c + a)
            o += [(a, ab, ca), (b, bc, ab), (c, ca, bc), (ab, bc, ca)]
        tris = o
    return tris


def _sub_edge(a, b, n):
    """the points the edge a-b gets in _sub_tris(.., n) (so a skirt follows the patch's border exactly)"""
    pts = [a, b]
    for _ in range(n):
        o = [pts[0]]
        for i in range(len(pts) - 1):
            m = pts[i] + pts[i + 1]; o += [m / np.linalg.norm(m), pts[i + 1]]
        pts = o
    return pts


def _patch(m, corners, mid, r, color, n=2):
    """a patch lying on the sphere: the fan mid-corners, raised to BALL_UP, with a skirt that goes down into the sphere all round"""
    k = len(corners)
    for i in range(k):
        a, b = corners[i], corners[(i + 1) % k]
        for t in _sub_tris([(mid, a, b)], n): m.tri(*[v * r * BALL_UP for v in t], color, center=(0, 0, 0))
        e = _sub_edge(a, b, n)
        for j in range(len(e) - 1):
            m.quad_(e[j] * r * BALL_UP, e[j + 1] * r * BALL_UP, e[j + 1] * r * BALL_IN, e[j] * r * BALL_IN, color, center=mid * r * 0.9)


def ball_sphere(r, n=4):
    """the ball itself: an octahedron split n times (the same triangles all over), all paintable"""
    V = [np.array(v, float) for v in ((1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1))]
    p = Mesh()
    for t in _sub_tris([(V[a], V[b], V[c]) for a, b, c in ((0, 2, 4), (2, 1, 4), (1, 3, 4), (3, 0, 4), (2, 0, 5), (1, 2, 5), (3, 1, 5), (0, 3, 5))], n):
        p.tri(*[v * r for v in t], PAINT, center=(0, 0, 0))
    return p


def ball_look(k, r):
    """What a look adds over the paintable sphere. 0 pool ball: a light round spot on two opposite sides; 1 football: the twelve dark
    pentagons; 2 basketball: three dark seams."""
    m = Mesh(); N = lambda v: v / np.linalg.norm(v)
    if k == 0:
        for sg in (-1, 1):
            ax = np.array([0, 0, sg], float); u, w = np.array([1.0, 0, 0]), np.array([0, 1.0, 0]); ang = math.radians(24)
            _patch(m, [N(ax * math.cos(ang) + (u * math.cos(2 * math.pi * i / 20) + w * math.sin(2 * math.pi * i / 20)) * math.sin(ang)) for i in range(20)], ax, r, BALL_WHITE, n=1)
    elif k == 1:
        t = (1 + 5 ** 0.5) / 2
        V = [N(np.array(v, float)) for v in ((-1, t, 0), (1, t, 0), (-1, -t, 0), (1, -t, 0), (0, -1, t), (0, 1, t), (0, -1, -t), (0, 1, -t), (t, 0, -1), (t, 0, 1), (-t, 0, -1), (-t, 0, 1))]
        F = [(0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8), (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1)]
        for i in range(12):
            nb = sorted({j for f in F if i in f for j in f if j != i})
            u = N(np.cross(V[i], (1, 0.3, 0.2))); w = np.cross(V[i], u)
            nb.sort(key=lambda j: math.atan2(V[j] @ w, V[j] @ u))
            _patch(m, [N(V[i] * 2 / 3 + V[j] / 3) for j in nb], V[i], r, DARK, n=2)
    else:
        for ax in (0, 1, 2): m.ring(ax, (0, 0, 0), r * BALL_IN, r * BALL_UP, r * 0.045, DARK, n=64)
    return m


def ball(d):
    """0.43.0b (Andre: "the models are very ugly ... one of each by default, and the Wrench changes it to the other looks whatever the size").
    The ball is one paintable sphere with round normals (gen_meshes: "smooth"); each look is an extra renderer over it, and the two that are
    not this size's own are born hidden (scale BALL_HIDDEN). The plugin shows the one the Wrench asks for."""
    r = d / 2; p = ball_sphere(r, 4 if d > 0.2 else 3); p.smooth = np.zeros(3)
    ex = []
    for k, sfx in enumerate(BALL_LOOKS):
        y = BALL_LOOK_Y * (k + 1); m = _shifted(ball_look(k, r), y)
        if k != 2: m.smooth = np.array([0, -y, 0], float)      # the patches are part of the round surface; the seams are flat bands
        s = 1 if k == BALL_LOOK_OF[d] else BALL_HIDDEN
        ex.append((sfx, m, (0.0, y, 0.0), (s, s, s)))
    return Mesh(), p, ex


# ---------------------------------------------------------------------------------------------------------------------------------
# 0.43.0 (Andre: "add a chess board ... with rules ... the three sizes"): Chess.cs. The board is one block (1, 2 or 4 m square); its 32
# pieces, 4 spare queens a side (promotions) and the marks (the square aimed at, the selected one, the last move, the squares a piece may
# go to) are extra renderers of the block that the plugin puts on their squares — nothing of them collides.
# White plays from -Z (rank 1) towards +Z; the a file is at -X; a1 is a dark square.
CHESS = {"SC_ChessBoard": (1.0, 0.125, 10)}   # side, thickness, kg   (0.43.0: Andre — "the smallest board is the ideal size, take the others out")
CHESS_SQUARE = 0.1125                      # a square, as a part of the board's side (the frame round the 8 x 8 is 5 % of the side)
CHESS_HIDDEN, CHESS_HIDDEN_DX = 0.001, 0.0002   # scale of what is not shown; hidden renderer j rests at x = (j + 1) * CHESS_HIDDEN_DX, z = 0
CHESS_SPARE = 4                            # spare queens a side
CHESS_DOTS = 27                            # the most squares one piece can go to
CHESS_WHITE, CHESS_BLACK, CHESS_LIGHT_SQ, CHESS_DARK_SQ = (232, 232, 232, 54), (34, 34, 34, 54), (205, 205, 205, 54), (92, 92, 92, 54)
CHESS_ORDER = [("P", f, 1) for f in range(8)] + [("N", 1, 0), ("N", 6, 0), ("B", 2, 0), ("B", 5, 0), ("R", 0, 0), ("R", 7, 0), ("Q", 3, 0), ("K", 4, 0)]   # kind, file, rank from its own side


def _plate_x(m, pts, hx, color):
    """A plate cut along the outline pts = [(z, y)] (counter-clockwise seen from +X, need not be convex), from x = -hx to +hx."""
    def area2(a, b, c): return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
    def inside(q, a, b, c): return area2(a, b, q) > 1e-12 and area2(b, c, q) > 1e-12 and area2(c, a, q) > 1e-12
    idx = list(range(len(pts))); tris = []
    while len(idx) > 3:
        for k in range(len(idx)):
            i0, i1, i2 = idx[k - 1], idx[k], idx[(k + 1) % len(idx)]
            if area2(pts[i0], pts[i1], pts[i2]) <= 1e-12: continue
            if any(inside(pts[j], pts[i0], pts[i1], pts[i2]) for j in idx if j not in (i0, i1, i2)): continue
            tris.append((i0, i1, i2)); idx.pop(k); break
        else: break
    if len(idx) == 3: tris.append(tuple(idx))
    V = lambda i, x: (x, pts[i][1], pts[i][0])
    for a, b, c in tris:
        m.tri(V(a, hx), V(b, hx), V(c, hx), color, nrm=(1, 0, 0)); m.tri(V(a, -hx), V(b, -hx), V(c, -hx), color, nrm=(-1, 0, 0))
    cz = sum(q[0] for q in pts) / len(pts); cy = sum(q[1] for q in pts) / len(pts)
    for i in range(len(pts)):
        j = (i + 1) % len(pts); dz, dy = pts[j][0] - pts[i][0], pts[j][1] - pts[i][1]
        m.quad_(V(i, -hx), V(j, -hx), V(j, hx), V(i, hx), color, nrm=(0, -dz, dy))   # outward for a counter-clockwise outline (z right, y up)


def chess_ports(name):
    """0.43.0, second layout (Andre: "outputs with the coordinates of the last move ... some way to play with the math and logic blocks";
    "on one of the sides, so no cable comes out towards a player" -> the two sides no player sits at): the outputs on +X, the inputs on -X,
    one port a cell from the white side (-Z) to the black side. The order is the plugin's (Chess.cs):
      0 RESET in | 1 TURN, 2 STATE, 3 FROM column, 4 FROM row, 5 TO column, 6 TO row, 7 MOVES, 8 REFUSED out |
      9 FROM column, 10 FROM row, 11 TO column, 12 TO row, 13 MOVE, 14 BOT in."""
    S, th, _ = CHESS[name]; y = 0.0 if th <= 0.125 else -th / 2 + 0.0625; x = S / 2 - 0.0625
    z = lambda k: -S / 2 + 0.0625 + 0.125 * k
    ps = [((-x, y, z(0)), 1, 0)]
    ps += [((x, y, z(k)), 0, 1) for k in range(8)]
    ps += [((-x, y, z(k)), 1, 0) for k in range(1, 7)]
    return ps


def chess_piece(kind, s, color, n=12):
    """One piece, standing on y = 0, sizes in squares (s)."""
    m = Mesh(); L = lambda prof: m.lathe([(r * s, t * s) for r, t in prof], 1, (0, 0, 0), color, n=n, lids=True)
    if kind == "P":
        L([(0.30, 0), (0.30, 0.06), (0.24, 0.10), (0.13, 0.22), (0.10, 0.42), (0.17, 0.46), (0.17, 0.50), (0.09, 0.53), (0, 0.53)])
        m.sphere((0, 0.64 * s, 0), 0.14 * s, color, n=n, m=6)
    elif kind == "R":
        L([(0.33, 0), (0.33, 0.08), (0.26, 0.12), (0.20, 0.30), (0.19, 0.62), (0.27, 0.66), (0.27, 0.90), (0.20, 0.90), (0.20, 0.80), (0, 0.80)])
    elif kind == "B":
        L([(0.32, 0), (0.32, 0.07), (0.25, 0.11), (0.13, 0.28), (0.10, 0.58), (0.18, 0.62), (0.18, 0.66), (0.11, 0.69), (0.15, 0.80), (0.13, 0.92), (0.05, 1.04), (0, 1.06)])
        m.sphere((0, 1.09 * s, 0), 0.045 * s, color, n=8, m=4)
    elif kind == "Q":
        L([(0.34, 0), (0.34, 0.08), (0.27, 0.12), (0.14, 0.32), (0.11, 0.78), (0.20, 0.82), (0.20, 0.86), (0.13, 0.90), (0.20, 1.10), (0.22, 1.16), (0.13, 1.16), (0.10, 1.12), (0, 1.12)])
        m.sphere((0, 1.19 * s, 0), 0.065 * s, color, n=8, m=4)
    elif kind == "K":
        L([(0.34, 0), (0.34, 0.08), (0.27, 0.12), (0.15, 0.32), (0.12, 0.84), (0.21, 0.88), (0.21, 0.93), (0.14, 0.96), (0.20, 1.18), (0.20, 1.22), (0, 1.22)])
        m.box(-0.035 * s, 0.035 * s, 1.22 * s, 1.46 * s, -0.035 * s, 0.035 * s, color)
        m.box(-0.11 * s, 0.11 * s, 1.31 * s, 1.38 * s, -0.035 * s, 0.035 * s, color)
    else:   # the knight looks at +Z (the black ones are turned round in the prefab): a horse's head cut out of a plate, on a round foot
        L([(0.32, 0), (0.32, 0.07), (0.25, 0.11), (0.21, 0.22), (0, 0.22)])
        outline = [(-0.19, 0.22), (0.15, 0.22), (0.12, 0.40), (0.03, 0.55), (0.13, 0.58), (0.30, 0.52), (0.35, 0.62), (0.27, 0.76), (0.12, 0.90),
                   (0.07, 1.02), (0.00, 0.92), (-0.12, 0.86), (-0.21, 0.66), (-0.22, 0.42)]          # (z, y), counter-clockwise seen from +X
        _plate_x(m, [(z * s, y * s) for z, y in outline], 0.11 * s, color)
    return m


def chess_board(name, ports=None):
    S, th, _ = CHESS[name]; s = S * CHESS_SQUARE; hs = S / 2; top = th / 2; d = max(0.006, 0.006 * S); g = 0.004 * S; n = 12 if S < 1.5 else 16
    ports = ports or chess_ports(name)
    c, p = Mesh(), Mesh()
    rec = {"+x": ports_on_face(c, ports, 0, 1, hs), "-x": ports_on_face(c, ports, 0, -1, -hs), "+y": [centered_recess(0, 0, 8 * s + g, 8 * s + g, d, BLACK, BLACK)], "-y": [centered_recess(0, 0, S * 0.8, S * 0.8, 0.008, PAINT, DARK)]}
    p.chamfered_box(-hs, hs, -top, top, -hs, hs, PAINT, top=0.012, base=0.008, vert=0.02, recesses=rec)
    for r in range(8):
        for f in range(8):
            x0, z0 = (f - 4) * s, (r - 4) * s
            c.box(x0 + g / 2, x0 + s - g / 2, top - d, top - 0.002, z0 + g / 2, z0 + s - g / 2, CHESS_DARK_SQ if (f + r) % 2 == 0 else CHESS_LIGHT_SQ)
    yb = top - 0.002                                           # where the pieces stand
    ex = []; meshes = {}
    def piece(kind, white):
        k = kind + ("W" if white else "B")
        if k not in meshes: meshes[k] = chess_piece(kind, s, CHESS_WHITE if white else CHESS_BLACK, n)
        return k, meshes[k]
    for white in (True, False):
        for kind, f, rk in CHESS_ORDER:
            r = rk if white else 7 - rk; k, m = piece(kind, white)
            ex.append(("Piece", m, ((f - 3.5) * s, yb, (r - 3.5) * s), (1, 1, 1), (0, 0, 0) if white or kind != "N" else (0, 180, 0), k))
    j = 0
    def hidden(sfx, m, key):
        nonlocal j
        j += 1; ex.append((sfx, m, (round(j * CHESS_HIDDEN_DX, 6), yb, 0.0), (CHESS_HIDDEN,) * 3, (0, 0, 0), key))
    for white in (True, False):
        k, m = piece("Q", white)
        for _ in range(CHESS_SPARE): hidden("Piece", m, k)
    frame = Mesh(); w = 0.07 * s; h = max(0.004, 0.02 * s); e = s / 2 - g / 2
    frame.box(-e, e, 0, h, -e, -e + w, LED_WHITE); frame.box(-e, e, 0, h, e - w, e, LED_WHITE); frame.box(-e, -e + w, 0, h, -e + w, e - w, LED_WHITE); frame.box(e - w, e, 0, h, -e + w, e - w, LED_WHITE)
    for _ in range(4): hidden("led_mark", frame, "Mark")       # the square aimed at, the selected one, the last move's two
    dot = Mesh(); dot.cylinder(1, (0, h / 2, 0), 0.15 * s, h, LED_WHITE, n=12)
    for _ in range(CHESS_DOTS): hidden("led_dot", dot, "Dot")
    return c, p, ex


# ---------------------------------------------------------------------------------------------------------------------------------
# 0.43.0 (Andre: "just a ring with a sensor and an output that gives a signal, so the player has more room to be creative building the table
# ... two versions, the ring alone and the ring with a block round it, one ring per ball size"). Rings.cs: the output pulses when a ball's
# centre goes through the opening. "SC_BallRing<size>" = the ring on a small bracket (the glue is the bracket's back, -Z, and the port is under it:
# a basketball hoop, a goal); "SC_BallHole<size>" = a flat tile with the opening in its middle (a pool pocket, a golf hole).
# The colliders are the model's own pieces (a ring of prisms), so the ball really goes through.
#                 ball   opening  ring wall  ring height  sides  bracket width  tile side  kg ring / tile
RING = {"Tiny":   (0.125, 0.22,    0.015,     0.040,       16,    0.25,          0.5,       1, 5),
        "Small":  (0.25,  0.44,    0.030,     0.050,       16,    0.25,          0.75,      3, 15),
        "Medium": (0.5,   0.90,    0.050,     0.060,       24,    0.25,          1.25,      8, 40),
        "Large":  (1.0,   1.40,    0.050,     0.060,       24,    0.25,          1.75,      15, 80)}
RING_GREY = (120, 120, 120, 0)


def ring_bounds(sz, tile):
    _, din, w, _, _, _, side, _, _ = RING[sz]
    return (side, 0.125, side) if tile else (din + 2 * w, 0.125, din + 2 * w + 0.125)


def ring_ports(sz, tile):
    b = ring_bounds(sz, tile)
    if tile: return [((-0.0625, 0.0, -b[2] / 2 + 0.0625), 5, 1)]            # the signal: the tile's -Z side
    return [((0.0 if round(b[0] / 0.125) % 2 else -0.0625, 0.0, -b[2] / 2 + 0.0625), 3, 1)]   # the hoop: under the bracket (its back is the glue face), in the middle of a cell


def _ring_prisms(r0, r1f, y0, y1, n, zc=0.0):
    """The ring between radius r0 and r1f(angle) as n prisms (each one convex), from y0 to y1."""
    out = []
    for k in range(n):
        a0, a1 = 2 * math.pi * k / n, 2 * math.pi * (k + 1) / n
        P = lambda r, a, y: (r * math.cos(a), y, zc + r * math.sin(a))
        v = [P(r0, a0, y0), P(r0, a1, y0), P(r1f(a1), a1, y0), P(r1f(a0), a0, y0), P(r0, a0, y1), P(r0, a1, y1), P(r1f(a1), a1, y1), P(r1f(a0), a0, y1)]
        m = Mesh(); ctr = np.mean(np.array(v), axis=0)
        for q in ((0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)): m.quad_(v[q[0]], v[q[1]], v[q[2]], v[q[3]], RING_GREY, center=ctr)
        out.append(m)
    return out


def ball_ring(sz, ports=None):
    """The ring alone: a hoop on a bracket. Returns (body, paintable, extras, hulls)."""
    _, din, w, hr, n, bw, _, _, _ = RING[sz]; b = ring_bounds(sz, False); hz = b[2] / 2; zc = 0.0625; ri, ro = din / 2, din / 2 + w
    ports = ports or ring_ports(sz, False)
    c, p = Mesh(), Mesh()
    p.ring(1, (0, 0, zc), ri, ro, hr, PAINT, n=n, chamfer=min(0.008, w * 0.3))
    c.ring(1, (0, hr / 2 + 0.0005, zc), ri + w * 0.3, ro - w * 0.3, 0.001, DARK, n=n)                      # a dark line round the top
    zf = -hz + 0.125 + w * 0.6                                                                              # the bracket reaches into the ring's wall
    p.chamfered_box(-bw / 2, bw / 2, -0.0625, 0.0625, -hz, zf, PAINT, 0.008, recesses={"-y": ports_on_face(c, ports, 1, -1, -0.0625)})
    led = Mesh(); led.box(-bw * 0.28, bw * 0.28, 0, 0.004, -0.012, 0.012, LED_WHITE)
    hulls = _ring_prisms(ri, lambda a: ro, -hr / 2, hr / 2, min(n, 16), zc)
    hb = Mesh(); hb.box(-bw / 2, bw / 2, -0.0625, 0.0625, -hz, -hz + 0.125, RING_GREY); hulls.append(hb)
    return c, p, [("led", led, (0.0, 0.0625, -hz + 0.05), (1, 1, 1))], hulls


def ball_hole(sz, ports=None):
    """The ring in a block: a flat tile with the opening in its middle. Returns (body, paintable, extras, hulls)."""
    _, din, w, _, n, _, side, _, _ = RING[sz]; hs = side / 2; ri = din / 2; y0, y1 = -0.0625, 0.0625
    n = n if n % 8 == 0 else 16                                                                             # (the square's corners must fall on a cut)
    ports = ports or ring_ports(sz, True)
    edge = lambda a: hs / max(abs(math.cos(a)), abs(math.sin(a)))                                           # where the ray at angle a leaves the square
    c, p = Mesh(), Mesh()
    P = lambda r, a, y: (r * math.cos(a), y, r * math.sin(a))
    px = ports[0][0][0]; hw = PORT_SIDE / 2
    for k in range(n):
        a0, a1 = 2 * math.pi * k / n, 2 * math.pi * (k + 1) / n
        for y, up in ((y1, 1), (y0, -1)): p.quad_(P(ri, a0, y), P(ri, a1, y), P(edge(a1), a1, y), P(edge(a0), a0, y), PAINT, nrm=(0, up, 0))
        mid = (a0 + a1) / 2
        c.quad_(P(ri, a0, y0), P(ri, a1, y0), P(ri, a1, y1), P(ri, a0, y1), DARK, nrm=(-math.cos(mid), 0, -math.sin(mid)))   # the opening's wall
        e0, e1 = P(edge(a0), a0, 0), P(edge(a1), a1, 0)
        if abs(e0[2] + hs) < 1e-9 and abs(e1[2] + hs) < 1e-9: continue                                      # the -Z side is made below (the port's pocket)
        p.quad_((e0[0], y0, e0[2]), (e1[0], y0, e1[2]), (e1[0], y1, e1[2]), (e0[0], y1, e0[2]), PAINT, nrm=(math.cos(mid), 0, math.sin(mid)))
    # the -Z side, with the pocket of the port: the wall left and right of it, the strips over and under it, the pocket's four walls and bottom
    z = -hs; zi = z + PORT_DEPTH
    for x0, x1 in ((-hs, px - hw), (px + hw, hs)): p.quad_((x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z), PAINT, nrm=(0, 0, -1))
    for ya, yb in ((y0, -hw), (hw, y1)): p.quad_((px - hw, ya, z), (px + hw, ya, z), (px + hw, yb, z), (px - hw, yb, z), PAINT, nrm=(0, 0, -1))
    c.quad_((px - hw, -hw, zi), (px + hw, -hw, zi), (px + hw, hw, zi), (px - hw, hw, zi), BLACK, nrm=(0, 0, -1))
    for (xa, ya, xb, yb, nx, ny) in ((px - hw, -hw, px - hw, hw, 1, 0), (px + hw, -hw, px + hw, hw, -1, 0), (px - hw, -hw, px + hw, -hw, 0, 1), (px - hw, hw, px + hw, hw, 0, -1)):
        c.quad_((xa, ya, z), (xb, yb, z), (xb, yb, zi), (xa, ya, zi), DARK, nrm=(nx, ny, 0))
    port_frame(c, 2, -1, z, px, 0.0)
    c.ring(1, (0, y1 + 0.0006, 0), ri, ri + max(0.006, w * 0.35), 0.0012, LIGHT, n=n)                      # a light rim round the opening
    led = Mesh(); led.box(-0.02, 0.02, 0, 0.003, -0.008, 0.008, LED_WHITE)
    return c, p, [("led", led, (px, y1, -hs + 0.035), (1, 1, 1))], _ring_prisms(ri, edge, y0, y1, n)


RING_BLOCKS = {}                                               # name -> (size, tile)
for _sz in RING:
    RING_BLOCKS["SC_BallRing" + _sz] = (_sz, False); RING_BLOCKS["SC_BallHole" + _sz] = (_sz, True)
for _n, (_sz, _tile) in RING_BLOCKS.items():
    HULL_OVERRIDE[_n] = (ball_hole(_sz) if _tile else ball_ring(_sz))[3]


# ---------------------------------------------------------------------------------------------------------------------------------
# 0.43.0 (Andre: "make the cues ... taken from a rack and used through the flight inventory", "make the ball rack like the wrench and the
# cues, so I can use it again in the simulation"): three hand tools, each on a rack of its own like the Wrench on the Wrench Rack — the
# tool is the rack's toggle (taken with E in flight: Phone.cs / Hotbar.cs; what it does: GameTools.cs). The tools lie along Z, the
# working end at +Z; their mesh is around the toggle's pivot (the copy drawn in the hand uses the same mesh).
TOOL_WOOD, TOOL_DARK, TOOL_WHITE, TOOL_BLUE = (186, 138, 86, 54), (36, 36, 38, 54), (232, 232, 226, 54), (40, 96, 205, 54)
TOOL_RACKS = {"SC_CueRack": ("cue", (0.25, 0.125, 1.5), 2.5), "SC_PutterRack": ("putter", (0.25, 0.125, 1.0), 2.0), "SC_TriangleRack": ("triangle", (0.75, 0.125, 0.75), 3.0)}
TOOL_PIVOT = {"cue": (0.0, -0.0125, 0.0), "putter": (0.0, -0.0185, 0.0), "triangle": (0.0, -0.0465, 0.0)}
TOOL_CLICK = {"cue": ((0, 0.0, 0), (0, 0, 0), (0.09, 0.07, 1.42), 0), "putter": ((0.03, 0.0, 0), (0, 0, 0), (0.15, 0.06, 0.94), 0), "triangle": ((0, 0.015, 0), (0, 0, 0), (0.70, 0.05, 0.62), 0)}


def pool_cue():
    m = Mesh()
    for z0, z1, r, col in ((-0.70, -0.69, 0.024, TOOL_WHITE), (-0.69, -0.38, 0.025, TOOL_DARK), (-0.38, -0.365, 0.026, TOOL_WHITE), (-0.365, -0.05, 0.022, TOOL_WOOD),
                           (-0.05, 0.30, 0.0185, TOOL_WOOD), (0.30, 0.655, 0.015, TOOL_WOOD), (0.655, 0.685, 0.0135, TOOL_WHITE), (0.685, 0.70, 0.013, TOOL_BLUE)):
        m.cylinder(2, (0, 0, (z0 + z1) / 2), r, z1 - z0, col, n=12)
    return m


def putter():
    m = Mesh()
    m.cylinder(2, (0, 0, -0.325), 0.016, 0.25, TOOL_DARK, n=12)                    # grip
    m.cylinder(2, (0, 0, 0.11), 0.009, 0.62, STEEL, n=8)                           # shaft
    m.chamfered_box(-0.03, 0.10, -0.018, 0.018, 0.42, 0.47, STEEL_DARK, c=0.004)   # head, its foot to +X
    m.box(-0.022, 0.092, -0.012, 0.012, 0.4701, 0.4705, TOOL_WHITE)                # the face that hits
    return m


def ball_triangle(side=0.70, wall=0.022, hgt=0.03):
    """The triangle that racks the balls: flat on XZ, its apex to +Z, from y = 0 up."""
    m = Mesh(); h = side * math.sqrt(3) / 2; k = (h / 3 - wall) / (h / 3)
    O = [(0.0, 2 * h / 3), (-side / 2, -h / 3), (side / 2, -h / 3)]; I = [(x * k, z * k) for x, z in O]
    for i in range(3):
        a, b = O[i], O[(i + 1) % 3]; c, d = I[(i + 1) % 3], I[i]
        P = lambda q, y: (q[0], y, q[1])
        ctr = ((a[0] + b[0] + c[0] + d[0]) / 4, hgt / 2, (a[1] + b[1] + c[1] + d[1]) / 4)
        m.quad_(P(a, hgt), P(b, hgt), P(c, hgt), P(d, hgt), TOOL_WOOD, center=ctr); m.quad_(P(a, 0), P(b, 0), P(c, 0), P(d, 0), TOOL_WOOD, center=ctr)
        m.quad_(P(a, 0), P(b, 0), P(b, hgt), P(a, hgt), TOOL_WOOD, center=ctr); m.quad_(P(d, 0), P(c, 0), P(c, hgt), P(d, hgt), TOOL_DARK, center=ctr)
    return m


def tool_rack(name):
    key, b, _ = TOOL_RACKS[name]; hx, hz = b[0] / 2, b[2] / 2
    c, p = Mesh(), Mesh()
    p.chamfered_box(-hx + 0.01, hx - 0.01, -0.0625, -0.0505, -hz + 0.015, hz - 0.015, PAINT, top=0.004, base=0.002, vert=0.01)   # plate
    for k in range(4):
        screw_hole(c, ((hx - 0.035) * (1 if k % 2 else -1), -0.0505, (hz - 0.045) * (1 if k < 2 else -1)), 1, 1, 0.006)
    if key == "triangle":
        for x, z in ((0.0, 0.2), (-0.18, -0.12), (0.18, -0.12)): c.box(x - 0.008, x + 0.008, -0.0505, -0.0465, z - 0.008, z + 0.008, DARK)   # pads
        tool = ball_triangle()
    else:
        zc = 0.45 if key == "cue" else 0.3; top = TOOL_PIVOT[key][1] - (0.02 if key == "cue" else 0.008)
        for z in (-zc, zc):
            for x in (-0.034, 0.034): c.box(x - 0.006, x + 0.006, -0.0505, top + 0.022, z - 0.012, z + 0.012, DARK)   # the posts beside it
            c.box(-0.034, 0.034, -0.0505, top, z - 0.012, z + 0.012, DARK)                                           # the cradle under it
        tool = pool_cue() if key == "cue" else putter()
    return c, p, [(key, tool, TOOL_PIVOT[key], (1, 1, 1), (0, 0, 0))]


def models(ports_per_block):
    """ports_per_block: name -> [(pos, direction, kind)] (comes from gen_prefabs)."""
    P = lambda n: ports_per_block.get(n, [])
    r = {}
    r["SC_Piston"] = piston(3, P("SC_Piston"), guide=True); r["SC_MiniPiston"] = piston(2, P("SC_MiniPiston"), s=0.5, guide=True)   # 0.20.0: single piston (up to 8 m) + mini (up to 4 m)
    r["SC_SlipRing"] = slip_ring(P("SC_SlipRing"), 0.5); r["SC_MiniSlipRing"] = slip_ring(P("SC_MiniSlipRing"), 0.25)   # 0.22.4: 4x1x4 / 2x1x2 plates
    r["SC_PistonEnd"] = piston_end(0.5); r["SC_MiniPistonEnd"] = piston_end(0.25)   # 0.22.4: Piston End as a plate (the cube SC_PistaoPonta stays for old BPs)
    # 0.40.0: the controls that left the models (Andre's form, E1-E4): the Bearings keep MAX and MIN; the Minis their MAX and the side input's
    # switch; the Arm Bearings also lose their lean knobs; the Circuit Chip keeps LOGIC and VIEW
    def drop(sfxs, fn):
        global DROP
        DROP = set(sfxs)
        try: m = fn()
        finally: DROP = set()
        return (m[0], m[1], [e for e in m[2] if e is not None]) + tuple(m[3:]) if len(m) > 2 else m
    BIG = ("Switch", "SwitchIn", "KnobSpeed", "KnobSpring")
    r["SC_Bearing"] = drop(BIG, lambda: bearing(P("SC_Bearing"), spring=True)); r["SC_GyroBearing"] = drop(BIG, lambda: bearing(P("SC_GyroBearing"), spin=True, spring=True))   # 0.19.14
    r["SC_MiniBearing"] = drop(("Switch", "KnobMin", "KnobSpeed"), lambda: bearing(P("SC_MiniBearing"), s=0.5)); r["SC_MiniGyroBearing"] = drop(("Switch", "KnobMin", "KnobSpeed"), lambda: bearing(P("SC_MiniGyroBearing"), spin=True, s=0.5))   # 0.20.0
    r["SC_BearingRing"] = drop(BIG, lambda: bearing(P("SC_BearingRing"), ring=True, spring=True))   # 0.31.36: Bearing with Slip Ring (the ring plate is two extras; the plugin turns them)
    ARMK = ("KnobArmMax", "KnobArmMin", "KnobArm2Max", "KnobArm2Min")
    r["SC_BearingArm3"] = drop(BIG + ARMK, lambda: arm3_bearing(P("SC_BearingArm3")))   # 0.38.20: Arm Bearing 3-Axis (ball; the stem is two extras turned about X and Z)
    r["SC_BearingArm"] = drop(BIG + ARMK, lambda: arm_bearing(P("SC_BearingArm")))
    r["SC_BearingArmRing"] = drop(BIG + ARMK, lambda: arm_bearing(P("SC_BearingArmRing"), ring=True))     # 0.42.4: Arm Bearing with Slip Ring
    r["SC_BearingArm3Ring"] = drop(BIG + ARMK, lambda: arm3_bearing(P("SC_BearingArm3Ring"), ring=True))  # 0.42.4: Arm Bearing 3-Axis with Slip Ring   # 0.36.0: Arm Bearing (the arm is two extras; ArmBearing.cs turns them)
    for sfx, (be, bc) in MOTORS.items():
        r["SC_Motor" + sfx] = motor(be, False, P("SC_Motor" + sfx)); r["SC_MotorFuel" + sfx] = motor(bc, True, P("SC_MotorFuel" + sfx))
    r["SC_Recoupler"] = recoupler(P("SC_Recoupler")); r["SC_Beacon"] = beacon(P("SC_Beacon"))
    r["SC_TankSmallGreen"] = tank(GREEN_LINE); r["SC_TankSmallBlue"] = tank(BLUE_LINE)
    r["SC_SteeringWheel"] = steering_wheel(P("SC_SteeringWheel")); r["SC_Pedal"] = pedal(P("SC_Pedal"))
    r["SC_TurretSeat"] = turret(P("SC_TurretSeat"))
    r["SC_PilotSeat"] = pilot_seat(P("SC_PilotSeat"))   # 0.32.0
    r["SC_Gyroscope"] = gyroscope(P("SC_Gyroscope")); r["SC_ReactionWheel"] = reaction_wheel(P("SC_ReactionWheel"))   # 0.32.0
    r["SC_Suspension"] = suspension(); r["SC_Stabilizer"] = stabilizer(P("SC_Stabilizer"))   # 0.33.1
    r["SC_MiniStabilizer"] = mini_stabilizer(P("SC_MiniStabilizer"))   # 0.36.1
    r["SC_GravityGenerator"] = gravity_generator(P("SC_GravityGenerator"))   # 0.43.0
    for n_, d_ in BALLS.items(): r[n_] = ball(d_)
    for n_ in CHESS: r[n_] = chess_board(n_, P(n_))   # 0.43.0
    for n_, (sz_, tile_) in RING_BLOCKS.items(): r[n_] = (ball_hole(sz_, P(n_)) if tile_ else ball_ring(sz_, P(n_)))[:3]   # 0.43.0
    r["SC_DriveShaft"] = axis_icon(); r["SC_Differential"] = differential(P("SC_Differential")); r["SC_ShaftReverser"] = reverser(P("SC_ShaftReverser"))
    r["SC_ShaftTransmitter"] = transmitter()   # 0.16.0
    r["SC_SingleCellBattery"] = cell(P("SC_SingleCellBattery")); r["SC_MiniElectricThruster"] = mini_thruster(); r["SC_LongRangeTransmitter"] = radio_()   # 0.18.0
    r["SC_SolarPanelMini"] = mini_solar([((SOLAR_PORT_X, 0.0, -0.1875), 5, 2), ((SOLAR_PORT_X, 0.0, 0.1875), 4, 2)])   # 0.19.0; 0.22.5: a model of our own
    for name, (d, off) in WHEELS.items(): r[name] = wheel(d, off)
    r["SC_WheelRail"] = rail_wheel()   # 0.38.21
    r["SC_Wrench"] = wrench()   # 0.39.0
    r["SC_WrenchRack"] = wrench_rack()   # 0.39.1
    for n_ in TOOL_RACKS: r[n_] = tool_rack(n_)   # 0.43.0
    for name, s, w in SEALS: r[name] = rubber_seal(s, w)   # 0.31.28
    for name, b, ramp, _ in RUBBER: r[name] = rubber_tile(b, ramp)   # 0.37.0
    r["SC_CircuitChip"] = drop(("KnobYaw", "KnobPitch", "KnobRoll", "KnobX", "KnobY", "KnobZ", "KnobScale"), lambda: circuit_chip(P("SC_CircuitChip")))   # 0.38.0; 0.40.0: the miniature's 7 knobs left
    r["SC_ChipPin"] = chip_pin(False); r["SC_ChipPinPower"] = chip_pin(True)   # 0.38.3
    r["SC_RemoteComputer"] = remote_computer(P("SC_RemoteComputer")); r["SC_PhoneDock"] = phone_dock()   # 0.32.0: remote control (delivery 1)
    r["SC_RemoteComputer M"] = remote_computer(P("SC_RemoteComputer M"), mirrored=True)   # 0.31.36: mirrored version with a model of its own (gen_meshes: "<block> M")
    return r
