"""Build the library objects that have no CC0 model, from Blender primitives.

Everything here is original work of this project (MIT). Each builder makes one
object in an empty scene, roughly at real-world size, Z up, front facing -Y
(that becomes glTF +Z, which PalaceBuilder turns toward the player). The clean
pass (clean_models.py) does the final scale, pivot and triangle budget.

    blender -b --factory-startup -P art/scripts/procedural_models.py -- [keys...]

Writes art/_build/procedural/<key>.glb. With no keys, builds all of them.
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.normpath(os.path.join(HERE, '..', '_build', 'procedural'))


# ---------------------------------------------------------------- helpers

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


_mats = {}


def mat(name, rgb, metallic=0.0, rough=0.55, emit=None, strength=1.0):
    """A plain Principled material. Colours are linear RGB."""
    key = (name, tuple(rgb), metallic, rough, tuple(emit) if emit else None, strength)
    if key in _mats and _mats[key].name in bpy.data.materials:
        return _mats[key]
    m = bpy.data.materials.new(name)
    try:
        m.use_nodes = True
    except Exception:
        pass
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = (*rgb, 1.0)
    b.inputs['Metallic'].default_value = metallic
    b.inputs['Roughness'].default_value = rough
    if emit:
        b.inputs['Emission Color'].default_value = (*emit, 1.0)
        b.inputs['Emission Strength'].default_value = strength
    m.diffuse_color = (*rgb, 1.0)
    _mats[key] = m
    return m


def last():
    return bpy.context.view_layer.objects.active


def setmat(o, m):
    o.data.materials.clear()
    o.data.materials.append(m)
    return o


def smooth(o, on=True):
    for p in o.data.polygons:
        p.use_smooth = on
    return o


def cube(m, loc=(0, 0, 0), size=(1, 1, 1), rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc, rotation=rot)
    o = last()
    o.scale = size
    return setmat(o, m)


def cyl(m, r, depth, loc=(0, 0, 0), rot=(0, 0, 0), verts=16, r2=None):
    if r2 is None:
        bpy.ops.mesh.primitive_cylinder_add(vertices=verts, radius=r, depth=depth, location=loc, rotation=rot)
    else:
        bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r2, depth=depth, location=loc, rotation=rot)
    return setmat(last(), m)


def sphere(m, r, loc=(0, 0, 0), sub=2, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=sub, radius=r, location=loc)
    o = last()
    o.scale = scale
    return setmat(o, m)


def uvsphere(m, r, loc=(0, 0, 0), seg=16, rings=8, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=seg, ring_count=rings, radius=r, location=loc)
    o = last()
    o.scale = scale
    return setmat(o, m)


def torus(m, R, r, loc=(0, 0, 0), rot=(0, 0, 0), seg=24, mseg=8, scale=(1, 1, 1)):
    bpy.ops.mesh.primitive_torus_add(major_segments=seg, minor_segments=mseg, major_radius=R, minor_radius=r,
                                     location=loc, rotation=rot)
    o = last()
    o.scale = scale
    return setmat(o, m)


def lathe(name, profile, mats, segs=24, band_mat=None, loc=(0, 0, 0), rot=(0, 0, 0)):
    """Surface of revolution around Z. profile = [(r, z), ...] from bottom to top;
    r == 0 makes a pole. band_mat[i] = material index for the band between
    profile[i] and profile[i+1] (default 0)."""
    bm = bmesh.new()
    rings = []
    for r, z in profile:
        if r <= 1e-6:
            rings.append([bm.verts.new((0, 0, z))])
        else:
            rings.append([bm.verts.new((r * math.cos(2 * math.pi * i / segs),
                                        r * math.sin(2 * math.pi * i / segs), z)) for i in range(segs)])
    for i in range(len(rings) - 1):
        a, b = rings[i], rings[i + 1]
        mi = band_mat[i] if band_mat else 0
        faces = []
        if len(a) == 1 and len(b) == 1:
            continue
        if len(a) == 1:
            faces = [bm.faces.new((a[0], b[j], b[(j + 1) % segs])) for j in range(segs)]
        elif len(b) == 1:
            faces = [bm.faces.new((a[j], b[0], a[(j + 1) % segs])) for j in range(segs)]
        else:
            faces = [bm.faces.new((a[j], b[j], b[(j + 1) % segs], a[(j + 1) % segs])) for j in range(segs)]
        for f in faces:
            f.material_index = mi
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(o)
    for m in mats:
        me.materials.append(m)
    o.location = loc
    o.rotation_euler = rot
    return o


def curve_tube(name, pts, m, radius=0.05, profile=None, tilts=None, cyclic=False, res=6):
    """A tube along a polyline. profile = list of 2D points for a custom cross-section."""
    cu = bpy.data.curves.new(name, 'CURVE')
    cu.dimensions = '3D'
    sp = cu.splines.new('POLY')
    sp.points.add(len(pts) - 1)
    for i, p in enumerate(pts):
        sp.points[i].co = (*p, 1.0)
        if tilts:
            sp.points[i].tilt = tilts[i]
    sp.use_cyclic_u = cyclic
    if profile:
        pc = bpy.data.curves.new(name + '_profile', 'CURVE')
        ps = pc.splines.new('POLY')
        ps.points.add(len(profile) - 1)
        for i, p in enumerate(profile):
            ps.points[i].co = (p[0], p[1], 0, 1)
        ps.use_cyclic_u = True
        po = bpy.data.objects.new(name + '_profile', pc)
        bpy.context.collection.objects.link(po)
        cu.bevel_mode = 'OBJECT'
        cu.bevel_object = po
    else:
        po = None
        cu.bevel_depth = radius
        cu.bevel_resolution = res
    cu.use_fill_caps = True
    o = bpy.data.objects.new(name, cu)
    bpy.context.collection.objects.link(o)
    # Bake the curve to a mesh.
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg))
    mo = bpy.data.objects.new(name + '_mesh', me)
    bpy.context.collection.objects.link(mo)
    bpy.data.objects.remove(o)
    if profile:
        bpy.data.objects.remove(po)
    setmat(mo, m)
    return mo


def turn_all(deg):
    """Spin the whole build about Z (to choose which side faces the viewer at -y)."""
    bpy.context.view_layer.update()
    R = Matrix.Rotation(math.radians(deg), 4, 'Z')
    for o in bpy.context.scene.objects:
        if o.parent is None:
            o.matrix_world = R @ o.matrix_world


def export(key):
    os.makedirs(OUT, exist_ok=True)
    for o in list(bpy.context.scene.objects):
        if o.type != 'MESH':
            bpy.data.objects.remove(o)
    bpy.ops.object.select_all(action='SELECT')
    path = os.path.join(OUT, key + '.glb')
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True,
                              export_apply=True, export_yup=True, export_animations=False)
    print(f'[procedural] wrote {path}')


# ---------------------------------------------------------------- palette (linear RGB)

BRASS = dict(rgb=(0.62, 0.42, 0.12), metallic=0.6, rough=0.35)
IRON = dict(rgb=(0.20, 0.20, 0.22), metallic=0.5, rough=0.5)
BLACK = dict(rgb=(0.02, 0.02, 0.025), rough=0.5)
WHITE = dict(rgb=(0.80, 0.80, 0.78), rough=0.5)


# ---------------------------------------------------------------- builders

def build_sun():
    core = mat('SunCore', (1.0, 0.62, 0.08), rough=0.6, emit=(1.0, 0.55, 0.05), strength=1.5)
    ray = mat('SunRay', (1.0, 0.32, 0.03), rough=0.6, emit=(1.0, 0.30, 0.02), strength=1.2)
    smooth(sphere(core, 0.5, sub=3))
    # Rays along the 12 vertices (long) and 20 face centres (short) of an icosahedron,
    # turned so no ray points straight down at the plinth.
    ico = bmesh.new()
    bmesh.ops.create_icosphere(ico, subdivisions=0, radius=1.0)
    ico.faces.ensure_lookup_table()
    turn = Matrix.Rotation(math.radians(18), 3, 'X') @ Matrix.Rotation(math.radians(10), 3, 'Y')
    dirs = [(turn @ v.co.normalized(), 0.34) for v in ico.verts]
    dirs += [(turn @ f.calc_center_median().normalized(), 0.22) for f in ico.faces]
    ico.free()
    for d, length in dirs:
        c = cyl(ray, 0.11, length, loc=d * (0.47 + length / 2), verts=8, r2=0.0)
        c.rotation_mode = 'QUATERNION'
        c.rotation_quaternion = d.to_track_quat('Z', 'Y')


def build_lightbulb():
    glass = mat('BulbGlass', (1.0, 0.88, 0.55), rough=0.15, emit=(1.0, 0.78, 0.35), strength=1.2)
    metal = mat('BulbBase', (0.55, 0.55, 0.57), metallic=0.6, rough=0.35)
    black = mat('BulbTip', **BLACK)
    # glass: neck to sphere-ish top
    prof = [(0.0, 0.30)]
    prof += [(0.15, 0.30), (0.16, 0.36), (0.20, 0.46)]
    for i in range(0, 13):
        a = math.radians(-60 + i * 12.5)
        prof.append((0.32 * math.cos(a), 0.70 + 0.32 * math.sin(a)))
    prof.append((0.0, 1.02))
    smooth(lathe('glass', prof, [glass], segs=24))
    # screw base: ridged
    base = [(0.0, 0.0), (0.06, 0.0), (0.10, 0.04)]
    z = 0.06
    for i in range(5):
        base += [(0.15, z), (0.165, z + 0.022), (0.15, z + 0.044)]
        z += 0.044
    base += [(0.15, 0.31), (0.0, 0.31)]
    bands = [1, 1] + [0] * (len(base) - 3)
    lathe('base', base, [metal, black], segs=20, band_mat=bands)


def build_megaphone():
    red = mat('MegaRed', (0.70, 0.04, 0.03), rough=0.45)
    white = mat('MegaWhite', **WHITE)
    black = mat('MegaBlack', **BLACK)
    # closed shell: outer surface out, inner surface back
    outer = [(0.0, -0.02), (0.07, -0.02), (0.075, 0.08), (0.10, 0.25), (0.16, 0.45), (0.27, 0.62), (0.29, 0.64)]
    inner = [(0.26, 0.64), (0.245, 0.62), (0.14, 0.45), (0.08, 0.25), (0.05, 0.12), (0.0, 0.12)]
    bands = [2, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0]
    o = lathe('horn', outer + inner, [red, white, black], segs=24, band_mat=bands)
    o.rotation_euler = (0, math.radians(90), 0)   # horn axis along +x
    o.location = (0, 0, 0.36)
    cyl(black, 0.055, 0.10, loc=(-0.06, 0, 0.36), rot=(0, math.radians(90), 0), verts=16)   # mouthpiece
    cube(black, loc=(0.16, 0, 0.17), size=(0.07, 0.06, 0.24), rot=(0, math.radians(-12), 0))  # grip
    cube(red, loc=(0.25, 0, 0.215), size=(0.04, 0.05, 0.14), rot=(0, math.radians(-12), 0))
    turn_all(-25)


def build_microscope():
    body = mat('ScopeBody', (0.82, 0.82, 0.80), rough=0.4)
    dark = mat('ScopeDark', (0.05, 0.05, 0.06), rough=0.45)
    metal = mat('ScopeMetal', (0.45, 0.45, 0.48), metallic=0.6, rough=0.3)
    # Built with the user at -y and the arm at +y, then turned to show its side.
    cube(body, loc=(0, 0, 0.03), size=(0.34, 0.46, 0.06))                        # base
    cube(body, loc=(0, 0.14, 0.16), size=(0.10, 0.10, 0.22))                      # pillar
    cube(body, loc=(0, 0.10, 0.42), size=(0.09, 0.08, 0.36), rot=(math.radians(20), 0, 0))  # arm
    cube(dark, loc=(0, -0.02, 0.27), size=(0.26, 0.24, 0.025))                    # stage
    cube(body, loc=(0, 0.08, 0.255), size=(0.10, 0.10, 0.03))
    cube(metal, loc=(0.07, -0.05, 0.287), size=(0.03, 0.10, 0.008))               # clips
    cube(metal, loc=(-0.07, -0.05, 0.287), size=(0.03, 0.10, 0.008))
    cyl(dark, 0.035, 0.08, loc=(0, -0.02, 0.10), verts=16)                         # lamp
    # body tube leaning toward the user; eyepiece on top
    tilt = math.radians(30)
    d = Vector((0, -math.sin(tilt), math.cos(tilt)))
    centre = Vector((0, 0.03, 0.60))
    cyl(body, 0.045, 0.30, loc=centre, rot=(tilt, 0, 0), verts=16)
    cyl(dark, 0.032, 0.10, loc=centre + d * 0.19, rot=(tilt, 0, 0), verts=16)
    cyl(metal, 0.06, 0.04, loc=(0, -0.02, 0.45), verts=16)                        # nosepiece
    for i, dx in enumerate((-0.035, 0.0, 0.035)):
        cyl(metal if i != 1 else dark, 0.014, 0.08 - 0.015 * abs(i - 1), loc=(dx, -0.02, 0.40), verts=10)
    for x, r in ((0.075, 0.05), (-0.075, 0.05), (0.10, 0.03)):                    # focus knobs
        cyl(dark, r, 0.03, loc=(x, 0.14, 0.24), rot=(0, math.radians(90), 0), verts=16)
    turn_all(-70)


def build_scales():
    brass = mat('Brass', **BRASS)
    dark = mat('ScaleWood', (0.12, 0.05, 0.02), rough=0.6)
    # base: wooden plinth + brass foot
    cyl(dark, 0.20, 0.06, loc=(0, 0, 0.03), verts=24)
    lathe('foot', [(0.0, 0.06), (0.14, 0.06), (0.12, 0.09), (0.05, 0.12), (0.035, 0.16), (0.0, 0.16)],
          [brass], segs=20)
    cyl(brass, 0.022, 0.62, loc=(0, 0, 0.46), verts=12)
    sphere(brass, 0.045, loc=(0, 0, 0.80), sub=2)
    # beam with a slight tilt, pointer
    tilt = math.radians(6)
    cube(brass, loc=(0, 0, 0.74), size=(0.78, 0.025, 0.03), rot=(0, tilt, 0))
    cube(brass, loc=(0, -0.02, 0.68), size=(0.012, 0.01, 0.12))
    for side in (-1, 1):
        end = Vector((side * 0.38 * math.cos(tilt), 0, 0.74 - side * 0.38 * math.sin(tilt)))
        sphere(brass, 0.022, loc=end, sub=1)
        pan_z = end.z - 0.36
        # three cords from beam end to the pan rim
        for k in range(3):
            a = math.radians(90 + 120 * k)
            rim = Vector((end.x + 0.13 * math.cos(a), 0.13 * math.sin(a), pan_z + 0.04))
            mid = (end + rim) / 2
            v = rim - end
            c = cyl(brass, 0.004, v.length, loc=mid, verts=6)
            c.rotation_mode = 'QUATERNION'
            c.rotation_quaternion = v.to_track_quat('Z', 'Y')
        lathe('pan', [(0.0, pan_z), (0.10, pan_z + 0.005), (0.14, pan_z + 0.04), (0.13, pan_z + 0.045),
                      (0.09, pan_z + 0.02), (0.0, pan_z + 0.018)], [brass], segs=24,
              loc=(end.x, 0, 0))


def build_rope_knot():
    rope = mat('Rope', (0.50, 0.33, 0.13), rough=0.8)
    n = 150
    pts, tilts = [], []
    for i in range(n):
        t = 2 * math.pi * i / n
        x = math.sin(t) + 2 * math.sin(2 * t)
        y = math.cos(t) - 2 * math.cos(2 * t)
        z = -math.sin(3 * t)
        pts.append((x * 0.12, y * 0.12, z * 0.12))
        tilts.append(t * 9)          # twists the three strands
    prof = []
    for i in range(12):
        a = 2 * math.pi * i / 12
        r = 0.075 * (1 + 0.16 * math.cos(3 * a))
        prof.append((r * math.cos(a), r * math.sin(a)))
    o = curve_tube('knot', pts, rope, profile=prof, tilts=tilts, cyclic=True)
    o.rotation_euler = (math.radians(90), 0, 0)   # stand the knot up, facing the viewer
    smooth(o)


def build_domino_row():
    ivory = mat('Domino', (0.80, 0.78, 0.70), rough=0.35)
    pip = mat('Pip', **BLACK)
    w, h, d = 0.10, 0.20, 0.03
    spacing = 0.12
    angles = [62, 48, 34, 20, 8, 0, 0]
    pips_sets = [(1, 3), (2, 5), (6, 4), (3, 3), (5, 1), (4, 2), (6, 6)]
    layouts = {
        1: [(0, 0)], 2: [(-1, 1), (1, -1)], 3: [(-1, 1), (0, 0), (1, -1)],
        4: [(-1, 1), (1, 1), (-1, -1), (1, -1)], 5: [(-1, 1), (1, 1), (0, 0), (-1, -1), (1, -1)],
        6: [(-1, 1), (1, 1), (-1, 0), (1, 0), (-1, -1), (1, -1)],
    }
    for i, ang in enumerate(angles):
        parts = [cube(ivory, loc=(0, 0, h / 2), size=(d, w, h)),
                 cube(pip, loc=(-d / 2 - 0.001, 0, h / 2), size=(0.004, w * 0.8, 0.006))]
        for half, n in enumerate(pips_sets[i]):
            cz = h * (0.75 if half == 0 else 0.25)
            for (px, pz) in layouts[n]:
                parts.append(cyl(pip, 0.0085, 0.006, loc=(-d / 2, px * 0.026, cz + pz * 0.026),
                                 rot=(0, math.radians(90), 0), verts=8))
        bpy.context.view_layer.update()
        # tip the domino about its bottom edge on the +x side, so it falls toward +x
        piv = Matrix.Translation((d / 2, 0, 0)) @ Matrix.Rotation(math.radians(ang), 4, 'Y') @ \
            Matrix.Translation((-d / 2, 0, 0))
        place = Matrix.Translation((i * spacing, 0, 0))
        for p in parts:
            p.matrix_world = place @ piv @ p.matrix_world
    turn_all(35)   # three-quarter view so the pips (on the -x faces) show


def _newspaper_image(name, front=True, size=512):
    import numpy as np
    img = bpy.data.images.new(name, size, size, alpha=False)
    paper = np.array([0.90, 0.88, 0.80, 1.0])
    ink = np.array([0.08, 0.08, 0.09, 1.0])
    grey = np.array([0.45, 0.45, 0.45, 1.0])
    px = np.tile(paper, (size, size, 1)).astype(np.float32)   # [row (bottom-up), col, rgba]
    rnd = random.Random(7 if front else 11)

    def rect(x0, y0, x1, y1, c):       # in 0..1, y from top
        r0, r1 = int((1 - y1) * size), int((1 - y0) * size)
        c0, c1 = int(x0 * size), int(x1 * size)
        px[r0:r1, c0:c1] = c

    m = 0.05
    if front:
        rect(m, 0.04, 1 - m, 0.15, ink)                 # masthead
        rect(0.30, 0.075, 0.70, 0.115, paper)           # masthead lettering gap
        for k in range(5):
            rect(0.32 + k * 0.077, 0.08, 0.37 + k * 0.077, 0.11, ink)
        rect(m, 0.17, 1 - m, 0.175, ink)
        rect(m, 0.20, 0.90, 0.26, ink)                  # headline
        rect(m, 0.29, 0.52, 0.58, grey)                 # photo
        top_cols = 0.29
    else:
        rect(m, 0.05, 0.6, 0.09, ink)
        top_cols = 0.12
    cols = [(m, 0.52) if front else (m, 0.32), (0.56, 1 - m)] if front else [(m, 0.32), (0.36, 0.64), (0.68, 1 - m)]
    for ci, (x0, x1) in enumerate(cols):
        y = (0.61 if (front and ci == 0) else top_cols)
        while y < 0.95:
            if rnd.random() < 0.12:
                rect(x0, y, x1, y + 0.022, ink)          # sub-headline
                y += 0.04
                continue
            end = x1 - (rnd.random() * 0.12 * (x1 - x0) if rnd.random() < 0.25 else 0)
            rect(x0, y, end, y + 0.008, grey)
            y += 0.02
    img.pixels.foreach_set(px.ravel())
    img.pack()
    return img


def _image_mat(name, img):
    m = bpy.data.materials.new(name)
    try:
        m.use_nodes = True
    except Exception:
        pass
    nt = m.node_tree
    b = nt.nodes.get('Principled BSDF')
    b.inputs['Roughness'].default_value = 0.8
    t = nt.nodes.new('ShaderNodeTexImage')
    t.image = img
    nt.links.new(t.outputs['Color'], b.inputs['Base Color'])
    return m


def build_newspaper():
    front = _image_mat('NewsFront', _newspaper_image('news_front', True))
    back = _image_mat('NewsBack', _newspaper_image('news_back', False))
    edge = mat('NewsEdge', (0.85, 0.83, 0.75), rough=0.8)
    W, H, T = 0.38, 0.30, 0.006       # a folded half-page; the paper stands as a tent
    half = math.radians(12)
    top = H * math.cos(half)
    for side, m in ((-1, front), (1, back)):
        bm = bmesh.new()
        bmesh.ops.create_cube(bm, size=1.0)
        bmesh.ops.scale(bm, vec=(W, T, H), verts=bm.verts)
        # hinge line at the top inner edge: slab spans z in [-H, 0], y outward from 0
        bmesh.ops.translate(bm, vec=(0, side * T / 2, -H / 2), verts=bm.verts)
        me = bpy.data.meshes.new('page')
        bm.to_mesh(me)
        bm.free()
        o = bpy.data.objects.new('page', me)
        bpy.context.collection.objects.link(o)
        me.materials.append(edge)
        me.materials.append(m)
        uvl = me.uv_layers.new(name='UVMap')
        for p in me.polygons:
            outer = p.normal.y * side > 0.9
            p.material_index = 1 if outer else 0
            for li in p.loop_indices:
                v = me.vertices[me.loops[li].vertex_index].co
                u = (v.x + W / 2) / W if side < 0 else (W / 2 - v.x) / W
                uvl.data[li].uv = (u, (v.z + H) / H) if outer else (0.02, 0.02)
        o.rotation_euler = (side * half, 0, 0)    # bottom edge swings outward
        o.location = (0, 0, top)
    cyl(edge, 0.006, W, loc=(0, 0, top), rot=(0, math.radians(90), 0), verts=8)   # folded spine


def build_factory():
    brick = mat('Brick', (0.42, 0.11, 0.06), rough=0.8)
    trim = mat('Trim', (0.55, 0.50, 0.45), rough=0.7)
    roof = mat('Roof', (0.14, 0.14, 0.16), rough=0.6)
    glass = mat('Window', (0.16, 0.30, 0.45), rough=0.2)
    door = mat('Door', (0.18, 0.09, 0.04), rough=0.6)
    smoke = mat('Smoke', (0.62, 0.62, 0.64), rough=0.9)
    L, D, Hh = 0.90, 0.50, 0.32
    cube(brick, loc=(0, 0, Hh / 2), size=(L, D, Hh))
    cube(trim, loc=(0, 0, Hh + 0.01), size=(L + 0.02, D + 0.02, 0.02))
    # saw-tooth roof: 3 prisms
    n = 3
    for i in range(n):
        x0 = -L / 2 + i * L / n
        bm = bmesh.new()
        w = L / n
        a = [bm.verts.new((x0, y, Hh + 0.02)) for y in (-D / 2, D / 2)]
        b = [bm.verts.new((x0 + w, y, Hh + 0.02)) for y in (-D / 2, D / 2)]
        c = [bm.verts.new((x0 + w, y, Hh + 0.02 + 0.14)) for y in (-D / 2, D / 2)]
        bm.faces.new((a[0], b[0], c[0]))
        bm.faces.new((a[1], c[1], b[1]))
        bm.faces.new((a[0], a[1], b[1], b[0]))
        bm.faces.new((b[0], b[1], c[1], c[0]))
        bm.faces.new((a[0], c[0], c[1], a[1]))
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        me = bpy.data.meshes.new('roof')
        bm.to_mesh(me)
        bm.free()
        o = bpy.data.objects.new('roof', me)
        bpy.context.collection.objects.link(o)
        me.materials.append(roof)
        # glass strip on the vertical face of each tooth
        cube(glass, loc=(x0 + w + 0.004, 0, Hh + 0.02 + 0.07), size=(0.006, D * 0.8, 0.09))
    # windows and door on the front (-y)
    for i in range(6):
        x = -L / 2 + 0.09 + i * (L - 0.18) / 5
        if i == 2:
            cube(door, loc=(x, -D / 2 - 0.004, 0.08), size=(0.10, 0.01, 0.16))
            continue
        cube(glass, loc=(x, -D / 2 - 0.004, 0.18), size=(0.07, 0.01, 0.10))
        cube(trim, loc=(x, -D / 2 - 0.006, 0.125), size=(0.09, 0.012, 0.015))
    # chimneys with smoke
    for x, h in ((0.32, 0.78), (0.14, 0.62)):
        lathe('chimney', [(0.0, Hh), (0.065, Hh), (0.05, h), (0.06, h + 0.01), (0.06, h + 0.04),
                          (0.045, h + 0.04), (0.0, h + 0.02)], [brick, trim], segs=14,
              band_mat=[0, 0, 1, 1, 1, 1], loc=(x, 0.10, 0))
    for (x, z, r) in ((0.33, 0.92, 0.075), (0.40, 1.02, 0.095), (0.50, 1.10, 0.11)):
        smooth(sphere(smoke, r, loc=(x, 0.10, z), sub=2))


def build_brain():
    pink = mat('Brain', (0.78, 0.36, 0.40), rough=0.55)
    stem = mat('BrainStem', (0.68, 0.30, 0.33), rough=0.6)
    tex = bpy.data.textures.new('gyri', 'MARBLE')
    tex.marble_type = 'SHARPER'
    tex.noise_basis_2 = 'SIN'
    tex.noise_scale = 0.09
    tex.turbulence = 9.0
    tex.noise_depth = 3
    for side in (-1, 1):
        o = sphere(pink, 1.0, sub=5, scale=(0.30, 0.50, 0.38))
        o.location = (side * 0.155, 0.0, 0.40)
        # flatten the inner side a little so the two halves meet at a fissure
        bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
        for v in o.data.vertices:
            if v.co.x * side < 0:
                v.co.x *= 0.55
            if v.co.z < -0.15:
                v.co.z = -0.15 + (v.co.z + 0.15) * 0.5   # flatter base
        d = o.modifiers.new('gyri', 'DISPLACE')
        d.texture = tex
        d.strength = 0.035
        d.mid_level = 0.5
        d.texture_coords = 'LOCAL'
        smooth(o)
    # cerebellum and stem at the back-bottom (+y back, viewer at -y; seen from the side)
    c = sphere(pink, 1.0, sub=3, scale=(0.24, 0.13, 0.11), loc=(0, 0.33, 0.15))
    smooth(c)
    d = c.modifiers.new('folds', 'DISPLACE')
    t2 = bpy.data.textures.new('folds', 'WOOD')
    t2.wood_type = 'RINGNOISE'
    t2.noise_scale = 0.05
    d.texture = t2
    d.strength = 0.015
    s = cyl(stem, 0.06, 0.22, loc=(0, 0.20, 0.08), rot=(math.radians(-25), 0, 0), verts=12)
    smooth(s)
    turn_all(-90)   # the viewer sees the side of the brain (long axis along x)


def build_chain():
    iron = mat('Iron', (0.30, 0.30, 0.32), metallic=0.6, rough=0.4)
    n = 5
    pitch = 0.20
    for i in range(n):
        x = (i - (n - 1) / 2) * pitch
        rot = (math.radians(90), 0, 0) if i % 2 == 0 else (0, 0, 0)
        o = torus(iron, 0.10, 0.03, loc=(x, 0, 0.13), seg=24, mseg=8)
        o.scale = (1.45, 1.0, 1.0)
        o.rotation_euler = rot
        smooth(o)


def build_hourglass():
    wood = mat('HourWood', (0.30, 0.13, 0.04), rough=0.6)
    glass = mat('HourGlass', (0.62, 0.80, 0.88), rough=0.1)
    sand = mat('Sand', (0.78, 0.55, 0.22), rough=0.8)
    cyl(wood, 0.22, 0.05, loc=(0, 0, 0.025), verts=24)
    cyl(wood, 0.22, 0.05, loc=(0, 0, 0.625), verts=24)
    for k in range(3):
        a = math.radians(90 + 120 * k)
        cyl(wood, 0.018, 0.55, loc=(0.18 * math.cos(a), 0.18 * math.sin(a), 0.325), verts=8)
    prof = [(0.0, 0.05), (0.10, 0.05), (0.14, 0.09), (0.15, 0.14), (0.13, 0.22), (0.07, 0.29), (0.025, 0.325),
            (0.07, 0.36), (0.13, 0.43), (0.15, 0.51), (0.14, 0.56), (0.10, 0.60), (0.0, 0.60)]
    # bottom bulb holds a pile of sand, top bulb a little left
    bands = [2, 2, 2, 1, 1, 1, 1, 2, 1, 1, 1, 1]
    smooth(lathe('glass', prof, [wood, glass, sand], segs=24, band_mat=bands))


def build_magnet():
    red = mat('MagnetRed', (0.70, 0.03, 0.03), rough=0.4)
    steel = mat('MagnetTip', (0.75, 0.75, 0.78), metallic=0.6, rough=0.3)
    R = 0.20
    pts = [(R, 0, 0.50), (R, 0, 0.30)]
    for i in range(1, 24):                      # lower half circle
        a = -math.pi * i / 24
        pts.append((R * math.cos(a), 0, 0.30 + R * math.sin(a)))
    pts += [(-R, 0, 0.30), (-R, 0, 0.50)]
    sq = [(-0.06, -0.06), (0.06, -0.06), (0.06, 0.06), (-0.06, 0.06)]
    curve_tube('magnet', pts, red, profile=sq)
    for x in (R, -R):
        cube(steel, loc=(x, 0, 0.56), size=(0.125, 0.125, 0.12))
    turn_all(-20)


def build_atom():
    proton = mat('Proton', (0.75, 0.08, 0.06), rough=0.4)
    neutron = mat('Neutron', (0.10, 0.25, 0.70), rough=0.4)
    ring = mat('Orbit', (0.75, 0.75, 0.78), metallic=0.4, rough=0.3)
    electron = mat('Electron', (0.10, 0.70, 0.95), rough=0.3, emit=(0.05, 0.6, 1.0), strength=1.0)
    rnd = random.Random(3)
    for i in range(10):
        v = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-1, 1))).normalized() * 0.07
        smooth(sphere(proton if i % 2 else neutron, 0.065, loc=v + Vector((0, 0, 0.5)), sub=2))
    for k, rz in enumerate((0, 60, -60)):
        r = torus(ring, 0.42, 0.012, loc=(0, 0, 0.5), seg=48, mseg=6)
        r.scale = (1.0, 0.40, 1.0)
        r.rotation_euler = (math.radians(75), 0, math.radians(rz))
        bpy.context.view_layer.update()
        a = math.radians(40 + 120 * k)
        p = r.matrix_world @ Vector((0.42 * math.cos(a), 0.42 * math.sin(a), 0))
        smooth(sphere(electron, 0.045, loc=p, sub=2))


def build_dna():
    blue = mat('DnaBlue', (0.08, 0.25, 0.75), rough=0.4)
    orange = mat('DnaOrange', (0.85, 0.35, 0.05), rough=0.4)
    rung_cols = [mat('BaseA', (0.10, 0.60, 0.20)), mat('BaseT', (0.85, 0.75, 0.10)),
                 mat('BaseG', (0.70, 0.10, 0.12)), mat('BaseC', (0.45, 0.20, 0.65))]
    H, R, turns = 1.0, 0.20, 1.6
    n = 90
    for strand, m in ((0, blue), (math.pi, orange)):
        pts = []
        for i in range(n + 1):
            t = i / n
            a = 2 * math.pi * turns * t + strand
            pts.append((R * math.cos(a), R * math.sin(a), 0.05 + H * t))
        smooth(curve_tube('strand', pts, m, radius=0.035, res=3))
    rungs = 14
    for i in range(rungs):
        t = (i + 0.5) / rungs
        a = 2 * math.pi * turns * t
        p1 = Vector((R * math.cos(a), R * math.sin(a), 0.05 + H * t))
        p2 = Vector((-p1.x, -p1.y, p1.z))
        mid = (p1 + p2) / 2
        for half, (pa, pb) in enumerate(((p1, mid), (mid, p2))):
            v = pb - pa
            c = cyl(rung_cols[(i + half * 2) % 4], 0.018, v.length, loc=(pa + pb) / 2, verts=8)
            c.rotation_mode = 'QUATERNION'
            c.rotation_quaternion = v.to_track_quat('Z', 'Y')


BUILDERS = {
    'sun': build_sun, 'lightbulb': build_lightbulb, 'megaphone': build_megaphone,
    'microscope': build_microscope, 'scales': build_scales, 'rope-knot': build_rope_knot,
    'domino-row': build_domino_row, 'newspaper': build_newspaper, 'factory': build_factory,
    'brain': build_brain, 'chain': build_chain, 'hourglass': build_hourglass, 'magnet': build_magnet,
    'atom': build_atom, 'dna': build_dna,
}


def main(keys):
    for k in keys or BUILDERS:
        reset()
        _mats.clear()
        BUILDERS[k]()
        export(k)


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    main(argv)
