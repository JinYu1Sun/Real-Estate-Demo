using System.Collections.Generic;
using UnityEngine;
using RealEstateDemo.Core;

// 人行道地面 / 路缘石 Mesh 生成器的共享几何构建器（按颜色合并为少量 SubMesh）
public class SidewalkMeshBuilder
{
    public Dictionary<string, List<Vector3>> Verts = new Dictionary<string, List<Vector3>>();
    public Dictionary<string, List<Vector3>> Normals = new Dictionary<string, List<Vector3>>();
    public Dictionary<string, List<int>> Tris = new Dictionary<string, List<int>>();
    public Dictionary<string, Color> Colors = new Dictionary<string, Color>();

    public void Ensure(string key, Color col)
    {
        if (!Verts.ContainsKey(key)) { Verts[key] = new List<Vector3>(256); Normals[key] = new List<Vector3>(256); Tris[key] = new List<int>(512); Colors[key] = col; }
    }

    public void AddQuad(string key, Color col, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        Ensure(key, col); normal.Normalize();
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0f) { var tmp = b; b = d; d = tmp; }
        int i0 = Verts[key].Count;
        Verts[key].Add(a); Verts[key].Add(b); Verts[key].Add(c); Verts[key].Add(d);
        for (int i = 0; i < 4; i++) Normals[key].Add(normal);
        Tris[key].Add(i0); Tris[key].Add(i0 + 1); Tris[key].Add(i0 + 2); Tris[key].Add(i0); Tris[key].Add(i0 + 2); Tris[key].Add(i0 + 3);
    }

    // 轴对齐盒子（世界单位坐标）
    public void AddBox(string key, Color col, Vector3 center, Vector3 size)
    {
        Ensure(key, col);
        Vector3 h = size * 0.5f;
        Vector3 c = center;
        Vector3[] v = { c + new Vector3(-h.x, -h.y, -h.z), c + new Vector3(h.x, -h.y, -h.z), c + new Vector3(h.x, -h.y, h.z), c + new Vector3(-h.x, -h.y, h.z), c + new Vector3(-h.x, h.y, -h.z), c + new Vector3(h.x, h.y, -h.z), c + new Vector3(h.x, h.y, h.z), c + new Vector3(-h.x, h.y, h.z) };
        AddQuad(key, col, v[0], v[1], v[2], v[3], Vector3.down); AddQuad(key, col, v[4], v[7], v[6], v[5], Vector3.up);
        AddQuad(key, col, v[0], v[4], v[5], v[1], Vector3.back); AddQuad(key, col, v[3], v[2], v[6], v[7], Vector3.forward);
        AddQuad(key, col, v[0], v[3], v[7], v[4], Vector3.left); AddQuad(key, col, v[1], v[5], v[6], v[2], Vector3.right);
    }

    public void AddTri(string key, Color col, Vector3 a, Vector3 b, Vector3 c)
    {
        Ensure(key, col); Vector3 nrm = Vector3.Cross(b - a, c - a); if (nrm.sqrMagnitude < 1e-9f) return; nrm.Normalize();
        int i0 = Verts[key].Count; Verts[key].Add(a); Verts[key].Add(b); Verts[key].Add(c);
        Normals[key].Add(nrm); Normals[key].Add(nrm); Normals[key].Add(nrm);
        Tris[key].Add(i0); Tris[key].Add(i0 + 1); Tris[key].Add(i0 + 2);
    }

    public GameObject BuildObject(string name)
    {
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var trisList = new List<List<int>>(); var mats = new List<Material>();
        foreach (var kv in Verts)
        {
            if (kv.Value.Count == 0) continue;
            int baseIdx = verts.Count; verts.AddRange(kv.Value); norms.AddRange(Normals[kv.Key]);
            var tl = new List<int>(Tris[kv.Key].Count); for (int q = 0; q < Tris[kv.Key].Count; q++) tl.Add(Tris[kv.Key][q] + baseIdx);
            trisList.Add(tl);
            var m = new Material(Shader.Find("Standard")); m.color = Colors[kv.Key]; m.SetFloat("_Glossiness", 0.08f); mats.Add(m);
        }
        if (verts.Count == 0) return null;
        var mesh = new Mesh { name = name };
        mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.subMeshCount = trisList.Count;
        for (int i = 0; i < trisList.Count; i++) mesh.SetTriangles(trisList[i], i);
        mesh.RecalculateBounds();
        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = mats.ToArray();
        return go;
    }

    public static float GroundHeight(ProceduralTerrain terrain, float wx, float wz)
    {
        if (terrain == null || terrain.Heights == null) return 0f;
        int w = terrain.Width, h = terrain.Height;
        float fx = Mathf.Clamp(wx, 0f, w - 1.001f), fz = Mathf.Clamp(wz, 0f, h - 1.001f);
        int x0 = (int)fx, z0 = (int)fz, x1 = Mathf.Min(w - 1, x0 + 1), z1 = Mathf.Min(h - 1, z0 + 1);
        float tx = fx - x0, tz = fz - z0;
        float hh = Mathf.Lerp(Mathf.Lerp(terrain.Heights[z0 * w + x0], terrain.Heights[z0 * w + x1], tx), Mathf.Lerp(terrain.Heights[z1 * w + x0], terrain.Heights[z1 * w + x1], tx), tz);
        return hh * terrain.WorldHeightScale;
    }
}

