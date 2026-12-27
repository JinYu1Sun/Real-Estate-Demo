using System.Collections.Generic;
using UnityEngine;
using RealEstateDemo.Core;

// 第五阶段程序化建筑 Mesh 工厂（Cities: Skylines 风格的低多边形体块 + 立面细节，全部合并为少量 SubMesh，不为每扇窗/阳台创建 GameObject）。
// - 正确计算法线与三角形绕序（修复建筑发黑 / 背面被剔除）；
// - 采样地块四角地形高度：地基从最低角向下延伸、主体从最高角起算，避免悬空 / 埋入；
// - 按类别造型：多层住宅坡屋顶+阳台；高层住宅/写字楼裙楼+塔楼+设备层；商业裙楼+橱窗+雨棚；工业大跨坡屋顶+装卸平台；体育馆八角形+穹顶；
// - 全图生成用轻量细节（highDetail=false），样式展示板用高细节（highDetail=true）。
public static class BuildingMeshFactory
{
    private const float MeterToWorld = 0.1f; // 1 格 = 10m = 1 世界单位

    private class Bucket
    {
        public List<Vector3> v = new List<Vector3>(256);
        public List<Vector3> n = new List<Vector3>(256);
        public List<int> t = new List<int>(512);
    }

    private static readonly Color GlassBlue = new Color(0.42f, 0.63f, 0.76f);
    private static readonly Color GlassDark = new Color(0.20f, 0.27f, 0.32f);
    private static readonly Color WindowWarm = new Color(0.88f, 0.82f, 0.62f);

    public static GameObject Build(BuildingPlan plan, ProceduralTerrain terrain, Transform parent = null, int maxBuildings = 30000, bool highDetail = false)
    {
        if (plan == null || plan.Buildings.Count == 0) return null;
        var buckets = new Dictionary<string, Bucket>();
        var vc = new Dictionary<string, Color>();
        int count = 0;
        for (int i = 0; i < plan.Buildings.Count && count < maxBuildings; i++)
        {
            var b = plan.Buildings[i]; if (b.Footprint == null || b.Footprint.Count < 4) continue;
            AddBuilding(b, terrain, buckets, vc, highDetail);
            count++;
        }
        if (buckets.Count == 0) return null;
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var trisList = new List<List<int>>(); var mats = new List<Material>();
        foreach (var kv in buckets)
        {
            if (kv.Value.t.Count == 0) continue;
            int baseIdx = verts.Count; verts.AddRange(kv.Value.v); norms.AddRange(kv.Value.n);
            var tl = new List<int>(kv.Value.t.Count); for (int q = 0; q < kv.Value.t.Count; q++) tl.Add(kv.Value.t[q] + baseIdx);
            trisList.Add(tl);
            Color col; if (!vc.TryGetValue(kv.Key, out col)) { if (!ColorUtility.TryParseHtmlString(kv.Key, out col)) col = new Color(0.78f, 0.76f, 0.72f); }
            var mat = new Material(Shader.Find("Standard"));
            mat.color = col; mat.SetFloat("_Glossiness", kv.Key == "#GLASS" ? 0.78f : 0.12f); mat.SetFloat("_Metallic", kv.Key == "#GLASS" ? 0.35f : 0.0f);
            mats.Add(mat);
        }
        var mesh = new Mesh { name = "Stage5_Buildings" };
        mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(verts); mesh.SetNormals(norms);
        mesh.subMeshCount = trisList.Count;
        for (int i = 0; i < trisList.Count; i++) mesh.SetTriangles(trisList[i], i);
        mesh.RecalculateBounds();
        var go = new GameObject("Stage5_Buildings");
        if (parent != null) go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterials = mats.ToArray();
        return go;
    }

