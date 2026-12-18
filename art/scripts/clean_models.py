"""Clean every library model into art/models/<key>.glb and write art/models/manifest.json.

Per model: flatten the hierarchy, drop animation, apply per-key fixes (orientation,
colours, extra parts), join into one mesh, apply transforms, decimate to the triangle
budget, cap textures at 1024 px, scale so the longest side is 1.0, put the pivot at
the bottom centre, and export a GLB (+Y up, front = +Z, which PalaceBuilder turns
toward the player).

    blender -b --factory-startup -P art/scripts/clean_models.py -- [keys...]

Reads art/sources.json for where each key comes from. Source files are only read
(as model data) by Blender's glTF importer; nothing in them is executed.
"""
import json
import math
import os
import sys

import bmesh
import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ART = os.path.normpath(os.path.join(HERE, '..'))
OUT = os.path.join(ART, 'models')
MAX_TRIS = 5000
MAX_TEX = 1024


# ---------------------------------------------------------------- helpers

def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def meshes():
    return [o for o in bpy.context.scene.objects if o.type == 'MESH']


def flatten():
    """World-space meshes only, no parents, empties or animation."""
    bpy.context.view_layer.update()
    for o in list(bpy.context.scene.objects):
        o.animation_data_clear()
        if o.type == 'MESH':
            mw = o.matrix_world.copy()
            o.parent = None
            o.matrix_world = mw
    for o in list(bpy.context.scene.objects):
        if o.type != 'MESH':
            bpy.data.objects.remove(o)
    for o in meshes():
        if o.data.shape_keys:
            o.shape_key_clear()
        for m in list(o.modifiers):
            o.modifiers.remove(m)


def join_all(name):
    objs = meshes()
    for o in objs:
        if o.data.users > 1:             # instanced meshes: make them real before joining
            o.data = o.data.copy()
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = bpy.context.view_layer.objects.active
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    o.name = name
    o.data.name = name
    return o


def tris(o):
    me = o.data
    me.calc_loop_triangles()
    return len(me.loop_triangles)


def apply_mod(o, m):
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.modifier_apply(modifier=m.name)


def decimate(o, budget=MAX_TRIS):
    t = tris(o)
    if t <= budget:
        return t, None
    # First merge flat areas (keeps hard-surface shapes clean), then collapse if still over.
    m = o.modifiers.new('planar', 'DECIMATE')
    m.decimate_type = 'DISSOLVE'
    m.angle_limit = math.radians(1.0)
    m.delimit = {'MATERIAL', 'UV'}
    apply_mod(o, m)
    t = tris(o)
    how = 'planar'
    tries = 0
    while t > budget and tries < 6:
        m = o.modifiers.new('collapse', 'DECIMATE')
        m.decimate_type = 'COLLAPSE'
        m.ratio = max(0.05, (budget * 0.97) / t)
        m.use_collapse_triangulate = True
        apply_mod(o, m)
        t = tris(o)
        how = 'planar+collapse'
        tries += 1
    return t, how


def drop_loose(o):
    """Remove vertices and edges that belong to no face (the GLB exporter drops them,
    so they would skew the bounds used for scaling)."""
    bm = bmesh.new()
    bm.from_mesh(o.data)
    loose_e = [e for e in bm.edges if not e.link_faces]
    bmesh.ops.delete(bm, geom=loose_e, context='EDGES')
    loose_v = [v for v in bm.verts if not v.link_faces]
    bmesh.ops.delete(bm, geom=loose_v, context='VERTS')
    bm.to_mesh(o.data)
    bm.free()


def drop_unused_materials(o):
    used = {p.material_index for p in o.data.polygons}
    for i in reversed(range(len(o.material_slots))):
        if i not in used:
            o.active_material_index = i
            bpy.context.view_layer.objects.active = o
            bpy.ops.object.material_slot_remove()


def cap_textures():
    out = []
    for img in bpy.data.images:
        if img.size[0] == 0:
            continue
        w, h = img.size
        if max(w, h) > MAX_TEX:
            s = MAX_TEX / max(w, h)
            img.scale(max(1, int(w * s)), max(1, int(h * s)))
        out.append((img.name, img.size[0], img.size[1]))
    return out


def principled(m):
    if not m or not m.node_tree:
        return None
    for n in m.node_tree.nodes:
        if n.type == 'BSDF_PRINCIPLED':
            return n
    return None


def set_color(name_or_mat, rgb, metallic=None, rough=None):
    m = bpy.data.materials.get(name_or_mat) if isinstance(name_or_mat, str) else name_or_mat
    b = principled(m)
    if not b:
        print(f'   ! no material {name_or_mat}')
        return
    b.inputs['Base Color'].default_value = (*rgb, 1.0)
    if metallic is not None:
        b.inputs['Metallic'].default_value = metallic
    if rough is not None:
        b.inputs['Roughness'].default_value = rough


