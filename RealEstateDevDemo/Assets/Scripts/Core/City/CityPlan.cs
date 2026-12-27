using System;
using System.Collections.Generic;
using System.IO;

namespace RealEstateDemo.Core
{
    // 城市整体空间形态：单中心 / 多中心 / 线性（沿河、海岸或随机轴线带状发展）
    public enum UrbanStructure : byte { SingleCenter = 0, MultiCenter = 1, Linear = 2 }

    // 宏观用地功能
    public enum LandUse : byte
    {
        None = 0,        // 水域（非陆地）
        Undeveloped = 1, // 未开发土地（仅指可建设陆地中尚未开发的部分）
        Ecological = 2,  // 生态保护区（陡峭山地、森林、湿地等不可建设自然用地）
        Residential = 3, // 住宅区
        Commercial = 4,  // 商业区
        Industrial = 5,  // 工业区
        Public = 6,      // 公共设施区
        OldTown = 7      // 老城区（历史核心，含多种老旧用地）
    }

    // 土地开发状态
    public enum DevelopmentStatus : byte { Undeveloped = 0, Developed = 1, Renewal = 2 }

    // 老城区内部构成（城市更新玩法基础）
    public enum LegacyKind : byte { None = 0, OldResidential = 1, OldIndustrial = 2, LowEfficiencyCommercial = 3, Abandoned = 4 }

    // 宏观空间规划参数
    public class CityPlanParams
    {
        public float UndevelopedRatio = 0.15f; // 未开发土地占可建设陆地比例（默认参数集：土地利用比例 0.85 → 未开发 0.15）
        public int LandSourceBias = 0;         // 城市用地来源倾向：-1 偏草地；0 均衡；1 偏平原（影响草地 / 平原哪类先被转化为城市）
        public float ZoneShareMin = 0f;        // 全局：单个片区目标面积占其功能类型总面积的比例下限（0~1；按类型未单独设定时生效）
        public float ZoneShareMax = 1f;        // 全局：单个片区目标面积占其功能类型总面积的比例上限（0~1）
        // 按功能类型单独设定的单片区面积上下限（下标：0 老城 1 商业 2 住宅 3 工业 4 公共设施；<0 = 沿用全局 ZoneShareMin / ZoneShareMax）
        public float[] ZoneMinByType = { 0.09f, 0.06f, 0.13f, 0.08f, 0.00f }; // 默认参数集单片区下限（老城/商业/住宅/工业/公共）
        public float[] ZoneMaxByType = { 0.30f, 0.20f, 0.20f, 0.16f, 0.03f }; // 默认参数集单片区上限
        public int StructureChoice = 1;        // -1 自动随机；0 单中心；1 多中心；2 线性（默认参数集：多中心）
        public float CommercialShare = 0.14f;  // 以下 5 项为已开发土地中各功能占比（自动归一化；默认参数集 老城 0.22 / 商业 0.14 / 住宅 0.25 / 工业 0.14 / 公共 0.19）
        public float ResidentialShare = 0.25f;
        public float OldTownShare = 0.22f;
        public float IndustrialShare = 0.14f;
        public float PublicShare = 0.19f;
        public float RenewalShare = 0.70f;     // 老城区中待更新（旧改）比例
        public int CenterCount = 0;            // 多中心 / 线性的中心个数（0 = 自动 3~5，含主中心）
        public CityPlanParams Clone()
        {
            var c = (CityPlanParams)MemberwiseClone();
            c.ZoneMinByType = (float[])ZoneMinByType.Clone();
            c.ZoneMaxByType = (float[])ZoneMaxByType.Clone();
            return c;
        }
    }

    // 片区（由加权随机种子 + 约束生长生成，供后续道路 / 建筑阶段使用）
    public class UrbanZone
    {
        public ushort Id;
        public LandUse Type;
        public int SeedX, SeedY;
        public int TargetCells, ActualCells;
        public float SeedWeight;
        public float Centrality;   // 种子处中心性 0..1
        public int HeightPeak;     // 片区内最高建筑高度潜力（层）
        public float FarPeak;      // 片区内最高容积率潜力
        public float DensityPeak;  // 片区内最高开发密度
    }

    public class CityPlan
    {
        public int Width, Height, Seed;
        public UrbanStructure Structure;
        public CityPlanParams Params;
        public byte[] LandUse;      // LandUse 枚举（每格）
        public byte[] Status;       // DevelopmentStatus 枚举（每格）
        public byte[] Legacy;       // LegacyKind 枚举（老城区构成，每格）
        public byte[] HeightLimit;  // 建筑高度潜力（层，0 = 非建设用地）
        public byte[] Density;      // 开发密度（建筑密度 %，0~100）
        public byte[] FarTenths;    // 容积率潜力 ×10（0~255 → 0~25.5）
        public ushort[] ZoneId;     // 所属片区编号（Zones 下标 + 1；0 = 无）
        public List<UrbanZone> Zones = new List<UrbanZone>();
        public List<int> CenterX = new List<int>();
        public List<int> CenterY = new List<int>();
        public List<float> CenterWeight = new List<float>();

        // 统计（生成时写入，不存档；Load 后自动重算）
        public int WaterCells, EcologicalCells, BuildableCells, DevelopedCells, RenewalCells, UndevelopedCells;
        public int[] UseCells = new int[8];
        public int[] LegacyCells = new int[5];
        // 土地利用来源统计：可建设陆地中来自平原 / 草地的格数，以及其中已转化为城市用地的格数（存档附加在末尾）
        public int PlainCells, GrassCells, PlainUrbanCells, GrassUrbanCells;

        public int CellCount { get { return Width * Height; } }
        public int Index(int x, int y) { return y * Width + x; }
        public float UndevelopedOfBuildable { get { return BuildableCells > 0 ? UndevelopedCells / (float)BuildableCells : 0f; } }
        public int CityCells { get { return DevelopedCells + RenewalCells; } } // 已开发（含待更新）

        public void RecomputeStats()
        {
            int total = Width * Height;
            WaterCells = EcologicalCells = BuildableCells = DevelopedCells = RenewalCells = UndevelopedCells = 0;
            for (int i = 0; i < UseCells.Length; i++) UseCells[i] = 0;
            for (int i = 0; i < LegacyCells.Length; i++) LegacyCells[i] = 0;
            for (int i = 0; i < total; i++)
            {
                byte lu = LandUse[i], st = Status[i], lg = Legacy[i];
                if (lu < UseCells.Length) UseCells[lu]++;
                if (lg < LegacyCells.Length) LegacyCells[lg]++;
                if (lu == (byte)RealEstateDemo.Core.LandUse.None) WaterCells++;
                else if (lu == (byte)RealEstateDemo.Core.LandUse.Ecological) EcologicalCells++;
                else
                {
                    BuildableCells++;
                    if (lu == (byte)RealEstateDemo.Core.LandUse.Undeveloped && st == (byte)DevelopmentStatus.Undeveloped) UndevelopedCells++;
                    else if (st == (byte)DevelopmentStatus.Renewal) RenewalCells++;
                    else DevelopedCells++;
                }
            }
        }

        private const int Magic = 0x43495459; // CITY

        public void Save(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var wr = new BinaryWriter(fs))
            {
                wr.Write(Magic);
                wr.Write(Width); wr.Write(Height); wr.Write(Seed); wr.Write((byte)Structure);
                wr.Write(Params.UndevelopedRatio); wr.Write(Params.StructureChoice);
                wr.Write(Params.CommercialShare); wr.Write(Params.ResidentialShare); wr.Write(Params.OldTownShare);
                wr.Write(Params.IndustrialShare); wr.Write(Params.PublicShare); wr.Write(Params.RenewalShare); wr.Write(Params.CenterCount);
                int total = Width * Height;
                wr.Write(LandUse); wr.Write(Status); wr.Write(Legacy);
                wr.Write(HeightLimit); wr.Write(Density); wr.Write(FarTenths);
                wr.Write(total);
                for (int i = 0; i < total; i++) wr.Write(ZoneId[i]);
                wr.Write(Zones.Count);
                for (int i = 0; i < Zones.Count; i++)
                {
                    var z = Zones[i];
                    wr.Write(z.Id); wr.Write((byte)z.Type); wr.Write(z.SeedX); wr.Write(z.SeedY);
                    wr.Write(z.TargetCells); wr.Write(z.ActualCells); wr.Write(z.SeedWeight); wr.Write(z.Centrality);
                    wr.Write(z.HeightPeak); wr.Write(z.FarPeak); wr.Write(z.DensityPeak);
                }
                wr.Write(CenterX.Count);
                for (int i = 0; i < CenterX.Count; i++) { wr.Write(CenterX[i]); wr.Write(CenterY[i]); wr.Write(CenterWeight[i]); }
                wr.Write(Params.LandSourceBias); wr.Write(Params.ZoneShareMin); wr.Write(Params.ZoneShareMax);
                for (int q = 0; q < 5; q++) { wr.Write(Params.ZoneMinByType[q]); wr.Write(Params.ZoneMaxByType[q]); }
                wr.Write(PlainCells); wr.Write(GrassCells); wr.Write(PlainUrbanCells); wr.Write(GrassUrbanCells);
            }
        }

