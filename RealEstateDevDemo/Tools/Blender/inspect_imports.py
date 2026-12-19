import bpy
from pathlib import Path
from mathutils import Vector

ROOT = Path(__file__).resolve().parent
for name in ("TowerCrane", "Excavator", "Building"):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(ROOT / "Imported" / f"{name}.glb"))
    meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    points = [o.matrix_world @ Vector(corner) for o in meshes for corner in o.bound_box]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    print(name, "bounds", low, high, "roots", [(o.name, tuple(o.rotation_euler), tuple(o.scale)) for o in bpy.context.scene.objects if o.parent is None])
