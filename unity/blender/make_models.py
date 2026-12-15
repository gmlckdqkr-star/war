# Gate 1c low-poly art: every model the battle draws, built from code so it can be regenerated and tuned.
# Run (Blender 5.x, no UI):
#   blender -b --factory-startup -P unity/blender/make_models.py -- <out.fbx> [stats.txt]
# Writes one FBX (one mesh per object) for unity/WarProto/Assets/Models/.
#
# Conventions (all coordinates below are UNITY space: x right, y up, z forward, metres, ground at y = 0):
#   vertex colour  rgb = colour (linear, as the shader uses it), a = cloth wave weight (flags, capes)
#   uv.x           part id for the instanced unit shader (vertex animation, no bones):
#                    0 static  1 left leg  2 right leg  3 weapon arm  4 shield/bow arm
#                    5 horse front legs  6 horse hind legs  7 ally-only  8 enemy-only  9 flag  10 cape
#   uv.y           1 = tinted with the team colour (blue / red) at draw time
import bpy, bmesh, math, sys, random
from mathutils import Vector, Matrix, Euler

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
OUT = argv[0] if argv else "WarModels.fbx"
STATS = argv[1] if len(argv) > 1 else None

def U2B(v):   # Unity (x, y, z) -> Blender, so that the FBX export + Unity import land back on (x, y, z)
    return Vector((v[0], v[2], v[1]))

def rot(deg):
    return Euler([math.radians(a) for a in deg], 'YXZ').to_matrix()

# colours
SKIN = (.86, .64, .5); IRON = (.64, .66, .7); DARK = (.3, .31, .34); LEATHER = (.42, .28, .16); WOOD = (.5, .35, .2)
DWOOD = (.33, .23, .14); PANTS = (.3, .27, .24); BOOT = (.2, .14, .09); CLOTH = (.93, .93, .93); GOLD = (1., .78, .2)
HIDE = (.6, .48, .32); STONE = (1., 1., 1.); SLATE = (.33, .37, .46); WHITE = (.95, .95, .92)


class Mesh:
    def __init__(s, name):
        s.name = name; s.bm = bmesh.new()
        s.col = s.bm.loops.layers.color.new("Col"); s.uv = s.bm.loops.layers.uv.new("UVMap")

    def poly(s, verts, faces, color, part=0, team=0, wave=None):
        vs = [s.bm.verts.new(U2B(v)) for v in verts]
        idx = {v: i for i, v in enumerate(vs)}
        for f in faces:
            try: face = s.bm.faces.new([vs[j] for j in f])
            except ValueError: continue
            face.smooth = False
            for l in face.loops:
                a = 1.0 if wave is None else max(0.0, min(1.0, wave(verts[idx[l.vert]])))
                l[s.col] = (color[0], color[1], color[2], a)
                l[s.uv].uv = (float(part), float(team))

    def box(s, c, size, color, r=(0, 0, 0), **kw):
        hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
        R = rot(r); C = Vector(c)
        v = [C + R @ Vector((x, y, z)) for x in (-hx, hx) for y in (-hy, hy) for z in (-hz, hz)]
        f = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
        s.poly(v, f, color, **kw)

    def cyl(s, a, b, ra, rb, n, color, phase=0.0, **kw):
        a = Vector(a); b = Vector(b); d = b - a; L = d.length
        R = Vector((0, 1, 0)).rotation_difference(d.normalized()).to_matrix()
        ring = lambda y, r: [a + R @ Vector((math.cos(2 * math.pi * k / n + phase) * r, y, math.sin(2 * math.pi * k / n + phase) * r)) for k in range(n)]
        v = ring(0, ra); f = []
        if rb > 1e-4:
            v += ring(L, rb)
            for k in range(n): f.append((k, (k + 1) % n, n + (k + 1) % n, n + k))
            f.append(tuple(range(n))); f.append(tuple(range(2 * n - 1, n - 1, -1)))
        else:
            v.append(a + R @ Vector((0, L, 0)))
            for k in range(n): f.append((k, (k + 1) % n, n))
            f.append(tuple(range(n)))
        s.poly(v, f, color, **kw)

    def sphere(s, c, r, color, seg=6, rings=4, scale=(1, 1, 1), jitter=0.0, seed=0, **kw):
        rnd = random.Random(seed); C = Vector(c); v = []
        v.append(C + Vector((0, -r * scale[1], 0)))
        for i in range(1, rings):
            th = math.pi * i / rings
            for k in range(seg):
                ph = 2 * math.pi * k / seg + (i % 2) * math.pi / seg
                j = 1 + rnd.uniform(-jitter, jitter)
                v.append(C + Vector((math.sin(th) * math.cos(ph) * r * scale[0] * j, -math.cos(th) * r * scale[1] * j, math.sin(th) * math.sin(ph) * r * scale[2] * j)))
        v.append(C + Vector((0, r * scale[1], 0)))
        f = []; top = len(v) - 1
        for k in range(seg): f.append((0, 1 + (k + 1) % seg, 1 + k))
        for i in range(rings - 2):
            o0 = 1 + i * seg; o1 = o0 + seg
            for k in range(seg):
                f.append((o0 + k, o0 + (k + 1) % seg, o1 + k)); f.append((o0 + (k + 1) % seg, o1 + (k + 1) % seg, o1 + k))
        o = 1 + (rings - 2) * seg
        for k in range(seg): f.append((o + k, o + (k + 1) % seg, top))
        s.poly(v, f, color, **kw)

    def finish(s):
        bmesh.ops.remove_doubles(s.bm, verts=s.bm.verts, dist=1e-5)
        bmesh.ops.recalc_face_normals(s.bm, faces=s.bm.faces)
        me = bpy.data.meshes.new(s.name); s.bm.to_mesh(me); s.bm.free()
        ob = bpy.data.objects.new(s.name, me); bpy.context.scene.collection.objects.link(ob)
        return ob


# ---------------- soldiers ----------------
def helmets(m, y=1.74, r=.165, part_ally=7, part_enemy=8):
    # ally: round kettle hat with a wide brim and a blue plume
    m.cyl((0, y - .045, 0), (0, y - .015, 0), r * 1.6, r * 1.55, 8, IRON, part=part_ally)
    m.cyl((0, y - .02, 0), (0, y + .12, 0), r * 1.02, r * .55, 8, IRON, part=part_ally)
    m.box((0, y + .19, -.02), (.05, .15, .24), (.15, .35, 1.0), part=part_ally)
    # enemy: tall pointed helm, nasal guard, red horsehair tail
    m.cyl((0, y - .035, 0), (0, y + .07, 0), r * 1.06, r, 8, DARK, part=part_enemy)
    m.cyl((0, y + .07, 0), (0, y + .36, 0), r, 0, 8, DARK, part=part_enemy)
    m.box((0, y - .09, r * .98), (.04, .14, .035), DARK, part=part_enemy)
    m.box((0, y + .05, -r * 1.0), (.07, .26, .07), (.85, .1, .06), r=(-25, 0, 0), part=part_enemy)

def infantry(m, arms=True, tunic=CLOTH, skirt=True):
    for side, part in ((-1, 1), (1, 2)):
        m.box((side * .12, .47, 0), (.16, .76, .19), PANTS, part=part)
        m.box((side * .12, .07, .04), (.18, .14, .3), BOOT, part=part)
    m.cyl((0, .84, 0), (0, 1.5, 0), .26, .21, 6, tunic, team=1)
    if skirt: m.cyl((0, .66, 0), (0, .86, 0), .3, .27, 6, tunic, team=1)
    m.box((0, .93, 0), (.54, .07, .38), LEATHER)
    m.cyl((0, 1.46, 0), (0, 1.56, 0), .2, .11, 6, SKIN)   # neck / shoulders
    m.sphere((0, 1.67, 0), .14, SKIN)
    if arms:
        m.cyl((.29, 1.44, 0), (.3, 1.07, .17), .075, .06, 4, tunic, team=1, part=3)
        m.cyl((-.29, 1.44, 0), (-.31, 1.08, .15), .075, .06, 4, tunic, team=1, part=4)
        m.box((.3, 1.05, .18), (.09, .09, .09), SKIN, part=3)
        m.box((-.31, 1.06, .16), (.09, .09, .09), SKIN, part=4)

