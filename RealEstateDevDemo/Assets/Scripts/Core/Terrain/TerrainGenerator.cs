using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    // 程序化地形生成参数（可在 TerrainLab 中调节）
    public class TerrainGenParams
    {
        public float PlainRatio = 0.641f;      // 平原占比
        public float HillRatio = 0.152f;      // 丘陵占比（默认参数集：平原 0.641 / 丘陵 0.152 / 山脉 0.137）
        public float MountainRatio = 0.137f;  // 山脉占比
        public float PlainAmplitude = 0.030f; // 平原起伏幅度（高度场 0..1 单位）
        public float HillAmplitude = 0.14f;   // 丘陵起伏幅度
        public int HillCount = 5;             // 丘陵个数（0 = 按区域密度自动铺满；>0 = 指定个数的独立缓坡丘陵，个数少时单个更大）
        public float MountainHeight = 0.48f;  // 山脉相对高度
        public int MountainRangeCount = 2;    // 山脉条数（1 = 一条连绵山脊带；>1 = 多条彼此独立的连绵山脉）
        // 河流四种情形比例（源头 → 河口）：山脉→大海 / 山脉→湖泊 / 湖泊→大海 / 湖泊→湖泊，自动归一化，默认各 25%
        public float RiverMountainToSeaRatio = 0.25f;
        public float RiverMountainToLakeRatio = 0.25f;
        public float RiverLakeToSeaRatio = 0.25f;
        public float RiverLakeToLakeRatio = 0.25f;
        public float RiverWidth = 8f;         // 河口最大半宽（格）
        public float RiverRatio = 0.005f;     // 河流占比（占全图，河道面积占全图比例）
        public int RiverCount = 4;            // 河流条数（0 = 按河流占比自动决定；>0 = 按条数生成，忽略河流占比）
        public int LakeCount = 3;             // 湖泊个数（0 = 按湖泊占比自动决定；>0 = 按个数生成，忽略湖泊占比）
        public float CoastSlope = 0.10f;      // 海岸过渡宽度（越大越平缓）
        public float SeaRatio = 0.14f;        // 海洋占比（占全图）
        public float LakeRatio = 0.007f;      // 湖泊占比（占全图）
        public float WetlandRatio = 0.004f;   // 湿地占比（占陆地，陆地地貌 6 项归一化）
        public float MountainBiomeRatio = 0.080f; // 山地（地貌）占比（占陆地）
        public float ForestRatio = 0.097f;    // 森林占比（占陆地，若设置了森林块数则为其总面积）
        public int ForestPatchCount = 2;      // 森林块数（0 = 按湿度阈值自然分布；>0 = 生成指定块数的独立森林斑块）
        public int WetlandPatchCount = 1;     // 湿地块数（0 = 按阈值自然分布；>0 = 生成指定块数的独立湿地斑块）
        public float GrassRatio = 0.390f;     // 草地占比（占陆地）
        public float PlainBiomeRatio = 0.557f; // 平原占比（占陆地；6 项归一化后其余为平原）
        public float BeachRatio = 0.014f;     // 沙滩占比（占陆地，6 项归一化；只出现在沿海紧邻海洋的岸线，需有海洋）
        public float MaxSlopeStep = 0.03f;    // 相邻格最大高差（坡度约束）
        public int SmoothPasses = 2;          // 高斯滤波次数
        public TerrainGenParams Clone() { return (TerrainGenParams)MemberwiseClone(); }
    }

    // 基于地形分类 + 区域权重掩码 + 多层高度场融合的程序化地形生成
    // 支持任意长方形地图（Width × Height，每边 ≥ 64）；所有地貌特征均以“格”为固定尺度，
    // 因此不同尺寸地图只是同一地貌风格的不同范围，格子分辨率不变。
    // 流程：Voronoi/噪声分区 → 分区权重掩码 → 平原/丘陵/山脉独立高度场 → 权重融合 → 高斯滤波
    //       → 海岸 Smoothstep 过渡 → 坡度约束/高度范围限制 → Spline 河道下切 → 湖盆 → 水系分类 → 地貌重算
    public static class ProceduralTerrainFactory
    {
        public const float PlainBase = 0.36f;   // 平原基准高度（高于海平面 SeaLevel=0.30）
        private const float DeepFloor = 0.07f;  // 深海海底高度
        private const float ValleySlope = 0.003f; // 河岸缓坡：每远离河道 1 格抬升 0.003（约 15° 以内），与河床边缘高度连续
        private const float ValleyRange = 70f;   // 河谷影响范围（格）
        private const float RegionCellSpan = 78f; // Voronoi 站点平均间距（格）
        private const float MountainWarpCells = 77f; // 山脉域扭曲幅度（格）
        private const float MountainScoreFloor = 0.50f; // 山地地貌得分下限（≈平原基准 0.36 + 0.14）

        private struct Pt { public float X, Y; }
        private struct Outlet { public float LakeX, LakeY, Surf; public int OutX, OutY; } // 湖泊溢流出口
        private struct Rng
        {
            private uint s;
            public Rng(int seed) { s = (uint)seed; if (s == 0) s = 0x9E3779B9u; }
            private uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
            public float Float() { return (Next() & 0xFFFFFFu) / 16777215f; }
            public float Range(float a, float b) { return a + Float() * (b - a); }
            public int Range(int a, int b) { return a + (int)(Float() * (b - a)); }
        }

        public static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
        public static float SmoothStep(float a, float b, float x)
        {
            if (Math.Abs(b - a) < 1e-6f) return x < a ? 0f : 1f;
            float t = Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t);
        }
        public static float Fbm(Perlin p, float x, float y, int octaves, float lacunarity, float gain)
        {
            float amp = 1f, freq = 1f, sum = 0f, norm = 0f;
            for (int i = 0; i < octaves; i++) { sum += p.Noise(x * freq, y * freq) * amp; norm += amp; amp *= gain; freq *= lacunarity; }
            return Clamp01((sum / norm) * 0.5f + 0.5f);
        }

        // Ridged Multifractal：山脊、山峰与多尺度层次
        public static float RidgedMultifractal(Perlin p, float x, float y, int octaves, float lacunarity, float gain, float offset)
        {
            float sum = 0f, amp = 1f, freq = 1f, weight = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                float n = offset - Math.Abs(p.Noise(x * freq, y * freq));
                if (n < 0f) n = 0f;
                n *= n;
                n *= weight;
                weight = Clamp01(n * 2.0f);
                sum += n * amp; norm += amp;
                amp *= gain; freq *= lacunarity;
            }
            return Clamp01((sum / norm) * 1.35f);
        }

        private static Pt CatmullRom(Pt p0, Pt p1, Pt p2, Pt p3, float t)
        {
            float t2 = t * t, t3 = t2 * t;
            return new Pt
            {
                X = 0.5f * ((2f * p1.X) + (-p0.X + p2.X) * t + (2f * p0.X - 5f * p1.X + 4f * p2.X - p3.X) * t2 + (-p0.X + 3f * p1.X - 3f * p2.X + p3.X) * t3),
                Y = 0.5f * ((2f * p1.Y) + (-p0.Y + p2.Y) * t + (2f * p0.Y - 5f * p1.Y + 4f * p2.Y - p3.Y) * t2 + (-p0.Y + 3f * p1.Y - 3f * p2.Y + p3.Y) * t3)
            };
        }
        private static float Dist(Pt a, Pt b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

        public static ProceduralTerrain Generate(int seed, int size = 512, TerrainGenParams gen = null)
        {
            return Generate(seed, size, size, gen);
        }

        public static ProceduralTerrain Generate(int seed, int width, int height, TerrainGenParams gen = null, Action<float, string> progress = null)
        {
            if (gen == null) gen = new TerrainGenParams(); else gen = gen.Clone();
            if (progress != null) progress(0.01f, "初始化地形数据");
            if (width < 64) width = 64;
            if (height < 64) height = 64;
            int w = width, h = height, total = w * h;
            var t = new ProceduralTerrain { Seed = seed, Width = w, Height = h, GenParams = gen };
            t.Heights = new float[total]; t.WaterDepth = new float[total]; t.WaterKind = new byte[total];
            t.Slope = new float[total]; t.Moisture = new float[total]; t.BaseMoisture = new float[total];
            t.Biomes = new byte[total]; t.Buildable = new bool[total]; t.Region = new byte[total];

            var pPlain = new Perlin(seed * 7919 + 13);
            var pHill = new Perlin(seed * 104729 + 71);
            var pWarpA = new Perlin(seed * 1299709 + 17);
            var pWarpB = new Perlin(seed * 15485863 + 29);
            var pRidge = new Perlin(seed * 32452843 + 53);
            var pMoist = new Perlin(seed * 49979687 + 61);
            var pCoast = new Perlin(seed * 86028121 + 83);
            var pShape = new Perlin(seed * 982451653 + 97);
            var rng = new Rng(unchecked(seed * 73856093 ^ 0x5bd1e995));

            // ---------- 1. Voronoi + 噪声扰动分区：平原 / 丘陵 / 山脉 权重掩码（局部 3×3 站点查询，O(1)/像素） ----------
            var rf = new RegionField(w, h, ref rng, pWarpA, pWarpB, gen);
            if (progress != null) progress(0.08f, "Voronoi 分区（平原 / 丘陵 / 山脉）");

            // ---------- 2. 丘陵高斯凸起累加（特征尺度固定为格） ----------
            var hillAdd = new float[total];
            int hillAuto = Math.Max(10, (int)(total / (64f * 64f) * 0.85f));
            bool hillCountMode = gen.HillCount > 0;
            int hillTarget = hillCountMode ? Math.Min(gen.HillCount, 400) : hillAuto;
            // 指定个数时按“丘陵总覆盖面积近似不变”放大单个丘陵宽度：σ × sqrt(自动个数 / 指定个数)
            float hillSigmaScale = hillCountMode ? (float)Math.Sqrt(hillAuto / (float)hillTarget) : 1f;
            if (hillSigmaScale < 1f) hillSigmaScale = 1f;
            var hillCenters = new List<Pt>();
            int placed = 0;
            int hillTries = hillCountMode ? hillTarget * 400 : hillTarget * 12;
            for (int tries = 0; tries < hillTries && placed < hillTarget; tries++)
            {
                float cx = rng.Range(0f, w - 1f), cy = rng.Range(0f, h - 1f);
                float ma, mb, mc; rf.MaskAt(cx, cy, out ma, out mb, out mc);
                if (mb < 0.35f) continue;
                // 缓坡丘陵：高斯包更宽更平缓（σ 20~44 格、幅度 0.30~0.80）
                float sigma = rng.Range(20f, 44f) * hillSigmaScale;
                if (sigma > 140f) sigma = 140f;
                float amp = rng.Range(0.30f, 0.80f);
                if (hillCountMode && hillCenters.Count > 0)
                {
                    // 指定个数时让各丘陵彼此分开：与已有丘陵中心保持间距（放不下时逐步放宽）
                    float minDist = sigma * (tries < hillTries * 0.5f ? 2.0f : tries < hillTries * 0.8f ? 1.2f : 0.6f);
                    bool close = false;
                    for (int k = 0; k < hillCenters.Count; k++)
                    {
                        float dxk = hillCenters[k].X - cx, dyk = hillCenters[k].Y - cy;
                        if (dxk * dxk + dyk * dyk < minDist * minDist) { close = true; break; }
                    }
                    if (close) continue;
                }
                int rad = (int)(sigma * 2.4f);
                int x0 = Math.Max(0, (int)cx - rad), x1 = Math.Min(w - 1, (int)cx + rad);
                int y0 = Math.Max(0, (int)cy - rad), y1 = Math.Min(h - 1, (int)cy + rad);
                float inv2s2 = 1f / (2f * sigma * sigma);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - cx, dy = y - cy;
                    float d2 = (dx * dx + dy * dy) * inv2s2;
                    if (d2 > 2.9f) continue;
                    hillAdd[y * w + x] += amp * (float)Math.Exp(-d2);
                }
                hillCenters.Add(new Pt { X = cx, Y = cy });
                placed++;
            }
            t.HillActual = placed;
            if (progress != null) progress(0.18f, "丘陵高斯凸起");

            // ---------- 3. 三类独立高度场 + 权重融合 ----------
            var landH = new float[total];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float ma, mb, mc; rf.MaskAt(x, y, out ma, out mb, out mc);
                t.Region[i] = rf.Dominant(ma, mb, mc);
                float fx = x, fy = y;
                // 平原：低频 Perlin，保持大面积平坦
                float plainF = Fbm(pPlain, fx * 0.0045f + 3.7f, fy * 0.0045f + 9.2f, 3, 2.0f, 0.5f);
                float plainH = PlainBase + (plainF - 0.5f) * 2f * gen.PlainAmplitude;
                float hh = plainH * ma;
                if (mb > 0.003f)
                {
                    // 丘陵：高斯凸起 + 低频 FBM 调制
                    float f = Fbm(pHill, fx * 0.006f + 1.9f, fy * 0.006f + 5.4f, 3, 2.0f, 0.5f);
                    // 平滑饱和（1 - e^-x）：多个高斯包叠加也不会形成陡峭尖包
                    float bump = 1f - (float)Math.Exp(-hillAdd[i]);
                    float hillH = PlainBase + 0.012f + gen.HillAmplitude * bump * (0.70f + 0.60f * f) + (plainF - 0.5f) * gen.PlainAmplitude;
                    hh += hillH * mb;
                }
                if (mc > 0.003f)
                {
                    // 山脉：Domain Warping + Ridged Multifractal + FBM 细节
                    float wx = fx + (Fbm(pWarpA, fx * 0.0065f + 7.3f, fy * 0.0065f + 1.7f, 2, 2.0f, 0.5f) - 0.5f) * 2f * MountainWarpCells;
                    float wy = fy + (Fbm(pWarpB, fx * 0.0065f + 3.1f, fy * 0.0065f + 9.4f, 2, 2.0f, 0.5f) - 0.5f) * 2f * MountainWarpCells;
                    float ridged = RidgedMultifractal(pRidge, wx * 0.0115f + 4.1f, wy * 0.0115f + 6.3f, 5, 2.05f, 0.5f, 1.0f);
                    float detail = Fbm(pRidge, wx * 0.0125f + 2.2f, wy * 0.0125f + 8.8f, 4, 2.0f, 0.5f);
                    float ridgeH = Clamp01(ridged * (0.72f + 0.56f * detail));
                    // 峰顶收尖：相对压低山腰、保留峰顶高度，使每座山峰顶端略尖
                    ridgeH = Clamp01(ridgeH * (0.72f + 0.36f * ridgeH * ridgeH) * 1.04f);
                    float mountainH = PlainBase + 0.07f + gen.MountainHeight * ridgeH;
                    hh += mountainH * mc;
                }
                landH[i] = hh;
                t.BaseMoisture[i] = Fbm(pMoist, fx * 0.0042f + 7.1f, fy * 0.0042f + 2.3f, 3, 2.0f, 0.5f);
            }

            CleanMountainRegion(t, w, h, gen.MountainRangeCount > 1 ? Math.Min(gen.MountainRangeCount, 64) : 1);
            if (progress != null) progress(0.36f, "三类高度场融合 + 山脉清理");

            // ---------- 4. 高斯滤波 + 平原额外平坦化（复用 hillAdd 作为缓冲） ----------
            var tmp = new float[total];
            if (gen.SmoothPasses > 0) GaussianBlur(landH, tmp, w, h, gen.SmoothPasses);
            var flat = hillAdd;
            Array.Copy(landH, flat, total);
            GaussianBlur(flat, tmp, w, h, 3);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                float ma, mb, mc; rf.MaskAt(x, y, out ma, out mb, out mc);
                if (ma > 0.01f) landH[i] = landH[i] + (flat[i] - landH[i]) * ma;
            }

            if (progress != null) progress(0.44f, "高斯滤波 + 平原平坦化");

            // ---------- 5. 海岸线：海平面约束 + Smoothstep 陆地/浅海/深海过渡（复用 tmp 作为大陆度场 G） ----------
            var G = tmp;
            for (int y = 0; y < h; y++)
            {
                float ey = Math.Min(y, h - 1 - y) / (h * 0.5f);
                for (int x = 0; x < w; x++)
                {
                    float ex = Math.Min(x, w - 1 - x) / (w * 0.5f);
                    float edge = Math.Min(ex, ey);
                    float f = Fbm(pCoast, x * 0.0055f + 4.4f, y * 0.0055f + 6.6f, 4, 2.0f, 0.5f);
                    float rim = 1f - SmoothStep(0f, 0.16f, edge); // 地图外缘更容易入海
                    G[y * w + x] = 0.5f + (f - 0.5f) * 1.45f - rim * 0.40f;
                }
            }
            float seaRatio = Math.Max(0f, Math.Min(0.85f, gen.SeaRatio));
            float T = seaRatio <= 0.0001f ? -10f : Quantile(G, total, seaRatio);
            float shore = t.SeaLevel - 0.006f;
            float coastBand = Math.Max(12f, gen.CoastSlope * 420f);  // 海岸过渡带宽度（格）：平原→沙滩→浅海→深海连续缓坡（默认 0.10 → 42 格）
            float seaDepthBand = coastBand * 2.4f;                    // 浅海 → 深海过渡宽度（格）
            // 海洋 = 与地图边界连通的 g < T 区域；被陆地围住的内陆低洼不算海洋
            var seaConn = new bool[total];
            var sq = new Queue<int>();
            for (int x = 0; x < w; x++)
            {
                int i0 = x, i1 = (h - 1) * w + x;
                if (G[i0] < T && !seaConn[i0]) { seaConn[i0] = true; sq.Enqueue(i0); }
                if (G[i1] < T && !seaConn[i1]) { seaConn[i1] = true; sq.Enqueue(i1); }
            }
            for (int y = 0; y < h; y++)
            {
                int i0 = y * w, i1 = y * w + w - 1;
                if (G[i0] < T && !seaConn[i0]) { seaConn[i0] = true; sq.Enqueue(i0); }
                if (G[i1] < T && !seaConn[i1]) { seaConn[i1] = true; sq.Enqueue(i1); }
            }
            while (sq.Count > 0)
            {
                int cur = sq.Dequeue(); int x = cur % w, y = cur / w;
                if (x > 0) { int ni = cur - 1; if (G[ni] < T && !seaConn[ni]) { seaConn[ni] = true; sq.Enqueue(ni); } }
                if (x < w - 1) { int ni = cur + 1; if (G[ni] < T && !seaConn[ni]) { seaConn[ni] = true; sq.Enqueue(ni); } }
                if (y > 0) { int ni = cur - w; if (G[ni] < T && !seaConn[ni]) { seaConn[ni] = true; sq.Enqueue(ni); } }
                if (y < h - 1) { int ni = cur + w; if (G[ni] < T && !seaConn[ni]) { seaConn[ni] = true; sq.Enqueue(ni); } }
            }
            // 陆地到连通海洋的距离（格）：只有海边 coastBand 格内做海滩过渡，其余直接为陆地高度场 —— 内陆不会再出现低洼坑环
            var distSea = new int[total];
            var dq = new Queue<int>();
            for (int i = 0; i < total; i++) { if (seaConn[i]) { distSea[i] = 0; dq.Enqueue(i); } else distSea[i] = -1; }
            int bandLimit = (int)Math.Ceiling(coastBand) + 1;
            while (dq.Count > 0)
            {
                int cur = dq.Dequeue(); int d = distSea[cur];
                if (d >= bandLimit) continue;
                int x = cur % w, y = cur / w;
                if (x > 0) { int ni = cur - 1; if (distSea[ni] < 0) { distSea[ni] = d + 1; dq.Enqueue(ni); } }
                if (x < w - 1) { int ni = cur + 1; if (distSea[ni] < 0) { distSea[ni] = d + 1; dq.Enqueue(ni); } }
                if (y > 0) { int ni = cur - w; if (distSea[ni] < 0) { distSea[ni] = d + 1; dq.Enqueue(ni); } }
                if (y < h - 1) { int ni = cur + w; if (distSea[ni] < 0) { distSea[ni] = d + 1; dq.Enqueue(ni); } }
            }
            for (int i = 0; i < total; i++)
            {
                if (seaConn[i]) continue;
                int ds = distSea[i];
                float landB = ds < 0 ? 1f : SmoothStep(0f, coastBand, ds);
                t.Heights[i] = shore + (landH[i] - shore) * landB;
            }
            // 海洋深度：按海上格到最近陆地的距离由浅海过渡到深海
            var distLand = new int[total];
            var lq = new Queue<int>();
            for (int i = 0; i < total; i++)
            {
                distLand[i] = seaConn[i] ? -1 : 0;
            }
            for (int i = 0; i < total; i++)
            {
                if (!seaConn[i]) continue;
                int x = i % w, y = i / w;
                bool adjLand = (x > 0 && !seaConn[i - 1]) || (x < w - 1 && !seaConn[i + 1]) || (y > 0 && !seaConn[i - w]) || (y < h - 1 && !seaConn[i + w]);
                if (adjLand) { distLand[i] = 1; lq.Enqueue(i); }
            }
            int depthLimit = (int)Math.Ceiling(seaDepthBand) + 2;
            while (lq.Count > 0)
            {
                int cur = lq.Dequeue(); int d = distLand[cur];
                if (d >= depthLimit) continue;
                int x = cur % w, y = cur / w;
                if (x > 0) { int ni = cur - 1; if (seaConn[ni] && distLand[ni] < 0) { distLand[ni] = d + 1; lq.Enqueue(ni); } }
                if (x < w - 1) { int ni = cur + 1; if (seaConn[ni] && distLand[ni] < 0) { distLand[ni] = d + 1; lq.Enqueue(ni); } }
                if (y > 0) { int ni = cur - w; if (seaConn[ni] && distLand[ni] < 0) { distLand[ni] = d + 1; lq.Enqueue(ni); } }
                if (y < h - 1) { int ni = cur + w; if (seaConn[ni] && distLand[ni] < 0) { distLand[ni] = d + 1; lq.Enqueue(ni); } }
            }
            for (int i = 0; i < total; i++)
            {
                if (!seaConn[i]) continue;
                int dl = distLand[i];
                float seaB = dl <= 0 ? 1f : SmoothStep(0f, seaDepthBand, dl);
                t.Heights[i] = shore + (DeepFloor - shore) * seaB;
            }

            if (progress != null) progress(0.56f, "海岸线海平面过渡");

            // ---------- 6. 坡度约束（消除细碎尖刺）+ 高度范围限制 ----------
            if (gen.MaxSlopeStep > 0f) LimitSlope(t.Heights, w, h, gen.MaxSlopeStep, 2);
            for (int i = 0; i < total; i++) t.Heights[i] = Math.Max(0.03f, Math.Min(0.97f, t.Heights[i]));

            if (progress != null) progress(0.62f, "坡度约束与高度限制");

            // ---------- 7. 先标记海洋 → 生成湖盆（判定溢流出口）→ 构建排水场 → 按规则生成河流 ----------
            for (int i = 0; i < total; i++)
            {
                if (t.Heights[i] < t.SeaLevel) { t.WaterKind[i] = 1; t.WaterDepth[i] = t.SeaLevel - t.Heights[i]; }
            }
            var riverSurf = new float[total]; var riverChan = new bool[total];
            var lakeSurf = new float[total]; var lakeChan = new bool[total];
            var outlets = new List<Outlet>();
            // 湖泊、河流均按面积占比（占全图）生成：以“占比 × 全图面积”为目标湖面 / 河道面积
            if (gen.LakeRatio > 0f || gen.LakeCount > 0) CarveLakes(t, gen, ref rng, pShape, lakeSurf, lakeChan, outlets);
            if (progress != null) progress(0.70f, "湖盆与溢流出口");
            double targetRiverArea = Math.Max(0.0, (double)gen.RiverRatio) * w * h;
            if (targetRiverArea > 0.0 || gen.RiverCount > 0)
            {
                float[] filled; byte[] parentDir;
                BuildDrainage(t.Heights, t.WaterKind, w, h, t.SeaLevel, out filled, out parentDir);
                if (progress != null) progress(0.76f, "排水场构建");
                CarveRivers(t, gen, ref rng, riverSurf, riverChan, lakeChan, lakeSurf, outlets, filled, parentDir, targetRiverArea);
                filled = null; parentDir = null;
            }
            if (progress != null) progress(0.86f, "河流生成");

            // ---------- 8. 最终水系分类：湖盆 / 河道优先，其余低于海平面的格为海洋 ----------
            for (int i = 0; i < total; i++)
            {
                float hh = t.Heights[i];
                if (lakeChan[i] && lakeSurf[i] > hh) { t.WaterKind[i] = 2; t.WaterDepth[i] = lakeSurf[i] - hh; }
                else if (riverChan[i] && riverSurf[i] > hh) { t.WaterKind[i] = 3; t.WaterDepth[i] = riverSurf[i] - hh; }
                else if (hh < t.SeaLevel) { t.WaterKind[i] = 1; t.WaterDepth[i] = t.SeaLevel - hh; }
                else { t.WaterKind[i] = 0; t.WaterDepth[i] = 0f; }
            }

            // 内陆海平面水体（低于海平面但不与地图边界连通）本质上是被陆地围住的湖泊，归为湖泊类别
            {
                var oceanConn = new bool[total];
                var oq = new Queue<int>();
                for (int x = 0; x < w; x++)
                {
                    int i0 = x, i1 = (h - 1) * w + x;
                    if (t.WaterKind[i0] == 1 && !oceanConn[i0]) { oceanConn[i0] = true; oq.Enqueue(i0); }
                    if (t.WaterKind[i1] == 1 && !oceanConn[i1]) { oceanConn[i1] = true; oq.Enqueue(i1); }
                }
                for (int y = 0; y < h; y++)
                {
                    int i0 = y * w, i1 = y * w + w - 1;
                    if (t.WaterKind[i0] == 1 && !oceanConn[i0]) { oceanConn[i0] = true; oq.Enqueue(i0); }
                    if (t.WaterKind[i1] == 1 && !oceanConn[i1]) { oceanConn[i1] = true; oq.Enqueue(i1); }
                }
                while (oq.Count > 0)
                {
                    int cur = oq.Dequeue(); int x = cur % w, y = cur / w;
                    if (x > 0) { int ni = cur - 1; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; oq.Enqueue(ni); } }
                    if (x < w - 1) { int ni = cur + 1; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; oq.Enqueue(ni); } }
                    if (y > 0) { int ni = cur - w; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; oq.Enqueue(ni); } }
                    if (y < h - 1) { int ni = cur + w; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; oq.Enqueue(ni); } }
                }
                // 不与地图边界连通的内陆水体：>=3 格的算内陆封闭水体（按湖泊着色）；1~2 格的按陆地填平，避免出现零星小水点
                var comp = new List<int>(64); var cq = new Queue<int>();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 1 || oceanConn[i]) continue;
                    comp.Clear(); cq.Clear(); cq.Enqueue(i); oceanConn[i] = true;
                    while (cq.Count > 0)
                    {
                        int cur = cq.Dequeue(); comp.Add(cur); int x = cur % w, y = cur / w;
                        if (x > 0) { int ni = cur - 1; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; cq.Enqueue(ni); } }
                        if (x < w - 1) { int ni = cur + 1; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; cq.Enqueue(ni); } }
                        if (y > 0) { int ni = cur - w; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; cq.Enqueue(ni); } }
                        if (y < h - 1) { int ni = cur + w; if (t.WaterKind[ni] == 1 && !oceanConn[ni]) { oceanConn[ni] = true; cq.Enqueue(ni); } }
                    }
                    if (comp.Count >= 3)
                    {
                        for (int q = 0; q < comp.Count; q++) t.WaterKind[comp[q]] = 4;
                    }
                    else
                    {
                        for (int q = 0; q < comp.Count; q++)
                        {
                            int idx = comp[q];
                            t.WaterKind[idx] = 0; t.WaterDepth[idx] = 0f;
                            if (t.Heights[idx] < t.SeaLevel + 0.008f) t.Heights[idx] = t.SeaLevel + 0.008f;
                        }
                    }
                }
            }

            // 释放生成阶段的临时缓冲，降低大图内存峰值
            hillAdd = null; landH = null; tmp = null; flat = null; G = null;
            riverSurf = null; lakeSurf = null; riverChan = null; lakeChan = null;

            if (progress != null) progress(0.90f, "水系分类（海洋 / 湖泊 / 河流）");
            t.RecalculateAll();
            // ---------- 9. 按“地貌占比”参数校准湿地 / 森林 / 草地阈值，再重新分类 ----------
            if (progress != null) progress(0.93f, "地貌阈值校准");
            CalibrateBiomeThresholds(t, gen, ref rng);
            t.ClassifyBiomes();
            if (progress != null) progress(0.97f, "地貌分类与连通块统计");
            // 实际连通块统计（状态页显示）：湖体（2 湖盆 + 4 内陆封闭水体）/ 森林块 / 湿地块
            t.MountainRangeActual = CountRegions(t.Region, w, h, 2, 2);
            t.LakeActual = CountRegions(t.WaterKind, w, h, 2, 4);
            t.ForestPatchActual = CountRegions(t.Biomes, w, h, (byte)BiomeType.Forest, (byte)BiomeType.Forest);
            t.WetlandPatchActual = CountRegions(t.Biomes, w, h, (byte)BiomeType.Wetland, (byte)BiomeType.Wetland);
            if (progress != null) progress(1.0f, "完成");
            return t;
        }

        // 清理“山脉区”连通块：域扭曲 / 站点抖动可能把同一条山脉切成细碎小块，只保留面积最大的 keep 块，其余小块改回平原 / 丘陵标记
        private static void CleanMountainRegion(ProceduralTerrain t, int w, int h, int keep)
        {
            int total = w * h;
            var seen = new bool[total];
            var comps = new List<List<int>>();
            var q = new Queue<int>();
            for (int i = 0; i < total; i++)
            {
                if (seen[i] || t.Region[i] != 2) continue;
                var cells = new List<int>();
                q.Clear(); q.Enqueue(i); seen[i] = true;
                while (q.Count > 0)
                {
                    int c = q.Dequeue(); cells.Add(c); int x = c % w, y = c / w;
                    if (x > 0) { int ni = c - 1; if (!seen[ni] && t.Region[ni] == 2) { seen[ni] = true; q.Enqueue(ni); } }
                    if (x < w - 1) { int ni = c + 1; if (!seen[ni] && t.Region[ni] == 2) { seen[ni] = true; q.Enqueue(ni); } }
                    if (y > 0) { int ni = c - w; if (!seen[ni] && t.Region[ni] == 2) { seen[ni] = true; q.Enqueue(ni); } }
                    if (y < h - 1) { int ni = c + w; if (!seen[ni] && t.Region[ni] == 2) { seen[ni] = true; q.Enqueue(ni); } }
                }
                comps.Add(cells);
            }
            if (comps.Count <= keep) return;
            comps.Sort((a, b) => b.Count.CompareTo(a.Count));
            for (int k = keep; k < comps.Count; k++)
            {
                var cells = comps[k];
                for (int q2 = 0; q2 < cells.Count; q2++)
                {
                    int c = cells[q2]; int x = c % w, y = c / w;
                    int c0 = 0, c1 = 0;
                    if (x > 0 && t.Region[c - 1] != 2) { if (t.Region[c - 1] == 1) c1++; else c0++; }
                    if (x < w - 1 && t.Region[c + 1] != 2) { if (t.Region[c + 1] == 1) c1++; else c0++; }
                    if (y > 0 && t.Region[c - w] != 2) { if (t.Region[c - w] == 1) c1++; else c0++; }
                    if (y < h - 1 && t.Region[c + w] != 2) { if (t.Region[c + w] == 1) c1++; else c0++; }
                    t.Region[c] = (byte)(c1 > c0 ? 1 : 0);
                }
            }
        }

        // 该格本身或其 8 邻域是否属于森林 / 湿地斑块
        private static bool IsNearPatch8(byte[] patch, int i, int w, int h)
        {
            if (patch == null) return false;
            int x = i % w, y = i / w;
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy; if (ny < 0 || ny >= h) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx; if (nx < 0 || nx >= w) continue;
                    if ((patch[ny * w + nx] & 3) != 0) return true;
                }
            }
            return false;
        }

        private static bool NearPatch8(byte[] patch, int cx, int cy, int w, int h)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = cy + dy; if (ny < 0 || ny >= h) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx; if (nx < 0 || nx >= w) continue;
                    if ((patch[ny * w + nx] & 3) != 0) return true;
                }
            }
            return false;
        }

        // 统计值为 a 或 b 的格子的 4 邻域连通块数
        private static int CountRegions(byte[] map, int w, int h, byte a, byte b)
        {
            int total = w * h; var seen = new bool[total]; var q = new Queue<int>(); int comps = 0;
            for (int i = 0; i < total; i++)
            {
                if (seen[i]) continue;
                byte v = map[i]; if (v != a && v != b) continue;
                comps++; q.Clear(); q.Enqueue(i); seen[i] = true;
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); int x = cur % w, y = cur / w;
                    if (x > 0) { int ni = cur - 1; if (!seen[ni] && (map[ni] == a || map[ni] == b)) { seen[ni] = true; q.Enqueue(ni); } }
                    if (x < w - 1) { int ni = cur + 1; if (!seen[ni] && (map[ni] == a || map[ni] == b)) { seen[ni] = true; q.Enqueue(ni); } }
                    if (y > 0) { int ni = cur - w; if (!seen[ni] && (map[ni] == a || map[ni] == b)) { seen[ni] = true; q.Enqueue(ni); } }
                    if (y < h - 1) { int ni = cur + w; if (!seen[ni] && (map[ni] == a || map[ni] == b)) { seen[ni] = true; q.Enqueue(ni); } }
                }
            }
            return comps;
        }

        // 按“陆地地貌占比”参数校准 山地 / 沙滩 / 湿地 / 森林 / 草地 阈值（分位阈值），使实际占比接近用户设定
        // 陆地 = 非水域格；湿地/山地/森林/草地/平原/沙滩 六项占比先归一化，平原 = 剩余陆地
        // 若设置了“森林块数 / 湿地块数”> 0：对应地貌改为按指定块数生成独立斑块（每块面积 = 占比总面积 ÷ 块数）
        // 沙滩只出现在沿海（紧邻海洋的岸线 10 格内）干燥低平处，需要海洋存在（湖泊 / 河流岸边不算）
        private static void CalibrateBiomeThresholds(ProceduralTerrain t, TerrainGenParams gen, ref Rng rng)
        {
            int w = t.Width, h = t.Height, total = w * h;
            int land = 0;
            for (int i = 0; i < total; i++) if (t.WaterKind[i] == 0) land++;
            float wR = Math.Max(0f, gen.WetlandRatio), mR = Math.Max(0f, gen.MountainBiomeRatio), fR = Math.Max(0f, gen.ForestRatio), gR = Math.Max(0f, gen.GrassRatio), pR = Math.Max(0f, gen.PlainBiomeRatio), dR = Math.Max(0f, gen.BeachRatio);
            float sum = wR + mR + fR + gR + pR + dR;
            if (sum < 1e-4f) { wR = 0.025f; mR = 0.17f; fR = 0.12f; gR = 0.30f; pR = 0.385f; dR = 0.05f; sum = 1f; }
            wR /= sum; mR /= sum; fR /= sum; gR /= sum; dR /= sum;
            long wetTarget = (long)(wR * land), mountTarget = (long)(mR * land), forestTarget = (long)(fR * land), grassTarget = (long)(gR * land), beachTarget = (long)(dR * land);
            var vals = new List<float>(1024);
            // 1) 山地：得分 = 高度 + 0.35 × 坡度，取前 mR × 陆地
            if (mR <= 0f) t.MountainThreshold = float.PositiveInfinity;
            else
            {
                vals.Clear();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0) continue;
                    float hh = t.Heights[i];
                    if (hh <= ProceduralTerrain.MountainMinHeight) continue;
                    vals.Add(ProceduralTerrain.MountainScore(hh, t.Slope[i]));
                }
                t.MountainThreshold = TopFractionThreshold(vals, mountTarget);
                // 下限：真正的山地需要足够高度/坡度，避免在平坦地形上把普通平地判成山地
                if (t.MountainThreshold < MountainScoreFloor) t.MountainThreshold = MountainScoreFloor;
            }

            bool wetPatch = gen.WetlandPatchCount > 0 && wetTarget > 0;
            bool forPatch = gen.ForestPatchCount > 0 && forestTarget > 0;
            bool beachMode = dR > 0f && beachTarget > 0;
            byte[] patch = (wetPatch || forPatch || beachMode) ? new byte[total] : null;
            t.PatchMask = patch;

            // 1.5) 沙滩：仅沿海岸线（紧邻海洋的陆地起 1..6 格内）干燥低平的非山地陆地；候选格写入 PatchMask bit4
            //      需要与海洋直接相邻的海岸带（只从海洋格 BFS，湖泊 / 河流岸边不参与）
            if (!beachMode) t.BeachThreshold = float.PositiveInfinity;
            else
            {
                const int BeachBand = 10;
                var seaDist = new byte[total];
                for (int i = 0; i < total; i++) seaDist[i] = 255;
                var sq2 = new Queue<int>();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 1) continue;
                    int x = i % w, y = i / w;
                    bool adjLand = (x > 0 && t.WaterKind[i - 1] == 0) || (x < w - 1 && t.WaterKind[i + 1] == 0) || (y > 0 && t.WaterKind[i - w] == 0) || (y < h - 1 && t.WaterKind[i + w] == 0);
                    if (adjLand) { seaDist[i] = 0; sq2.Enqueue(i); }
                }
                while (sq2.Count > 0)
                {
                    int cur = sq2.Dequeue(); int d = seaDist[cur];
                    if (d >= BeachBand) continue;
                    int x = cur % w, y = cur / w;
                    if (x > 0) { int ni = cur - 1; if (t.WaterKind[ni] == 0 && seaDist[ni] == 255) { seaDist[ni] = (byte)(d + 1); sq2.Enqueue(ni); } }
                    if (x < w - 1) { int ni = cur + 1; if (t.WaterKind[ni] == 0 && seaDist[ni] == 255) { seaDist[ni] = (byte)(d + 1); sq2.Enqueue(ni); } }
                    if (y > 0) { int ni = cur - w; if (t.WaterKind[ni] == 0 && seaDist[ni] == 255) { seaDist[ni] = (byte)(d + 1); sq2.Enqueue(ni); } }
                    if (y < h - 1) { int ni = cur + w; if (t.WaterKind[ni] == 0 && seaDist[ni] == 255) { seaDist[ni] = (byte)(d + 1); sq2.Enqueue(ni); } }
                }
                vals.Clear();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0) continue;
                    int sd = seaDist[i];
                    if (sd < 1 || sd > BeachBand) continue;
                    float hh = t.Heights[i], s = t.Slope[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (hh >= 0.55f || s >= 0.35f) continue;
                    patch[i] |= ProceduralTerrain.PatchBeach;
                    vals.Add(ProceduralTerrain.BeachScore(hh, t.Moisture[i]));
                }
                t.BeachThreshold = TopFractionThreshold(vals, beachTarget);
            }

            // 局部函数：该格是否最终判为沙滩（沿海候选 + 得分达到阈值）
            bool IsBeachCell(int i, float m)
            {
                return patch != null && (patch[i] & ProceduralTerrain.PatchBeach) != 0 && ProceduralTerrain.BeachScore(t.Heights[i], m) >= t.BeachThreshold;
            }

            // 2) 湿地：按块数生成独立斑块，或按湿地得分分位阈值取前 wR × 陆地
            if (wetPatch)
            {
                t.WetlandThreshold = float.PositiveInfinity;
                var cand = new bool[total]; var score = new float[total];
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0) continue;
                    float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (IsBeachCell(i, m)) continue;
                    if (!t.IsWetlandCandidate(hh, s)) continue;
                    cand[i] = true; score[i] = t.WetlandScore(hh, s, m);
                }
                GrowBiomePatches(patch, 2, gen.WetlandPatchCount, wetTarget, cand, score, w, h, ref rng);
            }
            else if (wR <= 0f) t.WetlandThreshold = float.PositiveInfinity;
            else
            {
                vals.Clear();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0) continue;
                    float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (IsBeachCell(i, m)) continue;
                    if (t.IsWetlandCandidate(hh, s)) vals.Add(t.WetlandScore(hh, s, m));
                }
                t.WetlandThreshold = TopFractionThreshold(vals, wetTarget);
            }

            // 3) 森林：按块数生成独立斑块，或非山非湿地非沙滩陆地按湿度取前 fR × 陆地
            if (forPatch)
            {
                t.ForestThreshold = float.PositiveInfinity;
                // 若湿地仍是阈值自然分布，森林斑块要与湿地（含 8 邻域）保持间隔，避免“独立森林”和湿地粘在一起
                bool[] nearWet = null;
                if (!wetPatch && wR > 0f && !float.IsPositiveInfinity(t.WetlandThreshold))
                {
                    nearWet = new bool[total];
                    for (int i = 0; i < total; i++)
                    {
                        if (t.WaterKind[i] != 0) continue;
                        float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                        if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                        if (IsBeachCell(i, m)) continue;
                        if (!t.IsWetlandCandidate(hh, s) || t.WetlandScore(hh, s, m) < t.WetlandThreshold) continue;
                        int wx = i % w, wy = i / w;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            int qy = wy + dy; if (qy < 0 || qy >= h) continue;
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int qx = wx + dx; if (qx < 0 || qx >= w) continue;
                                nearWet[qy * w + qx] = true;
                            }
                        }
                    }
                }
                var cand = new bool[total]; var score = new float[total];
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0 || IsNearPatch8(patch, i, w, h)) continue;
                    if (nearWet != null && nearWet[i]) continue;
                    float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (IsBeachCell(i, m)) continue;
                    if (t.IsWetlandCandidate(hh, s) && t.WetlandScore(hh, s, m) >= t.WetlandThreshold) continue;
                    cand[i] = true; score[i] = m;
                }
                GrowBiomePatches(patch, 1, gen.ForestPatchCount, forestTarget, cand, score, w, h, ref rng);
            }
            else if (fR <= 0f) t.ForestThreshold = float.PositiveInfinity;
            else
            {
                vals.Clear();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0) continue;
                    if (IsNearPatch8(patch, i, w, h))
                    {
                        // 森林/湿地斑块及其 8 邻域缓冲：禁止阈值森林生成，保证“独立斑块”不与其他森林/湿地粘连
                        if (patch != null) patch[i] |= ProceduralTerrain.PatchNoForest;
                        continue;
                    }
                    float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (IsBeachCell(i, m)) continue;
                    if (t.IsWetlandCandidate(hh, s) && t.WetlandScore(hh, s, m) >= t.WetlandThreshold) continue;
                    vals.Add(m);
                }
                t.ForestThreshold = TopFractionThreshold(vals, forestTarget);
            }

            // 4) 草地：剩余陆地，按湿度取前 gR × 陆地；其余为平原
            if (gR <= 0f) t.GrassThreshold = float.PositiveInfinity;
            else
            {
                vals.Clear();
                for (int i = 0; i < total; i++)
                {
                    if (t.WaterKind[i] != 0 || (patch != null && (patch[i] & 3) != 0)) continue;
                    float hh = t.Heights[i], s = t.Slope[i], m = t.Moisture[i];
                    if (ProceduralTerrain.IsMountain(hh, s, t.MountainThreshold)) continue;
                    if (IsBeachCell(i, m)) continue;
                    if (t.IsWetlandCandidate(hh, s) && t.WetlandScore(hh, s, m) >= t.WetlandThreshold) continue;
                    if (m >= t.ForestThreshold) continue;
                    vals.Add(m);
                }
                t.GrassThreshold = TopFractionThreshold(vals, grassTarget);
            }
        }

        // 按“块数”生成独立斑块：每块从高分种子出发，沿得分场优先向四周生长到目标面积；
        // 斑块之间保持 4 邻域不相邻（避免合并成一块）；面积不足候选时可长出的格数会少于目标
        private static void GrowBiomePatches(byte[] patch, byte patchType, int patchCount, long totalTarget, bool[] cand, float[] score, int w, int h, ref Rng rng)
        {
            int total = w * h;
            if (patchCount <= 0 || totalTarget <= 0) return;
            var candList = new List<int>(1024);
            float minS = float.MaxValue, maxS = float.MinValue;
            for (int i = 0; i < total; i++)
            {
                if (!cand[i] || (patch[i] & 3) != 0) continue;
                candList.Add(i);
                float sc = score[i];
                if (sc < minS) minS = sc;
                if (sc > maxS) maxS = sc;
            }
            if (candList.Count == 0) return;
            if (maxS - minS < 1e-6f) maxS = minS + 1e-6f;
            long perPatch = Math.Max(1, totalTarget / patchCount);
            long rem = totalTarget - perPatch * patchCount;
            var owner = new short[total]; // 0 未占用；>0 斑块编号（已长出的格）
            var inQ = new bool[total];
            var pushed = new List<int>(4096);
            var seeds = new List<int>();
            float baseRadius = (float)Math.Sqrt(Math.Max(1.0, perPatch) / Math.PI);
            const int B = 1024;
            var buckets = new List<int>[B];
            float invRange = (B - 1) / (maxS - minS);
            for (int p = 0; p < patchCount; p++)
            {
                long need = perPatch + (p == 0 ? rem : 0);
                if (need <= 0) continue;
                // 选种子：最远点采样（与已有种子尽量拉开距离；首块及首轮优先高分区域）→ 各斑块分布均匀、不易互相挤占
                int seed = -1;
                float midScore = (minS + maxS) * 0.5f;
                float scoreSpan = maxS - minS;
                float radius2 = baseRadius * baseRadius;
                for (int pass = 0; pass < 3 && seed < 0; pass++)
                {
                    float bestVal = float.MinValue;
                    int tries = pass == 2 ? 120 : 240;
                    for (int q = 0; q < tries; q++)
                    {
                        int c = candList[rng.Range(0, candList.Count)];
                        if (owner[c] != 0 || (patch[c] & 3) != 0) continue;
                        int cx = c % w, cy = c / w;
                        // 种子不能（含对角）紧挨已有斑块，否则会长成一块
                        if (NearPatch8(patch, cx, cy, w, h)) continue;
                        if (pass == 0 && seeds.Count > 0 && score[c] < midScore) continue;
                        float mind2 = float.MaxValue;
                        for (int k = 0; k < seeds.Count; k++)
                        {
                            int sx = seeds[k] % w, sy = seeds[k] / w;
                            float dx = cx - sx, dy = cy - sy;
                            float d2 = dx * dx + dy * dy;
                            if (d2 < mind2) mind2 = d2;
                        }
                        float ns = (score[c] - minS) / scoreSpan;
                        float val;
                        if (seeds.Count == 0) val = ns + rng.Float() * 0.05f;
                        else if (pass == 0) val = mind2 + ns * radius2 * 4f + rng.Float() * radius2 * 0.05f;
                        else val = mind2 + rng.Float() * radius2 * 0.05f;
                        if (val > bestVal) { bestVal = val; seed = c; }
                    }
                }
                if (seed < 0) break;
                seeds.Add(seed);
                short tag = (short)(p + 1);
                for (int b = 0; b < B; b++) if (buckets[b] != null) buckets[b].Clear();
                pushed.Clear();
                long got = 0;
                owner[seed] = tag; inQ[seed] = true; pushed.Add(seed);
                int seedBucket = (int)((score[seed] - minS) * invRange); if (seedBucket < 0) seedBucket = 0; else if (seedBucket >= B) seedBucket = B - 1;
                if (buckets[seedBucket] == null) buckets[seedBucket] = new List<int>(64);
                buckets[seedBucket].Add(seed);
                int curBucket = seedBucket;
                while (got < need)
                {
                    int cur = -1;
                    while (curBucket >= 0)
                    {
                        var lst = buckets[curBucket];
                        if (lst != null && lst.Count > 0)
                        {
                            cur = lst[lst.Count - 1]; lst.RemoveAt(lst.Count - 1);
                            if (owner[cur] != tag) cur = -1;
                            break;
                        }
                        curBucket--;
                    }
                    if (cur < 0) break;
                    if ((patch[cur] & 3) == 0) { patch[cur] |= patchType; got++; }
                    int x = cur % w, y = cur / w;
                    for (int dir = 0; dir < 4 && got < need; dir++)
                    {
                        int nx = x + (dir == 0 ? 1 : dir == 1 ? -1 : 0), ny = y + (dir == 2 ? 1 : dir == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int ni = ny * w + nx;
                        if (inQ[ni] || !cand[ni] || (patch[ni] & 3) != 0) continue;
                        // 不贴着其它斑块（含对角、含不同类型的斑块）生长，保证各块彼此独立、视觉上不连成一片
                        bool touchOther = false;
                        for (int dy2 = -1; dy2 <= 1 && !touchOther; dy2++)
                        {
                            int qy = ny + dy2; if (qy < 0 || qy >= h) continue;
                            for (int dx2 = -1; dx2 <= 1; dx2++)
                            {
                                if (dx2 == 0 && dy2 == 0) continue;
                                int qx = nx + dx2; if (qx < 0 || qx >= w) continue;
                                int qidx = qy * w + qx;
                                short ow = owner[qidx];
                                if (ow != 0 && ow != tag) { touchOther = true; break; }
                                byte pv = patch[qidx];
                                if ((pv & 3) != 0 && (pv & patchType) == 0) { touchOther = true; break; }
                            }
                        }
                        if (touchOther) continue;
                        inQ[ni] = true; owner[ni] = tag; pushed.Add(ni);
                        int nb = (int)((score[ni] - minS) * invRange); if (nb < 0) nb = 0; else if (nb >= B) nb = B - 1;
                        if (buckets[nb] == null) buckets[nb] = new List<int>(64);
                        buckets[nb].Add(ni);
                        if (nb > curBucket) curBucket = nb;
                    }
                }
                // 清掉本块“已入队但没长出来”的占位，避免阻挡后续斑块
                for (int q = 0; q < pushed.Count; q++)
                {
                    int idx = pushed[q];
                    if ((patch[idx] & 3) == 0) { owner[idx] = 0; inQ[idx] = false; }
                }
            }

            // 第二轮：若因隔离带 / 障碍物挡住导致总面积不足，放宽为“只禁止 4 邻域合并”继续沿得分场扩张（仍保持各块独立）
            long totalGot = 0;
            for (int i = 0; i < total; i++) if ((patch[i] & patchType) != 0) totalGot++;
            if (totalGot >= totalTarget) return;
            {
                const int B2 = 1024;
                var bk = new List<int>[B2];
                for (int i = 0; i < total; i++)
                {
                    if (!cand[i] || (patch[i] & 3) != 0) continue;
                    // 只把与已有斑块 4 邻接的候选格入队
                    int x = i % w, y = i / w;
                    if (!((x > 0 && owner[i - 1] != 0) || (x < w - 1 && owner[i + 1] != 0) || (y > 0 && owner[i - w] != 0) || (y < h - 1 && owner[i + w] != 0))) continue;
                    int bi = (int)((score[i] - minS) * invRange); if (bi < 0) bi = 0; else if (bi >= B2) bi = B2 - 1;
                    if (bk[bi] == null) bk[bi] = new List<int>(64);
                    bk[bi].Add(i);
                }
                int cb = B2 - 1;
                while (totalGot < totalTarget)
                {
                    int cur = -1;
                    while (cb >= 0)
                    {
                        var lst = bk[cb];
                        if (lst != null && lst.Count > 0) { cur = lst[lst.Count - 1]; lst.RemoveAt(lst.Count - 1); break; }
                        cb--;
                    }
                    if (cur < 0) break;
                    if ((patch[cur] & 3) != 0) continue;
                    int x = cur % w, y = cur / w;
                    short only = 0; bool bad = false, adj4 = false;
                    for (int dy2 = -1; dy2 <= 1 && !bad; dy2++)
                    {
                        int qy = y + dy2; if (qy < 0 || qy >= h) continue;
                        for (int dx2 = -1; dx2 <= 1; dx2++)
                        {
                            if (dx2 == 0 && dy2 == 0) continue;
                            int qx = x + dx2; if (qx < 0 || qx >= w) continue;
                            int qidx = qy * w + qx;
                            short ow = owner[qidx];
                            if (ow != 0)
                            {
                                if (only == 0) only = ow; else if (only != ow) { bad = true; break; }
                                if (dx2 == 0 || dy2 == 0) adj4 = true; // 4 邻接才算连接到本斑块
                            }
                            byte pv = patch[qidx];
                            if ((pv & 3) != 0 && (pv & patchType) == 0) { bad = true; break; } // 贴着其它类型斑块
                        }
                    }
                    if (bad || only == 0 || !adj4) continue; // 相邻多个/其它类型斑块会合并，跳过
                    patch[cur] |= patchType; owner[cur] = only; totalGot++;
                    for (int dir = 0; dir < 4; dir++)
                    {
                        int nx = x + (dir == 0 ? 1 : dir == 1 ? -1 : 0), ny = y + (dir == 2 ? 1 : dir == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int ni = ny * w + nx;
                        if ((patch[ni] & 3) != 0 || !cand[ni]) continue;
                        int bi = (int)((score[ni] - minS) * invRange); if (bi < 0) bi = 0; else if (bi >= B2) bi = B2 - 1;
                        if (bk[bi] == null) bk[bi] = new List<int>(64);
                        bk[bi].Add(ni);
                        if (bi > cb) cb = bi;
                    }
                }
            }
        }

        // 取列表前 k 大元素的阈值（k <= 0 → +∞；k >= 数量 → 最小值）；4096 桶直方图 O(N)
        private static float TopFractionThreshold(List<float> vals, long k)
        {
            int n = vals.Count;
            if (n == 0 || k <= 0) return float.PositiveInfinity;
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < n; i++) { float v = vals[i]; if (v < min) min = v; if (v > max) max = v; }
            if (k >= n || max - min < 1e-7f) return min;
            const int bins = 4096;
            var hist = new int[bins];
            float scale = (bins - 1) / (max - min);
            for (int i = 0; i < n; i++) hist[(int)((vals[i] - min) * scale)]++;
            long acc = 0;
            for (int b = bins - 1; b >= 0; b--)
            {
                acc += hist[b];
                if (acc >= k) return min + (b + 0.5f) / scale;
            }
            return min;
        }

        // 1. Voronoi 站点 + 噪声域扭曲 → 有机区域边界；按比例分配类型；按点局部查询 3×3 站点得到平滑权重掩码
        private class RegionField
        {
            private int kx, ky;
            private float cellW, cellH, warpAmpX, warpAmpY, inv2s2;
            private float[] sx, sy; private byte[] st;
            private Perlin pA, pB;

            public RegionField(int w, int h, ref Rng rng, Perlin pA, Perlin pB, TerrainGenParams gen)
            {
                this.pA = pA; this.pB = pB;
                kx = Math.Max(2, (int)Math.Round(w / RegionCellSpan));
                ky = Math.Max(2, (int)Math.Round(h / RegionCellSpan));
                cellW = w / (float)kx; cellH = h / (float)ky;
                int sc = kx * ky;
                sx = new float[sc]; sy = new float[sc]; st = new byte[sc];
                for (int j = 0; j < ky; j++)
                for (int i = 0; i < kx; i++)
                {
                    int id = j * kx + i;
                    sx[id] = (i + 0.5f + (rng.Float() - 0.5f) * 0.96f) * cellW;
                    sy[id] = (j + 0.5f + (rng.Float() - 0.5f) * 0.96f) * cellH;
                }
                float rp = Math.Max(0f, gen.PlainRatio), rh = Math.Max(0f, gen.HillRatio), rm = Math.Max(0f, gen.MountainRatio);
                float rs = rp + rh + rm; if (rs < 1e-4f) { rp = 0.52f; rh = 0.30f; rm = 0.18f; rs = 1f; }
                rp /= rs; rh /= rs; rm /= rs;
                int nPlain = (int)Math.Floor(rp * sc + 0.5f), nHill = (int)Math.Floor(rh * sc + 0.5f), nMountain = (int)Math.Floor(rm * sc + 0.5f);
                int minPlain = rp > 0f ? 1 : 0, minHill = rh > 0f ? 1 : 0, minMountain = rm > 0f ? 1 : 0;
                if (nPlain < minPlain) nPlain = minPlain;
                if (nHill < minHill) nHill = minHill;
                if (nMountain < minMountain) nMountain = minMountain;
                while (nPlain + nHill + nMountain > sc)
                {
                    if (nPlain >= nHill && nPlain >= nMountain && nPlain > minPlain) nPlain--;
                    else if (nHill >= nMountain && nHill > minHill) nHill--;
                    else if (nMountain > minMountain) nMountain--;
                    else if (nPlain > minPlain) nPlain--;
                    else if (nHill > minHill) nHill--;
                    else nMountain--;
                }
                while (nPlain + nHill + nMountain < sc)
                {
                    if (rp >= rh && rp >= rm) nPlain++;
                    else if (rh >= rm) nHill++;
                    else nMountain++;
                }
                // 山脉站点连成一条贯穿地图的蜿蜒山脊带（连绵），超出部分从山脊带边缘连片扩张；
                // 其余站点随机分配丘陵 / 平原
                bool[] isMountain = new bool[sc];
                int mountainPlaced = 0;
                if (nMountain > 0)
                {
                    int ranges = gen.MountainRangeCount > 1 ? Math.Min(gen.MountainRangeCount, nMountain) : 1;
                    if (ranges <= 1)
                    {
                    int edge = rng.Range(0, 4);
                    int cx2, cy2, tx, ty;
                    if (edge == 0) { cx2 = rng.Range(0, kx); cy2 = 0; tx = 0; ty = 1; }
                    else if (edge == 1) { cx2 = rng.Range(0, kx); cy2 = ky - 1; tx = 0; ty = -1; }
                    else if (edge == 2) { cx2 = 0; cy2 = rng.Range(0, ky); tx = 1; ty = 0; }
                    else { cx2 = kx - 1; cy2 = rng.Range(0, ky); tx = -1; ty = 0; }
                    isMountain[cy2 * kx + cx2] = true; mountainPlaced++;
                    int curId = cy2 * kx + cx2;
                    int guard = sc * 12 + 64;
                    bool moved = true;
                    while (mountainPlaced < nMountain && moved && guard-- > 0)
                    {
                        int fx = curId % kx, fy = curId / kx;
                        var fwd = new List<int>(); var side = new List<int>(); var back = new List<int>();
                        for (int dir = 0; dir < 4; dir++)
                        {
                            int nx = fx + (dir == 0 ? 1 : dir == 1 ? -1 : 0), ny = fy + (dir == 2 ? 1 : dir == 3 ? -1 : 0);
                            if (nx < 0 || ny < 0 || nx >= kx || ny >= ky) continue;
                            int nid = ny * kx + nx; if (isMountain[nid]) continue;
                            int dot = (nx - fx) * tx + (ny - fy) * ty;
                            if (dot > 0) fwd.Add(nid); else if (dot == 0) side.Add(nid); else back.Add(nid);
                        }
                        int next = -1;
                        float roll = rng.Float();
                        if (fwd.Count > 0 && roll < 0.60f) next = fwd[rng.Range(0, fwd.Count)];
                        else if (side.Count > 0 && roll < 0.90f) next = side[rng.Range(0, side.Count)];
                        else if (back.Count > 0) next = back[rng.Range(0, back.Count)];
                        else if (fwd.Count > 0) next = fwd[rng.Range(0, fwd.Count)];
                        else if (side.Count > 0) next = side[rng.Range(0, side.Count)];
                        if (next < 0) { moved = false; break; }
                        isMountain[next] = true; mountainPlaced++;
                        curId = next;
                    }
                    // 山脊带长度不足以容纳设定比例时，从山脊带边缘连片扩张（保持连通）
                    if (mountainPlaced < nMountain)
                    {
                        var queued = new bool[sc];
                        var frontier = new List<int>();
                        for (int id = 0; id < sc; id++)
                        {
                            if (!isMountain[id]) continue;
                            int ix2 = id % kx, iy2 = id / kx;
                            if (ix2 > 0 && !isMountain[id - 1] && !queued[id - 1]) { queued[id - 1] = true; frontier.Add(id - 1); }
                            if (ix2 < kx - 1 && !isMountain[id + 1] && !queued[id + 1]) { queued[id + 1] = true; frontier.Add(id + 1); }
                            if (iy2 > 0 && !isMountain[id - kx] && !queued[id - kx]) { queued[id - kx] = true; frontier.Add(id - kx); }
                            if (iy2 < ky - 1 && !isMountain[id + kx] && !queued[id + kx]) { queued[id + kx] = true; frontier.Add(id + kx); }
                        }
                        while (mountainPlaced < nMountain && frontier.Count > 0)
                        {
                            int pick = rng.Range(0, frontier.Count);
                            int id = frontier[pick];
                            frontier[pick] = frontier[frontier.Count - 1]; frontier.RemoveAt(frontier.Count - 1);
                            if (isMountain[id]) continue;
                            isMountain[id] = true; mountainPlaced++;
                            int ix2 = id % kx, iy2 = id / kx;
                            if (ix2 > 0 && !isMountain[id - 1] && !queued[id - 1]) { queued[id - 1] = true; frontier.Add(id - 1); }
                            if (ix2 < kx - 1 && !isMountain[id + 1] && !queued[id + 1]) { queued[id + 1] = true; frontier.Add(id + 1); }
                            if (iy2 > 0 && !isMountain[id - kx] && !queued[id - kx]) { queued[id - kx] = true; frontier.Add(id - kx); }
                            if (iy2 < ky - 1 && !isMountain[id + kx] && !queued[id + kx]) { queued[id + kx] = true; frontier.Add(id + kx); }
                        }
                    }
                    }
                    else
                    {
                        // 多条独立山脉：最远点采样选 R 个种子（种类相同的站点 8 邻域隔离），各簇轮流生长成蜿蜒山体
                        short[] owner = new short[sc];
                        var seeds = new List<int>();
                        for (int k = 0; k < ranges; k++)
                        {
                            int best = -1; float bestD = -1f;
                            for (int t2 = 0; t2 < 400; t2++)
                            {
                                int c = rng.Range(0, sc);
                                if (isMountain[c]) continue;
                                int cx3 = c % kx, cy3 = c / kx;
                                bool near = false;
                                for (int oy = -1; oy <= 1 && !near; oy++)
                                for (int ox = -1; ox <= 1; ox++)
                                {
                                    int nx3 = cx3 + ox, ny3 = cy3 + oy;
                                    if (nx3 < 0 || ny3 < 0 || nx3 >= kx || ny3 >= ky) continue;
                                    if (isMountain[ny3 * kx + nx3]) { near = true; break; }
                                }
                                if (near) continue;
                                float mind = float.MaxValue;
                                for (int q = 0; q < seeds.Count; q++)
                                {
                                    int sx3 = seeds[q] % kx, sy3 = seeds[q] / kx;
                                    float dx3 = cx3 - sx3, dy3 = cy3 - sy3; float d23 = dx3 * dx3 + dy3 * dy3;
                                    if (d23 < mind) mind = d23;
                                }
                                if (seeds.Count == 0) mind = rng.Float() * 0.01f;
                                if (mind > bestD) { bestD = mind; best = c; }
                            }
                            if (best < 0) break;
                            isMountain[best] = true; owner[best] = (short)(k + 1); mountainPlaced++;
                            seeds.Add(best);
                        }
                        int R = seeds.Count;
                        if (R > 0)
                        {
                            var cursor = new List<int>(seeds);
                            int remaining = nMountain - mountainPlaced;
                            int guard2 = sc * 40 + 256;
                            bool progress = true;
                            while (remaining > 0 && progress && guard2-- > 0)
                            {
                                progress = false;
                                for (int k = 0; k < R && remaining > 0; k++)
                                {
                                    short tag = (short)(k + 1);
                                    int grown = -1;
                                    for (int pass = 0; pass < 2 && grown < 0; pass++)
                                    {
                                        int attempts = pass == 0 ? 1 : 80;
                                        for (int a2 = 0; a2 < attempts && grown < 0; a2++)
                                        {
                                            int center = pass == 0 ? cursor[k] : rng.Range(0, sc);
                                            if (owner[center] != tag) continue;
                                            int fx3 = center % kx, fy3 = center / kx;
                                            var cand3 = new List<int>(4);
                                            for (int d3 = 0; d3 < 4; d3++)
                                            {
                                                int nx3 = fx3 + (d3 == 0 ? 1 : d3 == 1 ? -1 : 0), ny3 = fy3 + (d3 == 2 ? 1 : d3 == 3 ? -1 : 0);
                                                if (nx3 < 0 || ny3 < 0 || nx3 >= kx || ny3 >= ky) continue;
                                                int nid3 = ny3 * kx + nx3;
                                                if (isMountain[nid3]) continue;
                                                bool touch = false;
                                                for (int oy = -1; oy <= 1 && !touch; oy++)
                                                for (int ox = -1; ox <= 1; ox++)
                                                {
                                                    if (ox == 0 && oy == 0) continue;
                                                    int tx3 = nx3 + ox, ty3 = ny3 + oy;
                                                    if (tx3 < 0 || ty3 < 0 || tx3 >= kx || ty3 >= ky) continue;
                                                    short ow = owner[ty3 * kx + tx3];
                                                    if (ow != 0 && ow != tag) { touch = true; break; }
                                                }
                                                if (touch) continue;
                                                cand3.Add(nid3);
                                            }
                                            if (cand3.Count > 0) grown = cand3[rng.Range(0, cand3.Count)];
                                        }
                                    }
                                    if (grown >= 0)
                                    {
                                        isMountain[grown] = true; owner[grown] = tag; cursor[k] = grown;
                                        mountainPlaced++; remaining--; progress = true;
                                    }
                                }
                            }
                        }
                    }
                }
                var rest = new List<int>(sc - mountainPlaced);
                for (int id = 0; id < sc; id++)
                {
                    if (isMountain[id]) st[id] = 2;
                    else rest.Add(id);
                }
                for (int i = rest.Count - 1; i > 0; i--) { int j = rng.Range(0, i + 1); int t = rest[i]; rest[i] = rest[j]; rest[j] = t; }
                for (int i = 0; i < rest.Count; i++) st[rest[i]] = i < nHill ? (byte)1 : (byte)0;
                warpAmpX = cellW * 0.50f; warpAmpY = cellH * 0.50f;
                float sigma = (cellW + cellH) * 0.5f * 0.26f;
                inv2s2 = 1f / (2f * sigma * sigma);
            }

            public void MaskAt(float x, float y, out float a, out float b, out float c)
            {
                float wx = x + (Fbm(pA, x * 0.0045f + 1.3f, y * 0.0045f + 8.1f, 3, 2.0f, 0.5f) - 0.5f) * 2f * warpAmpX;
                float wy = y + (Fbm(pB, x * 0.0045f + 5.7f, y * 0.0045f + 2.9f, 3, 2.0f, 0.5f) - 0.5f) * 2f * warpAmpY;
                int gx = (int)Math.Floor(wx / cellW), gy = (int)Math.Floor(wy / cellH);
                if (gx < 0) gx = 0; else if (gx >= kx) gx = kx - 1;
                if (gy < 0) gy = 0; else if (gy >= ky) gy = ky - 1;
                float sa = 0f, sb = 0f, sc2 = 0f;
                for (int oy = -1; oy <= 1; oy++)
                {
                    int iy = gy + oy; if (iy < 0 || iy >= ky) continue;
                    int row = iy * kx;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int ix = gx + ox; if (ix < 0 || ix >= kx) continue;
                        int id = row + ix;
                        float dx = wx - sx[id], dy = wy - sy[id];
                        float wgt = (float)Math.Exp(-(dx * dx + dy * dy) * inv2s2);
                        byte tt = st[id];
                        if (tt == 0) sa += wgt; else if (tt == 1) sb += wgt; else sc2 += wgt;
                    }
                }
                float sum = sa + sb + sc2; if (sum < 1e-9f) sum = 1f;
                a = sa / sum; b = sb / sum; c = sc2 / sum;
            }
            public byte Dominant(float a, float b, float c) { return a >= b && a >= c ? (byte)0 : b >= c ? (byte)1 : (byte)2; }
        }

        // 可分离 5 抽头二项式高斯滤波 [1,4,6,4,1]/16
        private static void GaussianBlur(float[] data, float[] tmp, int w, int h, int passes)
        {
            for (int p = 0; p < passes; p++)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float a = data[row + Math.Max(0, x - 2)], b = data[row + Math.Max(0, x - 1)], c = data[row + x], d = data[row + Math.Min(w - 1, x + 1)], e = data[row + Math.Min(w - 1, x + 2)];
                        tmp[row + x] = (a + 4f * b + 6f * c + 4f * d + e) * 0.0625f;
                    }
                }
                for (int y = 0; y < h; y++)
                {
                    int ym2 = Math.Max(0, y - 2) * w, ym1 = Math.Max(0, y - 1) * w, yp1 = Math.Min(h - 1, y + 1) * w, yp2 = Math.Min(h - 1, y + 2) * w;
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                        data[row + x] = (tmp[ym2 + x] + 4f * tmp[ym1 + x] + 6f * tmp[row + x] + 4f * tmp[yp1 + x] + tmp[yp2 + x]) * 0.0625f;
                }
            }
        }

        // 局部坡度约束：高于四邻最低点超过 maxStep 的尖峰被削平
        private static void LimitSlope(float[] heights, int w, int h, float maxStep, int passes)
        {
            for (int p = 0; p < passes; p++)
            for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int i = y * w + x;
                float minN = Math.Min(Math.Min(heights[i - 1], heights[i + 1]), Math.Min(heights[i - w], heights[i + w]));
                if (heights[i] - minN > maxStep) heights[i] = minN + maxStep;
            }
        }

        // 直方图分位阈值（避免对超大数组排序）
        private static float Quantile(float[] values, int count, float ratio)
        {
            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < count; i++) { float v = values[i]; if (v < min) min = v; if (v > max) max = v; }
            if (max - min < 1e-7f) return min;
            const int bins = 4096;
            var hist = new int[bins];
            float scale = (bins - 1) / (max - min);
            for (int i = 0; i < count; i++) hist[(int)((values[i] - min) * scale)]++;
            long target = (long)(ratio * (count - 1));
            long acc = 0;
            for (int b = 0; b < bins; b++)
            {
                acc += hist[b];
                if (acc > target) return min + (b + 0.5f) / scale;
            }
            return max;
        }

        // 排水场：Priority Flood（桶队列，O(N)）填洼并记录每个格子的父指针（指向最低的溢流来向）
        // 父指针方向编码：0..8 = 父格相对本格的 (dx,dy) 编号 ((dy+1)*3+(dx+1))，255 = 边界/海洋出口无父格
        private static void BuildDrainage(float[] heights, byte[] waterKind, int w, int h, float seaLevel, out float[] filled, out byte[] parentDir)
        {
            int total = w * h;
            filled = new float[total];
            parentDir = new byte[total];
            for (int i = 0; i < total; i++) { filled[i] = float.MaxValue; parentDir[i] = 255; }
            const int B = 4096;
            var buckets = new List<int>[B];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                bool edge = x == 0 || y == 0 || x == w - 1 || y == h - 1;
                if (!(edge || waterKind[i] == 1)) continue;
                float f = waterKind[i] == 1 ? Math.Min(heights[i], seaLevel) : heights[i];
                filled[i] = f;
                int b = (int)(f * (B - 1)); if (b < 0) b = 0; else if (b >= B) b = B - 1;
                if (buckets[b] == null) buckets[b] = new List<int>(16);
                buckets[b].Add(i);
            }
            int cur = 0;
            while (cur < B)
            {
                var list = buckets[cur];
                if (list == null || list.Count == 0) { cur++; continue; }
                int idx = list[list.Count - 1];
                list.RemoveAt(list.Count - 1);
                float level = filled[idx];
                int x = idx % w, y = idx / w;
                for (int oy = -1; oy <= 1; oy++)
                {
                    int ny = y + oy; if (ny < 0 || ny >= h) continue;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        if (ox == 0 && oy == 0) continue;
                        int nx = x + ox; if (nx < 0 || nx >= w) continue;
                        int ni = ny * w + nx;
                        if (filled[ni] != float.MaxValue) continue;
                        float f = heights[ni] > level ? heights[ni] : level;
                        filled[ni] = f;
                        parentDir[ni] = (byte)(((-oy) + 1) * 3 + ((-ox) + 1)); // 子格 → 父格(idx) 的方向
                        int b = (int)(f * (B - 1)); if (b < 0) b = 0; else if (b >= B) b = B - 1;
                        if (b < cur) b = cur;
                        if (buckets[b] == null) buckets[b] = new List<int>(16);
                        buckets[b].Add(ni);
                    }
                }
            }
        }

        private struct RiverSample { public float X, Y, Surf, T; }

        private static float Dist(RiverSample a, RiverSample b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }
        private static RiverSample Mix(RiverSample a, RiverSample b, float t)
        {
            return new RiverSample { X = a.X + (b.X - a.X) * t, Y = a.Y + (b.Y - a.Y) * t, Surf = a.Surf + (b.Surf - a.Surf) * t, T = a.T + (b.T - a.T) * t };
        }
        private static float SampleHeight(ProceduralTerrain t, float x, float y)
        {
            int ix = ProceduralTerrain.Clamp((int)x, 0, t.Width - 1), iy = ProceduralTerrain.Clamp((int)y, 0, t.Height - 1);
            return t.Heights[iy * t.Width + ix];
        }

        // 沿排水场父指针追踪径流路径：源 → 最陡下降 → 海洋 / 湖泊 / 已有河流 / 地图边界
        private static void TraceFlow(int sx, int sy, List<Pt> path, ProceduralTerrain t, float[] filled, byte[] parentDir, bool[] riverChan, bool[] lakeChan, int w, int h)
        {
            int idx = sy * w + sx;
            int guard = w + h + 16;
            while (idx >= 0 && guard-- > 0)
            {
                int x = idx % w, y = idx / w;
                path.Add(new Pt { X = x, Y = y });
                if (t.WaterKind[idx] == 1) break;                          // 到达海洋
                if (filled[idx] <= t.SeaLevel + 1e-4f && path.Count > 1) break;
                if (path.Count > 6 && (lakeChan[idx] || riverChan[idx])) break; // 汇入湖泊 / 已有河流
                byte d = parentDir[idx];
                if (d == 255) break;
                int px = (d % 3) - 1, py = (d / 3) - 1;
                int nx = x + px, ny = y + py;
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) break;
                idx = ny * w + nx;
            }
        }

        // 河流流向校验：径流路径终点必须是海洋（水面/海平面）或湖泊；汇入已有河流 / 断在地图边界 / 洼地 → 不算独立河流
        // 返回值：0 无效；1 流入海洋；2 流入湖泊
        private static int RiverEndKind(ProceduralTerrain t, List<Pt> raster, bool[] lakeChan, float[] filled, int w, int h)
        {
            if (raster == null || raster.Count == 0) return 0;
            Pt last = raster[raster.Count - 1];
            int lx = (int)last.X, ly = (int)last.Y;
            if (lx < 0 || ly < 0 || lx >= w || ly >= h) return 0;
            int li = ly * w + lx;
            if (lakeChan[li] || t.WaterKind[li] == 2 || t.WaterKind[li] == 4) return 2; // 湖泊
            if (t.WaterKind[li] == 1) return 1;                                         // 海洋
            if (filled != null && filled[li] <= t.SeaLevel + 1e-4f) return 1;            // 降到海平面（入海）
            return 0;
        }
        private static bool RiverEndsAtSeaOrLake(ProceduralTerrain t, List<Pt> raster, bool[] lakeChan, float[] filled, int w, int h)
        {
            return RiverEndKind(t, raster, lakeChan, filled, w, h) != 0;
        }

        // Chaikin 平滑（2 次）+ 按 spacing 重采样，保留水面 Surf 与进度 T
        private static List<RiverSample> SmoothResample(List<RiverSample> pts, float spacing)
        {
            var cur = pts;
            for (int it = 0; it < 2; it++)
            {
                int n = cur.Count;
                if (n < 2) break;
                var next = new List<RiverSample>(n * 2);
                next.Add(cur[0]);
                for (int i = 0; i < n - 1; i++) { RiverSample a = cur[i], b = cur[i + 1]; next.Add(Mix(a, b, 0.25f)); next.Add(Mix(a, b, 0.75f)); }
                next.Add(cur[n - 1]);
                cur = next;
            }
            var res = new List<RiverSample> { cur[0] };
            float carry = 0f;
            for (int i = 1; i < cur.Count; i++)
            {
                RiverSample a = cur[i - 1], b = cur[i];
                float seg = Dist(a, b);
                if (seg < 1e-5f) continue;
                float pos = 0f;
                while (carry + seg - pos >= spacing)
                {
                    pos += spacing - carry; carry = 0f;
                    res.Add(Mix(a, b, pos / seg));
                }
                carry += seg - pos;
            }
            if (Dist(res[res.Count - 1], cur[cur.Count - 1]) > 0.05f) res.Add(cur[cur.Count - 1]);
            return res;
        }

        // 7a. 河流：按排水场由源头沿最陡下降路径流向大海 / 湖泊，再按宽度下切河道并形成河谷
        // 源头规则（固定）：只允许来自湖泊，或山脉区山体高地；不再使用丘陵 / 泉水 / 最高陆地作为源头
        // 流向规则（固定）：河口必须到达海洋或湖泊（汇入已有河流、断在地图边界或洼地的路径不算独立河流，弃用该次尝试）
        // 四种情形（源头→河口）：山脉→大海 / 山脉→湖泊 / 湖泊→大海 / 湖泊→湖泊，按比例（默认各 25%）逐条选择缺口最大的情形生成
        private sealed class RiverHeap
        {
            int[] node = new int[4096]; float[] key = new float[4096]; int count;
            public bool Empty { get { return count == 0; } }
            public void Clear() { count = 0; }
            public void Push(int n, float k)
            {
                if (count >= node.Length) { Array.Resize(ref node, node.Length * 2); Array.Resize(ref key, key.Length * 2); }
                int i = count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (key[p] <= k) break;
                    node[i] = node[p]; key[i] = key[p]; i = p;
                }
                node[i] = n; key[i] = k;
            }
            public int Pop(out float k)
            {
                int top = node[0]; k = key[0]; count--;
                if (count > 0)
                {
                    int n = node[count]; float kk = key[count];
                    int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1; if (l >= count) break;
                        int r = l + 1; int m = (r < count && key[r] < key[l]) ? r : l;
                        if (key[m] >= kk) break;
                        node[i] = node[m]; key[i] = key[m]; i = m;
                    }
                    node[i] = n; key[i] = kk;
                }
                return top;
            }
        }

        // 备用河道选线（最短路 / 最小爬升代价 A*）：排水场找不到符合“源→海/湖”规则且足够长的路径时使用。
        // 从源头格出发，目标为海洋（toLake=false）或湖泊（toLake=true，avoidLakeId>0 时必须是另一个湖）；
        // 代价 = 每步 1 + 上坡高度差 × 220（优先顺坡、少翻山），不穿越已有河流 / 非目标湖盆。
        private static List<int> RiverRouteAStar(ProceduralTerrain t, int sx, int sy, bool toLake, int avoidLakeId,
            int[] lakeId, bool[] lakeChan, bool[] riverChan, float[] filled, int w, int h,
            float[] g, int[] par, int[] stamp, ref int tick, RiverHeap heap)
        {
            int total = w * h;
            if (g == null) { g = new float[total]; par = new int[total]; stamp = new int[total]; }
            tick++;
            if (tick >= int.MaxValue - 4) { Array.Clear(stamp, 0, total); tick = 1; }
            heap.Clear();
            int start = sy * w + sx;
            g[start] = 0f; par[start] = -1; stamp[start] = tick;
            heap.Push(start, 0f);
            int goal = -1;
            while (!heap.Empty)
            {
                float key; int cur = heap.Pop(out key);
                if (cur != start && IsRiverGoal(t, cur, toLake, avoidLakeId, lakeId, lakeChan, w)) { goal = cur; break; }
                int cx = cur % w, cy = cur / w;
                float hc = t.Heights[cur];
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cx + dx, ny = cy + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int nb = ny * w + nx;
                    if (nb != start)
                    {
                        if (t.Heights[nb] > PlainBase + 0.32f) continue; // 不翻越 / 不切割高山峰顶
                        if (lakeChan[nb] && !IsRiverGoal(t, nb, toLake, avoidLakeId, lakeId, lakeChan, w)) continue;
                        if (t.WaterKind[nb] == 1 && !IsRiverGoal(t, nb, toLake, avoidLakeId, lakeId, lakeChan, w)) continue;
                        if (riverChan[nb]) continue; // 不沿已有河道重叠
                        if (avoidLakeId > 0 && lakeId[nb] == avoidLakeId) continue; // 不从源湖内部穿行
                    }
                    float dh = t.Heights[nb] - hc;
                    float ng = g[cur] + 1f + (dh > 0f ? dh * 900f : 0f);
                    if (stamp[nb] != tick || ng < g[nb])
                    {
                        stamp[nb] = tick; g[nb] = ng; par[nb] = cur;
                        heap.Push(nb, ng);
                    }
                }
            }
            if (goal < 0) return null;
            var path = new List<int>();
            for (int cur = goal; cur >= 0; cur = par[cur]) { path.Add(cur); if (cur == start) break; }
            path.Reverse();
            return path;
        }

        private static bool IsRiverGoal(ProceduralTerrain t, int c, bool toLake, int avoidLakeId, int[] lakeId, bool[] lakeChan, int w)
        {
            if (toLake) return lakeChan[c] && (avoidLakeId <= 0 || lakeId[c] != avoidLakeId);
            return t.WaterKind[c] == 1;
        }

        private static void CarveRivers(ProceduralTerrain t, TerrainGenParams gen, ref Rng rng, float[] riverSurf, bool[] riverChan,
            bool[] lakeChan, float[] lakeSurf, List<Outlet> outlets, float[] filled, byte[] parentDir, double targetArea)
        {
            int w = t.Width, h = t.Height;
            float span = Math.Min(w, h);
            const int bucket = 16; int nbX = (w + bucket - 1) / bucket, nbY = (h + bucket - 1) / bucket;
            var raster = new List<Pt>(2048);
            var path = new List<RiverSample>(2048);
            var sources = new List<Pt>();
            var near = new List<int>();
            double covered = 0.0;
            const int maxRivers = 256;
            var lakeSrc = new List<Outlet>();
            var lakeSrcUsed = new List<bool>();
            float[] aG = null; int[] aPar = null; int[] aStamp = null; int aTick = 0; var aHeap = new RiverHeap(); // 备用 A* 选线缓冲（首次使用时分配）
            var seenOut = new HashSet<int>();
            Action<Outlet> addLakeSrc = (o) =>
            {
                int oi = o.OutY * w + o.OutX;
                if (oi < 0 || oi >= w * h || seenOut.Contains(oi)) return;
                seenOut.Add(oi); lakeSrc.Add(o); lakeSrcUsed.Add(false);
            };
            for (int k = 0; k < outlets.Count; k++) addLakeSrc(outlets[k]);
            var lakeId = new int[w * h]; // 湖泊连通块编号（0 = 非湖盆），用于保证“湖泊→湖泊”不流回同一个湖
            int lakeComp = 0;
            // 湖泊源头候选：对每个湖泊（lakeChan 连通块）在岸外陆地上按 16 个角度扇区各取最低的出口格，
            // 这样每个湖都能作为多条河流的源头（不再只限“水位到达岸口的溢流湖”）
            {
                int total0 = w * h;
                var comp = new int[total0];
                var stack = new int[total0];
                var cellsList = new List<int>(512);
                for (int i = 0; i < total0; i++)
                {
                    if (!lakeChan[i] || comp[i] != 0) continue;
                    int sp = 0; cellsList.Clear(); comp[i] = 1; stack[sp++] = i;
                    double sx = 0, sy = 0, ss = 0;
                    int thisLid = lakeComp + 1;
                    while (sp > 0)
                    {
                        int c = stack[--sp]; cellsList.Add(c);
                        lakeId[c] = thisLid;
                        int cx = c % w, cy = c / w; sx += cx; sy += cy; ss += lakeSurf[c];
                        if (cx > 0 && lakeChan[c - 1] && comp[c - 1] == 0) { comp[c - 1] = 1; stack[sp++] = c - 1; }
                        if (cx < w - 1 && lakeChan[c + 1] && comp[c + 1] == 0) { comp[c + 1] = 1; stack[sp++] = c + 1; }
                        if (cy > 0 && lakeChan[c - w] && comp[c - w] == 0) { comp[c - w] = 1; stack[sp++] = c - w; }
                        if (cy < h - 1 && lakeChan[c + w] && comp[c + w] == 0) { comp[c + w] = 1; stack[sp++] = c + w; }
                    }
                    lakeComp = thisLid;
                    int cnt = cellsList.Count;
                    if (cnt < 6) continue;
                    float lcx = (float)(sx / cnt), lcy = (float)(sy / cnt), lsurf = (float)(ss / cnt);
                    float[] secH = new float[16]; int[] secCell = new int[16];
                    for (int k = 0; k < 16; k++) { secH[k] = float.MaxValue; secCell[k] = -1; }
                    for (int q = 0; q < cnt; q++)
                    {
                        int c = cellsList[q]; int cx = c % w, cy = c / w;
                        int[] nbs = { cx > 0 ? c - 1 : -1, cx < w - 1 ? c + 1 : -1, cy > 0 ? c - w : -1, cy < h - 1 ? c + w : -1 };
                        for (int dir = 0; dir < 4; dir++)
                        {
                            int nb = nbs[dir]; if (nb < 0) continue;
                            if (lakeChan[nb] || t.WaterKind[nb] != 0) continue; // 只取岸外陆地格
                            float ang = (float)Math.Atan2(nb / w - cy, nb % w - cx);
                            int sec = (int)((ang + Math.PI) / (2.0 * Math.PI) * 16.0) & 15;
                            float hh = t.Heights[nb];
                            if (hh < secH[sec]) { secH[sec] = hh; secCell[sec] = nb; }
                        }
                    }
                    for (int k = 0; k < 16; k++)
                    {
                        int oc = secCell[k]; if (oc < 0) continue;
                        addLakeSrc(new Outlet { LakeX = lcx, LakeY = lcy, OutX = oc % w, OutY = oc / w, Surf = lsurf });
                    }
                }
            }
            int minRiverPts = Math.Max(10, (int)(span * 0.025f)); // 独立河流的最小径流路径长度（格），过滤“流几步又回到同一个湖”的假河
            Func<Outlet, int> getLakeIdOfOutlet = (o) =>
            {
                int cx = (int)Math.Round(o.LakeX), cy = (int)Math.Round(o.LakeY);
                if (cx >= 0 && cy >= 0 && cx < w && cy < h && lakeChan[cy * w + cx]) return lakeId[cy * w + cx];
                for (int rr = 1; rr <= 12; rr++)
                {
                    for (int gy = -rr; gy <= rr; gy++)
                    for (int gx = -rr; gx <= rr; gx++)
                    {
                        if (Math.Abs(gx) != rr && Math.Abs(gy) != rr) continue;
                        int x2 = cx + gx, y2 = cy + gy;
                        if (x2 < 0 || y2 < 0 || x2 >= w || y2 >= h) continue;
                        int c2 = y2 * w + x2;
                        if (lakeChan[c2]) return lakeId[c2];
                    }
                }
                return 0;
            };
            // 四种河流情形（源头 → 河口）：0 山脉→大海 / 1 山脉→湖泊 / 2 湖泊→大海 / 3 湖泊→湖泊（比例默认各 25%）
            float[] catRatio = {
                Math.Max(0f, gen.RiverMountainToSeaRatio), Math.Max(0f, gen.RiverMountainToLakeRatio),
                Math.Max(0f, gen.RiverLakeToSeaRatio), Math.Max(0f, gen.RiverLakeToLakeRatio) };
            float catSum = catRatio[0] + catRatio[1] + catRatio[2] + catRatio[3];
            if (catSum < 1e-4f) { for (int k = 0; k < 4; k++) catRatio[k] = 0.25f; catSum = 1f; }
            for (int k = 0; k < 4; k++) catRatio[k] /= catSum;
            int[] catCount = new int[4];
            int[] catOrder = { 2, 3, 0, 1 };
            bool[] failedCat = new bool[4];
            int made = 0;
            int wantCount = gen.RiverCount > 0 ? Math.Min(gen.RiverCount, maxRivers) : 0;
            for (int r = 0; r < maxRivers; r++)
            {
                if (wantCount > 0) { if (made >= wantCount) break; }
                else if (covered >= targetArea) break;
                raster.Clear(); path.Clear();
                // 选当前缺口最大的情形：目标比例 × (已生成+1) − 该情形已生成条数（并列时按 湖泊→大海、湖泊→湖泊、山脉→大海、山脉→湖泊 顺序）
                int cat = -1; float bestDef = -1e9f;
                for (int oi = 0; oi < 4; oi++)
                {
                    int k = catOrder[oi];
                    if (failedCat[k] || catRatio[k] <= 0f) continue; // 比例为 0 的情形不生成（某情形不可用时只在正比例情形间归一化）
                    float def = catRatio[k] * (made + 1) - catCount[k];
                    if (def > bestDef + 1e-5f) { bestDef = def; cat = k; }
                }
                if (cat < 0) break;
                bool srcMountain = cat < 2, dstLake = (cat & 1) == 1;
                int kind; // 1 山脉源头 / 2 湖泊源头
                if (!srcMountain)
                {
                    bool found = false;
                    int nCand = lakeSrc.Count;
                    int startCi = nCand > 0 ? rng.Range(0, nCand) : 0;
                    for (int pass = 0; pass < nCand && !found; pass++)
                    {
                        int ci = (startCi + pass) % nCand;
                        if (lakeSrcUsed[ci]) continue;
                        Outlet ot = lakeSrc[ci];
                        raster.Clear();
                        TraceFlow(ot.OutX, ot.OutY, raster, t, filled, parentDir, riverChan, lakeChan, w, h);
                        if (raster.Count < minRiverPts) { raster.Clear(); continue; }
                        int endK = RiverEndKind(t, raster, lakeChan, filled, w, h);
                        if (endK == 0) { raster.Clear(); continue; }
                        if (dstLake)
                        {
                            if (endK != 2) { raster.Clear(); continue; }
                            Pt lastP = raster[raster.Count - 1];
                            int li = (int)lastP.Y * w + (int)lastP.X;
                            int endLid = lakeId[li];
                            if (endLid == 0)
                            {
                                for (int rr = 1; rr <= 14 && endLid == 0; rr++)
                                    for (int ey = -rr; ey <= rr && endLid == 0; ey++)
                                    for (int ex = -rr; ex <= rr; ex++)
                                    {
                                        int x2 = (int)lastP.X + ex, y2 = (int)lastP.Y + ey;
                                        if (x2 < 0 || y2 < 0 || x2 >= w || y2 >= h) continue;
                                        int c2 = y2 * w + x2;
                                        if (lakeChan[c2]) { endLid = lakeId[c2]; break; }
                                    }
                            }
                            int srcLid = getLakeIdOfOutlet(ot);
                            if (srcLid > 0 && endLid == srcLid) { raster.Clear(); continue; } // 不能流回同一个湖（会变成很短的假河）
                        }
                        else if (endK != 1) { raster.Clear(); continue; } // 湖泊→大海：终点必须是海
                        lakeSrcUsed[ci] = true;
                        float dx = ot.OutX - ot.LakeX, dy = ot.OutY - ot.LakeY;
                        float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (dl < 1e-3f) { dx = 1f; dy = 0f; dl = 1f; }
                        dx /= dl; dy /= dl;
                        float Rl = dl / 1.46f;
                        for (int q = 0; q < 3; q++)
                        {
                            float rr = Rl * (0.78f + 0.22f * q);
                            path.Add(new RiverSample { X = ot.LakeX + dx * rr, Y = ot.LakeY + dy * rr, Surf = ot.Surf, T = 0f });
                        }
                        float surf = ot.Surf;
                        for (int q = 0; q < raster.Count; q++)
                        {
                            float hh = SampleHeight(t, raster[q].X, raster[q].Y);
                            if (hh < surf) surf = hh;
                            if (surf < t.SeaLevel + 0.006f) surf = t.SeaLevel + 0.006f; // 河面不低于海平面（避免在河口附近切出低于海平面的内陆水坑）
                            path.Add(new RiverSample { X = raster[q].X, Y = raster[q].Y, Surf = surf, T = 0f });
                        }
                        found = true; break;
                    }
                    if (!found)
                    {
                        // 备用：排水场没有符合条件的湖源路径 → 用最小爬升 A* 从任一未用湖口寻路到大海 / 另一个湖
                        int nCand2 = lakeSrc.Count;
                        int startCi2 = nCand2 > 0 ? rng.Range(0, nCand2) : 0;
                        for (int pass = 0; pass < nCand2 && !found; pass++)
                        {
                            int ci = (startCi2 + pass) % nCand2;
                            if (lakeSrcUsed[ci]) continue;
                            Outlet ot = lakeSrc[ci];
                            int srcLid = getLakeIdOfOutlet(ot);
                            if (dstLake && srcLid <= 0) continue;
                            var route = RiverRouteAStar(t, ot.OutX, ot.OutY, dstLake, dstLake ? srcLid : 0, lakeId, lakeChan, riverChan, filled, w, h, aG, aPar, aStamp, ref aTick, aHeap);
                            if (route != null && route.Count >= minRiverPts)
                            {
                                lakeSrcUsed[ci] = true;
                                float dx = ot.OutX - ot.LakeX, dy = ot.OutY - ot.LakeY;
                                float dl = (float)Math.Sqrt(dx * dx + dy * dy);
                                if (dl < 1e-3f) { dx = 1f; dy = 0f; dl = 1f; }
                                dx /= dl; dy /= dl;
                                float Rl = dl / 1.46f;
                                for (int q = 0; q < 3; q++)
                                {
                                    float rr = Rl * (0.78f + 0.22f * q);
                                    path.Add(new RiverSample { X = ot.LakeX + dx * rr, Y = ot.LakeY + dy * rr, Surf = ot.Surf, T = 0f });
                                }
                                float surf2 = ot.Surf;
                                for (int q = 0; q < route.Count; q++)
                                {
                                    float hh = SampleHeight(t, route[q] % w, route[q] / w);
                                    if (hh < surf2) surf2 = hh;
                                    if (surf2 < t.SeaLevel + 0.006f) surf2 = t.SeaLevel + 0.006f;
                                    path.Add(new RiverSample { X = route[q] % w, Y = route[q] / w, Surf = surf2, T = 0f });
                                }
                                found = true;
                            }
                        }
                    }
                    if (!found) { failedCat[cat] = true; continue; }
                    kind = 2;
                }
                else
                {
                    bool found = false;
                    int tries = 0, maxTries = 4000;
                    float edgeX = w * 0.04f, edgeY = h * 0.04f;
                    while (tries < maxTries && !found)
                    {
                        tries++;
                        float srcX = rng.Range(edgeX, w - edgeX), srcY = rng.Range(edgeY, h - edgeY);
                        int ci = (int)srcY * w + (int)srcX;
                        if (t.WaterKind[ci] != 0 || lakeChan[ci]) continue;
                        if (t.Region == null || t.Region[ci] != 2) continue; // 只允许山脉区
                        float hh0 = t.Heights[ci];
                        if (hh0 < PlainBase + 0.08f || hh0 > PlainBase + 0.30f) continue; // 山脉中高坡（不选峰顶，避免河道切平最高峰）
                        bool nearSrc = false;
                        for (int k2 = 0; k2 < sources.Count; k2++)
                        {
                            float ddx = sources[k2].X - srcX, ddy = sources[k2].Y - srcY;
                            if (ddx * ddx + ddy * ddy < span * 0.05f * span * 0.05f) { nearSrc = true; break; }
                        }
                        if (nearSrc) continue;
                        raster.Clear();
                        TraceFlow((int)srcX, (int)srcY, raster, t, filled, parentDir, riverChan, lakeChan, w, h);
                        if (raster.Count < minRiverPts) { raster.Clear(); continue; }
                        int endK = RiverEndKind(t, raster, lakeChan, filled, w, h);
                        if (endK == 0 || (endK == 2) != dstLake) { raster.Clear(); continue; } // 河口必须是目标类型（大海 / 湖泊）
                        sources.Add(new Pt { X = srcX, Y = srcY });
                        path.Clear();
                        float surf = SampleHeight(t, srcX, srcY);
                        for (int q = 0; q < raster.Count; q++)
                        {
                            float hh = SampleHeight(t, raster[q].X, raster[q].Y);
                            if (hh < surf) surf = hh;
                            if (surf < t.SeaLevel + 0.006f) surf = t.SeaLevel + 0.006f; // 河面不低于海平面（避免在河口附近切出低于海平面的内陆水坑）
                            path.Add(new RiverSample { X = raster[q].X, Y = raster[q].Y, Surf = surf, T = 0f });
                        }
                        found = true;
                    }
                    if (!found)
                    {
                        // 备用：排水场没有符合条件的山脉源路径 → 用最小爬升 A* 从山脉高地寻路到目标类型（大海 / 湖泊）
                        for (int attempt2 = 0; attempt2 < 400 && !found; attempt2++)
                        {
                            float srcX = rng.Range(edgeX, w - edgeX), srcY = rng.Range(edgeY, h - edgeY);
                            int ci = (int)srcY * w + (int)srcX;
                            if (t.WaterKind[ci] != 0 || lakeChan[ci]) continue;
                            if (t.Region == null || t.Region[ci] != 2) continue;
                            if (t.Heights[ci] < PlainBase + 0.08f || t.Heights[ci] > PlainBase + 0.30f) continue;
                            var route = RiverRouteAStar(t, (int)srcX, (int)srcY, dstLake, 0, lakeId, lakeChan, riverChan, filled, w, h, aG, aPar, aStamp, ref aTick, aHeap);
                            if (route == null || route.Count < minRiverPts) continue;
                            found = true;
                            sources.Add(new Pt { X = (int)srcX, Y = (int)srcY });
                            float surf2 = SampleHeight(t, (int)srcX, (int)srcY);
                            for (int q = 0; q < route.Count; q++)
                            {
                                float hh = SampleHeight(t, route[q] % w, route[q] / w);
                                if (hh < surf2) surf2 = hh;
                                if (surf2 < t.SeaLevel + 0.006f) surf2 = t.SeaLevel + 0.006f;
                                path.Add(new RiverSample { X = route[q] % w, Y = route[q] / w, Surf = surf2, T = 0f });
                            }
                        }
                    }
                    if (!found) { failedCat[cat] = true; continue; }
                    kind = 1;
                }
                if (path.Count < 4) { failedCat[cat] = true; continue; }
                if (path.Count < 4) continue;
                float totalLen = 0f;
                for (int i = 1; i < path.Count; i++) totalLen += Dist(path[i - 1], path[i]);
                if (totalLen < 4f) continue;
                float acc = 0f; path[0] = new RiverSample { X = path[0].X, Y = path[0].Y, Surf = path[0].Surf, T = 0f };
                for (int i = 1; i < path.Count; i++)
                {
                    acc += Dist(path[i - 1], path[i]);
                    RiverSample rs = path[i]; rs.T = acc / totalLen; path[i] = rs;
                }
                List<RiverSample> smooth = SmoothResample(path, 1.5f);
                int ns = smooth.Count;
                if (ns < 3) continue;
                // 河道轻微蜿蜒：沿程法线方向叠加低频正弦偏移（两端包络渐隐到 0 → 源头 / 河口位置不变，中段略微摆动）
                if (ns >= 6)
                {
                    float totalL = 0f;
                    for (int i = 1; i < ns; i++) totalL += Dist(smooth[i - 1], smooth[i]);
                    float waveLen = Math.Max(36f, 12f * gen.RiverWidth); // 蜿蜒波长（格）：随河口半宽略增（默认 96 格）
                    float waves = Math.Max(1f, totalL / waveLen);
                    float amp = Math.Min(4f, 0.9f + 0.18f * gen.RiverWidth); // 蜿蜒幅度（格）：默认 8 格半宽 → 约 2.3 格（略微蜿蜒）
                    float ph1 = rng.Float() * 6.2831853f, ph2 = rng.Float() * 6.2831853f;
                    for (int i = 0; i < ns; i++)
                    {
                        float tt2 = smooth[i].T;
                        float env = (float)Math.Sin(Math.PI * Math.Min(1f, Math.Max(0f, tt2)));
                        env = env * env; // 两端更平缓地收束
                        float f = amp * env * ((float)Math.Sin(2.0 * Math.PI * waves * tt2 + ph1) + 0.35f * (float)Math.Sin(2.0 * Math.PI * waves * 2.3f * tt2 + ph2));
                        if (Math.Abs(f) < 1e-4f) continue;
                        int ia = Math.Max(0, i - 1), ib = Math.Min(ns - 1, i + 1);
                        float tx = smooth[ib].X - smooth[ia].X, ty = smooth[ib].Y - smooth[ia].Y;
                        float tlen = (float)Math.Sqrt(tx * tx + ty * ty);
                        if (tlen < 1e-4f) continue;
                        RiverSample rs = smooth[i];
                        rs.X = Math.Min(w - 1.001f, Math.Max(0f, rs.X + (-ty / tlen) * f));
                        rs.Y = Math.Min(h - 1.001f, Math.Max(0f, rs.Y + (tx / tlen) * f));
                        smooth[i] = rs;
                    }
                }
                var hw = new float[ns]; var surfArr = new float[ns];
                // 起点半宽：湖口溢流 2.2 格，高地 / 泉水 1.6 格；沿程增长到“河口半宽”
                float startW = kind == 2 ? 2.2f : 1.6f;
                float maxHalfW = Math.Max(startW, gen.RiverWidth);
                for (int i = 0; i < ns; i++)
                {
                    float tt = smooth[i].T;
                    hw[i] = startW + (maxHalfW - startW) * (float)Math.Pow(tt, 0.85f);
                    surfArr[i] = smooth[i].Surf;
                }
                // 桶加速：每个像素只需检查邻域桶内的采样点
                var buckets = new List<int>[nbX * nbY];
                for (int i = 0; i < ns; i++)
                {
                    int bx = Math.Min(nbX - 1, Math.Max(0, (int)(smooth[i].X / bucket))), by = Math.Min(nbY - 1, Math.Max(0, (int)(smooth[i].Y / bucket)));
                    int key = by * nbX + bx; if (buckets[key] == null) buckets[key] = new List<int>(8); buckets[key].Add(i);
                }
                const int R = 4;
                double added = 0.0;
                for (int by = 0; by < nbY; by++)
                for (int bx = 0; bx < nbX; bx++)
                {
                    near.Clear();
                    for (int oy = -R; oy <= R; oy++)
                    {
                        int ny2 = by + oy; if (ny2 < 0 || ny2 >= nbY) continue;
                        for (int ox = -R; ox <= R; ox++)
                        {
                            int nx2 = bx + ox; if (nx2 < 0 || nx2 >= nbX) continue;
                            var list = buckets[ny2 * nbX + nx2]; if (list != null) near.AddRange(list);
                        }
                    }
                    if (near.Count == 0) continue;
                    int px0 = bx * bucket, py0 = by * bucket, px1 = Math.Min(w, px0 + bucket), py1 = Math.Min(h, py0 + bucket);
                    for (int y = py0; y < py1; y++)
                    for (int x = px0; x < px1; x++)
                    {
                        int idx = y * w + x;
                        if (t.WaterKind[idx] == 1 || lakeChan[idx]) continue; // 不改动海洋与湖盆
                        if (t.Heights[idx] > PlainBase + 0.32f) continue;    // 高山峰顶区域不切割（保留山峰高度）
                        float best = float.MaxValue; int bi = -1;
                        for (int q = 0; q < near.Count; q++)
                        {
                            int si = near[q]; float dx = x - smooth[si].X, dy = y - smooth[si].Y; float d2 = dx * dx + dy * dy;
                            if (d2 < best) { best = d2; bi = si; }
                        }
                        if (bi < 0) continue;
                        float d = (float)Math.Sqrt(best);
                        float ww = hw[bi], ws = surfArr[bi];
                        if (d <= ww)
                        {
                            float bed = ws - 0.014f - 0.02f * (1f - d / ww); // 河床边缘低于水面 0.014，与外侧河岸缓坡连续衔接
                            if (t.Heights[idx] > bed) t.Heights[idx] = bed;
                            if (!riverChan[idx]) { riverChan[idx] = true; covered += 1.0; added += 1.0; }
                            riverSurf[idx] = ws;
                        }
                        else
                        {
                            float e = d - ww;
                            if (e < ValleyRange)
                            {
                                float bankBase = Math.Max(ws - 0.014f, t.SeaLevel + 0.002f); // 河岸不低于海平面（避免河口段岸坡切入海平面以下形成内陆小水坑）
                                float val = bankBase + ValleySlope * e + 0.00007f * e * e; // 从河床边缘起缓坡抬升（无台阶）
                                if (t.Heights[idx] > val) t.Heights[idx] = val;
                            }
                        }
                    }
                }
                if (added > 0.0)
                {
                    made++;
                    catCount[cat]++;
                    if (kind == 2) t.RiverFromLake++; else t.RiverFromHighland++; // RiverFromLake = 湖泊源头；RiverFromHighland = 山脉源头；RiverFromSpring 恒为 0
                    if (cat == 0) t.RiverM2S++; else if (cat == 1) t.RiverM2L++; else if (cat == 2) t.RiverL2S++; else t.RiverL2L++;
                }
                else { failedCat[cat] = true; } // 该情形无法下切河床 → 本轮不再尝试，避免死循环
            }
        }

        // 7b. 湖泊：按“湖泊占比”目标面积生成湖盆（湖底高度 + 统一水位 + 不规则轮廓），湖半径自动适配剩余面积
        // 溢流规则：取湖岸环带最低点为出口；若湖水位达到出口高度，水位钳制到出口略下方并记录出口，供河流从最低处溢出
        private static void CarveLakes(ProceduralTerrain t, TerrainGenParams gen, ref Rng rng, Perlin pShape, float[] lakeSurf, bool[] lakeChan, List<Outlet> outlets)
        {
            int w = t.Width, h = t.Height;
            bool countMode = gen.LakeCount > 0;
            double targetArea = countMode ? 0.0 : Math.Max(0.0, (double)gen.LakeRatio) * w * h;
            double covered = 0.0;
            int lakeStart = t.LakeCount;
            var centers = new List<Pt>(); var radii = new List<float>();
            var thisLakeCells = new List<int>(4096);
            int attemptsMax = countMode ? Math.Max(gen.LakeCount * 30, 300) : 2000;
            for (int l = 0; l < attemptsMax; l++)
            {
                float Rfit;
                if (countMode)
                {
                    if (t.LakeCount - lakeStart >= gen.LakeCount) break;
                    Rfit = 34f;
                }
                else
                {
                    double remaining = targetArea - covered;
                    if (remaining <= 0.0) break;
                    Rfit = (float)Math.Sqrt(remaining / Math.PI / 0.85);
                }
                float Rl = Math.Min(rng.Range(18f, 34f), Rfit);
                if (Rl < 6f) Rl = 6f;
                float cx = -1f, cy = -1f, bestScore = float.MinValue;
                for (int tries = 0; tries < 600; tries++)
                {
                    float x = rng.Range(w * 0.12f, w * 0.88f), y = rng.Range(h * 0.12f, h * 0.88f);
                    int ix = (int)x, iy = (int)y, ci = iy * w + ix;
                    if (t.WaterKind[ci] != 0) continue;
                    if (t.Region != null && t.Region[ci] == 2) continue;
                    float hh = t.Heights[ci];
                    if (hh < PlainBase - 0.015f || hh > PlainBase + 0.16f) continue;
                    // 湖岸四周不能紧邻海洋（避免湖海连成一片）
                    bool nearSea = false;
                    for (int k = 0; k < 8 && !nearSea; k++)
                    {
                        float ang = k * 0.7853982f;
                        int sx2 = ProceduralTerrain.Clamp(ix + (int)(Math.Cos(ang) * Rl * 1.25f), 0, w - 1);
                        int sy2 = ProceduralTerrain.Clamp(iy + (int)(Math.Sin(ang) * Rl * 1.25f), 0, h - 1);
                        if (t.WaterKind[sy2 * w + sx2] != 0) nearSea = true;
                    }
                    if (nearSea) continue;
                    bool nearOther = false;
                    for (int k = 0; k < centers.Count; k++)
                    {
                        float dx = centers[k].X - x, dy = centers[k].Y - y; float rr = (radii[k] + Rl) * 1.5f;
                        if (dx * dx + dy * dy < rr * rr) { nearOther = true; break; }
                    }
                    if (nearOther) continue;
                    float score = -(hh - PlainBase) + rng.Float() * 0.025f;
                    if (score > bestScore) { bestScore = score; cx = x; cy = y; }
                }
                if (cx < 0f) continue;
                float L = t.Heights[(int)cy * w + (int)cx] - 0.012f;
                if (L < t.SeaLevel + 0.02f) continue;
                float maxDepth = rng.Range(0.05f, 0.09f);
                centers.Add(new Pt { X = cx, Y = cy }); radii.Add(Rl);
                int rad = (int)(Rl * 2.55f) + 4; // 覆盖湖岸缓坡环带（Rl ~ 2.5Rl）
                int x0 = Math.Max(0, (int)cx - rad), x1 = Math.Min(w - 1, (int)cx + rad);
                int y0 = Math.Max(0, (int)cy - rad), y1 = Math.Min(h - 1, (int)cy + rad);
                float edgeH = L - 0.006f;
                float warpS = Rl * 0.42f;         // 轮廓域扭曲幅度
                float wf = 1.15f / Rl;            // 扭曲波长 ≈ 湖半径 → 形成湖湾与半岛
                thisLakeCells.Clear();
                int added = 0;
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - cx, dy = y - cy;
                    float wx = dx + (Fbm(pShape, x * wf + 11.3f, y * wf + 3.9f, 2, 2.0f, 0.5f) - 0.5f) * 2f * warpS;
                    float wy = dy + (Fbm(pShape, x * wf + 27.1f, y * wf + 19.7f, 2, 2.0f, 0.5f) - 0.5f) * 2f * warpS;
                    float dd = (float)Math.Sqrt(wx * wx + wy * wy);
                    dd *= 1f + 0.30f * (Fbm(pShape, x * 0.05f + 5.1f, y * 0.05f + 2.7f, 2, 2.0f, 0.5f) - 0.5f);
                    if (dd > Rl * 2.5f) continue;
                    int i = y * w + x;
                    if (dd < Rl)
                    {
                        float k = dd / Rl; float prof = 1f - k * k;
                        float basin = edgeH - maxDepth * (float)Math.Pow(prof, 1.3f);
                        t.Heights[i] = basin;
                        if (basin < L) { lakeChan[i] = true; lakeSurf[i] = L; added++; thisLakeCells.Add(i); }
                    }
                    else
                    {
                        // 湖岸缓坡：从湖岸（高度 = 湖水位 L）向外在 Rl ~ 2.5Rl 环带内平滑抬升到原地形，形成连续岸坡而不是陡坎
                        float tt = SmoothStep(Rl, Rl * 2.5f, dd);
                        float bank = L + (t.Heights[i] - L) * tt;
                        if (t.Heights[i] > bank) t.Heights[i] = bank; // 只削低（形成向湖面下降的缓坡），不无故抬高外围地形
                        else t.Heights[i] = t.Heights[i] + (L - t.Heights[i]) * (1f - tt) * 0.35f; // 外侧低于湖面的洼地轻微回填，避免干涸深坑
                    }
                }
                covered += added;
                t.LakeCount++;
                // 湖岸缓坡上的最低岸口 = 溢流出口（缓坡岸线：湖岸从湖水位 L 起向外平滑抬升，岸口高度贴近 L 的湖泊视为可溢流）
                float rimMin = float.MaxValue; int rimX = -1, rimY = -1;
                for (int k = 0; k < 64; k++)
                {
                    double ang = k * (Math.PI * 2.0 / 64.0);
                    for (int ri = 0; ri < 2; ri++)
                    {
                        float rr = (ri == 0 ? 1.30f : 1.45f) * Rl;
                        int rx = (int)Math.Round(cx + Math.Cos(ang) * rr), ry = (int)Math.Round(cy + Math.Sin(ang) * rr);
                        if (rx < 0 || ry < 0 || rx >= w || ry >= h) continue;
                        float rh = t.Heights[ry * w + rx];
                        if (rh < rimMin) { rimMin = rh; rimX = rx; rimY = ry; }
                    }
                }
                // 若湖水位接近岸口高度（≤ L + 0.005）→ 溢流：水位钳制到出口略下方，记录出口供河流从最低处流出
                if (rimX >= 0 && rimMin <= L + 0.005f && rimMin > t.SeaLevel + 0.018f)
                {
                    float newL = Math.Max(t.SeaLevel + 0.008f, Math.Min(rimMin, L + 0.005f) - 0.002f);
                    for (int q = 0; q < thisLakeCells.Count; q++) lakeSurf[thisLakeCells[q]] = newL;
                    outlets.Add(new Outlet { LakeX = cx, LakeY = cy, OutX = rimX, OutY = rimY, Surf = newL });
                    t.OverflowLakeCount++;
                }
            }
        }
    }
}
