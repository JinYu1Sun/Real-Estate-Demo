using System.Collections.Generic;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 每个在建项目各渲染一个工地（按地块区分），随形象进度切换建筑模型
    // 小区由 4 栋同风格塔楼组成（楼间距约 24m），塔楼随施工阶段长高
    public class ConstructionVisual : MonoBehaviour
    {
        private class Site
        {
            public GameObject root; public ConstructionStage stage;
            public GameObject truck; public GameObject excavator; public float clock;
        }

        private GameCore game; private MapView mapView;
        private readonly Dictionary<int, Site> sites = new Dictionary<int, Site>();
        private static MaterialPropertyBlock mpb;
        // 4 套小区建筑风格：简约白、红砖、玻璃蓝、暖灰
        private static readonly Color[] StyleTint =
        {
            new Color(1f, 1f, 1f), new Color(1f, 0.80f, 0.68f),
            new Color(0.76f, 0.86f, 1f), new Color(0.96f, 0.92f, 0.84f)
        };

        public void Bind(GameCore core, MapView view)
        {
            game = core; mapView = view;
            foreach (var site in sites.Values) if (site.root != null) Destroy(site.root);
            sites.Clear();
        }

        private void Update()
        {
            if (game == null || mapView == null) return;
            var dead = new List<int>();
            foreach (var kv in sites)
                if (game.State.ProjectOf(kv.Key) == null) dead.Add(kv.Key);
            foreach (int lotId in dead) { Destroy(sites[lotId].root); sites.Remove(lotId); }
            foreach (var project in game.State.Projects)
            {
                if (!project.Started) continue;
                if (!sites.TryGetValue(project.LotId, out var site) || site.stage != project.Stage)
                {
                    if (site != null) Destroy(site.root);
                    site = BuildSite(project);
                    sites[project.LotId] = site;
                }
                if (game.State.Phase == GamePhase.Construction || game.State.Phase == GamePhase.Sales)
                {
                    site.clock += Time.deltaTime;
                    if (site.truck != null) site.truck.transform.localPosition = new Vector3(Mathf.PingPong(site.clock * 8f, 18f) - 9f, 0.05f, -6.75f);
                    if (site.excavator != null) site.excavator.transform.localRotation = Quaternion.Euler(0, Mathf.Sin(site.clock * 0.7f) * 18f, 0);
                }
            }
        }

        private GameObject SpawnTinted(string name, Transform parent, Vector3 localPos, Vector3 scale, byte style, bool tint)
        {
            var go = ModelLibrary.Spawn(name, parent, localPos, scale);
            if (tint && go != null)
            {
                if (mpb == null) mpb = new MaterialPropertyBlock();
                Color c = StyleTint[style % StyleTint.Length];
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    r.GetPropertyBlock(mpb);
                    mpb.SetColor("_Color", c);
                    r.SetPropertyBlock(mpb);
                }
            }
            return go;
        }

        private static readonly Dictionary<Color, Material> flatMats = new Dictionary<Color, Material>();
        private static GameObject FlatBox(Transform parent, string name, Vector3 pos, Vector3 scale, Color color)
        {
            Material mat;
            if (!flatMats.TryGetValue(color, out mat) || mat == null)
            {
                var sh = Shader.Find("Unlit/Color");
                mat = new Material(sh != null ? sh : Shader.Find("Standard")) { color = color };
                flatMats[color] = mat;
            }
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name; Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos; go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        private static bool InLotShape(byte shape, int w, int d, float x, float z)
        {
            float hw = w * 0.5f, hd = d * 0.5f;
            if (shape == 1)
            {
                float cut = Mathf.Min(w, d) * 0.45f;
                return !(x > hw - cut && z > hd - cut); // 右上角切掉
            }
            if (shape == 2)
            {
                float cutH = d * 0.45f;
                return !(z > hd - cutH && Mathf.Abs(x) > w * 0.25f); // 凸字形：顶部中间凸出
            }
            return true;
        }

        // 小区基底：草坪 + 四周人行道 + 内部步道；按矩形 / L 形 / 凸字形轮廓绘制
        private void BuildLotLandscape(Transform parent, LotState lot)
        {
            int w = lot.Width > 0 ? lot.Width : 20, d = lot.Depth > 0 ? lot.Depth : 15;
            byte shape = lot.Shape;
            Color lawn = new Color(0.24f, 0.46f, 0.20f);
            Color walk = new Color(0.72f, 0.70f, 0.64f);
            Color path = new Color(0.62f, 0.58f, 0.50f);
            if (shape == 0)
            {
                FlatBox(parent, "Lawn", new Vector3(0, 0.015f, 0), new Vector3(w - 1.4f, 0.05f, d - 1.4f), lawn);
                FlatBox(parent, "WalkN", new Vector3(0, 0.05f, d * 0.5f - 0.35f), new Vector3(w, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkS", new Vector3(0, 0.05f, -d * 0.5f + 0.35f), new Vector3(w, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkE", new Vector3(w * 0.5f - 0.35f, 0.05f, 0), new Vector3(0.7f, 0.06f, d), walk);
                FlatBox(parent, "WalkW", new Vector3(-w * 0.5f + 0.35f, 0.05f, 0), new Vector3(0.7f, 0.06f, d), walk);
                FlatBox(parent, "PathNS", new Vector3(0, 0.045f, 0), new Vector3(0.7f, 0.05f, d - 1.2f), path);
                FlatBox(parent, "PathEW", new Vector3(0, 0.045f, 0), new Vector3(w - 1.2f, 0.05f, 0.7f), path);
            }
            else if (shape == 1)
            {
                float cut = Mathf.Min(w, d) * 0.45f;
                // 底部整条 + 左上角（右上角切掉）
                FlatBox(parent, "LawnB", new Vector3(0, 0.015f, -cut * 0.5f), new Vector3(w - 0.8f, 0.05f, d - cut - 0.8f), lawn);
                FlatBox(parent, "LawnT", new Vector3(-cut * 0.5f, 0.015f, d * 0.5f - cut * 0.5f), new Vector3(w - cut - 0.8f, 0.05f, cut - 0.8f), lawn);
                FlatBox(parent, "WalkS", new Vector3(0, 0.05f, -d * 0.5f + 0.35f), new Vector3(w, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkW", new Vector3(-w * 0.5f + 0.35f, 0.05f, 0), new Vector3(0.7f, 0.06f, d), walk);
                FlatBox(parent, "WalkN", new Vector3(-cut * 0.5f, 0.05f, d * 0.5f - 0.35f), new Vector3(w - cut, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkE", new Vector3(w * 0.5f - 0.35f, 0.05f, -cut * 0.5f), new Vector3(0.7f, 0.06f, d - cut), walk);
                FlatBox(parent, "WalkCutV", new Vector3(w * 0.5f - cut, 0.05f, d * 0.5f - cut * 0.5f), new Vector3(0.7f, 0.06f, cut), walk);
                FlatBox(parent, "WalkCutH", new Vector3(-cut * 0.5f, 0.05f, d * 0.5f - cut), new Vector3(w - cut, 0.06f, 0.7f), walk);
                FlatBox(parent, "PathH", new Vector3(-cut * 0.25f, 0.045f, -cut * 0.5f), new Vector3(w - cut * 0.8f, 0.05f, 0.7f), path);
            }
            else
            {
                float cutH = d * 0.45f;
                // 底部宽条 + 顶部中间凸出（凸字形）
                FlatBox(parent, "LawnB", new Vector3(0, 0.015f, -cutH * 0.5f), new Vector3(w - 0.8f, 0.05f, d - cutH - 0.8f), lawn);
                FlatBox(parent, "LawnT", new Vector3(0, 0.015f, d * 0.5f - cutH * 0.5f), new Vector3(w * 0.5f - 0.8f, 0.05f, cutH - 0.8f), lawn);
                FlatBox(parent, "WalkS", new Vector3(0, 0.05f, -d * 0.5f + 0.35f), new Vector3(w, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkW", new Vector3(-w * 0.5f + 0.35f, 0.05f, -cutH * 0.5f), new Vector3(0.7f, 0.06f, d - cutH), walk);
                FlatBox(parent, "WalkE", new Vector3(w * 0.5f - 0.35f, 0.05f, -cutH * 0.5f), new Vector3(0.7f, 0.06f, d - cutH), walk);
                FlatBox(parent, "WalkMidN", new Vector3(0, 0.05f, d * 0.5f - cutH), new Vector3(w * 0.5f, 0.06f, 0.7f), walk);
                FlatBox(parent, "WalkTL", new Vector3(-w * 0.25f + 0.35f, 0.05f, d * 0.5f - cutH * 0.5f), new Vector3(0.7f, 0.06f, cutH), walk);
                FlatBox(parent, "WalkTR", new Vector3(w * 0.25f - 0.35f, 0.05f, d * 0.5f - cutH * 0.5f), new Vector3(0.7f, 0.06f, cutH), walk);
                FlatBox(parent, "WalkTop", new Vector3(0, 0.05f, d * 0.5f - 0.35f), new Vector3(w * 0.5f, 0.06f, 0.7f), walk);
                FlatBox(parent, "PathNS", new Vector3(0, 0.045f, 0), new Vector3(0.7f, 0.05f, d - 1.2f), path);
            }
        }

        private Site BuildSite(ProjectState project)
        {
            var lot = game.State.Lots[project.LotId];
            var site = new Site { stage = project.Stage };
            site.root = new GameObject($"Construction Site {lot.Name}");
            site.root.transform.SetParent(transform, false);
            site.root.transform.position = mapView.CellToWorld(game.Map, lot.X, lot.Y, game.World != null ? 0.72f : 0.36f);
            bool owned = lot.IsOwned;
            int stage = (int)project.Stage;
            byte style = lot.Style;
            int lw = lot.Width > 0 ? lot.Width : 20, ld = lot.Depth > 0 ? lot.Depth : 15;
            byte shape = lot.Shape;
            if (!owned || stage <= 1)
            {
                // 场地平整 / 桩基：按地块实际宽深铺满（原模型 4×3 单位）
                SpawnTinted($"SM_Building_Stage{stage}", site.root.transform, Vector3.zero, new Vector3(lw / 4f, 5f, ld / 3f), style, false);
            }
            else
            {
                // 主体 / 封顶 / 成品：按地块轮廓摆放同风格塔楼（约 30m×30m，随阶段长高 30 → 70 → 120m）
                BuildLotLandscape(site.root.transform, lot);
                float[] yScales = { 5f, 5f, 11f, 14f, 12f };
                float sy = yScales[stage];
                // 塔楼基准 30m×30m；新随机地图地块大小不一（4~16 格），按地块尺寸缩放塔楼与间距，避免伸出地块压到道路
                float txS = Mathf.Clamp(lw / 12f, 0.35f, 0.75f), tzS = Mathf.Clamp(ld / 10f, 0.45f, 1.0f);
                float xo = Mathf.Max(1.5f, lw * 0.26f), zo = Mathf.Max(1.6f, ld * 0.31f);
                float[] ox = { -xo, xo, -xo, xo, -xo, xo };
                float[] oz = { -zo, -zo, 0f, 0f, zo, zo };
                for (int t = 0; t < 6; t++)
                {
                    if (!InLotShape(shape, lw, ld, ox[t], oz[t])) continue;
                    SpawnTinted($"SM_Building_Stage{stage}", site.root.transform, new Vector3(ox[t], 0.05f, oz[t]), new Vector3(txS, sy, tzS), style, true);
                }
            }
            if (!owned || project.Stage == ConstructionStage.Delivered) return site;
            if (project.Stage == ConstructionStage.SiteGrading)
                site.excavator = SpawnTinted("SM_Excavator", site.root.transform, new Vector3(-8.5f, 0, -6f), Vector3.one * 5f, style, false);
            if (project.Stage >= ConstructionStage.PileFoundation)
                SpawnTinted("SM_TowerCrane", site.root.transform, new Vector3(-7.5f, 0, 6f), Vector3.one * 5f, style, false);
            if (project.Stage == ConstructionStage.Structure)
                SpawnTinted("SM_PumpTruck", site.root.transform, new Vector3(8.5f, 0, -6f), Vector3.one * 5f, style, false);
            site.truck = SpawnTinted("SM_TransportTruck", site.root.transform, new Vector3(-9f, 0.05f, -6.75f), Vector3.one * 5f, style, false);
            return site;
        }
    }
}