def round_shield(m, x, y, z, r, part):
    m.cyl((x, y, z), (x - .06, y, z), r, r, 8, CLOTH, team=1, part=part)
    m.cyl((x - .06, y, z), (x - .1, y, z), r * .28, r * .12, 6, IRON, part=part)

def spearman():
    m = Mesh("Spear"); infantry(m); helmets(m)
    m.cyl((.3, 1.03, -.95), (.3, 1.2, 2.05), .03, .03, 4, WOOD, part=3)
    m.cyl((.3, 1.2, 2.05), (.3, 1.23, 2.42), .055, 0, 4, IRON, part=3)
    round_shield(m, -.36, 1.12, .12, .3, 4)
    return m

def swordsman():
    m = Mesh("Sword"); infantry(m); helmets(m)
    m.box((.3, 1.05, .62), (.04, .085, .78), IRON, part=3)        # blade forward from the fist
    m.box((.3, 1.05, .24), (.24, .05, .05), DARK, part=3)          # cross guard
    m.box((.3, 1.05, .1), (.06, .06, .06), GOLD, part=3)           # pommel
    # kite shield, point down
    m.box((-.4, 1.2, .2), (.06, .62, .56), CLOTH, team=1, part=4)
    m.box((-.4, .8, .2), (.06, .32, .32), CLOTH, r=(0, 0, 0), team=1, part=4)
    m.box((-.44, 1.2, .2), (.03, .62, .07), IRON, part=4)
    m.box((-.44, 1.25, .2), (.03, .07, .5), IRON, part=4)
    return m

def archer():
    m = Mesh("Archer"); infantry(m)
    m.cyl((0, 1.6, 0), (0, 1.95, -.05), .175, 0, 6, CLOTH, team=1)   # hood in team colour
    m.box((0, 1.52, -.12), (.4, .18, .16), CLOTH, team=1)
    # bow held upright in the left hand: three staves and a string
    m.box((-.33, 1.1, .32), (.04, .5, .05), DWOOD, part=4)
    m.box((-.33, 1.5, .26), (.035, .4, .04), DWOOD, r=(-18, 0, 0), part=4)
    m.box((-.33, .7, .26), (.035, .4, .04), DWOOD, r=(18, 0, 0), part=4)
    m.box((-.33, 1.1, .17), (.012, 1.15, .012), WHITE, part=4)
    # quiver on the back with fletchings
    m.cyl((.12, .98, -.22), (.2, 1.55, -.3), .075, .07, 6, LEATHER)
    m.box((.21, 1.62, -.31), (.12, .1, .1), WHITE)
    return m

def ladder_carrier():
    m = Mesh("Ladder"); infantry(m, arms=False); helmets(m)
    for sd in (-1, 1):
        m.cyl((sd * .29, 1.44, 0), (sd * .3, 1.92, .05), .075, .06, 4, CLOTH, team=1)
        m.cyl((sd * .3, 1.99, -1.7), (sd * .3, 1.99, 1.7), .045, .045, 4, WOOD)
    for k in range(6):
        z = -1.45 + k * .58; m.box((0, 1.99, z), (.6, .04, .05), WOOD)
    return m

def crew():
    m = Mesh("Crew"); infantry(m, tunic=(.6, .55, .45), skirt=False)
    m.box((0, .95, .2), (.42, .55, .05), LEATHER)                 # apron
    m.cyl((0, 1.74, 0), (0, 1.82, 0), .16, .14, 6, LEATHER)       # cap
    m.cyl((.3, 1.05, -.05), (.3, 1.05, .85), .03, .03, 4, WOOD, part=3)
    m.box((.3, 1.05, .9), (.2, .2, .32), DWOOD, part=3)
    return m

def commander():
    m = Mesh("Commander"); infantry(m); helmets(m)
    m.box((0, 2.08, -.02), (.06, .3, .3), GOLD)                   # officer's crest, both sides
    m.box((.3, 1.05, .65), (.045, .09, .85), IRON, part=3)
    m.box((.3, 1.05, .24), (.26, .05, .05), GOLD, part=3)
    top, L = 1.5, 1.0
    m.box((0, top - L / 2, -.27), (.56, L, .035), CLOTH, team=1, part=10, wave=lambda v: (top - v[1]) / L)
    m.box((0, top, -.2), (.5, .07, .12), GOLD)
    return m

def horse(m, coat=(.42, .3, .2), mane=(.15, .1, .07), cap_team=True):
    m.box((0, 1.27, 0), (.6, .6, 1.75), coat)
    m.box((0, 1.33, .82), (.5, .55, .3), coat)
    m.cyl((0, 1.45, .8), (0, 2.02, 1.18), .2, .14, 6, coat)
    m.box((0, 2.0, 1.4), (.22, .26, .55), coat, r=(28, 0, 0))
    for sd in (-1, 1): m.box((sd * .07, 2.2, 1.23), (.05, .14, .06), coat)
    m.box((0, 1.95, 1.05), (.06, .5, .2), mane, r=(-35, 0, 0))
    m.cyl((0, 1.45, -.88), (0, .95, -1.15), .09, .03, 4, mane)
    for z, part in ((.68, 5), (-.68, 6)):
        for sd in (-1, 1):
            m.cyl((sd * .2, 1.05, z), (sd * .2, .12, z), .09, .07, 5, coat, part=part)
            m.box((sd * .2, .07, z + .02), (.13, .14, .15), (.12, .1, .08), part=part)
    m.box((0, 1.12, 0), (.68, .36, 1.84), CLOTH, team=1 if cap_team else 0)   # caparison skirt
    m.box((0, 1.6, -.05), (.5, .1, .6), LEATHER)                                 # saddle

def rider(m, helm=True):
    for sd in (-1, 1):
        m.box((sd * .24, 1.68, .12), (.14, .14, .46), PANTS)
        m.box((sd * .3, 1.38, .3), (.13, .5, .14), BOOT)
    m.cyl((0, 1.66, 0), (0, 2.28, 0), .25, .2, 6, CLOTH, team=1)
    m.cyl((0, 2.24, 0), (0, 2.33, 0), .2, .1, 6, SKIN)
    m.sphere((0, 2.44, 0), .14, SKIN)
    m.cyl((-.28, 2.2, 0), (-.34, 1.95, .2), .075, .06, 4, CLOTH, team=1, part=4)
    if helm: helmets(m, y=2.51)

def knight():
    m = Mesh("Knight"); horse(m); rider(m)
    # couched lance, pivoting at the right shoulder (.35, 2.25, .2)
    m.cyl((.35, 2.2, -.5), (.35, 2.25, 2.7), .045, .03, 5, WOOD, part=3)
    m.cyl((.35, 2.25, 2.7), (.35, 2.26, 3.05), .055, 0, 4, IRON, part=3)
    m.box((.35, 2.4, 2.35), (.02, .22, .4), CLOTH, team=1, part=3)
    m.cyl((.3, 2.2, 0), (.35, 2.2, .3), .075, .06, 4, CLOTH, team=1, part=3)
    m.box((-.38, 1.98, .15), (.06, .58, .42), CLOTH, team=1, part=4)
    m.box((-.42, 1.98, .15), (.03, .58, .06), IRON, part=4)
    return m

