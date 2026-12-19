"""固定多视角验收：8 环视 + 顶视 + 三个主要资产各 5 视角。"""
import bpy
import math
from pathlib import Path
from mathutils import Vector

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "verification-shots"
OUT.mkdir(exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=str(ROOT / "Tools" / "Blender" / "Output" / "RealEstateAssets.blend"))
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 8
scene.cycles.use_denoising = True
scene.render.resolution_x = 800
scene.render.resolution_y = 800
scene.render.resolution_percentage = 100
cam = scene.camera
cam.data.clip_start = 0.1
cam.data.clip_end = 600


def shot(name, target, scale, angle=0, elevation=45, top=False):
    target = Vector(target)
    if top:
        cam.location = target + Vector((0, 0, 120))
    else:
        a = math.radians(angle)
        e = math.radians(elevation)
        cam.location = target + Vector((120 * math.cos(e) * math.cos(a), 120 * math.cos(e) * math.sin(a), 120 * math.sin(e)))
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = scale
    scene.render.filepath = str(OUT / f"{name}.png")
    bpy.ops.render.render(write_still=True)


for i in range(8):
    shot(f"orbit_{i:02d}", (5, 8, 10), 130, i * 45)
shot("top", (5, 8, 0), 120, top=True)
for prefix, target, scale in (
    ("crane", (-19, 26, 15), 48),
    ("building", (38, 8, 6), 24),
    ("excavator", (-11, 25, 2), 17),
):
    for i in range(5):
        shot(f"{prefix}_{i:02d}", target, scale, i * 72, 28)
print("24 validation shots rendered")
