using System;
using System.Collections.Generic;
using System.IO;

namespace RealEstateDemo.Core
{
    public enum BiomeType : byte { Water = 0, Wetland = 1, Grassland = 2, Plain = 3, Forest = 4, Mountain = 5, Beach = 6 }
    public enum TerrainTool { Raise = 0, Lower = 1, Smooth = 2, River = 3, Lake = 4 }

    public class ProceduralTerrain
    {
        public int Seed;
        public int Width, Height;
        public float[] Heights;
        public float[] WaterDepth;
        public byte[] WaterKind; // 0 无, 1 海洋, 2 湖泊, 3 河流
        public float[] Slope;
        public float[] Moisture;
        public float[] BaseMoisture;
        public byte[] Biomes;
        public bool[] Buildable;
        public byte[] Region; // 区域分区主导类型：0 平原 1 丘陵 2 山脉（生成时写入）
        public byte[] PatchMask; // 斑块标记：0 无 1 森林斑块 2 湿地斑块（按“森林块数 / 湿地块数”生成时写入）
        public TerrainGenParams GenParams; // 生成本地形所用的参数
        public float WetlandThreshold = 0.12f; // 湿地判定阈值：WetScore >= 阈值
        public float ForestThreshold = 0.66f;  // 森林判定阈值：湿度 >= 阈值
        public float GrassThreshold = 0.54f;   // 草地判定阈值：湿度 >= 阈值
        public float MountainThreshold = 0.64f; // 山地判定阈值：MountainScore >= 阈值
        public float BeachThreshold = float.PositiveInfinity; // 沙滩判定阈值：BeachScore >= 阈值（只作用于紧邻海洋的沿海候选格）
        public const byte PatchForest = 1, PatchWetland = 2, PatchBeach = 4, PatchNoForest = 8; // PatchMask 位标记（8 = 森林/湿地斑块周边缓冲，禁止阈值森林生成，避免与斑块粘连）
        public int LakeCount, OverflowLakeCount, RiverFromLake, RiverFromHighland, RiverFromSpring; // 生成统计（不存档）
        public int RiverM2S, RiverM2L, RiverL2S, RiverL2L; // 河流四类情形统计：山脉→大海 / 山脉→湖泊 / 湖泊→大海 / 湖泊→湖泊（不存档）
        public int LakeActual, ForestPatchActual, WetlandPatchActual; // 实际连通块数：湖体（含内陆封闭水体）/ 森林 / 湿地（生成后统计，不存档）
        public int HillActual, MountainRangeActual; // 实际丘陵个数 / 山脉连通条数（生成后统计，不存档）
        public float SeaLevel = 0.30f;
        public float WorldHeightScale = 90f;
        public float WorldCellSize = 1f;
        public const float PlainBaseHeight = 0.36f;                     // 平原基准高度
        public const float WetlandMaxHeight = PlainBaseHeight + 0.12f;  // 湿地候选最高高度（低地，不要求紧邻水体）
        public const float WetlandMaxSlope = 0.28f;                     // 湿地候选最大坡度

        public int CellCount { get { return Width * Height; } }
        public int Index(int x, int y) { return y * Width + x; }
        public float HeightAt(int x, int y) { x = Clamp(x, 0, Width - 1); y = Clamp(y, 0, Height - 1); return Heights[y * Width + x]; }
        public static int Clamp(int v, int min, int max) { return v < min ? min : v > max ? max : v; }
        public static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
        // 湿地得分：湿度越高、地势越低、越平坦得分越高；内陆湿润低地可独立形成湿地，不依赖湖泊 / 河流 / 海洋 / 山地
        public float WetlandScore(float h, float slope, float moisture)
        {
            return moisture * 1.1f + (WetlandMaxHeight - h) * 1.2f + (WetlandMaxSlope - slope) * 0.6f;
        }
        public bool IsWetlandCandidate(float h, float slope) { return h < WetlandMaxHeight && slope < WetlandMaxSlope; }
        public const float MountainMinHeight = 0.46f; // 山地地貌的最低高度（避免低处陡坡河岸被判为山地）
        public static float MountainScore(float h, float slope) { return h + 0.35f * slope; }
        // 沙滩得分：越干（湿度低）、越低平得分越高（只用于沿海候选格）
        public static float BeachScore(float h, float m) { return (1f - m) * 1.2f + Math.Max(0f, 0.50f - h) * 0.8f; }
        public static bool IsMountain(float hh, float slope, float threshold) { return hh > MountainMinHeight && MountainScore(hh, slope) >= threshold; }