def lord():
    m = Mesh("Lord"); horse(m, coat=(.82, .8, .76), mane=(.55, .52, .48)); rider(m, helm=False)
    m.box((0, 1.0, 0), (.7, .08, 1.86), GOLD)                       # gold hem on the caparison
    m.cyl((0, 2.52, 0), (0, 2.66, 0), .16, .17, 8, GOLD)            # crown
    for k in range(5):
        a = 2 * math.pi * k / 5; m.box((math.cos(a) * .15, 2.71, math.sin(a) * .15), (.05, .1, .05), GOLD)
    m.cyl((.35, 2.2, -.5), (.35, 2.25, 2.7), .05, .035, 5, WOOD, part=3)
    m.cyl((.35, 2.25, 2.7), (.35, 2.26, 3.1), .06, 0, 4, GOLD, part=3)
    m.cyl((.3, 2.2, 0), (.35, 2.2, .3), .075, .06, 4, CLOTH, team=1, part=3)
    top, L = 2.28, 1.25                                                # cape over the horse's back
    m.box((0, top - L / 2, -.38), (.62, L, .04), CLOTH, team=1, part=10, wave=lambda v: (top - v[1]) / L)
    # the great banner on a pole behind the saddle, seen from across the field
    m.cyl((0, 1.5, -.5), (0, 7.2, -.55), .055, .045, 5, DWOOD)
    m.box((0, 7.0, -1.2), (.06, .06, 1.4), DWOOD)
    m.cyl((0, 7.2, -.55), (0, 7.45, -.55), .09, 0, 5, GOLD)
    fz0, FL = -.55, 1.35
    fw = lambda v: (fz0 - v[2]) / FL
    m.box((0, 6.2, fz0 - FL / 2), (.035, 1.6, FL), GOLD, part=9, wave=fw)
    m.box((0, 6.3, fz0 - FL / 2), (.06, .8, .6), CLOTH, team=1, part=9, wave=fw)
    m.box((0, 5.3, fz0 - FL * .75), (.035, .4, FL * .5), GOLD, part=9, wave=fw)
    return m


# ---------------- siege ----------------
def wheel(m, c, r, axis_x=True, color=DWOOD):
    x, y, z = c
    m.cyl((x - .12, y, z), (x + .12, y, z), r, r, 8, color)
    m.cyl((x + .12, y, z), (x + .18, y, z), r * .25, r * .2, 6, (.25, .25, .27))

def ram():
    m = Mesh("Ram")   # the shed; the swinging log is drawn by the battle
    for sx in (-1.45, 1.45):
        for sz in (-3.1, 3.1): m.box((sx, 1.25, sz), (.24, 2.5, .24), DWOOD)
        m.box((sx, .55, 0), (.22, .22, 6.8), DWOOD)
        for sz in (-2.5, 0, 2.5): wheel(m, (sx * 1.1, .5, sz), .5)
    for sd in (-1, 1):
        m.box((sd * .85, 2.72, 0), (2.05, .16, 7.3), HIDE, r=(0, 0, sd * -28))
        for k in range(5): m.box((sd * .85, 2.82, -2.9 + k * 1.45), (2.1, .05, .12), DWOOD, r=(0, 0, sd * -28))
    m.box((0, 3.25, 0), (.25, .25, 7.4), DWOOD)
    for sz in (-1.6, 1.6): m.box((0, 2.35, sz), (.06, 1.6, .06), DARK)
    m.box((0, 2.0, 3.55), (2.4, 1.2, .12), HIDE)                       # front hide curtain
    return m

def catapult():
    m = Mesh("Catapult")   # frame; the arm and counterweight are drawn by the battle
    m.box((0, .45, 0), (3.0, .45, 4.4), WOOD)
    for sx in (-1.1, 1.1):
        m.box((sx, 1.6, .5), (.3, 2.3, .3), DWOOD)
        m.box((sx, 1.4, -.6), (.2, 2.4, .2), DWOOD, r=(-32, 0, 0))
        for sz in (-1.5, 1.5): wheel(m, (sx * 1.45, .55, sz), .55)
    m.box((0, 2.65, .5), (2.6, .22, .22), DARK)
    m.box((0, 2.1, 2.0), (2.5, .25, .25), WOOD)
    for sx in (-1.1, 1.1): m.box((sx, 1.3, 1.9), (.2, 1.8, .2), DWOOD, r=(20, 0, 0))
    return m

def siege_tower():
    m = Mesh("SiegeTower")   # pivot at the ground, the wall is ahead (+z)
    m.box((0, .7, 0), (7.4, .5, 7.4), DWOOD)
    for sx in (-3, 3):
        for sz in (-2.6, 2.6): wheel(m, (sx * 1.2, .8, sz), .85)
    m.cyl((0, .9, 0), (0, 15.5, 0), 3.5 * 1.414, 3.0 * 1.414, 4, WOOD, phase=math.pi / 4)
    for k in range(5):
        y = 2.5 + k * 2.9; s = 7.2 - k * .2
        m.box((0, y, 0), (s, .35, s), DWOOD)
    m.box((0, 8.5, 3.45), (6.4, 14, .3), HIDE, r=(-1.9, 0, 0))         # wet hides on the face
    for sx in (-2.7, 0, 2.7):
        for sz in (-2.7, 2.7): m.box((sx, 16.3, sz), (.3, 1.6, .3), DWOOD)
    for sz in (-2.8, 2.8): m.box((0, 16.6, sz), (6, .7, .15), WOOD)
    m.box((0, 17.0, 3.0), (5.2, 3.4, .25), WOOD, r=(-12, 0, 0))        # drawbridge, raised
    m.cyl((0, 15.5, -2.5), (0, 21, -2.5), .07, .06, 5, DWOOD)
    fw = lambda v: (-2.5 - v[2]) / 2.0
    m.box((0, 20.2, -3.5), (.05, 1.3, 2.0), (.85, .12, .1), wave=fw)
    return m


# ---------------- castle ----------------
def stone_block(name, bevel=.06, top=1.0):
    m = Mesh(name); m.box((0, 0, 0), (1, 1, 1), STONE)
    bm = m.bm
    bmesh.ops.bevel(bm, geom=list(bm.edges), offset=bevel, segments=1, affect='EDGES')
    rnd = random.Random(len(name))
    for f in bm.faces:
        n = f.normal; up = abs(n.z) > .7 and n.z > 0   # blender z = up
        g = top if up else rnd.uniform(.84, .97)
        if not up and abs(n.z) > .3: g *= .92
        for l in f.loops: l[m.col] = (g, g, g, 1); l[m.uv].uv = (0, 0)
    return m

def merlons_ring(m, y, r, n, size, color=STONE):
    for k in range(n):
        a = 2 * math.pi * (k + .5) / n
        m.box((math.cos(a) * r, y, math.sin(a) * r), size, color, r=(0, -math.degrees(a) + 90, 0))

def tower():
    m = Mesh("Tower")   # round wall tower, radius 5, walk at 12.3
    m.cyl((0, 0, 0), (0, 1.6, 0), 5.7, 5.05, 14, (.86, .85, .82))
    m.cyl((0, 1.6, 0), (0, 11.6, 0), 5.05, 4.95, 14, STONE)
    m.cyl((0, 11.6, 0), (0, 12.4, 0), 4.95, 5.55, 14, (.9, .89, .86))
    m.cyl((0, 12.39, 0), (0, 12.42, 0), 5.0, 5.0, 14, (.7, .65, .58))
    merlons_ring(m, 13.0, 5.25, 14, (1.25, 1.2, .55))
    for y in (5.5, 9):
        for k in range(4):
            a = math.pi / 4 + k * math.pi / 2
            m.box((math.cos(a) * 4.98, y, math.sin(a) * 4.98), (.25, 1.3, .25), (.12, .11, .1), r=(0, -math.degrees(a), 0))
    return m

def gatehouse():
    m = Mesh("Gatehouse")   # centred on the gate (x = GateX), wall plane z = 0
    for sx in (-5, 5):
        m.box((sx, 6.25, 0), (2.6, 12.5, 5.6), STONE)
        m.box((sx, 12.7, 0), (3.0, .4, 6.0), (.9, .89, .86))
        m.cyl((sx, 12.9, 0), (sx, 16.2, 0), 2.3, 0, 4, SLATE, phase=math.pi / 4)
        m.box((sx, 7.5, -2.82), (.3, 1.4, .1), (.12, .11, .1))
    m.box((0, 9.6, 0), (7.6, 3.2, 5.4), STONE)
    m.box((0, 11.4, -.4), (8.4, .5, 6.2), (.9, .89, .86))
    for k in range(5): m.box((-3.4 + k * 1.7, 12.2, -3.0), (1.0, 1.1, .5), STONE)
    m.box((0, 8.05, -2.71), (7.6, .25, .1), (.25, .22, .2))
    m.box((0, 13.6, 0), (.12, 3.2, .12), DWOOD)                         # gate banner
    m.box((0, 14.4, -.75), (.05, 1.2, 1.4), (.2, .38, .95))
    return m