def tame_materials():
    """Fully metallic or mirror-smooth materials render near-black in Unity without
    reflection probes; keep every material in a range that reads under plain lights."""
    notes = []
    for m in bpy.data.materials:
        b = principled(m)
        if not b:
            continue
        met = b.inputs['Metallic'].default_value
        rough = b.inputs['Roughness'].default_value
        if met > 0.6:
            b.inputs['Metallic'].default_value = 0.6
            notes.append(f'{m.name} metallic {met:.2f}->0.6')
        if rough < 0.25:
            b.inputs['Roughness'].default_value = 0.25
            notes.append(f'{m.name} roughness {rough:.2f}->0.25')
    return notes


def rotate_all(rx=0, ry=0, rz=0):
    """Rotate the whole model (degrees, applied X then Y then Z) about the origin."""
    bpy.context.view_layer.update()
    R = (Matrix.Rotation(math.radians(rz), 4, 'Z') @ Matrix.Rotation(math.radians(ry), 4, 'Y') @
         Matrix.Rotation(math.radians(rx), 4, 'X'))
    for o in meshes():
        o.matrix_world = R @ o.matrix_world


def bounds(o):
    vs = [o.matrix_world @ v.co for v in o.data.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    return lo, hi


def normalise(o):
    lo, hi = bounds(o)
    size = hi - lo
    s = 1.0 / max(size)
    centre = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, lo.z))
    o.data.transform(Matrix.Scale(s, 4) @ Matrix.Translation(-centre))
    o.matrix_world = Matrix.Identity(4)
    lo, hi = bounds(o)
    return hi - lo


def add_part(kind, mat_name, rgb, **kw):
    """Small extra parts for fixes (e.g. a fuse). Returns the new object."""
    m = bpy.data.materials.get(mat_name)
    if m is None:
        m = bpy.data.materials.new(mat_name)
        try:
            m.use_nodes = True
        except Exception:
            pass
        b = principled(m)
        b.inputs['Base Color'].default_value = (*rgb, 1.0)
        b.inputs['Roughness'].default_value = kw.pop('rough', 0.6)
        if 'emit' in kw:
            b.inputs['Emission Color'].default_value = (*kw.pop('emit'), 1.0)
            b.inputs['Emission Strength'].default_value = kw.pop('strength', 1.0)
    if kind == 'curve':
        pts, r = kw['pts'], kw['radius']
        cu = bpy.data.curves.new('part', 'CURVE')
        cu.dimensions = '3D'
        sp = cu.splines.new('NURBS')
        sp.points.add(len(pts) - 1)
        for i, p in enumerate(pts):
            sp.points[i].co = (*p, 1.0)
        sp.use_endpoint_u = True
        sp.order_u = 3
        cu.bevel_depth = r
        cu.bevel_resolution = 3
        cu.resolution_u = 6
        cu.use_fill_caps = True
        c = bpy.data.objects.new('part', cu)
        bpy.context.collection.objects.link(c)
        dg = bpy.context.evaluated_depsgraph_get()
        me = bpy.data.meshes.new_from_object(c.evaluated_get(dg))
        bpy.data.objects.remove(c)
        o = bpy.data.objects.new('part', me)
        bpy.context.collection.objects.link(o)
    elif kind == 'ico':
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=kw.get('sub', 1), radius=kw['radius'],
                                              location=kw['loc'])
        o = bpy.context.view_layer.objects.active
    o.data.materials.clear()
    o.data.materials.append(m)
    return o


# ---------------------------------------------------------------- per-key fixes
# Each runs after import + flatten, before joining. Rotations put the model's
# readable side toward -Y (glTF +Z, the player).

def fix_key(src):
    rotate_all(rx=90)                    # was lying flat: stand it up, face toward the player


def fix_flask(src):
    set_color('Glass', (0.10, 0.55, 0.18), metallic=0.0, rough=0.3)   # green liquid


def fix_lock(src):
    set_color('Grey', (0.20, 0.20, 0.22), metallic=0.5, rough=0.45)  # iron, not near-black
    set_color('Black', (0.05, 0.05, 0.055))


def fix_powder_keg(src):
    lo = Vector((1e9,) * 3)
    hi = Vector((-1e9,) * 3)
    for o in meshes():
        a, b = bounds(o)
        lo = Vector(map(min, lo, a))
        hi = Vector(map(max, hi, b))
    top = hi.z
    cx, cy = (lo.x + hi.x) / 2, (lo.y + hi.y) / 2
    r = (hi.x - lo.x) / 2
    # a fuse coming out of the lid, curling up and over the side, with a spark at its end
    pts = [(cx + 0.1 * r, cy, top - 0.02), (cx + 0.25 * r, cy, top + 0.25 * r), (cx + 0.55 * r, cy - 0.1 * r, top + 0.45 * r),
           (cx + 0.85 * r, cy - 0.2 * r, top + 0.35 * r), (cx + 1.0 * r, cy - 0.25 * r, top + 0.15 * r)]
    add_part('curve', 'Fuse', (0.06, 0.04, 0.03), pts=pts, radius=0.045 * r)
    end = Vector(pts[-1])
    add_part('ico', 'Spark', (1.0, 0.45, 0.03), radius=0.17 * r, loc=end, sub=1,
             emit=(1.0, 0.40, 0.02), strength=2.0)
    add_part('ico', 'SparkCore', (1.0, 0.95, 0.6), radius=0.10 * r, loc=end + Vector((0, -0.08 * r, 0)), sub=1,
             emit=(1.0, 0.9, 0.5), strength=2.0)