        // 统一的地貌判定（生成与局部重算共用）：水域 → 山地 → 湿地 → 森林 → 草地 → 平原
        public BiomeType ClassifyOne(float hh, float s, float m, byte waterKind, byte patch = 0)
        {
            if (waterKind != 0) return BiomeType.Water;
            if (IsMountain(hh, s, MountainThreshold)) return BiomeType.Mountain;
            if ((patch & PatchForest) != 0) return BiomeType.Forest;   // 森林斑块（按块数生成）
            if ((patch & PatchWetland) != 0) return BiomeType.Wetland; // 湿地斑块（按块数生成）
            if ((patch & PatchBeach) != 0 && BeachScore(hh, m) >= BeachThreshold) return BiomeType.Beach; // 沿海沙滩
            if (IsWetlandCandidate(hh, s) && WetlandScore(hh, s, m) >= WetlandThreshold) return BiomeType.Wetland;
            if ((patch & PatchNoForest) == 0 && m >= ForestThreshold) return BiomeType.Forest;
            if (m >= GrassThreshold) return BiomeType.Grassland;
            return BiomeType.Plain;
        }

        public void RecalculateAll()
        {
            int w = Width, h = Height, total = w * h;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float dx = (HeightAt(x + 1, y) - HeightAt(x - 1, y)) * 0.5f;
                float dy = (HeightAt(x, y + 1) - HeightAt(x, y - 1)) * 0.5f;
                Slope[i] = Clamp01((float)Math.Sqrt(dx * dx + dy * dy) * 22f);
                if (WaterKind[i] != 0) Slope[i] = 0f;
            }
            int[] dist = new int[total];
            var q = new Queue<int>();
            for (int i = 0; i < total; i++) { dist[i] = -1; if (WaterKind[i] != 0) { dist[i] = 0; q.Enqueue(i); } }
            while (q.Count > 0)
            {
                int cur = q.Dequeue(); int x = cur % w, y = cur / w; int d = dist[cur];
                if (d >= 80) continue;
                if (x > 0) Relax(cur - 1, d, dist, q); if (x < w - 1) Relax(cur + 1, d, dist, q);
                if (y > 0) Relax(cur - w, d, dist, q); if (y < h - 1) Relax(cur + w, d, dist, q);
            }
            for (int i = 0; i < total; i++)
            {
                float wet = dist[i] < 0 ? 0f : Math.Max(0f, 1f - dist[i] / 60f) * 0.35f;
                Moisture[i] = Clamp01(BaseMoisture[i] + wet + (1f - Heights[i]) * 0.06f);
            }
            ClassifyBiomes();
        }

        private static void Relax(int ni, int d, int[] dist, Queue<int> q)
        { if (dist[ni] >= 0) return; dist[ni] = d + 1; q.Enqueue(ni); }