def keep():
    m = Mesh("Keep")   # 24 x 18 x 24 hall, faces the gate (-z)
    m.box((0, 9, 0), (24, 18, 24), STONE)
    m.box((0, 18.25, 0), (24.8, .5, 24.8), (.9, .89, .86))
    for i in range(10):
        t = -10.8 + i * 2.4
        for (x, z, ry) in ((t, -12.1, 0), (t, 12.1, 0), (-12.1, t, 90), (12.1, t, 90)):
            m.box((x, 19.0, z), (1.3, 1.1, .5), STONE, r=(0, ry, 0))
    for sx in (-12, 12):
        for sz in (-12, 12):
            m.cyl((sx, 0, sz), (sx, 21.5, sz), 3.1, 2.9, 10, STONE)
            m.cyl((sx, 21.5, sz), (sx, 22.2, sz), 2.9, 3.4, 10, (.9, .89, .86))
            m.cyl((sx, 22.2, sz), (sx, 27.5, sz), 3.4, 0, 10, SLATE)
    m.box((0, 21, 0), (10, 6, 10), STONE)
    m.cyl((0, 24, 0), (0, 29, 0), 6.6, 0, 4, SLATE, phase=math.pi / 4)
    m.box((0, 2.2, -12.08), (3.2, 4.4, .2), DWOOD)
    for y in (7, 12):
        for x in (-7, -3, 3, 7): m.box((x, y, -12.06), (.6, 1.6, .15), (.12, .11, .1))
    m.box((0, 31.5, 0), (.15, 5, .15), DWOOD)
    m.box((0, 32.8, -1.1), (.06, 1.6, 2.2), (.2, .38, .95))
    return m


# ---------------- scenery ----------------
def pine():
    m = Mesh("Pine")
    m.cyl((0, 0, 0), (0, 1.6, 0), .28, .2, 5, (.36, .25, .16))
    for (y0, y1, r, g) in ((1.1, 4.4, 2.0, .3), (2.9, 5.9, 1.55, .34), (4.5, 7.2, 1.05, .38)):
        m.cyl((0, y0, 0), (0, y1, 0), r, 0, 7, (.16, g, .18))
    return m

def oak():
    m = Mesh("Oak")
    m.cyl((0, 0, 0), (0, 2.4, 0), .38, .26, 6, (.36, .25, .16))
    m.sphere((0, 3.9, 0), 2.3, (.3, .5, .22), seg=7, rings=5, scale=(1, .78, 1), jitter=.12, seed=3)
    m.sphere((.9, 4.7, .4), 1.4, (.36, .56, .25), seg=6, rings=4, jitter=.12, seed=4)
    return m

def rock():
    m = Mesh("Rock")
    m.sphere((0, .35, 0), 1.0, (.52, .51, .48), seg=7, rings=4, scale=(1.3, .7, 1), jitter=.22, seed=9)
    return m

def tent():
    m = Mesh("Tent")   # enemy camp ridge tent, red and white
    v = [(-1.7, 0, -2), (1.7, 0, -2), (0, 2.4, -2), (-1.7, 0, 2), (1.7, 0, 2), (0, 2.4, 2)]
    m.poly(v, [(0, 1, 2), (3, 5, 4), (0, 2, 5, 3), (1, 4, 5, 2), (0, 3, 4, 1)], (.72, .16, .12))
    m.box((0, 1.2, -2.01), (.9, 1.6, .05), (.92, .88, .8))
    m.cyl((0, 2.3, 2.05), (0, 3.6, 2.05), .04, .04, 4, DWOOD)
    m.box((0, 3.35, 1.6), (.03, .45, .8), (.85, .12, .1))
    return m

def tent_round():
    m = Mesh("TentRound")
    m.cyl((0, 0, 0), (0, 1.6, 0), 2.3, 2.2, 10, (.9, .86, .78))
    m.cyl((0, 1.6, 0), (0, 3.4, 0), 2.35, 0, 10, (.7, .15, .12))
    m.cyl((0, 3.3, 0), (0, 4.4, 0), .04, .04, 4, DWOOD)
    return m


# ---------------- gate 2: the enemy champion, the castle's stages, the day's buildings ----------------
def champion():
    m = Mesh("Champion"); infantry(m, tunic=(.35, .08, .07))
    m.cyl((0, 1.0, 0), (0, 1.52, 0), .3, .27, 7, DARK)                   # black mail over the tunic
    m.sphere((0, 1.5, -.02), .3, (.38, .3, .22), seg=7, rings=3, scale=(1.25, .45, 1.0), jitter=.15, seed=5)   # fur mantle
    m.cyl((0, 1.66, 0), (0, 1.9, 0), .18, .17, 8, DARK)                   # great helm
    m.box((0, 1.74, .17), (.22, .03, .03), (.05, .05, .05))               # eye slit
    for sd in (-1, 1):                                                    # horns
        m.cyl((sd * .16, 1.86, 0), (sd * .34, 2.02, -.02), .055, .03, 5, (.9, .86, .74))
        m.cyl((sd * .34, 2.02, -.02), (sd * .38, 2.22, -.05), .03, 0, 5, (.9, .86, .74))
    m.box((.3, 1.05, .9), (.06, .1, 1.3), IRON, part=3)                   # two-handed sword
    m.box((.3, 1.05, .2), (.36, .06, .06), GOLD, part=3)
    m.box((.3, 1.05, .02), (.07, .07, .26), LEATHER, part=3)
    top, L = 1.55, 1.3
    m.box((0, top - L / 2, -.3), (.62, L, .04), (.7, .06, .05), part=10, wave=lambda v: (top - v[1]) / L)
    m.cyl((0, 1.2, -.3), (0, 3.4, -.32), .03, .03, 4, DWOOD)              # his own pennant on his back
    m.box((0, 3.05, -.62), (.03, .5, .6), (.85, .08, .06), part=9, wave=lambda v: (-.32 - v[2]) / .6)
    return m

def palisade_block():
    # a unit block (the wall's 4 x 1.5 x 3 m row scales it): upright logs with a walk behind
    m = Mesh("PalisadeBlock"); rnd = random.Random(21)
    for k in range(6):
        x = -.5 + (k + .5) / 6; c = (.46 + rnd.uniform(-.05, .05), .32 + rnd.uniform(-.03, .03), .19)
        m.cyl((x, -.5, .12), (x, .5, .12), .085, .085, 6, c)
    m.box((0, 0, -.18), (1, 1, .36), (.38, .27, .17))
    m.box((0, .25, .26), (1.0, .06, .05), DWOOD)
    return m

def palisade_top():
    # sharpened log tips along a 4 m column (scaled 4 x 1.2 x 1)
    m = Mesh("PalisadeTop"); rnd = random.Random(22)
    for k in range(6):
        x = -.5 + (k + .5) / 6; h = .55 + rnd.uniform(-.08, .08)
        m.cyl((x, -.5, .3), (x, -.5 + h, .3), .085 * .25 * 4, .085 * .25 * 4, 6, (.47, .33, .2))
        m.cyl((x, -.5 + h, .3), (x, .5, .3), .085, 0, 6, (.62, .48, .32))
    return m

def outer_wall():
    # 8 m of low outer curtain (2.6 m high, 1.6 m thick) with merlons, centred on x, face toward -z
    m = Mesh("OuterWall")
    m.box((0, 1.1, 0), (8.0, 2.2, 1.6), STONE)
    m.box((0, 2.25, .05), (8.2, .2, 1.8), (.9, .89, .86))
    for k in range(5): m.box((-3.2 + k * 1.6, 2.75, -.62), (.9, .8, .36), STONE)
    m.box((0, .25, -.85), (8.0, .5, .3), (.8, .79, .76))
    return m