    // ---------- 单栋建筑组装 ----------
    private static void AddBuilding(BuildingData b, ProceduralTerrain terrain, Dictionary<string, Bucket> buckets, Dictionary<string, Color> vc, bool detailed)
    {
        // 占地四角（世界坐标 x,z）；规范为逆时针（从 +Y 俯视）
        Vector2[] p = new Vector2[4];
        int n = Mathf.Min(4, b.Footprint.Count);
        if (n < 4) return;
        for (int i = 0; i < 4; i++) p[i] = new Vector2(b.Footprint[i].X * MeterToWorld, b.Footprint[i].Y * MeterToWorld);
        float area2 = 0f; for (int i = 0; i < 4; i++) { var a = p[i]; var c = p[(i + 1) % 4]; area2 += a.x * c.y - c.x * a.y; }
        if (area2 < 0f) { var tmp = p[1]; p[1] = p[3]; p[3] = tmp; }
        float gMin = 9999f, gMax = -9999f;
        for (int i = 0; i < 4; i++)
        {
            float gh = GroundHeight(terrain, p[i].x, p[i].y);
            if (gh < gMin) gMin = gh;
            if (gh > gMax) gMax = gh;
        }
        float baseY = gMin - 0.35f;           // 地基向下埋一点，覆盖坡地缝隙
        float groundY = Mathf.Max(gMax, baseY + 0.2f);
        float hWorld = Mathf.Max(0.9f, b.HeightM * MeterToWorld);
        float topY = groundY + hWorld;

        string bodyKey = string.IsNullOrEmpty(b.ColorHex) ? "#C9C4B8" : b.ColorHex;
        Color bodyCol; if (!ColorUtility.TryParseHtmlString(bodyKey, out bodyCol)) bodyCol = new Color(0.78f, 0.76f, 0.72f);
        Color roofCol = bodyCol * 0.62f; roofCol.a = 1f;
        Color trimCol = bodyCol * 0.80f; trimCol.a = 1f;
        string roofKey = ColorUtility.ToHtmlStringRGB(roofCol);
        string trimKey = ColorUtility.ToHtmlStringRGB(trimCol);
        vc[bodyKey] = bodyCol; vc[roofKey] = roofCol; vc[trimKey] = trimCol; vc["#GLASS"] = GlassBlue; vc["#GLASS_D"] = GlassDark; vc["#WIN_WARM"] = WindowWarm;
        bool glassTower = b.Category == BuildingCategory.Office || b.Category == BuildingCategory.OfficeTower || b.Category == BuildingCategory.Mall;
        bool residential = b.Category == BuildingCategory.ResidentialLow || b.Category == BuildingCategory.ResidentialMid || b.Category == BuildingCategory.ResidentialHigh;
        bool industrial = b.Category == BuildingCategory.Factory || b.Category == BuildingCategory.Warehouse || b.Category == BuildingCategory.Logistics;
        bool publicB = b.Category == BuildingCategory.School || b.Category == BuildingCategory.Hospital || b.Category == BuildingCategory.Government || b.Category == BuildingCategory.Stadium;
        bool pitched = (b.RoofModule != null && (b.RoofModule.Contains("坡") || b.RoofModule.Contains("双坡"))) || b.Category == BuildingCategory.ResidentialLow || industrial;

        // ---- 地基 / 裙楼 / 塔楼轮廓 ----
        Vector2[] basePoly = InsetPoly(p, 0f);
        AddPrism(buckets, basePoly, baseY, groundY + 0.15f, trimKey, false, 0f); // 地基（深色，不写屋顶）
        bool stepped = (b.Category == BuildingCategory.OfficeTower || b.Category == BuildingCategory.ResidentialHigh || b.Category == BuildingCategory.Hospital || b.Category == BuildingCategory.Government) && hWorld > 2.2f && b.Floors >= 6;
        Vector2[] bodyPoly = basePoly;
        float bodyTop = topY;
        if (stepped)
        {
            // 裙楼（底部 30% 高度、满占地）+ 塔楼（上部 70%、内缩 12%）+ 顶部设备层
            float podiumTop = groundY + hWorld * 0.30f;
            AddPrism(buckets, basePoly, groundY + 0.15f, podiumTop, bodyKey, false, 0f);
            Vector2 center = PolyCenter(basePoly);
            bodyPoly = ScalePoly(basePoly, center, 0.86f);
            AddPrism(buckets, bodyPoly, podiumTop, topY, bodyKey, false, 0f);
        }
        else
        {
            // 商业裙楼：底层 30% 略外扩形成沿街商业裙房
            if (b.Category == BuildingCategory.Mall || b.Category == BuildingCategory.Shop)
            {
                float podiumTop = groundY + Mathf.Min(hWorld * 0.42f, b.FloorHeight * MeterToWorld * 1.8f);
                AddPrism(buckets, basePoly, groundY + 0.15f, podiumTop, bodyKey, false, 0f);
                if (topY > podiumTop + 0.1f)
                {
                    Vector2 center = PolyCenter(basePoly);
                    bodyPoly = ScalePoly(basePoly, center, 0.90f);
                    AddPrism(buckets, bodyPoly, podiumTop, topY, bodyKey, false, 0f);
                }
            }
            else AddPrism(buckets, basePoly, groundY + 0.15f, topY, bodyKey, false, 0f);
        }
        // 主体墙面（不含顶盖）
        // 说明：AddPrism 已在上面绘制完整墙体+顶盖，下面补立面细节（窗带 / 阳台 / 雨棚 / 入口 / 装卸平台 / 屋顶造型）

        // ---- 窗带 / 幕墙 ----
        string winKey = glassTower ? "#GLASS" : (residential ? "#GLASS_D" : publicB ? "#GLASS_D" : industrial ? "#GLASS_D" : "#GLASS_D");
        int detailFloors = detailed ? Mathf.Min(b.Floors, 18) : Mathf.Min(b.Floors, 5);
        AddFacadeBands(buckets, bodyPoly, groundY + 0.15f, topY, b.Floors, detailFloors, winKey, glassTower, detailed, b.Category);

        // ---- 底层橱窗 / 入口雨棚（仅高细节展示板；全图轻量模式用窗带统一表达） ----
        if (detailed)
        {
            if (b.Category == BuildingCategory.Shop || b.Category == BuildingCategory.Mall || b.Category == BuildingCategory.Office || b.Category == BuildingCategory.OfficeTower)
                AddGroundStorefront(buckets, bodyPoly, groundY + 0.15f, Mathf.Min(groundY + 0.15f + b.FloorHeight * MeterToWorld * 1.1f, topY), groundY);
            if (publicB && b.Category != BuildingCategory.Stadium)
                AddGroundStorefront(buckets, bodyPoly, groundY + 0.15f, Mathf.Min(groundY + 0.15f + b.FloorHeight * MeterToWorld * 0.9f, topY), groundY);
            // ---- 阳台（住宅多层 / 高层 / 老城普通住宅的街面）----
            if (residential && b.Floors >= 3) AddBalconies(buckets, bodyPoly, groundY + 0.15f, topY, b.Floors, trimKey);
            // ---- 工业装卸平台 ----
            if (industrial) AddLoadingDock(buckets, bodyPoly, groundY, trimKey, roofKey);
        }

        // ---- 屋顶 ----
        if (b.Category == BuildingCategory.Stadium)
            AddStadiumDome(buckets, bodyPoly, topY, roofKey, bodyKey);
        else if (pitched && !stepped)
            AddGableRoof(buckets, bodyPoly, topY, roofKey);
        else
        {
            AddRoofCap(buckets, bodyPoly, topY, roofKey, 0.10f);
            // 屋顶设备层（高层 / 写字楼 / 医院）
            if (stepped || b.Floors >= 8)
            {
                Vector2 center = PolyCenter(bodyPoly);
                var eq = ScalePoly(bodyPoly, center, 0.42f);
                AddPrism(buckets, eq, topY, topY + Mathf.Min(1.1f, hWorld * 0.12f + 0.35f), trimKey, true, 0f);
            }
            // 老城 / 商业入口小阁楼 / 屋顶构筑
            if (detailed && residential && b.Floors <= 5)
            {
                Vector2 center = PolyCenter(bodyPoly);
                var dormer = ScalePoly(bodyPoly, center, 0.28f);
                AddPrism(buckets, dormer, topY, topY + 0.55f, roofKey, true, 0f);
            }
        }
    }

