"""Render a contact sheet of every cleaned model in art/models/ for review.

    blender -b --factory-startup -P art/scripts/contact_sheet.py -- [output.png] [--keys k1,k2]

Palace keys (used by design/samples) come first, then the rest of the library;
keys with no model yet get an empty cell marked "missing". Each model stands on a
small disc, front facing the camera, the way it faces the player in the hall.
"""
import glob
import json
import math
import os
import sys

import bpy
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
ART = os.path.normpath(os.path.join(HERE, '..'))
ROOT = os.path.normpath(os.path.join(ART, '..'))


def palace_keys():
    keys = []
    for f in sorted(glob.glob(os.path.join(ROOT, 'design', 'samples', '*.json'))):
        for idea in json.load(open(f))['ideas']:
            k = idea['object']['libraryKey']
            if k and k != 'none' and k not in keys:
                keys.append(k)
    return sorted(keys)


def material(name, rgb, emit=None, strength=1.0, rough=0.6):
    m = bpy.data.materials.new(name)
    try:
        m.use_nodes = True
    except Exception:
        pass
    b = m.node_tree.nodes.get('Principled BSDF')
    b.inputs['Base Color'].default_value = (*rgb, 1)
    b.inputs['Roughness'].default_value = rough
    if emit:
        b.inputs['Emission Color'].default_value = (*emit, 1)
        b.inputs['Emission Strength'].default_value = strength
    return m


def label(text, loc, size, m, cam_rot):
    cu = bpy.data.curves.new('label', 'FONT')
    cu.body = text
    cu.size = size
    cu.align_x = 'CENTER'
    cu.align_y = 'TOP'
    o = bpy.data.objects.new('label', cu)
    bpy.context.collection.objects.link(o)
    o.location = loc
    o.rotation_euler = cam_rot
    o.data.materials.append(m)
    return o


def main(out, only=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    lib = list(json.load(open(os.path.join(ROOT, 'design', 'object-library.json')))['objects'])
    pal = palace_keys()
    order = pal + [k for k in lib if k not in pal]
    if only:
        order = [k for k in order if k in only]
    cols = 8 if len(order) > 12 else max(1, min(len(order), 6))
    rows = math.ceil(len(order) / cols)
    pitch_x, pitch_z = 1.55, 1.75
    tilt = math.radians(80)               # camera looks slightly down
    cam_rot = (tilt, 0, 0)

    disc_pal = material('DiscPalace', (0.30, 0.27, 0.22), rough=0.8)
    disc_other = material('DiscOther', (0.16, 0.18, 0.21), rough=0.8)
    text_m = material('Text', (0.9, 0.9, 0.9), emit=(0.9, 0.9, 0.9), strength=1.0)
    miss_m = material('Missing', (0.9, 0.3, 0.25), emit=(0.9, 0.3, 0.25), strength=1.0)

    for i, k in enumerate(order):
        c, r = i % cols, i // cols
        x, z = c * pitch_x, -r * pitch_z
        bpy.ops.mesh.primitive_cylinder_add(vertices=40, radius=0.62, depth=0.06, location=(x, 0, z - 0.03))
        d = bpy.context.view_layer.objects.active
        d.data.materials.append(disc_pal if k in pal else disc_other)
        path = os.path.join(ART, 'models', k + '.glb')
        if os.path.exists(path):
            before = set(bpy.data.objects)
            bpy.ops.import_scene.gltf(filepath=path)
            for o in set(bpy.data.objects) - before:
                if o.parent is None:
                    o.location = (x, 0, z)
            label(k, (x, -0.7, z - 0.12), 0.17, text_m, cam_rot)
        else:
            label(f'{k}\n(missing)', (x, -0.7, z + 0.45), 0.17, miss_m, cam_rot)

    # camera: orthographic, from the front, a little above
    w = (cols - 1) * pitch_x + 1.5
    h = (rows - 1) * pitch_z + 1.75
    cx, cz = (cols - 1) * pitch_x / 2, -(rows - 1) * pitch_z / 2 + 0.25
    cam_d = bpy.data.cameras.new('cam')
    cam_d.type = 'ORTHO'
    cam_d.ortho_scale = max(w, h * 1.0) * 1.02
    cam = bpy.data.objects.new('cam', cam_d)
    bpy.context.collection.objects.link(cam)
    fwd = Vector((0, math.sin(tilt), -math.cos(tilt)))
    cam.location = Vector((cx, 0, cz)) - fwd * 30
    cam.rotation_euler = cam_rot
    bpy.context.scene.camera = cam

    # lights: key from front-left-top, fill from the right, soft world
    for rot, energy in (((math.radians(50), 0, math.radians(-35)), 3.5), ((math.radians(70), 0, math.radians(60)), 1.2)):
        ld = bpy.data.lights.new('sun', 'SUN')
        ld.energy = energy
        ld.angle = math.radians(8)
        lo = bpy.data.objects.new('sun', ld)
        lo.rotation_euler = rot
        bpy.context.collection.objects.link(lo)
    world = bpy.data.worlds.new('w')
    bpy.context.scene.world = world
    try:
        world.use_nodes = True
    except Exception:
        pass
    world.node_tree.nodes['Background'].inputs['Color'].default_value = (0.32, 0.33, 0.36, 1)
    world.node_tree.nodes['Background'].inputs['Strength'].default_value = 0.9

    sc = bpy.context.scene
    sc.render.engine = 'BLENDER_EEVEE'
    sc.render.resolution_x = int(260 * cols)
    sc.render.resolution_y = int(260 * cols * h / w) if w > h else int(260 * rows * 1.1)
    if h > w:
        cam_d.sensor_fit = 'VERTICAL'
    sc.render.resolution_percentage = 100
    sc.view_settings.view_transform = 'Standard'
    sc.render.film_transparent = False
    try:
        sc.eevee.taa_render_samples = 32
    except Exception:
        pass
    sc.render.filepath = out
    bpy.ops.render.render(write_still=True)
    print(f'[contact] wrote {out} ({len(order)} cells)')


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    only = None
    if '--keys' in argv:
        i = argv.index('--keys')
        only = set(argv[i + 1].split(','))
        argv = argv[:i] + argv[i + 2:]
    main(argv[0] if argv else os.path.join(ART, 'contact-sheet.png'), only)
