using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RealEstateDemo.Core
{
    public struct GeoPoint { public float X, Y; public GeoPoint(float x, float y) { X = x; Y = y; } }

    public enum ParcelUse : byte { Undeveloped = 0, Residential = 1, Commercial = 2, Office = 3, Industrial = 4, Public = 5, Green = 6, Agricultural = 7 }

    public class ParcelData
    {
        public long Id;              // 稳定编号：种子 + 街区编号 + 地块序号组合，场景重新加载后不变
        public int BlockId;
        public ParcelUse Use;
        public byte RegionUse;       // 所属城市区域（CityPlan LandUse）
        public List<GeoPoint> Boundary = new List<GeoPoint>(); // 边界坐标（米；1 格 = 10m）
        public float AreaM2, PerimeterM2;
        public float FrontageM;      // 临街长度（米）
        public bool Accessible;      // 是否有道路出入口（临街长度 > 0）
        public float AccessDistanceM; // 到主中心的距离（米）
        public float AccessMajorRoadM; // 到最近一 / 二级道路（主干路 / 快速路）的距离（米）
        public float NearPublicM;      // 到最近公共设施 / 商业中心距离（米）
        public float AccessScore, EnvScore, SurroundScore, SelfScore; // 价值分项（0~1）
        public RoadClass AccessRoad; // 相邻最高等级道路
        public float Slope;          // 平均坡度
        public float BuildableAreaM2;
        public float Far;            // 容积率潜力
        public int HeightLimit;      // 建筑高度限制（层）
        public float ValueScore;     // 综合价值评分 0~100
        public float ValuePerM2;     // 土地单价（元/㎡）
        public float TotalValue;     // 土地总价
        public int OwnerId = -1;     // 所属企业（-1 = 未出让）
        public byte DevelopmentState; // 0 未开发 / 1 已开发 / 2 待更新
    }

    public class BlockData
    {
        public int Id;
        public byte RegionUse;
        public List<GeoPoint> Boundary = new List<GeoPoint>(); // 外边界（米）
        public float AreaM2, PerimeterM2, Aspect, MinWidthM, Slope;
        public int VertexCount;
        public GeoPoint Center;
        public List<int> Neighbors = new List<int>();
        public bool Valid;
        public string InvalidReason = "";
        public bool SelfIntersect, DuplicateVertex;
        public float SteepRatio, WetlandRatio; // 陡坡 / 湿地占比
        public int ParcelCount;
    }

    public class ParcelPlan
    {
        public int Width, Height, Seed;
        public List<BlockData> Blocks = new List<BlockData>();
        public List<ParcelData> Parcels = new List<ParcelData>();
        public int ValidBlocks, InvalidBlocks, SmallBlocks, OversizedBlocks, NarrowBlocks;
        public float TotalParcelAreaM2, UndevelopedAreaM2, UndevelopedRatio;
        public float AvgValuePerM2, TotalLandValue;
        public int AccessibleParcels, InaccessibleParcels;
        public int OversizedSubdivided, TerrainExcludedBlocks;
        public List<List<GeoPoint>> SecondaryRoads = new List<List<GeoPoint>>(); // 过大街区回灌的次级道路中心线（米）
        public int[] UseCount = new int[8];
        public float[] UseAreaM2 = new float[8];
        public int CellCount { get { return Width * Height; } }

        private const int ParcMagic = 0x50415243; // PARC
        public void Save(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(ParcMagic); bw.Write(Width); bw.Write(Height); bw.Write(Seed);
                bw.Write(ValidBlocks); bw.Write(InvalidBlocks); bw.Write(SmallBlocks); bw.Write(OversizedBlocks); bw.Write(NarrowBlocks);
                bw.Write(TotalParcelAreaM2); bw.Write(UndevelopedAreaM2); bw.Write(UndevelopedRatio); bw.Write(AvgValuePerM2); bw.Write(TotalLandValue);
                bw.Write(AccessibleParcels); bw.Write(InaccessibleParcels); bw.Write(OversizedSubdivided); bw.Write(TerrainExcludedBlocks);
                for (int k = 0; k < 8; k++) { bw.Write(UseCount[k]); bw.Write(UseAreaM2[k]); }
                bw.Write(Blocks.Count);
                for (int i = 0; i < Blocks.Count; i++)
                {
                    var b = Blocks[i];
                    bw.Write(b.Id); bw.Write(b.RegionUse); bw.Write(b.AreaM2); bw.Write(b.PerimeterM2); bw.Write(b.Aspect); bw.Write(b.MinWidthM); bw.Write(b.Slope);
                    bw.Write(b.VertexCount); bw.Write(b.Center.X); bw.Write(b.Center.Y); bw.Write(b.Valid); bw.Write(b.InvalidReason ?? ""); bw.Write(b.SelfIntersect); bw.Write(b.DuplicateVertex);
                    bw.Write(b.SteepRatio); bw.Write(b.WetlandRatio); bw.Write(b.ParcelCount);
                    bw.Write(b.Boundary.Count); for (int q = 0; q < b.Boundary.Count; q++) { bw.Write(b.Boundary[q].X); bw.Write(b.Boundary[q].Y); }
                    bw.Write(b.Neighbors.Count); for (int q = 0; q < b.Neighbors.Count; q++) bw.Write(b.Neighbors[q]);
                }
                bw.Write(Parcels.Count);
                for (int i = 0; i < Parcels.Count; i++)
                {
                    var p = Parcels[i];
                    bw.Write(p.Id); bw.Write(p.BlockId); bw.Write((byte)p.Use); bw.Write(p.RegionUse); bw.Write(p.AreaM2); bw.Write(p.PerimeterM2); bw.Write(p.FrontageM);
                    bw.Write(p.Accessible); bw.Write(p.AccessDistanceM); bw.Write(p.AccessMajorRoadM); bw.Write(p.NearPublicM);
                    bw.Write(p.AccessScore); bw.Write(p.EnvScore); bw.Write(p.SurroundScore); bw.Write(p.SelfScore);
                    bw.Write((byte)p.AccessRoad); bw.Write(p.Slope); bw.Write(p.BuildableAreaM2); bw.Write(p.Far); bw.Write(p.HeightLimit);
                    bw.Write(p.ValueScore); bw.Write(p.ValuePerM2); bw.Write(p.TotalValue); bw.Write(p.OwnerId); bw.Write(p.DevelopmentState);
                    bw.Write(p.Boundary.Count); for (int q = 0; q < p.Boundary.Count; q++) { bw.Write(p.Boundary[q].X); bw.Write(p.Boundary[q].Y); }
                }
                bw.Write(SecondaryRoads.Count);
                for (int i = 0; i < SecondaryRoads.Count; i++)
                {
                    var l = SecondaryRoads[i]; bw.Write(l.Count); for (int q = 0; q < l.Count; q++) { bw.Write(l[q].X); bw.Write(l[q].Y); }
                }
            }
        }

        public static ParcelPlan Load(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (var br = new BinaryReader(fs))
            {
                if (br.ReadInt32() != ParcMagic) throw new InvalidDataException("不是有效的街区/地块存档");
                var r = new ParcelPlan();
                r.Width = br.ReadInt32(); r.Height = br.ReadInt32(); r.Seed = br.ReadInt32();
                r.ValidBlocks = br.ReadInt32(); r.InvalidBlocks = br.ReadInt32(); r.SmallBlocks = br.ReadInt32(); r.OversizedBlocks = br.ReadInt32(); r.NarrowBlocks = br.ReadInt32();
                r.TotalParcelAreaM2 = br.ReadSingle(); r.UndevelopedAreaM2 = br.ReadSingle(); r.UndevelopedRatio = br.ReadSingle(); r.AvgValuePerM2 = br.ReadSingle(); r.TotalLandValue = br.ReadSingle();
                r.AccessibleParcels = br.ReadInt32(); r.InaccessibleParcels = br.ReadInt32(); r.OversizedSubdivided = br.ReadInt32(); r.TerrainExcludedBlocks = br.ReadInt32();
                for (int k = 0; k < 8; k++) { r.UseCount[k] = br.ReadInt32(); r.UseAreaM2[k] = br.ReadSingle(); }
                int nb = br.ReadInt32();
                for (int i = 0; i < nb; i++)
                {
                    var b = new BlockData();
                    b.Id = br.ReadInt32(); b.RegionUse = br.ReadByte(); b.AreaM2 = br.ReadSingle(); b.PerimeterM2 = br.ReadSingle(); b.Aspect = br.ReadSingle(); b.MinWidthM = br.ReadSingle(); b.Slope = br.ReadSingle();
                    b.VertexCount = br.ReadInt32(); float cx = br.ReadSingle(), cy = br.ReadSingle(); b.Center = new GeoPoint(cx, cy); b.Valid = br.ReadBoolean(); b.InvalidReason = br.ReadString(); b.SelfIntersect = br.ReadBoolean(); b.DuplicateVertex = br.ReadBoolean();
                    b.SteepRatio = br.ReadSingle(); b.WetlandRatio = br.ReadSingle(); b.ParcelCount = br.ReadInt32();
                    int nbp = br.ReadInt32(); for (int q = 0; q < nbp; q++) b.Boundary.Add(new GeoPoint(br.ReadSingle(), br.ReadSingle()));
                    int nbn = br.ReadInt32(); for (int q = 0; q < nbn; q++) b.Neighbors.Add(br.ReadInt32());
                    r.Blocks.Add(b);
                }
                int np = br.ReadInt32();
                for (int i = 0; i < np; i++)
                {
                    var p = new ParcelData();
                    p.Id = br.ReadInt64(); p.BlockId = br.ReadInt32(); p.Use = (ParcelUse)br.ReadByte(); p.RegionUse = br.ReadByte(); p.AreaM2 = br.ReadSingle(); p.PerimeterM2 = br.ReadSingle(); p.FrontageM = br.ReadSingle();
                    p.Accessible = br.ReadBoolean(); p.AccessDistanceM = br.ReadSingle(); p.AccessMajorRoadM = br.ReadSingle(); p.NearPublicM = br.ReadSingle();
                    p.AccessScore = br.ReadSingle(); p.EnvScore = br.ReadSingle(); p.SurroundScore = br.ReadSingle(); p.SelfScore = br.ReadSingle();
                    p.AccessRoad = (RoadClass)br.ReadByte(); p.Slope = br.ReadSingle(); p.BuildableAreaM2 = br.ReadSingle(); p.Far = br.ReadSingle(); p.HeightLimit = br.ReadInt32();
                    p.ValueScore = br.ReadSingle(); p.ValuePerM2 = br.ReadSingle(); p.TotalValue = br.ReadSingle(); p.OwnerId = br.ReadInt32(); p.DevelopmentState = br.ReadByte();
                    int nbp = br.ReadInt32(); for (int q = 0; q < nbp; q++) p.Boundary.Add(new GeoPoint(br.ReadSingle(), br.ReadSingle()));
                    r.Parcels.Add(p);
                }
                int nsr = br.ReadInt32();
                for (int i = 0; i < nsr; i++)
                {
                    int n = br.ReadInt32(); var l = new List<GeoPoint>(n); for (int q = 0; q < n; q++) l.Add(new GeoPoint(br.ReadSingle(), br.ReadSingle()));
                    r.SecondaryRoads.Add(l);
                }
                return r;
            }
        }

        public string ToJson()
        {
            var sb = new StringBuilder(1 << 20);
            sb.Append("{\"seed\":").Append(Seed).Append(",\"width\":").Append(Width).Append(",\"height\":").Append(Height);
            sb.Append(",\"blocks\":").Append(Blocks.Count).Append(",\"validBlocks\":").Append(ValidBlocks).Append(",\"invalidBlocks\":").Append(InvalidBlocks);
            sb.Append(",\"parcels\":").Append(Parcels.Count).Append(",\"undevelopedRatio\":").Append(UndevelopedRatio.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(",\"avgValuePerM2\":").Append(AvgValuePerM2.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"totalLandValue\":").Append(TotalLandValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(",\"parcelData\":[");
            for (int i = 0; i < Parcels.Count; i++)
            {
                var p = Parcels[i]; if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(p.Id).Append(",\"block\":").Append(p.BlockId).Append(",\"use\":\"").Append(p.Use).Append("\",\"region\":").Append(p.RegionUse);
                sb.Append(",\"area\":").Append(p.AreaM2.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"frontage\":").Append(p.FrontageM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"accessible\":").Append(p.Accessible ? "true" : "false").Append(",\"value\":").Append(p.TotalValue.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"far\":").Append(p.Far.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"heightLimit\":").Append(p.HeightLimit);
                sb.Append(",\"boundary\":[");
                for (int q = 0; q < p.Boundary.Count; q++) { if (q > 0) sb.Append(','); sb.Append('[').Append(p.Boundary[q].X.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(',').Append(p.Boundary[q].Y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(']'); }
                sb.Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public void SaveJson(string path) { File.WriteAllText(path, ToJson(), Encoding.UTF8); }
    }

    // 第四阶段：从优化后的路网提取街区 → 合法性与尺度检查 → 递归细分地块 → 用途分配（未开发 ≥ 40%）→ 多因素土地价值
    public static class ParcelPlanner
    {
        const float CellM = 10f;
        const float CellAreaM2 = 100f;

        public static ParcelPlan Generate(ProceduralTerrain terrain, CityPlan plan, RoadNetwork roads, int seed = 0, Action<float, string> progress = null)
        {
            int w = terrain.Width, h = terrain.Height, total = w * h;
            if (seed == 0) seed = roads != null ? roads.Seed : plan.Seed;
            var result = new ParcelPlan { Width = w, Height = h, Seed = seed };
            if (roads == null || roads.RoadMask == null) return result;
            if (progress != null) progress(0.05f, "道路边界与街区栅格");

            // ---- 2.1 道路边界：道路中心线 + 道路宽度（一级 3 格、二级 2 格、三级 1 格）作为街区边界 ----
            var wall = new bool[total];
            for (int i = 0; i < total; i++)
            {
                if (roads.RoadMask[i] == 0) continue;
                wall[i] = true;
                if (roads.RoadMask[i] == (byte)RoadClass.Primary && !wall[i] && plan.LandUse[i] != (byte)LandUse.None)
                {
                    int x = i % w, y = i / w;
                    if (x > 0 && !forbidCell(terrain, plan, i - 1)) wall[i - 1] = true;
                    if (x < w - 1 && !forbidCell(terrain, plan, i + 1)) wall[i + 1] = true;
                    if (y > 0 && !forbidCell(terrain, plan, i - w)) wall[i - w] = true;
                    if (y < h - 1 && !forbidCell(terrain, plan, i + w)) wall[i + w] = true;
                }
            }
            // 可开发/可成块陆地：未开发(1) + 已开发城市用地(3~7)，排除水域 / 生态 / 陡坡
            var blockCell = new bool[total];
            for (int i = 0; i < total; i++)
            {
                byte lu = plan.LandUse[i];
                if (wall[i] || forbidCell(terrain, plan, i)) continue;
                if (lu == (byte)LandUse.Undeveloped || (lu >= 3 && lu <= 7)) blockCell[i] = true;
            }

            // ---- 连通块 = 由道路 / 水域 / 生态 / 地图边界围合的街区 ----
            var comp = new int[total];
            var q = new Queue<int>();
            var blockCells = new List<List<int>>();
            blockCells.Add(null);
            int compId = 0;
            if (progress != null) progress(0.12f, "街区连通块提取");
            for (int i = 0; i < total; i++)
            {
                if (!blockCell[i] || comp[i] != 0) continue;
                compId++;
                var cells = new List<int>(256);
                comp[i] = compId; q.Enqueue(i);
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); cells.Add(cur); int x = cur % w, y = cur / w;
                    int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                    for (int k = 0; k < 4; k++) { int n2 = nb[k]; if (n2 >= 0 && blockCell[n2] && comp[n2] == 0) { comp[n2] = compId; q.Enqueue(n2); } }
                }
                blockCells.Add(cells);
            }

            // 相邻街区（跨过一格道路或直接相邻）
            var neighbors = new List<HashSet<int>>(compId + 1);
            for (int i = 0; i <= compId; i++) neighbors.Add(new HashSet<int>());
            for (int i = 0; i < total; i++)
            {
                int c = comp[i]; if (c == 0) continue;
                int x = i % w, y = i / w;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int n2 = ny * w + nx;
                    if (comp[n2] != 0 && comp[n2] != c) { neighbors[c].Add(comp[n2]); neighbors[comp[n2]].Add(c); continue; }
                    if (wall[n2])
                    {
                        int x2 = nx + dx, y2 = ny + dy;
                        if (x2 >= 0 && y2 >= 0 && x2 < w && y2 < h) { int n3 = y2 * w + x2; if (comp[n3] != 0 && comp[n3] != c) { neighbors[c].Add(comp[n3]); neighbors[comp[n3]].Add(c); } }
                    }
                }
            }

            if (progress != null) progress(0.22f, "街区多边形与合法性检测");
            var inSet = new bool[total];
            // 区域标准（按 CityPlan 功能类型）：最小/最大街区面积（㎡）、最小宽度（m）、地块目标面积（格）
            var targetParcelCells = new float[8]; var minParcelCells = new int[8];
            targetParcelCells[7] = 5f; minParcelCells[7] = 2;    // 老城：小而不规则
            targetParcelCells[3] = 9f; minParcelCells[3] = 3;    // 住宅
            targetParcelCells[4] = 16f; minParcelCells[4] = 5;   // 商业
            targetParcelCells[5] = 36f; minParcelCells[5] = 10;  // 工业
            targetParcelCells[6] = 14f; minParcelCells[6] = 4;   // 公共设施
            targetParcelCells[1] = 28f; minParcelCells[1] = 8;   // 未开发
            var minBlockArea = new float[8]; var maxBlockArea = new float[8];
            minBlockArea[7] = 200; maxBlockArea[7] = 15000; minBlockArea[3] = 600; maxBlockArea[3] = 30000;
            minBlockArea[4] = 900; maxBlockArea[4] = 40000; minBlockArea[5] = 2000; maxBlockArea[5] = 90000;
            minBlockArea[6] = 800; maxBlockArea[6] = 30000; minBlockArea[1] = 1500; maxBlockArea[1] = 80000;

            // 地块构建临时信息
            var parcelCellGroups = new List<List<int>>(); // 仅构建过程使用
            var blockOfGroup = new List<int>();

            int safeComp = 0, blockSeq = 0;
            var splitStamp = new int[total]; int splitTick = 0; var splitQueue = new List<int>(256);
            var groupOwner = new int[total]; for (int i = 0; i < total; i++) groupOwner[i] = -1;
            for (int cid = 1; cid <= compId; cid++)
            {
                var compCells = blockCells[cid];
                int nComp = compCells.Count;
                if (nComp < 4) continue;
                var luCntC = new int[9];
                for (int k = 0; k < nComp; k++) luCntC[plan.LandUse[compCells[k]]]++;
                byte region0 = (byte)LandUse.Residential; int bestLuN0 = -1;
                for (int lu = 1; lu <= 7; lu++) if (luCntC[lu] > bestLuN0) { bestLuN0 = luCntC[lu]; region0 = (byte)lu; }
                float maxA = maxBlockArea[region0] > 0 ? maxBlockArea[region0] : 30000f;
                float minA0 = minBlockArea[region0] > 0 ? minBlockArea[region0] : 500f;
                int preferAxisAll = DeterminePreferAxis(compCells, w, h, roads.RoadMask);
                var blockParts = new List<List<int>>();
                if (nComp * CellAreaM2 > maxA)
                {
                    // 面积过大的街区：在其中生成次级道路（切割线写入 SecondaryRoads），把街区进一步分割成多个子街区
                    var cuts = new List<float[]>();
                    int subTarget = Math.Max(minParcelCells[region0] * 2, (int)(maxA / CellAreaM2 * 0.75f));
                    int subMin = Math.Max(3, minParcelCells[region0]);
                    SplitRecursiveDims(compCells, w, subTarget, subMin, (int)(subTarget * 1.3f), 0, blockParts, splitStamp, ref splitTick, splitQueue, preferAxisAll, cuts);
                    if (blockParts.Count > 1)
                    {
                        result.OversizedSubdivided++;
                        for (int cq = 0; cq < cuts.Count; cq++)
                        {
                            var cut = cuts[cq];
                            var line = new List<GeoPoint>();
                            if (cut[0] < 1.5f) { line.Add(new GeoPoint(cut[1] * CellM, cut[2] * CellM)); line.Add(new GeoPoint(cut[1] * CellM, (cut[3] + 1) * CellM)); }
                            else { line.Add(new GeoPoint(cut[2] * CellM, cut[1] * CellM)); line.Add(new GeoPoint((cut[3] + 1) * CellM, cut[1] * CellM)); }
                            result.SecondaryRoads.Add(line);
                        }
                    }
                    else { blockParts.Clear(); blockParts.Add(compCells); }
                }
                else blockParts.Add(compCells);

                for (int partI = 0; partI < blockParts.Count; partI++)
                {
                    var cells = blockParts[partI]; int n = cells.Count; if (n < 4) continue;
                    var luCnt = new int[9];
                    for (int k = 0; k < n; k++) luCnt[plan.LandUse[cells[k]]]++;
                    byte region = (byte)LandUse.Residential; int bestLuN = -1;
                    for (int lu = 1; lu <= 7; lu++) if (luCnt[lu] > bestLuN) { bestLuN = luCnt[lu]; region = (byte)lu; }
                    float slopeSum = 0f; for (int k = 0; k < n; k++) slopeSum += terrain.Slope != null ? terrain.Slope[cells[k]] : 0f;
                    float slopeAvg = slopeSum / n;
                    for (int k = 0; k < n; k++) inSet[cells[k]] = true;
                    var poly = TraceOuterBoundary(cells, w, h, inSet);
                    for (int k = 0; k < n; k++) inSet[cells[k]] = false;
                    float areaM2 = n * CellAreaM2, perim = PolyPerimeter(poly), aspect = PolyAspect(poly, out float minW);
                    int steepN = 0, wetN = 0;
                    for (int k = 0; k < n; k++) { int cc = cells[k]; if (terrain.Slope != null && terrain.Slope[cc] > 0.35f) steepN++; if (terrain.Biomes != null && terrain.Biomes[cc] == (byte)BiomeType.Wetland) wetN++; }
                    bool polyDup, polySelf; bool polyBad = PolygonSelfIntersectsOrDuplicate(poly, out polyDup, out polySelf);
                    var bd = new BlockData
                    {
                        Id = ++blockSeq, RegionUse = region, Boundary = poly, AreaM2 = areaM2, PerimeterM2 = perim, Aspect = aspect, MinWidthM = minW,
                        VertexCount = poly.Count, Slope = slopeAvg, Center = PolyCentroid(poly), Valid = true,
                        DuplicateVertex = polyDup, SelfIntersect = polySelf, SteepRatio = steepN / (float)Math.Max(1, n), WetlandRatio = wetN / (float)Math.Max(1, n)
                    };
                    if (blockParts.Count == 1) foreach (int nb in neighbors[cid]) bd.Neighbors.Add(nb);
                    float minA = minBlockArea[region] > 0 ? minBlockArea[region] : 500f, maxA2 = maxBlockArea[region] > 0 ? maxBlockArea[region] : 30000f;
                    bool terrainExcluded = false;
                    if (polyBad || poly.Count < 4) { bd.Valid = false; bd.InvalidReason = polyDup ? "重复顶点" : "多边形自相交 / 无效"; }
                    else if (bd.SteepRatio > 0.5f || bd.WetlandRatio > 0.5f) { bd.Valid = false; bd.InvalidReason = "陡坡 / 湿地占比过高"; terrainExcluded = true; result.TerrainExcludedBlocks++; }
                    else if (areaM2 < minA) { bd.Valid = false; bd.InvalidReason = "面积过小"; result.SmallBlocks++; }
                    else if (areaM2 > maxA2) { bd.Valid = false; bd.InvalidReason = "面积过大"; result.OversizedBlocks++; }
                    else if (minW < 10f) { bd.Valid = false; bd.InvalidReason = "过于狭长"; result.NarrowBlocks++; }
                    if (bd.Valid) result.ValidBlocks++; else result.InvalidBlocks++;
                    result.Blocks.Add(bd); safeComp++;
                    if (terrainExcluded) continue;

                    // 地块递归细分（按临街方向优先切割；过小 / 无临街 / 过于狭长的地块并入相邻地块）
                    var groups = new List<List<int>>();
                    {
                        float targetP = targetParcelCells[region] > 0 ? targetParcelCells[region] : 12f;
                        int minP = minParcelCells[region] > 0 ? minParcelCells[region] : 4;
                        int maxP = (int)Math.Max(minP + 1, targetP * 1.7f);
                        int prefAxis = DeterminePreferAxis(cells, w, h, roads.RoadMask);
                        SplitRecursiveDims(cells, w, targetP, minP, maxP, 0, groups, splitStamp, ref splitTick, splitQueue, prefAxis, null);
                        if (groups.Count > 1) MergeInaccessibleGroups(groups, comp, cid, roads.RoadMask, w, h, groupOwner);
                    }
                    for (int gi = 0; gi < groups.Count; gi++)
                    {
                        parcelCellGroups.Add(groups[gi]);
                        blockOfGroup.Add(result.Blocks.Count - 1);
                        bd.ParcelCount++;
                    }
                }
            }

            // 到最近一 / 二级道路的距离场（BFS，供交通可达价值使用）
            var majDist = new int[total]; for (int i = 0; i < total; i++) majDist[i] = -1;
            {
                var mq = new Queue<int>();
                for (int i = 0; i < total; i++) if (roads.RoadMask[i] == (byte)RoadClass.Highway || roads.RoadMask[i] == (byte)RoadClass.Primary) { majDist[i] = 0; mq.Enqueue(i); }
                while (mq.Count > 0)
                {
                    int cur = mq.Dequeue(); int nd = majDist[cur] + 1; int x = cur % w, y = cur / w;
                    int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                    for (int k = 0; k < 4; k++) { int n2 = nb[k]; if (n2 < 0 || majDist[n2] >= 0) continue; majDist[n2] = nd; mq.Enqueue(n2); }
                }
            }
            var pubCenters = new List<int>();
            if (plan.Zones != null) foreach (var z in plan.Zones) if ((z.Type == LandUse.Public || z.Type == LandUse.Commercial) && z.SeedX >= 0 && z.SeedY >= 0) pubCenters.Add(z.SeedY * w + z.SeedX);

            // ---- 2.4 + 2.5 + 2.6 地块数据 / 用途 / 价值 ----
            if (progress != null) progress(0.55f, "地块细分与用途分配");
            int mainIdx = 0;
            if (plan.CenterWeight != null && plan.CenterWeight.Count > 0)
                for (int k = 1; k < plan.CenterWeight.Count; k++) if (plan.CenterWeight[k] > plan.CenterWeight[mainIdx]) mainIdx = k;
            int mainCX = plan.CenterX.Count > mainIdx ? plan.CenterX[mainIdx] : w / 2;
            int mainCY = plan.CenterY.Count > mainIdx ? plan.CenterY[mainIdx] : h / 2;

            int parcelCount = parcelCellGroups.Count;
            var centroids = new float[parcelCount * 2];
            var proxComm = new float[parcelCount]; var proxRes = new float[parcelCount]; var proxInd = new float[parcelCount]; var proxPub = new float[parcelCount];
            var waterNear = new float[parcelCount]; var greenNear = new float[parcelCount]; var slopeArr = new float[parcelCount]; var accessArr = new float[parcelCount];
            for (int pi = 0; pi < parcelCount; pi++)
            {
                var cells = parcelCellGroups[pi];
                int n = cells.Count;
                int bidx = blockOfGroup[pi]; var bd = result.Blocks[bidx];
                var luCnt = new int[9];
                for (int k = 0; k < n; k++) { byte lu = plan.LandUse[cells[k]]; luCnt[lu]++; }
                byte region = (byte)LandUse.Residential; int bestLuN = -1;
                for (int lu = 1; lu <= 7; lu++) if (luCnt[lu] > bestLuN) { bestLuN = luCnt[lu]; region = (byte)lu; }
                for (int k = 0; k < n; k++) inSet[cells[k]] = true;
                var poly = TraceOuterBoundary(cells, w, h, inSet);
                for (int k = 0; k < n; k++) inSet[cells[k]] = false;
                float areaM2 = n * CellAreaM2;
                float slopeSum2 = 0f; int heightMax = 0; float farSum = 0f;
                int frontageSegs = 0; RoadClass bestRoad = RoadClass.None;
                float sx = 0, sy = 0;
                for (int k = 0; k < n; k++)
                {
                    int c = cells[k]; int x = c % w, y = c / w; sx += x + 0.5f; sy += y + 0.5f;
                    slopeSum2 += terrain.Slope != null ? terrain.Slope[c] : 0f;
                    if (plan.HeightLimit != null && plan.HeightLimit[c] > heightMax) heightMax = plan.HeightLimit[c];
                    farSum += plan.FarTenths != null ? plan.FarTenths[c] / 10f : 0f;
                    int[] nb = { x > 0 ? c - 1 : -1, x < w - 1 ? c + 1 : -1, y > 0 ? c - w : -1, y < h - 1 ? c + w : -1 };
                    for (int kk = 0; kk < 4; kk++)
                    {
                        int n2 = nb[kk]; if (n2 < 0) continue;
                        if (roads.RoadMask[n2] != 0)
                        {
                            frontageSegs++;
                            RoadClass rc = (RoadClass)roads.RoadMask[n2];
                            if (bestRoad == RoadClass.None || (int)rc < (int)bestRoad) bestRoad = rc;
                        }
                    }
                }
                float cx = sx / n, cy = sy / n; centroids[pi * 2] = cx; centroids[pi * 2 + 1] = cy;
                float slopeAvg = slopeSum2 / n; slopeArr[pi] = slopeAvg;
                float frontage = frontageSegs * CellM;
                bool accessible = frontageSegs > 0;
                float perimeter = PolyPerimeter(poly);
                var pd = new ParcelData
                {
                    Id = MakeStableId(seed, bd.Id, pi), BlockId = bd.Id, RegionUse = region, Boundary = poly,
                    AreaM2 = areaM2, PerimeterM2 = perimeter, FrontageM = frontage, Accessible = accessible,
                    AccessRoad = bestRoad, Slope = slopeAvg, Far = farSum / n, HeightLimit = heightMax,
                    BuildableAreaM2 = areaM2 * Math.Max(0.2f, Math.Min(1f, 1f - slopeAvg * 1.8f))
                };
                // 周边环境 / 功能统计（半径 14 格 ≈ 140m，距离衰减）
                int R = 14; int x0 = Math.Max(0, (int)cx - R), x1 = Math.Min(w - 1, (int)cx + R), y0 = Math.Max(0, (int)cy - R), y1 = Math.Min(h - 1, (int)cy + R);
                float cm = 0, rm = 0, im = 0, pm = 0, wm = 0, gm = 0, cnt = 0;
                for (int yy = y0; yy <= y1; yy++)
                for (int xx = x0; xx <= x1; xx++)
                {
                    float dx = xx - cx, dy = yy - cy; float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    if (d > R) continue;
                    float wgt = 1f - d / R; cnt++;
                    int c = yy * w + xx; byte lu = plan.LandUse[c];
                    if (lu == (byte)LandUse.Commercial) cm += wgt;
                    else if (lu == (byte)LandUse.Residential) rm += wgt;
                    else if (lu == (byte)LandUse.Industrial) im += wgt;
                    else if (lu == (byte)LandUse.Public) pm += wgt;
                    byte wk = terrain.WaterKind != null ? terrain.WaterKind[c] : (byte)0;
                    if (wk == 1 || wk == 2 || wk == 3 || wk == 4) wm += wgt;
                    if (terrain.Biomes != null && (terrain.Biomes[c] == (byte)BiomeType.Forest || terrain.Biomes[c] == (byte)BiomeType.Wetland || terrain.Biomes[c] == (byte)BiomeType.Grassland)) gm += wgt;
                }
                float inv = cnt > 0 ? 1f / cnt : 1f;
                proxComm[pi] = cm * inv; proxRes[pi] = rm * inv; proxInd[pi] = im * inv; proxPub[pi] = pm * inv;
                waterNear[pi] = wm * inv; greenNear[pi] = gm * inv;
                float dMain = (float)Math.Sqrt((cx - mainCX) * (cx - mainCX) + (cy - mainCY) * (cy - mainCY));
                pd.AccessDistanceM = dMain * CellM;
                { int cc0 = Math.Min(total - 1, (int)cy * w + (int)cx); pd.AccessMajorRoadM = majDist[cc0] >= 0 ? majDist[cc0] * CellM : 99999f; }
                float nearPub = 99999f;
                for (int pq = 0; pq < pubCenters.Count; pq++) { int pc = pubCenters[pq]; float dx = pc % w - cx, dy = pc / w - cy; float dd = (float)Math.Sqrt(dx * dx + dy * dy); if (dd < nearPub) nearPub = dd; }
                pd.NearPublicM = nearPub < 90000f ? nearPub * CellM : 99999f;
                accessArr[pi] = Math.Min(1f, (float)Math.Exp(-dMain / 70f) * 0.75f + (bestRoad == RoadClass.Highway ? 0.25f : bestRoad == RoadClass.Primary ? 0.18f : bestRoad == RoadClass.Local ? 0.10f : 0f));
                result.Parcels.Add(pd);
            }

            // 2.5 用途分配
            if (progress != null) progress(0.75f, "地块用途分配（未开发 ≥ 40%）");
            for (int pi = 0; pi < parcelCount; pi++)
            {
                var pd = result.Parcels[pi];
                uint hsh = Hash01(seed, pd.Id, pi);
                int r100 = (int)(hsh % 100);
                ParcelUse use;
                switch (pd.RegionUse)
                {
                    case (byte)LandUse.Undeveloped: use = (r100 < 40 && pd.AreaM2 >= 1500f) ? ParcelUse.Agricultural : ParcelUse.Undeveloped; break;
                    case (byte)LandUse.OldTown: use = r100 < 50 ? ParcelUse.Residential : r100 < 72 ? ParcelUse.Commercial : r100 < 82 ? ParcelUse.Public : r100 < 92 ? ParcelUse.Residential : ParcelUse.Green; break;
                    case (byte)LandUse.Commercial: use = r100 < 55 ? ParcelUse.Commercial : r100 < 86 ? ParcelUse.Office : r100 < 94 ? ParcelUse.Public : ParcelUse.Green; break;
                    case (byte)LandUse.Industrial: use = r100 < 88 ? ParcelUse.Industrial : r100 < 94 ? ParcelUse.Commercial : ParcelUse.Green; break;
                    case (byte)LandUse.Public: use = r100 < 85 ? ParcelUse.Public : ParcelUse.Green; break;
                    default: use = r100 < 90 ? ParcelUse.Residential : r100 < 95 ? ParcelUse.Public : ParcelUse.Green; break;
                }
                // 区位修正：靠近中心 / 商业 / 交通好的地块提升商业办公；靠近工业提升工业；环境好提升住宅
                if (pd.AccessDistanceM < 1500f && r100 >= 30 && r100 < 75 && (use == ParcelUse.Residential || use == ParcelUse.Public))
                    use = (proxComm[pi] > 0.08f || accessArr[pi] > 0.55f) ? (r100 < 55 ? ParcelUse.Commercial : ParcelUse.Office) : use;
                if (proxInd[pi] > 0.25f && r100 < 60 && (use == ParcelUse.Residential || use == ParcelUse.Commercial)) use = ParcelUse.Industrial;
                if (waterNear[pi] + greenNear[pi] > 0.25f && r100 >= 85 && use != ParcelUse.Undeveloped) use = ParcelUse.Green;
                // 没有临街出入口的地块不作为普通可开发用地
                if (!pd.Accessible && (use == ParcelUse.Residential || use == ParcelUse.Commercial || use == ParcelUse.Office || use == ParcelUse.Industrial || use == ParcelUse.Public))
                    use = pd.AreaM2 > 800f ? ParcelUse.Undeveloped : ParcelUse.Green;
                pd.Use = use;
            }
            // 未开发土地比例约束：不少于 40% 的面积保持未开发状态
            float totalAreaAll = 0f, undevArea = 0f;
            for (int pi = 0; pi < parcelCount; pi++) { totalAreaAll += result.Parcels[pi].AreaM2; if (result.Parcels[pi].Use == ParcelUse.Undeveloped) undevArea += result.Parcels[pi].AreaM2; }
            if (totalAreaAll > 0f && undevArea / totalAreaAll < 0.40f)
            {
                var cand = new List<int>();
                for (int pi = 0; pi < parcelCount; pi++)
                {
                    var pd = result.Parcels[pi];
                    if (pd.Use == ParcelUse.Undeveloped || pd.Use == ParcelUse.Public) continue;
                    cand.Add(pi);
                }
                cand.Sort((a, b) =>
                {
                    float sa = accessArr[a] + proxComm[a] * 1.5f + proxRes[a];
                    float sb = accessArr[b] + proxComm[b] * 1.5f + proxRes[b];
                    return sa.CompareTo(sb); // 先保留区位好 / 商业价值高的地块，优先把边缘低价值地块设为未开发
                });
                for (int ci = 0; ci < cand.Count && undevArea / totalAreaAll < 0.40f; ci++)
                {
                    int pi = cand[ci]; if (result.Parcels[pi].Use == ParcelUse.Undeveloped) continue;
                    result.Parcels[pi].Use = ParcelUse.Undeveloped; undevArea += result.Parcels[pi].AreaM2;
                }
            }
            result.TotalParcelAreaM2 = totalAreaAll; result.UndevelopedAreaM2 = undevArea; result.UndevelopedRatio = totalAreaAll > 0 ? undevArea / totalAreaAll : 0f;

            // 2.6 多因素土地价值
            if (progress != null) progress(0.9f, "土地价值计算");
            double sumValuePerM2 = 0; double totalVal = 0; int valN = 0;
            for (int pi = 0; pi < parcelCount; pi++)
            {
                var pd = result.Parcels[pi];
                float slopeN = Math.Min(1f, pd.Slope / 0.25f);
                float shapeN = 1f / (1f + Math.Max(0f, PolyAspect(pd.Boundary, out float mw2) - 1.2f) * 0.5f);
                float sizeN = Math.Min(1f, pd.AreaM2 / 1500f);
                float frontN = Math.Min(1f, pd.FrontageM / 40f);
                float majorProx = (float)Math.Exp(-pd.AccessMajorRoadM / 700f);
                float pubProx = pd.NearPublicM < 90000f ? (float)Math.Exp(-pd.NearPublicM / 800f) : 0f;
                float accessScore = Math.Max(0f, Math.Min(1f, accessArr[pi] * 0.55f + majorProx * 0.30f + frontN * 0.15f));
                float envScore = Math.Max(0f, Math.Min(1f, waterNear[pi] * 0.9f + greenNear[pi] * 0.5f - proxInd[pi] * 0.5f + 0.15f - slopeN * 0.15f));
                float surround = Math.Max(0f, Math.Min(1f, proxRes[pi] * 0.65f + proxComm[pi] * 1.1f + proxPub[pi] * 0.9f + pubProx * 0.35f));
                float selfScore = Math.Max(0f, Math.Min(1f, shapeN * 0.35f + sizeN * 0.25f + frontN * 0.25f + (pd.Accessible ? 0.15f : 0f) - slopeN * 0.35f));
                pd.AccessScore = accessScore; pd.EnvScore = envScore; pd.SurroundScore = surround; pd.SelfScore = selfScore;
                float score = 100f * Math.Max(0f, Math.Min(1f, accessScore * 0.30f + envScore * 0.20f + surround * 0.20f + selfScore * 0.30f));
                float useFactor = pd.Use == ParcelUse.Commercial ? 1.8f : pd.Use == ParcelUse.Office ? 1.7f : pd.Use == ParcelUse.Residential ? 1.0f : pd.Use == ParcelUse.Industrial ? 0.55f : pd.Use == ParcelUse.Public ? 0.6f : pd.Use == ParcelUse.Green ? 0.15f : pd.Use == ParcelUse.Agricultural ? 0.12f : 0.25f;
                float vpm = 1500f * (0.40f + score / 100f * 0.80f) * useFactor;
                pd.ValueScore = score; pd.ValuePerM2 = vpm; pd.TotalValue = vpm * pd.BuildableAreaM2;
                sumValuePerM2 += vpm; totalVal += pd.TotalValue; valN++;
                result.UseCount[(int)pd.Use]++; result.UseAreaM2[(int)pd.Use] += pd.AreaM2;
                if (pd.Accessible) result.AccessibleParcels++; else result.InaccessibleParcels++;
            }
            result.AvgValuePerM2 = valN > 0 ? (float)(sumValuePerM2 / valN) : 0f;
            result.TotalLandValue = (float)totalVal;
            if (progress != null) progress(1.0f, "完成");
            return result;
        }

        private static bool forbidCell(ProceduralTerrain terrain, CityPlan plan, int i)
        {
            byte wk = terrain.WaterKind != null ? terrain.WaterKind[i] : (byte)0;
            if (wk == 1 || wk == 2 || wk == 4) return true; // 海洋 / 湖泊 / 内陆封闭水体
            byte lu = plan.LandUse[i];
            if (lu == (byte)LandUse.None || lu == (byte)LandUse.Ecological) return true;
            return false;
        }

        private static long MakeStableId(int seed, int blockId, int parcelIndex)
        {
            return (((long)(seed & 0xFFFFF)) << 40) | (((long)(blockId & 0xFFFF)) << 20) | (long)(parcelIndex & 0xFFFFF);
        }

        private static uint Hash01(int seed, long id, int idx)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u ^ (uint)(id & 0xFFFFFFFFu) * 2246822519u ^ (uint)(id >> 32) * 3266489917u ^ (uint)idx * 668265263u;
                h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
                return h;
            }
        }

        // 沿街区道路边界 / 长轴方向递归切割；每次切割后检查两侧 4 连通，保证地块来自同一街区连续区域
        private static int DeterminePreferAxis(List<int> cells, int w, int h, byte[] roadMask)
        {
            int topBot = 0, leftRight = 0;
            for (int k = 0; k < cells.Count; k++)
            {
                int c = cells[k], x = c % w, y = c / w;
                if (y > 0 && roadMask[c - w] != 0) topBot++;
                if (y < h - 1 && roadMask[c + w] != 0) topBot++;
                if (x > 0 && roadMask[c - 1] != 0) leftRight++;
                if (x < w - 1 && roadMask[c + 1] != 0) leftRight++;
            }
            if (topBot == 0 && leftRight == 0) return 0;
            return topBot >= leftRight ? 1 : 2; // 1 = 竖向切（x 坐标分区，保留上下临街），2 = 横向切
        }

        // 带地图宽度的真实递归切割（按临街方向优先切分；切割后两侧都必须 4 连通；可收集次级道路切割线）
        private static void SplitRecursiveDims(List<int> cells, int w, float target, int minCells, int maxParcel, int depth, List<List<int>> groups,
            int[] stamp, ref int tick, List<int> queue, int preferAxis = 0, List<float[]> cuts = null)
        {
            int n = cells.Count;
            if (n <= maxParcel || depth >= 8) { groups.Add(cells); return; }
            int xmin = int.MaxValue, xmax = int.MinValue, ymin = int.MaxValue, ymax = int.MinValue;
            for (int k = 0; k < n; k++) { int c = cells[k], x = c % w, y = c / w; if (x < xmin) xmin = x; if (x > xmax) xmax = x; if (y < ymin) ymin = y; if (y > ymax) ymax = y; }
            bool alongX = (xmax - xmin) >= (ymax - ymin);
            bool firstUseX = preferAxis == 1 ? true : preferAxis == 2 ? false : alongX;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool useX = attempt == 0 ? firstUseX : !firstUseX;
                int span = useX ? (xmax - xmin) : (ymax - ymin);
                if (span < 2) continue;
                var sorted = new List<int>(cells);
                sorted.Sort((a, b) => { int ca = useX ? a % w : a / w, cb = useX ? b % w : b / w; return ca != cb ? ca.CompareTo(cb) : a.CompareTo(b); });
                float frac = Math.Max(0.30f, Math.Min(0.70f, target / n));
                int cutIdx = Math.Max(1, Math.Min(n - 1, (int)(n * frac)));
                int cutCoord = useX ? sorted[cutIdx] % w : sorted[cutIdx] / w;
                var left = new List<int>(); var right = new List<int>();
                for (int k = 0; k < n; k++) { int c = sorted[k]; int cc = useX ? c % w : c / w; if (cc < cutCoord) left.Add(c); else right.Add(c); }
                if (left.Count < minCells || right.Count < minCells) continue;
                if (!IsConnected(left, w, stamp, ref tick, queue) || !IsConnected(right, w, stamp, ref tick, queue)) continue;
                if (cuts != null)
                {
                    if (useX) cuts.Add(new float[] { 1f, cutCoord, ymin, ymax });
                    else cuts.Add(new float[] { 2f, cutCoord, xmin, xmax });
                }
                SplitRecursiveDims(left, w, target, minCells, maxParcel, depth + 1, groups, stamp, ref tick, queue, preferAxis, cuts);
                SplitRecursiveDims(right, w, target, minCells, maxParcel, depth + 1, groups, stamp, ref tick, queue, preferAxis, cuts);
                return;
            }
            groups.Add(cells);
        }

        private static bool IsConnected(List<int> cells, int w, int[] stamp, ref int tick, List<int> queue)
        {
            if (cells.Count <= 1) return true;
            tick++; int t = tick;
            for (int k = 0; k < cells.Count; k++) stamp[cells[k]] = t;
            queue.Clear(); queue.Add(cells[0]); int head = 0, reached = 1;
            // 仅用 stamp 标记成员；访问用负号区分
            stamp[cells[0]] = -t;
            while (head < queue.Count)
            {
                int cur = queue[head++]; int x = cur % w, y = cur / w;
                int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, (cur + w < stamp.Length) ? cur + w : -1 };
                for (int k = 0; k < 4; k++)
                {
                    int n2 = nb[k]; if (n2 < 0 || stamp[n2] != t) continue;
                    stamp[n2] = -t; queue.Add(n2); reached++;
                }
            }
            return reached == cells.Count;
        }

        private static bool PolygonSelfIntersectsOrDuplicate(List<GeoPoint> p, out bool duplicate, out bool selfIntersect)
        {
            duplicate = false; selfIntersect = false;
            int n = p != null ? p.Count : 0; if (n < 3) { duplicate = true; return true; }
            for (int i = 0; i < n; i++)
            {
                var a = p[i]; var b = p[(i + 1) % n];
                if (Math.Abs(a.X - b.X) < 1e-4f && Math.Abs(a.Y - b.Y) < 1e-4f) { duplicate = true; return true; }
            }
            var seen = new HashSet<long>();
            for (int i = 0; i < n; i++) { long k = ((long)Math.Round(p[i].X * 10)) * 1000000L + (long)Math.Round(p[i].Y * 10); if (!seen.Add(k)) { duplicate = true; return true; } }
            if (n > 120) return false; // 超大轮廓跳过 O(n²) 相交检测（格子边界追踪构造保证不自交），仅查重复顶点
            for (int i = 0; i < n; i++)
            {
                var a = p[i]; var b = p[(i + 1) % n];
                for (int j = i + 2; j < n; j++)
                {
                    if (i == 0 && j == n - 1) continue;
                    var c = p[j]; var d = p[(j + 1) % n];
                    if (SegmentsIntersect(a, b, c, d)) { selfIntersect = true; return true; }
                }
            }
            return false;
        }
        private static bool SegmentsIntersect(GeoPoint a, GeoPoint b, GeoPoint c, GeoPoint d)
        {
            float d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
            return ((d1 > 1e-4f && d2 < -1e-4f) || (d1 < -1e-4f && d2 > 1e-4f)) && ((d3 > 1e-4f && d4 < -1e-4f) || (d3 < -1e-4f && d4 > 1e-4f));
        }
        private static float Cross(GeoPoint a, GeoPoint b, GeoPoint c) { return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X); }

        private static float PolyPerimeter(List<GeoPoint> p)
        {
            if (p == null || p.Count < 2) return 0f; float s = 0f;
            for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; float dx = b.X - a.X, dy = b.Y - a.Y; s += (float)Math.Sqrt(dx * dx + dy * dy); }
            return s;
        }
        private static GeoPoint PolyCentroid(List<GeoPoint> p)
        {
            if (p == null || p.Count == 0) return new GeoPoint(0, 0);
            double a = 0, cx = 0, cy = 0;
            for (int i = 0; i < p.Count; i++) { var q = p[i]; var r = p[(i + 1) % p.Count]; double cr = (double)q.X * r.Y - (double)r.X * q.Y; a += cr; cx += (q.X + r.X) * cr; cy += (q.Y + r.Y) * cr; }
            if (Math.Abs(a) < 1e-6) { double sx = 0, sy = 0; foreach (var q in p) { sx += q.X; sy += q.Y; } return new GeoPoint((float)(sx / p.Count), (float)(sy / p.Count)); }
            return new GeoPoint((float)(cx / (3 * a)), (float)(cy / (3 * a)));
        }
        private static float PolyAspect(List<GeoPoint> p, out float minWidth)
        {
            minWidth = 0f; if (p == null || p.Count < 3) return 1f;
            float xmin = float.MaxValue, xmax = float.MinValue, ymin = float.MaxValue, ymax = float.MinValue;
            for (int i = 0; i < p.Count; i++) { var q = p[i]; if (q.X < xmin) xmin = q.X; if (q.X > xmax) xmax = q.X; if (q.Y < ymin) ymin = q.Y; if (q.Y > ymax) ymax = q.Y; }
            float ww = Math.Max(1f, xmax - xmin), hh = Math.Max(1f, ymax - ymin);
            minWidth = Math.Min(ww, hh);
            return Math.Max(ww, hh) / Math.Min(ww, hh);
        }

        // 将没有临街出入口的地块并入相邻（优先有临街）地块，保证绝大多数地块可经道路进入
        private static void MergeInaccessibleGroups(List<List<int>> groups, int[] comp, int cid, byte[] roadMask, int w, int h, int[] owner)
        {
            for (int gi = 0; gi < groups.Count; gi++) for (int q = 0; q < groups[gi].Count; q++) owner[groups[gi][q]] = gi;
            Func<List<int>, bool> hasFront = (g) =>
            {
                for (int q = 0; q < g.Count; q++)
                {
                    int c = g[q], x = c % w, y = c / w;
                    if (x > 0 && roadMask[c - 1] != 0) return true;
                    if (x < w - 1 && roadMask[c + 1] != 0) return true;
                    if (y > 0 && roadMask[c - w] != 0) return true;
                    if (y < h - 1 && roadMask[c + w] != 0) return true;
                }
                return false;
            };
            for (int pass = 0; pass < 12; pass++)
            {
                bool changed = false;
                for (int gi = 0; gi < groups.Count; gi++)
                {
                    var g = groups[gi]; if (g.Count == 0) continue;
                    bool hasFrontG = hasFront(g);
                    float ggAspect = 1f;
                    if (hasFrontG && g.Count > 3)
                    {
                        int xmn = int.MaxValue, xmx = int.MinValue, ymn = int.MaxValue, ymx = int.MinValue;
                        for (int q = 0; q < g.Count; q++) { int cx0 = g[q] % w, cy0 = g[q] / w; if (cx0 < xmn) xmn = cx0; if (cx0 > xmx) xmx = cx0; if (cy0 < ymn) ymn = cy0; if (cy0 > ymx) ymx = cy0; }
                        float ww = xmx - xmn + 1, hh = ymx - ymn + 1;
                        ggAspect = Math.Max(ww, hh) / Math.Max(1f, Math.Min(ww, hh));
                    }
                    if (hasFrontG && ggAspect <= 7f) continue; // 既有临街又不过于狭长 → 保留独立地块
                    int bestNb = -1; bool bestFront = false; int bestSize = -1;
                    for (int q = 0; q < g.Count; q++)
                    {
                        int c = g[q], x = c % w, y = c / w;
                        int[] nb = { x > 0 ? c - 1 : -1, x < w - 1 ? c + 1 : -1, y > 0 ? c - w : -1, y < h - 1 ? c + w : -1 };
                        for (int k = 0; k < 4; k++)
                        {
                            int n2 = nb[k]; if (n2 < 0 || comp[n2] != cid) continue;
                            int oi = owner[n2]; if (oi < 0 || oi == gi) continue;
                            bool fr = hasFront(groups[oi]); int sz = groups[oi].Count;
                            if (bestNb < 0 || (fr && !bestFront) || (fr == bestFront && sz > bestSize)) { bestNb = oi; bestFront = fr; bestSize = sz; }
                        }
                    }
                    if (bestNb < 0) continue;
                    var target = groups[bestNb];
                    for (int q = 0; q < g.Count; q++) { target.Add(g[q]); owner[g[q]] = bestNb; }
                    g.Clear(); changed = true;
                }
                if (!changed) break;
            }
            groups.RemoveAll(g => g.Count == 0);
            for (int gi = 0; gi < groups.Count; gi++) for (int q = 0; q < groups[gi].Count; q++) owner[groups[gi][q]] = -1;
        }

        // 由格子集合提取外边界环（沿边界半边顺序行走；若出现多个环取面积最大的外环），坐标转换为米
        private static List<GeoPoint> TraceOuterBoundary(List<int> cells, int w, int h, bool[] inSet)
        {
            var next = new Dictionary<int, int>(cells.Count);
            int cw = w + 1;
            Action<int, int> addEdge = (a, b) => { if (!next.ContainsKey(a)) next[a] = b; else next[a] = b; };
            for (int k = 0; k < cells.Count; k++)
            {
                int c = cells[k], x = c % w, y = c / w;
                int tl = y * cw + x, tr = y * cw + x + 1, br = (y + 1) * cw + x + 1, bl = (y + 1) * cw + x;
                if (y == 0 || !inSet[c - w]) addEdge(tl, tr);
                if (x == w - 1 || !inSet[c + 1]) addEdge(tr, br);
                if (y == h - 1 || !inSet[c + w]) addEdge(br, bl);
                if (x == 0 || !inSet[c - 1]) addEdge(bl, tl);
            }
            var visited = new HashSet<int>(); List<GeoPoint> best = null; double bestArea = 0;
            foreach (int start in new List<int>(next.Keys))
            {
                if (visited.Contains(start)) continue;
                var loop = new List<GeoPoint>(); int cur = start; int guard = 0;
                while (guard++ < next.Count + 4)
                {
                    if (!visited.Add(cur)) break;
                    int x = cur % cw, y = cur / cw; loop.Add(new GeoPoint(x * CellM, y * CellM));
                    int nxt; if (!next.TryGetValue(cur, out nxt)) break;
                    cur = nxt; if (cur == start) break;
                }
                if (loop.Count < 3) continue;
                double area = 0; for (int i = 0; i < loop.Count; i++) { var a = loop[i]; var b = loop[(i + 1) % loop.Count]; area += (double)a.X * b.Y - (double)b.X * a.Y; }
                area = Math.Abs(area) * 0.5;
                if (area > bestArea) { bestArea = area; best = loop; }
            }
            if (best == null) return new List<GeoPoint>();
            // 去掉共线点
            var simp = new List<GeoPoint>(best.Count);
            for (int i = 0; i < best.Count; i++)
            {
                var a = best[(i - 1 + best.Count) % best.Count]; var b = best[i]; var c = best[(i + 1) % best.Count];
                float cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (Math.Abs(cross) > 1e-3f) simp.Add(b);
            }
            return simp.Count >= 3 ? simp : best;
        }
    }
}
