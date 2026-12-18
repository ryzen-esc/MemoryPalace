"""Re-import each GLB and check the library rules: one mesh, <= 5000 triangles, longest side 1.0,
pivot at the bottom centre, textures <= 1024 px, no animation.

    blender -b --factory-startup -P art/scripts/verify_models.py -- art/models/*.glb
"""
import sys, bpy, os
from mathutils import Vector
bad = []
for p in sys.argv[sys.argv.index('--')+1:]:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=p)
    ms = [o for o in bpy.context.scene.objects if o.type == 'MESH']
    dg = bpy.context.evaluated_depsgraph_get()
    t = 0; vs = []
    for o in ms:
        me = o.evaluated_get(dg).to_mesh(); me.calc_loop_triangles(); t += len(me.loop_triangles)
        vs += [o.matrix_world @ v.co for v in me.vertices]
    lo = Vector((min(v.x for v in vs), min(v.y for v in vs), min(v.z for v in vs)))
    hi = Vector((max(v.x for v in vs), max(v.y for v in vs), max(v.z for v in vs)))
    sz = hi - lo
    tex = max([max(i.size) for i in bpy.data.images] or [0])
    ok = t <= 5000 and abs(max(sz) - 1) < 1e-3 and abs(lo.z) < 1e-3 and abs(lo.x+hi.x) < 1e-3 and abs(lo.y+hi.y) < 1e-3 and tex <= 1024 and len(ms) == 1 and not bpy.data.actions
    print(f"VERIFY {os.path.basename(p):16s} meshes={len(ms)} tris={t:5d} max={max(sz):.4f} minz={lo.z:+.4f} cx={(lo.x+hi.x)/2:+.4f} cy={(lo.y+hi.y)/2:+.4f} tex={tex} {'OK' if ok else 'FAIL'}")