def fix_train(src):
    set_color('Grey', (0.10, 0.10, 0.11))
    rotate_all(rz=-30)                   # three-quarter view of the locomotive


def fix_book(src):
    rotate_all(rz=90)                    # was spine-on: show the front cover


def fix_seed(src):
    # The source is just two leaves: add the seed they sprout from, split open, with a stem.
    lo = Vector((1e9,) * 3)
    hi = Vector((-1e9,) * 3)
    for o in meshes():
        a, b = bounds(o)
        lo = Vector(map(min, lo, a))
        hi = Vector(map(max, hi, b))
    w = hi.x - lo.x
    cx, cy = (lo.x + hi.x) / 2, (lo.y + hi.y) / 2
    lift = 0.42 * w                      # raise the leaves onto a stem above the seed
    for o in meshes():
        o.location.z += lift
    seed = add_part('ico', 'Seed', (0.30, 0.14, 0.05), radius=0.18 * w, loc=(cx, cy, lo.z + 0.13 * w), sub=3,
                    rough=0.7)
    seed.scale = (1.0, 0.75, 0.72)
    for v in seed.data.polygons:
        v.use_smooth = True
    add_part('curve', 'Stem', (0.25, 0.40, 0.06), pts=[(cx, cy, lo.z + 0.2 * w), (cx + 0.02 * w, cy, lo.z + 0.32 * w),
                                                       (cx, cy, lo.z + lift + 0.03 * w)], radius=0.025 * w)


def fix_ship(src):
    rotate_all(rz=-90)                   # side-on: see the sails and hull


FIXES = {
    'key': fix_key, 'flask': fix_flask, 'lock': fix_lock, 'powder-keg': fix_powder_keg,
    'train': fix_train, 'ship': fix_ship, 'book': fix_book, 'seed': fix_seed,
}


# ---------------------------------------------------------------- main

def clean(key, info):
    reset()
    src = os.path.join(ART, info['file'])
    bpy.ops.import_scene.gltf(filepath=src)
    flatten()
    tris_in = sum(tris(o) for o in meshes())
    if key in FIXES:
        FIXES[key](src)
    o = join_all(key)
    drop_unused_materials(o)
    t, how = decimate(o)
    drop_loose(o)
    notes = tame_materials()
    texs = cap_textures()
    size = normalise(o)
    os.makedirs(OUT, exist_ok=True)
    path = os.path.join(OUT, key + '.glb')
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.ops.export_scene.gltf(filepath=path, export_format='GLB', use_selection=True, export_apply=True,
                              export_yup=True, export_animations=False)
    entry = {
        'file': key + '.glb',
        'triangles': t,
        'sourceTriangles': tris_in,
        # glTF / Unity axes: x = width, y = height, z = depth (front faces +z)
        'size': [round(size.x, 3), round(size.z, 3), round(size.y, 3)],
        'materials': len(o.material_slots),
        'textures': [{'name': n, 'width': w, 'height': h} for n, w, h in texs],
        'source': info['source'],
    }
    if how:
        entry['decimated'] = how
    if notes:
        entry['materialNotes'] = notes
    print(f'[clean] {key}: {tris_in} -> {t} tris, size {entry["size"]}, {len(texs)} tex {how or ""}')
    return entry


def main(keys):
    sources = json.load(open(os.path.join(ART, 'sources.json')))
    objs = sources['objects']
    man_path = os.path.join(OUT, 'manifest.json')
    manifest = {}
    if os.path.exists(man_path):
        manifest = json.load(open(man_path)).get('objects', {})
    for k in keys or objs:
        manifest[k] = clean(k, objs[k])
    lib_order = list(json.load(open(os.path.join(ART, '..', 'design', 'object-library.json')))['objects'])
    ordered = {k: manifest[k] for k in lib_order if k in manifest}
    out = {
        'note': 'Cleaned library models. Longest side 1.0, pivot at bottom centre, +Y up, front +Z. '
                'Triangles counted after cleaning. Sources and licences: art/CREDITS.md.',
        'maxTriangles': MAX_TRIS,
        'maxTexture': MAX_TEX,
        'missing': sorted(k for k in lib_order if k not in manifest),
        'objects': ordered,
    }
    with open(man_path, 'w') as f:
        json.dump(out, f, indent=2)
    print(f'[clean] manifest: {len(ordered)} objects, missing {out["missing"]}')


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    main(argv)