    // 完整棱柱：四面墙 + 顶盖（outward normal 正确绕序；可选是否画顶盖）
    private static void AddPrism(Dictionary<string, Bucket> buckets, Vector2[] poly, float y0, float y1, string colorKey, bool cap, float capLift)
    {
        if (y1 <= y0 + 0.01f) return;
        int n = poly.Length;
        Bucket wall = GetBucket(buckets, colorKey);
        for (int i = 0; i < n; i++)
        {
            Vector2 a = poly[i], c = poly[(i + 1) % n];
            Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y);
            if (e.sqrMagnitude < 1e-8f) continue;
            e.Normalize();
            Vector3 nrm = new Vector3(e.z, 0, -e.x); // 逆时针多边形外边法线
            Vector3 p0 = new Vector3(a.x, y0, a.y), p1 = new Vector3(c.x, y0, c.y), p2 = new Vector3(c.x, y1, c.y), p3 = new Vector3(a.x, y1, a.y);
            AddQuad(wall, p0, p1, p2, p3, nrm);
        }
        if (cap)
        {
            float yy = y1 + capLift;
            AddRoofCap(buckets, poly, yy, colorKey, 0f);
        }
    }

    private static void AddRoofCap(Dictionary<string, Bucket> buckets, Vector2[] poly, float y, string colorKey, float lift)
    {
        Bucket roof = GetBucket(buckets, colorKey);
        var pts = new List<Vector3>(poly.Length);
        for (int i = 0; i < poly.Length; i++) pts.Add(new Vector3(poly[i].x, y + lift, poly[i].y));
        AddPolygon(roof, pts, Vector3.up, true);
        // 屋顶女儿墙（略高出一点点）
        AddPrism(buckets, poly, y, y + 0.12f + lift, colorKey, false, 0f);
    }

    // 给定逆时针多边形（俯视）添加凸多边形顶面（扇形三角化），normal 朝上/下
    private static void AddPolygon(Bucket bk, List<Vector3> pts, Vector3 normal, bool ensureUp)
    {
        int n = pts.Count; if (n < 3) return;
        // 计算多边形中心扇形，保证凸/简单多边形都能画出
        Vector3 cen = Vector3.zero; for (int i = 0; i < n; i++) cen += pts[i]; cen /= n;
        int ci = bk.v.Count; bk.v.Add(cen); bk.n.Add(normal);
        for (int i = 0; i < n; i++) { bk.v.Add(pts[i]); bk.n.Add(normal); }
        for (int i = 0; i < n; i++)
        {
            int a = ci + 1 + i, b = ci + 1 + ((i + 1) % n);
            // 以 normal 方向判定绕序
            Vector3 va = pts[i] - cen, vb = pts[(i + 1) % n] - cen;
            Vector3 cn = Vector3.Cross(vb, va); // 朝上时看 x,z 平面
            // 简单稳妥：直接用 double-sided 方式检测：输出 (cen, a, b) 若与 normal 同向，否则 (cen,b,a)
            if (Vector3.Dot(Vector3.Cross(pts[i] - cen, pts[(i + 1) % n] - cen), normal) >= 0f) { bk.t.Add(ci); bk.t.Add(a); bk.t.Add(b); }
            else { bk.t.Add(ci); bk.t.Add(b); bk.t.Add(a); }
        }
    }

    // 双坡（人字）屋顶：屋脊平行于长边，含山墙三角
    private static void AddGableRoof(Dictionary<string, Bucket> buckets, Vector2[] poly, float eaveY, string colorKey)
    {
        Bucket roof = GetBucket(buckets, colorKey);
        int n = poly.Length; if (n != 4) { AddRoofCap(buckets, poly, eaveY, colorKey, 0f); return; }
        Vector2 p0 = poly[0], p1 = poly[1], p2 = poly[2], p3 = poly[3];
        float l01 = Vector2.Distance(p0, p1), l12 = Vector2.Distance(p1, p2);
        Vector2 rA, rB, eA, eB, g1, g2;
        if (l01 >= l12) { rA = (p0 + p3) * 0.5f; rB = (p1 + p2) * 0.5f; eA = p0; eB = p1; g1 = p3; g2 = p2; }
        else { rA = (p0 + p1) * 0.5f; rB = (p3 + p2) * 0.5f; eA = p1; eB = p2; g1 = p0; g2 = p3; }
        float span = Vector2.Distance(eA, g1);
        float ridgeH = Mathf.Clamp(span * 0.30f, 0.35f, 2.2f);
        Vector3 a0 = new Vector3(eA.x, eaveY, eA.y), b0 = new Vector3(eB.x, eaveY, eB.y);
        Vector3 a1 = new Vector3(rA.x, eaveY + ridgeH, rA.y), b1 = new Vector3(rB.x, eaveY + ridgeH, rB.y);
        Vector3 c0 = new Vector3(g1.x, eaveY, g1.y), d0 = new Vector3(g2.x, eaveY, g2.y);
        // 两片坡屋面
        AddQuad(roof, a0, b0, b1, a1, Vector3.up);
        AddQuad(roof, c0, d0, b1, a1, Vector3.up);
        // 山墙三角
        Bucket wall = GetBucket(buckets, colorKey);
        AddTri(wall, a0, a1, c0); AddTri(wall, b0, d0, b1);
        // 屋脊 / 檐口渲染略深 (与屋面同色)
    }

    // 体育馆：切角八角形 + 浅穹顶
    private static void AddStadiumDome(Dictionary<string, Bucket> buckets, Vector2[] poly, float topY, string roofKey, string bodyKey)
    {
        Bucket roof = GetBucket(buckets, roofKey);
        Vector2 cen = PolyCenter(poly);
        int n = poly.Length;
        Vector3 apex = new Vector3(cen.x, topY + 1.6f, cen.y);
        for (int i = 0; i < n; i++)
        {
            Vector2 a = poly[i], c = poly[(i + 1) % n];
            AddTri(roof, new Vector3(a.x, topY, a.y), new Vector3(c.x, topY, c.y), apex);
        }
        AddRoofCap(buckets, poly, topY, roofKey, 0f);
    }

    // 立面窗带：每层沿四面墙画一圈窗带；幕墙楼画整条玻璃带
    private static void AddFacadeBands(Dictionary<string, Bucket> buckets, Vector2[] poly, float yBase, float yTop, int floors, int drawFloors, string winKey, bool curtain, bool detailed, BuildingCategory cat)
    {
        if (yTop <= yBase + 0.15f) return;
        Bucket wb = GetBucket(buckets, winKey);
        int n = poly.Length;
        float totalH = yTop - yBase;
        if (!detailed)
        {
            // 全图轻量模式：每面墙只画一条连续窗带，控制几万栋建筑时的顶点数
            float yb = yBase + totalH * (curtain ? 0.16f : 0.34f), yt = yBase + totalH * (curtain ? 0.86f : 0.70f);
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i], c = poly[(i + 1) % n];
                Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len < 0.3f) continue;
                e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x); Vector3 off = nrm * 0.012f;
                float a0 = len * 0.08f, a1 = len * 0.92f;
                Vector3 pA0 = new Vector3(a.x, yb, a.y) + e * a0 + off, pB0 = new Vector3(a.x, yb, a.y) + e * a1 + off;
                Vector3 pA1 = new Vector3(a.x, yt, a.y) + e * a0 + off, pB1 = new Vector3(a.x, yt, a.y) + e * a1 + off;
                AddQuad(wb, pA0, pB0, pB1, pA1, nrm);
            }
            return;
        }
        int showFloors = Mathf.Max(1, drawFloors);
        float fh = totalH / showFloors;
        for (int f = 0; f < showFloors; f++)
        {
            float yb = yBase + f * fh + fh * 0.30f;
            float yt = yBase + f * fh + fh * 0.74f;
            if (f == 0) { yb = yBase + fh * 0.42f; yt = yBase + fh * 0.80f; } // 底层留门洞/橱窗由 storefront 负责
            if (curtain) { yb = yBase + f * fh + fh * 0.12f; yt = yBase + f * fh + fh * 0.92f; }
            for (int i = 0; i < n; i++)
            {
                Vector2 a = poly[i], c = poly[(i + 1) % n];
                Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len < 0.3f) continue;
                e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x);
                Vector3 off = nrm * 0.012f;
                if (curtain)
                {
                    // 幕墙：整段玻璃带 + 竖向分格靠间缝（简单起见留 8% 两头缩进）
                    float a0 = len * 0.06f, a1 = len * 0.94f;
                    Vector3 pA0 = new Vector3(a.x, yb, a.y) + e * a0 + off, pB0 = new Vector3(a.x, yb, a.y) + e * a1 + off;
                    Vector3 pA1 = new Vector3(a.x, yt, a.y) + e * a0 + off, pB1 = new Vector3(a.x, yt, a.y) + e * a1 + off;
                    AddQuad(wb, pA0, pB0, pB1, pA1, nrm);
                }
                else
                {
                    int cols = Mathf.Max(1, Mathf.RoundToInt(len / (detailed ? 1.05f : 1.6f)));
                    float margin = len * 0.06f, usable = len - margin * 2f;
                    if (usable <= 0.1f) continue;
                    float cw = usable / cols;
                    for (int q = 0; q < cols; q++)
                    {
                        float a0 = margin + q * cw + cw * 0.18f, a1 = margin + q * cw + cw * 0.82f;
                        Vector3 pA0 = new Vector3(a.x, yb, a.y) + e * a0 + off, pB0 = new Vector3(a.x, yb, a.y) + e * a1 + off;
                        Vector3 pA1 = new Vector3(a.x, yt, a.y) + e * a0 + off, pB1 = new Vector3(a.x, yt, a.y) + e * a1 + off;
                        AddQuad(wb, pA0, pB0, pB1, pA1, nrm);
                    }
                }
            }
        }
    }

    private static void AddGroundStorefront(Dictionary<string, Bucket> buckets, Vector2[] poly, float yb, float yt, float groundY)
    {
        if (yt <= yb + 0.08f) return;
        Bucket gl = GetBucket(buckets, "#GLASS");
        int n = poly.Length;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = poly[i], c = poly[(i + 1) % n];
            Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len < 0.6f) continue;
            e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x); Vector3 off = nrm * 0.016f;
            float a0 = len * 0.10f, a1 = len * 0.90f;
            Vector3 pA0 = new Vector3(a.x, yb, a.y) + e * a0 + off, pB0 = new Vector3(a.x, yb, a.y) + e * a1 + off;
            Vector3 pA1 = new Vector3(a.x, yt, a.y) + e * a0 + off, pB1 = new Vector3(a.x, yt, a.y) + e * a1 + off;
            AddQuad(gl, pA0, pB0, pB1, pA1, nrm);
        }
        // 入口雨棚（第一面墙）
        if (n >= 1)
        {
            Vector2 a = poly[0], c = poly[1];
            Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len > 1f)
            {
                e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x);
                Vector3 mid = new Vector3((a.x + c.x) * 0.5f, yt + 0.05f, (a.y + c.y) * 0.5f);
                AddBox(GetBucket(buckets, "#GLASS_D"), mid + nrm * 0.35f, new Vector3(len * 0.45f, 0.08f, 0.7f), 0f, nrm);
            }
        }
    }

    private static void AddBalconies(Dictionary<string, Bucket> buckets, Vector2[] poly, float yBase, float yTop, int floors, string trimKey)
    {
        Bucket tb = GetBucket(buckets, trimKey);
        int n = poly.Length; if (n < 4) return;
        Vector2 a = poly[0], c = poly[1]; // 最长边（我们已把最长边放在第一位附近由 Poly 顺序决定；这里直接用边 0）
        Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len < 1.6f) return;
        e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x);
        float totalH = yTop - yBase, fh = totalH / Mathf.Max(1, floors);
        float bw = len * 0.34f;
        for (int f = 1; f < Mathf.Min(floors, 16); f += 2)
        {
            Vector3 pos = new Vector3((a.x + c.x) * 0.5f, yBase + f * fh + 0.03f, (a.y + c.y) * 0.5f) + nrm * 0.22f;
            AddBox(tb, pos, new Vector3(bw, 0.10f, 0.42f), 0f, nrm);
        }
    }

    private static void AddLoadingDock(Dictionary<string, Bucket> buckets, Vector2[] poly, float groundY, string trimKey, string roofKey)
    {
        if (poly.Length < 4) return;
        Vector2 a = poly[0], c = poly[1];
        Vector3 e = new Vector3(c.x - a.x, 0, c.y - a.y); float len = e.magnitude; if (len < 1.5f) return;
        e /= len; Vector3 nrm = new Vector3(e.z, 0, -e.x);
        Vector3 mid = new Vector3((a.x + c.x) * 0.5f, groundY + 0.12f, (a.y + c.y) * 0.5f);
        AddBox(GetBucket(buckets, trimKey), mid + nrm * 0.35f, new Vector3(len * 0.5f, 0.28f, 0.9f), 0f, nrm);
        // 装卸门（深色矩形）
        Bucket door = GetBucket(buckets, roofKey);
        Vector3 p0 = new Vector3(a.x + e.x * len * 0.25f, groundY + 0.20f, a.y + e.z * len * 0.25f) + nrm * 0.03f;
        Vector3 p1 = new Vector3(a.x + e.x * len * 0.75f, groundY + 0.20f, a.y + e.z * len * 0.75f) + nrm * 0.03f;
        Vector3 p2 = p1 + Vector3.up * 0.34f; Vector3 p3 = p0 + Vector3.up * 0.34f;
        AddQuad(door, p0, p1, p2, p3, nrm);
    }

    // 小盒子（轴对齐方向 quat 由 nrm 决定，仅在 nrm 为轴对齐时使用；用于阳台/雨棚/装卸台等）
    private static void AddBox(Bucket bk, Vector3 center, Vector3 size, float rotDeg, Vector3 nrm)
    {
        Vector3 xAxis = Vector3.Cross(Vector3.up, nrm); if (xAxis.sqrMagnitude < 1e-4f) xAxis = Vector3.right; xAxis.Normalize();
        Vector3 yAxis = Vector3.up; Vector3 zAxis = nrm.normalized;
        Vector3 hx = xAxis * (size.x * 0.5f), hy = yAxis * (size.y * 0.5f), hz = zAxis * (size.z * 0.5f);
        Vector3 c = center;
        Vector3[] v = {
            c - hx - hy - hz, c + hx - hy - hz, c + hx - hy + hz, c - hx - hy + hz,
            c - hx + hy - hz, c + hx + hy - hz, c + hx + hy + hz, c - hx + hy + hz };
        AddQuad(bk, v[0], v[1], v[2], v[3], -yAxis);
        AddQuad(bk, v[4], v[7], v[6], v[5], yAxis);
        AddQuad(bk, v[0], v[4], v[5], v[1], -zAxis);
        AddQuad(bk, v[3], v[2], v[6], v[7], zAxis);
        AddQuad(bk, v[0], v[3], v[7], v[4], -xAxis);
        AddQuad(bk, v[1], v[5], v[6], v[2], xAxis);
    }

    private static void AddQuad(Bucket bk, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
    {
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.Cross(b - a, c - a);
        normal.Normalize();
        Vector3 nn = Vector3.Cross(b - a, c - a);
        if (Vector3.Dot(nn, normal) < 0f) { var tmp = b; b = d; d = tmp; nn = -nn; if (nn.sqrMagnitude > 1e-8f) normal = nn.normalized; }
        int i0 = bk.v.Count;
        bk.v.Add(a); bk.v.Add(b); bk.v.Add(c); bk.v.Add(d);
        bk.n.Add(normal); bk.n.Add(normal); bk.n.Add(normal); bk.n.Add(normal);
        bk.t.Add(i0); bk.t.Add(i0 + 1); bk.t.Add(i0 + 2); bk.t.Add(i0); bk.t.Add(i0 + 2); bk.t.Add(i0 + 3);
    }

    private static void AddTri(Bucket bk, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 nrm = Vector3.Cross(b - a, c - a); if (nrm.sqrMagnitude < 1e-8f) return; nrm.Normalize();
        int i0 = bk.v.Count; bk.v.Add(a); bk.v.Add(b); bk.v.Add(c); bk.n.Add(nrm); bk.n.Add(nrm); bk.n.Add(nrm);
        bk.t.Add(i0); bk.t.Add(i0 + 1); bk.t.Add(i0 + 2);
    }

    private static Bucket GetBucket(Dictionary<string, Bucket> buckets, string key)
    {
        Bucket b; if (!buckets.TryGetValue(key, out b)) { b = new Bucket(); buckets[key] = b; } return b;
    }

    private static Vector2[] InsetPoly(Vector2[] p, float inset) { return p; }
    private static Vector2 PolyCenter(Vector2[] p) { Vector2 c = Vector2.zero; for (int i = 0; i < p.Length; i++) c += p[i]; return c / p.Length; }
    private static Vector2[] ScalePoly(Vector2[] p, Vector2 center, float s)
    {
        var r = new Vector2[p.Length]; for (int i = 0; i < p.Length; i++) r[i] = center + (p[i] - center) * s; return r;
    }

    // 地形高度双线性采样（世界坐标 x,z；terrain Heights 为 grid 0..1 × WorldHeightScale）
    private static float GroundHeight(ProceduralTerrain terrain, float wx, float wz)
    {
        if (terrain == null || terrain.Heights == null) return 0f;
        int w = terrain.Width, h = terrain.Height;
        float fx = Mathf.Clamp(wx, 0f, w - 1.001f), fz = Mathf.Clamp(wz, 0f, h - 1.001f);
        int x0 = (int)fx, z0 = (int)fz; int x1 = Mathf.Min(w - 1, x0 + 1), z1 = Mathf.Min(h - 1, z0 + 1);
        float tx = fx - x0, tz = fz - z0;
        float h00 = terrain.Heights[z0 * w + x0], h10 = terrain.Heights[z0 * w + x1], h01 = terrain.Heights[z1 * w + x0], h11 = terrain.Heights[z1 * w + x1];
        float hh = Mathf.Lerp(Mathf.Lerp(h00, h10, tx), Mathf.Lerp(h01, h11, tx), tz);
        return hh * terrain.WorldHeightScale;
    }
}
