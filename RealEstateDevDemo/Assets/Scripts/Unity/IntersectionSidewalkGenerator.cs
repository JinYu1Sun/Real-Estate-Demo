using System.Collections.Generic;
using UnityEngine;
using RealEstateDemo.Core;

// 交叉口生成器：一个路口聚类只用一个轮廓 —— 车行道内角点凸包铺出统一沥青衔接面，
// 相邻接入方向之间沿凸包转角边生成转角人行道垫与路缘石带（路缘石在转角连续，不再由各方向各自伸出尖角），
// 再按每个接入方向叠加条纹斑马线、停止线与无障碍坡道；斜交冲突的方向不画斑马线。
public static class IntersectionSidewalkGenerator
{
    private const float M2W = 0.1f;

    public static void Append(SidewalkMeshBuilder gb, SidewalkPlan plan, ProceduralTerrain terrain)
    {
        Color crossCol = new Color(0.90f, 0.90f, 0.86f), rampCol = new Color(0.67f, 0.67f, 0.64f), asphalt = new Color(0.24f, 0.26f, 0.28f);
        Color paving = new Color(0.74f, 0.73f, 0.69f), curbCol = new Color(0.48f, 0.48f, 0.46f);
        for (int ii = 0; ii < plan.Intersections.Count; ii++)
        {
            var it = plan.Intersections[ii];
            int n = it.Boundary.Count; if (n >= 3)
            {
                // 以凸包质心为扇形中心（聚类路口的质心与单个节点位置不同）
                float cx = 0f, cy = 0f;
                for (int k = 0; k < n; k++) { cx += it.Boundary[k].X; cy += it.Boundary[k].Y; }
                cx /= n; cy /= n;
                Vector3 centerW = W(new Vector2(cx, cy), terrain, 0.024f);
                // 车行区统一铺面：内角点凸包三角扇（与各方向剪断后的车行道无缝衔接）
                for (int k = 0; k < n; k++)
                {
                    Vector2 p0 = ToMeters(it.Boundary[k]), p1 = ToMeters(it.Boundary[(k + 1) % n]);
                    AddTopTri(gb, "#ROAD_ASPHALT", asphalt, centerW, W(p0, terrain, 0.024f), W(p1, terrain, 0.024f));
                }
            }
            // 转角人行道垫（铺装在车行道之上、低于路段人行道 0.055，避免与路段人行道端头打架）
            for (int pi = 0; pi < it.SidewalkPads.Count; pi++)
            {
                var q = it.SidewalkPads[pi]; if (q.Count < 4) continue;
                Vector3 a = W(ToMeters(q[0]), terrain, 0.052f), b = W(ToMeters(q[1]), terrain, 0.052f), c = W(ToMeters(q[2]), terrain, 0.052f), d = W(ToMeters(q[3]), terrain, 0.052f);
                AddTopTri(gb, "#SW_PAVE", paving, a, b, c);
                AddTopTri(gb, "#SW_PAVE", paving, a, c, d);
            }
            // 转角路缘石带（沿凸包转角边外扩 0.3m 的平铺路缘石）
            for (int ci = 0; ci < it.CurbStrips.Count; ci++)
            {
                var q = it.CurbStrips[ci]; if (q.Count < 4) continue;
                Vector3 a = W(ToMeters(q[0]), terrain, 0.068f), b = W(ToMeters(q[1]), terrain, 0.068f), c = W(ToMeters(q[2]), terrain, 0.068f), d = W(ToMeters(q[3]), terrain, 0.068f);
                AddTopTri(gb, "#SW_CURB", curbCol, a, b, c);
                AddTopTri(gb, "#SW_CURB", curbCol, a, c, d);
            }
            if (it.HasCrosswalk)
            {
                for (int ci = 0; ci < it.Crosswalks.Count; ci++)
                {
                    var r = it.Crosswalks[ci]; if (r.Count < 4) continue;
                    Vector3 a = W(ToMeters(r[0]), terrain, 0.05f), b = W(ToMeters(r[1]), terrain, 0.05f), cc = W(ToMeters(r[2]), terrain, 0.05f), d = W(ToMeters(r[3]), terrain, 0.05f);
                    gb.AddQuad("#SW_CROSS", crossCol, a, b, cc, d, Vector3.up);
                }
                for (int si = 0; si < it.StopLines.Count; si++)
                {
                    var r = it.StopLines[si]; if (r.Count < 4) continue;
                    Vector3 a = W(ToMeters(r[0]), terrain, 0.05f), b = W(ToMeters(r[1]), terrain, 0.05f), cc = W(ToMeters(r[2]), terrain, 0.05f), d = W(ToMeters(r[3]), terrain, 0.05f);
                    gb.AddQuad("#SW_STOP", crossCol, a, b, cc, d, Vector3.up);
                }
            }
            if (it.HasCurbRamp)
            {
                for (int ri = 0; ri < it.CurbRamps.Count; ri++)
                {
                    Vector2 rc = ToMeters(it.CurbRamps[ri]); float s = 0.9f;
                    Vector3 a = W(new Vector2(rc.x - s, rc.y - s), terrain, 0.062f), b = W(new Vector2(rc.x + s, rc.y - s), terrain, 0.062f), cc = W(new Vector2(rc.x + s, rc.y + s), terrain, 0.062f), d = W(new Vector2(rc.x - s, rc.y + s), terrain, 0.062f);
                    gb.AddQuad("#SW_RAMP", rampCol, a, b, cc, d, Vector3.up);
                }
            }
        }
    }

    private static void AddTopTri(SidewalkMeshBuilder gb, string key, Color col, Vector3 a, Vector3 b, Vector3 c)
    {
        if (Vector3.Cross(b - a, c - a).y < 0f) { var t = b; b = c; c = t; }
        gb.AddTri(key, col, a, b, c);
    }

    private static Vector2 ToMeters(GeoPoint p) { return new Vector2(p.X, p.Y); }
    private static Vector3 W(Vector2 p, ProceduralTerrain terrain, float lift)
    {
        float x = p.x * M2W, z = p.y * M2W;
        return new Vector3(x, SidewalkMeshBuilder.GroundHeight(terrain, x, z) + lift, z);
    }
}
