using System.Collections.Generic;
using UnityEngine;
using RealEstateDemo.Core;

// 人行道附属设施生成器：路灯 / 树池 / 垃圾桶 / 长椅 / 公交站牌（按 SidewalkPlan 中的位置合并进人行道 / 设施 Mesh）
public static class SidewalkPropGenerator
{
    private const float M2W = 0.1f;

    public static void Append(SidewalkMeshBuilder gb, SidewalkPlan plan, ProceduralTerrain terrain)
    {
        Color lampCol = new Color(0.32f, 0.34f, 0.36f), lampHead = new Color(0.95f, 0.90f, 0.72f);
        Color trunkCol = new Color(0.36f, 0.27f, 0.19f), leafCol = new Color(0.22f, 0.48f, 0.24f);
        Color canCol = new Color(0.30f, 0.42f, 0.34f), benchCol = new Color(0.45f, 0.33f, 0.23f), signCol = new Color(0.22f, 0.40f, 0.66f);
        for (int si = 0; si < plan.Segments.Count; si++)
        {
            var s = plan.Segments[si];
            for (int pi = 0; pi < s.Props.Count; pi++)
            {
                var p = s.Props[pi];
                float x = p.X * M2W, z = p.Y * M2W;
                float gy = SidewalkMeshBuilder.GroundHeight(terrain, x, z);
                Vector3 basePos = new Vector3(x, gy + 0.10f, z);
                if (p.Kind == "Lamp")
                {
                    // 路灯约 8m 高（世界单位 = 米 / 10）：灯杆 + 挑臂 + 灯头
                    gb.AddBox("#PR_LAMP", lampCol, basePos + Vector3.up * 0.42f, new Vector3(0.055f, 0.85f, 0.055f));
                    gb.AddBox("#PR_LAMP", lampCol, basePos + Vector3.up * 0.84f + new Vector3(0.12f, 0f, 0f), new Vector3(0.28f, 0.035f, 0.045f));
                    gb.AddBox("#PR_LAMP_HEAD", lampHead, basePos + Vector3.up * 0.83f + new Vector3(0.27f, 0f, 0f), new Vector3(0.16f, 0.035f, 0.09f));
                }
                else if (p.Kind == "TreePit")
                {
                    // 行道树约 5m 高：树干 + 两层低面树冠
                    gb.AddBox("#PR_TRUNK", trunkCol, basePos + Vector3.up * 0.19f, new Vector3(0.045f, 0.38f, 0.045f));
                    gb.AddBox("#PR_LEAF", leafCol, basePos + Vector3.up * 0.40f, new Vector3(0.24f, 0.20f, 0.24f));
                    gb.AddBox("#PR_LEAF", leafCol, basePos + Vector3.up * 0.54f, new Vector3(0.16f, 0.16f, 0.16f));
                }
                else if (p.Kind == "TrashCan")
                {
                    gb.AddBox("#PR_CAN", canCol, basePos + Vector3.up * 0.09f, new Vector3(0.10f, 0.16f, 0.10f));
                }
                else if (p.Kind == "Bench")
                {
                    gb.AddBox("#PR_BENCH", benchCol, basePos + Vector3.up * 0.07f, new Vector3(0.36f, 0.045f, 0.12f));
                    gb.AddBox("#PR_BENCH", benchCol, basePos + Vector3.up * 0.16f, new Vector3(0.36f, 0.16f, 0.035f));
                }
                else if (p.Kind == "BusStop")
                {
                    gb.AddBox("#PR_LAMP", lampCol, basePos + Vector3.up * 0.34f, new Vector3(0.045f, 0.62f, 0.045f));
                    gb.AddBox("#PR_SIGN", signCol, basePos + Vector3.up * 0.58f, new Vector3(0.04f, 0.17f, 0.26f));
                    gb.AddBox("#PR_BENCH", benchCol, basePos + Vector3.up * 0.12f, new Vector3(0.12f, 0.035f, 0.42f));
                }
            }
        }
    }
}
