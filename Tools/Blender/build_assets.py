"""房地产开发模拟器：低模资产批量建模、FBX 导出与总览场景。
运行：/usr/local/bin/3dpy Tools/Blender/build_assets.py
在普通 Blender 中也可从“文本编辑器”打开并运行本文件。
"""
import bpy
import math
from pathlib import Path
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
HERE = ROOT / "Tools" / "Blender"
FBX_DIR = ROOT / "Assets" / "Resources" / "Models"
OUT_DIR = HERE / "Output"
IMG_DIR = ROOT / "Docs" / "Images"
for folder in (FBX_DIR, OUT_DIR, IMG_DIR):
    folder.mkdir(parents=True, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
ASSETS = {}
MATS = {}


def mat(name, color, metallic=0.0, roughness=0.75):
    m = bpy.data.materials.new(name)
    m.diffuse_color = (*color, 1)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*color, 1)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    MATS[name] = m
    return m


mat("Concrete", (0.58, 0.62, 0.63))
mat("ConcreteDark", (0.27, 0.31, 0.33))
mat("Steel", (0.15, 0.20, 0.23), 0.65, 0.35)
mat("Yellow", (0.95, 0.55, 0.08))
mat("Orange", (0.92, 0.25, 0.06))
mat("Glass", (0.15, 0.46, 0.62), 0.25, 0.25)
mat("White", (0.88, 0.91, 0.89))
mat("Red", (0.72, 0.08, 0.07))
mat("Blue", (0.12, 0.34, 0.60))
mat("Green", (0.18, 0.46, 0.25))
mat("Wood", (0.42, 0.24, 0.11))
mat("Asphalt", (0.09, 0.11, 0.13))
mat("Sand", (0.62, 0.51, 0.33))


def empty(name):
    obj = bpy.data.objects.new(name, None)
    bpy.context.collection.objects.link(obj)
    return obj


def finish(obj, name, material, parent, bevel=0.0):
    obj.name = name
    if material:
        obj.data.materials.append(MATS[material] if isinstance(material, str) else material)
    obj.parent = parent
    if bevel:
        mod = obj.modifiers.new("Edge highlights", "BEVEL")
        mod.width = bevel
        mod.segments = 1
    return obj


def cube(name, loc, scale, material, parent, bevel=0.0):
    bpy.ops.mesh.primitive_cube_add(size=1, location=loc)
    obj = bpy.context.object
    obj.scale = scale
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    return finish(obj, name, material, parent, bevel)


def cylinder(name, loc, radius, depth, material, parent, vertices=12, rotation=None):
    bpy.ops.mesh.primitive_cylinder_add(vertices=vertices, radius=radius, depth=depth, location=loc)
    obj = bpy.context.object
    if rotation:
        obj.rotation_euler = rotation
    return finish(obj, name, material, parent)


def beam(name, start, end, radius, material, parent):
    a, b = Vector(start), Vector(end)
    obj = cylinder(name, (a + b) / 2, radius, (b - a).length, material, parent, 8)
    obj.rotation_euler = (b - a).to_track_quat("Z", "Y").to_euler()
    return obj


def register(root):
    ASSETS[root.name] = root
    return root


def make_stage(index):
    root = register(empty(f"SM_Building_Stage{index}"))
    if index == 0:
        cube("Graded site", (0, 0, 0.12), (12, 9, 0.24), "Sand", root, 0.08)
        for x in (-5, 0, 5):
            for y in (-3.5, 3.5):
                cylinder("Survey stake", (x, y, 0.65), 0.07, 1.1, "Orange", root, 6)
    elif index == 1:
        cube("Foundation mat", (0, 0, 0.25), (10, 7, 0.5), "ConcreteDark", root, 0.08)
        for x in (-3.6, 0, 3.6):
            for y in (-2.4, 0, 2.4):
                cylinder("Pile", (x, y, 1.1), 0.24, 1.8, "Concrete", root)
                for z in (1.5, 1.8):
                    cylinder("Rebar", (x, y, z), 0.31, 0.05, "Steel", root, 8)
    else:
        floors = 3 if index == 2 else 6
        cube("Foundation", (0, 0, 0.25), (10, 7, 0.5), "ConcreteDark", root)
        for floor in range(floors):
            z = 0.65 + floor * 1.75
            cube("Floor slab", (0, 0, z), (9.4, 6.4, 0.18), "Concrete", root)
            for x in (-4.2, 0, 4.2):
                for y in (-2.7, 2.7):
                    cube("Column", (x, y, z + 0.85), (0.28, 0.28, 1.6), "Concrete", root)
        if index == 3:
            cube("Roof parapet", (0, 0, 11.3), (9.6, 6.6, 0.45), "White", root, 0.06)
            cube("Core", (0, 0, 5.7), (2.2, 2.2, 10.4), "ConcreteDark", root)
    return root


