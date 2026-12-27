using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RealEstateDemo.Core
{
    public enum SidewalkSurface : byte { Paving = 0, StoneOldTown = 1, BrickOldTown = 2, WaterfrontBoardwalk = 3, SharedStreet = 4, ConcreteIndustrial = 5 }

    public class SidewalkProp
    {
        public string Kind;      // Lamp / TreePit / TrashCan / Bench / BusStop
        public float X, Y;       // 米
        public float RotationDeg;
        public int Side;         // -1 左 / +1 右
    }

    public class SidewalkSegment
    {
        public int Id;
        public int RoadSegmentIndex;
        public RoadClass Class;
        public RoadSkeleton Skeleton;
        public byte Region;
        public SidewalkSurface Surface;
        public float CarriageWidthM, SidewalkWidthM, CurbHeightM, LengthM;
        public bool SharedStreet, WaterfrontPromenade, HasGreenbelt, HasBikeLane, HasLamps;
        public string MaterialName;
        public List<GeoPoint> Centerline = new List<GeoPoint>();   // 车行道中心线（米）
        public List<GeoPoint> LeftInner = new List<GeoPoint>();
        public List<GeoPoint> LeftOuter = new List<GeoPoint>();
        public List<GeoPoint> RightInner = new List<GeoPoint>();
        public List<GeoPoint> RightOuter = new List<GeoPoint>();
        public List<SidewalkProp> Props = new List<SidewalkProp>();
    }

    public class SidewalkIntersection
    {
        public int Id;
        public int RoadNodeId;
        public int ClusterId;     // 路口聚类编号（同一物理路口的所有 Road Graph 节点归为一个聚类）
        public int Degree;        // 接入方向数
        public float X, Y;        // 路口质心（米）
        public float RadiusM;
        public RoadClass MaxClass;
        public List<GeoPoint> Boundary = new List<GeoPoint>(); // 路口沥青铺面 = 各接入方向剪断处人行道外角点 + 节点 的凸包（米）
        public List<List<GeoPoint>> SidewalkPads = new List<List<GeoPoint>>(); // 路口转角人行道垫（沿凸包转角边，衔接相邻方向人行道）
        public List<List<GeoPoint>> CurbStrips = new List<List<GeoPoint>>();   // 转角路缘石带（沿凸包转角边外扩 0.3m）
        public List<List<GeoPoint>> Crosswalks = new List<List<GeoPoint>>(); // 斑马线条纹（每条纹一个四边形）
        public List<List<GeoPoint>> StopLines = new List<List<GeoPoint>>();  // 停止线（每个接入方向一条，只画来车半幅）
        public List<GeoPoint> CurbRamps = new List<GeoPoint>(); // 无障碍坡道位置
        public bool HasCrosswalk, HasCurbRamp;
    }

    public class SidewalkPlan
    {
        public int Width, Height, Seed;
        public List<SidewalkSegment> Segments = new List<SidewalkSegment>();
        public List<SidewalkIntersection> Intersections = new List<SidewalkIntersection>();
        public float TotalLengthM, AvgSidewalkWidthM;
        public int SharedStreetCount, WaterfrontCount, PropCount, LampCount, TreePitCount, CrosswalkCount;
        public int RebuiltObjectCount; // 最近一次局部重建更新的人行道 / 路口对象数

        public int[] PropCountByKind = new int[5]; // Lamp / TreePit / TrashCan / Bench / BusStop
        private const int SwMagic = 0x53574B4C; // SWKL
        public string ToJson()
        {
            var sb = new StringBuilder(1 << 19);
            sb.Append("{\"seed\":").Append(Seed).Append(",\"segments\":").Append(Segments.Count).Append(",\"intersections\":").Append(Intersections.Count).Append(",\"props\":").Append(PropCount);
            sb.Append(",\"totalLength\":").Append(TotalLengthM.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"data\":[");
            for (int i = 0; i < Segments.Count; i++)
            {
                var s = Segments[i]; if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(s.Id).Append(",\"class\":\"").Append(s.Class).Append("\",\"surface\":\"").Append(s.Surface).Append("\",\"width\":").Append(s.SidewalkWidthM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"length\":").Append(s.LengthM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"shared\":").Append(s.SharedStreet ? "true" : "false").Append(",\"waterfront\":").Append(s.WaterfrontPromenade ? "true" : "false").Append(",\"props\":").Append(s.Props.Count).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }
        public void SaveJson(string path) { File.WriteAllText(path, ToJson(), Encoding.UTF8); }
    }

    // 独立人行道模块：读取 Road Graph → 按路口聚类统一处理交叉口（一个物理路口 = 一个整体轮廓）→ 生成路段车行道 / 人行道 / 路缘石 / 设施，
    // 路口内由凸包沥青铺面 + 每方向条纹斑马线 / 停止线 / 坡道统一覆盖；支持按区域增量重建。
    public static class SidewalkGenerator
    {
        const float CellM = 10f;

        // 路口接入方向（某条路段在路口剪断后的端部）
        private class JunctionArm
        {
            public float Px, Py, Dx, Dy;          // 剪断点（米）与向外方向
            public float W;                       // 车行道宽（米）
            public float Len;                     // 剪断后路段长度（米）
            public float Ax, Ay, Bx, By;          // 剪断处人行道外角点（左 / 右）
            public float Aix, Aiy, Bix, Biy;      // 剪断处人行道内角点（左 / 右，即车行道边 + 0.25m 路缘）
            public RoadClass Class;
        }

        private struct HullEntry { public int Arm, Side; public GeoPoint Outer; }

        // 路口拓扑：交叉口节点聚类（多折线交汇常产生相距 1~2 格的多个节点，合并为一个路口处理）
        private class JunctionTopology
        {
            public int NodeCount, ClusterCount;
            public bool[] IsInter;
            public int[] NodeCluster;      // -1 = 非交叉口节点
            public List<int>[] ClusterNodes;
            public float[] NodeXm, NodeYm; // 米
            public float[] NodeTrim;       // 节点路口裁剪半径（最大相邻车行道半宽 + 2.5m）
        }

        public static SidewalkPlan Generate(ProceduralTerrain terrain, CityPlan plan, RoadNetwork roads, int seed = 0, Action<float, string> progress = null)
        {
            var res = new SidewalkPlan { Width = terrain != null ? terrain.Width : 0, Height = terrain != null ? terrain.Height : 0, Seed = seed };
            if (roads == null || roads.Segments == null) return res;
            if (progress != null) progress(0.05f, "人行道：读取道路中心线 / 宽度 / 等级");
            var top = BuildTopology(roads);
            int nS = roads.Segments.Count;
            var builtMark = new bool[nS];
            for (int i = 0; i < nS; i++)
            {
                if (progress != null && (i % Math.Max(1, nS / 20)) == 0) progress(0.05f + 0.70f * i / Math.Max(1, nS), "人行道边界 " + i + "/" + nS);
                var seg = roads.Segments[i];
                int cA = NodeClusterOf(top, seg.A), cB = NodeClusterOf(top, seg.B);
                if (cA >= 0 && cA == cB) continue; // 同一路口内部连接段：不单独生成，由路口整体铺面覆盖，避免残留尖角 / 白条
                float carriage = CarriageWidth(seg);
                float ownTrim = carriage * 0.5f + 2.5f;
                var sw = BuildSegment(seg, i, plan, terrain, roads, cA >= 0 ? ownTrim : 0f, cB >= 0 ? ownTrim : 0f);
                if (sw != null) { res.Segments.Add(sw); builtMark[i] = true; }
            }
            if (progress != null) progress(0.84f, "交叉口统一轮廓 / 路缘石 / 斑马线 / 停止线 / 坡道");
            if (top.ClusterCount > 0)
            {
                var arms = new List<JunctionArm>[top.ClusterCount]; var stubs = new List<GeoPoint>[top.ClusterCount];
                for (int c = 0; c < top.ClusterCount; c++) { arms[c] = new List<JunctionArm>(8); stubs[c] = new List<GeoPoint>(4); }
                CollectArms(top, roads, res.Segments, builtMark, arms, stubs);
                for (int c = 0; c < top.ClusterCount; c++)
                {
                    var it = BuildClusterIntersection(c, top, arms, stubs);
                    if (it != null) res.Intersections.Add(it);
                }
            }
            FinalizeStats(res);
            if (progress != null) progress(1.0f, "完成");
            return res;
        }

        // 局部重建：玩家修改某段道路后，只重新计算该区域内的 SidewalkSegment / 路口 / 设施（不重算全图）
        public static int RebuildRegion(SidewalkPlan plan, RoadNetwork roads, CityPlan cityPlan, ProceduralTerrain terrain, float centerXm, float centerYm, float radiusM)
        {
            if (plan == null || roads == null) return 0;
            int rebuilt = 0; float r2 = radiusM * radiusM;
            var top = BuildTopology(roads);
            for (int i = 0; i < plan.Segments.Count; i++)
            {
                var sw = plan.Segments[i]; bool near = false;
                for (int q = 0; q < sw.Centerline.Count; q++) { float dx = sw.Centerline[q].X - centerXm, dy = sw.Centerline[q].Y - centerYm; if (dx * dx + dy * dy <= r2) { near = true; break; } }
                if (!near) continue;
                int si = sw.RoadSegmentIndex; if (si < 0 || si >= roads.Segments.Count) continue;
                var seg = roads.Segments[si];
                int cA = NodeClusterOf(top, seg.A), cB = NodeClusterOf(top, seg.B);
                if (cA >= 0 && cA == cB) continue;
                float ownTrim = CarriageWidth(seg) * 0.5f + 2.5f;
                var nw = BuildSegment(seg, si, cityPlan, terrain, roads, cA >= 0 ? ownTrim : 0f, cB >= 0 ? ownTrim : 0f);
                if (nw != null) { nw.Id = sw.Id; plan.Segments[i] = nw; rebuilt++; }
            }
            if (top.ClusterCount > 0 && plan.Intersections.Count > 0)
            {
                var builtMark = new bool[roads.Segments.Count];
                for (int i = 0; i < plan.Segments.Count; i++) { int si = plan.Segments[i].RoadSegmentIndex; if (si >= 0 && si < builtMark.Length) builtMark[si] = true; }
                var arms = new List<JunctionArm>[top.ClusterCount]; var stubs = new List<GeoPoint>[top.ClusterCount];
                for (int c = 0; c < top.ClusterCount; c++) { arms[c] = new List<JunctionArm>(8); stubs[c] = new List<GeoPoint>(4); }
                CollectArms(top, roads, plan.Segments, builtMark, arms, stubs);
                for (int i = 0; i < plan.Intersections.Count; i++)
                {
                    var it = plan.Intersections[i]; float dx = it.X - centerXm, dy = it.Y - centerYm;
                    if (dx * dx + dy * dy > r2) continue;
                    int cid = it.ClusterId; if (cid < 0 || cid >= top.ClusterCount) continue;
                    var ni = BuildClusterIntersection(cid, top, arms, stubs);
                    if (ni != null) { ni.Id = it.Id; plan.Intersections[i] = ni; rebuilt++; }
                }
            }
            plan.RebuiltObjectCount = rebuilt;
            FinalizeStats(plan);
            return rebuilt;
        }

        private static int NodeClusterOf(JunctionTopology top, int node)
        {
            return node >= 0 && node < top.NodeCount && top.IsInter[node] ? top.NodeCluster[node] : -1;
        }

        private static float CarriageWidth(RoadSegment seg)
        {
            return Math.Max(6f, seg.Width > 0 ? seg.Width : (seg.Class == RoadClass.Highway ? 30f : seg.Class == RoadClass.Primary ? 20f : 10f));
        }

        // 路口聚类：交叉口节点（度数 ≥ 3）之间距离 < min(32m, trimA + trimB + 8m) 时合并为同一物理路口
        private static JunctionTopology BuildTopology(RoadNetwork roads)
        {
            var top = new JunctionTopology();
            int nn = roads.Nodes != null ? roads.Nodes.Count : 0;
            top.NodeCount = nn; top.ClusterCount = 0;
            top.IsInter = new bool[nn]; top.NodeCluster = new int[nn]; top.NodeXm = new float[nn]; top.NodeYm = new float[nn]; top.NodeTrim = new float[nn];
            top.ClusterNodes = new List<int>[0];
            for (int i = 0; i < nn; i++)
            {
                var nd = roads.Nodes[i]; top.NodeCluster[i] = -1; top.NodeXm[i] = nd.X * CellM; top.NodeYm[i] = nd.Y * CellM;
                top.IsInter[i] = nd.Degree >= 3; top.NodeTrim[i] = 8f;
            }
            var segs = roads.Segments; var maxW = new float[nn];
            for (int i = 0; i < segs.Count; i++)
            {
                var s = segs[i]; float w = CarriageWidth(s);
                if (s.A >= 0 && s.A < nn && top.IsInter[s.A] && w > maxW[s.A]) maxW[s.A] = w;
                if (s.B >= 0 && s.B < nn && top.IsInter[s.B] && w > maxW[s.B]) maxW[s.B] = w;
            }
            var inter = new List<int>(nn);
            for (int i = 0; i < nn; i++) if (top.IsInter[i]) { top.NodeTrim[i] = maxW[i] * 0.5f + 2.5f; inter.Add(i); }
            if (inter.Count == 0) return top;

            var uf = new int[nn]; for (int i = 0; i < nn; i++) uf[i] = i;
            var bMinX = new float[nn]; var bMaxX = new float[nn]; var bMinY = new float[nn]; var bMaxY = new float[nn];
            for (int i = 0; i < nn; i++) { bMinX[i] = bMaxX[i] = top.NodeXm[i]; bMinY[i] = bMaxY[i] = top.NodeYm[i]; }
            Func<int, int> find = (x) => { while (uf[x] != x) { uf[x] = uf[uf[x]]; x = uf[x]; } return x; };
            const float MaxClusterSpan = 34f; // 单路口聚类最大跨度：多节点路口一般 1~3 格，防止沿路连锁合并成超大路口
            float cell = 16f; var grid = new Dictionary<long, List<int>>();
            for (int k = 0; k < inter.Count; k++)
            {
                int i = inter[k];
                int gx = (int)Math.Floor(top.NodeXm[i] / cell), gy = (int)Math.Floor(top.NodeYm[i] / cell);
                for (int oy = -2; oy <= 2; oy++)
                for (int ox = -2; ox <= 2; ox++)
                {
                    List<int> bucket; long nk = ((long)(gx + ox) << 32) ^ (uint)(gy + oy);
                    if (!grid.TryGetValue(nk, out bucket)) continue;
                    for (int b = 0; b < bucket.Count; b++)
                    {
                        int j = bucket[b];
                        float dx = top.NodeXm[i] - top.NodeXm[j], dy = top.NodeYm[i] - top.NodeYm[j];
                        float limit = Math.Min(30f, top.NodeTrim[i] + top.NodeTrim[j] + 8f);
                        if (dx * dx + dy * dy > limit * limit) continue;
                        int ri = find(i), rj = find(j); if (ri == rj) continue;
                        float nx0 = Math.Min(bMinX[ri], bMinX[rj]), nx1 = Math.Max(bMaxX[ri], bMaxX[rj]);
                        float ny0 = Math.Min(bMinY[ri], bMinY[rj]), ny1 = Math.Max(bMaxY[ri], bMaxY[rj]);
                        if (Math.Max(nx1 - nx0, ny1 - ny0) > MaxClusterSpan) continue;
                        if (ri > rj) { int t = ri; ri = rj; rj = t; }
                        uf[rj] = ri; bMinX[ri] = nx0; bMaxX[ri] = nx1; bMinY[ri] = ny0; bMaxY[ri] = ny1;
                    }
                }
                long key = ((long)gx << 32) ^ (uint)gy; List<int> bk;
                if (!grid.TryGetValue(key, out bk)) { bk = new List<int>(8); grid[key] = bk; }
                bk.Add(i);
            }
            var rootToId = new Dictionary<int, int>(); var clNodes = new List<List<int>>();
            for (int k = 0; k < inter.Count; k++)
            {
                int i = inter[k], r = find(i), cid;
                if (!rootToId.TryGetValue(r, out cid)) { cid = clNodes.Count; rootToId[r] = cid; clNodes.Add(new List<int>(4)); }
                top.NodeCluster[i] = cid; clNodes[cid].Add(i);
            }
            top.ClusterCount = clNodes.Count; top.ClusterNodes = clNodes.ToArray();
            return top;
        }

        // 从已生成路段收集每个路口聚类的接入方向（剪断点、向外方向、车行道宽、剪断处人行道外角点），
        // 并把「剪断后过短未生成」的接管段另一端断面并入凸包，防止路口与后续路段之间露缝。
        private static void CollectArms(JunctionTopology top, RoadNetwork roads, List<SidewalkSegment> built, bool[] builtMark, List<JunctionArm>[] arms, List<GeoPoint>[] stubs)
        {
            var segs = roads.Segments;
            for (int i = 0; i < built.Count; i++)
            {
                var ss = built[i]; int si = ss.RoadSegmentIndex; if (si < 0 || si >= segs.Count) continue;
                var rs = segs[si];
                if (rs.A >= 0 && rs.A < top.NodeCount && top.IsInter[rs.A]) AddArm(arms[top.NodeCluster[rs.A]], ss, rs.Class, true);
                if (rs.B >= 0 && rs.B < top.NodeCount && top.IsInter[rs.B]) AddArm(arms[top.NodeCluster[rs.B]], ss, rs.Class, false);
            }
            for (int si = 0; si < segs.Count; si++)
            {
                if (builtMark != null && si < builtMark.Length && builtMark[si]) continue;
                var rs = segs[si];
                bool ia = rs.A >= 0 && rs.A < top.NodeCount && top.IsInter[rs.A], ib = rs.B >= 0 && rs.B < top.NodeCount && top.IsInter[rs.B];
                if (ia == ib) continue; // 同路口内部段（由凸包覆盖）或两端都不是交叉口
                int cnode = ia ? rs.A : rs.B, onode = ia ? rs.B : rs.A;
                if (onode < 0 || onode >= top.NodeCount) continue;
                int cid = top.NodeCluster[cnode];
                float fx = top.NodeXm[cnode], fy = top.NodeYm[cnode], tx = top.NodeXm[onode], ty = top.NodeYm[onode];
                float dx = tx - fx, dy = ty - fy; float dl = (float)Math.Sqrt(dx * dx + dy * dy); if (dl < 1e-3f) continue;
                dx /= dl; dy /= dl; float px = -dy, py = dx; float half = CarriageWidth(rs) * 0.5f + 0.5f;
                stubs[cid].Add(new GeoPoint(tx + px * half, ty + py * half)); stubs[cid].Add(new GeoPoint(tx - px * half, ty - py * half));
            }
        }

        private static void AddArm(List<JunctionArm> list, SidewalkSegment ss, RoadClass cls, bool atA)
        {
            int n = ss.Centerline.Count; if (n < 2 || ss.LeftOuter.Count < n || ss.RightOuter.Count < n) return;
            var arm = new JunctionArm { W = ss.CarriageWidthM, Class = cls, Len = ss.LengthM };
            if (atA)
            {
                arm.Px = ss.Centerline[0].X; arm.Py = ss.Centerline[0].Y;
                arm.Dx = ss.Centerline[1].X - ss.Centerline[0].X; arm.Dy = ss.Centerline[1].Y - ss.Centerline[0].Y;
                arm.Ax = ss.LeftOuter[0].X; arm.Ay = ss.LeftOuter[0].Y; arm.Bx = ss.RightOuter[0].X; arm.By = ss.RightOuter[0].Y;
                arm.Aix = ss.LeftInner[0].X; arm.Aiy = ss.LeftInner[0].Y; arm.Bix = ss.RightInner[0].X; arm.Biy = ss.RightInner[0].Y;
            }
            else
            {
                arm.Px = ss.Centerline[n - 1].X; arm.Py = ss.Centerline[n - 1].Y;
                arm.Dx = ss.Centerline[n - 2].X - ss.Centerline[n - 1].X; arm.Dy = ss.Centerline[n - 2].Y - ss.Centerline[n - 1].Y;
                arm.Ax = ss.LeftOuter[n - 1].X; arm.Ay = ss.LeftOuter[n - 1].Y; arm.Bx = ss.RightOuter[n - 1].X; arm.By = ss.RightOuter[n - 1].Y;
                arm.Aix = ss.LeftInner[n - 1].X; arm.Aiy = ss.LeftInner[n - 1].Y; arm.Bix = ss.RightInner[n - 1].X; arm.Biy = ss.RightInner[n - 1].Y;
            }
            float dl = (float)Math.Sqrt(arm.Dx * arm.Dx + arm.Dy * arm.Dy); if (dl < 1e-4f) return;
            arm.Dx /= dl; arm.Dy /= dl; list.Add(arm);
        }

        // 一个路口聚类只生成一个 SidewalkIntersection：
        //   Boundary = 各接入方向剪断处车行道内角点 + 聚类节点 + 接管段断面 的凸包（车行区统一铺面，只用内角点，不会盖到人行道外角点之外）；
        //   相邻接入方向之间沿凸包转角边生成转角人行道垫与路缘石带（路缘石在转角处自然连续，不再由各方向各自伸出尖角）；
        //   斑马线 / 停止线 / 坡道按每个接入方向各自生成（位于剪断线外），斜交分支相互冲突时不画。
        private static SidewalkIntersection BuildClusterIntersection(int cid, JunctionTopology top, List<JunctionArm>[] arms, List<GeoPoint>[] stubs)
        {
            var list = arms[cid]; if (list == null || list.Count < 2) return null;
            var hp = new List<GeoPoint>(list.Count * 2 + 8);
            var entry = new Dictionary<GeoPoint, HullEntry>();
            float maxW = 0f; RoadClass maxC = RoadClass.Local;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                GeoPoint pi = new GeoPoint(a.Aix, a.Aiy), pj = new GeoPoint(a.Bix, a.Biy);
                hp.Add(pi); hp.Add(pj);
                entry[pi] = new HullEntry { Arm = i, Side = 0, Outer = new GeoPoint(a.Ax, a.Ay) };
                entry[pj] = new HullEntry { Arm = i, Side = 1, Outer = new GeoPoint(a.Bx, a.By) };
                if (a.W > maxW) maxW = a.W; if ((int)a.Class < (int)maxC) maxC = a.Class;
            }
            float sx = 0f, sy = 0f; int sn = 0;
            var members = top.ClusterNodes[cid];
            for (int i = 0; i < members.Count; i++)
            {
                int nd = members[i]; var np = new GeoPoint(top.NodeXm[nd], top.NodeYm[nd]);
                hp.Add(np); sx += np.X; sy += np.Y; sn++;
            }
            if (stubs != null && stubs[cid] != null) for (int i = 0; i < stubs[cid].Count; i++) hp.Add(stubs[cid][i]);
            var hull = ConvexHull(hp);
            float cx = sn > 0 ? sx / sn : list[0].Px, cy = sn > 0 ? sy / sn : list[0].Py;
            var it = new SidewalkIntersection { ClusterId = cid, RoadNodeId = members[0], Degree = list.Count, X = cx, Y = cy, MaxClass = maxC, RadiusM = maxW * 0.5f + 2.5f };
            if (hull.Count >= 3) it.Boundary = hull;
            else
            {
                float r = 5f;
                it.Boundary.Add(new GeoPoint(cx + r, cy + r)); it.Boundary.Add(new GeoPoint(cx - r, cy + r));
                it.Boundary.Add(new GeoPoint(cx - r, cy - r)); it.Boundary.Add(new GeoPoint(cx + r, cy - r));
            }
            // 转角人行道垫 + 路缘石带：只沿凸包上连接两个不同接入方向的转角边生成
            for (int k = 0; k < hull.Count; k++)
            {
                GeoPoint p0 = hull[k], p1 = hull[(k + 1) % hull.Count];
                HullEntry e0, e1;
                if (!entry.TryGetValue(p0, out e0) || !entry.TryGetValue(p1, out e1) || e0.Arm == e1.Arm) continue;
                var pad = new List<GeoPoint>(4);
                pad.Add(e0.Outer); pad.Add(p0); pad.Add(p1); pad.Add(e1.Outer);
                it.SidewalkPads.Add(pad);
                float ex = p1.X - p0.X, ey = p1.Y - p0.Y; float el = (float)Math.Sqrt(ex * ex + ey * ey); if (el < 1e-3f) continue;
                float nx = -ey / el, ny = ex / el;
                float mx = (p0.X + p1.X) * 0.5f - cx, my = (p0.Y + p1.Y) * 0.5f - cy;
                if (nx * mx + ny * my < 0f) { nx = -nx; ny = -ny; }
                const float cw = 0.30f;
                var cs = new List<GeoPoint>(4);
                cs.Add(p0); cs.Add(p1); cs.Add(new GeoPoint(p1.X + nx * cw, p1.Y + ny * cw)); cs.Add(new GeoPoint(p0.X + nx * cw, p0.Y + ny * cw));
                it.CurbStrips.Add(cs);
            }
            bool major = list.Count >= 4 || maxW >= 20f;
            if (major)
            {
                var dirs = new GeoPoint[list.Count]; for (int i = 0; i < list.Count; i++) dirs[i] = new GeoPoint(list[i].Dx, list[i].Dy);
                int cwArms = 0;
                for (int a = 0; a < list.Count && cwArms < 4; a++)
                {
                    var arm = list[a]; if (arm.Len < 7f) continue;
                    if (ArmConflict(dirs[a], a, dirs)) continue;
                    float px = -arm.Dy, py = arm.Dx;
                    // 沿本方向中心线量出路口凸包延伸到的位置：斑马线 / 停止线统一放在凸包之外的道路直段上，
                    // 避免较窄方向的斑马线落进路口凸包内部（斜交大路口的凸包会沿该方向伸出更远）。
                    float hullExt = HullExtent(it.Boundary, arm.Px, arm.Py, arm.Dx, arm.Dy, 28f);
                    float across = Math.Max(3f, arm.W - 1.2f);
                    int cnt = Math.Max(4, Math.Min(14, (int)Math.Round(across / 1.2f)));
                    float pitch = across / cnt, sw2 = pitch * 0.25f, along2 = 1.75f;
                    float baseOff = hullExt + 1.5f + along2;
                    if (baseOff + along2 > arm.Len) continue; // 该方向剪断后不够长，放弃斑马线 / 停止线
                    for (int k = 0; k < cnt; k++)
                    {
                        float lat = -across * 0.5f + pitch * (k + 0.5f);
                        float mx = arm.Px + arm.Dx * baseOff + px * lat, my = arm.Py + arm.Dy * baseOff + py * lat;
                        var q = new List<GeoPoint>(4);
                        q.Add(new GeoPoint(mx - px * sw2 - arm.Dx * along2, my - py * sw2 - arm.Dy * along2));
                        q.Add(new GeoPoint(mx + px * sw2 - arm.Dx * along2, my + py * sw2 - arm.Dy * along2));
                        q.Add(new GeoPoint(mx + px * sw2 + arm.Dx * along2, my + py * sw2 + arm.Dy * along2));
                        q.Add(new GeoPoint(mx - px * sw2 + arm.Dx * along2, my - py * sw2 + arm.Dy * along2));
                        it.Crosswalks.Add(q);
                    }
                    // 停止线：斑马线靠路口一侧（剪断线外 0.55m），只画来车方向半幅（右侧车道）
                    {
                        float slOff = hullExt + 0.775f, halfAcross = Math.Max(0.6f, arm.W * 0.25f - 0.2f), al2 = 0.225f;
                        float mx = arm.Px + arm.Dx * slOff + px * (arm.W * 0.25f), my = arm.Py + arm.Dy * slOff + py * (arm.W * 0.25f);
                        var q = new List<GeoPoint>(4);
                        q.Add(new GeoPoint(mx - px * halfAcross - arm.Dx * al2, my - py * halfAcross - arm.Dy * al2));
                        q.Add(new GeoPoint(mx + px * halfAcross - arm.Dx * al2, my + py * halfAcross - arm.Dy * al2));
                        q.Add(new GeoPoint(mx + px * halfAcross + arm.Dx * al2, my + py * halfAcross + arm.Dy * al2));
                        q.Add(new GeoPoint(mx - px * halfAcross + arm.Dx * al2, my - py * halfAcross + arm.Dy * al2));
                        it.StopLines.Add(q);
                    }
                    // 无障碍坡道：人行道起点两侧（剪断线外 0.9m，落在人行道上）
                    float rOff = 0.9f, rLat = arm.W * 0.5f + 0.25f + 0.9f;
                    it.CurbRamps.Add(new GeoPoint(arm.Px + arm.Dx * rOff + px * rLat, arm.Py + arm.Dy * rOff + py * rLat));
                    it.CurbRamps.Add(new GeoPoint(arm.Px + arm.Dx * rOff - px * rLat, arm.Py + arm.Dy * rOff - py * rLat));
                    cwArms++;
                }
                it.HasCrosswalk = it.Crosswalks.Count > 0;
                it.HasCurbRamp = it.CurbRamps.Count > 0;
            }
            return it;
        }

        // 从剪断点沿方向 dir 前进，返回仍在路口凸包内的最远距离（0 = 剪断点就在凸包边界上）
        private static float HullExtent(List<GeoPoint> hull, float px, float py, float dx, float dy, float maxT)
        {
            float lo = 0f;
            for (float t = 0.25f; t <= maxT; t += 0.25f)
            {
                if (PointInPoly(hull, px + dx * t, py + dy * t)) lo = t;
                else if (t > 0.25f) break;
            }
            return lo;
        }

        private static bool PointInPoly(List<GeoPoint> poly, float x, float y)
        {
            bool inside = false; int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
                if (((poly[i].Y > y) != (poly[j].Y > y)) && (x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)) inside = !inside;
            return inside;
        }

        // 与其它接入方向夹角小于 50°（cos 50° ≈ 0.6428）视为斜交冲突
        private static bool ArmConflict(GeoPoint d, int self, GeoPoint[] dirs)
        {
            for (int b = 0; b < dirs.Length; b++)
            {
                if (b == self) continue;
                if (d.X * dirs[b].X + d.Y * dirs[b].Y > 0.6428f) return true;
            }
            return false;
        }

        private static float Cross2(GeoPoint o, GeoPoint a, GeoPoint b) { return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X); }

        // Andrew 单调链凸包（逆时针）
        private static List<GeoPoint> ConvexHull(List<GeoPoint> pts)
        {
            var p = new List<GeoPoint>(pts);
            p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            var h = new List<GeoPoint>(p.Count * 2);
            for (int i = 0; i < p.Count; i++)
            {
                var q = p[i];
                while (h.Count >= 2 && Cross2(h[h.Count - 2], h[h.Count - 1], q) <= 0f) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            int lower = h.Count + 1;
            for (int i = p.Count - 2; i >= 0; i--)
            {
                var q = p[i];
                while (h.Count >= lower && Cross2(h[h.Count - 2], h[h.Count - 1], q) <= 0f) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            if (h.Count > 1) h.RemoveAt(h.Count - 1);
            return h;
        }

        private static void FinalizeStats(SidewalkPlan res)
        {
            res.TotalLengthM = 0; res.PropCount = 0; res.LampCount = res.TreePitCount = 0; res.SharedStreetCount = res.WaterfrontCount = res.CrosswalkCount = 0;
            for (int k = 0; k < 5; k++) res.PropCountByKind[k] = 0;
            float widthSum = 0;
            for (int i = 0; i < res.Segments.Count; i++)
            {
                var s = res.Segments[i]; res.TotalLengthM += s.LengthM; widthSum += s.SidewalkWidthM;
                if (s.SharedStreet) res.SharedStreetCount++;
                if (s.WaterfrontPromenade) res.WaterfrontCount++;
                res.PropCount += s.Props.Count;
                for (int q = 0; q < s.Props.Count; q++)
                {
                    string k = s.Props[q].Kind;
                    if (k == "Lamp") res.PropCountByKind[0]++;
                    else if (k == "TreePit") res.PropCountByKind[1]++;
                    else if (k == "TrashCan") res.PropCountByKind[2]++;
                    else if (k == "Bench") res.PropCountByKind[3]++;
                    else if (k == "BusStop") res.PropCountByKind[4]++;
                }
            }
            res.LampCount = res.PropCountByKind[0]; res.TreePitCount = res.PropCountByKind[1];
            for (int i = 0; i < res.Intersections.Count; i++) if (res.Intersections[i].HasCrosswalk) res.CrosswalkCount++;
            res.AvgSidewalkWidthM = res.Segments.Count > 0 ? widthSum / res.Segments.Count : 0f;
        }

        private static SidewalkSegment BuildSegment(RoadSegment seg, int segIndex, CityPlan plan, ProceduralTerrain terrain, RoadNetwork roads, float trimA, float trimB)
        {
            if (seg == null || seg.A == seg.B) return null;
            // 中心线控制点（米）：优先使用 Road Graph 的 Centerline；不足则取两端节点
            var ctl = new List<GeoPoint>();
            if (seg.Centerline != null && seg.Centerline.Count >= 2)
                for (int i = 0; i < seg.Centerline.Count; i++) ctl.Add(new GeoPoint(seg.Centerline[i].X * CellM, seg.Centerline[i].Y * CellM));
            else if (seg.A >= 0 && seg.A < roads.Nodes.Count && seg.B >= 0 && seg.B < roads.Nodes.Count)
            {
                var na = roads.Nodes[seg.A]; var nb = roads.Nodes[seg.B];
                ctl.Add(new GeoPoint(na.X * CellM, na.Y * CellM)); ctl.Add(new GeoPoint(nb.X * CellM, nb.Y * CellM));
            }
            if (ctl.Count < 2) return null;
            var cl = SmoothResample(ctl, 1.5f);
            if (cl.Count < 2) return null;
            float carriage = CarriageWidth(seg);
            // 在路口聚类前按本路段自身车行道半宽 + 2.5m 剪断（路口整体轮廓由凸包铺面接住）
            if (trimA > 0f || trimB > 0f)
            {
                float accT = 0f; int startIdx = 0;
                if (trimA > 0f)
                {
                    for (int i = 1; i < cl.Count; i++)
                    {
                        float ddx = cl[i].X - cl[i - 1].X, ddy = cl[i].Y - cl[i - 1].Y; accT += (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                        if (accT >= trimA) { startIdx = i; break; }
                        if (i == cl.Count - 1) startIdx = cl.Count;
                    }
                }
                float accE = 0f; int endIdx = cl.Count - 1;
                if (trimB > 0f)
                {
                    for (int i = cl.Count - 2; i >= 0; i--)
                    {
                        float ddx = cl[i + 1].X - cl[i].X, ddy = cl[i + 1].Y - cl[i].Y; accE += (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                        if (accE >= trimB) { endIdx = i; break; }
                        if (i == 0) endIdx = -1;
                    }
                }
                if (endIdx - startIdx < 1) return null;
                var trimmed = new List<GeoPoint>(endIdx - startIdx + 1);
                for (int i = startIdx; i <= endIdx; i++) trimmed.Add(cl[i]);
                cl = trimmed; if (cl.Count < 2) return null;
                float kept = 0f; for (int i = 1; i < cl.Count; i++) { float ddx = cl[i].X - cl[i - 1].X, ddy = cl[i].Y - cl[i - 1].Y; kept += (float)Math.Sqrt(ddx * ddx + ddy * ddy); }
                if (kept < 3f) return null; // 剪断后不足 3m 的碎片路段不出人行道 / 路缘石（由相邻路口铺面接住）
            }
            byte region = seg.Region;
            bool waterfront = seg.Skeleton == RoadSkeleton.Ribbon || seg.Function == RoadFunction.Waterfront;
            float swWidth;
            SidewalkSurface surface;
            bool shared = false, green = false, bike = false;
            if (waterfront) { swWidth = 7.0f; surface = SidewalkSurface.WaterfrontBoardwalk; bike = true; green = true; }
            else if (seg.Class == RoadClass.Highway) { swWidth = 6.0f; surface = SidewalkSurface.Paving; green = true; bike = true; }
            else if (seg.Class == RoadClass.Primary) { swWidth = 5.0f; surface = SidewalkSurface.Paving; green = true; bike = region == (byte)LandUse.Commercial || region == (byte)LandUse.Residential; }
            else
            {
                swWidth = 3.0f; surface = SidewalkSurface.Paving;
                if (region == (byte)LandUse.OldTown) { swWidth = 1.8f; surface = (segIndex % 3 == 0) ? SidewalkSurface.BrickOldTown : SidewalkSurface.StoneOldTown; if (carriage <= 10f) { shared = true; swWidth = 1.0f; surface = SidewalkSurface.SharedStreet; } }
                else if (region == (byte)LandUse.Industrial) { swWidth = 2.2f; surface = SidewalkSurface.ConcreteIndustrial; }
                else if (region == (byte)LandUse.Commercial) { swWidth = 3.5f; surface = SidewalkSurface.Paving; }
            }
            if (seg.Skeleton == RoadSkeleton.Organic && region == (byte)LandUse.OldTown) shared = shared || carriage <= 10f;
            var ss = new SidewalkSegment
            {
                RoadSegmentIndex = segIndex, Class = seg.Class, Skeleton = seg.Skeleton, Region = region, Surface = surface,
                CarriageWidthM = carriage, SidewalkWidthM = swWidth, CurbHeightM = 0.12f, SharedStreet = shared, WaterfrontPromenade = waterfront,
                HasGreenbelt = green, HasBikeLane = bike, HasLamps = true,
                MaterialName = surface == SidewalkSurface.StoneOldTown ? "老城青石板" : surface == SidewalkSurface.BrickOldTown ? "老城砖铺" : surface == SidewalkSurface.WaterfrontBoardwalk ? "滨水木栈道 / 铺装" : surface == SidewalkSurface.SharedStreet ? "人车混行铺装" : surface == SidewalkSurface.ConcreteIndustrial ? "工业混凝土" : "标准人行道砖"
            };
            float inner = carriage * 0.5f + 0.25f;
            float outer = inner + swWidth;
            ss.Centerline = cl;
            for (int i = 0; i < cl.Count; i++)
            {
                int ia = Math.Max(0, i - 1), ib = Math.Min(cl.Count - 1, i + 1);
                float tx = cl[ib].X - cl[ia].X, ty = cl[ib].Y - cl[ia].Y; float tl = (float)Math.Sqrt(tx * tx + ty * ty);
                if (tl < 1e-4f) { tx = 1f; ty = 0f; tl = 1f; }
                tx /= tl; ty /= tl; float nx = -ty, ny = tx; // 左法线
                // 曲率过大（急弯 / 发卡弯）时按局部弯道半径收窄横断面，避免内外偏移线自交成“鳞片 / 蝴蝶结”
                float scale = 1f;
                if (i > 0 && i < cl.Count - 1)
                {
                    float ax = cl[i].X - cl[ia].X, ay = cl[i].Y - cl[ia].Y; float bx = cl[ib].X - cl[i].X, by = cl[ib].Y - cl[i].Y;
                    float al = (float)Math.Sqrt(ax * ax + ay * ay), bl = (float)Math.Sqrt(bx * bx + by * by);
                    if (al > 1e-4f && bl > 1e-4f)
                    {
                        float cross = ax * by - ay * bx, dot = ax * bx + ay * by; float ang = (float)Math.Abs(Math.Atan2(cross, dot));
                        if (ang > 0.03f)
                        {
                            float radius = (al + bl) * 0.5f / ang;
                            float safe = radius * 0.85f;
                            if (outer > safe) scale = Math.Max(0.30f, safe / outer);
                        }
                    }
                }
                float innerS = inner * scale, outerS = outer * scale;
                ss.LeftInner.Add(new GeoPoint(cl[i].X + nx * innerS, cl[i].Y + ny * innerS));
                ss.LeftOuter.Add(new GeoPoint(cl[i].X + nx * outerS, cl[i].Y + ny * outerS));
                ss.RightInner.Add(new GeoPoint(cl[i].X - nx * innerS, cl[i].Y - ny * innerS));
                ss.RightOuter.Add(new GeoPoint(cl[i].X - nx * outerS, cl[i].Y - ny * outerS));
            }
            for (int i = 1; i < cl.Count; i++) { float dx = cl[i].X - cl[i - 1].X, dy = cl[i].Y - cl[i - 1].Y; ss.LengthM += (float)Math.Sqrt(dx * dx + dy * dy); }
            // 附属设施：沿中心线每 50m 一个站点，道路左右两侧成对布置；单数站路灯、双数站树池（不适合种树的路段改为路灯）；
            // 所有设施距路缘石（人行道内边界）外侧约 2m，避免放在车行道或紧贴路缘；人行道不足 2.35m 的窄路（老城 / 人车混行）不布置。
            float offsetFromCurb = 2.0f;
            float lat = inner + offsetFromCurb;
            bool allowTrees = !shared && region != (byte)LandUse.Industrial && swWidth >= 2.5f;
            bool canProps = swWidth >= 2.35f;
            if (canProps)
            {
                float step = 50f; float firstStation = 25f; int station = 0; float target = firstStation; float acc2 = 0f;
                for (int i = 0; i < cl.Count - 1; i++)
                {
                    float ddx = cl[i + 1].X - cl[i].X, ddy = cl[i + 1].Y - cl[i].Y; float segLen = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
                    if (segLen < 1e-4f) continue;
                    float ux = ddx / segLen, uy = ddy / segLen; float nx = -uy, ny = ux;
                    float ang = (float)(Math.Atan2(uy, ux) * 180.0 / Math.PI);
                    while (acc2 + segLen >= target)
                    {
                        float t = target - acc2; float px = cl[i].X + ux * t, py = cl[i].Y + uy * t;
                        bool lampStation = (station % 2 == 0) || !allowTrees;
                        for (int side = -1; side <= 1; side += 2)
                        {
                            float sx = px + nx * side * lat, sy = py + ny * side * lat;
                            if (lampStation) ss.Props.Add(new SidewalkProp { Kind = "Lamp", X = sx, Y = sy, RotationDeg = ang, Side = side });
                            else ss.Props.Add(new SidewalkProp { Kind = "TreePit", X = sx, Y = sy, RotationDeg = ang, Side = side });
                        }
                        // 稀疏附属设施：垃圾桶每 200m、长椅每 300m（需较宽人行道）、公交站牌每 600m（主 / 次干道）
                        float latExtra = Math.Min(lat, inner + Math.Max(0.6f, swWidth - 0.5f));
                        if (station > 0 && station % 4 == 0)
                            for (int side = -1; side <= 1; side += 2) ss.Props.Add(new SidewalkProp { Kind = "TrashCan", X = px + nx * side * latExtra, Y = py + ny * side * latExtra, RotationDeg = ang, Side = side });
                        if (station > 0 && station % 6 == 0 && swWidth >= 4.5f) ss.Props.Add(new SidewalkProp { Kind = "Bench", X = px - nx * latExtra, Y = py - ny * latExtra, RotationDeg = ang, Side = -1 });
                        if (station > 0 && station % 12 == 0 && seg.Class != RoadClass.Local && swWidth >= 5f) ss.Props.Add(new SidewalkProp { Kind = "BusStop", X = px + nx * latExtra, Y = py + ny * latExtra, RotationDeg = ang, Side = 1 });
                        station++; target += step;
                    }
                    acc2 += segLen;
                }
            }
            return ss;
        }

        // Catmull-Rom 平滑重采样：把 Road Graph 的稀疏中心线控制点变成平滑连续曲线，避免折线尖角造成匝道状扭曲
        private static List<GeoPoint> SmoothResample(List<GeoPoint> pts, float step)
        {
            if (pts == null || pts.Count < 3) return Resample(pts, step);
            int n = pts.Count; var res = new List<GeoPoint>(pts.Count * 8);
            res.Add(pts[0]);
            for (int i = 0; i < n - 1; i++)
            {
                GeoPoint p0 = pts[Math.Max(0, i - 1)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(n - 1, i + 2)];
                float dx = p2.X - p1.X, dy = p2.Y - p1.Y; float segLen = (float)Math.Sqrt(dx * dx + dy * dy);
                int steps = Math.Max(2, (int)Math.Ceiling(segLen / step));
                int startK = i == 0 ? 1 : 1;
                for (int k = startK; k < steps; k++)
                {
                    float t = k / (float)steps, t2 = t * t, t3 = t2 * t;
                    float x = 0.5f * ((2f * p1.X) + (-p0.X + p2.X) * t + (2f * p0.X - 5f * p1.X + 4f * p2.X - p3.X) * t2 + (-p0.X + 3f * p1.X - 3f * p2.X + p3.X) * t3);
                    float y = 0.5f * ((2f * p1.Y) + (-p0.Y + p2.Y) * t + (2f * p0.Y - 5f * p1.Y + 4f * p2.Y - p3.Y) * t2 + (-p0.Y + 3f * p1.Y - 3f * p2.Y + p3.Y) * t3);
                    res.Add(new GeoPoint(x, y));
                }
                res.Add(p2);
            }
            return res;
        }

        private static List<GeoPoint> Resample(List<GeoPoint> pts, float step)
        {
            var res = new List<GeoPoint>(pts.Count * 4); if (pts.Count == 0) return res;
            res.Add(pts[0]);
            for (int i = 1; i < pts.Count; i++)
            {
                float ax = pts[i - 1].X, ay = pts[i - 1].Y, bx = pts[i].X, by = pts[i].Y;
                float dx = bx - ax, dy = by - ay; float len = (float)Math.Sqrt(dx * dx + dy * dy); if (len < 1e-4f) continue;
                float pos = 0f;
                while (pos + step <= len) { pos += step; res.Add(new GeoPoint(ax + dx * pos / len, ay + dy * pos / len)); }
            }
            if (res.Count == 0 || Math.Abs(res[res.Count - 1].X - pts[pts.Count - 1].X) + Math.Abs(res[res.Count - 1].Y - pts[pts.Count - 1].Y) > 0.1f) res.Add(pts[pts.Count - 1]);
            return res;
        }

        private struct SmallRng
        {
            private uint s; public SmallRng(uint seed) { s = seed == 0 ? 0x9E3779B9u : seed; }
            public uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
            public float Float() { return (Next() & 0xFFFFFF) / 16777215f; }
        }
    }
}
