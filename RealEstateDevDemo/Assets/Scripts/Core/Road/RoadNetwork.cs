using System;
using System.Collections.Generic;
using System.IO;

namespace RealEstateDemo.Core
{
    // 道路等级（三级配色方案）：一级 高速/快速路 #E05252；二级 主干道/次干道 #F0A43A；三级 街区支路 #D5D9DE
    public enum RoadClass : byte { None = 0, Highway = 1, Primary = 2, Local = 3 }
    // 道路骨架类型：放射快速路（自中心向外，无环线）/ 网格型 / 带状型 / 有机型
    public enum RoadSkeleton : byte { None = 0, RadialRing = 1, Grid = 2, Ribbon = 3, Organic = 4 }

    // 统一 Road Graph 数据结构：节点（端点 / 转折 / 交叉口）+ 边（路段，含中心线控制点、宽度、等级、功能、区域）
    public enum RoadNodeType : byte { End = 0, Bend = 1, Junction = 2, Isolated = 3, DeadEnd = 4 }
    public enum RoadFunction : byte { None = 255, GridPrimary = 0, GridLocal = 1, OrganicMain = 2, OrganicLocal = 3, RadialRing = 4, Waterfront = 5, Connector = 6, GravityLink = 7, MstLink = 8 }
    public struct RoadPoint { public float X, Y; public RoadPoint(float x, float y) { X = x; Y = y; } }
    public class RoadNode
    {
        public int Id;
        public float X, Y;             // 网格坐标
        public float WorldX, WorldY;   // 世界坐标（按 1 格 = 10m 换算，供模型 / Mesh 生成使用）
        public int Degree;             // 连接道路数量
        public RoadNodeType Type;      // 节点类型：端点 / 转折 / 交叉口 / 孤立 / 尽端
        public byte Region;            // 所属城市区域（CityPlan LandUse 枚举）
        public bool Intersection;
        public float Centrality;       // 第四阶段：节点中心性（采样 betweenness，归一化）
    }
    public class RoadSegment
    {
        public int A, B;
        public RoadClass Class;
        public RoadSkeleton Skeleton;
        public RoadFunction Function;  // 道路功能类型：网格主/支、有机主/支、放射快速路、滨水、连通修复、引力连接、MST
        public byte Region;            // 所属城市区域（起点格 LandUse）
        public float Length;           // 长度（格；1 格 = 10m）
        public float Width;            // 推荐道路宽度（米，按等级：一级 30m / 二级 20m / 三级 10m）
        public List<RoadPoint> Centerline = new List<RoadPoint>(); // 道路中心线控制点（格坐标，供样条平滑与 Mesh 生成）
        public bool Bridge;
        public int PolyIndex;  // 所属折线（用于拥堵后升级道路等级）
        public float Flow;     // 第四阶段：交通流量模拟结果（区域 → 主中心的出行分配）
        public bool Congested; // 流量超过该等级通行能力
    }

    public class RoadGenParams
    {
        // 一级 / 二级道路（只由密度参数控制，不参与面积占比）
        public float GridSpacing = 0.16f;      // 二级网格（主干道 / 次干道）间距（× unit，unit = sqrt(可建设用地数)）
        public float GridRotation = -1f;       // 二级网格旋转角（弧度；<0 = 随机）
        public float RingRadius1 = 0.20f;      // 放射起点半径（× unit，距主中心）
        public float RingRadius2 = 0.34f;      // 放射覆盖半径（× unit）
        public int RadialCount = 7;            // 放射主干道条数（密度参数）
        public bool UseRadialRing = true, UseGrid = true, UseRibbon = true, UseOrganic = true;
        // 三级支路：网格型支路片区 / 有机型街巷片区的面积占比（占已开发城市用地的面积比例，自动归一化）
        public float GridRatio = 0.5f, OrganicRatio = 0.5f;
        public float LocalGridSpacing = 0.025f; // 三级网格支路间距（× unit，密度参数：越小越密）
        public float OrganicDensity = 0.6f;     // 有机街巷密度（覆盖率系数：默认 0.6 → 约 12% 的有机片区面积是街巷）
        public float BridgeCost = 2.5f;        // 过河（桥梁）通行成本（每格；跨河时整段累计）
        public float SlopePenalty = 14f;       // 坡度惩罚（× 坡度）
        public float EcoCost = 14f;            // 穿越生态保护区的成本
        public RoadGenParams Clone() { return (RoadGenParams)MemberwiseClone(); }
    }

    public class RoadNetwork
    {
        public int Width, Height, Seed;
        public RoadGenParams Params;
        public byte[] RoadMask;      // 每格道路等级（RoadClass，0 = 无路）
        public byte[] Skeleton;      // 每格道路骨架（RoadSkeleton；0 = 无路）
        public byte[] Bridge;        // 每格是否为桥（1 = 河流上的桥）
        public List<RoadNode> Nodes = new List<RoadNode>();
        public List<RoadSegment> Segments = new List<RoadSegment>();
        // 统计（生成时写入）
        public int RoadCells, BridgeCells, IntersectionCount, SegmentCount;
        public int[] ClassCells = new int[5];
        public int[] SkeletonCells = new int[5];
        // 三级支路片区面积统计（已开发城市用地 = 老城/住宅/商业/工业/公共设施）
        public int UrbanCells, GridZoneCells, OrganicZoneCells;
        // 第四阶段：路网优化与评估指标
        public int ComponentCount, IsolatedComponents, MstConnectors, GravityConnectors, ConnectorRoads, ClassUpgrades, CongestedSegments, RemovedIsolatedCells;
        // 道路网络优化 / 街区尺度指标
        public int DupRemoved, DensityPruned, BlockCount, SmallBlocks, LargeBlocks;
        public float AvgBlockAreaM2;
        public float[] RegionRoadRatio = new float[9];   // 各城市区域实际道路覆盖率（道路格 / 区域可建设格）
        public float[] RegionTargetRatio = new float[9]; // 各城市区域道路密度目标
        public byte[] DensityTargetMap = new byte[0];   // 逐格道路密度目标（0~255 对应 0~100%）
        public byte[] DensityActualMap = new byte[0];   // 逐格局部实际道路密度（邻域道路占比 0~255）
        public float AvgCentrality, AvgAccessibility;
        public float[] ZoneAccessibility = new float[0]; // 每个片区到主中心的路网行程时间（按道路等级加权；-1 = 不可达）
        public float[] ZoneValueFactor = new float[0];   // 可达性反馈的土地开发价值系数（0.6~1.4，越靠近中心 / 越可达越高）
        public int CellCount { get { return Width * Height; } }

        public void RecomputeStats()
        {
            RoadCells = BridgeCells = IntersectionCount = 0;
            for (int i = 0; i < ClassCells.Length; i++) ClassCells[i] = 0;
            for (int i = 0; i < SkeletonCells.Length; i++) SkeletonCells[i] = 0;
            int total = CellCount;
            for (int i = 0; i < total; i++)
            {
                byte c = RoadMask[i]; if (c == 0) continue;
                RoadCells++; if (c < ClassCells.Length) ClassCells[c]++;
                byte s = Skeleton[i]; if (s < SkeletonCells.Length) SkeletonCells[s]++;
                if (Bridge[i] != 0) BridgeCells++;
            }
            for (int k = 0; k < Nodes.Count; k++) Nodes[k].Degree = 0;
            for (int k = 0; k < Segments.Count; k++)
            {
                if (Segments[k].A >= 0 && Segments[k].A < Nodes.Count) Nodes[Segments[k].A].Degree++;
                if (Segments[k].B >= 0 && Segments[k].B < Nodes.Count) Nodes[Segments[k].B].Degree++;
            }
            for (int k = 0; k < Nodes.Count; k++) { var nd = Nodes[k]; nd.Intersection = nd.Degree >= 3; if (nd.Degree >= 3) { IntersectionCount++; nd.Type = RoadNodeType.Junction; } else if (nd.Degree == 2) nd.Type = RoadNodeType.Bend; else if (nd.Degree == 1) nd.Type = (nd.Type == RoadNodeType.DeadEnd ? RoadNodeType.DeadEnd : RoadNodeType.End); else nd.Type = RoadNodeType.Isolated; }
            SegmentCount = Segments.Count;
        }

        private const int Magic = 0x524F4144; // ROAD
        public void Save(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var wr = new BinaryWriter(fs))
            {
                wr.Write(Magic);
                wr.Write(Width); wr.Write(Height); wr.Write(Seed);
                wr.Write(Params.GridSpacing); wr.Write(Params.GridRotation); wr.Write(Params.RingRadius1); wr.Write(Params.RingRadius2);
                wr.Write(Params.RadialCount); wr.Write(Params.OrganicDensity); wr.Write(Params.LocalGridSpacing);
                wr.Write(Params.UseRadialRing); wr.Write(Params.UseGrid); wr.Write(Params.UseRibbon); wr.Write(Params.UseOrganic);
                wr.Write(Params.BridgeCost); wr.Write(Params.SlopePenalty); wr.Write(Params.EcoCost);
                wr.Write(Params.GridRatio); wr.Write(Params.OrganicRatio);
                wr.Write(UrbanCells); wr.Write(GridZoneCells); wr.Write(OrganicZoneCells);
                wr.Write(ComponentCount); wr.Write(IsolatedComponents); wr.Write(MstConnectors); wr.Write(GravityConnectors);
                wr.Write(ConnectorRoads); wr.Write(ClassUpgrades); wr.Write(CongestedSegments); wr.Write(RemovedIsolatedCells);
                wr.Write(DupRemoved); wr.Write(DensityPruned); wr.Write(BlockCount); wr.Write(SmallBlocks); wr.Write(LargeBlocks); wr.Write(AvgBlockAreaM2);
                for (int k = 0; k < 9; k++) { wr.Write(RegionRoadRatio[k]); wr.Write(RegionTargetRatio[k]); }
                wr.Write(AvgCentrality); wr.Write(AvgAccessibility);
                wr.Write(ZoneAccessibility.Length); for (int k = 0; k < ZoneAccessibility.Length; k++) wr.Write(ZoneAccessibility[k]);
                wr.Write(ZoneValueFactor.Length); for (int k = 0; k < ZoneValueFactor.Length; k++) wr.Write(ZoneValueFactor[k]);
                int total = CellCount;
                wr.Write(RoadMask); wr.Write(Skeleton); wr.Write(Bridge);
                wr.Write(DensityTargetMap != null && DensityTargetMap.Length == total ? DensityTargetMap : new byte[total]);
                wr.Write(DensityActualMap != null && DensityActualMap.Length == total ? DensityActualMap : new byte[total]);
                wr.Write(Nodes.Count);
                for (int k = 0; k < Nodes.Count; k++) { var n = Nodes[k]; wr.Write(n.X); wr.Write(n.Y); wr.Write(n.WorldX); wr.Write(n.WorldY); wr.Write(n.Degree); wr.Write((byte)n.Type); wr.Write(n.Region); wr.Write(n.Intersection); wr.Write(n.Centrality); }
                wr.Write(Segments.Count);
                for (int k = 0; k < Segments.Count; k++)
                {
                    var s = Segments[k];
                    wr.Write(s.A); wr.Write(s.B); wr.Write((byte)s.Class); wr.Write((byte)s.Skeleton); wr.Write((byte)s.Function); wr.Write(s.Region); wr.Write(s.Length); wr.Write(s.Width); wr.Write(s.Centerline.Count); for (int q = 0; q < s.Centerline.Count; q++) { wr.Write(s.Centerline[q].X); wr.Write(s.Centerline[q].Y); }
                    wr.Write(s.Bridge); wr.Write(s.PolyIndex); wr.Write(s.Flow); wr.Write(s.Congested);
                }
            }
        }