def wheels(root, xs, y=1.05, z=0.65):
    for x in xs:
        for side in (-1, 1):
            cylinder("Tire", (x, side * y, z), 0.55, 0.34, "Asphalt", root, 12, (math.pi / 2, 0, 0))
            cylinder("Hub", (x, side * (y + 0.19), z), 0.23, 0.03, "Steel", root, 12, (math.pi / 2, 0, 0))


def make_pump():
    root = register(empty("SM_PumpTruck"))
    cube("Chassis", (0, 0, 0.85), (6.5, 2.1, 0.45), "Steel", root, 0.08)
    cube("Cab", (2.25, 0, 1.65), (1.7, 2, 1.6), "White", root, 0.12)
    cube("Windshield", (3.12, 0, 1.9), (0.04, 1.55, 0.65), "Glass", root)
    wheels(root, (-2.1, -0.8, 2.1))
    cylinder("Turret", (-0.8, 0, 1.45), 0.7, 0.5, "Orange", root)
    beam("Boom A", (-0.8, 0, 1.7), (-2.5, 0, 5.0), 0.17, "Orange", root)
    beam("Boom B", (-2.5, 0, 5.0), (1.8, 0, 6.8), 0.14, "Orange", root)
    beam("Boom C", (1.8, 0, 6.8), (3.6, 0, 5.1), 0.11, "Orange", root)
    beam("Hose", (3.6, 0, 5.1), (3.6, 0, 2.0), 0.055, "Asphalt", root)


def make_truck():
    root = register(empty("SM_TransportTruck"))
    cube("Chassis", (0, 0, 0.75), (5.8, 2.0, 0.35), "Steel", root)
    cube("Cab", (2.0, 0, 1.55), (1.6, 1.9, 1.6), "Blue", root, 0.1)
    cube("Cargo bed", (-1.15, 0, 1.3), (3.7, 2.0, 0.85), "Orange", root, 0.06)
    for x in (-2.3, -1.4, -0.5):
        cube("Material load", (x, 0, 1.9), (0.65, 1.5, 0.45), "Concrete", root)
    wheels(root, (-1.9, -0.7, 1.9), 1.0, 0.58)


def make_supplier():
    root = register(empty("SM_Supplier"))
    cube("Warehouse", (0, 0, 1.5), (8, 6, 3), "Concrete", root, 0.08)
    cube("Roof", (0, 0, 3.2), (8.5, 6.5, 0.35), "Blue", root)
    cube("Door", (0, -3.03, 1.25), (2.6, 0.08, 2.3), "Steel", root)
    for x in (-2.5, 0, 2.5):
        cylinder("Silo", (x, 4.0, 2.4), 0.9, 4.8, "White", root)
        cylinder("Silo cap", (x, 4.0, 4.9), 0.95, 0.18, "Orange", root)


def make_office(name, wall, size=(5, 4, 2.8), sign="HQ"):
    root = register(empty(name))
    sx, sy, sz = size
    cube("Main", (0, 0, sz / 2), size, wall, root, 0.08)
    cube("Roof", (0, 0, sz + 0.18), (sx + 0.4, sy + 0.4, 0.35), "ConcreteDark", root)
    cube("Door", (0, -sy / 2 - 0.03, 1.0), (1.0, 0.08, 2.0), "Wood", root)
    for x in (-sx * 0.28, sx * 0.28):
        cube("Window", (x, -sy / 2 - 0.04, 1.7), (0.9, 0.06, 0.8), "Glass", root)
    cube("Sign", (0, -sy / 2 - 0.1, sz - 0.35), (2.0, 0.12, 0.45), sign if sign in MATS else "White", root)
    return root


