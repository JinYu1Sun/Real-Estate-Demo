using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RealEstateDemo.Core
{
    // 统一 Road Graph：对 RoadNetwork 的节点 / 边做只读封装与导出。
    // 生成算法写入折线 → 优化阶段修改图（连通修复 / 密度 / 重复检测 / 拥堵升级）→ 本类生成最终道路图，供 Mesh / 街区 / 地块 / 交通模拟读取。
    public class RoadGraph
    {
        public int Width, Height, Seed;
        public List<RoadNode> Nodes = new List<RoadNode>();
        public List<RoadSegment> Edges = new List<RoadSegment>();

        public static RoadGraph FromNetwork(RoadNetwork net)
        {
            var g = new RoadGraph { Width = net.Width, Height = net.Height, Seed = net.Seed };
            if (net.Nodes != null) g.Nodes.AddRange(net.Nodes);
            if (net.Segments != null) g.Edges.AddRange(net.Segments);
            return g;
        }

        public int NodeCount { get { return Nodes.Count; } }
        public int EdgeCount { get { return Edges.Count; } }

        // 图校验：重复边（起终节点相同且中心线相同）、悬空孤立节点、越界节点
        public bool Validate(out int duplicateEdges, out int isolatedNodes, out int badNodes)
        {
            duplicateEdges = 0; isolatedNodes = 0; badNodes = 0;
            var seen = new HashSet<long>();
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i];
                if (e.A < 0 || e.B < 0 || e.A >= Nodes.Count || e.B >= Nodes.Count || e.A == e.B) { badNodes++; continue; }
                long k1 = ((long)Math.Min(e.A, e.B) << 32) | (uint)Math.Max(e.A, e.B);
                if (!seen.Add(k1)) duplicateEdges++;
            }
            var deg = new int[Nodes.Count];
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i];
                if (e.A >= 0 && e.A < deg.Length) deg[e.A]++;
                if (e.B >= 0 && e.B < deg.Length) deg[e.B]++;
            }
            for (int i = 0; i < Nodes.Count; i++) if (deg[i] == 0) isolatedNodes++;
            return duplicateEdges == 0 && isolatedNodes == 0 && badNodes == 0;
        }

        public string ToJson()
        {
            var sb = new StringBuilder(1 << 20);
            sb.Append("{\"width\":").Append(Width).Append(",\"height\":").Append(Height).Append(",\"seed\":").Append(Seed);
            sb.Append(",\"nodes\":[");
            for (int i = 0; i < Nodes.Count; i++)
            {
                var n = Nodes[i]; if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(n.Id).Append(",\"x\":").Append(n.X.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"y\":").Append(n.Y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"wx\":").Append(n.WorldX.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"wy\":").Append(n.WorldY.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"degree\":").Append(n.Degree).Append(",\"type\":\"").Append(n.Type).Append("\",\"region\":").Append(n.Region);
                sb.Append(",\"centrality\":").Append(n.Centrality.ToString("F5", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
            }
            sb.Append("],\"edges\":[");
            for (int i = 0; i < Edges.Count; i++)
            {
                var e = Edges[i]; if (i > 0) sb.Append(',');
                sb.Append("{\"a\":").Append(e.A).Append(",\"b\":").Append(e.B).Append(",\"class\":\"").Append(e.Class).Append("\",\"skeleton\":\"").Append(e.Skeleton).Append("\",\"function\":\"").Append(e.Function).Append("\"");
                sb.Append(",\"region\":").Append(e.Region).Append(",\"length\":").Append(e.Length.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"width\":").Append(e.Width.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"bridge\":").Append(e.Bridge ? "true" : "false");
                sb.Append(",\"flow\":").Append(e.Flow.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"congested\":").Append(e.Congested ? "true" : "false");
                sb.Append(",\"centerline\":[");
                for (int q = 0; q < e.Centerline.Count; q++)
                {
                    if (q > 0) sb.Append(',');
                    sb.Append('[').Append(e.Centerline[q].X.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
                    sb.Append(e.Centerline[q].Y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(']');
                }
                sb.Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public void SaveJson(string path)
        {
            File.WriteAllText(path, ToJson(), Encoding.UTF8);
        }
    }

    public static class RoadOptimizer
    {
        // 将优化后的 RoadNetwork 导出为统一 Road Graph JSON（独立数据文件，供道路 Mesh / 街区 / 地块 / 交通模拟读取）
        public static RoadGraph ExportGraph(RoadNetwork net, string jsonPath = null)
        {
            var g = RoadGraph.FromNetwork(net);
            if (!string.IsNullOrEmpty(jsonPath)) g.SaveJson(jsonPath);
            return g;
        }
    }
}