def outer_post():
    m = Mesh("OuterPost")   # the gap's gate posts
    m.box((0, 2.0, 0), (2.2, 4.0, 2.2), STONE)
    m.cyl((0, 4.0, 0), (0, 5.4, 0), 1.5, 0, 4, SLATE, phase=math.pi / 4)
    m.box((0, 5.8, 0), (.08, 1.8, .08), DWOOD); m.box((0, 6.2, -.45), (.04, .7, .8), (.2, .38, .95))
    return m

def barracks():
    m = Mesh("Barracks")   # long timber hall, 16 x 7 m, thatch, door to -z
    m.box((0, .25, 0), (16.4, .5, 7.4), (.62, .6, .56))
    m.box((0, 2.0, 0), (16, 3.0, 7), (.6, .44, .28))
    for x in (-8, -4, 0, 4, 8): m.box((x, 2.0, -3.52), (.35, 3.0, .12), DWOOD)
    v = [(-8.6, 3.5, -4.0), (8.6, 3.5, -4.0), (8.6, 6.6, 0), (-8.6, 6.6, 0), (-8.6, 3.5, 4.0), (8.6, 3.5, 4.0)]
    m.poly(v, [(0, 1, 2, 3), (3, 2, 5, 4), (0, 3, 4), (1, 5, 2)], (.78, .66, .38))
    m.box((0, 1.4, -3.56), (1.6, 2.4, .1), DWOOD)
    for x in (-5.5, 5.5): m.box((x, 2.4, -3.56), (1.1, .8, .1), (.12, .1, .08))
    for k in range(3): m.cyl((-6 + k * .5, 0, -5.2), (-6.4 + k * .5, 2.0, -5.2), .04, .04, 4, DWOOD)   # spear rack
    m.box((-5.5, 1.2, -5.2), (1.8, .08, .1), DWOOD)
    m.box((7.6, 7.0, 0), (.1, 2.2, .1), DWOOD); m.box((7.6, 7.6, -.5), (.05, .7, 1.0), (.2, .38, .95))
    return m

def smithy():
    m = Mesh("Smithy")   # stone forge house with an open front, chimney, anvil and a glowing hearth
    m.box((0, .2, 0), (9.4, .4, 7.4), (.62, .6, .56))
    m.box((0, 2.0, 1.2), (9, 3.6, 5), STONE)
    for x in (-4.3, 4.3): m.box((x, 1.8, -2.2), (.4, 3.2, .4), DWOOD)
    m.box((0, 3.5, -1.4), (9.4, .25, 2.6), DWOOD)
    v = [(-4.8, 3.8, -2.8), (4.8, 3.8, -2.8), (4.8, 5.6, 1.2), (-4.8, 5.6, 1.2), (-4.8, 3.8, 3.9), (4.8, 3.8, 3.9)]
    m.poly(v, [(0, 1, 2, 3), (3, 2, 5, 4), (0, 3, 4), (1, 5, 2)], SLATE)
    m.box((3.0, 5.5, 2.0), (1.4, 4.0, 1.4), STONE)
    m.box((-1.5, 1.0, -.6), (2.2, 1.6, 1.4), (.5, .48, .45))
    m.box((-1.5, 1.3, -1.31), (1.2, .7, .05), (1.0, .55, .12))           # hearth glow
    m.box((1.6, .45, -1.4), (.5, .9, .5), DARK); m.box((1.6, 1.0, -1.4), (1.0, .25, .4), DARK)   # anvil
    m.box((3.8, .6, -2.6), (.8, 1.2, .8), WOOD)
    return m

def infirmary():
    m = Mesh("Infirmary")   # a white pavilion with a red cross banner and cots
    m.cyl((0, 0, 0), (0, 2.4, 0), 4.6, 4.5, 12, (.94, .92, .86))
    m.cyl((0, 2.4, 0), (0, 5.0, 0), 4.7, 0, 12, (.95, .94, .9))
    m.box((0, 1.2, -4.55), (2.0, 2.3, .1), (.55, .5, .44))
    m.cyl((0, 4.9, 0), (0, 7.0, 0), .06, .06, 4, DWOOD)
    m.box((0, 6.5, -.55), (.04, .9, 1.0), WHITE); m.box((0, 6.5, -.55), (.06, .7, .2), (.85, .1, .08)); m.box((0, 6.5, -.55), (.06, .2, .7), (.85, .1, .08))
    for x in (-5.8, 5.8): m.box((x, .4, -2.0), (.9, .3, 2.0), WHITE); m.box((x, .2, -2.0), (1.0, .2, 2.1), WOOD)
    return m

def build_stake():
    m = Mesh("BuildStake")   # a build site: four stakes, a rope square and a pennant
    for (x, z) in ((-1.5, -1.5), (1.5, -1.5), (1.5, 1.5), (-1.5, 1.5)): m.cyl((x, 0, z), (x, 1.2, z), .08, .05, 4, WOOD)
    for (a, b) in (((-1.5, -1.5), (1.5, -1.5)), ((1.5, -1.5), (1.5, 1.5)), ((1.5, 1.5), (-1.5, 1.5)), ((-1.5, 1.5), (-1.5, -1.5))):
        m.cyl((a[0], 1.0, a[1]), (b[0], 1.0, b[1]), .025, .025, 3, (.85, .8, .6))
    m.cyl((0, 0, 0), (0, 3.0, 0), .05, .04, 4, DWOOD); m.box((0, 2.7, -.35), (.03, .5, .7), GOLD)
    return m

# ---------------- gate 2b: the new troop kinds (each with its own outline from far off) ----------------
def militia():
    m = Mesh("Militia"); infantry(m, tunic=(.82, .8, .72))
    m.cyl((0, 1.0, 0), (0, 1.5, 0), .27, .23, 6, (.72, .64, .5))            # quilted coat (no team cloth but the sash)
    m.box((0, 1.25, 0), (.56, .1, .4), CLOTH, team=1, r=(0, 0, 28))          # team sash
    m.cyl((0, 1.74, 0), (0, 1.86, -.04), .15, .1, 6, (.5, .4, .28))          # felt cap, no helmet
    m.cyl((.3, 1.03, -.6), (.3, 1.15, 1.6), .028, .028, 4, WOOD, part=3)     # a shorter spear, no shield
    m.cyl((.3, 1.15, 1.6), (.3, 1.17, 1.85), .045, 0, 4, IRON, part=3)
    return m

def hunter():
    m = Mesh("Hunter"); infantry(m, tunic=(.45, .55, .32))
    m.sphere((0, 1.5, -.05), .26, (.5, .4, .28), seg=6, rings=3, scale=(1.3, .5, 1.0), jitter=.2, seed=9)   # fur cape
    m.cyl((0, 1.6, 0), (0, 1.9, -.08), .17, 0, 6, CLOTH, team=1)            # hood
    for k in range(4):                                                       # javelins on the back, points up
        x = .02 + k * .07; m.cyl((x, .7, -.26), (x + .1, 2.3, -.34), .018, .018, 3, WOOD); m.cyl((x + .1, 2.3, -.34), (x + .11, 2.45, -.35), .03, 0, 3, IRON)
    m.cyl((.3, 1.1, -.4), (.32, 1.75, .9), .022, .022, 3, WOOD, part=3)    # one ready to throw, held high
    m.cyl((.32, 1.75, .9), (.32, 1.82, 1.08), .035, 0, 3, IRON, part=3)
    return m

def crossbowman():
    m = Mesh("Crossbow"); infantry(m); helmets(m)
    m.box((0, 1.15, -.32), (.7, 1.1, .08), CLOTH, team=1)                    # the big pavise on his back
    m.box((0, 1.15, -.37), (.08, 1.0, .03), IRON)
    m.box((.05, 1.08, .32), (.07, .08, .62), DWOOD, part=3)                 # stock forward
    m.box((.05, 1.1, .62), (.75, .05, .06), DARK, part=3)                    # the steel prod across
    m.box((.05, 1.1, .4), (.7, .01, .01), WHITE, part=3)
    return m