def import_asset(filename, name):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=str(HERE / "Imported" / filename))
    imported = set(bpy.context.scene.objects) - before
    roots = [o for o in imported if o.parent is None]
    if len(roots) != 1:
        raise RuntimeError(f"{filename}: expected one root, got {len(roots)}")
    root = roots[0]
    root.name = name
    # 保留导入根节点的旋转与缩放；只通过父级调整整体摆放。
    register(root)
    return root


for i in range(4):
    make_stage(i)
make_pump()
make_truck()
make_supplier()
make_office("SM_TeamOffice", "Orange", (4.5, 3.5, 2.6), "Yellow")
make_office("SM_School", "White", (9, 5, 3.8), "Blue")
make_office("SM_Hospital", "White", (8, 6, 5.5), "Red")
make_office("SM_HQ", "Blue", (6, 5, 4.0), "Yellow")
import_asset("TowerCrane.glb", "SM_TowerCrane")
import_asset("Excavator.glb", "SM_Excavator")
import_asset("Building.glb", "SM_Building_Stage4")

# 调整成品楼到施工占位模型的相近尺度。
building = ASSETS["SM_Building_Stage4"]
building.scale = (1.35, 1.35, 1.0)

# 导出 FBX：每个根节点及其子层级是一个独立模型，原点保持在资产基座。
def export_fbx(root):
    bpy.ops.object.select_all(action="DESELECT")
    root.select_set(True)
    for child in root.children_recursive:
        child.select_set(True)
    bpy.context.view_layer.objects.active = root
    bpy.ops.export_scene.fbx(
        filepath=str(FBX_DIR / f"{root.name}.fbx"),
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        add_leaf_bones=False,
        bake_anim=False,
    )
    print(f"EXPORTED {root.name}")


for asset in ASSETS.values():
    export_fbx(asset)

# 总览布局只移动父根节点，不改子节点的局部变换。
layout = {
    "SM_Building_Stage0": (-24, 8, 0), "SM_Building_Stage1": (-10, 8, 0),
    "SM_Building_Stage2": (5, 8, 0), "SM_Building_Stage3": (21, 8, 0),
    "SM_Building_Stage4": (38, 8, 0), "SM_TowerCrane": (-27, 26, 0),
    "SM_Excavator": (-10, 25, 0), "SM_PumpTruck": (4, 25, 0),
    "SM_TransportTruck": (17, 25, 0), "SM_Supplier": (35, 27, 0),
    "SM_TeamOffice": (-22, -10, 0), "SM_School": (-8, -10, 0),
    "SM_Hospital": (10, -10, 0), "SM_HQ": (29, -10, 0),
}
for name, loc in layout.items():
    ASSETS[name].location = loc

cube("Presentation ground", (4, 8, -0.35), (240, 220, 0.5), "ConcreteDark", None)

world = bpy.data.worlds.new("Neutral studio")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.32, 0.36, 0.42, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.7
bpy.ops.object.light_add(type="SUN", location=(10, -20, 45))
sun = bpy.context.object
sun.name = "Sun"
sun.data.energy = 2.0
sun.rotation_euler = (math.radians(28), math.radians(-25), math.radians(-30))
bpy.ops.object.light_add(type="AREA", location=(0, -25, 35))
area = bpy.context.object
area.data.energy = 2500
area.data.shape = "DISK"
area.data.size = 35
area.rotation_euler = (Vector((0, 8, 0)) - area.location).to_track_quat("-Z", "Y").to_euler()

bpy.ops.object.camera_add(location=(68, -88, 72))
cam = bpy.context.object
cam.name = "HeroCamera"
target = Vector((5, 8, 10))
cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
cam.data.type = "ORTHO"
cam.data.ortho_scale = 125
cam.data.clip_start = 0.1
cam.data.clip_end = 500
scene = bpy.context.scene
scene.camera = cam
scene.render.engine = "CYCLES"
scene.cycles.samples = 24
scene.cycles.use_denoising = True
scene.render.resolution_x = 1400
scene.render.resolution_y = 1000
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.filepath = str(IMG_DIR / "Blender资产总览.png")
scene.view_settings.view_transform = "AgX"

bpy.ops.file.pack_all()
bpy.ops.wm.save_as_mainfile(filepath=str(OUT_DIR / "RealEstateAssets.blend"))
bpy.ops.render.render(write_still=True)
print(f"DONE: {len(ASSETS)} assets, FBX={FBX_DIR}")
