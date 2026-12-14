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


BUILDERS = [spearman, swordsman, archer, knight, ladder_carrier, commander, crew, lord,
            ram, catapult, siege_tower, tower, gatehouse, keep, pine, oak, rock, tent, tent_round,
            champion, palisade_block, palisade_top, outer_wall, outer_post, barracks, smithy, infirmary, build_stake]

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