        public void ClassifyBiomes()
        {
            int w = Width, h = Height, total = w * h;
            int[] dist = new int[total];
            var q = new Queue<int>();
            for (int i = 0; i < total; i++) { dist[i] = -1; if (WaterKind[i] != 0) { dist[i] = 0; q.Enqueue(i); } }
            while (q.Count > 0)
            {
                int cur = q.Dequeue(); int x = cur % w, y = cur / w; int d = dist[cur];
                if (d >= 12) continue;
                if (x > 0) Relax(cur - 1, d, dist, q); if (x < w - 1) Relax(cur + 1, d, dist, q);
                if (y > 0) Relax(cur - w, d, dist, q); if (y < h - 1) Relax(cur + w, d, dist, q);
            }
            for (int i = 0; i < total; i++)
            {
                float hh = Heights[i], s = Slope[i], m = Moisture[i]; int dw = dist[i];
                BiomeType b = ClassifyOne(hh, s, m, WaterKind[i], PatchMask != null ? PatchMask[i] : (byte)0);
                Biomes[i] = (byte)b;
                Buildable[i] = (b == BiomeType.Plain || b == BiomeType.Grassland) && s < 0.35f
                    && hh > SeaLevel + 0.04f && hh < 0.68f && (dw < 0 || dw > 3);
            }
        }