// 人行道地面 Mesh 生成器：读取 SidewalkPlan 两侧内外边界，生成连续抬高的人行道地面与路缘石，再调用路口与设施生成器
public static class SidewalkMeshGenerator
{
    private const float M2W = 0.1f; // 1 格 = 10m = 1 世界单位
    private const float Lift = 0.055f; // 人行道抬高（世界单位）
    private const float CurbH = 0.075f;

    public static GameObject Build(SidewalkPlan plan, ProceduralTerrain terrain, Transform parent = null)
    {
        if (plan == null) return null;
        var gb = new SidewalkMeshBuilder();
        Color paving = new Color(0.74f, 0.73f, 0.69f), stone = new Color(0.68f, 0.66f, 0.60f), brick = new Color(0.62f, 0.43f, 0.35f);
        Color board = new Color(0.54f, 0.42f, 0.29f), shared = new Color(0.55f, 0.55f, 0.52f), concrete = new Color(0.60f, 0.60f, 0.58f);
        Color curbCol = new Color(0.48f, 0.48f, 0.46f); // 路缘石：中灰色细条
        for (int si = 0; si < plan.Segments.Count; si++)
        {
            var s = plan.Segments[si]; if (s.Centerline == null || s.Centerline.Count < 2) continue;
            Color col; string key;
            switch (s.Surface)
            {
                case SidewalkSurface.StoneOldTown: col = stone; key = "#SW_STONE"; break;
                case SidewalkSurface.BrickOldTown: col = brick; key = "#SW_BRICK"; break;
                case SidewalkSurface.WaterfrontBoardwalk: col = board; key = "#SW_BOARD"; break;
                case SidewalkSurface.SharedStreet: col = shared; key = "#SW_SHARED"; break;
                case SidewalkSurface.ConcreteIndustrial: col = concrete; key = "#SW_CONC"; break;
                default: col = paving; key = "#SW_PAVE"; break;
            }
            AddCarriageway(gb, s, terrain);
            AddStrip(gb, key, col, s.LeftInner, s.LeftOuter, terrain, Lift);
            AddStrip(gb, key, col, s.RightInner, s.RightOuter, terrain, Lift);
            AddCurb(gb, "#SW_CURB", curbCol, s.LeftInner, terrain, 0f, Lift + CurbH);
            AddCurb(gb, "#SW_CURB", curbCol, s.RightInner, terrain, 0f, Lift + CurbH);
        }
        IntersectionSidewalkGenerator.Append(gb, plan, terrain);
        SidewalkPropGenerator.Append(gb, plan, terrain);
        var go = gb.BuildObject("Stage6_Sidewalks");
        if (go != null && parent != null) go.transform.SetParent(parent, false);
        return go;
    }