        public static RoadNetwork Load(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (var rd = new BinaryReader(fs))
            {
                if (rd.ReadInt32() != Magic) throw new InvalidDataException("不是有效的道路网络存档");
                var r = new RoadNetwork
                {
                    Width = rd.ReadInt32(), Height = rd.ReadInt32(), Seed = rd.ReadInt32(),
                    Params = new RoadGenParams
                    {
                        GridSpacing = rd.ReadSingle(), GridRotation = rd.ReadSingle(), RingRadius1 = rd.ReadSingle(), RingRadius2 = rd.ReadSingle(),
                        RadialCount = rd.ReadInt32(), OrganicDensity = rd.ReadSingle(), LocalGridSpacing = rd.ReadSingle(),
                        UseRadialRing = rd.ReadBoolean(), UseGrid = rd.ReadBoolean(), UseRibbon = rd.ReadBoolean(), UseOrganic = rd.ReadBoolean(),
                        BridgeCost = rd.ReadSingle(), SlopePenalty = rd.ReadSingle(), EcoCost = rd.ReadSingle(),
                        GridRatio = rd.ReadSingle(), OrganicRatio = rd.ReadSingle()
                    }
                };
                r.UrbanCells = rd.ReadInt32(); r.GridZoneCells = rd.ReadInt32(); r.OrganicZoneCells = rd.ReadInt32();
                r.ComponentCount = rd.ReadInt32(); r.IsolatedComponents = rd.ReadInt32(); r.MstConnectors = rd.ReadInt32(); r.GravityConnectors = rd.ReadInt32();
                r.ConnectorRoads = rd.ReadInt32(); r.ClassUpgrades = rd.ReadInt32(); r.CongestedSegments = rd.ReadInt32(); r.RemovedIsolatedCells = rd.ReadInt32();
                r.DupRemoved = rd.ReadInt32(); r.DensityPruned = rd.ReadInt32(); r.BlockCount = rd.ReadInt32(); r.SmallBlocks = rd.ReadInt32(); r.LargeBlocks = rd.ReadInt32(); r.AvgBlockAreaM2 = rd.ReadSingle();
                for (int k = 0; k < 9; k++) { r.RegionRoadRatio[k] = rd.ReadSingle(); r.RegionTargetRatio[k] = rd.ReadSingle(); }
                r.AvgCentrality = rd.ReadSingle(); r.AvgAccessibility = rd.ReadSingle();
                int za = rd.ReadInt32(); r.ZoneAccessibility = new float[za]; for (int k = 0; k < za; k++) r.ZoneAccessibility[k] = rd.ReadSingle();
                int zv = rd.ReadInt32(); r.ZoneValueFactor = new float[zv]; for (int k = 0; k < zv; k++) r.ZoneValueFactor[k] = rd.ReadSingle();
                int total = r.CellCount;
                r.RoadMask = rd.ReadBytes(total); r.Skeleton = rd.ReadBytes(total); r.Bridge = rd.ReadBytes(total);
                r.DensityTargetMap = rd.ReadBytes(total); r.DensityActualMap = rd.ReadBytes(total);
                int nn = rd.ReadInt32(); r.Nodes.Capacity = nn;
                for (int k = 0; k < nn; k++) { float nx = rd.ReadSingle(), ny = rd.ReadSingle(), nwx = rd.ReadSingle(), nwy = rd.ReadSingle(); int ndg = rd.ReadInt32(); RoadNodeType nty = (RoadNodeType)rd.ReadByte(); byte nrg = rd.ReadByte(); bool nin = rd.ReadBoolean(); float nce = rd.ReadSingle(); r.Nodes.Add(new RoadNode { Id = k, X = nx, Y = ny, WorldX = nwx, WorldY = nwy, Degree = ndg, Type = nty, Region = nrg, Intersection = nin, Centrality = nce }); }
                int ns = rd.ReadInt32(); r.Segments.Capacity = ns;
                for (int k = 0; k < ns; k++)
                {
                    int a = rd.ReadInt32(), b = rd.ReadInt32();
                    RoadClass scl = (RoadClass)rd.ReadByte(); RoadSkeleton ssk = (RoadSkeleton)rd.ReadByte(); RoadFunction sfn = (RoadFunction)rd.ReadByte(); byte srg = rd.ReadByte(); float slen = rd.ReadSingle(); float swid = rd.ReadSingle(); int ncp = rd.ReadInt32(); var cl = new List<RoadPoint>(ncp); for (int q = 0; q < ncp; q++) { float px = rd.ReadSingle(), py = rd.ReadSingle(); cl.Add(new RoadPoint(px, py)); }
                    r.Segments.Add(new RoadSegment { A = a, B = b, Class = scl, Skeleton = ssk, Function = sfn, Region = srg, Length = slen, Width = swid, Centerline = cl, Bridge = rd.ReadBoolean(), PolyIndex = rd.ReadInt32(), Flow = rd.ReadSingle(), Congested = rd.ReadBoolean() });
                }
                r.RecomputeStats();
                return r;
            }
        }
    }

    // 第三阶段：城市交通道路网络生成器（道路成本图 + A* 寻路 + 放射快速路 / 网格 / 带状 / 有机 四种骨架混合）
    public static class RoadPlanner
    {
        private struct Rng
        {
            private uint s;
            public Rng(int seed) { s = (uint)seed; if (s == 0) s = 0x9E3779B9u; }
            public float Float() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s & 0xFFFFFFu) / 16777215f; }
            public int Range(int a, int b) { return a + (int)(Float() * (b - a)); }
        }

        private class Poly
        {
            public List<int> Cells = new List<int>();
            public RoadClass Class;
            public RoadSkeleton Skeleton;
            public RoadFunction Function = RoadFunction.None;
        }

        private class FHeap
        {
            private int[] cell = new int[512]; private float[] key = new float[512]; public int Count;
            public void Push(float k, int c)
            {
                if (Count >= cell.Length) { int nl = cell.Length * 2; Array.Resize(ref cell, nl); Array.Resize(ref key, nl); }
                int i = Count++; cell[i] = c; key[i] = k;
                while (i > 0) { int p = (i - 1) >> 1; if (key[p] <= key[i]) break; int tc = cell[p]; cell[p] = cell[i]; cell[i] = tc; float tk = key[p]; key[p] = key[i]; key[i] = tk; i = p; }
            }
            public bool Pop(out int c, out float k)
            {
                if (Count == 0) { c = -1; k = 0f; return false; }
                c = cell[0]; k = key[0]; Count--;
                if (Count > 0)
                {
                    cell[0] = cell[Count]; key[0] = key[Count]; int i = 0;
                    while (true)
                    {
                        int l = i * 2 + 1, r = l + 1, m = i;
                        if (l < Count && key[l] < key[m]) m = l;
                        if (r < Count && key[r] < key[m]) m = r;
                        if (m == i) break;
                        int tc = cell[m]; cell[m] = cell[i]; cell[i] = tc; float tk = key[m]; key[m] = key[i]; key[i] = tk; i = m;
                    }
                }
                return true;
            }
        }

        // A* 状态数组（按调用次数打标记，避免每次清空整张图）
        private class AStarCtx
        {
            public int total, w, h, stamp;
            public float[] g; public int[] parent; public int[] openStamp;
            public FHeap heap = new FHeap();
            public AStarCtx(int total, int w, int h) { this.total = total; this.w = w; this.h = h; g = new float[total]; parent = new int[total]; openStamp = new int[total]; }
        }

        private static List<int> AStar(AStarCtx ctx, int start, int goal, float[] cost, bool[] forbid, float[] extra)
        {
            int w = ctx.w, h = ctx.h;
            if (start < 0 || goal < 0 || start >= ctx.total || goal >= ctx.total) return null;
            if (forbid[start] || forbid[goal]) return null;
            ctx.stamp++;
            int stamp = ctx.stamp;
            var heap = ctx.heap; heap.Count = 0;
            ctx.g[start] = 0f; ctx.parent[start] = -1; ctx.openStamp[start] = stamp;
            int gx = goal % w, gy = goal / w;
            heap.Push(Heuristic(start % w, start / w, gx, gy), start);
            int guard = ctx.total * 2 + 4096;
            while (heap.Count > 0 && guard-- > 0)
            {
                int c; float f;
                if (!heap.Pop(out c, out f)) break;
                if (c == goal)
                {
                    var path = new List<int>();
                    for (int cur = goal; cur >= 0; cur = ctx.parent[cur]) { path.Add(cur); if (cur == start) break; }
                    path.Reverse();
                    return path;
                }
                float gc = ctx.g[c];
                int x = c % w, y = c / w;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int nb = ny * w + nx;
                    if (forbid[nb]) continue;
                    if (dx != 0 && dy != 0)
                    {
                        // 禁止斜穿两个障碍角
                        if (forbid[y * w + nx] && forbid[ny * w + x]) continue;
                    }
                    float step = (dx != 0 && dy != 0) ? 1.4142f : 1f;
                    float cellCost = Math.Max(0.05f, cost[nb] * 0.6f + cost[c] * 0.4f);
                    if (extra != null) cellCost += extra[nb];
                    float ng = gc + cellCost * step;
                    if (ctx.openStamp[nb] != stamp || ng < ctx.g[nb] - 1e-5f)
                    {
                        ctx.openStamp[nb] = stamp; ctx.g[nb] = ng; ctx.parent[nb] = c;
                        heap.Push(ng + Heuristic(nx, ny, gx, gy), nb);
                    }
                }
            }
            return null;
        }

        private static float Heuristic(int x, int y, int gx, int gy)
        {
            int dx = Math.Abs(x - gx), dy = Math.Abs(y - gy);
            return (dx + dy) + (1.4142f - 2f) * Math.Min(dx, dy);
        }

        // 提取掩码区域最大连通块的有序骨架线（最远点对 + BFS 父指针）
        private static List<int> LongestOrderedPath(bool[] mask, int w, int h, int minLen)
        {
            int total = w * h;
            var label = new int[total]; int bestComp = -1, bestSize = 0, cid = 0;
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
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int nb = ny * w + nx; if (!mask[nb] || label[nb] != 0) continue;
                        label[nb] = cid; stack[sp++] = nb;
                    }
                }
                if (sz > bestSize) { bestSize = sz; bestComp = cid; }
            }
            if (bestComp < 0 || bestSize < minLen) return null;
            int start = -1; for (int i = 0; i < total; i++) if (label[i] == bestComp) { start = i; break; }
            var dist = new int[total]; var parent = new int[total];
            Func<int, bool, int> bfs = (src, keepParent) =>
            {
                for (int i = 0; i < total; i++) { dist[i] = -1; parent[i] = -1; }
                var q = new Queue<int>(); dist[src] = 0; q.Enqueue(src); int far = src;
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); if (dist[cur] > dist[far]) far = cur; int x = cur % w, y = cur / w;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int nb = ny * w + nx; if (!mask[nb] || label[nb] != bestComp || dist[nb] >= 0) continue;
                        dist[nb] = dist[cur] + 1; if (keepParent) parent[nb] = cur; q.Enqueue(nb);
                    }
                }
                return far;
            };
            int a = bfs(start, false); int b = bfs(a, true);
            var path = new List<int>();
            for (int cur = b; cur >= 0; cur = parent[cur]) { path.Add(cur); if (cur == a) break; }
            path.Reverse();
            return path;
        }

        private static float FbmValue(Perlin p, float x, float y, int oct, float gain)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int i = 0; i < oct; i++) { sum += p.Noise(x, y) * amp; norm += amp; x *= 2f; y *= 2f; amp *= gain; }
            return norm > 0f ? sum / norm : 0f;
        }

        public static RoadNetwork Generate(ProceduralTerrain terrain, CityPlan plan, int seed, RoadGenParams gen = null, Action<float, string> progress = null)
        {
            if (gen == null) gen = new RoadGenParams(); else gen = gen.Clone();
            int w = terrain.Width, h = terrain.Height, total = w * h;
            var net = new RoadNetwork { Width = w, Height = h, Seed = seed, Params = gen };
            net.RoadMask = new byte[total]; net.Skeleton = new byte[total]; net.Bridge = new byte[total];
            if (plan == null) { net.RecomputeStats(); return net; }
            if (progress != null) progress(0.02f, "道路成本地图");
            var rng = new Rng(unchecked((int)(seed * 2654435761u + 97u)));
            var pNoise = new Perlin(seed * 7919 + 131);

            // ---------- 1. 道路成本地图 ----------
            int buildable = 0;
            for (int i = 0; i < total; i++) if (terrain.WaterKind[i] == 0) buildable++;
            float unit = (float)Math.Sqrt(Math.Max(64, buildable));

            var cost = new float[total];
            var forbid = new bool[total];
            for (int i = 0; i < total; i++)
            {
                byte wk = terrain.WaterKind[i];
                byte lu = plan.LandUse[i];
                if (wk == 3) { cost[i] = gen.BridgeCost; continue; }                                              // 河流：桥梁建设成本（可跨河，计入桥梁）
                if (wk == 1 || wk == 2 || wk == 4 || lu == (byte)LandUse.None) { forbid[i] = true; continue; } // 海洋 / 湖泊禁止通行
                float slope = Math.Max(0f, terrain.Slope[i]);
                if (lu == (byte)LandUse.Ecological)
                {
                    if (slope > 0.55f || (terrain.Region != null && terrain.Region[i] == 2 && terrain.Heights[i] > 0.60f)) { forbid[i] = true; continue; } // 陡峭山地禁止
                    cost[i] = gen.EcoCost * (0.6f + slope * 6f); continue;
                }
                float zoneCost;
                switch ((LandUse)lu)
                {
                    case LandUse.OldTown: zoneCost = 4.0f; break;
                    case LandUse.Commercial: zoneCost = 2.6f; break;
                    case LandUse.Public: zoneCost = 3.2f; break;
                    case LandUse.Residential: zoneCost = 2.0f; break;
                    case LandUse.Industrial: zoneCost = 1.4f; break;
                    default: zoneCost = 0.8f; break; // Undeveloped
                }
                if (plan.Status[i] == (byte)DevelopmentStatus.Renewal) zoneCost *= 0.75f;
                cost[i] = 1.0f + slope * gen.SlopePenalty + zoneCost;
            }
            var ctx = new AStarCtx(total, w, h);

            // 水体距离（到任意水域的 4 邻域距离，上限 48）
            var waterDist = new int[total];
            {
                var q = new Queue<int>();
                for (int i = 0; i < total; i++) { if (terrain.WaterKind[i] != 0) { waterDist[i] = 0; q.Enqueue(i); } else waterDist[i] = -1; }
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); int d = waterDist[cur]; if (d >= 48) continue;
                    int x = cur % w, y = cur / w;
                    if (x > 0 && waterDist[cur - 1] < 0) { waterDist[cur - 1] = d + 1; q.Enqueue(cur - 1); }
                    if (x < w - 1 && waterDist[cur + 1] < 0) { waterDist[cur + 1] = d + 1; q.Enqueue(cur + 1); }
                    if (y > 0 && waterDist[cur - w] < 0) { waterDist[cur - w] = d + 1; q.Enqueue(cur - w); }
                    if (y < h - 1 && waterDist[cur + w] < 0) { waterDist[cur + w] = d + 1; q.Enqueue(cur + w); }
                }
            }

            var polys = new List<Poly>();
            var organicMask = new bool[total];
            // 最近可通行格（在半径 r 内搜索）
            Func<int, int, int, int> nearestPassable = (cx, cy, r) =>
            {
                int bc = -1; float bd = float.MaxValue;
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int nx = cx + dx, ny = cy + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int c = ny * w + nx; if (forbid[c]) continue;
                    float d2 = dx * dx + dy * dy; if (d2 < bd) { bd = d2; bc = c; }
                }
                return bc;
            };
            int mainIdx = 0;
            if (plan.CenterWeight != null && plan.CenterWeight.Count > 0)
                for (int k = 1; k < plan.CenterWeight.Count; k++) if (plan.CenterWeight[k] > plan.CenterWeight[mainIdx]) mainIdx = k;
            int mainCX = plan.CenterX.Count > mainIdx ? plan.CenterX[mainIdx] : w / 2;
            int mainCY = plan.CenterY.Count > mainIdx ? plan.CenterY[mainIdx] : h / 2;
            int mainCell = mainCY * w + mainCX;
            if (forbid[mainCell]) mainCell = nearestPassable(mainCX, mainCY, 20);
            if (mainCell < 0) mainCell = 0;

            // ---------- 骨架构成说明 ----------
            // 一级 / 二级道路（带状滨水走廊、放射快速路、二级网格主次干道）只由各自的密度参数控制，不参与面积占比；
            // 三级支路分“网格型支路片区”和“有机型街巷片区”两种：按已开发城市用地的面积占比（GridRatio : OrganicRatio 归一化）划分，
            // 每个城市用地格只归属其中一种（互不重叠），并在各自片区内按密度参数铺满，避免出现大片没有骨架的城市土地。
            //   网格型支路片区 → LocalGridSpacing（×unit）控制正交小网格支路间距；
            //   有机型街巷片区 → OrganicDensity 控制覆盖率，按历史种子 + 方向场 + 吸引力分层生长（一级主骨架 / 二级分叉 / 街区过大处补三级），受密度图、最小间距、转角与分叉概率约束。
            var claimed = new bool[total];
            int claimedTotal = 0;
            Func<List<int>, RoadClass, RoadSkeleton, int> addPolyCnt = (cells, cls, sk) =>
            {
                if (cells == null || cells.Count < 2) return 0;
                RoadFunction fn = sk == RoadSkeleton.RadialRing ? RoadFunction.RadialRing : sk == RoadSkeleton.Ribbon ? RoadFunction.Waterfront : sk == RoadSkeleton.Organic ? (cls == RoadClass.Primary ? RoadFunction.OrganicMain : RoadFunction.OrganicLocal) : (cls == RoadClass.Local ? RoadFunction.GridLocal : RoadFunction.GridPrimary);
                polys.Add(new Poly { Cells = new List<int>(cells), Class = cls, Skeleton = sk, Function = fn });
                if (sk == RoadSkeleton.Organic)
                    for (int q = 0; q < cells.Count; q++) { int c = cells[q]; if (c >= 0 && c < total) organicMask[c] = true; }
                int nb = 0;
                for (int q = 0; q < cells.Count; q++) { int c = cells[q]; if (c >= 0 && c < total && !claimed[c] && !forbid[c]) { claimed[c] = true; nb++; } }
                claimedTotal += nb;
                return nb;
            };

            // ---------- 2. 带状型道路骨架（沿河 / 海岸 / 湖泊）—— 先生成 ----------
            if (progress != null) progress(0.14f, "带状型滨水路网");
            {
                if (gen.UseRibbon)
                {
                    var band = new bool[total];
                    for (int i = 0; i < total; i++)
                    {
                        if (forbid[i] || cost[i] > 8.5f) continue;
                        int wd = waterDist[i];
                        if (wd < 5 || wd > 20) continue;
                        byte lu = plan.LandUse[i];
                        if (lu == (byte)LandUse.Ecological || lu == (byte)LandUse.OldTown || lu == (byte)LandUse.None) continue;
                        band[i] = true;
                    }
                    int added = 0;
                    int br = 0;
                    int stepD = Math.Max(6, Math.Min(12, (int)(unit * 0.012f))); // 沿走廊每隔一段伸出一条短支路（与岸线长度成比例）
                    // 多条滨水走廊依次生成：取当前最长未被占用的岸线 / 河岸 / 湖岸带，全部生成完（不设比例，由水系长度决定）
                    for (int round = 0; round < 64; round++)
                    {
                        var corridor = LongestOrderedPath(band, w, h, 40);
                        if (corridor == null || corridor.Count < 24) break;
                        added += addPolyCnt(corridor, RoadClass.Primary, RoadSkeleton.Ribbon);
                        // 沿走廊向两侧法线方向延伸短支路（长度 4~14 格，限制在滨水带附近，保持“带状”形态）
                        for (int ip = stepD / 2; ip < corridor.Count - 2; ip += stepD)
                        {
                            int c = corridor[ip];
                            int ax = corridor[Math.Max(0, ip - 3)] % w, ay = corridor[Math.Max(0, ip - 3)] / w;
                            int bx = corridor[Math.Min(corridor.Count - 1, ip + 3)] % w, by = corridor[Math.Min(corridor.Count - 1, ip + 3)] / w;
                            float tx = bx - ax, ty = by - ay; float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                            if (tl < 1e-3f) continue;
                            tx /= tl; ty /= tl;
                            float nrmX = -ty, nrmY = tx;
                            int cx0 = c % w, cy0 = c / w;
                            for (int side = -1; side <= 1; side += 2)
                            {
                                if (rng.Float() < 0.15f) continue;
                                float len = 4f + 10f * rng.Float();
                                int gx = MathfRound(cx0 + nrmX * side * len), gy = MathfRound(cy0 + nrmY * side * len);
                                if (gx < 0 || gy < 0 || gx >= w || gy >= h) continue;
                                int goal = nearestPassable(gx, gy, 8);
                                if (goal < 0 || forbid[c] || forbid[goal]) continue;
                                var path2 = AStar(ctx, c, goal, cost, forbid, null);
                                if (path2 != null && path2.Count >= 5)
                                {
                                    added += addPolyCnt(path2, (br % 3 == 0) ? RoadClass.Primary : RoadClass.Local, RoadSkeleton.Ribbon);
                                    br++;
                                }
                            }
                        }
                        // 把本轮走廊附近 5 格内的岸线带排除，下一轮取其他河 / 湖 / 海岸段
                        for (int q = 0; q < corridor.Count; q++)
                        {
                            int cx = corridor[q] % w, cy = corridor[q] / w;
                            for (int dy = -5; dy <= 5; dy++)
                            {
                                int y2 = cy + dy; if (y2 < 0 || y2 >= h) continue;
                                for (int dx = -5; dx <= 5; dx++)
                                {
                                    int x2 = cx + dx; if (x2 < 0 || x2 >= w) continue;
                                    band[y2 * w + x2] = false;
                                }
                            }
                        }
                    }
                }
            }

            // ---------- 3. 放射快速路骨架（一级 高速/快速路；只保留自中心向外的放射线，不生成任何环线 / 环路） ----------
            if (progress != null) progress(0.30f, "放射快速路核心路网");
            {
                if (gen.UseRadialRing && gen.RadialCount > 0)
                {
                    float r1 = Math.Max(24f, gen.RingRadius1 * unit);       // 放射线最小延伸半径
                    float r2 = Math.Max(r1 + 24f, gen.RingRadius2 * unit);  // 放射线覆盖半径
                    float rOut = Math.Min(Math.Max(w, h) * 0.46f, r2 + Math.Max(36f, 0.24f * unit));
                    Action<float> addRadial = (ang) =>
                    {
                        int target = -1;
                        for (float rr = rOut; rr >= r1 * 0.6f && target < 0; rr -= Math.Max(8f, rOut * 0.06f))
                        {
                            int tx = MathfRound(mainCX + (float)Math.Cos(ang) * rr), ty = MathfRound(mainCY + (float)Math.Sin(ang) * rr);
                            if (tx < 0 || ty < 0 || tx >= w || ty >= h) continue;
                            int t0 = nearestPassable(tx, ty, 6);
                            if (t0 >= 0 && !forbid[t0]) target = t0;
                        }
                        if (target < 0) return;
                        var path3 = AStar(ctx, mainCell, target, cost, forbid, null);
                        if (path3 != null) addPolyCnt(path3, RoadClass.Highway, RoadSkeleton.RadialRing);
                    };
                    float a0 = rng.Float() * 6.283f;
                    // 已取消所有环线（内环 / 外环 / 额外环），只生成放射快速路
                    int spokes = Math.Max(1, gen.RadialCount);
                    for (int k = 0; k < spokes; k++)
                        addRadial(a0 + k * 6.283f / spokes + (rng.Float() - 0.5f) * 0.25f);
                }
            }

            // ---------- 4. 二级网格型道路骨架（主干道 / 次干道；密度参数：GridSpacing） ----------
            if (progress != null) progress(0.44f, "二级网格型路网");
            var gridOk = new bool[total];
            var gridCells = new List<int>(total / 2);
            for (int i = 0; i < total; i++)
            {
                if (forbid[i]) continue; // 海洋 / 湖泊 / 陡坡山地等禁行区仍截断
                byte wk2 = terrain.WaterKind[i];
                if (wk2 == 3) { gridOk[i] = true; gridCells.Add(i); continue; } // 河流可跨（桥梁），二级主次干道不再被每条河截成两段
                if (wk2 != 0) continue;
                byte lu = plan.LandUse[i];
                if (lu == (byte)LandUse.None) continue;
                if (cost[i] > 45f) continue; // 仅极端高成本（陡峭山地等）截断；老城 / 生态缓坡允许主次干道连续通过或绕行衔接
                gridOk[i] = true; gridCells.Add(i);
            }
            float ang = gen.GridRotation >= 0f ? gen.GridRotation : rng.Float() * 3.14159f;
            float ux = (float)Math.Cos(ang), uy = (float)Math.Sin(ang);
            float gcx = w * 0.5f, gcy = h * 0.5f;
            float maxT = (float)Math.Sqrt(w * w + h * h) * 0.5f + 4f;
            Action<List<int>, RoadClass> flushGrid = (run, cls) =>
            {
                int minR = cls == RoadClass.Local ? 8 : 4; // 过短的支路碎段不生成，避免“白色碎片”
                if (run == null || run.Count < minR) return;
                addPolyCnt(run, cls, RoadSkeleton.Grid);
            };
            Action<bool[], float, float, float, RoadClass, float, float> emitFamilyMask = (mask, dx, dy, spacingF, cls, wobAmp, offsetBase) =>
            {
                float nx2 = -dy, ny2 = dx;
                int lineIdx = 0;
                for (float t = -maxT + offsetBase; t <= maxT; t += spacingF, lineIdx++)
                {
                    float lineOff = t + spacingF * 0.28f * (rng.Float() - 0.5f);
                    var run = new List<int>();
                    for (float s2 = -maxT; s2 <= maxT; s2 += 1f)
                    {
                        float wob = spacingF * wobAmp * FbmValue(pNoise, s2 * 0.010f + lineIdx * 3.7f, t * 0.018f + 5.3f, 2, 0.5f);
                        float px = gcx + dx * s2 + nx2 * (lineOff + wob);
                        float py = gcy + dy * s2 + ny2 * (lineOff + wob);
                        int ix = MathfRound(px), iy = MathfRound(py);
                        if (ix >= 0 && iy >= 0 && ix < w && iy < h && mask[iy * w + ix])
                        {
                            int c = iy * w + ix;
                            if (run.Count > 0)
                            {
                                int lx = run[run.Count - 1] % w, ly = run[run.Count - 1] / w;
                                if (Math.Abs(lx - ix) > 1 || Math.Abs(ly - iy) > 1) { flushGrid(run, cls); run = new List<int>(); }
                            }
                            if (run.Count == 0 || run[run.Count - 1] != c) run.Add(c);
                        }
                        else { flushGrid(run, cls); run = new List<int>(); }
                    }
                    flushGrid(run, cls);
                }
            };
            if (gen.UseGrid && gridCells.Count > 0)
            {
                float spacing = Math.Max(20f, gen.GridSpacing * unit);
                emitFamilyMask(gridOk, ux, uy, spacing, RoadClass.Primary, 0.09f, 0f);
                emitFamilyMask(gridOk, -uy, ux, spacing, RoadClass.Primary, 0.09f, 0f);
            }

            // ---------- 5. 三级支路片区划分（面积占比）；顺序：先生成有机型街巷，再生成网格型三级支路 ----------
            if (progress != null) progress(0.56f, "三级支路片区划分");
            var urbanList = new List<int>(total / 3);
            var gridZone = new bool[total];
            var organicOk = new bool[total];
            int gridZoneCells = 0, organicZoneCells = 0;
            for (int i = 0; i < total; i++)
            {
                if (forbid[i]) continue;
                byte lu = plan.LandUse[i];
                if (lu == (byte)LandUse.OldTown || lu == (byte)LandUse.Residential || lu == (byte)LandUse.Commercial || lu == (byte)LandUse.Industrial || lu == (byte)LandUse.Public)
                    urbanList.Add(i);
            }
            if (urbanList.Count > 0)
            {
                float gR = Math.Max(0f, gen.GridRatio), oR = Math.Max(0f, gen.OrganicRatio);
                float gs = gR + oR; float gridShare = gs < 1e-4f ? 0.5f : gR / gs;
                int nU = urbanList.Count;
                int gridTarget = (int)Math.Round(nU * gridShare);
                if (gridTarget < 0) gridTarget = 0; if (gridTarget > nU) gridTarget = nU;
                var fld = new float[nU];
                float freq = 1f / Math.Max(40f, unit * 0.18f); // 更低频 → 片区更大更成片，减少有机 / 网格交错
                for (int q = 0; q < nU; q++)
                {
                    int c = urbanList[q];
                    fld[q] = (float)FbmValue(pNoise, (c % w) * freq + 11.7f, (c / w) * freq + 3.1f, 2, 0.45f);
                }
                var order = new int[nU];
                for (int q = 0; q < nU; q++) order[q] = q;
                Array.Sort((float[])fld.Clone(), order);
                for (int q = 0; q < nU; q++)
                {
                    int c = urbanList[order[q]];
                    if (q >= nU - gridTarget) { gridZone[c] = true; gridZoneCells++; }
                    else { organicOk[c] = true; organicZoneCells++; }
                }
            }
            // ---------- 6. 有机型街巷片区：历史城市肌理分层生长 ----------
            // 少量历史中心种子 → 方向场（全局主方向 + 低频噪声 + 近水岸线切向）+ 吸引力（历史中心 / 功能片区 / 道路入口）
            // → 分层生长（一级骨架 → 二级分叉 → 街区面积过大处补三级）→ 密度上限 / 间距 / 分叉 / 转角约束 → 孤立端交给第四阶段 A* / 连通修复。
            if (progress != null) progress(0.68f, "有机型片区·历史肌理生长（先生成）");
            if (gen.UseOrganic && organicZoneCells > 0)
            {
                var organicCells = new List<int>(organicZoneCells);
                for (int i = 0; i < total; i++) if (organicOk[i]) organicCells.Add(i);
                if (organicCells.Count > 0)
                {
                    var orgFieldAng = new float[total];
                    float preFreq = 1f / Math.Max(40f, unit * 0.22f);
                    for (int q = 0; q < organicCells.Count; q++) { int cc = organicCells[q]; orgFieldAng[cc] = (float)(FbmValue(pNoise, (cc % w) * preFreq + 31.7f, (cc / w) * preFreq + 9.3f, 2, 0.5f) - 0.5f) * 2.4f; }
                    float cov = 0.20f * Math.Max(0.01f, gen.OrganicDensity);
                    cov = Math.Max(0.005f, Math.Min(0.65f, cov));
                    long targetCells = Math.Max(1L, (long)(organicZoneCells * 0.65f)); // 安全上限（不随密度缩小；密度只控制道路疏密，不再决定有机片区是否有路）
                    float spacingRef = Math.Max(4f, gen.LocalGridSpacing * unit); // 参照三级网格间距（2048 约 41 格，512 约 9 格）
                    float freqF = 1f / Math.Max(40f, unit * 0.22f);
                    float seedMinDist = Math.Max(24f, unit * 0.14f);

                    // ---- 6.1 历史生长中心（少量）：先按有机片区连通块 + 到片区边界深度，每个较大片区取最深点作为生长种子，
                    //      再补充老城片区中心（权重高）与已有主干道进入有机片区的入口；避免只在少数位置撒点。 ----
                    var seedX = new List<float>(); var seedY = new List<float>(); var seedW = new List<float>();
                    Action<float, float, float> tryAddSeed = (sx0, sy0, sw) =>
                    {
                        int sx = MathfRound(sx0), sy = MathfRound(sy0);
                        if (sx < 0 || sy < 0 || sx >= w || sy >= h) return;
                        int c = sy * w + sx;
                        if (!organicOk[c]) return;
                        for (int k = 0; k < seedX.Count; k++) { float dx = seedX[k] - sx, dy = seedY[k] - sy; if (dx * dx + dy * dy < seedMinDist * seedMinDist) return; }
                        seedX.Add(sx); seedY.Add(sy); seedW.Add(sw);
                    };
                    var orgDepth = new int[total]; for (int i = 0; i < total; i++) orgDepth[i] = -1;
                    var depthQ = new Queue<int>();
                    for (int i = 0; i < total; i++)
                    {
                        if (!organicOk[i]) continue;
                        int x = i % w, y = i / w;
                        bool edgeCell = x == 0 || y == 0 || x == w - 1 || y == h - 1 || !organicOk[i - 1] || !organicOk[i + 1] || !organicOk[i - w] || !organicOk[i + w];
                        if (edgeCell) { orgDepth[i] = 0; depthQ.Enqueue(i); }
                    }
                    while (depthQ.Count > 0)
                    {
                        int cur = depthQ.Dequeue(); int nd = orgDepth[cur] + 1; int x = cur % w, y = cur / w;
                        int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                        for (int q = 0; q < 4; q++) { int n2 = nb[q]; if (n2 < 0 || !organicOk[n2] || orgDepth[n2] >= 0) continue; orgDepth[n2] = nd; depthQ.Enqueue(n2); }
                    }
                    var orgComp = new int[total];
                    int seedMinArea = Math.Max(260, (int)(spacingRef * spacingRef * 0.22f));
                    int compId = 0;
                    for (int i = 0; i < total; i++)
                    {
                        if (!organicOk[i] || orgComp[i] != 0) continue;
                        compId++;
                        var compQ = new Queue<int>(); compQ.Enqueue(i); orgComp[i] = compId;
                        int compSz = 0, deepCellC = i, deepVal = orgDepth[i];
                        while (compQ.Count > 0)
                        {
                            int cur = compQ.Dequeue(); compSz++;
                            if (orgDepth[cur] > deepVal) { deepVal = orgDepth[cur]; deepCellC = cur; }
                            int x = cur % w, y = cur / w;
                            int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                            for (int q = 0; q < 4; q++) { int n2 = nb[q]; if (n2 < 0 || !organicOk[n2] || orgComp[n2] != 0) continue; orgComp[n2] = compId; compQ.Enqueue(n2); }
                        }
                        // 每个有机片区连通块都放一个生长种子（不因面积小或与其它种子距离近而丢掉），保证每个有机片区都有有机街巷
                        {
                            float wgt = compSz >= seedMinArea * 4 ? 1.5f : compSz >= seedMinArea * 2 ? 1.15f : 1.0f;
                            seedX.Add(deepCellC % w); seedY.Add(deepCellC / w); seedW.Add(wgt);
                        }
                    }
                    // 老城片区中心（如果落在有机片区内或附近，权重更高 → 作为历史核心）
                    if (plan.Zones != null)
                    {
                        foreach (var z in plan.Zones)
                        {
                            if (z.Type != LandUse.OldTown) continue;
                            if (z.SeedX < 0 || z.SeedY < 0 || z.SeedX >= w || z.SeedY >= h) continue;
                            int zc = z.SeedY * w + z.SeedX; if (organicOk[zc]) tryAddSeed(z.SeedX, z.SeedY, 1.6f);
                        }
                    }
                    for (int tries = 0; tries < 800 && seedX.Count < 2; tries++)
                    {
                        int c = organicCells[rng.Range(0, organicCells.Count)]; tryAddSeed(c % w, c / w, 0.85f);
                    }
                    int nSeeds = seedX.Count;
                    // 吸引力目标：历史中心 + 商业 / 公共设施 / 老城片区中心（引导道路向交通需求区域延伸）
                    var attrX = new List<float>(); var attrY = new List<float>(); var attrW = new List<float>();
                    // 吸引力目标只取权重最高的少数历史中心（最多 10 个），避免有机片区碎片很多时吸引力向量互相抵消
                    var seedOrder = new List<int>(); for (int k = 0; k < nSeeds; k++) seedOrder.Add(k);
                    seedOrder.Sort((aa, bb) => seedW[bb].CompareTo(seedW[aa]));
                    for (int k = 0; k < seedOrder.Count && attrX.Count < 10; k++) { int si2 = seedOrder[k]; attrX.Add(seedX[si2]); attrY.Add(seedY[si2]); attrW.Add(seedW[si2]); }
                    if (plan.Zones != null)
                    {
                        foreach (var z in plan.Zones)
                        {
                            if (attrX.Count >= 14) break;
                            if (z.Type != LandUse.Commercial && z.Type != LandUse.Public && z.Type != LandUse.OldTown) continue;
                            int zc = -1;
                            for (int rr = 1; rr <= 24 && zc < 0; rr++)
                                for (int q = 0; q < 12 && zc < 0; q++)
                                {
                                    int ax = z.SeedX + MathfRound((float)Math.Cos(q * 0.5236f) * rr), ay = z.SeedY + MathfRound((float)Math.Sin(q * 0.5236f) * rr);
                                    if (ax < 0 || ay < 0 || ax >= w || ay >= h) continue;
                                    int cc = ay * w + ax; if (organicOk[cc]) zc = cc;
                                }
                            if (zc >= 0) { attrX.Add(zc % w); attrY.Add(zc / w); attrW.Add(z.Type == LandUse.OldTown ? 1.3f : 1.1f); }
                        }
                    }

                    // ---- 6.2 道路密度图（粗栅格）：核心区域上限高、外围上限低 ----
                    int binSz = Math.Max(8, (int)(unit * 0.02f));
                    int nbx = (w + binSz - 1) / binSz, nby = (h + binSz - 1) / binSz;
                    var binZone = new int[nbx * nby]; var binDens = new int[nbx * nby];
                    for (int q = 0; q < organicCells.Count; q++)
                    {
                        int c = organicCells[q];
                        binZone[((c / w) / binSz) * nbx + ((c % w) / binSz)]++;
                    }
                    var orgBlocked = new bool[total];
                    for (int i = 0; i < total; i++) orgBlocked[i] = !organicOk[i] || forbid[i];

                    long orgCovered = 0;
                    var qStart = new List<int>(); var qAng = new List<float>(); var qAxis = new List<float>(); var qLevel = new List<int>(); var qMax = new List<int>(); var qGap = new List<float>(); var qTurn = new List<float>(); var qBranch = new List<float>();
                    float densScale = Math.Max(0.25f, Math.Min(3.0f, gen.OrganicDensity / 0.6f));
                    int maxAgents = Math.Min(24000, Math.Max(3000, (int)(9000f * densScale)));
                    Action<int, float, int, float> pushAgent = (startC, aAng, lvl, axisA) =>
                    {
                        if (lvl > 3 || qStart.Count >= maxAgents) return;
                        int maxL = lvl == 1 ? Math.Max(36, (int)(unit * 0.28f)) : lvl == 2 ? Math.Max(24, (int)(unit * 0.14f)) : Math.Max(12, (int)(unit * 0.07f));
                        float gapBase = lvl == 1 ? spacingRef * 0.26f : lvl == 2 ? spacingRef * 0.14f : spacingRef * 0.10f;
                        float gap = gapBase * Math.Max(0.35f, 1f / (float)Math.Sqrt(densScale)); // 密度越大允许间距越小
                        float turn = lvl == 1 ? 0.30f : lvl == 2 ? 0.50f : 0.75f; // 每格最大转角：17° / 28° / 43°
                        float bp = (lvl == 1 ? 0.030f : lvl == 2 ? 0.085f : 0.02f) * Math.Min(2f, (float)Math.Sqrt(densScale));
                        qStart.Add(startC); qAng.Add(aAng); qAxis.Add(axisA); qLevel.Add(lvl); qMax.Add(maxL); qGap.Add(gap); qTurn.Add(turn); qBranch.Add(bp);
                    };
                    Func<int, float> densityCap = (cell) =>
                    {
                        float best = float.MaxValue;
                        for (int k = 0; k < nSeeds; k++) { float dx = seedX[k] - (cell % w), dy = seedY[k] - (cell / w); float d = dx * dx + dy * dy; if (d < best) best = d; }
                        float dSeed = (float)Math.Sqrt(best);
                        float fac = dSeed < seedMinDist * 0.9f ? 3.2f : dSeed < seedMinDist * 1.9f ? 2.2f : 1.35f;
                        return Math.Max(0.04f, Math.Min(0.78f, cov * fac));
                    };
                    Func<int, int, bool> nearOrganic = (cell, rr) =>
                    {
                        int x = cell % w, y = cell / w;
                        int x0 = Math.Max(0, x - rr), x1 = Math.Min(w - 1, x + rr), y0 = Math.Max(0, y - rr), y1 = Math.Min(h - 1, y + rr);
                        for (int yy = y0; yy <= y1; yy++)
                        for (int xx = x0; xx <= x1; xx++)
                            if (organicMask[yy * w + xx]) return true;
                        return false;
                    };
                    var l1Polys = new List<List<int>>(); var l2Polys = new List<List<int>>();
                    int ai = 0;
                    Action runAgents = () =>
                    {
                        while (ai < qStart.Count && orgCovered < targetCells)
                        {
                            int start = qStart[ai]; float curAng = qAng[ai]; int lvl = qLevel[ai]; int maxL = qMax[ai]; float laneAxis = qAxis[ai];
                            float minGap = qGap[ai]; float maxTurn = qTurn[ai]; float bProb = qBranch[ai]; ai++;
                            if (!organicOk[start]) continue;
                            int curCell = start; int px = start % w, py = start / w;
                            var line = new List<int>(maxL + 2) { start };
                            int steps = 0, branches = 0;
                            int grace = (int)(minGap * 1.5f) + 2;
                            while (steps < maxL && orgCovered < targetCells)
                            {
                                steps++;
                                int x = px, y = py;
                                // 方向场（全局主方向 + 低频噪声张量方向 + 近水岸线切向）
                                float fa = ang + orgFieldAng[curCell];
                                // 方向场是“轴向场”（张量场近似）：每个位置有主方向 fa 与垂直方向 fa+90°，道路选择与当前走向最接近的那个轴向，
                                // 这样一级道路顺主方向延伸，二级支路从主路垂直分出后沿垂直轴向继续，不会被方向场拉回平行于主路。
                                // 每条道路出生时确定自己的“车道轴向”（一级沿主方向，二级从主路垂直分出沿垂直轴向），
                                // 生长中只在方向场与该轴向一致的符号上取分量，不会因为局部噪声把方向扳回 90°。
                                float laC = (float)Math.Cos(laneAxis), laS = (float)Math.Sin(laneAxis);
                                float fax = (float)Math.Cos(fa), fay = (float)Math.Sin(fa);
                                float fd1 = fax * laC + fay * laS, fd2 = (-fay) * laC + fax * laS;
                                float fvx = Math.Abs(fd1) >= Math.Abs(fd2) ? fax * (fd1 >= 0f ? 1f : -1f) : -fay * (fd2 >= 0f ? 1f : -1f);
                                float fvy = Math.Abs(fd1) >= Math.Abs(fd2) ? fay * (fd1 >= 0f ? 1f : -1f) : fax * (fd2 >= 0f ? 1f : -1f);
                                if (fvx * laC + fvy * laS < 0f) { fvx = -fvx; fvy = -fvy; }
                                int wd = waterDist[curCell];
                                if (wd > 0 && wd <= 28)
                                {
                                    int gx = (x + 1 < w ? waterDist[curCell + 1] : wd) - (x > 0 ? waterDist[curCell - 1] : wd);
                                    int gy = (y + 1 < h ? waterDist[curCell + w] : wd) - (y > 0 ? waterDist[curCell - w] : wd);
                                    float gl = (float)Math.Sqrt(gx * gx + gy * gy);
                                    if (gl > 1e-3f)
                                    {
                                        float tvx = -gy / gl, tvy = gx / gl;
                                        if (tvx * (float)Math.Cos(curAng) + tvy * (float)Math.Sin(curAng) < 0f) { tvx = -tvx; tvy = -tvy; }
                                        fvx += tvx * 0.9f; fvy += tvy * 0.9f;
                                    }
                                }
                                // 吸引力向量（历史中心 / 商业 / 公共设施 / 老城中心）
                                float avx = 0f, avy = 0f;
                                for (int k = 0; k < attrX.Count; k++)
                                {
                                    float dx = attrX[k] - x, dy = attrY[k] - y; float d2 = dx * dx + dy * dy;
                                    if (d2 < 16f) continue;
                                    float inv = 1f / (float)Math.Sqrt(d2);
                                    avx += dx * inv * attrW[k]; avy += dy * inv * attrW[k];
                                }
                                float al = (float)Math.Sqrt(avx * avx + avy * avy);
                                if (al > 1e-4f) { avx /= al; avy /= al; }
                                float hx = (float)Math.Cos(curAng), hy = (float)Math.Sin(curAng);
                                float aw = steps > grace ? 0.13f : 0.0f; // 起步段先沿方向场直行一段，避免刚离开主路就被吸引目标拉回
                                float dvx = 0.66f * fvx + aw * avx + 0.21f * hx;
                                float dvy = 0.66f * fvy + aw * avy + 0.21f * hy;
                                if (Math.Abs(dvx) + Math.Abs(dvy) > 1e-5f)
                                {
                                    float desired = (float)Math.Atan2(dvy, dvx);
                                    float diff = desired - curAng;
                                    while (diff > 3.1415927f) diff -= 6.2831853f;
                                    while (diff < -3.1415927f) diff += 6.2831853f;
                                    if (diff > maxTurn) diff = maxTurn; else if (diff < -maxTurn) diff = -maxTurn;
                                    curAng += diff + (rng.Float() - 0.5f) * 0.10f;
                                }
                                // 前进一步（被挡则小角度偏转尝试）
                                int nCell = -1; float usedAng = curAng;
                                for (int alt = 0; alt < 3 && nCell < 0; alt++)
                                {
                                    float tryA = curAng + (alt == 0 ? 0f : (alt == 1 ? maxTurn : -maxTurn));
                                    int nx = px + MathfRound((float)Math.Cos(tryA)), ny = py + MathfRound((float)Math.Sin(tryA));
                                    if (nx == px && ny == py) ny = py + ((float)Math.Sin(tryA) >= 0f ? 1 : -1);
                                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                    int nc = ny * w + nx;
                                    if (!organicOk[nc] || forbid[nc]) continue;
                                    nCell = nc; usedAng = tryA;
                                }
                                if (nCell < 0) break;
                                curAng = usedAng;
                                if (organicMask[nCell] && steps > grace) { line.Add(nCell); break; } // 接入已有有机道路：合并
                                // 密度阈值：局部密度达到上限 → 停止生长
                                int bIdx = ((nCell / w) / binSz) * nbx + ((nCell % w) / binSz);
                                if (binZone[bIdx] > 0 && binDens[bIdx] >= densityCap(nCell) * binZone[bIdx]) break;
                                // 最小道路间距：过近则停止（避免平行重叠 / 局部过密）
                                // 最小间距约束：只在即将贴近已有道路时停止（半径收紧为 minGap 的 1/3，并每 4 格检查一次，避免道路一离开起点就被误判停住）
                                if (steps > grace && (steps % 4) == 0 && nearOrganic(nCell, (int)Math.Max(1f, minGap / 3f))) break;
                                if (line[line.Count - 1] != nCell) line.Add(nCell);
                                px = nCell % w; py = nCell / w; curCell = nCell;
                                // L-System 分叉：生成下一等级支路（一级→二级、二级→三级；数量受限）
                                if (lvl < 3 && branches < (lvl == 1 ? 3 : Math.Min(9, (int)(4 + 2 * densScale))) && steps > 4 && steps < maxL - 4 && rng.Float() < bProb && qStart.Count < maxAgents)
                                {
                                    float ba = curAng + (rng.Float() < 0.5f ? -1f : 1f) * (0.60f + 0.35f * rng.Float());
                                    pushAgent(nCell, ba, lvl + 1, ba); branches++;
                                }
                            }
                            if (line.Count >= 5)
                            {
                                line = CatmullRomRasterize(line, w, h, organicOk, forbid, lvl == 1 ? 55f : lvl == 2 ? 80f : 100f); // Catmull-Rom 曲线 + 曲率检查
                                var newCells = new List<int>();
                                for (int q = 0; q < line.Count; q++) { int cc = line[q]; if (organicOk[cc] && !organicMask[cc]) newCells.Add(cc); }
                                if (newCells.Count < 3) { line.Clear(); }
                                else
                                {
                                    addPolyCnt(line, lvl == 1 ? RoadClass.Primary : RoadClass.Local, RoadSkeleton.Organic);
                                    orgCovered += newCells.Count;
                                    for (int q = 0; q < newCells.Count; q++)
                                    {
                                        int cc = newCells[q];
                                        binDens[((cc / w) / binSz) * nbx + ((cc % w) / binSz)]++;
                                    }
                                    if (lvl == 1) l1Polys.Add(line); else if (lvl == 2) l2Polys.Add(line);
                                }
                            }
                        }
                    };

                    // 一级道路：从每个历史种子点出发，沿方向场向不同方向生长（少量、连续的主骨架）
                    for (int sIdx = 0; sIdx < nSeeds; sIdx++)
                    {
                        int sc = (int)seedY[sIdx] * w + (int)seedX[sIdx]; if (!organicOk[sc]) continue;
                        float fldA = ang + orgFieldAng[sc];
                        int dirCount = seedW[sIdx] >= 1.2f ? 3 : 2;
                        float spreadA = dirCount == 2 ? 2.2f : 2.1f;
                        for (int dk = 0; dk < dirCount; dk++)
                            pushAgent(sc, fldA + (dk - (dirCount - 1) * 0.5f) * spreadA + (rng.Float() - 0.5f) * 0.25f, 1, fldA);
                    }
                    runAgents();
                    // 二级道路不再沿一级道路均匀生成，而是在下方“街区提取”中只对面积过大 / 开发潜力高的街区细分
                    // ---- 6.3 街区提取与分层细分：一级道路（+已有道路）围合出的非道路连通块 = 街区 ----
                    // 先按街区面积 / 开发潜力生成二级道路（只细分过大或高需求街区，跨街区连接两侧已有道路，不留断头），
                    // 再按更小街区阈值补三级支路；路径经 Chaikin 曲线平滑，转弯自然、无连续直角。
                    if (orgCovered < targetCells)
                    {
                        var cellPotential = new float[total];
                        for (int q = 0; q < organicCells.Count; q++)
                        {
                            int cc = organicCells[q]; byte lu = plan.LandUse[cc];
                            cellPotential[cc] = lu == (byte)LandUse.Commercial ? 1.35f : lu == (byte)LandUse.Public ? 1.25f : lu == (byte)LandUse.OldTown ? 1.2f : lu == (byte)LandUse.Residential ? 1.0f : lu == (byte)LandUse.Industrial ? 0.8f : 0.7f;
                        }
                        var distR = new int[total]; var prevR = new int[total]; var seenB = new bool[total];
                        Action<int, int, long, int, int, bool> subdivideBlocks = (distThresh, maxL3, blockAreaBase, maxRounds, cutsCap, acrossBlock) =>
                        {
                            for (int round = 0; round < maxRounds && orgCovered < targetCells; round++)
                            {
                                for (int i = 0; i < total; i++) { distR[i] = -1; prevR[i] = -1; seenB[i] = false; }
                                var bq = new Queue<int>();
                                for (int i = 0; i < total; i++) if (organicOk[i] && organicMask[i]) { distR[i] = 0; bq.Enqueue(i); }
                                while (bq.Count > 0)
                                {
                                    int cur = bq.Dequeue(); int nd = distR[cur] + 1; int x = cur % w, y = cur / w;
                                    for (int dy = -1; dy <= 1; dy++)
                                    for (int dx = -1; dx <= 1; dx++)
                                    {
                                        if (dx == 0 && dy == 0) continue;
                                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                        int n2 = ny * w + nx; if (!organicOk[n2] || distR[n2] >= 0) continue;
                                        distR[n2] = nd; prevR[n2] = cur; bq.Enqueue(n2);
                                    }
                                }
                                bool anyCut = false;
                                for (int i = 0; i < total && orgCovered < targetCells; i++)
                                {
                                    if (!organicOk[i] || organicMask[i] || distR[i] <= distThresh || seenB[i]) continue;
                                    int qh = 0, qt = 1; var qarr = new List<int>(256) { i }; seenB[i] = true; float potSum = 0f;
                                    while (qh < qt)
                                    {
                                        int cur = qarr[qh++]; potSum += cellPotential[cur]; int x = cur % w, y = cur / w;
                                        for (int dy = -1; dy <= 1; dy++)
                                        for (int dx = -1; dx <= 1; dx++)
                                        {
                                            if (dx == 0 && dy == 0) continue;
                                            int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                            int n2 = ny * w + nx;
                                            if (!organicOk[n2] || organicMask[n2] || distR[n2] <= distThresh || seenB[n2]) continue;
                                            seenB[n2] = true; qarr.Add(n2); qt++;
                                        }
                                    }
                                    if (qarr.Count < blockAreaBase) continue;
                                    float pot = Math.Max(0.65f, potSum / Math.Max(1, qarr.Count));
                                    long areaThreshEff = Math.Max(8L, (long)(blockAreaBase / pot));
                                    if (qarr.Count < areaThreshEff) continue;
                                    int cutsTarget = Math.Min(cutsCap, Math.Max(1, (int)(qarr.Count / (double)areaThreshEff)));
                                    var cand = new List<int>(qarr);
                                    cand.Sort((aa, bb) => distR[bb].CompareTo(distR[aa]));
                                    var picked = new List<int>(); int cuts = 0;
                                    for (int ci = 0; ci < cand.Count && cuts < cutsTarget && orgCovered < targetCells; ci++)
                                    {
                                        int dc = cand[ci]; if (distR[dc] <= distThresh) break;
                                        int bIdx = ((dc / w) / binSz) * nbx + ((dc % w) / binSz);
                                        if (binZone[bIdx] > 0 && binDens[bIdx] >= densityCap(dc) * binZone[bIdx]) continue;
                                        bool tooNearPick = false;
                                        for (int q = 0; q < picked.Count; q++)
                                        {
                                            float dxp = (picked[q] % w) - (dc % w), dyp = (picked[q] / w) - (dc / w);
                                            if (dxp * dxp + dyp * dyp < spacingRef * spacingRef * 0.64f) { tooNearPick = true; break; }
                                        }
                                        if (tooNearPick) continue;
                                        // 从街区最深点沿父指针回溯到最近道路 A（A→…→dc）
                                        var line = new List<int>();
                                        int cur2 = dc, guardB = 0; int aCell = dc;
                                        while (cur2 >= 0 && guardB++ < 20000)
                                        {
                                            line.Add(cur2); aCell = cur2;
                                            if (distR[cur2] == 0) break;
                                            int pv = prevR[cur2]; if (pv < 0) break; cur2 = pv;
                                        }
                                        line.Reverse();
                                        if (line.Count > maxL3) line = line.GetRange(0, maxL3);
                                        // 二级细分：从最深点继续向背离 A 的方向延伸，穿过街区直到接到另一侧已有道路，避免断头路
                                        if (acrossBlock && line.Count >= 4 && orgCovered < targetCells)
                                        {
                                            int last = line[line.Count - 1]; int px = last % w, py = last / w;
                                            int ax = line[0] % w, ay = line[0] / w;
                                            float dirx = px - ax, diry = py - ay; float dl = (float)Math.Sqrt(dirx * dirx + diry * diry);
                                            if (dl < 1e-3f) { dirx = 1f; diry = 0f; dl = 1f; }
                                            dirx /= dl; diry /= dl;
                                            float cxp = px - 0.5f, cyp = py - 0.5f; int ext = 0; int extLimit = Math.Max(8, maxL3);
                                            while (ext++ < extLimit)
                                            {
                                                cxp += dirx; cyp += diry;
                                                int nx = MathfRound(cxp + 0.5f), ny = MathfRound(cyp + 0.5f);
                                                if (nx < 0 || ny < 0 || nx >= w || ny >= h) break;
                                                int nc = ny * w + nx;
                                                if (organicMask[nc]) { line.Add(nc); break; } // 接到另一侧已有道路
                                                if (!organicOk[nc] || forbid[nc]) break;
                                                if (line[line.Count - 1] != nc) line.Add(nc);
                                            }
                                        }
                                        if (line.Count < 4) continue;
                                        line = CatmullRomRasterize(line, w, h, organicOk, forbid, acrossBlock ? 75f : 100f); // Catmull-Rom 曲线 + 曲率检查
                                        var newCells = new List<int>();
                                        for (int q = 0; q < line.Count; q++) { int cc = line[q]; if (organicOk[cc] && !organicMask[cc]) newCells.Add(cc); }
                                        if (newCells.Count < 4) continue;
                                        addPolyCnt(line, RoadClass.Local, RoadSkeleton.Organic);
                                        orgCovered += newCells.Count;
                                        for (int q = 0; q < newCells.Count; q++) { int cc = newCells[q]; binDens[((cc / w) / binSz) * nbx + ((cc % w) / binSz)]++; }
                                        picked.Add(dc); cuts++; anyCut = true;
                                    }
                                }
                                if (!anyCut) break;
                            }
                        };
                        // 二级道路：只细分“面积过大 / 开发潜力高”的街区（跨街区连接两侧道路）
                        int distThresh2 = Math.Max(3, (int)(spacingRef * 0.34f / (float)Math.Sqrt(densScale)));
                        int maxL2 = Math.Max(18, (int)(unit * 0.16f * Math.Min(1.6f, densScale)));
                        long blockArea2 = Math.Max(220L, (long)(spacingRef * spacingRef * 2.2f / densScale));
                        subdivideBlocks(distThresh2, maxL2, blockArea2, 10, 4, true);
                        // 三级支路：对剩余较小街区按规模继续补充（数量受密度图 / 最小间距限制）
                        if (orgCovered < targetCells)
                        {
                            int distThresh3 = Math.Max(1, (int)(spacingRef * 0.20f / (float)Math.Sqrt(densScale)));
                            int maxL3 = Math.Max(12, (int)(unit * 0.12f * Math.Min(1.6f, densScale)));
                            long blockArea3 = Math.Max(16L, (long)(spacingRef * spacingRef * 0.10f / densScale));
                            int maxRounds3 = Math.Min(60, (int)Math.Ceiling(30.0 * Math.Sqrt(densScale)));
                            subdivideBlocks(distThresh3, maxL3, blockArea3, maxRounds3, 40, true); // 三级同样跨街区尽量两端接路
                        }
                    }
                }
            }
            // ---------- 7. 网格型三级支路（在有机型之后生成） ----------
            if (progress != null) progress(0.76f, "网格型三级支路");
            if (gen.UseGrid && gridZoneCells > 0)
            {
                float sLocal = Math.Max(5f, gen.LocalGridSpacing * unit);
                emitFamilyMask(gridZone, ux, uy, sLocal, RoadClass.Local, 0.10f, sLocal * 0.5f);
                emitFamilyMask(gridZone, -uy, ux, sLocal, RoadClass.Local, 0.10f, sLocal * 0.5f);
            }

            // ---------- 7.5 Road Graph 优化：重复 / 平行道路检测 + 功能区道路密度控制 ----------
            // 密度目标（道路格 / 区域可建设格）：老城 16% · 商业 14% · 住宅 12% · 公共 10% · 工业 8% · 未开发 4.5%
            float[] regionTargets = new float[9];
            regionTargets[(byte)LandUse.OldTown] = 0.10f; regionTargets[(byte)LandUse.Commercial] = 0.09f; regionTargets[(byte)LandUse.Residential] = 0.08f;
            regionTargets[(byte)LandUse.Public] = 0.07f; regionTargets[(byte)LandUse.Industrial] = 0.055f; regionTargets[(byte)LandUse.Undeveloped] = 0.03f;
            if (progress != null) progress(0.77f, "重复 / 平行检测与密度控制");
            if (gen.UseGrid || gen.UseOrganic)
            {
                float localSp = Math.Max(4f, gen.LocalGridSpacing * unit);
                var accCount = new int[total];
                var regionLand = new int[9]; var regionRoad = new int[9];
                for (int i = 0; i < total; i++) { byte lu = plan.LandUse[i]; if (lu >= 1 && lu <= 7 && !forbid[i]) regionLand[lu]++; }
                var drop = new bool[polys.Count];
                var candIdx = new List<int>();
                Action rebuildRegionRoad = () =>
                {
                    for (int r = 0; r < 9; r++) regionRoad[r] = 0;
                    for (int i = 0; i < total; i++) if (accCount[i] > 0) { byte lu = plan.LandUse[i]; if (lu >= 1 && lu <= 7) regionRoad[lu]++; }
                };
                // 高等级道路、带状滨水支路直接计入已接受路网；三级网格 / 有机支路逐条做“平行 / 重复”检测
                for (int pi = 0; pi < polys.Count; pi++)
                {
                    var pl = polys[pi];
                    bool isLocalCandidate = pl.Class == RoadClass.Local && (pl.Skeleton == RoadSkeleton.Grid || pl.Skeleton == RoadSkeleton.Organic);
                    if (isLocalCandidate) { candIdx.Add(pi); continue; }
                    for (int q = 0; q < pl.Cells.Count; q++) { int c = pl.Cells[q]; if (c >= 0 && c < total) accCount[c]++; }
                }
                int dupRemoved = 0;
                var acceptedCand = new List<int>();
                for (int ci = 0; ci < candIdx.Count; ci++)
                {
                    int pi = candIdx[ci]; var pl = polys[pi]; var cells = pl.Cells;
                    if (cells.Count < 2) { drop[pi] = true; continue; }
                    int sep = pl.Skeleton == RoadSkeleton.Grid ? Math.Max(2, (int)(localSp * 0.22f)) : Math.Max(1, (int)(localSp * 0.06f)); // 冲突半径：网格查近重复 / 平行；有机只查几乎重叠的重复段（保留历史街巷的自然密集）
                    int samples = 0, conflict = 0;
                    for (int q = 0; q < cells.Count; q += 2)
                    {
                        int c = cells[q]; int x = c % w, y = c / w; bool near = false;
                        int x0 = Math.Max(0, x - sep), x1 = Math.Min(w - 1, x + sep), y0 = Math.Max(0, y - sep), y1 = Math.Min(h - 1, y + sep);
                        for (int yy = y0; yy <= y1 && !near; yy++)
                        for (int xx = x0; xx <= x1; xx++) if (accCount[yy * w + xx] > 0) { near = true; break; }
                        samples++; if (near) conflict++;
                        if (samples >= 8 && conflict > samples * 0.70f) break;
                    }
                    float conflictLimit = pl.Skeleton == RoadSkeleton.Grid ? 0.62f : 0.75f;
                    if (samples >= 3 && conflict > samples * conflictLimit) { drop[pi] = true; dupRemoved++; continue; } // 与已有道路长距离平行 / 重叠 → 取消
                    acceptedCand.Add(pi);
                    for (int q = 0; q < cells.Count; q++) { int c = cells[q]; if (c >= 0 && c < total) accCount[c]++; }
                }
                rebuildRegionRoad();
                // 分区密度控制：超过区域目标密度（×1.10）时优先删除最短的三级支路，直到回到目标附近
                acceptedCand.Sort((aa, bb) => polys[aa].Cells.Count.CompareTo(polys[bb].Cells.Count));
                int densityPruned = 0;
                for (int ci = 0; ci < acceptedCand.Count; ci++)
                {
                    int pi = acceptedCand[ci]; if (drop[pi]) continue;
                    var pl = polys[pi]; if (pl.Cells.Count == 0) continue;
                    if (pl.Skeleton == RoadSkeleton.Organic) continue; // 有机型道路已由 OrganicDensity 的间距 / 密度上限控制，区域压减只作用于网格型支路
                    byte reg = plan.LandUse[pl.Cells[0]]; if (reg < 1 || reg > 7) continue;
                    float ratio = regionRoad[reg] / (float)Math.Max(1, regionLand[reg]);
                    float capRatio = regionTargets[reg] * 1.10f;
                    if (ratio <= capRatio) continue;
                    drop[pi] = true; densityPruned++;
                    for (int q = 0; q < pl.Cells.Count; q++)
                    {
                        int c = pl.Cells[q]; if (c < 0 || c >= total) continue;
                        accCount[c]--; if (accCount[c] == 0) { byte lu2 = plan.LandUse[c]; if (lu2 >= 1 && lu2 <= 7) regionRoad[lu2]--; }
                    }
                }
                net.DupRemoved = dupRemoved; net.DensityPruned = densityPruned;
                if (dupRemoved + densityPruned > 0)
                {
                    var keptPolys = new List<Poly>(polys.Count - dupRemoved - densityPruned);
                    for (int pi = 0; pi < polys.Count; pi++) if (!drop[pi]) keptPolys.Add(polys[pi]);
                    polys.Clear(); polys.AddRange(keptPolys);
                }
            }

            // ---------- 8. 三级支路连贯封闭化：网格型 / 有机型三级支路的两端都必须接入已有道路 ----------
            // 对悬空端头：在同片区内向最近的道路（其它折线 / 交叉口）延伸并合并；找不到可接入目标的孤立碎段直接删除；
            // 最多多轮处理（因为删除一条碎段后，原本接在它上面的支路可能变成新的悬空端）。带状型滨水短支路属于带状走廊不在此列。
            if (progress != null) progress(0.78f, "三级支路连贯封闭化");
            {
                float clsSpacing = Math.Max(4f, gen.LocalGridSpacing * unit);
                var owner = new int[total];
                var removeSet = new HashSet<int>();
                Action rebuildOwner = () =>
                {
                    for (int i = 0; i < total; i++) owner[i] = -1;
                    for (int pi = 0; pi < polys.Count; pi++)
                    {
                        if (removeSet.Contains(pi)) continue;
                        var cells = polys[pi].Cells;
                        for (int q = 0; q < cells.Count; q++)
                        {
                            int c = cells[q]; if (c < 0 || c >= total) continue;
                            if (owner[c] == -1) owner[c] = pi; else if (owner[c] != pi) owner[c] = -2;
                        }
                    }
                };
                for (int pass = 0; pass < 4; pass++)
                {
                    rebuildOwner();
                    bool changed = false;
                    int polyCount0 = polys.Count;
                    for (int pi = 0; pi < polyCount0; pi++)
                    {
                        if (removeSet.Contains(pi)) continue;
                        var pl = polys[pi];
                        if (pl.Class != RoadClass.Local) continue;
                        if (pl.Skeleton != RoadSkeleton.Grid && pl.Skeleton != RoadSkeleton.Organic) continue;
                        if (pl.Cells.Count < 2) continue;
                        int e0 = pl.Cells[0], e1 = pl.Cells[pl.Cells.Count - 1];
                        Action<int, int> checkEnd = (endCell, prevCell) =>
                        {
                            if (removeSet.Contains(pi)) return;
                            // 端头已连接：端点格本身被多条折线共用，或 8 邻域内有其它折线的道路格
                            if (owner[endCell] == -2) return;
                            int ex = endCell % w, ey = endCell / w; bool connected = false;
                            for (int dy = -1; dy <= 1 && !connected; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = ex + dx, ny = ey + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                int nc = ny * w + nx; int ow = owner[nc];
                                if (ow == -2 || (ow >= 0 && ow != pi)) { connected = true; break; }
                            }
                            if (connected) return;
                            // 在片区内寻找最近的可接入道路格（其它折线 / 交叉口）
                            int R = (int)(clsSpacing * (pl.Skeleton == RoadSkeleton.Grid ? 1.8f : 2.4f)) + 8;
                            int bestT = -1; float bestD = float.MaxValue;
                            int x0 = Math.Max(0, ex - R), x1 = Math.Min(w - 1, ex + R), y0 = Math.Max(0, ey - R), y1 = Math.Min(h - 1, ey + R);
                            for (int yy = y0; yy <= y1; yy++)
                            for (int xx = x0; xx <= x1; xx++)
                            {
                                int c = yy * w + xx; if (c == endCell) continue;
                                int ow = owner[c]; if (!(ow == -2 || (ow >= 0 && ow != pi))) continue;
                                if (forbid[c]) continue;
                                if (pl.Skeleton == RoadSkeleton.Grid && !gridZone[c]) continue;
                                if (pl.Skeleton == RoadSkeleton.Organic && !organicOk[c]) continue;
                                float dx = xx - ex, dy = yy - ey; float d2 = dx * dx + dy * dy;
                                if (d2 < bestD) { bestD = d2; bestT = c; }
                            }
                            if (bestT < 0) { removeSet.Add(pi); changed = true; return; }
                            var line = new List<int>(); line.Add(endCell);
                            int cx = ex, cy = ey; int gx = bestT % w, gy = bestT / w; int guard = 0;
                            Func<int, bool> allowedCell = (c) =>
                            {
                                if (c < 0 || c >= total || forbid[c]) return false;
                                if (c == bestT) return true;
                                int ow = owner[c];
                                if (ow >= 0 || ow == -2) return true; // 已存在道路可直接借道
                                return pl.Skeleton == RoadSkeleton.Grid ? gridZone[c] : organicOk[c];
                            };
                            while ((cx != gx || cy != gy) && guard++ < R * 2 + 16)
                            {
                                int sx = Math.Sign(gx - cx), sy = Math.Sign(gy - cy);
                                int n1 = (cy + sy) * w + (cx + sx);
                                int n2 = cy * w + (cx + sx), n3 = (cy + sy) * w + cx;
                                int pick = -1;
                                if (sx != 0 && sy != 0 && allowedCell(n1)) pick = n1;
                                else if (sx != 0 && allowedCell(n2)) pick = n2;
                                else if (sy != 0 && allowedCell(n3)) pick = n3;
                                else if (allowedCell(n1)) pick = n1;
                                if (pick < 0) break;
                                int px2 = pick % w, py2 = pick / w;
                                if (line[line.Count - 1] != pick) line.Add(pick);
                                cx = px2; cy = py2;
                            }
                            if (cx != gx || cy != gy || line.Count < 2) { removeSet.Add(pi); changed = true; return; }
                            if (pl.Skeleton == RoadSkeleton.Organic) line = CatmullRomRasterize(line, w, h, organicOk, forbid, 95f);
                            if (line.Count < 2 || line[line.Count - 1] != bestT)
                            {
                                // 平滑后端头未到目标格时补回终点，保证接入
                                if (line.Count >= 1 && line[line.Count - 1] != bestT)
                                {
                                    int lc = line[line.Count - 1]; int lx = lc % w, ly = lc / w;
                                    if (Math.Abs(lx - gx) <= 1 && Math.Abs(ly - gy) <= 1) line.Add(bestT);
                                }
                                if (line.Count < 2 || line[line.Count - 1] != bestT) { removeSet.Add(pi); changed = true; return; }
                            }
                            int newIdx = polys.Count;
                            polys.Add(new Poly { Cells = new List<int>(line), Class = RoadClass.Local, Skeleton = pl.Skeleton });
                            for (int q = 0; q < line.Count; q++)
                            {
                                int c = line[q]; if (c < 0 || c >= total) continue;
                                if (owner[c] == -1) owner[c] = newIdx; else if (owner[c] != newIdx) owner[c] = -2;
                            }
                            owner[endCell] = -2; owner[bestT] = -2;
                            changed = true;
                        };
                        checkEnd(e0, pl.Cells[1]);
                        if (!removeSet.Contains(pi)) checkEnd(e1, pl.Cells[pl.Cells.Count - 2]);
                    }
                    if (!changed) break;
                }
                if (removeSet.Count > 0)
                {
                    var kept = new List<Poly>(polys.Count - removeSet.Count);
                    for (int pi = 0; pi < polys.Count; pi++) if (!removeSet.Contains(pi)) kept.Add(polys[pi]);
                    polys.Clear(); polys.AddRange(kept);
                }
            }

            net.UrbanCells = urbanList.Count;
            net.GridZoneCells = gridZoneCells;
            net.OrganicZoneCells = organicZoneCells;

            var roadCost = new float[total];
            for (int i = 0; i < total; i++) roadCost[i] = cost[i];

            // 由当前折线集合重建：道路掩码（按等级优先级覆盖 + 一级加宽）→ 路网图（节点 / 路段）
            Action buildMasksAndGraph = () =>
            {
                Array.Clear(net.RoadMask, 0, total); Array.Clear(net.Skeleton, 0, total); Array.Clear(net.Bridge, 0, total);
                net.Nodes.Clear(); net.Segments.Clear();
                var useCount = new byte[total];
                for (int pi = 0; pi < polys.Count; pi++)
                {
                    var cells = polys[pi].Cells;
                    for (int j = 0; j < cells.Count; j++)
                    {
                        int c = cells[j]; if (c >= 0 && c < total && useCount[c] < 250) useCount[c]++;
                    }
                }
                Func<RoadClass, int> prio = (cc) => cc == RoadClass.Highway ? 3 : cc == RoadClass.Primary ? 2 : 1;
                for (int pass = 1; pass <= 3; pass++)
                {
                    for (int pi = 0; pi < polys.Count; pi++)
                    {
                        var pl = polys[pi]; if (prio(pl.Class) != pass) continue;
                        for (int j = 0; j < pl.Cells.Count; j++)
                        {
                            int c = pl.Cells[j]; if (c < 0 || c >= total) continue;
                            if (forbid[c]) continue;
                            net.RoadMask[c] = (byte)pl.Class; net.Skeleton[c] = (byte)pl.Skeleton;
                            if (terrain.WaterKind[c] == 3) net.Bridge[c] = 1;
                        }
                    }
                }
                // 一级道路十字加宽 1 格（基于快照，避免连锁扩散）
                {
                    var hwCells = new List<int>(1024);
                    for (int i = 0; i < total; i++) if (net.RoadMask[i] == (byte)RoadClass.Highway) hwCells.Add(i);
                    for (int q = 0; q < hwCells.Count; q++)
                    {
                        int i = hwCells[q]; int x = i % w, y = i / w;
                        byte sk = net.Skeleton[i];
                        int[] nb = { x > 0 ? i - 1 : -1, x < w - 1 ? i + 1 : -1, y > 0 ? i - w : -1, y < h - 1 ? i + w : -1 };
                        for (int d = 0; d < 4; d++)
                        {
                            int n = nb[d]; if (n < 0 || forbid[n]) continue;
                            if (net.RoadMask[n] == (byte)RoadClass.Highway) continue;
                            net.RoadMask[n] = (byte)RoadClass.Highway; net.Skeleton[n] = sk;
                            if (terrain.WaterKind[n] == 3) net.Bridge[n] = 1;
                        }
                    }
                }
                var cellNode = new Dictionary<int, int>();
                Func<int, RoadNode> getNode = (cell) =>
                {
                    int id; if (cellNode.TryGetValue(cell, out id)) return net.Nodes[id];
                    int nxx = cell % w, nyy = cell / w;
                    var n = new RoadNode { Id = net.Nodes.Count, X = nxx, Y = nyy, WorldX = nxx * 10f, WorldY = nyy * 10f, Region = plan.LandUse[cell], Type = RoadNodeType.Bend };
                    net.Nodes.Add(n); cellNode[cell] = n.Id; return n;
                };
                for (int pi = 0; pi < polys.Count; pi++)
                {
                    var pl = polys[pi]; var cells = pl.Cells;
                    if (cells.Count < 2) continue;
                    int prevNodeId = -1; int prevIdx = 0; bool segBridge = false;
                    for (int j = 0; j < cells.Count; j++)
                    {
                        bool isNode = (j == 0) || (j == cells.Count - 1) || (j > 0 && j < cells.Count - 1 && useCount[cells[j]] >= 2);
                        if (isNode && j > 0 && j < cells.Count - 1 && j - prevIdx < 2) isNode = false;
                        if (isNode)
                        {
                            var node = getNode(cells[j]);
                            if (prevNodeId >= 0 && node.Id != prevNodeId)
                            {
                                var cl = new List<RoadPoint>(10);
                                int span = j - prevIdx; int cpStep = Math.Max(1, span / 8);
                                for (int kq = prevIdx; kq <= j; kq += cpStep) { int cc = cells[kq]; cl.Add(new RoadPoint(cc % w, cc / w)); }
                                if (cl.Count == 0 || cl[cl.Count - 1].X != cells[j] % w || cl[cl.Count - 1].Y != cells[j] / w) cl.Add(new RoadPoint(cells[j] % w, cells[j] / w));
                                float wd;
                                if (pl.Class == RoadClass.Highway) wd = 32f;
                                else if (pl.Class == RoadClass.Primary)
                                {
                                    if (pl.Function == RoadFunction.GridPrimary) wd = 24f;
                                    else if (pl.Function == RoadFunction.GravityLink) wd = 18f;
                                    else if (pl.Function == RoadFunction.MstLink) wd = 32f;
                                    else if (pl.Function == RoadFunction.OrganicMain) wd = 14f;
                                    else if (pl.Function == RoadFunction.Waterfront) wd = 16f;
                                    else wd = 16f;
                                }
                                else
                                {
                                    if (pl.Skeleton == RoadSkeleton.Grid) wd = 11f;
                                    else if (pl.Skeleton == RoadSkeleton.Organic) wd = 8f;
                                    else if (pl.Skeleton == RoadSkeleton.Ribbon) wd = 9f;
                                    else wd = 10f;
                                }
                                byte rg = (cells[Math.Min(cells.Count - 1, j)] >= 0 && cells[Math.Min(cells.Count - 1, j)] < total) ? plan.LandUse[cells[Math.Min(cells.Count - 1, j)]] : (byte)0;
                                net.Segments.Add(new RoadSegment { A = prevNodeId, B = node.Id, Class = pl.Class, Skeleton = pl.Skeleton, Function = pl.Function, Region = rg, Length = j - prevIdx, Width = wd, Centerline = cl, Bridge = segBridge, PolyIndex = pi });
                            }
                            prevNodeId = node.Id; prevIdx = j; segBridge = false;
                        }
                        if (terrain.WaterKind[cells[j]] == 3) segBridge = true;
                    }
                }
            };

            if (progress != null) progress(0.80f, "道路网络合成与交叉口检测");
            buildMasksAndGraph();
            for (int i = 0; i < total; i++) if (net.RoadMask[i] != 0 && !forbid[i]) roadCost[i] = Math.Min(roadCost[i], 0.35f);

            // ==================== 8. 第四阶段：路网连通与优化 ====================
            if (progress != null) progress(0.86f, "第四阶段·路网连通与优化");
            Func<int, int, int, int> nearestRoadCell = (cx, cy, rad) =>
            {
                int bc = -1; float bd = float.MaxValue;
                int x0 = Math.Max(0, cx - rad), x1 = Math.Min(w - 1, cx + rad), y0 = Math.Max(0, cy - rad), y1 = Math.Min(h - 1, cy + rad);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int c = y * w + x; if (net.RoadMask[c] == 0) continue;
                    float d = (x - cx) * (x - cx) + (y - cy) * (y - cy); if (d < bd) { bd = d; bc = c; }
                }
                return bc;
            };
            Action<List<int>, RoadClass, RoadSkeleton> addConnectorPath = (path, cls, sk) =>
            {
                if (path == null || path.Count < 2) return;
                polys.Add(new Poly { Cells = new List<int>(path), Class = cls, Skeleton = sk, Function = RoadFunction.Connector });
                for (int q = 0; q < path.Count; q++) { int c = path[q]; if (c >= 0 && c < total && !forbid[c] && roadCost[c] > 0.35f) roadCost[c] = 0.35f; }
            };

            // 8 邻域道路格连通分量

            // C# 不支持带 out 的 Action，这里用本地函数
            int[] comp = new int[total];
            List<int[]> compInfo = new List<int[]>(); // [id] = {size, hitsPrimaryOrHigher}
            {
                var q = new Queue<int>();
                int cid = 0;
                compInfo.Add(new int[2]);
                for (int i = 0; i < total; i++)
                {
                    if (net.RoadMask[i] == 0 || comp[i] != 0) continue;
                    cid++; int sz = 0, high = 0;
                    comp[i] = cid; q.Enqueue(i);
                    while (q.Count > 0)
                    {
                        int cur = q.Dequeue(); sz++;
                        if (net.RoadMask[cur] != 0 && net.RoadMask[cur] <= (byte)RoadClass.Primary) high++;
                        int x = cur % w, y = cur / w;
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int nb = ny * w + nx;
                            if (net.RoadMask[nb] != 0 && comp[nb] == 0) { comp[nb] = cid; q.Enqueue(nb); }
                        }
                    }
                    compInfo.Add(new int[] { sz, high });
                }
            }
            int nextComp = compInfo.Count;
            var ufP = new int[nextComp + 512];
            for (int i = 0; i < ufP.Length; i++) ufP[i] = i;
            Func<int, int> ufFind = null;
            ufFind = (x) => { while (x >= 0 && x < ufP.Length && ufP[x] != x) { ufP[x] = ufP[ufP[x]]; x = ufP[x]; } return x; };
            Action<int, int> ufUnion = (a, b) => { a = ufFind(a); b = ufFind(b); if (a != b) ufP[a] = b; };
            Action<List<int>> linkPath = (path) =>
            {
                int baseC = 0;
                for (int q = 0; q < path.Count; q++)
                {
                    int c = path[q]; if (c < 0 || c >= total) continue;
                    int cc = comp[c];
                    if (cc != 0) { if (baseC == 0) baseC = cc; else ufUnion(baseC, cc); }
                }
                if (baseC == 0)
                {
                    baseC = nextComp++;
                    if (baseC >= ufP.Length) Array.Resize(ref ufP, ufP.Length * 2);
                    for (int q = baseC; q < ufP.Length; q++) if (ufP[q] == 0) ufP[q] = q;
                    ufP[baseC] = baseC;
                }
                for (int q = 0; q < path.Count; q++) { int c = path[q]; if (c >= 0 && c < total && comp[c] == 0) comp[c] = baseC; }
            };

            // 8.1 一级道路骨干：主中心与各副中心之间按最小生成树（MST）连通（高速 / 快速路）
            if (plan.CenterX != null && plan.CenterX.Count >= 2 && gen.UseRadialRing)
            {
                int nC = plan.CenterX.Count;
                var cCell = new int[nC];
                for (int k = 0; k < nC; k++) cCell[k] = nearestRoadCell(plan.CenterX[k], plan.CenterY[k], 160);
                var used = new bool[nC]; var bestD = new float[nC]; var fromC = new int[nC];
                for (int k = 0; k < nC; k++) { bestD[k] = float.MaxValue; fromC[k] = -1; }
                bestD[0] = 0f;
                for (int it = 0; it < nC; it++)
                {
                    int v = -1;
                    for (int k = 0; k < nC; k++) if (!used[k] && (v < 0 || bestD[k] < bestD[v])) v = k;
                    if (v < 0) break;
                    used[v] = true;
                    if (it > 0 && fromC[v] >= 0)
                    {
                        int u = fromC[v];
                        int ca = cCell[u], cb = cCell[v];
                        if (ca >= 0 && cb >= 0 && comp[ca] != 0 && comp[cb] != 0 && ufFind(comp[ca]) != ufFind(comp[cb]))
                        {
                            var path = AStar(ctx, ca, cb, roadCost, forbid, null);
                            if (path != null && path.Count >= 2)
                            {
                                addConnectorPath(path, RoadClass.Highway, RoadSkeleton.RadialRing); polys[polys.Count - 1].Function = RoadFunction.MstLink;
                                linkPath(path);
                                net.MstConnectors++;
                            }
                        }
                    }
                    for (int k = 0; k < nC; k++)
                    {
                        if (used[k]) continue;
                        float dx = plan.CenterX[k] - plan.CenterX[v], dy = plan.CenterY[k] - plan.CenterY[v];
                        float d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d < bestD[k]) { bestD[k] = d; fromC[k] = v; }
                    }
                }
            }

            // 8.2 二级道路：交通引力模型（Gravity Model）—— 片区质量 / 距离² 的需求矩阵，按需求从大到小用 A* 连接尚不连通的片区
            if (plan.Zones != null && plan.Zones.Count > 1)
            {
                var zIds = new List<int>(); var zCells = new List<int>(); var zMass = new List<float>();
                for (int zi = 0; zi < plan.Zones.Count; zi++)
                {
                    var z = plan.Zones[zi];
                    if ((int)z.Type < 3 || (int)z.Type > 7 || z.ActualCells <= 0) continue;
                    if (z.SeedX < 0 || z.SeedY < 0 || z.SeedX >= w || z.SeedY >= h) continue;
                    int cell = nearestRoadCell(z.SeedX, z.SeedY, 90);
                    if (cell < 0) continue;
                    zIds.Add(zi); zCells.Add(cell); zMass.Add(z.ActualCells);
                }
                int nz = zIds.Count;
                if (nz >= 2)
                {
                    // 需求对（质量乘积 / 距离²）
                    var pairs = new List<KeyValuePair<float, int>>(nz * nz / 2);
                    for (int a = 0; a < nz; a++)
                    for (int b = a + 1; b < nz; b++)
                    {
                        var za = plan.Zones[zIds[a]]; var zb = plan.Zones[zIds[b]];
                        float dx = za.SeedX - zb.SeedX, dy = za.SeedY - zb.SeedY;
                        float dist2 = dx * dx + dy * dy + 1f;
                        float dem = zMass[a] * zMass[b] / dist2;
                        pairs.Add(new KeyValuePair<float, int>(dem, a * nz + b));
                    }
                    pairs.Sort((x, y) => y.Key.CompareTo(x.Key));
                    int targetLinks = Math.Max(3, Math.Min(12, nz / 3));
                    int madeLinks = 0;
                    for (int pi = 0; pi < pairs.Count && madeLinks < targetLinks; pi++)
                    {
                        int code = pairs[pi].Value; int a = code / nz, b = code % nz;
                        int ca = zCells[a], cb = zCells[b]; if (ca == cb) continue;
                        if (comp[ca] != 0 && comp[cb] != 0 && ufFind(comp[ca]) == ufFind(comp[cb])) continue;
                        var path = AStar(ctx, ca, cb, roadCost, forbid, null);
                        if (path == null || path.Count < 3) continue;
                        var za = plan.Zones[zIds[a]]; var zb = plan.Zones[zIds[b]];
                        int orgOnPath = 0; for (int q = 0; q < path.Count; q++) if (organicOk[path[q]]) orgOnPath++;
                        RoadSkeleton sk = (orgOnPath * 2 > path.Count) ? RoadSkeleton.Organic : RoadSkeleton.Grid;
                        addConnectorPath(path, RoadClass.Primary, sk); polys[polys.Count - 1].Function = RoadFunction.GravityLink;
                        linkPath(path); madeLinks++; net.GravityConnectors++;
                    }
                }
            }

            // 8.3 连通性修复：按路网图连通分量检测，把每个孤立分量用最短通道接到主路网（新增二级连接路），多轮直到连通或无可连分量
            for (int repairPass = 0; repairPass < 4; repairPass++)
            {
                buildMasksAndGraph();
                int repairMade = 0;
                {
                for (int i = 0; i < total; i++) if (net.RoadMask[i] != 0 && !forbid[i] && roadCost[i] > 0.35f) roadCost[i] = 0.35f;
                int nN0 = net.Nodes.Count, nS0 = net.Segments.Count;
                if (nN0 > 0 && nS0 > 0)
                {
                    var uf2 = new int[nN0]; for (int i = 0; i < nN0; i++) uf2[i] = i;
                    Func<int, int> f2 = null;
                    f2 = (x) => { while (uf2[x] != x) { uf2[x] = uf2[uf2[x]]; x = uf2[x]; } return x; };
                    for (int si = 0; si < nS0; si++)
                    {
                        var sg = net.Segments[si];
                        int a = f2(sg.A), b = f2(sg.B); if (a != b) uf2[a] = b;
                    }
                    var rootId = new Dictionary<int, int>();
                    var nodeCid = new int[nN0];
                    var compSize = new List<int>(); compSize.Add(0);
                    for (int i = 0; i < nN0; i++)
                    {
                        int r = f2(i);
                        int id; if (!rootId.TryGetValue(r, out id)) { id = compSize.Count; rootId[r] = id; compSize.Add(0); }
                        nodeCid[i] = id; compSize[id]++;
                    }
                    // 统计每个分量的主导道路等级 / 骨架，连接路继承原分量类型（不再统一画成橙色二级网格路）
                    var clH = new int[compSize.Count]; var clP = new int[compSize.Count]; var clL = new int[compSize.Count];
                    var skCnt = new int[compSize.Count * 5];
                    for (int si = 0; si < nS0; si++)
                    {
                        var sg = net.Segments[si]; int cid = nodeCid[sg.A < nN0 ? sg.A : 0];
                        if (sg.Class == RoadClass.Highway) clH[cid]++; else if (sg.Class == RoadClass.Primary) clP[cid]++; else if (sg.Class == RoadClass.Local) clL[cid]++;
                        int skv = (int)sg.Skeleton; if (skv >= 0 && skv < 5) skCnt[cid * 5 + skv]++;
                    }
                    int mainCid = 1;
                    if (compSize.Count > 2)
                    {
                        // 主分量 = 包含离主中心最近的节点的分量
                        int cn = -1; float cbest = float.MaxValue;
                        for (int i = 0; i < nN0; i++) { float dx = net.Nodes[i].X - mainCX, dy = net.Nodes[i].Y - mainCY; float d = dx * dx + dy * dy; if (d < cbest) { cbest = d; cn = i; } }
                        if (cn >= 0) mainCid = nodeCid[cn];
                        // 多源 BFS：从主分量所有节点格出发，穿过非禁行格，记录前驱用于生成最短连接通道
                        var prev = new int[total]; for (int i = 0; i < total; i++) prev[i] = -2;
                        var distB = new int[total]; for (int i = 0; i < total; i++) distB[i] = -1;
                        var bq = new Queue<int>();
                        for (int i = 0; i < nN0; i++)
                        {
                            if (nodeCid[i] != mainCid) continue;
                            int c = (int)net.Nodes[i].Y * w + (int)net.Nodes[i].X; if (c < 0 || c >= total || forbid[c] || prev[c] != -2) continue;
                            prev[c] = -1; distB[c] = 0; bq.Enqueue(c);
                        }
                        while (bq.Count > 0)
                        {
                            int cur = bq.Dequeue(); int nd = distB[cur] + 1; int x = cur % w, y = cur / w;
                            for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                                int nb = ny * w + nx;
                                if (forbid[nb] || prev[nb] != -2) continue;
                                prev[nb] = cur; distB[nb] = nd; bq.Enqueue(nb);
                            }
                        }
                        var repCell = new int[compSize.Count]; var repDist = new int[compSize.Count]; var repNode = new int[compSize.Count];
                        for (int c = 0; c < compSize.Count; c++) { repCell[c] = -1; repDist[c] = int.MaxValue; repNode[c] = -1; }
                        for (int i = 0; i < nN0; i++)
                        {
                            int cid = nodeCid[i]; if (cid == mainCid) continue;
                            int c = (int)net.Nodes[i].Y * w + (int)net.Nodes[i].X; if (c < 0 || c >= total || distB[c] < 0) continue;
                            if (distB[c] < repDist[cid]) { repDist[cid] = distB[c]; repCell[cid] = c; repNode[cid] = i; }
                        }
                        var order = new List<int>();
                        for (int c = 1; c < compSize.Count; c++) if (c != mainCid && repCell[c] >= 0) order.Add(c);
                        order.Sort((a, b) => compSize[b].CompareTo(compSize[a]));
                        int made = 0, limit = Math.Min(6000, order.Count);
                        for (int oi = 0; oi < limit; oi++)
                        {
                            int cid = order[oi];
                            int startC = repCell[cid];
                            var path = new List<int>();
                            int cur = startC; int guard2 = 0;
                            while (cur >= 0 && guard2++ < total) { path.Add(cur); if (prev[cur] < 0) break; cur = prev[cur]; }
                            path.Reverse();
                            if (path.Count < 2) continue;
                            RoadClass repCls = clL[cid] >= clP[cid] && clL[cid] >= clH[cid] ? RoadClass.Local : RoadClass.Primary;
                            int bestSk = 2, bestSkN = -1;
                            for (int skv = 1; skv <= 4; skv++) { int cnt = skCnt[cid * 5 + skv]; if (cnt > bestSkN) { bestSkN = cnt; bestSk = skv; } }
                            // 放射快速路 / 有机型等骨架统计口径保持不变：连接路使用原分量的主导骨架（默认网格型）
                            addConnectorPath(path, repCls, (RoadSkeleton)bestSk);
                            made++; repairMade++; net.ConnectorRoads++;
                        }
                    }
                }
                }
                if (repairMade == 0) break;
            }

            // 8.4 单连通保证：对多轮修复后仍无法与主路网相连的孤立分量（被海洋 / 湖泊 / 陡坡等禁行区完全隔开的陆地小岛），
            // 移除其上的道路折线，确保最终道路网络（一级 / 二级 / 三级、四种骨架）是单一连通分量，不留下游离路网。
            {
                buildMasksAndGraph();
                var comp3 = new int[total]; var cq3 = new Queue<int>(); int cid3 = 0;
                var csz3 = new List<int>(); csz3.Add(0);
                for (int i = 0; i < total; i++)
                {
                    if (net.RoadMask[i] == 0 || comp3[i] != 0) continue;
                    cid3++; int sz = 0; comp3[i] = cid3; cq3.Enqueue(i);
                    while (cq3.Count > 0)
                    {
                        int cur = cq3.Dequeue(); sz++; int x = cur % w, y = cur / w;
                        for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                            int nb = ny * w + nx;
                            if (net.RoadMask[nb] != 0 && comp3[nb] == 0) { comp3[nb] = cid3; cq3.Enqueue(nb); }
                        }
                    }
                    csz3.Add(sz);
                }
                int main3 = 0, mainSz3 = 0;
                for (int c = 1; c <= cid3; c++) if (csz3[c] > mainSz3) { mainSz3 = csz3[c]; main3 = c; }
                if (main3 > 0 && cid3 > 1)
                {
                    for (int i = 0; i < total; i++) if (net.RoadMask[i] != 0 && comp3[i] != main3) net.RemovedIsolatedCells++;
                    polys.RemoveAll(p => p.Cells.Count == 0 || comp3[p.Cells[0]] != main3);
                }
                else if (main3 > 0)
                {
                    // 已全部连通
                }
            }
            buildMasksAndGraph();

            // ==================== 9. 指标评估：连通分量 / 中心性 / 流量 / 可达性 ====================
            if (progress != null) progress(0.92f, "路网指标与交通仿真");
            int zoneCount = plan.Zones != null ? plan.Zones.Count : 0;
            Action analyze = () =>
            {
                int nN = net.Nodes.Count, nS = net.Segments.Count;
                if (net.ZoneAccessibility == null || net.ZoneAccessibility.Length != zoneCount) { net.ZoneAccessibility = new float[zoneCount]; net.ZoneValueFactor = new float[zoneCount]; }
                if (nN == 0 || nS == 0)
                {
                    net.ComponentCount = 0; net.AvgCentrality = 0f; net.AvgAccessibility = 0f; net.CongestedSegments = 0;
                    for (int zi = 0; zi < zoneCount; zi++) { net.ZoneAccessibility[zi] = -1f; net.ZoneValueFactor[zi] = 0.6f; }
                    return;
                }
                // 邻接表（无向）
                int m2 = nS * 2;
                var head = new int[nN]; for (int i = 0; i < nN; i++) head[i] = -1;
                var to = new int[m2]; var nxt = new int[m2]; var eSeg = new int[m2]; int ec = 0;
                Action<int, int, int> addEdge = (u, v, si) => { to[ec] = v; eSeg[ec] = si; nxt[ec] = head[u]; head[u] = ec++; };
                for (int si = 0; si < nS; si++) { var sg = net.Segments[si]; if (sg.A == sg.B) continue; addEdge(sg.A, sg.B, si); addEdge(sg.B, sg.A, si); }
                // 连通分量（节点级）
                var nodeComp = new int[nN]; for (int i = 0; i < nN; i++) nodeComp[i] = -1;
                var qb = new int[nN]; int compCount = 0, largest = 0;
                for (int s0 = 0; s0 < nN; s0++)
                {
                    if (nodeComp[s0] >= 0) continue;
                    compCount++; int qh = 0, qt = 0, cnt = 0; qb[qt++] = s0; nodeComp[s0] = compCount;
                    while (qh < qt) { int v = qb[qh++]; cnt++; for (int e = head[v]; e >= 0; e = nxt[e]) { int wv = to[e]; if (nodeComp[wv] < 0) { nodeComp[wv] = compCount; qb[qt++] = wv; } } }
                    if (cnt > largest) largest = cnt;
                }
                net.ComponentCount = compCount;
                net.IsolatedComponents = Math.Max(0, compCount - 1); // 以图论分量数为准（单连通时为 0）
                // 节点中心性：采样 Brandes betweenness（最多 64 个源点）
                var cent = new double[nN];
                int S = Math.Min(nN, 64);
                if (nN > 1 && S > 0)
                {
                    var dist = new int[nN]; var sigma = new double[nN]; var delta = new double[nN];
                    var que = new int[nN]; var stk = new int[nN];
                    for (int sk2 = 0; sk2 < S; sk2++)
                    {
                        int s = (int)((long)sk2 * nN / S);
                        for (int i = 0; i < nN; i++) { dist[i] = -1; sigma[i] = 0; delta[i] = 0; }
                        int qh = 0, qt = 0, stTop = 0;
                        dist[s] = 0; sigma[s] = 1; que[qt++] = s;
                        while (qh < qt)
                        {
                            int v = que[qh++]; stk[stTop++] = v;
                            for (int e = head[v]; e >= 0; e = nxt[e])
                            {
                                int wv = to[e];
                                if (dist[wv] < 0) { dist[wv] = dist[v] + 1; que[qt++] = wv; }
                                if (dist[wv] == dist[v] + 1) sigma[wv] += sigma[v];
                            }
                        }
                        for (int i = stTop - 1; i >= 0; i--)
                        {
                            int v = stk[i];
                            for (int e = head[v]; e >= 0; e = nxt[e])
                            {
                                int wv = to[e];
                                if (dist[wv] == dist[v] + 1) delta[v] += (sigma[v] / Math.Max(1e-9, sigma[wv])) * (1.0 + delta[wv]);
                            }
                            if (v != s) cent[v] += delta[v];
                        }
                    }
                    double norm = Math.Max(1.0, (double)S * (nN - 1));
                    double sumC = 0;
                    for (int i = 0; i < nN; i++) { float cv = (float)(cent[i] / norm * 2.0); net.Nodes[i].Centrality = cv; sumC += cv; }
                    net.AvgCentrality = (float)(sumC / nN);
                }
                // 主中心节点与片区节点
                int centerNode = -1; float bestCD = float.MaxValue;
                for (int i = 0; i < nN; i++) { var nd = net.Nodes[i]; float dx = nd.X - mainCX, dy = nd.Y - mainCY; float d = dx * dx + dy * dy; if (d < bestCD) { bestCD = d; centerNode = i; } }
                for (int si = 0; si < nS; si++) { net.Segments[si].Flow = 0f; net.Segments[si].Congested = false; }
                if (centerNode >= 0)
                {
                    // 从主中心做一次加权 Dijkstra（按道路等级加权行程时间），得到最短路树
                    var distT = new float[nN]; var parNode = new int[nN]; var parSeg = new int[nN];
                    for (int i = 0; i < nN; i++) { distT[i] = float.MaxValue; parNode[i] = -1; parSeg[i] = -1; }
                    var heap = new FHeap();
                    distT[centerNode] = 0f; heap.Push(0f, centerNode);
                    while (heap.Count > 0)
                    {
                        int c; float f; if (!heap.Pop(out c, out f)) break;
                        if (f > distT[c] + 1e-4f) continue;
                        for (int e = head[c]; e >= 0; e = nxt[e])
                        {
                            int wv = to[e]; var sg = net.Segments[eSeg[e]];
                            float wgt = sg.Length * (sg.Class == RoadClass.Highway ? 0.5f : sg.Class == RoadClass.Primary ? 0.8f : 1.3f);
                            float nd = distT[c] + wgt;
                            if (nd < distT[wv]) { distT[wv] = nd; parNode[wv] = c; parSeg[wv] = eSeg[e]; heap.Push(nd, wv); }
                        }
                    }
                    var zoneNode = new int[zoneCount];
                    double sumAcc = 0; int accN = 0;
                    var zRaw = new float[zoneCount];
                    for (int zi = 0; zi < zoneCount; zi++)
                    {
                        var z = plan.Zones[zi];
                        int best = -1; float bd = float.MaxValue;
                        for (int i = 0; i < nN; i++) { var nd = net.Nodes[i]; float dx = nd.X - z.SeedX, dy = nd.Y - z.SeedY; float d = dx * dx + dy * dy; if (d < bd) { bd = d; best = i; } }
                        zoneNode[zi] = best;
                        if (best < 0 || distT[best] >= float.MaxValue * 0.5f) { zRaw[zi] = -1f; net.ZoneAccessibility[zi] = -1f; continue; }
                        zRaw[zi] = distT[best]; net.ZoneAccessibility[zi] = distT[best]; sumAcc += distT[best]; accN++;
                        float mass = Math.Max(1f, z.ActualCells / 2000f);
                        int cur = best, guard2 = 0;
                        while (cur >= 0 && parNode[cur] >= 0 && guard2++ < nN)
                        {
                            int si = parSeg[cur]; if (si >= 0 && si < nS) net.Segments[si].Flow += mass;
                            cur = parNode[cur];
                        }
                    }
                    net.AvgAccessibility = accN > 0 ? (float)(sumAcc / accN) : 0f;
                    float avgD = net.AvgAccessibility > 0 ? net.AvgAccessibility : 1f;
                    for (int zi = 0; zi < zoneCount; zi++)
                    {
                        float d = zRaw[zi];
                        net.ZoneValueFactor[zi] = d < 0f ? 0.6f : Math.Max(0.6f, Math.Min(1.4f, avgD / (0.4f * avgD + 0.6f * Math.Max(1f, d))));
                    }
                }
                int cong = 0;
                for (int si = 0; si < nS; si++)
                {
                    var sg = net.Segments[si];
                    float cap = sg.Class == RoadClass.Highway ? 90f : sg.Class == RoadClass.Primary ? 28f : 9f;
                    if (sg.Flow > cap) { sg.Congested = true; cong++; }
                }
                net.CongestedSegments = cong;
            };
            analyze();

            // 拥堵优化：被判定拥堵的三级支路折线升级为二级道路（最多 48 条），再重建并重新评估
            {
                var polyCong = new int[polys.Count];
                for (int si = 0; si < net.Segments.Count; si++)
                {
                    var sg = net.Segments[si];
                    if (sg.Congested && sg.PolyIndex >= 0 && sg.PolyIndex < polys.Count) polyCong[sg.PolyIndex]++;
                }
                int up = 0;
                for (int pi = 0; pi < polys.Count && up < 48; pi++)
                {
                    if (polys[pi].Class == RoadClass.Local && polyCong[pi] > 0) { polys[pi].Class = RoadClass.Primary; up++; }
                }
                net.ClassUpgrades = up;
                if (up > 0) { buildMasksAndGraph(); analyze(); }
            }

            // ---------- 街区尺度反馈：过大街区（>25 公顷）自动回灌补路（最多 2 轮，每轮最多 36 条），再重建 / 重新评估 ----------
            for (int fbRound = 0; fbRound < 2; fbRound++)
            {
                buildMasksAndGraph();
                var fbOk = new bool[total];
                for (int i = 0; i < total; i++) if (!forbid[i] && ((plan.LandUse[i] >= 3 && plan.LandUse[i] <= 7) || net.RoadMask[i] != 0)) fbOk[i] = true;
                var seenF = new bool[total]; var inBlk = new bool[total]; var parF = new int[total];
                var fq = new Queue<int>();
                int addedF = 0; int fbPolyBefore = polys.Count;
                for (int i = 0; i < total && addedF < 36; i++)
                {
                    byte lu0 = plan.LandUse[i];
                    if (lu0 < 3 || lu0 > 7 || forbid[i] || net.RoadMask[i] != 0 || seenF[i]) continue;
                    var qarr = new List<int>(256) { i }; seenF[i] = true; fq.Enqueue(i);
                    while (fq.Count > 0)
                    {
                        int cur = fq.Dequeue(); int x = cur % w, y = cur / w;
                        int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                        for (int q = 0; q < 4; q++)
                        {
                            int n2 = nb[q]; if (n2 < 0 || net.RoadMask[n2] != 0 || forbid[n2] || seenF[n2]) continue;
                            byte lu2 = plan.LandUse[n2]; if (lu2 < 3 || lu2 > 7) continue;
                            seenF[n2] = true; qarr.Add(n2); fq.Enqueue(n2);
                        }
                    }
                    if (qarr.Count <= 2500) continue; // 只反馈过大街区
                    var bnd = new List<int>();
                    for (int q = 0; q < qarr.Count; q++)
                    {
                        int c = qarr[q]; int x = c % w, y = c / w;
                        int[] nb = { x > 0 ? c - 1 : -1, x < w - 1 ? c + 1 : -1, y > 0 ? c - w : -1, y < h - 1 ? c + w : -1 };
                        for (int k = 0; k < 4; k++) if (nb[k] >= 0 && net.RoadMask[nb[k]] != 0) { bnd.Add(c); break; }
                    }
                    if (bnd.Count < 2) continue;
                    // 取两个相距最远的边界格 A、B，在街区内 BFS 得到穿越街区的路径
                    int A = bnd[0], B = bnd[bnd.Count - 1]; float bestD = -1f;
                    for (int q = 0; q < bnd.Count; q++)
                    {
                        int ca = bnd[q]; float dx = (ca % w) - (A % w), dy = (ca / w) - (A / w); float d2 = dx * dx + dy * dy;
                        if (d2 > bestD) { bestD = d2; B = ca; }
                    }
                    if (A == B) continue;
                    for (int q = 0; q < qarr.Count; q++) { inBlk[qarr[q]] = true; parF[qarr[q]] = -2; }
                    parF[A] = -1; fq.Enqueue(A);
                    while (fq.Count > 0)
                    {
                        int cur = fq.Dequeue(); if (cur == B) break; int x = cur % w, y = cur / w;
                        int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                        for (int k = 0; k < 4; k++) { int n2 = nb[k]; if (n2 < 0 || !inBlk[n2] || parF[n2] != -2) continue; parF[n2] = cur; fq.Enqueue(n2); }
                    }
                    for (int q = 0; q < qarr.Count; q++) inBlk[qarr[q]] = false;
                    if (parF[B] == -2) continue;
                    var line = new List<int>();
                    int cur2 = B, guardF = 0;
                    while (cur2 >= 0 && guardF++ < qarr.Count + 4) { line.Add(cur2); if (cur2 == A) break; cur2 = parF[cur2]; }
                    line.Reverse();
                    if (line.Count < 4) continue;
                    // 两端延伸到相邻已有道路格，保证新路两端都接入路网
                    int aRoad = -1, bRoad = -1;
                    int ax = A % w, ay = A / w, bx = B % w, by = B / w;
                    int[] na = { ax > 0 ? A - 1 : -1, ax < w - 1 ? A + 1 : -1, ay > 0 ? A - w : -1, ay < h - 1 ? A + w : -1 };
                    int[] nbb = { bx > 0 ? B - 1 : -1, bx < w - 1 ? B + 1 : -1, by > 0 ? B - w : -1, by < h - 1 ? B + w : -1 };
                    for (int k = 0; k < 4; k++) if (na[k] >= 0 && net.RoadMask[na[k]] != 0) { aRoad = na[k]; break; }
                    for (int k = 0; k < 4; k++) if (nbb[k] >= 0 && net.RoadMask[nbb[k]] != 0) { bRoad = nbb[k]; break; }
                    if (aRoad >= 0) line[0] = aRoad;
                    if (bRoad >= 0) line[line.Count - 1] = bRoad;
                    line = CatmullRomRasterize(line, w, h, fbOk, forbid, 85f);
                    if (line.Count < 3) continue;
                    int orgCnt = 0, gridCnt = 0;
                    for (int q = 0; q < line.Count; q++) { int c = line[q]; if (c >= 0 && c < total) { if (organicOk[c]) orgCnt++; else if (gridZone[c]) gridCnt++; } }
                    RoadSkeleton skF = orgCnt > gridCnt ? RoadSkeleton.Organic : RoadSkeleton.Grid;
                    polys.Add(new Poly { Cells = line, Class = RoadClass.Local, Skeleton = skF, Function = skF == RoadSkeleton.Organic ? RoadFunction.OrganicLocal : RoadFunction.GridLocal });
                    addedF++;
                }
                if (addedF == 0) break;
                buildMasksAndGraph(); analyze();
                if (net.ComponentCount > 1)
                {
                    // 反馈补路若影响连通性（极少见），回退本轮补路，保证最终路网仍单一连通
                    if (polys.Count > fbPolyBefore) polys.RemoveRange(fbPolyBefore, polys.Count - fbPolyBefore);
                    buildMasksAndGraph(); analyze(); break;
                }
            }

            // ---------- 最终指标：分区道路覆盖率 + 街区尺度（非道路城市建设用地连通块） ----------
            {
                float[] targets = new float[9];
                targets[(byte)LandUse.OldTown] = 0.10f; targets[(byte)LandUse.Commercial] = 0.09f; targets[(byte)LandUse.Residential] = 0.08f;
                targets[(byte)LandUse.Public] = 0.07f; targets[(byte)LandUse.Industrial] = 0.055f; targets[(byte)LandUse.Undeveloped] = 0.03f;
                var landCnt = new int[9]; var roadCnt = new int[9];
                for (int i = 0; i < total; i++) { byte lu = plan.LandUse[i]; if (lu >= 1 && lu <= 7 && !forbid[i]) { landCnt[lu]++; if (net.RoadMask[i] != 0) roadCnt[lu]++; } }
                for (int r = 0; r < 9; r++) { net.RegionTargetRatio[r] = targets[r]; net.RegionRoadRatio[r] = landCnt[r] > 0 ? roadCnt[r] / (float)landCnt[r] : 0f; }
                // 逐格密度目标 + 实际局部道路密度（半径约半个三级网格间距的积分图窗口）
                net.DensityTargetMap = new byte[total]; net.DensityActualMap = new byte[total];
                for (int i = 0; i < total; i++) { byte lu = plan.LandUse[i]; if (lu >= 1 && lu <= 7) net.DensityTargetMap[i] = (byte)Math.Min(255, (int)Math.Round(targets[lu] * 255f)); }
                {
                    int iw = w + 1; var integ = new int[iw * (h + 1)];
                    for (int y = 0; y < h; y++)
                    {
                        int rowSum = 0;
                        for (int x = 0; x < w; x++) { rowSum += net.RoadMask[y * w + x] != 0 ? 1 : 0; integ[(y + 1) * iw + (x + 1)] = integ[y * iw + (x + 1)] + rowSum; }
                    }
                    int rad = Math.Max(3, (int)(gen.LocalGridSpacing * unit * 0.45f));
                    for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        byte lu = plan.LandUse[y * w + x]; if (lu < 1 || lu > 7) continue;
                        int x0 = Math.Max(0, x - rad), x1 = Math.Min(w - 1, x + rad), y0 = Math.Max(0, y - rad), y1 = Math.Min(h - 1, y + rad);
                        int sum = integ[(y1 + 1) * iw + (x1 + 1)] - integ[y0 * iw + (x1 + 1)] - integ[(y1 + 1) * iw + x0] + integ[y0 * iw + x0];
                        int area = (x1 - x0 + 1) * (y1 - y0 + 1);
                        net.DensityActualMap[y * w + x] = (byte)Math.Min(255, (int)Math.Round(sum * 255f / Math.Max(1, area)));
                    }
                }
                var seenBlk = new bool[total]; var bq = new Queue<int>();
                int blocks = 0, small = 0, large = 0; double areaSum = 0;
                for (int i = 0; i < total; i++)
                {
                    byte lu = plan.LandUse[i];
                    if (lu < 3 || lu > 7 || forbid[i] || net.RoadMask[i] != 0 || seenBlk[i]) continue;
                    int qh = 0, qt = 1; var qarr = new List<int>(128) { i }; seenBlk[i] = true;
                    while (qh < qt)
                    {
                        int cur = qarr[qh++]; int x = cur % w, y = cur / w;
                        int[] nb = { x > 0 ? cur - 1 : -1, x < w - 1 ? cur + 1 : -1, y > 0 ? cur - w : -1, y < h - 1 ? cur + w : -1 };
                        for (int q = 0; q < 4; q++)
                        {
                            int n2 = nb[q]; if (n2 < 0 || net.RoadMask[n2] != 0 || forbid[n2] || seenBlk[n2]) continue;
                            byte lu2 = plan.LandUse[n2]; if (lu2 < 3 || lu2 > 7) continue;
                            seenBlk[n2] = true; qarr.Add(n2); qt++;
                        }
                    }
                    if (qarr.Count < 4) continue;
                    blocks++; areaSum += qarr.Count;
                    if (qarr.Count < 20) small++;        // < 0.2 公顷
                    if (qarr.Count > 2500) large++;      // > 25 公顷（街区过大，需继续细分）
                }
                net.BlockCount = blocks; net.SmallBlocks = small; net.LargeBlocks = large;
                net.AvgBlockAreaM2 = blocks > 0 ? (float)(areaSum / blocks * 100.0) : 0f;
            }
            net.RecomputeStats();
            if (progress != null) progress(1.0f, "完成");
            return net;
        }

        // 将格子折线做 Chaikin 曲线细分（2 次）并重新栅格化回 8 邻域连续格子，消除阶梯形 / 连续直角转弯；
        // 若平滑后的路径离开允许区域或端点丢失，则退回原折线。
        private static List<int> ChaikinRasterize(List<int> cells, int w, int h, bool[] okMask, bool[] forbidMask)
        {
            if (cells == null || cells.Count < 4) return cells;
            int n = cells.Count;
            var px = new List<float>(n * 4); var py = new List<float>(n * 4);
            for (int i = 0; i < n; i++) { px.Add(cells[i] % w + 0.5f); py.Add(cells[i] / w + 0.5f); }
            for (int it = 0; it < 2; it++)
            {
                int m = px.Count; if (m < 3) break;
                var nx = new List<float>(m * 2); var ny = new List<float>(m * 2);
                nx.Add(px[0]); ny.Add(py[0]);
                for (int i = 0; i < m - 1; i++)
                {
                    nx.Add(0.75f * px[i] + 0.25f * px[i + 1]); ny.Add(0.75f * py[i] + 0.25f * py[i + 1]);
                    nx.Add(0.25f * px[i] + 0.75f * px[i + 1]); ny.Add(0.25f * py[i] + 0.75f * py[i + 1]);
                }
                nx.Add(px[m - 1]); ny.Add(py[m - 1]);
                px = nx; py = ny;
            }
            var res = new List<int>(cells.Count);
            int lastCell = cells[0]; res.Add(lastCell);
            float curPx = px[0], curPy = py[0];
            for (int i = 1; i < px.Count; i++)
            {
                float tx = px[i], ty = py[i];
                float dx = tx - curPx, dy = ty - curPy;
                float dist = (float)Math.Sqrt(dx * dx + dy * dy);
                int steps = Math.Max(1, (int)Math.Ceiling(dist / 0.8f));
                for (int st = 1; st <= steps; st++)
                {
                    float t = st / (float)steps;
                    int ix = MathfRound(curPx + dx * t), iy = MathfRound(curPy + dy * t);
                    if (ix < 0 || iy < 0 || ix >= w || iy >= h) return cells;
                    int c = iy * w + ix;
                    if (!okMask[c] || forbidMask[c]) return cells; // 平滑后越界 → 用原折线
                    if (c == lastCell) continue;
                    int lx = lastCell % w, ly = lastCell / w;
                    if (Math.Abs(lx - ix) > 1 || Math.Abs(ly - iy) > 1) return cells; // 出现跳格 → 退回原折线
                    res.Add(c); lastCell = c;
                }
                curPx = tx; curPy = ty;
            }
            if (res.Count < 3) return cells;
            // 保证首尾端点与原来的道路连接格一致（便于与已有道路合并 / 交叉）
            if (res[0] != cells[0] || res[res.Count - 1] != cells[n - 1])
            {
                if (!okMask[cells[0]] || !okMask[cells[n - 1]]) return cells;
                if (res[0] != cells[0]) { int lx0 = res[0] % w, ly0 = res[0] / w; if (Math.Abs(lx0 - cells[0] % w) > 1 || Math.Abs(ly0 - cells[0] / w) > 1) return cells; res.Insert(0, cells[0]); }
                int lx1 = res[res.Count - 1] % w, ly1 = res[res.Count - 1] / w;
                if (lx1 != cells[n - 1] % w || ly1 != cells[n - 1] / w)
                {
                    if (Math.Abs(lx1 - cells[n - 1] % w) > 1 || Math.Abs(ly1 - cells[n - 1] / w) > 1) return cells;
                    res.Add(cells[n - 1]);
                }
            }
            return res;
        }

        // Catmull-Rom 样条平滑 + 曲率检查后栅格化：控制点每隔若干格取一个，生成连续曲线；
        // 若曲线离开允许区域 / 端点丢失 / 出现超过曲率上限的急转，自动退回 Chaikin 结果。
        private static List<int> CatmullRomRasterize(List<int> cells, int w, int h, bool[] okMask, bool[] forbidMask, float maxTurnDeg)
        {
            if (cells == null || cells.Count < 5) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
            int n = cells.Count;
            int cpStep = Math.Max(1, n / 8);
            var cpx = new List<float>(); var cpy = new List<float>();
            for (int i = 0; i < n; i += cpStep) { cpx.Add(cells[i] % w + 0.5f); cpy.Add(cells[i] / w + 0.5f); }
            if ((n - 1) % cpStep != 0) { cpx.Add(cells[n - 1] % w + 0.5f); cpy.Add(cells[n - 1] / w + 0.5f); }
            int m = cpx.Count; if (m < 4) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
            var px = new List<float>(m * 8); var py = new List<float>(m * 8);
            for (int i = 0; i < m - 1; i++)
            {
                int i0 = Math.Max(0, i - 1), i1 = i, i2 = i + 1, i3 = Math.Min(m - 1, i + 2);
                float x0 = cpx[i0], y0 = cpy[i0], x1 = cpx[i1], y1 = cpy[i1], x2 = cpx[i2], y2 = cpy[i2], x3 = cpx[i3], y3 = cpy[i3];
                float segLen = (float)Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1));
                int steps = Math.Max(4, (int)Math.Ceiling(segLen / 0.8f));
                for (int k = 0; k < steps; k++)
                {
                    float t = k / (float)steps, t2 = t * t, t3 = t2 * t;
                    float rx = 0.5f * ((2f * x1) + (-x0 + x2) * t + (2f * x0 - 5f * x1 + 4f * x2 - x3) * t2 + (-x0 + 3f * x1 - 3f * x2 + x3) * t3);
                    float ry = 0.5f * ((2f * y1) + (-y0 + y2) * t + (2f * y0 - 5f * y1 + 4f * y2 - y3) * t2 + (-y0 + 3f * y1 - 3f * y2 + y3) * t3);
                    px.Add(rx); py.Add(ry);
                }
            }
            px.Add(cpx[m - 1]); py.Add(cpy[m - 1]);
            var res = new List<int>(n + 8) { cells[0] };
            int lastCell = cells[0];
            for (int i = 1; i < px.Count; i++)
            {
                int ix = MathfRound(px[i]), iy = MathfRound(py[i]);
                if (ix < 0 || iy < 0 || ix >= w || iy >= h) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
                int c = iy * w + ix;
                if (!okMask[c] || forbidMask[c]) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
                if (c == lastCell) continue;
                int lx = lastCell % w, ly = lastCell / w;
                if (Math.Abs(lx - ix) > 1 || Math.Abs(ly - iy) > 1) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
                res.Add(c); lastCell = c;
            }
            if (res.Count < 4 || res[res.Count - 1] != cells[n - 1] || res[0] != cells[0]) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
            // 曲率检查：每隔约 4 格计算方向变化，超过等级转角上限则退回 Chaikin（更平缓）
            float maxTurn = maxTurnDeg * 3.1415927f / 180f;
            int prevDir = -1; int prevIdx = 0;
            for (int i = 4; i < res.Count; i += 4)
            {
                int dx = res[i] % w - res[prevIdx] % w, dy = res[i] / w - res[prevIdx] / w;
                if (dx == 0 && dy == 0) continue;
                int dir = (int)((Math.Atan2(dy, dx) + 6.2831853) / 0.7853982f) & 15;
                if (prevDir >= 0)
                {
                    int dd = Math.Abs(dir - prevDir); if (dd > 8) dd = 16 - dd;
                    if (dd * 0.7853982f > maxTurn) return ChaikinRasterize(cells, w, h, okMask, forbidMask);
                }
                prevDir = dir; prevIdx = i;
            }
            return res;
        }

        private static int MathfRound(float v) { return (int)Math.Round(v); }
    }
}