        public static CityPlan Load(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (var rd = new BinaryReader(fs))
            {
                if (rd.ReadInt32() != Magic) throw new InvalidDataException("不是有效的城市规划存档");
                var p = new CityPlan();
                p.Width = rd.ReadInt32(); p.Height = rd.ReadInt32(); p.Seed = rd.ReadInt32(); p.Structure = (UrbanStructure)rd.ReadByte();
                p.Params = new CityPlanParams
                {
                    UndevelopedRatio = rd.ReadSingle(), StructureChoice = rd.ReadInt32(),
                    CommercialShare = rd.ReadSingle(), ResidentialShare = rd.ReadSingle(), OldTownShare = rd.ReadSingle(),
                    IndustrialShare = rd.ReadSingle(), PublicShare = rd.ReadSingle(), RenewalShare = rd.ReadSingle(), CenterCount = rd.ReadInt32()
                };
                int total = p.Width * p.Height;
                p.LandUse = rd.ReadBytes(total); p.Status = rd.ReadBytes(total); p.Legacy = rd.ReadBytes(total);
                p.HeightLimit = rd.ReadBytes(total); p.Density = rd.ReadBytes(total); p.FarTenths = rd.ReadBytes(total);
                int zc = rd.ReadInt32(); p.ZoneId = new ushort[zc];
                for (int i = 0; i < zc; i++) p.ZoneId[i] = rd.ReadUInt16();
                int zn = rd.ReadInt32();
                for (int i = 0; i < zn; i++)
                {
                    var z = new UrbanZone
                    {
                        Id = rd.ReadUInt16(), Type = (LandUse)rd.ReadByte(), SeedX = rd.ReadInt32(), SeedY = rd.ReadInt32(),
                        TargetCells = rd.ReadInt32(), ActualCells = rd.ReadInt32(), SeedWeight = rd.ReadSingle(), Centrality = rd.ReadSingle(),
                        HeightPeak = rd.ReadInt32(), FarPeak = rd.ReadSingle(), DensityPeak = rd.ReadSingle()
                    };
                    p.Zones.Add(z);
                }
                int cc = rd.ReadInt32();
                for (int i = 0; i < cc; i++) { p.CenterX.Add(rd.ReadInt32()); p.CenterY.Add(rd.ReadInt32()); p.CenterWeight.Add(rd.ReadSingle()); }
                if (fs.Length - fs.Position >= 68)
                {
                    p.Params.LandSourceBias = rd.ReadInt32(); p.Params.ZoneShareMin = rd.ReadSingle(); p.Params.ZoneShareMax = rd.ReadSingle();
                    for (int q = 0; q < 5; q++) { p.Params.ZoneMinByType[q] = rd.ReadSingle(); p.Params.ZoneMaxByType[q] = rd.ReadSingle(); }
                    p.PlainCells = rd.ReadInt32(); p.GrassCells = rd.ReadInt32(); p.PlainUrbanCells = rd.ReadInt32(); p.GrassUrbanCells = rd.ReadInt32();
                }
                else if (fs.Length - fs.Position >= 28)
                {
                    p.Params.LandSourceBias = rd.ReadInt32(); p.Params.ZoneShareMin = rd.ReadSingle(); p.Params.ZoneShareMax = rd.ReadSingle();
                    p.PlainCells = rd.ReadInt32(); p.GrassCells = rd.ReadInt32(); p.PlainUrbanCells = rd.ReadInt32(); p.GrassUrbanCells = rd.ReadInt32();
                }
                else if (fs.Length - fs.Position >= 20)
                {
                    p.Params.LandSourceBias = rd.ReadInt32();
                    p.PlainCells = rd.ReadInt32(); p.GrassCells = rd.ReadInt32(); p.PlainUrbanCells = rd.ReadInt32(); p.GrassUrbanCells = rd.ReadInt32();
                }
                p.RecomputeStats();
                return p;
            }
        }
    }

    // 城市宏观空间布局规划器
    // 流程：地形可建设分析（水域 / 生态保护区 / 可建设用地）→ 成片可建设连通块筛选 → Perlin 噪声与水体距离特征
    //      → 形态与中心选址（加权随机采样）→ 目标面积与占比 → 各功能种子选址（Voronoi 种子 + 加权采样 + 约束 + 片区预留起步区）
    //      → 并行竞争生长（容量受限、噪声扭曲，按片区目标封顶）+ 缺口补足（边界扩展 / 邻接借地）
    //      → 土地利用比例（草地 / 平原 → 城市，其余保留为未开发土地）→ 老城区构成（老旧住宅/旧工业/低效商业/废弃）与待更新标记 → 高度/密度/容积率潜力
    public static class CityPlanner
    {
        private struct Rng
        {
            private uint s;
            public Rng(int seed) { s = (uint)seed; if (s == 0) s = 0x9E3779B9u; }
            public float Float() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s & 0xFFFFFFu) / 16777215f; }
            public int Range(int a, int b) { return a + (int)(Float() * (b - a)); }
        }

        private class SeedInfo
        {
            public int Cell, X, Y, TypeIndex;
            public float Weight, Centrality;
            public int Target;      // 目标面积（按权重 + 单片区占比上下限分配）
            public int MinTarget;   // 单片区面积下限（占类型总面积 Min 比例）
            public int MaxTarget;   // 单片区面积上限（占类型总面积 Max 比例；增长补足时片区最多长到这么大）
        }

        private class CellHeap
        {
            private int[] cell = new int[256];
            private float[] key = new float[256];
            private int[] seed = new int[256];
            public int Count;
            public void Push(float k, int c, int s)
            {
                if (Count >= cell.Length)
                {
                    int nl = cell.Length * 2;
                    Array.Resize(ref cell, nl); Array.Resize(ref key, nl); Array.Resize(ref seed, nl);
                }
                int i = Count++;
                cell[i] = c; key[i] = k; seed[i] = s;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (key[p] <= key[i]) break;
                    Swap(p, i); i = p;
                }
            }
            public bool Pop(out int c, out float k, out int s)
            {
                if (Count == 0) { c = -1; k = 0f; s = -1; return false; }
                c = cell[0]; k = key[0]; s = seed[0];
                Count--;
                if (Count > 0)
                {
                    cell[0] = cell[Count]; key[0] = key[Count]; seed[0] = seed[Count];
                    int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1, r = l + 1, m = i;
                        if (l < Count && key[l] < key[m]) m = l;
                        if (r < Count && key[r] < key[m]) m = r;
                        if (m == i) break;
                        Swap(i, m); i = m;
                    }
                }
                return true;
            }
            private void Swap(int a, int b)
            {
                int tc = cell[a]; cell[a] = cell[b]; cell[b] = tc;
                int ts = seed[a]; seed[a] = seed[b]; seed[b] = ts;
                float tk = key[a]; key[a] = key[b]; key[b] = tk;
            }
        }

        public static CityPlan Generate(ProceduralTerrain terrain, int seed, CityPlanParams gen = null, Action<float, string> progress = null)
        {
            if (gen == null) gen = new CityPlanParams(); else gen = gen.Clone();
            if (progress != null) progress(0.01f, "基础划分（水域 / 生态保护区 / 可建设陆地）");
            int w = terrain.Width, h = terrain.Height, total = w * h;
            var plan = new CityPlan { Width = w, Height = h, Seed = seed, Params = gen, Structure = UrbanStructure.SingleCenter };
            plan.LandUse = new byte[total]; plan.Status = new byte[total]; plan.Legacy = new byte[total];
            plan.HeightLimit = new byte[total]; plan.Density = new byte[total]; plan.FarTenths = new byte[total];
            plan.ZoneId = new ushort[total];
            var rng = new Rng(unchecked(seed * 9781 + terrain.Seed * 31 + 17));
            var pA = new Perlin(seed * 7919 + terrain.Seed * 13 + 5);
            var pB = new Perlin(seed * 104729 + terrain.Seed * 7 + 71);
            var pL = new Perlin(seed * 1299709 + terrain.Seed * 3 + 19);
            var pR = new Perlin(seed * 15485863 + 11);

            // ---------- 1. 可建设陆地 / 生态保护区 / 水域 ----------
            var buildable = new bool[total];
            var buildIdx = new List<int>(total / 2 + 16);
            for (int i = 0; i < total; i++)
            {
                if (terrain.WaterKind[i] != 0) { plan.LandUse[i] = (byte)LandUse.None; continue; }
                if (terrain.Buildable[i] && terrain.Heights[i] > terrain.SeaLevel + 0.03f)
                {
                    buildable[i] = true; buildIdx.Add(i);
                    plan.LandUse[i] = (byte)LandUse.Undeveloped; // 先全部记为未开发，后续被开发区块覆盖
                    plan.Status[i] = (byte)DevelopmentStatus.Undeveloped;
                }
                else
                {
                    // 陡峭山地、森林、湿地、低洼岸线等不可建设自然用地 → 生态保护区
                    plan.LandUse[i] = (byte)LandUse.Ecological;
                    plan.Status[i] = (byte)DevelopmentStatus.Undeveloped;
                }
            }
            int bc = buildIdx.Count;
            if (bc < 16) { plan.RecomputeStats(); return plan; }
            float unit = (float)Math.Sqrt(bc);
            float cr = Math.Max(6f, 0.18f * unit);

            // 可建设陆地连通块：城市只在最大连通块内选址发展（避免片区被不可建设用地割裂成“孤岛”而长不满目标面积）
            var compOf = new int[total];
            var compSize = new List<int>();
            var stack = new Stack<int>();
            for (int i = 0; i < total; i++)
            {
                compOf[i] = -1;
                if (buildable[i]) compOf[i] = 0; // 0 = 尚未访问
            }
            for (int k = 0; k < bc; k++)
            {
                int start = buildIdx[k];
                if (compOf[start] != 0) continue;
                int cid = compSize.Count + 1; int sz = 0;
                compOf[start] = cid; stack.Push(start);
                while (stack.Count > 0)
                {
                    int cur = stack.Pop(); sz++;
                    int x = cur % w, y = cur / w;
                    if (x > 0 && compOf[cur - 1] == 0) { compOf[cur - 1] = cid; stack.Push(cur - 1); }
                    if (x < w - 1 && compOf[cur + 1] == 0) { compOf[cur + 1] = cid; stack.Push(cur + 1); }
                    if (y > 0 && compOf[cur - w] == 0) { compOf[cur - w] = cid; stack.Push(cur - w); }
                    if (y < h - 1 && compOf[cur + w] == 0) { compOf[cur + w] = cid; stack.Push(cur + w); }
                }
                compSize.Add(sz);
            }
            // 只保留“成片”的可建设连通块（面积 ≥ max(1024 格, 可建设总面积的 1/16)），细碎零散的小块留给未开发土地；
            // 河流/海湾把陆地切成两三大片时，城市可以分布在这些主要成片区域内。
            var keepComp = new bool[compSize.Count + 1];
            int keepMin = Math.Max(1024, bc / 16);
            for (int ci = 0; ci < compSize.Count; ci++) if (compSize[ci] >= keepMin) keepComp[ci + 1] = true;
            var cityIdx = new List<int>(bc);
            for (int k = 0; k < bc; k++) { int i = buildIdx[k]; if (keepComp[compOf[i]]) cityIdx.Add(i); }
            if (cityIdx.Count < Math.Max(64, bc / 3)) { cityIdx.Clear(); cityIdx.AddRange(buildIdx); }
            int cityBc = cityIdx.Count;
            if (progress != null) progress(0.10f, "成片可建设连通块分析");

            // 可建设密度积分图（局部窗口内成片可建设格占比）：城市选址（主中心 / 副中心 / 功能片区种子）
            // 优先落在成片可建设区内部，避免副中心落到地图边缘或细碎地带的“稀疏孤岛”上
            int[] buildSum = new int[(w + 1) * (h + 1)];
            for (int y = 0; y < h; y++)
            {
                int row = 0;
                for (int x = 0; x < w; x++)
                {
                    int c = y * w + x;
                    row += (buildable[c] && keepComp[compOf[c]]) ? 1 : 0;
                    buildSum[(y + 1) * (w + 1) + (x + 1)] = buildSum[y * (w + 1) + (x + 1)] + row;
                }
            }
            int densRad = Math.Max(10, (int)(0.09f * unit));
            Func<int, float> densityAt = (c) =>
            {
                int cx = c % w, cy = c / w;
                int x0 = Math.Max(0, cx - densRad), x1 = Math.Min(w - 1, cx + densRad);
                int y0 = Math.Max(0, cy - densRad), y1 = Math.Min(h - 1, cy + densRad);
                int iw = w + 1;
                int cnt = buildSum[(y1 + 1) * iw + (x1 + 1)] - buildSum[y0 * iw + (x1 + 1)] - buildSum[(y1 + 1) * iw + x0] + buildSum[y0 * iw + x0];
                return cnt / (float)Math.Max(1, (x1 - x0 + 1) * (y1 - y0 + 1));
            };

            // ---------- 2. 特征场：Perlin 噪声 / 水体距离 / 可建设重心 ----------
            var noiseA = new float[total];
            var noiseB = new float[total];
            for (int i = 0; i < total; i++)
            {
                int x = i % w, y = i / w;
                noiseA[i] = ProceduralTerrainFactory.Fbm(pA, x * 0.018f + 3.1f, y * 0.018f + 7.7f, 3, 2.0f, 0.5f);
                noiseB[i] = ProceduralTerrainFactory.Fbm(pB, x * 0.045f + 1.3f, y * 0.045f + 4.9f, 2, 2.0f, 0.5f);
            }
            var waterDist = new int[total];
            {
                var q = new Queue<int>();
                for (int i = 0; i < total; i++) { if (terrain.WaterKind[i] != 0) { waterDist[i] = 0; q.Enqueue(i); } else waterDist[i] = -1; }
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); int d = waterDist[cur];
                    if (d >= 80) continue;
                    int x = cur % w, y = cur / w;
                    if (x > 0 && waterDist[cur - 1] < 0) { waterDist[cur - 1] = d + 1; q.Enqueue(cur - 1); }
                    if (x < w - 1 && waterDist[cur + 1] < 0) { waterDist[cur + 1] = d + 1; q.Enqueue(cur + 1); }
                    if (y > 0 && waterDist[cur - w] < 0) { waterDist[cur - w] = d + 1; q.Enqueue(cur - w); }
                    if (y < h - 1 && waterDist[cur + w] < 0) { waterDist[cur + w] = d + 1; q.Enqueue(cur + w); }
                }
            }
            double sumX = 0, sumY = 0;
            for (int k = 0; k < cityBc; k++) { int i = cityIdx[k]; sumX += i % w; sumY += i / w; }
            float cx0 = (float)(sumX / cityBc), cy0 = (float)(sumY / cityBc);
            var cityDense = new List<int>(cityBc);
            for (int k = 0; k < cityBc; k++) { int c = cityIdx[k]; if (densityAt(c) >= 0.55f) cityDense.Add(c); }
            if (cityDense.Count < Math.Max(64, cityBc / 3)) { cityDense.Clear(); cityDense.AddRange(cityIdx); }
            int cityDenseN = cityDense.Count;

            if (progress != null) progress(0.18f, "Perlin 特征场与水体距离");

            // ---------- 3. 城市形态与中心选址（加权随机采样） ----------
            UrbanStructure structure;
            if (gen.StructureChoice >= 0 && gen.StructureChoice <= 2) structure = (UrbanStructure)gen.StructureChoice;
            else
            {
                float roll = rng.Float();
                structure = roll < 0.34f ? UrbanStructure.SingleCenter : roll < 0.67f ? UrbanStructure.MultiCenter : UrbanStructure.Linear;
            }
            plan.Structure = structure;

            var centerX = new List<float>(); var centerY = new List<float>(); var centerW = new List<float>(); // 中心 (x, y, 权重)

            // 主中心（老城区核心）：靠近可建设重心、近水、平坦、噪声随机
            int mainCell = PickWeightedCell(cityDense, rng, 4.0f, (c) =>
            {
                int x = c % w, y = c / w;
                float d = (float)Math.Sqrt((x - cx0) * (x - cx0) + (y - cy0) * (y - cy0));
                float s = 1.2f * (float)Math.Exp(-d / (0.32f * unit + 1f));
                s += 0.7f * (float)Math.Exp(-waterDist[c] / 30f);
                s += 0.5f * (1f - Math.Min(1f, terrain.Slope[c] * 3f));
                s += 0.5f * noiseA[c];
                return s;
            });
            if (structure == UrbanStructure.Linear)
            {
                // 线性城市：先在近水（河岸 / 海岸 26 格内）的成片可建设用地选主中心，
                // 再用主中心附近“近水可建设陆地走廊”的协方差主轴确定城市轴线（与河流 / 海岸走向一致），
                // 沿轴线按间距向两侧依次布置副中心，中心按轴线顺序排列；城市再沿中心连线走廊带状生长。
                int want = gen.CenterCount > 0 ? Math.Max(2, Math.Min(8, gen.CenterCount)) : 3 + rng.Range(0, 2);
                int nearCount = 0;
                for (int k = 0; k < cityBc; k++) { int wd0 = waterDist[cityIdx[k]]; if (wd0 >= 0 && wd0 <= 26) nearCount++; } // -1 = 超过 80 格搜索半径（视为很远）
                if (nearCount >= 40)
                {
                    var nearWaterIdx = new List<int>(nearCount);
                    for (int k = 0; k < cityBc; k++) { int c = cityIdx[k]; int wd0 = waterDist[c]; if (wd0 >= 0 && wd0 <= 26) nearWaterIdx.Add(c); }
                    int mp = PickWeightedCell(nearWaterIdx, rng, 3.0f, (c) =>
                    {
                        int x = c % w, y = c / w;
                        float d = (float)Math.Sqrt((x - cx0) * (x - cx0) + (y - cy0) * (y - cy0));
                        return (float)Math.Exp(-d / (0.5f * unit + 1f)) + 0.5f * noiseA[c] + 0.5f * (1f - waterDist[c] / 26f) + 0.8f * densityAt(c);
                    });
                    mainCell = mp;
                    float mcx = mp % w, mcy = mp / w;
                    // 轴线方向：主中心附近（半径 0.32×unit）近水可建设陆地的协方差主轴 → 与河岸 / 海岸走向一致
                    float rad = 0.32f * unit, rad2 = rad * rad;
                    double sxx = 0, syy = 0, sxy = 0; int cn = 0;
                    int r0 = (int)Math.Ceiling(rad);
                    for (int dy = -r0; dy <= r0; dy++)
                    for (int dx = -r0; dx <= r0; dx++)
                    {
                        if (dx * dx + dy * dy > rad2) continue;
                        int nx = (int)mcx + dx, ny = (int)mcy + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int c = ny * w + nx;
                        if (!buildable[c] || waterDist[c] < 0 || waterDist[c] > 26) continue;
                        sxx += dx * dx; syy += dy * dy; sxy += dx * dy; cn++;
                    }
                    float dirX, dirY;
                    if (cn >= 24)
                    {
                        double ang = 0.5 * Math.Atan2(2.0 * sxy, sxx - syy);
                        dirX = (float)Math.Cos(ang); dirY = (float)Math.Sin(ang);
                    }
                    else
                    {
                        double ang = rng.Float() * Math.PI;
                        dirX = (float)Math.Cos(ang); dirY = (float)Math.Sin(ang);
                    }
                    // 沿轴线向两侧按间距依次寻找副中心（必须落在近水成片可建设用地上），找不到则该方向到头
                    float spacing = Math.Max(36f, 0.36f * unit);
                    int negWant = (want - 1) / 2, posWant = want - 1 - negWant;
                    var neg = new List<int>(); var pos = new List<int>();
                    int sr = Math.Max(20, (int)(0.13f * unit));
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int sideWant = side < 0 ? negWant : posWant;
                        for (int step = 1; step <= sideWant; step++)
                        {
                            float t = side * spacing * step;
                            int tx = MathfRound(mcx + dirX * t), ty = MathfRound(mcy + dirY * t);
                            int pick = -1; float best = float.MaxValue;
                            for (int dy = -sr; dy <= sr; dy++)
                            for (int dx = -sr; dx <= sr; dx++)
                            {
                                int nx = tx + dx, ny = ty + dy;
                                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                int c = ny * w + nx;
                                if (!buildable[c] || !keepComp[compOf[c]]) continue;
                                if (waterDist[c] < 0 || waterDist[c] > 32) continue; // 中心保持在河岸 / 海岸带附近（-1 = 离水很远）
                                float cost = dx * dx + dy * dy - 500f * densityAt(c);
                                if (cost < best) { best = cost; pick = c; }
                            }
                            if (pick < 0) break;
                            if (side < 0) neg.Add(pick); else pos.Add(pick);
                        }
                    }
                    // 中心按轴线顺序排列（负方向最远 → … → 主中心 → 正方向最远），主中心权重 1.0
                    for (int k = neg.Count - 1; k >= 0; k--) { int c = neg[k]; centerX.Add(c % w); centerY.Add(c / w); centerW.Add(0.55f + 0.30f * rng.Float()); }
                    centerX.Add(mcx); centerY.Add(mcy); centerW.Add(1.0f);
                    for (int k = 0; k < pos.Count; k++) { int c = pos[k]; centerX.Add(c % w); centerY.Add(c / w); centerW.Add(0.55f + 0.30f * rng.Float()); }
                }
            }
            if (centerX.Count == 0)
            {
                centerX.Add(mainCell % w); centerY.Add(mainCell / w); centerW.Add(1.0f);
            }
            if (structure == UrbanStructure.MultiCenter)
            {
                // 副中心选址：必须位于成片可建设密度高的位置（避免落到地图边缘 / 细碎地带），同时尽量远离已有中心与靠近水体
                int want = gen.CenterCount > 0 ? Math.Max(2, Math.Min(8, gen.CenterCount)) : 3 + rng.Range(0, 2);
                float minSep = 0.24f * unit;
                for (int k = 1; k < want; k++)
                {
                    int pick = -1; float bestS = float.MinValue;
                    for (int t = 0; t < 520; t++)
                    {
                        int c = cityDense[rng.Range(0, cityDenseN)];
                        int x = c % w, y = c / w;
                        float mind = float.MaxValue;
                        for (int q = 0; q < centerX.Count; q++)
                        {
                            float dx = x - centerX[q], dy = y - centerY[q]; float d2 = dx * dx + dy * dy;
                            if (d2 < mind) mind = d2;
                        }
                        if (mind < minSep * minSep && t < 420) continue;
                        float dens = densityAt(c);
                        if (dens < 0.65f && t < 440) continue; // 前期要求高密度成片用地，后期（t 大）逐步放宽避免选不到
                        float d = (float)Math.Sqrt(mind);
                        float s = 0.9f * Math.Min(1f, d / (0.40f * unit)) + 1.2f * dens
                            + 0.45f * (float)Math.Exp(-waterDist[c] / 35f) + 0.35f * noiseA[c];
                        if (s > bestS) { bestS = s; pick = c; }
                    }
                    if (pick < 0) break;
                    centerX.Add(pick % w); centerY.Add(pick / w); centerW.Add(0.60f + 0.30f * rng.Float());
                }
            }
            for (int k = 0; k < centerX.Count; k++) { plan.CenterX.Add(MathfRound(centerX[k])); plan.CenterY.Add(MathfRound(centerY[k])); plan.CenterWeight.Add(centerW[k]); }
            float mainCX = mainCell % w, mainCY = mainCell / w; // 主中心（老城核心）位置；线性城市主中心可能不在中心列表首位

            // 中心性场：cent[i] = max_k weight_k × exp(-距离 / cr)
            var cent = new float[total];
            for (int i = 0; i < total; i++)
            {
                int x = i % w, y = i / w;
                float best = 0f;
                for (int k = 0; k < centerX.Count; k++)
                {
                    float dx = x - centerX[k], dy = y - centerY[k];
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    float v = centerW[k] * (float)Math.Exp(-d / cr);
                    if (v > best) best = v;
                }
                cent[i] = best;
            }

            if (progress != null) progress(0.26f, "中心选址与中心性场");

            // ---------- 4. 目标面积（土地利用比例 → 开发总量；5 类已开发占比归一化） ----------
            float undRatio = Math.Max(0.0f, Math.Min(1.0f, gen.UndevelopedRatio)); // 0 = 可建设陆地全部开发；1 = 全部未开发
            int totalDev = (int)Math.Round(bc * (1.0 - undRatio));
            totalDev = Math.Min(totalDev, cityBc - Math.Max(16, cityBc / 100)); // 不超过成片可建设区可容纳的开发量
            float[] shares = {
                Math.Max(0f, gen.OldTownShare), Math.Max(0f, gen.CommercialShare), Math.Max(0f, gen.ResidentialShare),
                Math.Max(0f, gen.IndustrialShare), Math.Max(0f, gen.PublicShare) };
            float shSum = shares[0] + shares[1] + shares[2] + shares[3] + shares[4];
            if (shSum < 1e-4f) { shares[0] = 0.22f; shares[1] = 0.14f; shares[2] = 0.40f; shares[3] = 0.14f; shares[4] = 0.10f; shSum = 1f; }
            int[] typeTarget = new int[5];
            int assigned = 0;
            for (int t = 0; t < 5; t++) { typeTarget[t] = (int)Math.Round(totalDev * (shares[t] / shSum)); assigned += typeTarget[t]; }
            typeTarget[2] += Math.Max(0, totalDev - assigned); // 取整误差归到住宅
            // 类型下标：0 老城 1 商业 2 住宅 3 工业 4 公共

            int mainCenterIdx = 0;
            for (int k = 0; k < centerX.Count; k++) if (centerW[k] >= 0.999f) { mainCenterIdx = k; break; }

            // ---------- 5. 各功能种子选址（加权随机采样 + 约束） ----------
            LandUse[] typeUse = { LandUse.OldTown, LandUse.Commercial, LandUse.Residential, LandUse.Industrial, LandUse.Public };
            var seeds = new List<SeedInfo>();
            var typeSeeds = new List<int>[5];
            for (int t = 0; t < 5; t++) typeSeeds[t] = new List<int>();

            Func<int, float> suitOld = (c) =>
            {
                int x = c % w, y = c / w;
                float dMain = (float)Math.Sqrt((x - mainCX) * (x - mainCX) + (y - mainCY) * (y - mainCY));
                return 1.5f * (float)Math.Exp(-dMain / (0.30f * unit)) + 0.5f * (float)Math.Exp(-waterDist[c] / 28f)
                    + 0.5f * (1f - Math.Min(1f, terrain.Slope[c] * 3f)) + 0.5f * noiseA[c];
            };
            Func<int, float> suitCom = (c) =>
            {
                return 1.6f * cent[c] + 0.3f * (1f - Math.Min(1f, terrain.Slope[c] * 3f))
                    + 0.2f * (float)Math.Exp(-waterDist[c] / 28f) + 0.5f * noiseA[c];
            };
            Func<int, float> suitRes = (c) =>
            {
                float t = cent[c] - 0.45f;
                return 1.2f * (float)Math.Exp(-(t * t) / 0.08f) + 0.6f * (float)Math.Exp(-waterDist[c] / 28f)
                    + 0.55f * (1f - Math.Min(1f, terrain.Slope[c] * 3f)) + 0.55f * noiseA[c];
            };
            Func<int, float> suitInd = (c) =>
            {
                return 1.0f * (1f - Math.Min(1f, cent[c])) + 0.5f * (1f - Math.Min(1f, terrain.Slope[c] * 3f))
                    + 0.35f * (float)Math.Exp(-Math.Abs(waterDist[c] - 30f) / 25f) + 0.5f * noiseA[c]
                    + (terrain.Region != null && terrain.Region[c] == 0 ? 0.2f : 0f);
            };
            Func<int, float> suitPub = (c) =>
            {
                return 0.9f * cent[c] + 0.4f * (1f - Math.Min(1f, terrain.Slope[c] * 3f))
                    + 0.4f * (float)Math.Exp(-waterDist[c] / 28f) + 0.5f * noiseA[c];
            };
            Func<int, float>[] suitFns = { suitOld, suitCom, suitRes, suitInd, suitPub };

            // 计划各类种子数量（用于估算每个片区的保护半径）与“种子预留区”数组
            // 各类的有效单片区上下限：按类型单独设定优先，未单独设定（<0）时沿用全局 ZoneShareMin / ZoneShareMax
            float[] typeLo = new float[5], typeHi = new float[5];
            for (int t = 0; t < 5; t++)
            {
                float lo0 = gen.ZoneMinByType != null && gen.ZoneMinByType.Length > t && gen.ZoneMinByType[t] >= 0f ? gen.ZoneMinByType[t] : gen.ZoneShareMin;
                float hi0 = gen.ZoneMaxByType != null && gen.ZoneMaxByType.Length > t && gen.ZoneMaxByType[t] >= 0f ? gen.ZoneMaxByType[t] : gen.ZoneShareMax;
                lo0 = Math.Max(0f, Math.Min(1f, lo0)); hi0 = Math.Max(0f, Math.Min(1f, hi0));
                if (hi0 < lo0) { float tmp0 = hi0; hi0 = lo0; lo0 = tmp0; }
                typeLo[t] = lo0; typeHi[t] = hi0;
            }
            // 按单片区上下限推导每类片区数量：片区数 ≥ ceil(1/上限)、≤ floor(1/下限)（例：上限 0.10 → 每类至少 10 个片区）
            Func<int, int, int> fitCount = (t, baseCount) =>
            {
                float lo0 = typeLo[t], hi0 = typeHi[t];
                int nMin = hi0 > 0.0001f ? (int)Math.Ceiling(1.0 / hi0 - 1e-6) : 1;
                int nMax = lo0 > 0.0001f ? (int)Math.Floor(1.0 / lo0 + 1e-6) : 64;
                if (nMin < 1) nMin = 1;
                if (nMax < nMin) nMax = nMin; // 上下限本身不可行时优先保证上限要求的块数，下限随后在分配中自动放宽到 1/块数
                nMin = Math.Min(nMin, 64); nMax = Math.Min(nMax, 64);
                if (nMax < nMin) nMax = nMin;
                return Math.Max(nMin, Math.Min(nMax, baseCount));
            };
            int cntOldPlanned = fitCount(0, 1 + Math.Min(2, Math.Max(0, (int)Math.Round(typeTarget[0] / (0.10f * bc)) - 1)));
            int cntComPlanned = fitCount(1, Math.Max(1, centerX.Count));
            int cntResPlanned = fitCount(2, Math.Max(1, Math.Min(10, Math.Max(centerX.Count, (int)Math.Round(typeTarget[2] / (0.06f * bc))))));
            int cntIndPlanned = fitCount(3, Math.Max(1, Math.Min(4, (int)Math.Round(typeTarget[3] / (0.07f * bc)))));
            int cntPubPlanned = fitCount(4, Math.Max(3, Math.Min(10, (int)Math.Round(typeTarget[4] / (0.02f * bc)))));
            int[] plannedCnt = { cntOldPlanned, cntComPlanned, cntResPlanned, cntIndPlanned, cntPubPlanned };
            float[] estR = new float[5];
            for (int t = 0; t < 5; t++) estR[t] = 0.72f * (float)Math.Sqrt(Math.Max(1f, typeTarget[t] / (float)Math.Max(1, plannedCnt[t])) / Math.PI);
            var reserve = new byte[total]; // 预留区标记：typeIdx+1 表示预留给该类型的片区起步地（其它类型生长时不得进入）
            Action<int, int, float> reserveDisc = (typeIdx, cell, radius) =>
            {
                if (radius <= 0f) return;
                int cxp = cell % w, cyp = cell / w;
                int r = (int)Math.Ceiling(radius);
                int x0 = Math.Max(0, cxp - r), x1 = Math.Min(w - 1, cxp + r);
                int y0 = Math.Max(0, cyp - r), y1 = Math.Min(h - 1, cyp + r);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - cxp, dy = y - cyp;
                    if (dx * dx + dy * dy > radius * radius) continue;
                    int c = y * w + x;
                    if (buildable[c] && reserve[c] == 0) reserve[c] = (byte)(typeIdx + 1);
                }
            };

            Action<int, int, float> addSeed = (typeIdx, cell, weight) =>
            {
                var s = new SeedInfo
                {
                    Cell = cell, X = cell % w, Y = cell / w, TypeIndex = typeIdx, Weight = weight, Centrality = cent[cell]
                };
                int idx = seeds.Count; seeds.Add(s); typeSeeds[typeIdx].Add(idx);
                reserveDisc(typeIdx, cell, estR[typeIdx]);
            };

            // 线性城市的走廊过滤器：其余功能种子（住宅 / 工业 / 公共设施）也必须落在中心连线走廊带内，保证整体带状轮廓
            float linAvgSp = 0f;
            for (int k = 1; k < centerX.Count; k++) linAvgSp += (float)Math.Sqrt((centerX[k] - centerX[k - 1]) * (centerX[k] - centerX[k - 1]) + (centerY[k] - centerY[k - 1]) * (centerY[k] - centerY[k - 1]));
            if (centerX.Count >= 2) linAvgSp /= (centerX.Count - 1);
            float linBandHalf = Math.Max(28f, 0.55f * linAvgSp);
            Func<int, bool> corridorFilter = (c) =>
            {
                if (structure != UrbanStructure.Linear || centerX.Count < 2) return true;
                int x = c % w, y = c / w;
                float dmin = float.MaxValue;
                for (int k = 1; k < centerX.Count; k++)
                {
                    float ax = centerX[k - 1], ay = centerY[k - 1], bx = centerX[k], by = centerY[k];
                    float vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy;
                    float tp = l2 > 1e-4f ? Math.Max(0f, Math.Min(1f, ((x - ax) * vx + (y - ay) * vy) / l2)) : 0f;
                    float px = ax + vx * tp, py = ay + vy * tp;
                    float dd = (float)Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                    if (dd < dmin) dmin = dd;
                }
                return dmin <= linBandHalf;
            };
            // 线性城市的种子采样池 = 走廊带内的成片可建设用地（非线性的采样池 = cityDense）
            List<int> seedPool = cityDense;
            if (structure == UrbanStructure.Linear && centerX.Count >= 2)
            {
                var lp = new List<int>(cityDenseN);
                for (int k = 0; k < cityDenseN; k++) if (corridorFilter(cityDense[k])) lp.Add(cityDense[k]);
                if (lp.Count >= 64) seedPool = lp;
            }

            // 老城区：主中心处 1 个（靠可建设重心/近水/平坦加权随机采样得到 mainCell）+ 必要时加小型老城片区
            addSeed(0, mainCell, 1.6f);
            int oldExtra = cntOldPlanned - 1;
            // 商业：每个中心附近一个商业节点（主中心权重大）。副中心商业紧贴中心；主中心的商业核心位于老城起步区外缘（CBD 环绕老城）
            for (int k = 0; k < centerX.Count; k++)
            {
                float comRad = k == mainCenterIdx ? Math.Max(0.10f * unit, estR[0] + 0.05f * unit) : 0.10f * unit;
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[1], suitFns[1],
                    null, centerX[k], centerY[k], comRad, 0.06f * unit, 0.03f * unit, 3.2f, reserve);
                if (pick >= 0) addSeed(1, pick, k == mainCenterIdx ? 1.6f : 0.55f + 0.35f * rng.Float());
            }
            if (typeSeeds[1].Count == 0 && typeTarget[1] > 0)
            {
                int p = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[1], suitFns[1], null, 0f, 0f, -1f, 0.08f * unit, 0.02f * unit, 3.2f, reserve);
                if (p >= 0) addSeed(1, p, 1.0f);
            }
            // 单片区上限要求商业至少 N 块（上限 × 中心数 < 1）时，补充额外商业片区种子
            while (typeSeeds[1].Count < cntComPlanned)
            {
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[1], suitFns[1],
                    structure == UrbanStructure.Linear ? corridorFilter : null, 0f, 0f, -1f, 0.08f * unit, 0.03f * unit, 3.2f, reserve);
                if (pick < 0) break;
                addSeed(1, pick, 0.9f);
            }
            // 住宅：每个副中心就近放 1 个住宅片区（保证副中心周边形成“商业核心 + 住宅环”的紧凑布局），其余按中心环带加权采样
            int nRes = cntResPlanned;
            int anchorGoal = Math.Min(nRes, centerX.Count); // 每个中心（含主中心）就近 1 个住宅片区 → 中心周边形成“商业核心 + 住宅环”的紧凑布局
            int anchorLeft = anchorGoal;
            for (int k = 0; k < centerX.Count && anchorLeft > 0; k++)
            {
                float resRad = k == mainCenterIdx ? Math.Max(0.10f * unit, estR[0] + 0.05f * unit) : 0.10f * unit; // 主中心：紧贴老城起步区外缘
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[2], suitFns[2],
                    null, centerX[k], centerY[k], resRad, 0.05f * unit, 0.03f * unit, 3.4f, reserve);
                if (pick >= 0) { addSeed(2, pick, 0.8f); anchorLeft--; }
            }
            int anchoredRes = anchorGoal - anchorLeft;
            for (int k = anchoredRes; k < nRes; k++)
            {
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[2], suitFns[2],
                    null, 0f, 0f, -1f, 0.09f * unit, 0.045f * unit, 3.4f, reserve);
                if (pick >= 0) addSeed(2, pick, 1.0f);
            }
            // 工业：远离中心、平坦、近河/水但不在岸边（约束：cent < 0.35）
            int nInd = cntIndPlanned;
            for (int k = 0; k < nInd; k++)
            {
                var indFilter = new Func<int, bool>((c) => cent[c] < (structure == UrbanStructure.Linear ? 0.55f : 0.35f));
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[3], suitFns[3],
                    indFilter, 0f, 0f, -1f, 0.13f * unit, 0.08f * unit, 3.2f, reserve);
                if (pick < 0) pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[3], suitFns[3], null, 0f, 0f, -1f, 0.10f * unit, 0.05f * unit, 3.0f, reserve);
                if (pick >= 0) addSeed(3, pick, 1.0f);
            }
            // 公共设施：多个小型节点，靠近中心与居住区
            int nPub = cntPubPlanned;
            for (int k = 0; k < nPub; k++)
            {
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[4], suitFns[4],
                    null, 0f, 0f, -1f, 0.055f * unit, 0.045f * unit, 3.2f, reserve);
                if (pick >= 0) addSeed(4, pick, 1.0f);
            }
            // 老城附加种子
            for (int k = 0; k < oldExtra; k++)
            {
                int pick = SampleSeedCell(seedPool, w, h, rng, cent, noiseA, noiseB, seeds, typeSeeds[0], suitFns[0],
                    null, 0f, 0f, -1f, 0.14f * unit, 0.08f * unit, 3.2f, reserve);
                if (pick >= 0) addSeed(0, pick, 0.6f);
            }
            // 任何有目标面积但一个种子都没选到的类型（如线性走廊 / 约束过严导致采样失败）→ 直接补一个种子，保证功能类型齐全
            for (int t = 1; t < 5; t++)
            {
                if (typeSeeds[t].Count == 0 && typeTarget[t] > 0)
                {
                    var poolT = seedPool.Count > 0 ? seedPool : cityDense;
                    int c = poolT[rng.Range(0, poolT.Count)];
                    addSeed(t, c, 1.0f);
                }
            }

            // 可被增长覆盖的容量 = 至少含有一个片区种子的连通块面积之和（没有种子的孤立成片陆地保持未开发）
            {
                var seededComp = new bool[compSize.Count + 1];
                for (int si = 0; si < seeds.Count; si++) { int cid0 = compOf[seeds[si].Cell]; if (cid0 > 0 && cid0 <= compSize.Count) seededComp[cid0] = true; }
                int seededCap = 0;
                for (int k = 0; k < cityBc; k++) { int cid0 = compOf[cityIdx[k]]; if (cid0 > 0 && seededComp[cid0]) seededCap++; }
                int capDev = Math.Max(0, seededCap - Math.Max(16, seededCap / 100));
                if (totalDev > capDev)
                {
                    totalDev = capDev;
                    assigned = 0;
                    for (int t = 0; t < 5; t++) { typeTarget[t] = (int)Math.Round(totalDev * (shares[t] / shSum)); assigned += typeTarget[t]; }
                    typeTarget[2] += Math.Max(0, totalDev - assigned);
                }
            }

            // 每个种子分配目标面积：
            // 1) 先用多源 BFS 按“最近同类型种子”把成片可建设用地划分给各片区，估算每个片区的土地容量；
            // 2) 目标占比以种子权重为初值，同时受 [ZoneShareMin, ZoneShareMax] 与各自容量上限约束（迭代投影），
            //    使单片区占比上下限在地理上尽量可达成；若上下限 × 片区数无法包含 1，自动放宽到可行范围（下限 ≤ 平均 ≤ 上限）。
            var bfsOwner = new int[total];
            var bfsQueue = new Queue<int>();
            for (int t = 0; t < 5; t++)
            {
                var list = typeSeeds[t];
                if (list.Count == 0) continue;
                int nZ = list.Count;
                float eq = 1f / nZ;
                float lo = typeLo[t], hi = typeHi[t];
                if (hi < eq) hi = eq;
                if (lo > eq) lo = eq;

                // 容量估算：最近种子 BFS（只统计成片可建设区 cityIdx 内的格）
                var cap = new int[nZ];
                for (int i = 0; i < total; i++) bfsOwner[i] = -1;
                bfsQueue.Clear();
                for (int k = 0; k < nZ; k++) { int sc0 = seeds[list[k]].Cell; if (sc0 >= 0 && sc0 < total) { bfsOwner[sc0] = k; bfsQueue.Enqueue(sc0); } }
                while (bfsQueue.Count > 0)
                {
                    int cur = bfsQueue.Dequeue(); int own = bfsOwner[cur]; cap[own]++;
                    int x = cur % w, y = cur / w;
                    if (x > 0) { int nb = cur - 1; if (bfsOwner[nb] < 0 && buildable[nb] && keepComp[compOf[nb]]) { bfsOwner[nb] = own; bfsQueue.Enqueue(nb); } }
                    if (x < w - 1) { int nb = cur + 1; if (bfsOwner[nb] < 0 && buildable[nb] && keepComp[compOf[nb]]) { bfsOwner[nb] = own; bfsQueue.Enqueue(nb); } }
                    if (y > 0) { int nb = cur - w; if (bfsOwner[nb] < 0 && buildable[nb] && keepComp[compOf[nb]]) { bfsOwner[nb] = own; bfsQueue.Enqueue(nb); } }
                    if (y < h - 1) { int nb = cur + w; if (bfsOwner[nb] < 0 && buildable[nb] && keepComp[compOf[nb]]) { bfsOwner[nb] = own; bfsQueue.Enqueue(nb); } }
                }

                float wsum = 0f;
                for (int k = 0; k < nZ; k++) wsum += Math.Max(1e-4f, seeds[list[k]].Weight);
                float tt = typeTarget[t];
                float minT = lo * tt, maxT = hi * tt;
                var want = new float[nZ];
                for (int k = 0; k < nZ; k++) want[k] = tt * (Math.Max(1e-4f, seeds[list[k]].Weight) / wsum);
                // 各片区可行上限 = min(占比上限, 0.92×本地容量)，但不低于下限；若总容量装不下类型目标则放宽为占比上限
                var capLim = new float[nZ];
                double sumCap = 0;
                for (int k = 0; k < nZ; k++) { capLim[k] = Math.Max(minT, Math.Min(maxT, cap[k] * 0.92f)); sumCap += capLim[k]; }
                if (sumCap < tt) for (int k = 0; k < nZ; k++) capLim[k] = maxT;
                for (int it = 0; it < 40; it++)
                {
                    float sumW = 0f;
                    for (int k = 0; k < nZ; k++)
                    {
                        if (want[k] < minT) want[k] = minT;
                        else if (want[k] > capLim[k]) want[k] = capLim[k];
                        sumW += want[k];
                    }
                    float need = tt - sumW; // 距离类型目标总面积还差多少（正 = 需要加，负 = 需要减）
                    if (Math.Abs(need) < 0.5f) break;
                    int cntFree = 0;
                    if (need > 0f) { for (int k = 0; k < nZ; k++) if (want[k] < capLim[k] - 1e-3f) cntFree++; }
                    else { for (int k = 0; k < nZ; k++) if (want[k] > minT + 1e-3f) cntFree++; }
                    if (cntFree == 0) break;
                    float add = need / cntFree;
                    for (int k = 0; k < nZ; k++)
                    {
                        if (need > 0f) { if (want[k] < capLim[k] - 1e-3f) want[k] = Math.Min(capLim[k], want[k] + add); }
                        else if (want[k] > minT + 1e-3f) want[k] = Math.Max(minT, want[k] + add);
                    }
                }
                int acc = 0;
                for (int k = 0; k < nZ; k++)
                {
                    int share = (int)Math.Round(want[k]);
                    if (k == nZ - 1) share = Math.Max(0, typeTarget[t] - acc);
                    seeds[list[k]].Target = share; acc += share;
                }
                int minTi = (int)Math.Floor(minT), maxTi = (int)Math.Ceiling(maxT);
                for (int k = 0; k < nZ; k++)
                {
                    seeds[list[k]].MinTarget = Math.Max(1, Math.Min(seeds[list[k]].Target, minTi));
                    seeds[list[k]].MaxTarget = Math.Min(typeTarget[t], Math.Max(seeds[list[k]].Target, maxTi));
                }
            }

            // 按实际片区目标面积重建预留区（半径 ≈ 0.72 × 片区等效半径，保证每个片区有足够起步空间）
            for (int i = 0; i < total; i++) reserve[i] = 0;
            for (int si = 0; si < seeds.Count; si++)
            {
                var sd = seeds[si];
                if (sd.Target <= 0) continue;
                float rr = 0.72f * (float)Math.Sqrt(sd.Target / Math.PI);
                int r = (int)Math.Ceiling(rr);
                int x0 = Math.Max(0, sd.X - r), x1 = Math.Min(w - 1, sd.X + r);
                int y0 = Math.Max(0, sd.Y - r), y1 = Math.Min(h - 1, sd.Y + r);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x - sd.X, dy = y - sd.Y;
                    if (dx * dx + dy * dy > rr * rr) continue;
                    int c = y * w + x;
                    if (buildable[c] && reserve[c] == 0) reserve[c] = (byte)(sd.TypeIndex + 1);
                }
            }
            for (int si = 0; si < seeds.Count; si++)
                if (seeds[si].Target > 0) reserve[seeds[si].Cell] = (byte)(seeds[si].TypeIndex + 1);

            // 片区列表
            for (int si = 0; si < seeds.Count; si++)
            {
                var s = seeds[si];
                plan.Zones.Add(new UrbanZone
                {
                    Id = (ushort)(si + 1), Type = typeUse[s.TypeIndex], SeedX = s.X, SeedY = s.Y,
                    TargetCells = s.Target, SeedWeight = s.Weight, Centrality = s.Centrality
                });
            }

            if (progress != null) progress(0.40f, "功能种子选址与片区预留区");

            // ---------- 6. 容量受限、噪声扭曲的 Voronoi 生长（并行竞争 + 预留区保护 + 缺口补足） ----------
            // 阶段 1：所有功能片区同时从种子向外竞争生长，边权 = 1 + 噪声扭曲 + 类型对中心性 / 坡度的偏好惩罚（+ 用地来源倾向），
            //          每个片区先按自己的目标面积封顶；各片区的预留起步区保护其不被邻居抢先占满。
            // 阶段 2/3：若某类型因地形限制没长满目标面积，从该类型全部已占格边界继续扩展补足（先遵守预留区，再释放预留区）。
            // 阶段 4：仍不足时从相邻类型“借”边界格（按邻接关系逐格转移），保证各功能占比精确达标。
            var typeClaimed = new int[5];
            var seedClaimed = new int[seeds.Count];
            var heap = new CellHeap();
            int totalClaimedNow = 0;
            for (int si = 0; si < seeds.Count; si++)
            {
                int t0 = seeds[si].TypeIndex;
                if (seeds[si].Target <= 0 || typeTarget[t0] <= 0) continue;
                int sc = seeds[si].Cell; int sx = sc % w, sy = sc / w;
                // 种子格本身直接归入该片区（保证每个片区至少有 1 格，不会被邻居占满或卡死）
                if (plan.LandUse[sc] == (byte)LandUse.Undeveloped && buildable[sc])
                {
                    plan.LandUse[sc] = (byte)typeUse[t0];
                    plan.Status[sc] = (byte)DevelopmentStatus.Developed;
                    plan.ZoneId[sc] = (ushort)(si + 1);
                    typeClaimed[t0]++; seedClaimed[si]++; totalClaimedNow++;
                }
                if (sx > 0) PushNeighbor(heap, sc - 1, 0f, si, buildable, plan, w, terrain, cent, noiseB, t0, reserve);
                if (sx < w - 1) PushNeighbor(heap, sc + 1, 0f, si, buildable, plan, w, terrain, cent, noiseB, t0, reserve);
                if (sy > 0) PushNeighbor(heap, sc - w, 0f, si, buildable, plan, w, terrain, cent, noiseB, t0, reserve);
                if (sy < h - 1) PushNeighbor(heap, sc + w, 0f, si, buildable, plan, w, terrain, cent, noiseB, t0, reserve);
            }
            int guard = cityBc * 16 + 4096;
            while (totalClaimedNow < totalDev && guard-- > 0)
            {
                int c, si; float k;
                if (!heap.Pop(out c, out k, out si)) break;
                if (plan.LandUse[c] != (byte)LandUse.Undeveloped || !buildable[c]) continue;
                int t = seeds[si].TypeIndex;
                if (typeClaimed[t] >= typeTarget[t] || seedClaimed[si] >= seeds[si].Target) continue;
                plan.LandUse[c] = (byte)typeUse[t];
                plan.Status[c] = (byte)DevelopmentStatus.Developed;
                plan.ZoneId[c] = (ushort)(si + 1);
                typeClaimed[t]++; seedClaimed[si]++; totalClaimedNow++;
                int x = c % w, y = c / w;
                if (x > 0) PushNeighbor(heap, c - 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, reserve);
                if (x < w - 1) PushNeighbor(heap, c + 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, reserve);
                if (y > 0) PushNeighbor(heap, c - w, k, si, buildable, plan, w, terrain, cent, noiseB, t, reserve);
                if (y < h - 1) PushNeighbor(heap, c + w, k, si, buildable, plan, w, terrain, cent, noiseB, t, reserve);
            }

            if (progress != null) progress(0.60f, "片区并行竞争生长");

            int[] topOrder = { 0, 1, 2, 4, 3 };
            for (int pass = 0; pass < 2 && totalClaimedNow < totalDev; pass++)
            {
                byte[] rz = pass == 0 ? reserve : null;
                for (int oi = 0; oi < topOrder.Length && totalClaimedNow < totalDev; oi++)
                {
                    int t = topOrder[oi];
                    if (typeClaimed[t] >= typeTarget[t]) continue;
                    var hp = new CellHeap();
                    for (int k = 0; k < cityBc; k++)
                    {
                        int cc = cityIdx[k];
                        if (plan.LandUse[cc] != (byte)typeUse[t]) continue;
                        int zsi = plan.ZoneId[cc] - 1; if (zsi < 0 || zsi >= seeds.Count || seeds[zsi].TypeIndex != t) continue;
                        int bx = cc % w, by = cc / w;
                        if (bx > 0) PushNeighbor(hp, cc - 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (bx < w - 1) PushNeighbor(hp, cc + 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (by > 0) PushNeighbor(hp, cc - w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (by < h - 1) PushNeighbor(hp, cc + w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, rz);
                    }
                    int guard2 = cityBc * 12 + 4096;
                    while (typeClaimed[t] < typeTarget[t] && guard2-- > 0)
                    {
                        int c, si; float k;
                        if (!hp.Pop(out c, out k, out si)) break;
                        if (plan.LandUse[c] != (byte)LandUse.Undeveloped || !buildable[c]) continue;
                        if (seedClaimed[si] >= seeds[si].MaxTarget) continue; // 片区已达单片区占比上限（允许同类型片区在上下限内补足目标）
                        plan.LandUse[c] = (byte)typeUse[t];
                        plan.Status[c] = (byte)DevelopmentStatus.Developed;
                        plan.ZoneId[c] = (ushort)(si + 1);
                        typeClaimed[t]++; seedClaimed[si]++; totalClaimedNow++;
                        int x = c % w, y = c / w;
                        if (x > 0) PushNeighbor(hp, c - 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (x < w - 1) PushNeighbor(hp, c + 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (y > 0) PushNeighbor(hp, c - w, k, si, buildable, plan, w, terrain, cent, noiseB, t, rz);
                        if (y < h - 1) PushNeighbor(hp, c + w, k, si, buildable, plan, w, terrain, cent, noiseB, t, rz);
                    }
                }
            }

            if (progress != null) progress(0.70f, "片区缺口补足");

            for (int boundsPass = 0; boundsPass < 2 && totalClaimedNow < totalDev; boundsPass++)
            {
            bool useBounds = boundsPass == 0; // 第一遍遵守单片区占比上下限；第二遍（仍不足时）忽略上下限，优先保证类型总面积与功能占比达标
            int maxSweeps = useBounds ? 3 : 8;
            for (int sweep = 0; sweep < maxSweeps && totalClaimedNow < totalDev; sweep++)
            {
                bool overdraft = sweep > 0 || !useBounds; // 第一轮只借超额类型的边界格，之后允许临时“透支”（被借类型随后自行补回）
                bool madeProgress = false;
                for (int oi = 0; oi < topOrder.Length && totalClaimedNow < totalDev; oi++)
                {
                    int t = topOrder[oi];
                    if (typeClaimed[t] >= typeTarget[t]) continue;
                    var hp = new CellHeap();
                    for (int k = 0; k < cityBc; k++)
                    {
                        int cc = cityIdx[k];
                        if (plan.LandUse[cc] != (byte)typeUse[t]) continue;
                        int zsi = plan.ZoneId[cc] - 1; if (zsi < 0 || zsi >= seeds.Count || seeds[zsi].TypeIndex != t) continue;
                        int bx = cc % w, by = cc / w;
                        if (bx > 0) PushStealOrUndev(hp, cc - 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (bx < w - 1) PushStealOrUndev(hp, cc + 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (by > 0) PushStealOrUndev(hp, cc - w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (by < h - 1) PushStealOrUndev(hp, cc + w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                    }
                    int guard2 = cityBc * 12 + 4096;
                    while (typeClaimed[t] < typeTarget[t] && guard2-- > 0)
                    {
                        int c, si; float k;
                        if (!hp.Pop(out c, out k, out si)) break;
                        if (!buildable[c]) continue;
                        byte lu = plan.LandUse[c];
                        if (lu == (byte)LandUse.Undeveloped)
                        {
                            if (useBounds && seedClaimed[si] >= seeds[si].MaxTarget) continue;
                            plan.LandUse[c] = (byte)typeUse[t];
                            plan.Status[c] = (byte)DevelopmentStatus.Developed;
                            plan.ZoneId[c] = (ushort)(si + 1);
                            typeClaimed[t]++; seedClaimed[si]++; totalClaimedNow++; madeProgress = true;
                        }
                        else
                        {
                            int u = UseToTypeIndex(lu);
                            if (u < 0 || u == t || typeClaimed[u] <= 0) continue;
                            bool surplus = typeClaimed[u] > typeTarget[u];
                            if (!surplus && !overdraft) continue;
                            int prevSi = plan.ZoneId[c] - 1;
                            // 保护：种子格不被借走；借出片区不得低于其单片区占比下限；借入片区不得超过其单片区占比上限
                            if (prevSi >= 0 && prevSi < seeds.Count && c == seeds[prevSi].Cell) continue; // 种子格永不借走
                            if (useBounds && seedClaimed[si] >= seeds[si].MaxTarget) continue;
                            if (useBounds && prevSi >= 0 && prevSi < seeds.Count && seedClaimed[prevSi] <= seeds[prevSi].MinTarget) continue;
                            if (prevSi >= 0 && prevSi < seeds.Count) seedClaimed[prevSi]--;
                            typeClaimed[u]--;
                            plan.LandUse[c] = (byte)typeUse[t];
                            plan.Status[c] = (byte)DevelopmentStatus.Developed;
                            plan.ZoneId[c] = (ushort)(si + 1);
                            typeClaimed[t]++; seedClaimed[si]++; madeProgress = true;
                        }
                        int x = c % w, y = c / w;
                        if (x > 0) PushStealOrUndev(hp, c - 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (x < w - 1) PushStealOrUndev(hp, c + 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (y > 0) PushStealOrUndev(hp, c - w, k, si, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                        if (y < h - 1) PushStealOrUndev(hp, c + w, k, si, buildable, plan, w, terrain, cent, noiseB, t, typeClaimed, typeTarget, overdraft);
                    }
                }
                if (!madeProgress && sweep > 0) break; // 第一轮（仅借超额地）无进展时进入第二轮透支借地
            }
            }

            if (progress != null) progress(0.76f, "片区边界调整");

            for (int fb = 0; fb < 2 && totalClaimedNow < totalDev; fb++)
            {
                // 兜底：局部地形把可转化格卡住时，忽略预留区从各类型边界继续补足各类型总面积；
                // fb=0 仍遵守单片区占比上限，fb=1 为极端地形下的最后手段（忽略上下限，优先保证类型总面积达标）
                for (int oi = 0; oi < topOrder.Length && totalClaimedNow < totalDev; oi++)
                {
                    int t = topOrder[oi];
                    if (typeClaimed[t] >= typeTarget[t]) continue;
                    var hp = new CellHeap();
                    for (int k = 0; k < cityBc; k++)
                    {
                        int cc = cityIdx[k];
                        if (plan.LandUse[cc] != (byte)typeUse[t]) continue;
                        int zsi = plan.ZoneId[cc] - 1; if (zsi < 0 || zsi >= seeds.Count || seeds[zsi].TypeIndex != t) continue;
                        int bx = cc % w, by = cc / w;
                        if (bx > 0) PushNeighbor(hp, cc - 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (bx < w - 1) PushNeighbor(hp, cc + 1, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (by > 0) PushNeighbor(hp, cc - w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (by < h - 1) PushNeighbor(hp, cc + w, 0f, zsi, buildable, plan, w, terrain, cent, noiseB, t, null);
                    }
                    int guard3 = cityBc * 12 + 4096;
                    while (typeClaimed[t] < typeTarget[t] && guard3-- > 0)
                    {
                        int c, si; float k;
                        if (!hp.Pop(out c, out k, out si)) break;
                        if (plan.LandUse[c] != (byte)LandUse.Undeveloped || !buildable[c]) continue;
                        if (fb == 0 && seedClaimed[si] >= seeds[si].MaxTarget) continue;
                        plan.LandUse[c] = (byte)typeUse[t];
                        plan.Status[c] = (byte)DevelopmentStatus.Developed;
                        plan.ZoneId[c] = (ushort)(si + 1);
                        typeClaimed[t]++; seedClaimed[si]++; totalClaimedNow++;
                        int x = c % w, y = c / w;
                        if (x > 0) PushNeighbor(hp, c - 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (x < w - 1) PushNeighbor(hp, c + 1, k, si, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (y > 0) PushNeighbor(hp, c - w, k, si, buildable, plan, w, terrain, cent, noiseB, t, null);
                        if (y < h - 1) PushNeighbor(hp, c + w, k, si, buildable, plan, w, terrain, cent, noiseB, t, null);
                    }
                }
            }

            // 最终补齐：若仍有可建设空地未被占据（局部被围死 / 单片区上下限卡住），从已占格边界 BFS 吞并剩余空地，
            // 先由仍不足的类型吞并，若仍不够再由任意相邻片区吸收，保证土地利用比例与总开发面积精确达标
            if (totalClaimedNow < totalDev)
            {
                var anQ = new Queue<int>(); var anZone = new Queue<int>();
                var anSeen = new byte[total]; // 0 未入队 1 不足类型 2 任意类型
                for (int phase = 0; phase < 2 && totalClaimedNow < totalDev; phase++)
                {
                    anQ.Clear(); anZone.Clear();
                    for (int k = 0; k < cityBc; k++)
                    {
                        int cc = cityIdx[k];
                        if (plan.LandUse[cc] == (byte)LandUse.Undeveloped || plan.LandUse[cc] == (byte)LandUse.Ecological || plan.LandUse[cc] == (byte)LandUse.None) continue;
                        int zsi = plan.ZoneId[cc] - 1; if (zsi < 0 || zsi >= seeds.Count) continue;
                        int t = seeds[zsi].TypeIndex;
                        if (phase == 0 && typeClaimed[t] >= typeTarget[t]) continue;
                        int bx = cc % w, by = cc / w;
                        int[] nbs = { bx > 0 ? cc - 1 : -1, bx < w - 1 ? cc + 1 : -1, by > 0 ? cc - w : -1, by < h - 1 ? cc + w : -1 };
                        for (int q = 0; q < 4; q++)
                        {
                            int nb = nbs[q]; if (nb < 0) continue;
                            if (plan.LandUse[nb] != (byte)LandUse.Undeveloped || !buildable[nb] || anSeen[nb] != 0) continue;
                            anSeen[nb] = (byte)(phase + 1); anQ.Enqueue(nb); anZone.Enqueue(zsi);
                        }
                    }
                    while (anQ.Count > 0 && totalClaimedNow < totalDev)
                    {
                        int c = anQ.Dequeue(); int zsi = anZone.Dequeue();
                        int t = seeds[zsi].TypeIndex;
                        if (plan.LandUse[c] != (byte)LandUse.Undeveloped) continue;
                        if (phase == 0 && typeClaimed[t] >= typeTarget[t]) continue;
                        plan.LandUse[c] = (byte)typeUse[t];
                        plan.Status[c] = (byte)DevelopmentStatus.Developed;
                        plan.ZoneId[c] = (ushort)(zsi + 1);
                        typeClaimed[t]++; seedClaimed[zsi]++; totalClaimedNow++;
                        int cx2 = c % w, cy2 = c / w;
                        int[] nbs = { cx2 > 0 ? c - 1 : -1, cx2 < w - 1 ? c + 1 : -1, cy2 > 0 ? c - w : -1, cy2 < h - 1 ? c + w : -1 };
                        for (int q = 0; q < 4; q++)
                        {
                            int nb = nbs[q]; if (nb < 0) continue;
                            if (plan.LandUse[nb] != (byte)LandUse.Undeveloped || !buildable[nb] || anSeen[nb] != 0) continue;
                            anSeen[nb] = (byte)(phase + 1); anQ.Enqueue(nb); anZone.Enqueue(zsi);
                        }
                    }
                }
            }

            if (progress != null) progress(0.80f, "老城区构成与待更新标记");

            // ---------- 7. 老城区构成（老旧住宅 / 旧工业 / 低效商业 / 废弃建筑）与待更新标记 ----------
            var oldCells = new List<int>();
            for (int k = 0; k < bc; k++)
            {
                int i = buildIdx[k];
                if (plan.LandUse[i] != (byte)LandUse.OldTown) continue;
                oldCells.Add(i);
                int x = i % w, y = i / w;
                // 老城构成：低频噪声（成片）+ 逐格抖动（精细混合）后按累积占比划分：
                // 老旧住宅 42% / 低效商业 24% / 旧工业 16% / 废弃建筑 10% / 正常老城 8%
                float nz = ProceduralTerrainFactory.Fbm(pL, x * 0.035f + 11.3f, y * 0.035f + 5.9f, 2, 2.0f, 0.5f);
                float t = 0.5f + (nz - 0.5f) * 1.0f + (Hash01(x, y, seed + 53) - 0.5f) * 0.9f;
                if (t < 0f) t = 0f; else if (t > 0.999f) t = 0.999f;
                byte lk = t < 0.414f ? (byte)LegacyKind.OldResidential
                    : t < 0.634f ? (byte)LegacyKind.LowEfficiencyCommercial
                    : t < 0.777f ? (byte)LegacyKind.OldIndustrial
                    : t < 0.882f ? (byte)LegacyKind.Abandoned : (byte)LegacyKind.None;
                plan.Legacy[i] = lk;
            }
            // 待更新：老城区按“更新得分”取前 RenewalShare 比例（旧工业/低效商业/废弃优先 + 噪声成片）
            if (oldCells.Count > 0)
            {
                int renewN = (int)Math.Round(oldCells.Count * Math.Max(0f, Math.Min(1f, gen.RenewalShare)));
                var scores = new float[oldCells.Count];
                for (int k = 0; k < oldCells.Count; k++)
                {
                    int i = oldCells[k]; int x = i % w, y = i / w;
                    byte lg = plan.Legacy[i];
                    float bias = (lg == (byte)LegacyKind.OldIndustrial || lg == (byte)LegacyKind.LowEfficiencyCommercial || lg == (byte)LegacyKind.Abandoned) ? 0.35f
                        : lg == (byte)LegacyKind.OldResidential ? 0.08f : -0.5f;
                    float nz = ProceduralTerrainFactory.Fbm(pR, x * 0.03f + 4.4f, y * 0.03f + 8.8f, 2, 2.0f, 0.5f) - 0.5f;
                    scores[k] = bias + nz;
                }
                var sorted = (float[])scores.Clone(); Array.Sort(sorted);
                float thr = renewN <= 0 ? float.PositiveInfinity : sorted[Math.Max(0, sorted.Length - renewN)];
                for (int k = 0; k < oldCells.Count; k++)
                {
                    if (scores[k] >= thr && renewN > 0) { plan.Status[oldCells[k]] = (byte)DevelopmentStatus.Renewal; renewN--; }
                }
            }
            // 部分老工业区（老城之外）也标记为待更新：按噪声取前 12%
            {
                var indCells = new List<int>();
                for (int k = 0; k < bc; k++) { int i = buildIdx[k]; if (plan.LandUse[i] == (byte)LandUse.Industrial) indCells.Add(i); }
                if (indCells.Count > 20)
                {
                    int nRen = (int)Math.Round(indCells.Count * 0.12);
                    var sc = new float[indCells.Count];
                    for (int k = 0; k < indCells.Count; k++) { int i = indCells[k]; sc[k] = ProceduralTerrainFactory.Fbm(pR, (i % w) * 0.035f + 2.2f, (i / w) * 0.035f + 6.1f, 2, 2.0f, 0.5f); }
                    var sorted = (float[])sc.Clone(); Array.Sort(sorted);
                    float thr = nRen <= 0 ? float.PositiveInfinity : sorted[Math.Max(0, sorted.Length - nRen)];
                    for (int k = 0; k < indCells.Count; k++) if (sc[k] >= thr && nRen > 0) { plan.Status[indCells[k]] = (byte)DevelopmentStatus.Renewal; nRen--; }
                }
            }

            if (progress != null) progress(0.88f, "开发潜力（高度 / 密度 / 容积率）");

            // ---------- 8. 建筑高度潜力 / 开发密度 / 容积率潜力 ----------
            for (int k = 0; k < bc; k++)
            {
                int i = buildIdx[k];
                byte lu = plan.LandUse[i];
                if (lu == (byte)LandUse.Undeveloped) continue;
                int x = i % w, y = i / w;
                float cc = cent[i];
                float jitter = 0.88f + 0.24f * Hash01(x, y, seed);
                float hgt, far, dens;
                bool renewal = plan.Status[i] == (byte)DevelopmentStatus.Renewal;
                if (lu == (byte)LandUse.OldTown)
                {
                    byte lg = plan.Legacy[i];
                    if (lg == (byte)LegacyKind.OldResidential) { hgt = 4f + 3f * cc; far = 1.2f + 0.8f * cc; dens = 42f + 10f * cc; }
                    else if (lg == (byte)LegacyKind.OldIndustrial) { hgt = 1f + 2f * cc; far = 0.6f + 0.5f * cc; dens = 40f + 10f * cc; }
                    else if (lg == (byte)LegacyKind.LowEfficiencyCommercial) { hgt = 3f + 4f * cc; far = 1.0f + 1.2f * cc; dens = 45f + 12f * cc; }
                    else if (lg == (byte)LegacyKind.Abandoned) { hgt = 1f + 2f * cc; far = 0.4f + 0.6f * cc; dens = 30f + 10f * cc; }
                    else { hgt = 4f + 4f * cc; far = 1.3f + 1.0f * cc; dens = 45f + 10f * cc; }
                    if (renewal)
                    {
                        // 待更新地块的未来再开发潜力：区位越好潜力越高
                        hgt = hgt * 0.35f + (10f + 22f * cc) * 0.65f;
                        far = far * 0.35f + (2.2f + 3.0f * cc) * 0.65f;
                        dens = dens + 6f;
                    }
                }
                else if (lu == (byte)LandUse.Commercial)
                {
                    if (cc > 0.55f)
                    {
                        float t = Math.Min(1f, (cc - 0.55f) / 0.45f);
                        hgt = 18f + 30f * t; far = 4.0f + 4.5f * t; dens = 50f + 20f * t;
                    }
                    else
                    {
                        float t = Math.Min(1f, Math.Max(0f, cc / 0.55f));
                        hgt = 6f + 12f * t; far = 1.6f + 2.4f * t; dens = 35f + 15f * t;
                    }
                    if (renewal) { hgt = hgt * 1.1f + 2f; far = far * 1.1f; }
                }
                else if (lu == (byte)LandUse.Residential)
                {
                    if (cc > 0.45f)
                    {
                        float t = Math.Min(1f, (cc - 0.45f) / 0.55f);
                        hgt = 10f + 8f * t; far = 2.0f + 1.2f * t; dens = 28f + 12f * t;   // 小高层
                    }
                    else
                    {
                        float t = Math.Min(1f, Math.Max(0f, cc / 0.45f));
                        hgt = 2f + 8f * t; far = 0.5f + 1.5f * t; dens = 20f + 15f * t;   // 郊区低密度 → 多层
                    }
                }
                else if (lu == (byte)LandUse.Industrial)
                {
                    hgt = 1f + 2f * Hash01(x + 17, y + 31, seed); far = 0.4f + 0.7f * Hash01(x + 5, y + 11, seed); dens = 38f + 17f * Hash01(x + 3, y + 7, seed);
                    if (renewal) { hgt = hgt * 0.5f + (8f + 14f * cc) * 0.5f; far = far * 0.5f + (1.8f + 2.0f * cc) * 0.5f; }
                }
                else // Public
                {
                    hgt = 3f + 5f * cc; far = 0.8f + 1.0f * cc; dens = 30f + 15f * cc;
                }
                hgt = ClampByte(hgt * jitter, 1f, 60f);
                far = ClampByte(far * jitter * 10f, 3f, 255f);
                dens = ClampByte(dens * jitter, 10f, 90f);
                plan.HeightLimit[i] = (byte)hgt;
                plan.FarTenths[i] = (byte)far;
                plan.Density[i] = (byte)dens;
                int zi = plan.ZoneId[i] - 1;
                if (zi >= 0 && zi < plan.Zones.Count)
                {
                    var z = plan.Zones[zi];
                    if ((byte)hgt > z.HeightPeak) z.HeightPeak = (byte)hgt;
                    if (far * 0.1f > z.FarPeak) z.FarPeak = far * 0.1f;
                    if (dens > z.DensityPeak) z.DensityPeak = dens;
                }
            }

            // 片区实际面积统计
            for (int i = 0; i < total; i++)
            {
                int zi = plan.ZoneId[i] - 1;
                if (zi >= 0 && zi < plan.Zones.Count) plan.Zones[zi].ActualCells++;
            }
            // 土地利用来源统计：平原 / 草地可建设用地数量，以及其中已转化为城市用地的数量
            for (int k = 0; k < bc; k++)
            {
                int i = buildIdx[k];
                byte lu2 = plan.LandUse[i];
                bool urban = lu2 >= (byte)LandUse.Residential && lu2 <= (byte)LandUse.OldTown;
                byte bm = terrain.Biomes[i];
                if (bm == (byte)BiomeType.Plain) { plan.PlainCells++; if (urban) plan.PlainUrbanCells++; }
                else if (bm == (byte)BiomeType.Grassland) { plan.GrassCells++; if (urban) plan.GrassUrbanCells++; }
            }
            plan.RecomputeStats();
            if (progress != null) progress(1.0f, "完成");
            return plan;
        }

        // ---------- 辅助函数 ----------

        private static int UseToTypeIndex(byte lu)
        {
            switch (lu)
            {
                case (byte)LandUse.OldTown: return 0;
                case (byte)LandUse.Commercial: return 1;
                case (byte)LandUse.Residential: return 2;
                case (byte)LandUse.Industrial: return 3;
                case (byte)LandUse.Public: return 4;
                default: return -1;
            }
        }

        // 补足阶段用：空格走普通生长；已被其它类型占用的边界格按其是否“超额 / 允许透支”推入堆（供逐格借地）
        private static void PushStealOrUndev(CellHeap heap, int cell, float baseKey, int seedIdx, bool[] buildable, CityPlan plan, int w,
            ProceduralTerrain terrain, float[] cent, float[] noiseB, int typeIdx, int[] typeClaimed, int[] typeTarget, bool overdraft)
        {
            if (!buildable[cell]) return;
            byte lu = plan.LandUse[cell];
            if (lu == (byte)LandUse.Undeveloped) { PushNeighbor(heap, cell, baseKey, seedIdx, buildable, plan, w, terrain, cent, noiseB, typeIdx, null); return; }
            int u = UseToTypeIndex(lu);
            if (u < 0 || u == typeIdx) return;
            bool surplus = typeClaimed[u] > typeTarget[u];
            if (!surplus && !overdraft) return;
            float cost = 2.0f + 0.6f * noiseB[cell] + (surplus ? 0f : 12f);
            heap.Push(baseKey + cost, cell, seedIdx);
        }

        private static void PushNeighbor(CellHeap heap, int cell, float baseKey, int seedIdx, bool[] buildable, CityPlan plan, int w,
            ProceduralTerrain terrain, float[] cent, float[] noiseB, int typeIdx, byte[] reserve)
        {
            if (!buildable[cell] || plan.LandUse[cell] != (byte)LandUse.Undeveloped) return;
            if (reserve != null && reserve[cell] != 0 && reserve[cell] != typeIdx + 1) return; // 其它类型片区的预留起步区
            float cost = 1.0f + 1.4f * noiseB[cell];
            float cc = cent[cell];
            switch (typeIdx)
            {
                case 0: cost += 0.9f * (1f - cc); break;                                             // 老城：贴近中心
                case 1: cost += 1.1f * (1f - cc); break;                                             // 商业：贴近中心
                case 2: cost += 0.9f * Math.Abs(cc - 0.45f) + 0.8f * terrain.Slope[cell]; break;     // 住宅：中心性适中的环带
                case 3: cost += 1.2f * cc + 2.5f * terrain.Slope[cell]; break;                       // 工业：远离中心、平坦
                default: cost += 0.5f * (1f - cc); break;                                            // 公共设施
            }
            int bias = plan.Params != null ? plan.Params.LandSourceBias : 0; // 用地来源倾向：偏平原时平原格更便宜，偏草地时草地格更便宜
            if (bias != 0)
            {
                byte bmB = terrain.Biomes[cell];
                if (bmB == (byte)BiomeType.Plain) cost -= 2.0f * bias;
                else if (bmB == (byte)BiomeType.Grassland) cost += 2.0f * bias;
            }
            if (plan.Structure == UrbanStructure.Linear && plan.CenterX != null && plan.CenterX.Count >= 2)
            {
                // 线性城市：离中心连线走廊越远，边权越高 → 城市沿走廊带状生长（带状轮廓更明显）
                int x = cell % w, y = cell / w;
                float dmin = float.MaxValue, avg = 0f;
                for (int k = 1; k < plan.CenterX.Count; k++)
                {
                    float ax = plan.CenterX[k - 1], ay = plan.CenterY[k - 1], bx = plan.CenterX[k], by = plan.CenterY[k];
                    float vx = bx - ax, vy = by - ay, len2 = vx * vx + vy * vy;
                    float tp = len2 > 1e-4f ? Math.Max(0f, Math.Min(1f, ((x - ax) * vx + (y - ay) * vy) / len2)) : 0f;
                    float px = ax + vx * tp, py = ay + vy * tp;
                    float dd = (float)Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                    if (dd < dmin) dmin = dd;
                    avg += (float)Math.Sqrt(len2);
                }
                avg /= (plan.CenterX.Count - 1);
                float halfBand = Math.Max(8f, 0.30f * avg);
                if (dmin > halfBand) cost += 0.08f * (dmin - halfBand);
            }
            heap.Push(baseKey + cost, cell, seedIdx);
        }

        // 取掩码区域中最大连通块，并用“最远点对 + BFS 路径”还原一条有序的骨架线（河流走向 / 海岸带走向）
        private static List<int> LongestOrderedPath(bool[] mask, int w, int h, int minLen)
        {
            int total = w * h;
            var label = new int[total];
            int bestComp = -1, bestSize = 0, cid = 0;
            var stack = new int[total];
            for (int i = 0; i < total; i++)
            {
                if (!mask[i] || label[i] != 0) continue;
                cid++; int sz = 0, sp = 0; label[i] = cid; stack[sp++] = i;
                while (sp > 0)
                {
                    int c = stack[--sp]; sz++; int x = c % w, y = c / w;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int nb = ny * w + nx;
                        if (!mask[nb] || label[nb] != 0) continue;
                        label[nb] = cid; stack[sp++] = nb;
                    }
                }
                if (sz > bestSize) { bestSize = sz; bestComp = cid; }
            }
            if (bestComp < 0 || bestSize < minLen) return null;
            int startA = -1;
            for (int i = 0; i < total; i++) if (label[i] == bestComp) { startA = i; break; }
            var dist = new int[total]; var parent = new int[total];
            Func<int, bool, int> bfs = (src, keepParent) =>
            {
                for (int i = 0; i < total; i++) { dist[i] = -1; parent[i] = -1; }
                var q = new Queue<int>(); dist[src] = 0; q.Enqueue(src);
                int far = src;
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); if (dist[cur] > dist[far]) far = cur;
                    int x = cur % w, y = cur / w;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int nb = ny * w + nx;
                        if (!mask[nb] || label[nb] != bestComp || dist[nb] >= 0) continue;
                        dist[nb] = dist[cur] + 1; if (keepParent) parent[nb] = cur; q.Enqueue(nb);
                    }
                }
                return far;
            };
            int endA = bfs(startA, false);
            int endB = bfs(endA, true);
            var path = new List<int>();
            for (int cur = endB; cur >= 0; cur = parent[cur]) { path.Add(cur); if (cur == endA) break; }
            path.Reverse();
            return path;
        }

        // 加权随机采样选一个格子（完全图基线：对 128 个随机候选做 softmax 轮盘抽选）
        private static int PickWeightedCell(List<int> buildIdx, Rng rng, float beta, Func<int, float> score)
        {
            int n = Math.Min(160, buildIdx.Count);
            int[] cand = new int[n]; float[] sc = new float[n]; float maxS = float.MinValue;
            for (int k = 0; k < n; k++)
            {
                cand[k] = buildIdx[rng.Range(0, buildIdx.Count)];
                sc[k] = score(cand[k]);
                if (sc[k] > maxS) maxS = sc[k];
            }
            float sum = 0f; float[] wts = new float[n];
            for (int k = 0; k < n; k++) { wts[k] = (float)Math.Exp((sc[k] - maxS) * beta); sum += wts[k]; }
            float roll = rng.Float() * sum; int pick = cand[0];
            for (int k = 0; k < n; k++) { roll -= wts[k]; if (roll <= 0f) { pick = cand[k]; break; } }
            return pick;
        }

        // 带约束的加权随机采样选种子：可选“围绕某点 radius 内”与硬过滤；与已有种子保持间距（三轮逐步放宽）
        private static int SampleSeedCell(List<int> buildIdx, int w, int h, Rng rng, float[] cent, float[] noiseA, float[] noiseB,
            List<SeedInfo> seeds, List<int> sameTypeSeeds, Func<int, float> score, Func<int, bool> hardFilter,
            float aroundX, float aroundY, float aroundRadius, float minDistSame, float minDistAny, float beta, byte[] reserve)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                float relax = pass == 0 ? 1f : pass == 1 ? 0.55f : 0.15f;
                // 围绕指定点选址时（商业 / 住宅锚定副中心）候选采样数放大，保证能在小半径内找到落点，而不是退回全图随机
                int n = aroundRadius > 0f ? Math.Min(4000, buildIdx.Count) : Math.Min(140, buildIdx.Count);
                int[] cand = new int[n]; float[] sc = new float[n]; float maxS = float.MinValue; int valid = 0;
                for (int k = 0; k < n; k++)
                {
                    int c = buildIdx[rng.Range(0, buildIdx.Count)];
                    if (reserve != null && reserve[c] != 0) continue; // 不落在其它片区的预留起步区内
                    int x = c % w, y = c / w;
                    if (hardFilter != null && !hardFilter(c)) continue;
                    if (aroundRadius > 0f)
                    {
                        float dx = x - aroundX, dy = y - aroundY;
                        if (dx * dx + dy * dy > aroundRadius * aroundRadius) continue;
                    }
                    bool close = false;
                    for (int q = 0; q < sameTypeSeeds.Count && !close; q++)
                    {
                        var s = seeds[sameTypeSeeds[q]];
                        float dx = x - s.X, dy = y - s.Y;
                        if (dx * dx + dy * dy < minDistSame * relax * minDistSame * relax) close = true;
                    }
                    if (close) continue;
                    for (int q = 0; q < seeds.Count && !close; q++)
                    {
                        if (sameTypeSeeds.Contains(q)) continue;
                        var s = seeds[q];
                        float dx = x - s.X, dy = y - s.Y;
                        if (dx * dx + dy * dy < minDistAny * relax * minDistAny * relax) close = true;
                    }
                    if (close) continue;
                    cand[valid] = c;
                    float sVal = score(c);
                    sc[valid] = sVal; if (sVal > maxS) maxS = sVal;
                    valid++;
                }
                if (valid == 0) continue;
                float sum = 0f; float[] wts = new float[valid];
                for (int k = 0; k < valid; k++) { wts[k] = (float)Math.Exp((sc[k] - maxS) * beta); sum += wts[k]; }
                float roll = rng.Float() * sum;
                for (int k = 0; k < valid; k++) { roll -= wts[k]; if (roll <= 0f) return cand[k]; }
                return cand[valid - 1];
            }
            // 兜底：任取一个不重复的 buildable 格（围绕指定点时同样必须落在半径内）
            for (int t = 0; t < (aroundRadius > 0f ? 6000 : 200); t++)
            {
                int c = buildIdx[rng.Range(0, buildIdx.Count)];
                if (reserve != null && reserve[c] != 0) continue;
                if (hardFilter != null && !hardFilter(c)) continue;
                int x = c % w, y = c / w;
                if (aroundRadius > 0f) { float ddx = x - aroundX, ddy = y - aroundY; if (ddx * ddx + ddy * ddy > aroundRadius * aroundRadius) continue; }
                bool same = false;
                for (int q = 0; q < seeds.Count; q++) if (seeds[q].X == x && seeds[q].Y == y) { same = true; break; }
                if (!same) return c;
            }
            return -1;
        }

        private static int MathfRound(float v) { return (int)Math.Round(v); }
        private static float ClampByte(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint hsh = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                hsh = (hsh ^ (hsh >> 13)) * 1274126177u; hsh ^= hsh >> 16;
                return (hsh & 0xFFFFFFu) / 16777215f;
            }
        }
    }
}