    // 车行道沥青面层（左右路缘内边界之间）+ 道路边线 + 主干道中心线，使道路宽度与边界清晰可见
    private static void AddCarriageway(SidewalkMeshBuilder gb, SidewalkSegment s, ProceduralTerrain terrain)
    {
        int n = Mathf.Min(s.LeftInner.Count, s.RightInner.Count); if (n < 2) return;
        Color asphalt = new Color(0.24f, 0.26f, 0.28f), edgeCol = new Color(0.90f, 0.88f, 0.80f), centerCol = new Color(0.88f, 0.80f, 0.42f);
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 l0 = P(s.LeftInner[i], terrain, 0.022f), l1 = P(s.LeftInner[i + 1], terrain, 0.022f);
            Vector3 r0 = P(s.RightInner[i], terrain, 0.022f), r1 = P(s.RightInner[i + 1], terrain, 0.022f);
            gb.AddQuad("#ROAD_ASPHALT", asphalt, l0, l1, r1, r0, Vector3.up);
            AddLineQuad(gb, "#ROAD_EDGE", edgeCol, s.LeftInner[i], s.LeftInner[i + 1], s.RightInner[i], s.RightInner[i + 1], 0.045f, 0.018f, terrain, 0.028f);
            AddLineQuad(gb, "#ROAD_EDGE", edgeCol, s.RightInner[i], s.RightInner[i + 1], s.LeftInner[i], s.LeftInner[i + 1], 0.045f, 0.018f, terrain, 0.028f);
            if (s.Class == RoadClass.Highway || s.Class == RoadClass.Primary)
            {
                Vector2 m0 = new Vector2((s.LeftInner[i].X + s.RightInner[i].X) * 0.5f, (s.LeftInner[i].Y + s.RightInner[i].Y) * 0.5f);
                Vector2 m1 = new Vector2((s.LeftInner[i + 1].X + s.RightInner[i + 1].X) * 0.5f, (s.LeftInner[i + 1].Y + s.RightInner[i + 1].Y) * 0.5f);
                Vector3 a = P(new GeoPoint(m0.x, m0.y), terrain, 0.030f), b = P(new GeoPoint(m1.x, m1.y), terrain, 0.030f);
                Vector3 dir = (b - a); float len = dir.magnitude;
                if (len > 1e-4f) { dir /= len; Vector3 side = Vector3.Cross(Vector3.up, dir).normalized * 0.035f; gb.AddQuad("#ROAD_CENTER", centerCol, a - side, b - side, b + side, a + side, Vector3.up); }
            }
        }
    }

    private static void AddLineQuad(SidewalkMeshBuilder gb, string key, Color col, GeoPoint a0, GeoPoint a1, GeoPoint b0, GeoPoint b1, float insetM, float widthM, ProceduralTerrain terrain, float lift)
    {
        Vector2 A0 = new Vector2(a0.X, a0.Y), A1 = new Vector2(a1.X, a1.Y);
        Vector2 dir0 = new Vector2(b0.X - a0.X, b0.Y - a0.Y); float l0 = dir0.magnitude; if (l0 < 1e-3f) return; dir0 /= l0;
        Vector2 dir1 = new Vector2(b1.X - a1.X, b1.Y - a1.Y); float l1 = dir1.magnitude; if (l1 < 1e-3f) return; dir1 /= l1;
        Vector2 p0 = A0 + dir0 * insetM, p1 = A1 + dir1 * insetM, q0 = A0 + dir0 * (insetM + widthM), q1 = A1 + dir1 * (insetM + widthM);
        Vector3 v0 = P(new GeoPoint(p0.x, p0.y), terrain, lift), v1 = P(new GeoPoint(p1.x, p1.y), terrain, lift), v2 = P(new GeoPoint(q1.x, q1.y), terrain, lift), v3 = P(new GeoPoint(q0.x, q0.y), terrain, lift);
        gb.AddQuad(key, col, v0, v1, v2, v3, Vector3.up);
    }

    private static void AddStrip(SidewalkMeshBuilder gb, string key, Color col, List<GeoPoint> inner, List<GeoPoint> outer, ProceduralTerrain terrain, float lift)
    {
        int n = Mathf.Min(inner.Count, outer.Count);
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 a = P(inner[i], terrain, lift), b = P(inner[i + 1], terrain, lift), c = P(outer[i + 1], terrain, lift), d = P(outer[i], terrain, lift);
            gb.AddQuad(key, col, a, b, c, d, Vector3.up);
        }
    }

    private static void AddCurb(SidewalkMeshBuilder gb, string key, Color col, List<GeoPoint> edge, ProceduralTerrain terrain, float y0Off, float y1Off)
    {
        for (int i = 0; i < edge.Count - 1; i++)
        {
            float x0 = edge[i].X * M2W, z0 = edge[i].Y * M2W, x1 = edge[i + 1].X * M2W, z1 = edge[i + 1].Y * M2W;
            float g0 = SidewalkMeshBuilder.GroundHeight(terrain, x0, z0), g1 = SidewalkMeshBuilder.GroundHeight(terrain, x1, z1);
            Vector3 a = new Vector3(x0, g0 + y0Off, z0), b = new Vector3(x1, g1 + y0Off, z1), c = new Vector3(x1, g1 + y1Off, z1), d = new Vector3(x0, g0 + y1Off, z0);
            Vector3 nrm = new Vector3(z1 - z0, 0, -(x1 - x0)).normalized;
            if (nrm.sqrMagnitude < 1e-5f) nrm = Vector3.up;
            gb.AddQuad(key, col, a, b, c, d, nrm);
        }
    }

    private static Vector3 P(GeoPoint p, ProceduralTerrain terrain, float lift)
    {
        float x = p.X * M2W, z = p.Y * M2W;
        return new Vector3(x, SidewalkMeshBuilder.GroundHeight(terrain, x, z) + lift, z);
    }
}
