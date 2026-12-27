"""房地产开发模拟器：低模资产批量建模、FBX 导出与总览场景。
尺度约定：1 Blender 单位 = 1 格 = 现实 50m；所有建筑占地都是整数×整数格。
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
    if bsdf is None:
        nodes = m.node_tree.nodes
        nodes.clear()
        bsdf = nodes.new("ShaderNodeBsdfPrincipled")
        out = nodes.new("ShaderNodeOutputMaterial")
        m.node_tree.links.new(bsdf.outputs[0], out.inputs[0])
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


LOT_W, LOT_D = 4, 3  # 小区模型标准整数占地（格）= 200m×150m = 3 公顷


def make_stage(index):
    root = register(empty(f"SM_Building_Stage{index}"))
    if index == 0:
        cube("Graded site", (0, 0, 0.03), (LOT_W, LOT_D, 0.06), "Sand", root, 0.01)
        for x in (-1.6, 0, 1.6):
            for y in (-1.15, 1.15):
                cylinder("Survey stake", (x, y, 0.12), 0.03, 0.2, "Orange", root, 6)
    elif index == 1:
        cube("Foundation mat", (0, 0, 0.04), (LOT_W, LOT_D, 0.08), "ConcreteDark", root, 0.01)
        for x in (-1.5, -0.75, 0, 0.75, 1.5):
            for y in (-1.05, 0, 1.05):
                cylinder("Pile", (x, y, 0.12), 0.05, 0.16, "Concrete", root)
                cylinder("Rebar", (x, y, 0.19), 0.065, 0.02, "Steel", root, 8)
    else:
        floors = 3 if index == 2 else 6
        cube("Foundation", (0, 0, 0.04), (LOT_W, LOT_D, 0.08), "ConcreteDark", root)
        floor_h = 0.07
        for floor in range(floors):
            z = 0.08 + floor * floor_h
            cube("Floor slab", (0, 0, z), (LOT_W - 0.3, LOT_D - 0.3, 0.04), "Concrete", root)
            for x in (-1.5, 0, 1.5):
                for y in (-1.05, 0, 1.05):
                    cube("Column", (x, y, z + floor_h * 0.5), (0.06, 0.06, floor_h - 0.04), "Concrete", root)
        top = 0.08 + floors * floor_h
        if index == 3:
            cube("Roof parapet", (0, 0, top - 0.03), (LOT_W - 0.25, LOT_D - 0.25, 0.06), "White", root, 0.01)
            cube("Core", (0, 0, top * 0.5), (0.35, 0.35, top), "ConcreteDark", root)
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
    root.scale = (0.035, 0.035, 0.035)


def make_truck():
    root = register(empty("SM_TransportTruck"))
    cube("Chassis", (0, 0, 0.75), (5.8, 2.0, 0.35), "Steel", root)
    cube("Cab", (2.0, 0, 1.55), (1.6, 1.9, 1.6), "Blue", root, 0.1)
    cube("Cargo bed", (-1.15, 0, 1.3), (3.7, 2.0, 0.85), "Orange", root, 0.06)
    for x in (-2.3, -1.4, -0.5):
        cube("Material load", (x, 0, 1.9), (0.65, 1.5, 0.45), "Concrete", root)
    wheels(root, (-1.9, -0.7, 1.9), 1.0, 0.58)
    root.scale = (0.05, 0.05, 0.05)


def make_supplier():
    # 建材商：整数占地 2×2 格
    root = register(empty("SM_Supplier"))
    cube("Warehouse", (0, 0, 0.3), (1.6, 1.6, 0.6), "Concrete", root, 0.02)
    cube("Roof", (0, 0, 0.63), (2, 2, 0.06), "Blue", root)
    cube("Door", (0, -0.79, 0.25), (0.6, 0.02, 0.45), "Steel", root)
    for x in (-0.6, 0, 0.6):
        cylinder("Silo", (x, 0.65, 0.45), 0.16, 0.9, "White", root)
        cylinder("Silo cap", (x, 0.65, 0.92), 0.17, 0.04, "Orange", root)


def make_office(name, wall, size=(2, 1, 0.5), sign="HQ"):
    # 办公/配套建筑：整体包围盒严格等于 size 的整数×整数格
    root = register(empty(name))
    sx, sy, sz = size
    cube("Main", (0, 0, sz / 2), size, wall, root, 0.015)
    cube("Roof", (0, 0, sz + 0.03), (sx, sy, 0.06), "ConcreteDark", root)
    cube("Door", (0, -sy / 2 + 0.015, sz * 0.28), (min(0.22, sx * 0.25), 0.03, sz * 0.45), "Wood", root)
    for x in (-sx * 0.28, sx * 0.28):
        cube("Window", (x, -sy / 2 + 0.012, sz * 0.6), (min(0.2, sx * 0.2), 0.02, sz * 0.25), "Glass", root)
    cube("Sign", (0, -sy / 2 + 0.025, sz + 0.09), (min(0.5, sx * 0.4), 0.04, 0.08), sign if sign in MATS else "White", root)
    return root


def make_subway():
    # 地铁站：2×1 格，低矮玻璃雨棚 + 出入口
    root = register(empty("SM_Subway"))
    cube("Platform", (0, 0, 0.03), (2, 1, 0.06), "ConcreteDark", root, 0.01)
    for x in (-0.75, 0, 0.75):
        for y in (-0.35, 0.35):
            cube("CanopyPost", (x, y, 0.14), (0.05, 0.05, 0.22), "Steel", root)
    cube("CanopyRoof", (0, 0, 0.27), (1.9, 0.95, 0.05), "Glass", root, 0.01)
    cube("SignBoard", (0.6, 0, 0.02), (0.7, 0.08, 0.26), "Red", root)
    cube("Entrance", (-0.45, 0, 0.08), (0.8, 0.65, 0.04), "Concrete", root)
    return root


def make_fire_station():
    # 消防局：2×2 格，红色主体 + 两扇车库门
    root = register(empty("SM_FireStation"))
    cube("Main", (0, 0, 0.32), (2, 2, 0.64), "Red", root, 0.02)
    cube("Roof", (0, 0, 0.67), (2, 2, 0.06), "White", root)
    for x in (-0.45, 0.45):
        cube("GarageDoor", (x, -0.985, 0.24), (0.66, 0.03, 0.42), "Concrete", root)
    cube("Sign", (0, -0.985, 0.56), (0.7, 0.03, 0.09), "Yellow", root)
    return root


def make_mall():
    # 购物中心：3×2 格，大体量商业盒 + 玻璃入口
    root = register(empty("SM_Mall"))
    cube("Main", (0, 0, 0.42), (3, 2, 0.84), "White", root, 0.02)
    cube("Roof", (0, 0, 0.90), (3, 2, 0.12), "Red", root)
    cube("EntranceGlass", (0, -0.985, 0.32), (1.7, 0.03, 0.5), "Glass", root)
    cube("Sign", (0, -0.98, 0.74), (1.2, 0.04, 0.12), "Yellow", root)
    for x in (-1.1, 0, 1.1):
        cube("Window", (x, -0.99, 0.55), (0.55, 0.02, 0.22), "Glass", root)
    return root


def make_stadium():
    # 体育场：3×2 格，看台 + 球场 + 灯柱
    root = register(empty("SM_Stadium"))
    cube("Stand", (0, 0, 0.22), (3, 2, 0.44), "White", root, 0.03)
    cube("Field", (0, 0, 0.46), (2.3, 1.3, 0.05), "Green", root)
    for x in (-1.35, 1.35):
        for y in (-0.85, 0.85):
            cylinder("LightTower", (x, y, 0.55), 0.035, 0.7, "Steel", root, 8)
            cube("Light", (x, y, 0.92), (0.16, 0.16, 0.08), "Yellow", root)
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
    register(root)
    return root


for i in range(4):
    make_stage(i)
make_pump()
make_truck()
make_supplier()
make_office("SM_TeamOffice", "Orange", (1, 1, 0.35), "Yellow")
make_office("SM_School", "White", (2, 1, 0.5), "Blue")
make_office("SM_Hospital", "White", (2, 2, 0.8), "Red")
make_office("SM_HQ", "Blue", (2, 1, 0.55), "Yellow")
make_office("SM_Bank", "White", (2, 1, 0.75), "Yellow")
make_office("SM_Police", "White", (2, 2, 0.65), "Blue")
make_subway()
make_fire_station()
make_mall()
make_office("SM_Library", "White", (2, 2, 0.72), "Blue")
make_office("SM_PostOffice", "White", (2, 1, 0.55), "Green")
make_stadium()
import_asset("TowerCrane.glb", "SM_TowerCrane")
import_asset("Excavator.glb", "SM_Excavator")
import_asset("Building.glb", "SM_Building_Stage4")

# 调整导入模型到整数格尺度：成品小区 4×3 格、高 1 格（50m）；塔吊约 0.9 格；挖掘机约 0.3 格
ASSETS["SM_Building_Stage4"].scale = (LOT_W / 7.2, 1.0 / 11.61, LOT_D / 4.9)
ASSETS["SM_TowerCrane"].scale = tuple(s * 0.03 for s in ASSETS["SM_TowerCrane"].scale)
ASSETS["SM_Excavator"].scale = tuple(s * 0.045 for s in ASSETS["SM_Excavator"].scale)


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
    "SM_Building_Stage0": (-12, 4, 0), "SM_Building_Stage1": (-7, 4, 0),
    "SM_Building_Stage2": (-2, 4, 0), "SM_Building_Stage3": (3, 4, 0),
    "SM_Building_Stage4": (8, 4, 0), "SM_TowerCrane": (-11, 9, 0),
    "SM_Excavator": (-7, 8.5, 0), "SM_PumpTruck": (-5.5, 8.5, 0),
    "SM_TransportTruck": (-4, 8.5, 0), "SM_Supplier": (5, 9, 0),
    "SM_TeamOffice": (-9, -1.5, 0), "SM_School": (-6, -1.5, 0),
    "SM_Hospital": (-1, -2, 0), "SM_HQ": (4, -2, 0),
    "SM_Bank": (-13, 15, 0), "SM_Police": (-9.5, 15, 0), "SM_Subway": (-6, 15, 0),
    "SM_FireStation": (-2.5, 15, 0), "SM_Mall": (2.5, 15, 0), "SM_Library": (7, 15, 0),
    "SM_PostOffice": (10.5, 15, 0), "SM_Stadium": (15, 15, 0),
}
for name, loc in layout.items():
    ASSETS[name].location = loc

cube("Presentation ground", (1, 6, -0.25), (42, 32, 0.4), "ConcreteDark", None)

world = bpy.data.worlds.new("Neutral studio")
bpy.context.scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes.get("Background")
if bg is None:
    nodes = world.node_tree.nodes
    nodes.clear()
    bg = nodes.new("ShaderNodeBackground")
    out = nodes.new("ShaderNodeOutputWorld")
    world.node_tree.links.new(bg.outputs[0], out.inputs[0])
bg.inputs[0].default_value = (0.32, 0.36, 0.42, 1)
bg.inputs[1].default_value = 0.7
bpy.ops.object.light_add(type="SUN", location=(6, -10, 20))
sun = bpy.context.object
sun.name = "Sun"
sun.data.energy = 2.0
sun.rotation_euler = (math.radians(28), math.radians(-25), math.radians(-30))
bpy.ops.object.light_add(type="AREA", location=(0, -12, 14))
area = bpy.context.object
area.data.energy = 300
area.data.shape = "DISK"
area.data.size = 12
area.rotation_euler = (Vector((0, 3, 0)) - area.location).to_track_quat("-Z", "Y").to_euler()

bpy.ops.object.camera_add(location=(24, -30, 25))
cam = bpy.context.object
cam.name = "HeroCamera"
target = Vector((1, 6, 0.2))
cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
cam.data.type = "ORTHO"
cam.data.ortho_scale = 40
cam.data.clip_start = 0.05
cam.data.clip_end = 200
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
print("DONE: assets exported")