def pikeman():
    m = Mesh("Pike"); infantry(m); helmets(m)
    m.box((0, 1.25, 0), (.56, .5, .4), IRON)                                 # breastplate
    m.cyl((.3, .9, -1.4), (.3, 1.6, 4.2), .028, .025, 4, WOOD, part=3)      # a 5.6 m pike, levelled
    m.cyl((.3, 1.6, 4.2), (.3, 1.63, 4.5), .045, 0, 4, IRON, part=3)
    return m

def longbowman():
    m = Mesh("Longbow"); infantry(m, tunic=(.35, .55, .3))
    m.cyl((0, 1.6, 0), (0, 1.97, -.06), .175, 0, 6, (.3, .45, .25))         # green hood (team on the tunic)
    m.box((-.33, 1.15, .3), (.035, .9, .045), DWOOD, part=4)                 # a bow as tall as he is
    m.box((-.33, 1.86, .2), (.03, .6, .035), DWOOD, r=(-12, 0, 0), part=4)
    m.box((-.33, .44, .2), (.03, .6, .035), DWOOD, r=(12, 0, 0), part=4)
    m.box((-.33, 1.15, .08), (.01, 2.0, .01), WHITE, part=4)
    m.cyl((.25, .6, .05), (.28, 1.05, .0), .07, .07, 6, LEATHER)            # quiver at the hip
    m.box((.28, 1.12, 0), (.12, .1, .1), WHITE)
    return m

def heavy_horse():
    m = Mesh("HeavyHorse"); horse(m, coat=(.25, .2, .17), mane=(.1, .08, .06))
    m.box((0, 1.3, .05), (.74, .7, 1.96), IRON)                              # barding over the body
    m.box((0, 2.0, 1.43), (.25, .3, .5), IRON, r=(28, 0, 0))                 # chanfron
    m.box((0, 1.05, 0), (.76, .3, 1.98), CLOTH, team=1)
    rider(m, helm=False)
    m.cyl((0, 2.36, 0), (0, 2.68, 0), .17, .17, 8, IRON)                     # great helm, flat top
    m.box((0, 2.5, .16), (.2, .025, .03), (.05, .05, .05))
    m.box((0, 2.8, -.02), (.06, .26, .3), CLOTH, team=1)                     # crest
    m.cyl((.35, 2.2, -.6), (.35, 2.25, 2.9), .05, .035, 5, WOOD, part=3)
    m.cyl((.35, 2.25, 2.9), (.35, 2.26, 3.25), .06, 0, 4, IRON, part=3)
    m.box((.35, 2.42, 2.5), (.02, .25, .5), CLOTH, team=1, part=3)
    m.box((-.4, 1.98, .15), (.06, .66, .5), CLOTH, team=1, part=4)
    return m

def oil_crew():
    m = Mesh("OilCrew"); infantry(m, tunic=(.55, .5, .42), skirt=False)
    m.box((0, .95, .2), (.44, .6, .05), LEATHER)                             # thick apron
    m.cyl((0, 1.74, 0), (0, 1.84, 0), .17, .15, 6, LEATHER)
    m.box((0, 1.1, 0), (.5, .08, .3), CLOTH, team=1)
    m.cyl((.05, .95, .55), (.05, 1.35, .55), .24, .28, 8, DARK, part=3)     # the cauldron he carries
    m.cyl((.05, 1.3, .55), (.05, 1.33, .55), .26, .26, 8, (.9, .55, .15), part=3)   # hot oil
    m.cyl((.05, 1.4, .3), (.05, 1.4, .8), .02, .02, 3, DARK, part=3)
    return m

def engineer():
    m = Mesh("Engineer"); infantry(m, tunic=(.6, .55, .4), skirt=False)
    m.box((0, 1.1, 0), (.5, .08, .3), CLOTH, team=1)
    m.cyl((0, 1.74, 0), (0, 1.84, 0), .16, .14, 6, (.4, .3, .2))
    m.box((-.05, 1.6, -.1), (.22, .12, 2.6), (.62, .5, .32), r=(0, 30, 0))   # a beam on his shoulder
    m.cyl((.3, 1.05, -.1), (.3, 1.05, .6), .025, .025, 4, WOOD, part=3)     # mallet
    m.box((.3, 1.05, .65), (.22, .2, .3), DWOOD, part=3)
    m.box((-.2, .85, .05), (.2, .25, .1), LEATHER)                           # tool bag
    return m

def ballista_crew():
    m = Mesh("BallistaCrew"); infantry(m, tunic=(.55, .52, .45), skirt=False)
    m.box((0, 1.1, 0), (.5, .08, .3), CLOTH, team=1)
    m.cyl((0, 1.74, 0), (0, 1.86, 0), .16, .13, 6, IRON)                    # iron cap
    m.cyl((.25, 1.62, -1.0), (.3, 1.7, 1.0), .035, .035, 4, WOOD)          # a bolt on his shoulder
    m.cyl((.3, 1.7, 1.0), (.31, 1.71, 1.25), .06, 0, 4, IRON)
    m.box((.24, 1.6, -1.05), (.02, .14, .2), WHITE)
    return m

def ballista():
    m = Mesh("Ballista")   # the engine on the wall walk, shooting toward -z (out over the field)
    for sx in (-.6, .6): m.box((sx, .5, 0), (.12, 1.0, .12), DWOOD, r=(0, 0, sx * -20))
    m.box((0, 1.0, 0), (.4, .25, .4), DWOOD)
    m.box((0, 1.25, -.4), (.24, .2, 2.4), WOOD)                              # the stock
    m.box((0, 1.3, -1.3), (.5, .4, .3), DARK)                                # torsion frame
    for sd in (-1, 1): m.box((sd * .75, 1.32, -1.15), (1.0, .08, .1), DWOOD, r=(0, sd * -20, 0))
    m.box((0, 1.32, -.75), (1.75, .02, .02), WHITE)
    m.cyl((0, 1.42, .5), (0, 1.42, -1.9), .03, .03, 4, WOOD); m.cyl((0, 1.42, -1.9), (0, 1.42, -2.15), .055, 0, 4, IRON)
    m.box((0, 1.2, .75), (.5, .1, .1), DWOOD)
    return m

def heavy_foot():
    m = Mesh("Heavy"); infantry(m, tunic=(.4, .4, .43))
    m.cyl((0, .9, 0), (0, 1.52, 0), .3, .27, 7, IRON)                       # plate over everything
    for sd in (-1, 1): m.sphere((sd * .3, 1.45, 0), .13, IRON, seg=6, rings=3)   # pauldrons
    m.cyl((0, 1.6, 0), (0, 1.92, 0), .19, .18, 8, IRON)                     # great helm
    m.box((0, 1.78, .18), (.22, .03, .03), (.05, .05, .05))
    m.box((0, 2.05, -.02), (.06, .3, .34), (.85, .1, .06), part=8)          # red plume (enemy only)
    m.box((.3, 1.05, .7), (.07, .2, .22), DARK, part=3)                      # a mace head on a haft
    m.cyl((.3, 1.05, .05), (.3, 1.05, .62), .03, .03, 4, DWOOD, part=3)
    m.box((-.4, 1.15, .2), (.07, .78, .6), (.55, .08, .07), part=4)          # big heater shield
    m.box((-.44, 1.15, .2), (.03, .8, .1), IRON, part=4)
    return m


# ---------------- gate 3: the enemy from beyond the hills (each a silhouette you know at a glance) ----------------
ORC = (.36, .5, .24); GOB = (.47, .6, .3); TROLL = (.46, .5, .55); BONE = (.86, .83, .72); RUST = (.45, .3, .2)

def beast_legs(m, w, h, thick, color, boot=None):
    for side, part in ((-1, 1), (1, 2)):
        m.box((side * w, h / 2, 0), (thick, h, thick * 1.15), color, part=part)
        m.box((side * w, .06, .05), (thick * 1.15, .12, thick * 1.7), boot or color, part=part)

