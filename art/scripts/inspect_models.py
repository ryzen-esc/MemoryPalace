"""Print what is inside GLB files: objects, triangles, size, materials, textures.

Run headless (paths after `--`):
    blender -b --factory-startup -P art/scripts/inspect_models.py -- art/_downloads/polypizza/*.glb
"""
import sys

import bpy


def reset():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def tri_count(objs):
    dg = bpy.context.evaluated_depsgraph_get()
    total = 0
    for o in objs:
        if o.type != 'MESH':
            continue
        me = o.evaluated_get(dg).to_mesh()
        me.calc_loop_triangles()
        total += len(me.loop_triangles)
        o.evaluated_get(dg).to_mesh_clear()
    return total


def bbox(objs):
    from mathutils import Vector
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for o in objs:
        if o.type != 'MESH':
            continue
        for c in o.bound_box:
            w = o.matrix_world @ Vector(c)
            lo = Vector(map(min, lo, w))
            hi = Vector(map(max, hi, w))
    return lo, hi


def main(paths):
    for p in paths:
        reset()
        bpy.ops.import_scene.gltf(filepath=p)
        objs = list(bpy.context.scene.objects)
        meshes = [o for o in objs if o.type == 'MESH']
        lo, hi = bbox(meshes)
        size = hi - lo
        mats = {}
        for o in meshes:
            for s in o.material_slots:
                if s.material:
                    mats[s.material.name] = s.material
        imgs = [(i.name, tuple(i.size)) for i in bpy.data.images]
        anims = len(bpy.data.actions)
        print(f"== {p.split('/')[-1]}")
        print(f"   objects={len(objs)} meshes={len(meshes)} tris={tri_count(meshes)} "
              f"size=({size.x:.3f},{size.y:.3f},{size.z:.3f}) min_z={lo.z:.3f} actions={anims}")
        for name, m in mats.items():
            col = None
            if m.use_nodes:
                b = m.node_tree.nodes.get('Principled BSDF')
                if b:
                    v = b.inputs['Base Color'].default_value
                    col = tuple(round(x, 2) for x in v[:3])
                    linked = b.inputs['Base Color'].is_linked
                    col = f"{col}{' +tex' if linked else ''}"
            print(f"   mat {name}: {col}")
        for n, s in imgs:
            print(f"   img {n}: {s[0]}x{s[1]}")


if __name__ == '__main__':
    argv = sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else []
    main(argv)
