using System.IO;
using UnityEngine;
using RealEstateDemo.Core;

// Unity ScriptableObject 数据资产：保存优化后的统一 Road Graph（节点 / 边 / 中心线 / 指标），
// 后续道路 Mesh、街区提取、房地产地块生成和交通模拟只读取本资产，不再依赖生成阶段的随机折线。
[CreateAssetMenu(menuName = "RealEstateDev/Road Graph Asset", fileName = "RoadGraphAsset")]
public class RoadGraphAsset : ScriptableObject
{
    public int Width, Height, Seed;
    public int NodeCount, EdgeCount;
    public int ComponentCount, IsolatedComponents, DupRemoved, DensityPruned, BlockCount, SmallBlocks, LargeBlocks;
    public float AvgBlockAreaM2, AvgCentrality, AvgAccessibility;
    [TextArea(3, 20)] public string GraphJson;

    public void Capture(RoadNetwork net)
    {
        if (net == null) return;
        Width = net.Width; Height = net.Height; Seed = net.Seed;
        NodeCount = net.Nodes.Count; EdgeCount = net.Segments.Count;
        ComponentCount = net.ComponentCount; IsolatedComponents = net.IsolatedComponents;
        DupRemoved = net.DupRemoved; DensityPruned = net.DensityPruned;
        BlockCount = net.BlockCount; SmallBlocks = net.SmallBlocks; LargeBlocks = net.LargeBlocks;
        AvgBlockAreaM2 = net.AvgBlockAreaM2; AvgCentrality = net.AvgCentrality; AvgAccessibility = net.AvgAccessibility;
        GraphJson = RoadGraph.FromNetwork(net).ToJson();
    }

    public void SaveJsonFile(string path)
    {
        if (!string.IsNullOrEmpty(GraphJson)) File.WriteAllText(path, GraphJson, System.Text.Encoding.UTF8);
    }
}