def orc():
    m = Mesh("Orc")   # broad, stooped, green, tusks; a cleaver and a hide shield
    beast_legs(m, .15, .78, .2, (.3, .24, .18), BOOT)
    m.cyl((0, .8, .02), (0, 1.5, .12), .32, .36, 6, (.4, .3, .2))                 # hide jerkin, leaning forward
    m.box((0, 1.0, .02), (.62, .12, .46), CLOTH, team=1)                           # war-sash
    m.sphere((0, 1.62, .2), .2, ORC, scale=(1.15, .95, 1.1))                        # low head
    for sd in (-1, 1): m.cyl((sd * .08, 1.55, .36), (sd * .11, 1.7, .4), .03, 0, 4, WHITE)   # tusks
    m.box((0, 1.69, .36), (.24, .04, .03), (.9, .2, .1))                            # glaring eyes
    m.sphere((0, 1.48, .0), .2, ORC, scale=(2.3, .7, 1.2))                          # hunched shoulders
    m.cyl((.36, 1.45, .05), (.4, 1.0, .25), .1, .08, 5, ORC, part=3)
    m.box((.4, 1.0, .6), (.06, .26, .55), DARK, part=3)                            # cleaver
    m.cyl((-.36, 1.45, .05), (-.4, 1.05, .2), .1, .08, 5, ORC, part=4)
    m.box((-.48, 1.1, .25), (.08, .7, .55), HIDE, part=4)                           # hide shield
    return m

def goblin():
    m = Mesh("Goblin")   # small sapper: huge ears, a shovel on the back, a lit bomb in hand
    beast_legs(m, .09, .48, .12, (.35, .28, .2))
    m.cyl((0, .5, 0), (0, .95, .05), .2, .17, 6, (.45, .35, .22))
    m.box((0, .7, 0), (.42, .08, .34), CLOTH, team=1)
    m.sphere((0, 1.1, .06), .17, GOB, scale=(1.0, .95, 1.15))
    for sd in (-1, 1): m.poly([(sd * .14, 1.12, .02), (sd * .5, 1.24, -.1), (sd * .16, 1.2, -.05)], [(0, 1, 2)], GOB)   # ears
    m.box((0, 1.13, .22), (.2, .03, .03), (1., .8, .1))
    m.box((.02, .85, -.2), (.08, .9, .04), WOOD, r=(10, 0, 0)); m.box((.02, .35, -.28), (.22, .26, .03), IRON)   # shovel
    m.cyl((.2, .95, 0), (.24, .7, .15), .05, .04, 4, GOB, part=3)
    m.sphere((.25, .68, .26), .13, (.08, .08, .08), part=3)                          # bomb
    m.cyl((.25, .8, .26), (.27, .9, .3), .012, .012, 3, (1., .6, .1), part=3)
    return m

def troll(name="Troll"):
    m = Mesh(name)   # a wall-breaker three times a man: grey hide, long arms, a tree-trunk club
    beast_legs(m, .5, 1.9, .55, TROLL)
    m.sphere((0, 3.0, .2), 1.05, TROLL, scale=(1.25, 1.1, .95), jitter=.08, seed=3)  # belly and chest
    m.box((0, 2.2, .1), (2.0, .4, 1.4), LEATHER)                                    # belt
    m.box((0, 1.85, .75), (.9, .8, .1), CLOTH, team=1)
    m.sphere((0, 4.05, .7), .45, TROLL, scale=(1.1, .9, 1.2))                       # small head, low
    m.box((0, 4.1, 1.12), (.45, .06, .04), (1., .7, .1))
    for sd in (-1, 1): m.sphere((sd * 1.15, 3.6, .2), .45, TROLL)                   # shoulders
    m.cyl((1.25, 3.5, .2), (1.4, 1.6, .7), .3, .26, 6, TROLL, part=3)               # club arm
    m.cyl((1.4, 1.5, .5), (1.45, 1.6, 3.2), .22, .4, 6, DWOOD, part=3)              # the club
    m.cyl((-1.25, 3.5, .2), (-1.4, 1.6, .6), .3, .26, 6, TROLL, part=4)
    m.sphere((-1.4, 1.45, .6), .3, TROLL, part=4)
    return m

def troll_chief():
    m = troll("TrollChief")   # wave 5: bone armour, a crown of horns, a stone maul, a red cape
    m.sphere((0, 3.25, .55), .8, BONE, scale=(1.3, .7, .5), seed=4)                 # ribcage breastplate
    for k in range(5):
        a = -.6 + k * .3
        m.cyl((math.sin(a) * .35, 4.35, .7 + math.cos(a) * .2), (math.sin(a) * .6, 4.95, .55 + math.cos(a) * .2), .08, 0, 4, BONE)
    m.box((1.45, 1.6, 3.3), (1.0, .8, .8), (.5, .5, .48), part=3)                    # maul head
    m.box((0, 3.6, -.9), (1.8, 2.2, .06), (.55, .06, .05), part=10, wave=lambda v: (4.6 - v[1]) / 2.2)
    return m

def skeleton():
    m = Mesh("Skeleton")   # the risen dead: bones, a rusted sword, rags; no shield, no fear
    for side, part in ((-1, 1), (1, 2)):
        m.cyl((side * .12, .85, 0), (side * .12, .08, .02), .045, .04, 4, BONE, part=part)
        m.box((side * .12, .05, .06), (.1, .06, .2), BONE, part=part)
    m.box((0, .88, 0), (.36, .1, .18), BONE)                                       # pelvis
    m.cyl((0, .9, 0), (0, 1.45, 0), .03, .03, 4, BONE)                             # spine
    for k in range(4): m.box((0, 1.12 + k * .1, .02), (.38 - k * .02, .03, .24), BONE)   # ribs
    m.box((0, 1.0, 0), (.4, .35, .2), CLOTH, team=1)                                 # rag
    m.sphere((0, 1.63, .02), .14, BONE, scale=(.9, 1.1, 1.0))
    m.box((0, 1.64, .13), (.18, .05, .03), (.05, .05, .05))
    m.box((0, 1.66, .135), (.13, .02, .02), (.3, .9, .5))                            # green eye-glow
    m.cyl((.25, 1.42, 0), (.3, 1.05, .17), .03, .03, 4, BONE, part=3)
    m.box((.3, 1.05, .6), (.04, .07, .7), RUST, part=3)
    m.cyl((-.25, 1.42, 0), (-.3, 1.05, .1), .03, .03, 4, BONE, part=4)
    return m

def harpy():
    m = Mesh("Harpy")   # flies over the wall: wide flapping wings, talons
    m.cyl((0, .9, 0), (0, 1.4, .05), .18, .14, 6, (.45, .35, .3))
    m.box((0, 1.15, 0), (.36, .1, .3), CLOTH, team=1)
    m.sphere((0, 1.55, .08), .13, (.75, .6, .5))
    m.sphere((0, 1.6, .0), .17, (.2, .15, .12), scale=(1.1, 1.2, 1.3))              # wild hair
    for side, part in ((-1, 1), (1, 2)):
        m.cyl((side * .08, .9, 0), (side * .1, .45, .1), .05, .03, 4, (.6, .5, .25), part=part)
        m.cyl((side * .1, .45, .1), (side * .1, .4, .3), .03, 0, 3, DARK, part=part)
    for sd in (-1, 1):   # the wings beat like banners in the wind
        m.poly([(sd * .15, 1.35, 0), (sd * 1.6, 1.75, -.25), (sd * 2.1, 1.25, -.5), (sd * 1.2, .9, -.35), (sd * .15, 1.0, -.05)],
               [(0, 1, 2, 3, 4)], (.35, .27, .22), part=9, wave=lambda v: min(1.0, abs(v[0]) / 2.1))
    return m