        public void Edit(TerrainTool tool, float cx, float cy, float radius, float strength)
        {
            int w = Width, h = Height; int r = (int)Math.Ceiling(radius);
            int minX = Clamp((int)cx - r - 3, 0, w - 1), maxX = Clamp((int)cx + r + 3, 0, w - 1);
            int minY = Clamp((int)cy - r - 3, 0, h - 1), maxY = Clamp((int)cy + r + 3, 0, h - 1);
            float rr = Math.Max(0.5f, radius);
            if (tool == TerrainTool.Smooth)
            {
                var orig = new float[(maxX - minX + 1) * (maxY - minY + 1)];
                for (int y = minY; y <= maxY; y++) for (int x = minX; x <= maxX; x++) orig[(y - minY) * (maxX - minX + 1) + (x - minX)] = Heights[y * w + x];
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    float d = (float)Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d > rr) continue;
                    float wgt = 1f - d / rr; float sum = 0; int cnt = 0;
                    for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) { sum += HeightAt(x + dx, y + dy); cnt++; }
                    Heights[y * w + x] = Clamp01(Heights[y * w + x] + (sum / cnt - Heights[y * w + x]) * Clamp01(strength * wgt * 4f));
                }
            }
            else
            {
                for (int y = (int)cy - r; y <= (int)cy + r; y++)
                for (int x = (int)cx - r; x <= (int)cx + r; x++)
                {
                    if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    float d = (float)Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                    if (d > rr) continue;
                    float wgt = 1f - d / rr; wgt = wgt * wgt;
                    int i = y * w + x;
                    switch (tool)
                    {
                        case TerrainTool.Raise: Heights[i] = Clamp01(Heights[i] + strength * wgt); break;
                        case TerrainTool.Lower: Heights[i] = Clamp01(Heights[i] - strength * wgt); break;
                        case TerrainTool.River:
                            Heights[i] = Clamp01(Heights[i] - strength * wgt * 0.8f);
                            WaterKind[i] = 3; WaterDepth[i] = Math.Max(WaterDepth[i], 0.035f * wgt + 0.01f); break;
                        case TerrainTool.Lake:
                            Heights[i] = Clamp01(Heights[i] - strength * wgt * 0.25f);
                            WaterKind[i] = 2; WaterDepth[i] = Math.Max(WaterDepth[i], 0.04f * wgt + 0.012f); break;
                    }
                }
            }
            RecalculateRegion(minX, minY, maxX, maxY);
        }

        public void RecalculateRegion(int x0, int y0, int x1, int y1)
        {
            int w = Width, h = Height;
            x0 = Clamp(x0, 0, w - 1); y0 = Clamp(y0, 0, h - 1); x1 = Clamp(x1, 0, w - 1); y1 = Clamp(y1, 0, h - 1);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = y * w + x;
                float dx = (HeightAt(x + 1, y) - HeightAt(x - 1, y)) * 0.5f;
                float dy = (HeightAt(x, y + 1) - HeightAt(x, y - 1)) * 0.5f;
                Slope[i] = WaterKind[i] != 0 ? 0f : Clamp01((float)Math.Sqrt(dx * dx + dy * dy) * 22f);
                bool nearWater = false;
                for (int dy2 = -3; dy2 <= 3 && !nearWater; dy2++) for (int dx2 = -3; dx2 <= 3; dx2++)
                {
                    int nx = x + dx2, ny = y + dy2; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    if (WaterKind[ny * w + nx] != 0) { nearWater = true; break; }
                }
                Moisture[i] = Clamp01(BaseMoisture[i] + (nearWater ? 0.22f : 0f) + (1f - Heights[i]) * 0.06f);
                float hh = Heights[i], s = Slope[i], m = Moisture[i];
                BiomeType b = ClassifyOne(hh, s, m, WaterKind[i], PatchMask != null ? PatchMask[i] : (byte)0);
                Biomes[i] = (byte)b;
                Buildable[i] = (b == BiomeType.Plain || b == BiomeType.Grassland) && s < 0.35f && hh > SeaLevel + 0.04f && hh < 0.68f && !nearWater;
            }
        }

        private const int MagicV1 = 0x54455231; // TERR1：旧版方形地图（单一边长）
        private const int MagicV2 = 0x54455232; // TERR2：Width / Height 独立（支持长方形）
        private const int MagicV3 = 0x54455233; // TERR3：Width / Height + 地貌占比阈值（湿地/森林/草地）
        private const int MagicV4 = 0x54455234; // TERR4：Width / Height + 地貌占比阈值（含山地）
        private const int MagicV5 = 0x54455235; // TERR5：在 TERR4 基础上增加 森林/湿地斑块标记
        private const int MagicV6 = 0x54455236; // TERR6：在 TERR5 基础上增加 沙滩阈值

        public void Save(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(fs))
            {
                w.Write(MagicV6); w.Write(Seed); w.Write(Width); w.Write(Height);
                w.Write(WetlandThreshold); w.Write(ForestThreshold); w.Write(GrassThreshold); w.Write(MountainThreshold); w.Write(BeachThreshold);
                for (int i = 0; i < Heights.Length; i++) w.Write(Heights[i]);
                for (int i = 0; i < WaterDepth.Length; i++) w.Write(WaterDepth[i]);
                for (int i = 0; i < Slope.Length; i++) w.Write(Slope[i]);
                for (int i = 0; i < Moisture.Length; i++) w.Write(Moisture[i]);
                for (int i = 0; i < BaseMoisture.Length; i++) w.Write(BaseMoisture[i]);
                w.Write(WaterKind); w.Write(Biomes);
                for (int i = 0; i < Buildable.Length; i++) w.Write(Buildable[i]);
                w.Write(PatchMask != null ? (byte)1 : (byte)0);
                if (PatchMask != null) w.Write(PatchMask);
            }
        }

        public static ProceduralTerrain Load(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (var r = new BinaryReader(fs))
            {
                int magic = r.ReadInt32();
                int seed, width, height;
                var t = new ProceduralTerrain();
                if (magic == MagicV6)
                {
                    seed = r.ReadInt32(); width = r.ReadInt32(); height = r.ReadInt32();
                    t.WetlandThreshold = r.ReadSingle(); t.ForestThreshold = r.ReadSingle(); t.GrassThreshold = r.ReadSingle(); t.MountainThreshold = r.ReadSingle(); t.BeachThreshold = r.ReadSingle();
                    t.Seed = seed; t.Width = width; t.Height = height;
                }
                else if (magic == MagicV5)
                {
                    seed = r.ReadInt32(); width = r.ReadInt32(); height = r.ReadInt32();
                    t.WetlandThreshold = r.ReadSingle(); t.ForestThreshold = r.ReadSingle(); t.GrassThreshold = r.ReadSingle(); t.MountainThreshold = r.ReadSingle();
                    t.Seed = seed; t.Width = width; t.Height = height;
                }
                else if (magic == MagicV4)
                {
                    seed = r.ReadInt32(); width = r.ReadInt32(); height = r.ReadInt32();
                    t.WetlandThreshold = r.ReadSingle(); t.ForestThreshold = r.ReadSingle(); t.GrassThreshold = r.ReadSingle(); t.MountainThreshold = r.ReadSingle();
                    t.Seed = seed; t.Width = width; t.Height = height;
                }
                else if (magic == MagicV3)
                {
                    seed = r.ReadInt32(); width = r.ReadInt32(); height = r.ReadInt32();
                    t.WetlandThreshold = r.ReadSingle(); t.ForestThreshold = r.ReadSingle(); t.GrassThreshold = r.ReadSingle();
                    t.Seed = seed; t.Width = width; t.Height = height;
                }
                else if (magic == MagicV2) { seed = r.ReadInt32(); width = r.ReadInt32(); height = r.ReadInt32(); t.Seed = seed; t.Width = width; t.Height = height; }
                else if (magic == MagicV1) { seed = r.ReadInt32(); width = height = r.ReadInt32(); t.Seed = seed; t.Width = width; t.Height = height; }
                else throw new InvalidDataException("不是有效的地形存档");
                int total = width * height;
                t.Heights = new float[total]; for (int i = 0; i < total; i++) t.Heights[i] = r.ReadSingle();
                t.WaterDepth = new float[total]; for (int i = 0; i < total; i++) t.WaterDepth[i] = r.ReadSingle();
                t.Slope = new float[total]; for (int i = 0; i < total; i++) t.Slope[i] = r.ReadSingle();
                t.Moisture = new float[total]; for (int i = 0; i < total; i++) t.Moisture[i] = r.ReadSingle();
                t.BaseMoisture = new float[total]; for (int i = 0; i < total; i++) t.BaseMoisture[i] = r.ReadSingle();
                t.WaterKind = r.ReadBytes(total); t.Biomes = r.ReadBytes(total);
                t.Buildable = new bool[total]; for (int i = 0; i < total; i++) t.Buildable[i] = r.ReadBoolean();
                if ((magic == MagicV5 || magic == MagicV6) && r.ReadByte() == 1) t.PatchMask = r.ReadBytes(total);
                return t;
            }
        }
    }

    public struct Perlin
    {
        private int[] perm;
        public Perlin(int seed)
        {
            perm = new int[512];
            var p = new int[256]; for (int i = 0; i < 256; i++) p[i] = i;
            uint s = (uint)seed; if (s == 0) s = 0x9E3779B9u;
            for (int i = 255; i > 0; i--)
            {
                s ^= s << 13; s ^= s >> 17; s ^= s << 5;
                int j = (int)(s % (uint)(i + 1)); int tmp = p[i]; p[i] = p[j]; p[j] = tmp;
            }
            for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
        }
        private static float Fade(float t) { return t * t * t * (t * (t * 6f - 15f) + 10f); }
        private static float Grad(int hash, float x, float y)
        {
            switch (hash & 7)
            {
                case 0: return x + y; case 1: return -x + y; case 2: return x - y; case 3: return -x - y;
                case 4: return x; case 5: return -x; case 6: return y; default: return -y;
            }
        }
        public float Noise(float x, float y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float xf = x - xi, yf = y - yi; int X = xi & 255, Y = yi & 255;
            float u = Fade(xf), v = Fade(yf);
            int aa = perm[perm[X] + Y], ab = perm[perm[X] + Y + 1], ba = perm[perm[X + 1] + Y], bb = perm[perm[X + 1] + Y + 1];
            float x1 = Grad(aa, xf, yf) + u * (Grad(ba, xf - 1, yf) - Grad(aa, xf, yf));
            float x2 = Grad(ab, xf, yf - 1) + u * (Grad(bb, xf - 1, yf - 1) - Grad(ab, xf, yf - 1));
            return x1 + v * (x2 - x1);
        }
    }
}
