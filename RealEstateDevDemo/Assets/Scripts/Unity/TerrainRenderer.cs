using System.Collections.Generic;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 第一阶段地形渲染：分块 Mesh（Terrain Chunk）+ 生物群落地表贴图，支持长方形地图（Width × Height，均为 64 的倍数）
    public class TerrainRenderer : MonoBehaviour
    {
        private const int ChunkSize = 64;
        private ProceduralTerrain terrain;
        private CityPlan plan;
        private RoadNetwork road; // 第三阶段道路网络叠加（null = 不显示）
        private bool showCenters; // 中心 / 线性区域叠加显示开关
        private readonly Dictionary<int, GameObject> chunks = new Dictionary<int, GameObject>();
        private Texture2D surfaceTex;
        private Material terrainMat;
        private Color32[] pixels;

        public void Build(ProceduralTerrain data)
        {
            Build(data, null);
        }

        public void Build(ProceduralTerrain data, CityPlan cityPlan)
        {
            Clear();
            terrain = data;
            plan = cityPlan;
            int w = data.Width, h = data.Height;
            pixels = new Color32[w * h];
            surfaceTex = new Texture2D(w, h, TextureFormat.RGBA32, true);
            surfaceTex.filterMode = FilterMode.Bilinear; surfaceTex.wrapMode = TextureWrapMode.Clamp;
            UpdateTexture();
            var shader = Shader.Find("Standard");
            terrainMat = new Material(shader != null ? shader : Shader.Find("Unlit/Texture"));
            terrainMat.mainTexture = surfaceTex;
            terrainMat.SetFloat("_Glossiness", 0.05f); terrainMat.SetFloat("_Metallic", 0f);
            int chunkX = w / ChunkSize, chunkY = h / ChunkSize;
            for (int cy = 0; cy < chunkY; cy++)
            for (int cx = 0; cx < chunkX; cx++) RebuildChunk(cx, cy);
        }

        // 切换 / 刷新宏观规划叠加显示（null = 只显示自然地貌）
        public void SetPlan(CityPlan cityPlan)
        {
            plan = cityPlan;
            if (terrain != null && surfaceTex != null) UpdateTexture();
        }

        private bool roadNeutral = false;

        // 切换 / 刷新道路网络叠加显示（null = 不显示道路）；neutral = true 时道路格用沥青灰（3D 路面 Mesh 显示期间，避免底层等级色从路面边缘漏出）
        public void SetRoad(RoadNetwork network, bool neutral = false)
        {
            road = network;
            roadNeutral = neutral && network != null;
            if (terrain != null && surfaceTex != null) UpdateTexture();
        }

        // 切换 / 刷新中心点与影响区域（单中心 / 多中心同心环；线性城市走廊带）叠加显示
        public void SetCenterOverlay(bool on)
        {
            showCenters = on;
            if (terrain != null && surfaceTex != null) UpdateTexture();
        }

        public void Clear()
        {
            foreach (var kv in chunks) if (kv.Value != null) Destroy(kv.Value);
            chunks.Clear();
            plan = null;
            road = null;
            if (surfaceTex != null) Destroy(surfaceTex);
            if (terrainMat != null) Destroy(terrainMat);
        }

        public void UpdateRegion(int minX, int minY, int maxX, int maxY)
        {
            if (terrain == null) return;
            UpdateTexture();
            int chunkX = terrain.Width / ChunkSize, chunkY = terrain.Height / ChunkSize;
            int cx0 = Mathf.Clamp(minX / ChunkSize, 0, chunkX - 1), cx1 = Mathf.Clamp(maxX / ChunkSize, 0, chunkX - 1);
            int cy0 = Mathf.Clamp(minY / ChunkSize, 0, chunkY - 1), cy1 = Mathf.Clamp(maxY / ChunkSize, 0, chunkY - 1);
            for (int cy = cy0; cy <= cy1; cy++)
            for (int cx = cx0; cx <= cx1; cx++) RebuildChunk(cx, cy);
        }

        private void RebuildChunk(int cx, int cy)
        {
            int key = cy * 1000 + cx;
            GameObject go;
            if (!chunks.TryGetValue(key, out go) || go == null)
            {
                go = new GameObject($"TerrainChunk_{cx}_{cy}");
                go.transform.SetParent(transform, false);
                chunks[key] = go;
                go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = terrainMat; mr.receiveShadows = true;
                go.AddComponent<MeshCollider>();
            }
            int w = terrain.Width, h = terrain.Height;
            int vps = ChunkSize + 1;
            var verts = new Vector3[vps * vps]; var uvs = new Vector2[vps * vps]; var tris = new int[ChunkSize * ChunkSize * 6];
            for (int j = 0; j < vps; j++)
            for (int i = 0; i < vps; i++)
            {
                int gx = Mathf.Min(w - 1, cx * ChunkSize + i), gy = Mathf.Min(h - 1, cy * ChunkSize + j);
                float wx = (cx * ChunkSize + i) * terrain.WorldCellSize;
                float wz = (cy * ChunkSize + j) * terrain.WorldCellSize;
                verts[j * vps + i] = new Vector3(wx, terrain.Heights[gy * w + gx] * terrain.WorldHeightScale, wz);
                uvs[j * vps + i] = new Vector2(gx / (float)w, gy / (float)h);
            }
            int t = 0;
            for (int j = 0; j < ChunkSize; j++)
            for (int i = 0; i < ChunkSize; i++)
            {
                int a = j * vps + i, b = a + 1, c = a + vps, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
            var mesh = new Mesh { name = "Chunk" };
            mesh.vertices = verts; mesh.uv = uvs; mesh.triangles = tris;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            go.GetComponent<MeshCollider>().sharedMesh = mesh;
        }

        private void UpdateTexture()
        {
            int w = terrain.Width, h = terrain.Height;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Color c = plan != null ? PlanColor(terrain, plan, i) : BiomeColor(terrain, i);
                if (showCenters && plan != null) c = ApplyCenterOverlay(terrain, plan, i, c);
                bool isRoadCell = road != null && road.RoadMask != null && road.RoadMask.Length > i && road.RoadMask[i] != 0;
                if (isRoadCell) c = roadNeutral ? new Color(0.24f, 0.26f, 0.28f) : RoadOverlayColor(road, i, c); // 3D 路面显示时用与沥青 Mesh 一致的沥青灰，防止红色 / 橙色底图从路面边缘与路口缝隙漏出
                float grain = isRoadCell ? 1.0f : 0.93f + Hash(x >> 1, y >> 1, terrain.Seed) * 0.14f; // 道路格不做明暗颗粒，保证颜色清晰
                c = new Color(c.r * grain, c.g * grain, c.b * grain, 1f);
                pixels[i] = c;
            }
            surfaceTex.SetPixels32(pixels);
            surfaceTex.Apply(true, false);
        }

        public static Color BiomeColor(ProceduralTerrain t, int i)
        {
            BiomeType b = (BiomeType)t.Biomes[i];
            float h = t.Heights[i];
            switch (b)
            {
                case BiomeType.Water:
                    byte wk = t.WaterKind[i];
                    if (wk == 3) return MapPalette.River;        // 河流：亮蓝
                    if (wk == 2 || wk == 4) return MapPalette.Lake; // 湖泊 / 内陆封闭水体：深蓝绿
                    // 海洋：深蓝（按水深由近岸蓝过渡到深海深蓝）
                    float depth = Mathf.Clamp01(t.WaterDepth[i] / 0.18f);
                    return Color.Lerp(MapPalette.OceanShallow, MapPalette.OceanDeep, depth);
                case BiomeType.Wetland: return MapPalette.Wetland;
                case BiomeType.Forest: return MapPalette.Forest;
                case BiomeType.Mountain:
                    // 山脉颜色随高度连续变化：低山褐灰岩石 → 中段浅灰岩壁 → 高峰积雪
                    float rockT = Mathf.Clamp01((h - 0.46f) / 0.20f);  // 0.46 → 0.66 岩石由深到浅
                    float snowT = Mathf.Clamp01((h - 0.70f) / 0.16f);  // 0.70 → 0.86 过渡到积雪
                    return Color.Lerp(Color.Lerp(MapPalette.MountainRockLow, MapPalette.MountainRockHigh, rockT), MapPalette.MountainSnow, snowT);
                case BiomeType.Grassland: return Color.Lerp(MapPalette.GrassLow, MapPalette.GrassHigh, Mathf.Clamp01((t.Moisture[i] - 0.45f) * 2f));
                case BiomeType.Beach:
                    // 沿海沙滩：浅沙黄 → 略深的湿沙色（按高度轻微渐变）
                    float sandT = Mathf.Clamp01((h - 0.30f) / 0.20f);
                    return Color.Lerp(MapPalette.BeachLow, MapPalette.BeachHigh, sandT);
                default: return MapPalette.Plain;
            }
        }

        // 宏观规划叠加配色：生态=深绿；未开发=自然色略去饱和；老城棕褐（按老旧构成区分）；
        // 商业=红、住宅=黄、工业=紫灰、公共设施=蓝；待更新=琥珀/暗色棋盘格叠加；高度潜力越高略亮
        public static Color PlanColor(ProceduralTerrain t, CityPlan p, int i)
        {
            Color baseC = BiomeColor(t, i);
            byte lu = p.LandUse[i];
            if (lu == (byte)RealEstateDemo.Core.LandUse.None) return baseC;
            if (lu == (byte)RealEstateDemo.Core.LandUse.Undeveloped)
                return Color.Lerp(baseC, MapPalette.UndevelopedTint, 0.18f);
            if (lu == (byte)RealEstateDemo.Core.LandUse.Ecological)
                return Color.Lerp(baseC, MapPalette.EcologicalTint, 0.45f);
            Color c;
            switch ((RealEstateDemo.Core.LandUse)lu)
            {
                case RealEstateDemo.Core.LandUse.OldTown:
                    byte lg = p.Legacy[i];
                    if (lg == (byte)LegacyKind.OldResidential) c = MapPalette.OldResidential;
                    else if (lg == (byte)LegacyKind.OldIndustrial) c = MapPalette.OldIndustrial;
                    else if (lg == (byte)LegacyKind.LowEfficiencyCommercial) c = MapPalette.OldCommercial;
                    else if (lg == (byte)LegacyKind.Abandoned) c = MapPalette.OldAbandoned;
                    else c = MapPalette.OldTownNormal;
                    break;
                case RealEstateDemo.Core.LandUse.Commercial: c = MapPalette.Commercial; break;
                case RealEstateDemo.Core.LandUse.Residential: c = MapPalette.Residential; break;
                case RealEstateDemo.Core.LandUse.Industrial: c = MapPalette.Industrial; break;
                default: c = MapPalette.Public; break;
            }
            if (p.Status[i] == (byte)DevelopmentStatus.Renewal)
            {
                int x = i % p.Width, y = i / p.Width;
                c = (((x / 3) + (y / 3)) & 1) == 0 ? Color.Lerp(c, MapPalette.RenewalAmber, 0.68f) : Color.Lerp(c, MapPalette.RenewalDark, 0.42f); // 3 格方块棋盘格，缩小地图也清晰可见
            }
            float hb = Mathf.Clamp01(p.HeightLimit[i] / 40f);
            return Color.Lerp(c, Color.white, 0.10f * hb);
        }

        // 第三阶段道路叠加配色（按用户指定三级配色）：
        // 一级 高速/快速路 = 深红 #E05252；二级 主干道/次干道 = 橙黄 #F0A43A；三级 街区支路 = 浅灰白 #D5D9DE；桥梁 = 青蓝
        public static Color RoadOverlayColor(RoadNetwork r, int i, Color baseC)
        {
            if (r.Bridge != null && r.Bridge[i] != 0) return new Color(0.26f, 0.62f, 0.90f);
            switch ((RoadClass)r.RoadMask[i])
            {
                case RoadClass.Highway: return new Color(0.878f, 0.322f, 0.322f); // #E05252
                case RoadClass.Primary: return new Color(0.941f, 0.643f, 0.227f); // #F0A43A
                default: return new Color(0.835f, 0.851f, 0.871f);                // #D5D9DE
            }
        }

        // 中心 / 线性区域叠加：只作用在陆地上
        //  - 单中心 / 多中心：中心性等值线（白色同心环）标明每个中心的影响范围；主中心亮橙点、副中心青点，带白色外圈
        //  - 线性城市：按中心顺序连成折线，青色发展走廊带 + 白色边界线 + 深蓝轴线，中心节点同样标出
        public static Color ApplyCenterOverlay(ProceduralTerrain t, CityPlan p, int i, Color baseC)
        {
            if (p == null || p.CenterX == null || p.CenterX.Count == 0) return baseC;
            if (t.WaterKind[i] != 0) return baseC; // 水域保持原色
            int w = t.Width, x = i % w, y = i / w;
            int n = p.CenterX.Count;
            float bc = Mathf.Max(1f, p.BuildableCells);
            float unit = Mathf.Sqrt(bc);
            float cr = Mathf.Max(6f, 0.18f * unit);
            Color col = baseC;
            bool linear = p.Structure == UrbanStructure.Linear && n >= 2;
            if (linear)
            {
                float dmin = float.MaxValue; float avg = 0f;
                for (int k = 1; k < n; k++)
                {
                    float ax = p.CenterX[k - 1], ay = p.CenterY[k - 1], bx = p.CenterX[k], by = p.CenterY[k];
                    float vx = bx - ax, vy = by - ay;
                    float len2 = vx * vx + vy * vy;
                    float tp = len2 > 1e-4f ? Mathf.Clamp01(((x - ax) * vx + (y - ay) * vy) / len2) : 0f;
                    float px = ax + vx * tp, py = ay + vy * tp;
                    float dd = Mathf.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                    if (dd < dmin) dmin = dd;
                    avg += Mathf.Sqrt(len2);
                }
                avg /= Mathf.Max(1, n - 1);
                float halfBand = Mathf.Max(8f, 0.32f * avg);
                if (dmin <= halfBand)
                {
                    if (dmin < 1.6f) col = Color.Lerp(col, new Color(0.04f, 0.28f, 0.55f), 0.80f);        // 轴线
                    else if (halfBand - dmin < 2.0f) col = Color.Lerp(col, Color.white, 0.88f);           // 走廊边界
                    else col = Color.Lerp(col, new Color(0.10f, 0.80f, 0.95f), 0.36f);                    // 走廊带
                }
            }
            else
            {
                // 中心性等值环
                float best = 0f;
                for (int k = 0; k < n; k++)
                {
                    float dx = x - p.CenterX[k], dy = y - p.CenterY[k];
                    float v = p.CenterWeight[k] * Mathf.Exp(-Mathf.Sqrt(dx * dx + dy * dy) / cr);
                    if (v > best) best = v;
                }
                float lv = best * 10f;
                float frac = lv - Mathf.Floor(lv);
                if (best > 0.02f && (frac < 0.10f || frac > 0.90f)) col = Color.Lerp(col, Color.white, 0.55f);
            }
            // 中心点标记：主中心（权重最大者，线性城市主中心不一定在列表首位）亮橙、副中心青色，带白色外圈
            int mainIdx = 0;
            for (int k = 1; k < n; k++) if (p.CenterWeight[k] > p.CenterWeight[mainIdx]) mainIdx = k;
            for (int k = 0; k < n; k++)
            {
                float dx = x - p.CenterX[k], dy = y - p.CenterY[k];
                float d2 = dx * dx + dy * dy;
                float r = k == mainIdx ? 4.2f : 3.0f;
                if (d2 <= r * r) col = k == mainIdx ? new Color(1f, 0.42f, 0.05f) : new Color(0.05f, 0.85f, 1f);
                else if (d2 <= (r + 1.3f) * (r + 1.3f)) col = Color.Lerp(col, Color.white, 0.9f);
            }
            return col;
        }

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }
    }

    // 地图配色表：TerrainRenderer 的渲染与 TerrainLab 的图例共用，保证面板标注的颜色与画面一致
    public static class MapPalette
    {
        // 自然地貌
        public static readonly Color OceanShallow = new Color(0.11f, 0.34f, 0.60f);
        public static readonly Color OceanDeep = new Color(0.04f, 0.15f, 0.38f);
        public static readonly Color Lake = new Color(0.08f, 0.50f, 0.58f);   // 湖泊：深蓝绿（偏青）
        public static readonly Color River = new Color(0.22f, 0.74f, 0.95f);  // 河流：亮蓝（与湖泊、海洋都能区分）
        public static readonly Color Wetland = new Color(0.30f, 0.50f, 0.38f);
        public static readonly Color Forest = new Color(0.16f, 0.36f, 0.18f);
        public static readonly Color MountainRockLow = new Color(0.42f, 0.38f, 0.33f);
        public static readonly Color MountainRockHigh = new Color(0.63f, 0.61f, 0.58f);
        public static readonly Color MountainSnow = new Color(0.92f, 0.93f, 0.95f);
        public static readonly Color GrassLow = new Color(0.42f, 0.58f, 0.30f);
        public static readonly Color GrassHigh = new Color(0.55f, 0.64f, 0.32f);
        public static readonly Color Grassland = new Color(0.485f, 0.61f, 0.31f);
        public static readonly Color Plain = new Color(0.45f, 0.58f, 0.32f);
        public static readonly Color BeachLow = new Color(0.86f, 0.78f, 0.55f);
        public static readonly Color BeachHigh = new Color(0.95f, 0.88f, 0.66f);
        // 城市规划用地
        public static readonly Color EcologicalTint = new Color(0.16f, 0.40f, 0.22f);
        public static readonly Color UndevelopedTint = new Color(0.72f, 0.74f, 0.68f);
        public static readonly Color OldResidential = new Color(0.74f, 0.60f, 0.44f);
        public static readonly Color OldIndustrial = new Color(0.46f, 0.42f, 0.46f);
        public static readonly Color OldCommercial = new Color(0.78f, 0.58f, 0.38f);
        public static readonly Color OldAbandoned = new Color(0.36f, 0.34f, 0.36f);
        public static readonly Color OldTownNormal = new Color(0.68f, 0.56f, 0.42f);
        public static readonly Color Commercial = new Color(0.86f, 0.32f, 0.26f);
        public static readonly Color Residential = new Color(0.92f, 0.80f, 0.42f);
        public static readonly Color Industrial = new Color(0.56f, 0.44f, 0.64f);
        public static readonly Color Public = new Color(0.30f, 0.52f, 0.84f);
        public static readonly Color RenewalAmber = new Color(1f, 0.74f, 0.16f);
        public static readonly Color RenewalDark = new Color(0.14f, 0.11f, 0.08f);
        // 图例中的近似代表色（实际渲染会与自然底色混合）
        public static readonly Color Ecological = Color.Lerp(Plain, EcologicalTint, 0.45f);
        public static readonly Color Undeveloped = Color.Lerp(Plain, UndevelopedTint, 0.18f);
        public static string Swatch(Color c) { return "<color=#" + ColorUtility.ToHtmlStringRGB(c) + ">■</color>"; }
    }
}