def dragon():
    m = Mesh("Dragon")   # wave 10: a long red wyrm, horned head, bat wings; its fire sets timber alight
    RED = (.55, .1, .07); BELLY = (.85, .65, .35)
    m.sphere((0, 3.0, 0), 2.0, RED, scale=(1.1, .9, 2.0), jitter=.05, seed=8)       # body
    m.sphere((0, 2.5, .3), 1.6, BELLY, scale=(.95, .6, 1.8))
    for k in range(6):   # tail
        z = -3.6 - k * 1.2; r = 1.0 - k * .15
        m.sphere((0, 2.6 - k * .18, z), r, RED, scale=(1, .8, 1.3))
    for k in range(4):   # neck
        m.sphere((0, 3.6 + k * .6, 3.6 + k * .9), .75 - k * .08, RED)
    m.box((0, 6.2, 7.6), (1.2, .9, 2.2), RED)                                          # head
    m.box((0, 5.85, 8.4), (1.0, .35, 1.4), BELLY)                                     # jaw
    m.box((0, 6.35, 8.2), (1.0, .08, .06), (1., .85, .2))                              # eyes
    for sd in (-1, 1):
        m.cyl((sd * .4, 6.6, 6.9), (sd * .7, 7.6, 5.9), .18, 0, 5, BONE)            # horns
        m.poly([(sd * 1.2, 4.2, 1.2), (sd * 7.5, 7.5, -.5), (sd * 8.5, 4.0, -2.5), (sd * 5.0, 3.2, -2.0), (sd * 1.2, 3.4, -1.6)],
               [(0, 1, 2, 3, 4)], (.4, .08, .06), part=9, wave=lambda v: min(1.0, abs(v[0]) / 8.5))   # wings
    for (z, part) in ((1.8, 5), (-1.6, 6)):   # legs (they walk like a horse's)
        for sd in (-1, 1):
            m.cyl((sd * 1.3, 2.4, z), (sd * 1.5, .3, z + .3), .45, .35, 5, RED, part=part)
            m.box((sd * 1.5, .15, z + .6), (.7, .3, 1.0), DARK, part=part)
    m.box((0, 2.0, 0), (.6, .4, 1.0), CLOTH, team=1)
    return m


# ---------------- gate 3: the works outside the walls (raiders come for these) ----------------
def farm():
    m = Mesh("Farm")   # a cottage, a barn roof and striped crop fields, 18 x 14 m
    for k in range(6):
        m.box((-4 + k * 2.2, .08, 3), (1.8, .16, 8), (.75, .62, .22) if k % 2 == 0 else (.5, .58, .2))   # wheat and green rows
    m.box((5.5, 1.4, -4), (5, 2.8, 4), (.82, .76, .62))
    v = [(2.7, 2.8, -6.3), (8.3, 2.8, -6.3), (8.3, 4.6, -4), (2.7, 4.6, -4), (2.7, 2.8, -1.7), (8.3, 2.8, -1.7)]
    m.poly(v, [(0, 1, 2, 3), (3, 2, 5, 4), (0, 3, 4), (1, 5, 2)], (.78, .66, .38))
    m.box((5.5, 1.0, -6.05), (1.0, 2.0, .1), DWOOD)
    for x in (-8, 8):
        m.box((x, .5, 0), (.12, 1.0, 14), DWOOD)   # fences
    m.box((-6, .9, -5), (1.2, 1.8, 1.2), (.95, .85, .4))   # haystack
    return m

def lumber():
    m = Mesh("Lumber")   # a sawpit shed, stacked logs, stumps
    m.box((0, .15, 0), (12, .3, 9), (.45, .36, .24))
    for k in range(4):
        for j in range(3 - k // 2):
            m.cyl((-5, .35 + k * .6, -2 + j * .65 + k * .3), (1, .35 + k * .6, -2 + j * .65 + k * .3), .3, .3, 6, WOOD)
    for x in (2.5, 5.5):
        for z in (1, 4): m.box((x, 1.5, z), (.25, 3.0, .25), DWOOD)
    m.poly([(2.0, 3.0, .5), (6.0, 3.0, .5), (6.0, 3.6, 2.5), (2.0, 3.6, 2.5), (2.0, 3.0, 4.5), (6.0, 3.0, 4.5)], [(0, 1, 2, 3), (3, 2, 5, 4)], (.55, .42, .26))
    m.box((4, .9, 2.5), (3.0, .2, .8), WOOD)   # the saw bench
    for p in ((-4, 4), (-1, 3.5), (-3, -4.2)): m.cyl((p[0], 0, p[1]), (p[0], .5, p[1]), .4, .38, 7, WOOD)
    m.box((-1, 1.4, 4.2), (.08, 1.6, .08), DWOOD); m.box((-1, 2.1, 4.35), (.6, .25, .05), IRON)   # an axe in a stump
    return m

def quarry():
    m = Mesh("Quarry")   # a cut rock face, cut blocks, a timber crane
    for k, (x, z, s) in enumerate(((-3, 2, 3.2), (1, 3, 2.6), (4, 1.5, 2.2), (-1, 4.5, 2.8))):
        m.sphere((x, s * .45, z), s, (.62, .6, .56), seg=7, rings=4, scale=(1, .7, .8), jitter=.15, seed=k)
    for p in ((-4, -2), (-2.6, -2.4), (-3.3, -1.0), (2, -3), (3.2, -2.2)): m.box((p[0], .45, p[1]), (1.1, .9, .8), (.78, .76, .7))
    m.cyl((5, 0, -1), (5, 5.5, -1), .18, .16, 5, DWOOD)
    m.cyl((5, 5.2, -1), (1.5, 4.2, -1), .12, .1, 5, DWOOD)
    m.cyl((1.6, 4.2, -1), (1.6, 1.6, -1), .02, .02, 3, (.3, .25, .2))
    m.box((1.6, 1.3, -1), (1.0, .6, .8), (.78, .76, .7))
    return m

def mine():
    m = Mesh("Mine")   # a timber-framed adit in a hillock, a cart on rails, a gold-flecked spoil heap
    m.sphere((0, 0, 3), 6, (.46, .42, .36), seg=8, rings=4, scale=(1.2, .6, .9), jitter=.1, seed=5)
    m.box((0, 1.3, -1.6), (2.6, 2.6, .5), (.08, .06, .05))
    for x in (-1.4, 1.4): m.box((x, 1.4, -1.9), (.3, 2.8, .3), DWOOD)
    m.box((0, 2.9, -1.9), (3.4, .35, .35), DWOOD)
    for x in (-.6, .6): m.box((x, .05, -5), (.1, .1, 7), IRON)   # rails
    m.box((0, .7, -5.5), (1.4, .8, 1.8), DWOOD); m.box((0, 1.15, -5.5), (1.2, .2, 1.6), GOLD)
    m.sphere((4, .5, -4), 1.6, (.5, .45, .36), scale=(1, .5, 1), seed=6)
    for p in ((3.6, -4.4), (4.5, -3.5), (4.1, -3.9)): m.box((p[0], 1.0, p[1]), (.3, .3, .3), GOLD)
    return m


BUILDERS = [spearman, swordsman, archer, knight, ladder_carrier, commander, crew, lord,
            ram, catapult, siege_tower, tower, gatehouse, keep, pine, oak, rock, tent, tent_round,
            champion, palisade_block, palisade_top, outer_wall, outer_post, barracks, smithy, infirmary, build_stake,
            militia, hunter, crossbowman, pikeman, longbowman, heavy_horse, oil_crew, engineer, ballista_crew, ballista, heavy_foot,
            orc, goblin, troll, troll_chief, skeleton, harpy, dragon, farm, lumber, quarry, mine]

for ob in list(bpy.data.objects): bpy.data.objects.remove(ob)
objs = [b().finish() for b in BUILDERS]
for name, args in (("WallBlock", (.05, 1.0)), ("Merlon", (.07, 1.0))):
    objs.append(stone_block(name, *args).finish())

lines = []
for ob in objs:
    tris = sum(len(p.vertices) - 2 for p in ob.data.polygons)
    lines.append(f"{ob.name}\t{tris}")
print("\n".join(lines))
if STATS:
    with open(STATS, "w") as f: f.write("\n".join(lines) + "\n")

bpy.ops.object.select_all(action='DESELECT')
for ob in objs: ob.select_set(True)
bpy.ops.export_scene.fbx(filepath=OUT, use_selection=True, object_types={'MESH'}, apply_unit_scale=True,
                         apply_scale_options='FBX_SCALE_UNITS', bake_space_transform=True, axis_forward='-Z', axis_up='Y',
                         mesh_smooth_type='FACE', use_mesh_modifiers=False, add_leaf_bones=False, bake_anim=False,
                         colors_type='SRGB', use_custom_props=False)
print("[blender] wrote", OUT)
