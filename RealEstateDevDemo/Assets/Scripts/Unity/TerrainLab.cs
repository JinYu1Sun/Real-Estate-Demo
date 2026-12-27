using System.IO;
using System.Threading.Tasks;
using RealEstateDemo.Core;
using UnityEngine;
using DateTime = System.DateTime;

namespace RealEstateDemo.Unity
{
    // 第一阶段：程序化城市地形实验室（种子生成 / 宽高可调 / 参数调节 / 分块渲染 / 编辑 / 存档）
    public class TerrainLab : MonoBehaviour
    {
        private const int MinSide = 64;
        private const int MaxSide = 5120;

        private ProceduralTerrain terrain;
        private TerrainRenderer view;
        private Camera cam;
        private Vector3 target = new Vector3(256, 8, 256);
        private float yaw = 45f, pitch = 38f, distance = 430f;
        private int seed = 241592;
        private string seedText = "241592";
        private int mapWidth = 2048, mapHeight = 2048;
        private string widthText = "2048", heightText = "2048";
        private TerrainTool tool = TerrainTool.Raise;
        private float radius = 8f;
        private float strength = 0.025f;
        private TerrainGenParams gen = new TerrainGenParams(); // 默认参数集已写入 TerrainGenParams 构造默认值（面板里仍可修改）
        private Rect uiRect = new Rect(10, 10, 480, 480);
        private Vector2 lastPanMouse; private bool panning;
        private string status = "";
        private string info = "";
        private string info2 = "";
        private string info3 = "";
        private string foreignInfo = "";
        private readonly System.Collections.Generic.List<GameObject> ownObjects = new System.Collections.Generic.List<GameObject>();
        private CityPlan plan;
        private CityPlanParams planParams = new CityPlanParams(); // 默认参数集已写入 CityPlanParams 构造默认值（多中心 / 85% 土地利用 / 各类型片区上下限）
        private float planLandUse = 0.85f; // 土地利用比例：城市用地占可建设陆地（草地 + 平原）的比例（= 1 - UndevelopedRatio，0~1）
        private bool showPlan = true;
        private bool showCenters = false;  // 中心 / 线性区域叠加显示开关
        private string planInfo = "";
        private string planStatus = "";
        private bool planDirty = false; // 地形被编辑后，旧规划可能已过期，切到第二阶段时自动重算
        // ---- 第三阶段：交通道路网络 ----
        private RoadNetwork road;
        private ParcelPlan parcelPlan; // 第四阶段：街区 / 地块数据
        private string parcelInfo = "";
        private int parcelSub = 0;
        private Vector2 parcelScroll = Vector2.zero;
        private int parcelFilter = -1;
        private BuildingPlan buildingPlan;
        private string buildingInfo = "";
        private GameObject buildingGO;
        private bool showBuildings = true;
        private int buildingSub = 0;
        private Vector2 buildingScroll = Vector2.zero;
        private GameObject showcaseGO;
        private bool showcaseVisible = true;
        private SidewalkPlan sidewalkPlan;
        private string sidewalkInfo = "";
        private GameObject sidewalkGO;
        private bool showSidewalk = true;
        private SkylinePlan skylinePlan;
        private string skylineInfo = "";
        private RoadGenParams roadParams = new RoadGenParams();
        private Task<RoadNetwork> roadTask;
        private ProceduralTerrain roadTaskTerrain;
        private CityPlan roadTaskPlan;
        private float roadStartTime;
        private volatile float roadProgress;
        private volatile string roadStage = "";
        private string roadInfo = "";
        private string roadStatus = "";
        private bool showRoads = true;
        private int stage = 0;          // 顶部书签：0 第一阶段 · 程序化地形；1 第二阶段 · 城市规划
        private float foreignSweepTimer = 0f;
        private Task<ProceduralTerrain> genTask;
        private float genStartTime;
        private volatile float genProgress;      // 地形生成进度 0..1（后台线程通过进度回调写入）
        private volatile string genStage = "";   // 地形生成当前阶段
        private Task<CityPlan> planTask;         // 城市规划后台任务（不卡界面）
        private ProceduralTerrain planTaskTerrain; // 规划任务对应的地形（用于判断结果是否已过期）
        private float planStartTime;
        private volatile float planProgress;     // 规划进度 0..1
        private volatile string planStage = "";
        private string savePath { get { return Path.Combine(Application.persistentDataPath, "terrain_stage1.bin"); } }
        // 地图存档：名称 = 生成地图时的时间日期（yyyy-MM-dd_HH-mm-ss），保存全部已生成阶段 + 生成参数 + 元信息
        private DateTime mapCreatedAt;
        private string mapName = "";
        private string mapSaveStatus = "";
        private readonly System.Collections.Generic.List<string> savedMapNames = new System.Collections.Generic.List<string>();
        private static string MapsRoot { get { return Path.Combine(Application.persistentDataPath, "Maps"); } }

        // 场景里如果残留了别的对象（旧相机 / 额外灯光 / 缺材质的平面等），会在 Play 时造成双相机、双重光照过曝或洋红错误材质
        // 这里在创建实验室前把它们临时禁用（退出 Play 后自动恢复），并在状态页提示
        private void DisableForeignSceneObjects(bool quiet)
        {
            var names = new System.Collections.Generic.List<string>();
            var roots = UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                var go = roots[i];
                if (go == null || go == gameObject || !go.activeSelf) continue;
                if (ownObjects.Contains(go)) continue; // 跳过 TerrainLab 自己创建的对象（相机 / 太阳 / 地形视图）
                if (go.GetComponent<TerrainLab>() != null) continue;
                bool foreign = go.GetComponentInChildren<Camera>(true) != null
                    || go.GetComponentInChildren<AudioListener>(true) != null
                    || go.GetComponentInChildren<Light>(true) != null
                    || go.GetComponentInChildren<Renderer>(true) != null
                    || go.GetComponentInChildren<Canvas>(true) != null;
                if (!foreign) continue;
                names.Add(go.name);
                go.SetActive(false);
            }
            if (names.Count > 0)
            {
                foreignInfo = "检测到场景中已有对象（" + string.Join("、", names) + "）不是地形实验室创建的，已临时禁用（避免双相机 / 双重光照过曝 / 缺 Shader 材质的洋红物体显示）；退出 Play 后会自动恢复，可在编辑模式中把它们从场景里删除。";
                if (!quiet) Debug.LogWarning(foreignInfo);
            }
        }

        private void Awake()
        {
            DisableForeignSceneObjects(false);
            var camGo = new GameObject("TerrainLabCamera");
            ownObjects.Add(camGo);
            camGo.tag = "MainCamera";
            cam = camGo.AddComponent<Camera>();
            cam.orthographic = false; cam.fieldOfView = 42f; cam.nearClipPlane = 0.3f; cam.farClipPlane = 3000f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.68f, 0.78f);
            cam.allowMSAA = true;
            cam.depth = 100; // 保证在其它残留相机之后渲染
            camGo.AddComponent<AudioListener>();
            var lightGo = new GameObject("Sun");
            ownObjects.Add(lightGo);
            var light = lightGo.AddComponent<Light>(); light.type = LightType.Directional;
            light.intensity = 1.0f; light.color = new Color(1f, 0.96f, 0.88f);
            light.shadows = LightShadows.Soft; light.shadowStrength = 0.75f;
            lightGo.transform.rotation = Quaternion.Euler(48, -32, 0);
            QualitySettings.antiAliasing = 4; QualitySettings.shadows = ShadowQuality.All; QualitySettings.shadowDistance = 700f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.5f, 0.6f);
            RenderSettings.ambientEquatorColor = new Color(0.32f, 0.36f, 0.38f);
            RenderSettings.ambientGroundColor = new Color(0.2f, 0.22f, 0.2f);
            var viewGo = new GameObject("TerrainView");
            ownObjects.Add(viewGo);
            view = viewGo.AddComponent<TerrainRenderer>();
            RefreshSavedMaps();
            RequestGenerate(seed, mapWidth, mapHeight);
        }

        private static int SnapSide(int v)
        {
            v = Mathf.Clamp(v, MinSide, MaxSide);
            return Mathf.Clamp(Mathf.RoundToInt(v / 64f) * 64, MinSide, MaxSide);
        }

        // 后台线程生成（不阻塞编辑器 / 游戏帧），完成后在 Update 里构建渲染
        private void RequestGenerate(int s, int w, int h)
        {
            if (genTask != null) { status = "上一次生成尚未完成，请稍候…"; return; }
            w = SnapSide(w); h = SnapSide(h);
            mapWidth = w; mapHeight = h; widthText = w.ToString(); heightText = h.ToString();
            seed = s; seedText = s.ToString();
            genStartTime = Time.realtimeSinceStartup;
            var p = gen.Clone();
            long cells = (long)w * h;
            status = "正在后台生成 " + w + "×" + h + "（" + cells.ToString("N0") + " 格）…";
            genProgress = 0.01f; genStage = "准备中";
            genTask = Task.Run(() => ProceduralTerrainFactory.Generate(s, w, h, p, (f, st) => { genProgress = f; genStage = st; }));
        }

        private void ApplyGenerated(ProceduralTerrain t, long genMs)
        {
            terrain = t;
            mapCreatedAt = DateTime.Now; mapName = mapCreatedAt.ToString("yyyy-MM-dd_HH-mm-ss"); mapSaveStatus = ""; // 地图名称 = 生成地图时的时间日期
            seed = t.Seed; seedText = t.Seed.ToString();
            mapWidth = t.Width; mapHeight = t.Height; widthText = mapWidth.ToString(); heightText = mapHeight.ToString();
            int maxDim = Mathf.Max(t.Width, t.Height);
            target = new Vector3(t.Width * 0.5f, 12f, t.Height * 0.5f);
            distance = Mathf.Clamp(maxDim * 0.84f, 100f, 5000f);
            cam.farClipPlane = Mathf.Max(3000f, maxDim * 4f);
            plan = null; planInfo = ""; planDirty = false; planTask = null; // 旧地形上的规划作废
            float t0 = Time.realtimeSinceStartup;
            view.Build(terrain, null);
            long viewMs = Mathf.RoundToInt((Time.realtimeSinceStartup - t0) * 1000f);
            RequestPlan(); // 地形先生成，再在这块新地形上后台生成城市规划（带进度）
            int ocean = 0, lake = 0, river = 0, buildable = 0;
            int[] bio = new int[7];
            int regionPlain = 0, regionHill = 0, regionMountain = 0;
            for (int i = 0; i < terrain.WaterKind.Length; i++)
            {
                if (terrain.WaterKind[i] == 1) ocean++; else if (terrain.WaterKind[i] == 2 || terrain.WaterKind[i] == 4) lake++; else if (terrain.WaterKind[i] == 3) river++;
                if (terrain.Buildable[i]) buildable++;
                bio[terrain.Biomes[i]]++;
                if (terrain.Region != null) { if (terrain.Region[i] == 0) regionPlain++; else if (terrain.Region[i] == 1) regionHill++; else regionMountain++; }
            }
            float total = terrain.CellCount;
            info = $"水域：海洋 {ocean / total * 100f:F1}% · 湖泊 {lake / total * 100f:F1}% · 河流 {river / total * 100f:F1}%　地貌：湿地 {bio[1] / total * 100f:F1}% · 森林 {bio[4] / total * 100f:F1}% · 草地 {bio[2] / total * 100f:F1}% · 平原 {bio[3] / total * 100f:F1}% · 山地 {bio[5] / total * 100f:F1}% · 沙滩 {bio[6] / total * 100f:F1}%　可建设 {buildable / total * 100f:F1}%";
            info2 = $"地形分区（实际）：平原区 {regionPlain / total * 100f:F0}% · 丘陵区 {regionHill / total * 100f:F0}% · 山地区 {regionMountain / total * 100f:F0}%";
            info3 = $"水系来源：湖泊（湖盆）{terrain.LakeCount} 个（溢流 {terrain.OverflowLakeCount} 个，实际湖体 {terrain.LakeActual} 个）· 河流 {terrain.RiverM2S + terrain.RiverM2L + terrain.RiverL2S + terrain.RiverL2L} 条（山脉→大海 {terrain.RiverM2S} · 山脉→湖泊 {terrain.RiverM2L} · 湖泊→大海 {terrain.RiverL2S} · 湖泊→湖泊 {terrain.RiverL2L}）· 森林 {terrain.ForestPatchActual} 块 · 湿地 {terrain.WetlandPatchActual} 块 · 丘陵 {terrain.HillActual} 个 · 山脉 {terrain.MountainRangeActual} 条";
            status = "已生成 " + t.Width + "×" + t.Height + "（" + terrain.CellCount.ToString("N0") + " 格），地形计算 " + genMs + " ms，渲染构建 " + viewMs + " ms";
            ApplyCamera();
        }

        // ---------- 第二阶段：城市宏观空间布局规划（后台任务 + 进度回调） ----------
        private void RequestPlan()
        {
            if (terrain == null) { plan = null; planInfo = ""; planDirty = false; return; }
            if (planTask != null) { planStatus = "上一次规划尚未完成，请稍候…"; return; }
            planParams.UndevelopedRatio = 1f - planLandUse;
            var tRef = terrain; int sRef = seed; var pRef = planParams.Clone();
            planTaskTerrain = tRef;
            planProgress = 0.01f; planStage = "准备中";
            planStartTime = Time.realtimeSinceStartup;
            planStatus = "⏳ 正在后台生成城市规划…";
            planTask = Task.Run(() => CityPlanner.Generate(tRef, sRef, pRef, (f, st) => { planProgress = f; planStage = st; }));
        }

        private void ApplyPlan(CityPlan newPlan, long ms)
        {
            plan = newPlan;
            planDirty = false;
            BuildPlanInfo(newPlan, ms);
            if (view != null) view.SetPlan(showPlan ? plan : null);
            InvalidateRoad(); // 规划更新后旧道路网络作废
        }

        // ---------- 第三阶段：城市交通道路网络（后台任务 + 进度回调） ----------
        private void InvalidateRoad()
        {
            road = null; roadInfo = ""; roadTask = null; roadStatus = ""; parcelPlan = null; parcelInfo = ""; buildingPlan = null; buildingInfo = ""; sidewalkPlan = null; sidewalkInfo = ""; skylinePlan = null; skylineInfo = ""; DestroyBuildingMesh(); DestroySidewalkMesh(); DestroyShowcase();
            if (view != null) view.SetRoad(null);
        }

        // 3D 路面 Mesh 显示期间，地形底图上的道路格改用沥青灰（不再用红 / 橙等级色），避免底图颜色从路面边缘和路口缝隙漏出
        private void RefreshRoadOverlay()
        {
            if (view != null) view.SetRoad(showRoads ? road : null, sidewalkGO != null);
        }

        private void RequestRoad()
        {
            if (terrain == null || plan == null) { roadStatus = "需要先生成地形与城市规划"; return; }
            if (roadTask != null) { roadStatus = "上一次道路生成尚未完成，请稍候…"; return; }
            var tRef = terrain; var pRef = plan; int sRef = seed; var gRef = roadParams.Clone();
            roadTaskTerrain = tRef; roadTaskPlan = pRef;
            roadProgress = 0.01f; roadStage = "准备中";
            roadStartTime = Time.realtimeSinceStartup;
            roadStatus = "⏳ 正在后台生成道路网络…";
            roadTask = Task.Run(() => RoadPlanner.Generate(tRef, pRef, sRef, gRef, (f, st) => { roadProgress = f; roadStage = st; }));
        }

        private void ApplyRoad(RoadNetwork r, long ms)
        {
            road = r;
            BuildRoadInfo(r, ms);
            RefreshRoadOverlay();
        }

        private void BuildRoadInfo(RoadNetwork r, long ms)
        {
            float total = Mathf.Max(1, r.CellCount);
            roadInfo =
                "道路网络：道路格 " + r.RoadCells.ToString("N0") + "（占全图 " + (r.RoadCells * 100f / total).ToString("F2") + "%）· 桥梁 " + r.BridgeCells.ToString("N0") + " 格 · 节点 " + r.Nodes.Count.ToString("N0") + " · 路段 " + r.SegmentCount.ToString("N0") + " · 交叉口 " + r.IntersectionCount.ToString("N0") + " · 计算 " + ms + " ms\n" +
                "道路等级格数：一级 高速/快速路(#E05252) " + r.ClassCells[1].ToString("N0") + " · 二级 主干道/次干道(#F0A43A) " + r.ClassCells[2].ToString("N0") + " · 三级 街区支路(#D5D9DE) " + r.ClassCells[3].ToString("N0") + "\n" +
                SkeletonInfoLine(r) + "\n" + Stage4InfoLine(r);
        }

        private static string SkeletonInfoLine(RoadNetwork r)
        {
            float rc = Mathf.Max(1, r.RoadCells);
            float gR = Mathf.Max(0f, r.Params.GridRatio), oR = Mathf.Max(0f, r.Params.OrganicRatio);
            float gs = gR + oR; float gShare = gs < 1e-4f ? 0.5f : gR / gs;
            float gActual = r.UrbanCells > 0 ? r.GridZoneCells * 1f / r.UrbanCells : 0f;
            float oActual = r.UrbanCells > 0 ? r.OrganicZoneCells * 1f / r.UrbanCells : 0f;
            return "骨架类型格数（占道路格）：带状型 " + r.SkeletonCells[3].ToString("N0") + "（" + (r.SkeletonCells[3] * 100f / rc).ToString("F1") + "% · 由河流 / 岸线决定）" +
                " · 放射快速路 " + r.SkeletonCells[1].ToString("N0") + "（" + (r.SkeletonCells[1] * 100f / rc).ToString("F1") + "%）" +
                " · 网格型 " + r.SkeletonCells[2].ToString("N0") + "（" + (r.SkeletonCells[2] * 100f / rc).ToString("F1") + "%）" +
                " · 有机型 " + r.SkeletonCells[4].ToString("N0") + "（" + (r.SkeletonCells[4] * 100f / rc).ToString("F1") + "%）\n" +
                "三级支路片区面积占比（已开发城市用地 " + r.UrbanCells.ToString("N0") + " 格，两片区互斥铺满）：网格型片区 " + r.GridZoneCells.ToString("N0") + "（实际 " + (gActual * 100f).ToString("F1") + "% · 目标 " + (gShare * 100f).ToString("F0") + "%）· 有机型片区 " + r.OrganicZoneCells.ToString("N0") + "（实际 " + (oActual * 100f).ToString("F1") + "% · 目标 " + ((1f - gShare) * 100f).ToString("F0") + "%）；一级 / 二级道路按密度参数生成，不计入占比";
        }

        private static string Stage4InfoLine(RoadNetwork r)
        {
            float zmin = float.MaxValue, zmax = -1f, vmin = 9f, vmax = -9f; int reach = 0;
            for (int i = 0; i < r.ZoneAccessibility.Length; i++)
            {
                if (r.ZoneAccessibility[i] >= 0f) { reach++; if (r.ZoneAccessibility[i] < zmin) zmin = r.ZoneAccessibility[i]; if (r.ZoneAccessibility[i] > zmax) zmax = r.ZoneAccessibility[i]; }
                if (r.ZoneValueFactor.Length > i) { if (r.ZoneValueFactor[i] < vmin) vmin = r.ZoneValueFactor[i]; if (r.ZoneValueFactor[i] > vmax) vmax = r.ZoneValueFactor[i]; }
            }
            string acc = reach > 0 ? ("可达片区 " + reach + "/" + r.ZoneAccessibility.Length + " · 行程时间 " + zmin.ToString("F0") + "~" + zmax.ToString("F0") + " · 土地价值系数 " + vmin.ToString("F2") + "~" + vmax.ToString("F2")) : "暂无片区数据";
            float[] rr = r.RegionRoadRatio; float[] rt = r.RegionTargetRatio;
            string optLine = "道路网络优化（Road Graph）：重复 / 平行道路取消 " + r.DupRemoved + " · 分区密度压减 " + r.DensityPruned + " · 街区 " + r.BlockCount + " 个（过小 " + r.SmallBlocks + " · 过大 " + r.LargeBlocks + "）· 平均街区面积 " + r.AvgBlockAreaM2.ToString("F0") + "㎡ · 分区道路覆盖率：老城 " + (rr.Length > 7 ? (rr[7] * 100f).ToString("F1") : "-") + "% / 商业 " + (rr.Length > 4 ? (rr[4] * 100f).ToString("F1") : "-") + "% / 住宅 " + (rr.Length > 3 ? (rr[3] * 100f).ToString("F1") : "-") + "% / 工业 " + (rr.Length > 5 ? (rr[5] * 100f).ToString("F1") : "-") + "% / 公共 " + (rr.Length > 6 ? (rr[6] * 100f).ToString("F1") : "-") + "% / 未开发 " + (rr.Length > 1 ? (rr[1] * 100f).ToString("F1") : "-") + "%";
            return optLine + "\n" + "第四阶段优化：连通分量 " + r.ComponentCount + "（孤立 " + r.IsolatedComponents + "；被海洋 / 湖泊 / 陡坡隔开的孤立小岛道路已剔除 " + r.RemovedIsolatedCells.ToString("N0") + " 格，全部一 / 二 / 三级道路与四种骨架已连通）· MST 连接 " + r.MstConnectors + " · 交通引力连接 " + r.GravityConnectors + " · 连通修复连接 " + r.ConnectorRoads + " · 拥堵升级二级 " + r.ClassUpgrades + " · 拥堵路段 " + r.CongestedSegments + " · 节点平均中心性 " + r.AvgCentrality.ToString("F4") + "\n" +
                "可达性反馈（" + acc + "）";
        }

        private void BuildPlanInfo(CityPlan plan, long ms)
        {
            string st = plan.Structure == UrbanStructure.SingleCenter ? "单中心" : plan.Structure == UrbanStructure.MultiCenter ? "多中心" : "线性（沿河 / 海岸带状）";
            float bc = Mathf.Max(1, plan.BuildableCells);
            float total = Mathf.Max(1, plan.CellCount);
            int oldN = Mathf.Max(1, plan.UseCells[(int)LandUse.OldTown]);
            int known = plan.LegacyCells[1] + plan.LegacyCells[2] + plan.LegacyCells[3] + plan.LegacyCells[4];
            int lnormal = Mathf.Max(0, oldN - known);
            int[] peakH = new int[8]; float[] peakF = new float[8];
            for (int i = 0; i < plan.CellCount; i++)
            {
                byte lu = plan.LandUse[i];
                if (lu < 3 || lu > 7) continue;
                if (plan.HeightLimit[i] > peakH[lu]) peakH[lu] = plan.HeightLimit[i];
                float f = plan.FarTenths[i] / 10f;
                if (f > peakF[lu]) peakF[lu] = f;
            }
            float zMinA = 1f, zMaxA = 0f, zMinT = 1f, zMaxT = 0f; bool anyZ = false;
            for (int typ = 3; typ <= 7; typ++)
            {
                int sumT = 0, sumA = 0, cnt = 0;
                for (int q = 0; q < plan.Zones.Count; q++) if ((int)plan.Zones[q].Type == typ) { cnt++; sumT += plan.Zones[q].TargetCells; sumA += plan.Zones[q].ActualCells; }
                if (cnt < 2 || sumT <= 0 || sumA <= 0) continue;
                for (int q = 0; q < plan.Zones.Count; q++) if ((int)plan.Zones[q].Type == typ)
                {
                    float ta = plan.Zones[q].TargetCells / (float)sumT, aa = plan.Zones[q].ActualCells / (float)sumA;
                    if (ta < zMinT) zMinT = ta; if (ta > zMaxT) zMaxT = ta;
                    if (aa < zMinA) zMinA = aa; if (aa > zMaxA) zMaxA = aa;
                    anyZ = true;
                }
            }
            int zOld = 0, zCom = 0, zRes = 0, zInd = 0, zPub = 0;
            foreach (var z in plan.Zones) { switch ((int)z.Type) { case 3: zRes++; break; case 4: zCom++; break; case 5: zInd++; break; case 6: zPub++; break; case 7: zOld++; break; } }
            string zoneInfo = " · 片区数：老城 " + zOld + " / 商业 " + zCom + " / 住宅 " + zRes + " / 工业 " + zInd + " / 公共设施 " + zPub
                + (anyZ ? (" · 单片区占比（多片区类型）：目标 " + (zMinT * 100f).ToString("F0") + "%~" + (zMaxT * 100f).ToString("F0") + "% / 实际 " + (zMinA * 100f).ToString("F0") + "%~" + (zMaxA * 100f).ToString("F0") + "%") : "");
            planInfo =
                "结构形态：" + st + " · 中心 " + plan.CenterX.Count + " 个 · 片区 " + plan.Zones.Count + " 个" + zoneInfo + " · 规划计算 " + ms + " ms\n" +
                "可建设陆地 " + plan.BuildableCells.ToString("N0") + " 格（占全图 " + (bc / total * 100f).ToString("F1") + "%）· 生态保护区 " + plan.EcologicalCells.ToString("N0") + " 格（" + (plan.EcologicalCells * 100f / total).ToString("F1") + "%）· 水域 " + plan.WaterCells.ToString("N0") + " 格\n" +
                "未开发土地 " + plan.UndevelopedCells.ToString("N0") + " 格，占可建设陆地 " + (plan.UndevelopedOfBuildable * 100f).ToString("F1") + "%\n" +
                "土地利用（草地+平原 → 城市）：城市用地占可建设陆地 " + (plan.CityCells * 100f / bc).ToString("F1") + "% → 平原转化 " + plan.PlainUrbanCells.ToString("N0") + "/" + plan.PlainCells.ToString("N0") + " 格（" + (plan.PlainCells > 0 ? plan.PlainUrbanCells * 100f / plan.PlainCells : 0f).ToString("F1") + "%）· 草地转化 " + plan.GrassUrbanCells.ToString("N0") + "/" + plan.GrassCells.ToString("N0") + " 格（" + (plan.GrassCells > 0 ? plan.GrassUrbanCells * 100f / plan.GrassCells : 0f).ToString("F1") + "%）· 来源倾向：" + (plan.Params.LandSourceBias > 0 ? "偏平原" : plan.Params.LandSourceBias < 0 ? "偏草地" : "均衡") + "\n" +
                "已开发（含待更新）" + plan.CityCells.ToString("N0") + " 格，占可建设陆地：老城 " + (plan.UseCells[(int)LandUse.OldTown] * 100f / bc).ToString("F1") + "% · 商业 " + (plan.UseCells[(int)LandUse.Commercial] * 100f / bc).ToString("F1") + "% · 住宅 " + (plan.UseCells[(int)LandUse.Residential] * 100f / bc).ToString("F1") + "% · 工业 " + (plan.UseCells[(int)LandUse.Industrial] * 100f / bc).ToString("F1") + "% · 公共设施 " + (plan.UseCells[(int)LandUse.Public] * 100f / bc).ToString("F1") + "%\n" +
                "待更新区域 " + plan.RenewalCells.ToString("N0") + " 格，占可建设陆地 " + (plan.RenewalCells * 100f / bc).ToString("F1") + "%（老城区按设置比例划为待更新，另有约 12% 工业区为待更新）\n" +
                "老城区构成：老旧住宅 " + (plan.LegacyCells[1] * 100f / oldN).ToString("F1") + "% · 低效商业 " + (plan.LegacyCells[3] * 100f / oldN).ToString("F1") + "% · 旧工业 " + (plan.LegacyCells[2] * 100f / oldN).ToString("F1") + "% · 废弃建筑 " + (plan.LegacyCells[4] * 100f / oldN).ToString("F1") + "% · 正常老城 " + (lnormal * 100f / oldN).ToString("F1") + "%\n" +
                "建筑高度潜力峰值（层）/ 容积率潜力峰值：商业 " + peakH[(int)LandUse.Commercial] + " / " + peakF[(int)LandUse.Commercial].ToString("F1") + " · 住宅 " + peakH[(int)LandUse.Residential] + " / " + peakF[(int)LandUse.Residential].ToString("F1") + " · 工业 " + peakH[(int)LandUse.Industrial] + " / " + peakF[(int)LandUse.Industrial].ToString("F1") + " · 老城 " + peakH[(int)LandUse.OldTown] + " / " + peakF[(int)LandUse.OldTown].ToString("F1") + " · 公共设施 " + peakH[(int)LandUse.Public] + " / " + peakF[(int)LandUse.Public].ToString("F1");
        }

        private bool MouseOverUi()
        {
            Vector2 g = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            return uiRect.Contains(g);
        }

        private void Update()
        {
            // 每 0.5 秒检查一次场景里有没有“后来才出现 / 被重新启用”的外来对象（额外相机、灯、缺 Shader 的物体等），发现就禁用
            foreignSweepTimer += Time.unscaledDeltaTime;
            if (foreignSweepTimer >= 0.5f)
            {
                foreignSweepTimer = 0f;
                DisableForeignSceneObjects(true);
            }
            if (genTask != null && genTask.IsCompleted)
            {
                var task = genTask; genTask = null;
                long ms = Mathf.RoundToInt((Time.realtimeSinceStartup - genStartTime) * 1000f);
                if (task.IsFaulted || task.IsCanceled)
                    status = "生成失败：" + (task.Exception != null ? task.Exception.GetBaseException().Message : "已取消");
                else ApplyGenerated(task.Result, ms);
            }
            if (planTask != null && planTask.IsCompleted)
            {
                var pt = planTask; planTask = null;
                long pms = Mathf.RoundToInt((Time.realtimeSinceStartup - planStartTime) * 1000f);
                if (pt.IsFaulted || pt.IsCanceled)
                    planStatus = "规划失败：" + (pt.Exception != null ? pt.Exception.GetBaseException().Message : "已取消");
                else if (planTaskTerrain != terrain) planStatus = "地形已更换，这次规划结果已丢弃";
                else { ApplyPlan(pt.Result, pms); planStatus = "已基于当前地形生成城市规划（" + pms + " ms）"; }
            }
            if (roadTask != null && roadTask.IsCompleted)
            {
                var rt = roadTask; roadTask = null;
                long rms = Mathf.RoundToInt((Time.realtimeSinceStartup - roadStartTime) * 1000f);
                if (rt.IsFaulted || rt.IsCanceled)
                    roadStatus = "道路生成失败：" + (rt.Exception != null ? rt.Exception.GetBaseException().Message : "已取消");
                else if (roadTaskTerrain != terrain || roadTaskPlan != plan) roadStatus = "地形或规划已变化，这次道路结果已丢弃";
                else { ApplyRoad(rt.Result, rms); roadStatus = "已基于当前地形与规划生成道路网络（" + rms + " ms）"; }
            }
            if (terrain == null) return;
            // 先有地形、再做规划：切到第二阶段（或地形刚被编辑过）时，基于当前已生成的地形在后台重新规划
            if (stage == 1 && genTask == null && planTask == null && (plan == null || planDirty)) RequestPlan();
            // 第三阶段：进入路网页（或规划刚生成完）时，基于当前地形与规划在后台自动生成道路网络
            if (stage == 2 && genTask == null && planTask == null && plan != null && road == null && roadTask == null) RequestRoad();
            float dt = Time.deltaTime;
            var right = Quaternion.Euler(0, yaw, 0) * Vector3.right;
            var fwd = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            float pan = distance * 0.45f * dt;
            if (Input.GetKey(KeyCode.W)) target += fwd * pan;
            if (Input.GetKey(KeyCode.S)) target -= fwd * pan;
            if (Input.GetKey(KeyCode.A)) target -= right * pan;
            if (Input.GetKey(KeyCode.D)) target += right * pan;
            bool overUi = MouseOverUi();
            bool shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool wantPan = !overUi && (Input.GetMouseButton(2) || (Input.GetMouseButton(1) && shiftHeld));
            if (wantPan)
            {
                // 中键拖动（或按住 Shift + 右键拖动）平移地图：按屏幕像素 1:1 移动，速度随镜头距离 / 俯仰角自动换算
                Vector2 mp = new Vector2(Input.mousePosition.x, Input.mousePosition.y);
                if (!panning) { lastPanMouse = mp; panning = true; }
                Vector2 md = mp - lastPanMouse; lastPanMouse = mp;
                float pxToWorld = 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1f, Screen.height);
                float groundK = pxToWorld / Mathf.Max(0.25f, Mathf.Sin(Mathf.Max(10f, pitch) * Mathf.Deg2Rad));
                target -= right * (md.x * pxToWorld);
                target -= fwd * (md.y * groundK);
            }
            else
            {
                panning = false;
                if (!overUi && Input.GetMouseButton(1))
                {
                    yaw += Input.GetAxis("Mouse X") * 4f;
                    pitch = Mathf.Clamp(pitch - Input.GetAxis("Mouse Y") * 3f, 12f, 85f);
                }
            }
            if (!overUi)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f) distance = Mathf.Clamp(distance * (1f - wheel * 0.1f), 40f, Mathf.Max(1400f, Mathf.Max(terrain.Width, terrain.Height) * 3f));
            }
            target.x = Mathf.Clamp(target.x, 0, terrain.Width); target.z = Mathf.Clamp(target.z, 0, terrain.Height);
            ApplyCamera();

            if (focusedSlider >= 0 && GUIUtility.keyboardControl == 0)
            {
                // ← / → 单击走一步；按住时先等待 0.35 秒，然后每 0.05 秒连续微调
                bool leftHeld = Input.GetKey(KeyCode.LeftArrow), rightHeld = Input.GetKey(KeyCode.RightArrow);
                float nowT = Time.unscaledTime;
                if (leftHeld && !rightHeld)
                {
                    if (Input.GetKeyDown(KeyCode.LeftArrow)) { NudgeFocusedSlider(-1f); arrowNextRepeat = nowT + 0.35f; }
                    else if (nowT >= arrowNextRepeat) { NudgeFocusedSlider(-1f); arrowNextRepeat = nowT + 0.05f; }
                }
                else if (rightHeld && !leftHeld)
                {
                    if (Input.GetKeyDown(KeyCode.RightArrow)) { NudgeFocusedSlider(1f); arrowNextRepeat = nowT + 0.35f; }
                    else if (nowT >= arrowNextRepeat) { NudgeFocusedSlider(1f); arrowNextRepeat = nowT + 0.05f; }
                }
            }
            if (Input.GetKeyDown(KeyCode.Alpha1)) tool = TerrainTool.Raise;
            if (Input.GetKeyDown(KeyCode.Alpha2)) tool = TerrainTool.Lower;
            if (Input.GetKeyDown(KeyCode.Alpha3)) tool = TerrainTool.Smooth;
            if (Input.GetKeyDown(KeyCode.Alpha4)) tool = TerrainTool.River;
            if (Input.GetKeyDown(KeyCode.Alpha5)) tool = TerrainTool.Lake;

            if (!overUi && Input.GetMouseButton(0) && planTask == null) // 规划计算期间不改地形，避免读写冲突
            {
                Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                RaycastHit hit;
                if (Physics.Raycast(ray, out hit, 3000f))
                {
                    int cx = Mathf.Clamp(Mathf.RoundToInt(hit.point.x / terrain.WorldCellSize), 0, terrain.Width - 1);
                    int cy = Mathf.Clamp(Mathf.RoundToInt(hit.point.z / terrain.WorldCellSize), 0, terrain.Height - 1);
                    float s = tool == TerrainTool.Smooth ? 0.6f : strength;
                    terrain.Edit(tool, cx, cy, radius, s);
                    planDirty = true; // 地形改动后，进入第二阶段时会基于改后的地形重新规划
                    int pad = Mathf.CeilToInt(radius) + 5;
                    view.UpdateRegion(cx - pad, cy - pad, cx + pad, cy + pad);
                }
            }
            if (Input.GetKeyDown(KeyCode.F5)) Save();
            if (Input.GetKeyDown(KeyCode.F9)) Load();
        }

        private void ApplyCamera()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0);
            cam.transform.position = target + rot * Vector3.back * distance;
            cam.transform.rotation = rot;
        }

        private void Save()
        {
            try { terrain.Save(savePath); status = "已保存：" + savePath; }
            catch (System.Exception e) { status = "保存失败：" + e.Message; }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(savePath)) { status = "没有找到存档"; return; }
                terrain = ProceduralTerrain.Load(savePath);
                mapCreatedAt = DateTime.Now; mapName = mapCreatedAt.ToString("yyyy-MM-dd_HH-mm-ss"); mapSaveStatus = "";
                seed = terrain.Seed; seedText = seed.ToString();
                mapWidth = terrain.Width; mapHeight = terrain.Height; widthText = mapWidth.ToString(); heightText = mapHeight.ToString();
                int maxDim = Mathf.Max(terrain.Width, terrain.Height);
                target = new Vector3(terrain.Width * 0.5f, 12f, terrain.Height * 0.5f);
                distance = Mathf.Clamp(maxDim * 0.84f, 100f, 5000f);
                cam.farClipPlane = Mathf.Max(3000f, maxDim * 4f);
                plan = null; planInfo = ""; planDirty = false; planTask = null;
                view.Build(terrain, null);
                RequestPlan();
                info = "已读取存档（地形数据）";
                info2 = "";
                info3 = "";
                status = "已读取地形：" + savePath;
                ApplyCamera();
            }
            catch (System.Exception e) { status = "读取失败：" + e.Message; }
        }

        // 滑条：可拖动；点击选中后（行首 ▶ 标记）可用键盘 ← / → 按最小步长微调
        private void SliderRow(int id, string label, ref float value, float min, float max, float step, string fmt)
        {
            GUILayout.BeginHorizontal();
            bool focused = focusedSlider == id;
            GUILayout.Label((focused ? "▶" : "") + label, GUILayout.Width(96));
            float nv = GUILayout.HorizontalSlider(value, min, max);
            Rect r = GUILayoutUtility.GetLastRect();
            if (focusedSlider != id && Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                focusedSlider = id; focusedStep = step; focusedMin = min; focusedMax = max;
            }
            if (!Mathf.Approximately(nv, value))
            {
                value = nv;
                focusedSlider = id; focusedStep = step; focusedMin = min; focusedMax = max;
            }
            GUILayout.Label(focused ? value.ToString(fmt) + "◀▶" : value.ToString(fmt), GUILayout.Width(72));
            GUILayout.EndHorizontal();
        }

        // 行内小滑条（用于一行放两个滑条：单片区下限 / 上限），同样支持选中后 ← / → 微调
        private void InlineSlider(int id, ref float value, float min, float max, float step, float width)
        {
            float nv = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(width));
            Rect r = GUILayoutUtility.GetLastRect();
            if (focusedSlider != id && Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                focusedSlider = id; focusedStep = step; focusedMin = min; focusedMax = max;
            }
            if (!Mathf.Approximately(nv, value))
            {
                value = nv; focusedSlider = id; focusedStep = step; focusedMin = min; focusedMax = max;
            }
        }

        // 单片区面积上下限行：功能类型名 + 下限滑条 + 上限滑条（每类单独设定）
        private void ZoneBoundRow(int typeIdx, string label, ref float lo, ref float hi)
        {
            int idMin = SL_ZoneBound0 + typeIdx * 2, idMax = idMin + 1;
            GUILayout.BeginHorizontal();
            GUILayout.Label((focusedSlider == idMin || focusedSlider == idMax ? "▶" : "") + label, GUILayout.Width(64));
            GUILayout.Label("下限", GUILayout.Width(26));
            InlineSlider(idMin, ref lo, 0f, 1f, 0.01f, 98f);
            float lv = Mathf.Clamp(lo, 0f, 1f);
            GUILayout.Label((focusedSlider == idMin ? lv.ToString("F2") + "◀▶" : lv.ToString("F2")), GUILayout.Width(32));
            GUILayout.Label("上限", GUILayout.Width(26));
            InlineSlider(idMax, ref hi, 0f, 1f, 0.01f, 98f);
            float hv = Mathf.Clamp(hi, 0f, 1f);
            GUILayout.Label((focusedSlider == idMax ? hv.ToString("F2") + "◀▶" : hv.ToString("F2")), GUILayout.Width(32));
            GUILayout.EndHorizontal();
        }

        // 由单片区上下限推算片区数量范围文本：片区数 ≥ ceil(1/上限)、≤ floor(1/下限)
        private static string ZoneCountRange(float lo, float hi)
        {
            lo = Mathf.Clamp(lo, 0f, 1f); hi = Mathf.Clamp(hi, 0f, 1f);
            if (hi < lo) { float t = hi; hi = lo; lo = t; }
            int nMin = hi > 0.0001f ? Mathf.CeilToInt(1f / hi - 1e-4f) : 1;
            int nMax = lo > 0.0001f ? Mathf.FloorToInt(1f / lo + 1e-4f) : 64;
            if (nMin < 1) nMin = 1;
            if (nMax < nMin) return nMin + " 块（上下限不可行，下限按 1/块数 放宽）";
            return nMin + "~" + Mathf.Min(nMax, 64) + " 块";
        }

        // 整数数量滑条（步长 1）：河流条数 / 湖泊个数
        private void CountRow(int id, string label, ref int value, int min, int max)
        {
            GUILayout.BeginHorizontal();
            bool focused = focusedSlider == id;
            GUILayout.Label((focused ? "▶" : "") + label, GUILayout.Width(96));
            int nv = Mathf.RoundToInt(GUILayout.HorizontalSlider(value, min, max));
            Rect r = GUILayoutUtility.GetLastRect();
            if (focusedSlider != id && Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                focusedSlider = id; focusedStep = 1f; focusedMin = min; focusedMax = max;
            }
            if (nv != value)
            {
                value = nv;
                focusedSlider = id; focusedStep = 1f; focusedMin = min; focusedMax = max;
            }
            GUILayout.Label(focused ? value + "◀▶" : value.ToString(), GUILayout.Width(72));
            GUILayout.EndHorizontal();
        }

        private void RequestFromUi(int overrideSeed = -1)
        {
            int s; if (!int.TryParse(seedText, out s)) s = seed;
            if (overrideSeed >= 0) s = overrideSeed;
            int w; if (!int.TryParse(widthText, out w)) w = mapWidth;
            int h; if (!int.TryParse(heightText, out h)) h = mapHeight;
            seed = s;
            RequestGenerate(s, w, h);
        }

        private int tab = 0;
        private static readonly string[] TabNames = { "状态", "地图尺寸", "地形分区", "水域河流", "陆地地貌", "地形工具" };
        private Vector2 panelScroll = Vector2.zero; // 面板内容滚动位置（内容过长时可上下滚动，不会超出屏幕被截断）
        private int citySub = 0;                    // 第二阶段子页：0 用地与形态 / 1 片区上下限 / 2 结果与图例
        private static readonly string[] CitySubNames = { "1 用地与形态", "2 片区上下限", "3 结果与图例" };
        private const int SL_PlainRegion = 0, SL_HillRegion = 1, SL_MountainRegion = 2, SL_PlainAmp = 3, SL_HillAmp = 4, SL_MountainH = 5, SL_Coast = 6,
            SL_Sea = 7, SL_Lake = 8, SL_River = 9, SL_RiverWidth = 10, SL_Wet = 11, SL_MountainBiome = 12, SL_Forest = 13, SL_Grass = 14, SL_PlainBiome = 15,
            SL_Radius = 16, SL_Strength = 17, SL_RiverCount = 18, SL_LakeCount = 19, SL_ForestCount = 20, SL_WetlandCount = 21, SL_HillCount = 22, SL_MountainCount = 23, SL_Beach = 24,
            SL_PlanUndev = 25, SL_PlanRenew = 26, SL_PlanShareOld = 27, SL_PlanShareCom = 28, SL_PlanShareRes = 29, SL_PlanShareInd = 30, SL_PlanSharePub = 31, SL_ZoneBound0 = 32, // 32~41：五类功能各自的单片区下限/上限
            SL_RivM2S = 42, SL_RivM2L = 43, SL_RivL2S = 44, SL_RivL2L = 45, // 河流四种情形比例：山脉→大海 / 山脉→湖泊 / 湖泊→大海 / 湖泊→湖泊
            SL_RoadGrid = 46, SL_RoadOrganic = 47, // 第三阶段道路参数：网格间距 / 老城街巷密度
            SL_RoadLocalSpacing = 48, SL_RoadRatioGrid = 49, SL_RoadRatioOrganic = 50, SL_RoadRadialCount = 51, SL_RoadRing1 = 52, SL_RoadRing2 = 53; // 第三阶段：三级网格支路间距 / 三级支路面积占比（网格、有机）/ 放射密度参数
        private int focusedSlider = -1;
        private float focusedStep = 0.01f, focusedMin = 0f, focusedMax = 1f;
        private float arrowNextRepeat = 0f;

        private static float StepClamp(float v, float min, float max) { return v < min ? min : v > max ? max : v; }

        private void NormalizeRegion()
        {
            float sum = Mathf.Max(1e-5f, gen.PlainRatio + gen.HillRatio + gen.MountainRatio);
            gen.PlainRatio /= sum; gen.HillRatio /= sum; gen.MountainRatio /= sum;
        }

        private void NormalizeLand()
        {
            float sum = Mathf.Max(1e-5f, gen.WetlandRatio + gen.MountainBiomeRatio + gen.ForestRatio + gen.GrassRatio + gen.PlainBiomeRatio + gen.BeachRatio);
            gen.WetlandRatio /= sum; gen.MountainBiomeRatio /= sum; gen.ForestRatio /= sum; gen.GrassRatio /= sum; gen.PlainBiomeRatio /= sum; gen.BeachRatio /= sum;
        }

        private void NudgeFocusedSlider(float dir)
        {
            float d = focusedStep * dir;
            switch (focusedSlider)
            {
                case SL_PlainRegion: gen.PlainRatio = StepClamp(gen.PlainRatio + d, focusedMin, focusedMax); break;
                case SL_HillRegion: gen.HillRatio = StepClamp(gen.HillRatio + d, focusedMin, focusedMax); break;
                case SL_MountainRegion: gen.MountainRatio = StepClamp(gen.MountainRatio + d, focusedMin, focusedMax); break;
                case SL_PlainAmp: gen.PlainAmplitude = StepClamp(gen.PlainAmplitude + d, focusedMin, focusedMax); break;
                case SL_HillAmp: gen.HillAmplitude = StepClamp(gen.HillAmplitude + d, focusedMin, focusedMax); break;
                case SL_MountainH: gen.MountainHeight = StepClamp(gen.MountainHeight + d, focusedMin, focusedMax); break;
                case SL_Coast: gen.CoastSlope = StepClamp(gen.CoastSlope + d, focusedMin, focusedMax); break;
                case SL_Sea: gen.SeaRatio = StepClamp(gen.SeaRatio + d, focusedMin, focusedMax); break;
                case SL_Lake: gen.LakeRatio = StepClamp(gen.LakeRatio + d, focusedMin, focusedMax); break;
                case SL_River: gen.RiverRatio = StepClamp(gen.RiverRatio + d, focusedMin, focusedMax); break;
                case SL_RiverWidth: gen.RiverWidth = StepClamp(gen.RiverWidth + d, focusedMin, focusedMax); break;
                case SL_Wet: gen.WetlandRatio = StepClamp(gen.WetlandRatio + d, focusedMin, focusedMax); break;
                case SL_MountainBiome: gen.MountainBiomeRatio = StepClamp(gen.MountainBiomeRatio + d, focusedMin, focusedMax); break;
                case SL_Forest: gen.ForestRatio = StepClamp(gen.ForestRatio + d, focusedMin, focusedMax); break;
                case SL_Grass: gen.GrassRatio = StepClamp(gen.GrassRatio + d, focusedMin, focusedMax); break;
                case SL_PlainBiome: gen.PlainBiomeRatio = StepClamp(gen.PlainBiomeRatio + d, focusedMin, focusedMax); break;
                case SL_Radius: radius = StepClamp(radius + d, focusedMin, focusedMax); break;
                case SL_Strength: strength = StepClamp(strength + d, focusedMin, focusedMax); break;
                case SL_RiverCount: gen.RiverCount = Mathf.RoundToInt(StepClamp(gen.RiverCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_LakeCount: gen.LakeCount = Mathf.RoundToInt(StepClamp(gen.LakeCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_ForestCount: gen.ForestPatchCount = Mathf.RoundToInt(StepClamp(gen.ForestPatchCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_WetlandCount: gen.WetlandPatchCount = Mathf.RoundToInt(StepClamp(gen.WetlandPatchCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_HillCount: gen.HillCount = Mathf.RoundToInt(StepClamp(gen.HillCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_MountainCount: gen.MountainRangeCount = Mathf.RoundToInt(StepClamp(gen.MountainRangeCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_Beach: gen.BeachRatio = StepClamp(gen.BeachRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanUndev: planLandUse = StepClamp(planLandUse + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanRenew: planParams.RenewalShare = StepClamp(planParams.RenewalShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanShareOld: planParams.OldTownShare = StepClamp(planParams.OldTownShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanShareCom: planParams.CommercialShare = StepClamp(planParams.CommercialShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanShareRes: planParams.ResidentialShare = StepClamp(planParams.ResidentialShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanShareInd: planParams.IndustrialShare = StepClamp(planParams.IndustrialShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_PlanSharePub: planParams.PublicShare = StepClamp(planParams.PublicShare + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0: planParams.ZoneMinByType[0] = StepClamp(planParams.ZoneMinByType[0] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 1: planParams.ZoneMaxByType[0] = StepClamp(planParams.ZoneMaxByType[0] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 2: planParams.ZoneMinByType[1] = StepClamp(planParams.ZoneMinByType[1] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 3: planParams.ZoneMaxByType[1] = StepClamp(planParams.ZoneMaxByType[1] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 4: planParams.ZoneMinByType[2] = StepClamp(planParams.ZoneMinByType[2] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 5: planParams.ZoneMaxByType[2] = StepClamp(planParams.ZoneMaxByType[2] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 6: planParams.ZoneMinByType[3] = StepClamp(planParams.ZoneMinByType[3] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 7: planParams.ZoneMaxByType[3] = StepClamp(planParams.ZoneMaxByType[3] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 8: planParams.ZoneMinByType[4] = StepClamp(planParams.ZoneMinByType[4] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_ZoneBound0 + 9: planParams.ZoneMaxByType[4] = StepClamp(planParams.ZoneMaxByType[4] + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RivM2S: gen.RiverMountainToSeaRatio = StepClamp(gen.RiverMountainToSeaRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RivM2L: gen.RiverMountainToLakeRatio = StepClamp(gen.RiverMountainToLakeRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RivL2S: gen.RiverLakeToSeaRatio = StepClamp(gen.RiverLakeToSeaRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RivL2L: gen.RiverLakeToLakeRatio = StepClamp(gen.RiverLakeToLakeRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadGrid: roadParams.GridSpacing = StepClamp(roadParams.GridSpacing + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadOrganic: roadParams.OrganicDensity = StepClamp(roadParams.OrganicDensity + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadRatioGrid: roadParams.GridRatio = StepClamp(roadParams.GridRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadRatioOrganic: roadParams.OrganicRatio = StepClamp(roadParams.OrganicRatio + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadLocalSpacing: roadParams.LocalGridSpacing = StepClamp(roadParams.LocalGridSpacing + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadRadialCount: roadParams.RadialCount = Mathf.RoundToInt(StepClamp(roadParams.RadialCount + focusedStep * dir, focusedMin, focusedMax)); break;
                case SL_RoadRing1: roadParams.RingRadius1 = StepClamp(roadParams.RingRadius1 + focusedStep * dir, focusedMin, focusedMax); break;
                case SL_RoadRing2: roadParams.RingRadius2 = StepClamp(roadParams.RingRadius2 + focusedStep * dir, focusedMin, focusedMax); break;
            }
        }

        private void OnGUI()
        {
            // 面板：顶部阶段书签固定；内容放进竖向滚动视图——任何标签页内容过长都可以上下滚动查看，不会被屏幕高度截断
            float maxH = Mathf.Max(240f, Screen.height - 20f);
            float scrollH = Mathf.Max(120f, maxH - 120f);
            GUILayout.BeginArea(new Rect(10f, 10f, 480f, maxH));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((stage == 0 ? "● " : "") + "第一阶段·地形")) { if (stage != 0) { stage = 0; panelScroll = Vector2.zero; } }
            if (GUILayout.Button((stage == 1 ? "● " : "") + "第二阶段·规划")) { if (stage != 1) { stage = 1; panelScroll = Vector2.zero; } }
            if (GUILayout.Button((stage == 2 ? "● " : "") + "第三阶段·路网")) { if (stage != 2) { stage = 2; panelScroll = Vector2.zero; } }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((stage == 3 ? "● " : "") + "第四阶段·地块")) { if (stage != 3) { stage = 3; panelScroll = Vector2.zero; } }
            if (GUILayout.Button((stage == 4 ? "● " : "") + "第五阶段·建筑")) { if (stage != 4) { stage = 4; panelScroll = Vector2.zero; } }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存地图（名称=生成时间）")) SaveMap();
            if (GUILayout.Button("用当前地图开始经营游戏")) StartGameWithCurrentMap();
            GUILayout.EndHorizontal();
            panelScroll = GUILayout.BeginScrollView(panelScroll, GUILayout.Width(468f), GUILayout.Height(scrollH));
            if (stage == 0)
            {
                GUILayout.Label("<b>第一阶段 · 程序化城市地形</b>（Voronoi 分区 + 分区权重掩码 + 多层高度场融合）");
                GUILayout.BeginHorizontal();
                GUILayout.Label("Seed", GUILayout.Width(40));
                seedText = GUILayout.TextField(seedText, GUILayout.Width(100));
                if (GUILayout.Button("按Seed生成")) RequestFromUi();
                if (GUILayout.Button("随机Seed生成")) RequestFromUi(Random.Range(1, 999999));
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                for (int i = 0; i < TabNames.Length; i++)
                    if (GUILayout.Button((tab == i ? "● " : "") + TabNames[i])) { tab = i; panelScroll = Vector2.zero; }
                GUILayout.EndHorizontal();
                if (genTask != null) DrawProgressBar(genProgress, "地形生成：" + genStage);
                GUILayout.Label((genTask != null ? "⏳ " : "") + status);
                if (tab == 0) DrawTabStatus();
                else if (tab == 1) DrawTabSize();
                else if (tab == 2) DrawTabRegion();
                else if (tab == 3) DrawTabWaterRiver();
                else if (tab == 4) DrawTabLand();
                else DrawTabTools();
            }
            else if (stage == 1)
            {
                DrawTabCityPlan();
            }
            else if (stage == 2)
            {
                DrawTabRoad();
            }
            else if (stage == 3)
            {
                DrawTabParcelDetail();
            }
            else
            {
                DrawTabBuildingDetail();
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            Rect boxRect = GUILayoutUtility.GetLastRect();
            GUILayout.EndArea();
            // 记录实际面板高度（用于鼠标遮挡判定，滚动条区域也算面板内，滚轮不会缩放镜头）
            if (boxRect.height > 1f) uiRect = new Rect(10f, 10f, 480f, Mathf.Min(maxH, boxRect.height));
        }

        private void DrawTabStatus()
        {
            if (foreignInfo.Length > 0) GUILayout.Label(foreignInfo);
            GUILayout.Label("[按Seed生成] = 用 Seed 输入框的种子，同种子+同尺寸+同参数每次结果完全相同；[随机Seed生成] = 自动换一个新种子（1~999999），尺寸和参数保持当前设定。修改任意参数后点顶部按钮生效。");
            GUILayout.Label(info);
            if (info2.Length > 0) GUILayout.Label(info2);
            if (info3.Length > 0) GUILayout.Label(info3);
            int curW = terrain != null ? terrain.Width : mapWidth, curH = terrain != null ? terrain.Height : mapHeight;
            int chunkX = Mathf.Max(1, curW / 64), chunkY = Mathf.Max(1, curH / 64);
            GUILayout.Label("当前地图 " + curW + "×" + curH + " 格（" + ((long)curW * curH).ToString("N0") + " 格）· 高度图/地貌贴图分辨率 " + curW + "×" + curH + " px（1 格 = 1 像素 = 1 个地形顶点）· 地形分块 " + chunkX + "×" + chunkY + "（每块 64×64 格）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("仅保存地形 [F5]")) Save();
            if (GUILayout.Button("仅读取地形 [F9]")) Load();
            GUILayout.EndHorizontal();
            GUILayout.Space(4);
            GUILayout.Label("<b>地图存档</b>（保存当前已生成的全部阶段；地图名称 = 生成地图时的时间日期；开始经营游戏要求已完成地形 / 规划 / 路网 / 地块 / 建筑）");
            GUILayout.Label("当前地图名称：" + (string.IsNullOrEmpty(mapName) ? "（尚未生成）" : mapName) + (terrain != null ? " · 已生成：" + MapStageSummary() : ""));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("保存地图")) SaveMap();
            if (GUILayout.Button("刷新列表")) RefreshSavedMaps();
            if (GUILayout.Button("用当前地图开始经营")) StartGameWithCurrentMap();
            GUILayout.EndHorizontal();
            if (mapSaveStatus.Length > 0) GUILayout.Label(mapSaveStatus);
            if (savedMapNames.Count == 0) GUILayout.Label("（还没有保存过地图）保存目录：" + MapsRoot);
            else
            {
                GUILayout.Label("已保存地图（点名称读取到实验室，可继续查看 / 生成后续阶段 / 开始经营）：");
                for (int sm = 0; sm < savedMapNames.Count; sm++)
                    if (GUILayout.Button("读取地图：" + savedMapNames[sm])) LoadMap(savedMapNames[sm]);
            }
        }


        // ==================== 地图存档（名称 = 生成地图时的时间日期） ====================
        private bool BackgroundBusy { get { return genTask != null || planTask != null || roadTask != null; } }

        private string MapStageSummary()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("地形");
            if (plan != null) sb.Append(" → 规划");
            if (road != null) sb.Append(" → 路网");
            if (parcelPlan != null) sb.Append(" → 地块");
            if (buildingPlan != null) sb.Append(" → 建筑");
            if (sidewalkPlan != null) sb.Append(" → 人行道");
            return sb.ToString();
        }

        private void RefreshSavedMaps()
        {
            savedMapNames.Clear();
            try
            {
                if (!Directory.Exists(MapsRoot)) return;
                var dirs = Directory.GetDirectories(MapsRoot);
                System.Array.Sort(dirs, System.StringComparer.Ordinal);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    string nm = Path.GetFileName(dirs[i]);
                    if (File.Exists(Path.Combine(dirs[i], "terrain.bin"))) savedMapNames.Add(nm);
                }
            }
            catch { }
        }

        private void SaveMap()
        {
            if (terrain == null) { mapSaveStatus = "还没有生成地图，无法保存"; return; }
            if (BackgroundBusy) { mapSaveStatus = "后台任务进行中，请稍候再保存"; return; }
            if (string.IsNullOrEmpty(mapName)) { mapCreatedAt = DateTime.Now; mapName = mapCreatedAt.ToString("yyyy-MM-dd_HH-mm-ss"); }
            try
            {
                string dir = Path.Combine(MapsRoot, mapName);
                Directory.CreateDirectory(dir);
                terrain.Save(Path.Combine(dir, "terrain.bin"));
                if (plan != null) plan.Save(Path.Combine(dir, "plan.bin"));
                if (road != null) road.Save(Path.Combine(dir, "roads.bin"));
                if (parcelPlan != null) parcelPlan.Save(Path.Combine(dir, "parcels.bin"));
                if (buildingPlan != null) buildingPlan.Save(Path.Combine(dir, "buildings.bin"));
                SaveMapParams(dir);
                SaveMapMeta(dir);
                mapSaveStatus = "已保存地图「" + mapName + "」· 已生成：" + MapStageSummary() + "\n目录：" + dir;
                RefreshSavedMaps();
            }
            catch (System.Exception e) { mapSaveStatus = "保存地图失败：" + e.Message; }
        }

        private void SaveMapMeta(string dir)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("name=" + mapName);
            sb.AppendLine("seed=" + seed.ToString(ci));
            sb.AppendLine("width=" + (terrain != null ? terrain.Width : mapWidth).ToString(ci));
            sb.AppendLine("height=" + (terrain != null ? terrain.Height : mapHeight).ToString(ci));
            sb.AppendLine("created=" + mapCreatedAt.Ticks.ToString(ci));
            sb.AppendLine("planLandUse=" + planLandUse.ToString("R", ci));
            sb.AppendLine("hasPlan=" + (plan != null ? 1 : 0));
            sb.AppendLine("hasRoad=" + (road != null ? 1 : 0));
            sb.AppendLine("hasParcel=" + (parcelPlan != null ? 1 : 0));
            sb.AppendLine("hasBuilding=" + (buildingPlan != null ? 1 : 0));
            File.WriteAllText(Path.Combine(dir, "meta.txt"), sb.ToString());
        }

        private void SaveMapParams(string dir)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            AppendParamFields(sb, "terrain", gen, ci);
            AppendParamFields(sb, "plan", planParams, ci);
            AppendParamFields(sb, "road", roadParams, ci);
            File.WriteAllText(Path.Combine(dir, "params.txt"), sb.ToString());
        }

        private static void AppendParamFields(System.Text.StringBuilder sb, string section, object o, System.Globalization.CultureInfo ci)
        {
            sb.AppendLine("[" + section + "]");
            var fs = o.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < fs.Length; i++)
            {
                object v = fs[i].GetValue(o);
                if (v is float) sb.AppendLine(fs[i].Name + "=" + ((float)v).ToString("R", ci));
                else if (v is int) sb.AppendLine(fs[i].Name + "=" + ((int)v).ToString(ci));
                else if (v is bool) sb.AppendLine(fs[i].Name + "=" + (((bool)v) ? "1" : "0"));
                else if (v is string) sb.AppendLine(fs[i].Name + "=" + (string)v);
                else if (v is float[])
                {
                    var fa = (float[])v; var vals = new string[fa.Length];
                    for (int k = 0; k < fa.Length; k++) vals[k] = fa[k].ToString("R", ci);
                    sb.AppendLine(fs[i].Name + "=" + string.Join(",", vals));
                }
                else if (v is int[])
                {
                    var ia = (int[])v; var vals = new string[ia.Length];
                    for (int k = 0; k < ia.Length; k++) vals[k] = ia[k].ToString(ci);
                    sb.AppendLine(fs[i].Name + "=" + string.Join(",", vals));
                }
            }
        }

        private static void LoadParamFields(string path, string section, object o)
        {
            if (!File.Exists(path)) return;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            string cur = ""; var lines = File.ReadAllLines(path);
            var fs = o.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim(); if (ln.Length == 0) continue;
                if (ln[0] == '[') { cur = ln.Substring(1, ln.Length - 2); continue; }
                if (cur != section) continue;
                int eq = ln.IndexOf('='); if (eq <= 0) continue;
                string key = ln.Substring(0, eq), val = ln.Substring(eq + 1);
                System.Reflection.FieldInfo f = null; for (int k = 0; k < fs.Length; k++) if (fs[k].Name == key) { f = fs[k]; break; }
                if (f == null) continue;
                try
                {
                    if (f.FieldType == typeof(float)) f.SetValue(o, float.Parse(val, ci));
                    else if (f.FieldType == typeof(int)) f.SetValue(o, int.Parse(val, ci));
                    else if (f.FieldType == typeof(bool)) f.SetValue(o, val == "1");
                    else if (f.FieldType == typeof(string)) f.SetValue(o, val);
                    else if (f.FieldType == typeof(float[])) { var parts = val.Split(','); var fa = new float[parts.Length]; for (int k = 0; k < parts.Length; k++) fa[k] = float.Parse(parts[k], ci); f.SetValue(o, fa); }
                    else if (f.FieldType == typeof(int[])) { var parts = val.Split(','); var ia = new int[parts.Length]; for (int k = 0; k < parts.Length; k++) ia[k] = int.Parse(parts[k], ci); f.SetValue(o, ia); }
                }
                catch { }
            }
        }

        private void LoadMap(string name)
        {
            if (BackgroundBusy) { mapSaveStatus = "后台任务进行中，请稍候再读取"; return; }
            string dir = Path.Combine(MapsRoot, name);
            try
            {
                string tfile = Path.Combine(dir, "terrain.bin");
                if (!File.Exists(tfile)) { mapSaveStatus = "读取失败：地图「" + name + "」缺少地形文件"; return; }
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                long createdTicks = 0; float plu = 0.85f;
                string mPath = Path.Combine(dir, "meta.txt");
                if (File.Exists(mPath))
                {
                    var lines = File.ReadAllLines(mPath);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        int eq = lines[i].IndexOf('='); if (eq <= 0) continue;
                        string k = lines[i].Substring(0, eq), v = lines[i].Substring(eq + 1);
                        if (k == "created") long.TryParse(v, out createdTicks);
                        else if (k == "planLandUse") float.TryParse(v, System.Globalization.NumberStyles.Float, ci, out plu);
                    }
                }
                var t = ProceduralTerrain.Load(tfile);
                // 清掉旧阶段的渲染与数据
                InvalidateRoad();
                DestroyBuildingMesh(); DestroyShowcase();
                buildingPlan = null; buildingInfo = "";
                plan = null; planInfo = ""; planStatus = ""; planDirty = false; planTask = null; planTaskTerrain = null;
                terrain = t; seed = t.Seed; seedText = seed.ToString(); mapWidth = t.Width; mapHeight = t.Height; widthText = mapWidth.ToString(); heightText = mapHeight.ToString();
                mapName = name; mapCreatedAt = createdTicks > 0 ? new DateTime(createdTicks) : Directory.GetCreationTime(dir);
                planLandUse = plu;
                string pfile = Path.Combine(dir, "params.txt");
                LoadParamFields(pfile, "terrain", gen);
                LoadParamFields(pfile, "plan", planParams);
                LoadParamFields(pfile, "road", roadParams);
                planParams.UndevelopedRatio = 1f - planLandUse;
                string planFile = Path.Combine(dir, "plan.bin");
                if (File.Exists(planFile)) { plan = CityPlan.Load(planFile); BuildPlanInfo(plan, 0); }
                string roadFile = Path.Combine(dir, "roads.bin");
                if (plan != null && File.Exists(roadFile)) { road = RoadNetwork.Load(roadFile); BuildRoadInfo(road, 0); }
                string parcelFile = Path.Combine(dir, "parcels.bin");
                if (road != null && File.Exists(parcelFile)) { parcelPlan = ParcelPlan.Load(parcelFile); parcelInfo = BuildParcelSummary(parcelPlan); }
                string buildFile = Path.Combine(dir, "buildings.bin");
                if (parcelPlan != null && File.Exists(buildFile)) { buildingPlan = BuildingPlan.Load(buildFile); buildingInfo = BuildBuildingInfo(buildingPlan); }
                int maxDim = Mathf.Max(t.Width, t.Height);
                target = new Vector3(t.Width * 0.5f, 12f, t.Height * 0.5f);
                distance = Mathf.Clamp(maxDim * 0.84f, 100f, 5000f);
                cam.farClipPlane = Mathf.Max(3000f, maxDim * 4f);
                view.Build(terrain, null);
                if (plan != null) view.SetPlan(showPlan ? plan : null);
                RefreshRoadOverlay();
                if (showBuildings && buildingPlan != null && buildingPlan.Buildings.Count > 0)
                {
                    buildingGO = BuildingMeshFactory.Build(buildingPlan, terrain, null);
                    if (buildingGO != null) ownObjects.Add(buildingGO);
                }
                info = "已读取地图存档「" + name + "」（" + t.Width + "×" + t.Height + " 格，seed " + t.Seed + "）";
                info2 = ""; info3 = "";
                status = "已读取地图：" + name;
                mapSaveStatus = "当前地图「" + mapName + "」· 已生成：" + MapStageSummary();
                ApplyCamera();
            }
            catch (System.Exception e) { mapSaveStatus = "读取地图失败：" + e.Message; }
        }

        // 用当前实验室里逐个阶段生成的同一张地图进入经营循环（拿地 / 开发 / 销售与资金 / 结束条件 / 经营主体不变）
        private void StartGameWithCurrentMap()
        {
            if (BackgroundBusy) { mapSaveStatus = "后台任务进行中，请稍候"; return; }
            if (terrain == null || plan == null || road == null) { mapSaveStatus = "需要先完成第一阶段（地形）、第二阶段（规划）、第三阶段（路网）"; return; }
            if (parcelPlan == null) { mapSaveStatus = "请先生成第四阶段（街区提取与房地产地块）"; return; }
            if (buildingPlan == null) { mapSaveStatus = "请先生成第五阶段（程序化建筑）"; return; }
            try
            {
                string nm = string.IsNullOrEmpty(mapName) ? DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") : mapName;
                DateTime? at = mapCreatedAt == default(DateTime) ? (DateTime?)null : mapCreatedAt;
                var world = ProceduralWorldBuilder.BuildFromExisting(seed, terrain, plan, road, parcelPlan, buildingPlan, sidewalkPlan,
                    gen.Clone(), planParams.Clone(), roadParams.Clone(), planLandUse, nm, at);
                for (int i = 0; i < ownObjects.Count; i++) { if (ownObjects[i] != null) { ownObjects[i].SetActive(false); Destroy(ownObjects[i]); } }
                ownObjects.Clear();
                gameObject.SetActive(false);
                DemoBootstrap.LaunchWithWorld(world, seed, "已载入地图「" + world.MapName + "」开始经营（竞拍地块 " + world.Map.Lots.Count + " 块）");
                Destroy(gameObject);
            }
            catch (System.Exception e) { mapSaveStatus = "开始经营失败：" + e.Message; }
        }

        private void DrawTabSize()
        {
            GUILayout.Label("<b>地图尺寸</b>（宽 × 高，64 的倍数，每边 64~5120；可长方形）");
            GUILayout.BeginHorizontal();
            GUILayout.Label("宽", GUILayout.Width(20));
            widthText = GUILayout.TextField(widthText, GUILayout.Width(70));
            GUILayout.Label("高", GUILayout.Width(20));
            heightText = GUILayout.TextField(heightText, GUILayout.Width(70));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("宽=高")) { heightText = widthText; }
            if (GUILayout.Button("512")) { widthText = "512"; heightText = "512"; }
            if (GUILayout.Button("1024")) { widthText = "1024"; heightText = "1024"; }
            if (GUILayout.Button("2048")) { widthText = "2048"; heightText = "2048"; }
            if (GUILayout.Button("5120")) { widthText = "5120"; heightText = "5120"; }
            GUILayout.EndHorizontal();
            GUILayout.Label("输入宽高后点面板顶部 [按Seed生成] / [随机Seed生成] 生效（自动取整到 64 的倍数并限制在 64~5120）。");
            GUILayout.Label("例：2048×1024（长方形）、5120×512（长条）、5120×5120（最大，约 1.5~2GB 内存、计算约 30~60 秒；后台生成不卡界面，期间可继续查看旧地图）。");
            GUILayout.Label("每个格子 = 1 个高度采样（float32）= 1 个地形顶点 = 1 个地貌贴图像素；1 格 = 1 世界单位。");
        }

        private void DrawTabRegion()
        {
            GUILayout.Label("<b>地形分区比例</b>（Voronoi 分区：平原 / 丘陵 / 山脉，生成时自动归一化）");
            SliderRow(SL_PlainRegion, "平原区比例", ref gen.PlainRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_HillRegion, "丘陵区比例", ref gen.HillRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_MountainRegion, "山脉区比例", ref gen.MountainRatio, 0f, 1f, 0.001f, "F3");
            float regSum = Mathf.Max(1e-5f, gen.PlainRatio + gen.HillRatio + gen.MountainRatio);
            GUILayout.Label("三项之和 " + regSum.ToString("F3") + "，生成时自动归一化（÷ 和），不会冲突 → 占全图：平原区 " + (gen.PlainRatio / regSum * 100f).ToString("F1") + "% · 丘陵区 " + (gen.HillRatio / regSum * 100f).ToString("F1") + "% · 山地区 " + (gen.MountainRatio / regSum * 100f).ToString("F1") + "%");
            if (GUILayout.Button("把三项归一化为合计 1")) NormalizeRegion();
            GUILayout.Label("决定哪一片是平原 / 丘陵 / 山脉（起伏类型与高度场的分布范围）。滑条点击选中后可用 ← / → 微调：单击一步、按住连续变化（步长 0.001）。");
            GUILayout.Label("<b>丘陵 / 山脉个数</b>");
            CountRow(SL_HillCount, "丘陵个数", ref gen.HillCount, 0, 200);
            CountRow(SL_MountainCount, "山脉条数", ref gen.MountainRangeCount, 1, 16);
            GUILayout.Label("丘陵个数：0 = 按丘陵区密度自动铺满（512 图约 54 个、1024 图约 217 个）；> 0 = 指定个数的独立缓坡丘陵（个数越少单个丘陵越大，保持总起伏量近似不变；需要丘陵区比例 > 0）。山脉条数：1 = 一条贯穿地图的连绵山脊带；> 1 = 指定条数的独立山脉（每条内部连绵、彼此分开；受山脉区站点数量限制，256 图站点少时最多约 4~6 条）。");
            GUILayout.Label("<b>高度场参数</b>");
            SliderRow(SL_PlainAmp, "平原起伏", ref gen.PlainAmplitude, 0.005f, 0.08f, 0.001f, "F3");
            SliderRow(SL_HillAmp, "丘陵起伏", ref gen.HillAmplitude, 0.04f, 0.30f, 0.001f, "F3");
            SliderRow(SL_MountainH, "山脉高度", ref gen.MountainHeight, 0.15f, 0.70f, 0.001f, "F3");
            SliderRow(SL_Coast, "海岸过渡", ref gen.CoastSlope, 0.02f, 0.25f, 0.001f, "F3");
            GUILayout.Label("平原起伏 = 低频 Perlin 微小起伏幅度；丘陵起伏 = 高斯凸起高度（宽缓）；山脉高度 = Ridged Multifractal 相对高度（峰顶略尖）；海岸过渡 = 陆地→浅海→深海缓坡带宽度（过渡带宽度 = 该值 × 420 格，默认 0.10 → 42 格，越大越平缓）。海岸为 平原→沙滩→浅海→深海 的连续缓坡；湖岸从湖水位起向外 1~2.5 倍湖半径平滑抬升；河岸从河床边缘起按 0.003/格 + 二次项缓坡抬升（河谷范围 70 格）。");
            GUILayout.Label("山脉为连绵山脊带：山脉区站点在站点网格上连成一条贯穿地图的蜿蜒带（超出部分连片扩张）。关系：“山脉区比例”决定山脉起伏地形覆盖范围（占全图）；“陆地地貌”页的“山地占比”是分类层（占陆地，决定多少格标为山地 → 影响雪线配色与不可建设）。参考：山脉区 0.18（全图）÷ 陆地约 0.81 ≈ 0.22，把“山地占比”设到约 0.22 时山脉区基本全被划为山地；默认 0.17 时约 7 成山脉区是山地，其余山坡为森林/草地，少数高丘陵也会被划为山地。");
        }

        private void DrawTabWaterRiver()
        {
            GUILayout.Label("<b>水域占比</b>（占全图，其中河流 = 河道面积）");
            SliderRow(SL_Sea, "海洋占比", ref gen.SeaRatio, 0f, 0.40f, 0.001f, "F3");
            SliderRow(SL_Lake, "湖泊占比", ref gen.LakeRatio, 0f, 0.12f, 0.001f, "F3");
            SliderRow(SL_River, "河流占比", ref gen.RiverRatio, 0f, 0.10f, 0.001f, "F3");
            GUILayout.Label("<b>数量</b>（0 = 按上方占比自动决定；> 0 = 直接按指定条数 / 个数生成，此时忽略对应的占比）");
            CountRow(SL_RiverCount, "河流条数", ref gen.RiverCount, 0, 32);
            CountRow(SL_LakeCount, "湖泊个数", ref gen.LakeCount, 0, 300);
            GUILayout.Label("<b>河流四种情形比例</b>（源头 → 河口，自动归一化；默认各 0.25 ≈ 25%）");
            SliderRow(SL_RivM2S, "山脉→大海", ref gen.RiverMountainToSeaRatio, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_RivM2L, "山脉→湖泊", ref gen.RiverMountainToLakeRatio, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_RivL2S, "湖泊→大海", ref gen.RiverLakeToSeaRatio, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_RivL2L, "湖泊→湖泊", ref gen.RiverLakeToLakeRatio, 0f, 1f, 0.01f, "F2");
            float rcSum = Mathf.Max(1e-5f, gen.RiverMountainToSeaRatio + gen.RiverMountainToLakeRatio + gen.RiverLakeToSeaRatio + gen.RiverLakeToLakeRatio);
            GUILayout.Label("四项之和 " + rcSum.ToString("F2") + " → 归一化后目标比例：山脉→大海 " + (gen.RiverMountainToSeaRatio / rcSum * 100f).ToString("F1") + "% · 山脉→湖泊 " + (gen.RiverMountainToLakeRatio / rcSum * 100f).ToString("F1") + "% · 湖泊→大海 " + (gen.RiverLakeToSeaRatio / rcSum * 100f).ToString("F1") + "% · 湖泊→湖泊 " + (gen.RiverLakeToLakeRatio / rcSum * 100f).ToString("F1") + "%。生成时每条河选择当前缺口最大的情形；若地形上某情形不存在（如没有湖泊、或湖泊不流向海），该情形会被跳过，比例在可用情形间自动重新归一化。");
            GUILayout.Label("河流条数 / 湖泊个数 = 0 时：湖泊按“湖泊占比 × 全图面积”逐个生成湖盆；河流按“河流占比 × 全图面积”逐条生成。设为 > 0 时：湖泊生成到指定个数、河流生成到指定条数为止（占比不再限制；小图上仍受可放置位置限制）。");
            GUILayout.Label("水系规则：先挖湖盆；再构建排水场（Priority Flood 填洼），河流沿径流路径顺坡流向海洋 / 湖泊。源头固定只允许两类：山脉区山体高地，或湖泊（任意湖泊的岸边低点，不必是溢流湖）；河口固定只允许两类：大海或湖泊（汇入已有河流 / 断在地图边界 / 洼地的路径不算独立河流）。因此河流只有四种情形：山脉→大海、山脉→湖泊、湖泊→大海、湖泊→湖泊，按上方四项比例（默认各 25%）逐条生成。没有山脉且没有湖泊时不会生成河流；只有山脉时只会有山脉源头的两种情形；只有湖泊时只会有湖泊源头的两种情形。滑条点击选中后可用 ← / → 微调：单击一步、按住连续变化（占比 0.001，条数/个数 1，河流情形比例 0.01）。");
            GUILayout.Label("<b>河流形态</b>");
            SliderRow(SL_RiverWidth, "河口半宽(格)", ref gen.RiverWidth, 2f, 16f, 0.5f, "F1");
            GUILayout.Label("河口半宽只控制河道宽窄：宽度越大，达到同一河流占比所需河流条数越少。小图上每条河有最小长度/宽度，实际河流占比可能略高于设定。");
        }

        private void DrawTabLand()
        {
            GUILayout.Label("<b>陆地地貌占比</b>（占陆地＝全图非水域格，6 项（含沿海沙滩）生成时自动归一化，按分位阈值精确校准）");
            SliderRow(SL_Wet, "湿地占比", ref gen.WetlandRatio, 0f, 0.30f, 0.001f, "F3");
            SliderRow(SL_MountainBiome, "山地占比", ref gen.MountainBiomeRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_Forest, "森林占比", ref gen.ForestRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_Grass, "草地占比", ref gen.GrassRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_PlainBiome, "平原占比", ref gen.PlainBiomeRatio, 0f, 1f, 0.001f, "F3");
            SliderRow(SL_Beach, "沙滩占比", ref gen.BeachRatio, 0f, 0.40f, 0.001f, "F3");
            GUILayout.Label("沙滩必须在沿海：只出现在紧邻海洋的岸线（距海岸 1~10 格内）的干燥低平非山地陆地；湖泊 / 河流岸边不算，没有海洋（海洋占比 = 0）时不会有沙滩。沙滩计入陆地占比，不参与可建设区域（可建设仍为平原 + 草地）。");
            GUILayout.Label("<b>森林 / 湿地块数</b>（0 = 按阈值自然分布、不限制块数；> 0 = 生成指定块数的独立斑块，总面积仍由上方占比决定）");
            CountRow(SL_ForestCount, "森林块数", ref gen.ForestPatchCount, 0, 80);
            CountRow(SL_WetlandCount, "湿地块数", ref gen.WetlandPatchCount, 0, 80);
            float landSum = Mathf.Max(1e-5f, gen.WetlandRatio + gen.MountainBiomeRatio + gen.ForestRatio + gen.GrassRatio + gen.PlainBiomeRatio + gen.BeachRatio);
            GUILayout.Label("六项之和 " + landSum.ToString("F3") + "，生成时自动归一化（÷ 和），不会冲突 → 占陆地：湿地 " + (gen.WetlandRatio / landSum * 100f).ToString("F1") + "% · 山地 " + (gen.MountainBiomeRatio / landSum * 100f).ToString("F1") + "% · 森林 " + (gen.ForestRatio / landSum * 100f).ToString("F1") + "% · 草地 " + (gen.GrassRatio / landSum * 100f).ToString("F1") + "% · 平原 " + (gen.PlainBiomeRatio / landSum * 100f).ToString("F1") + "% · 沙滩 " + (gen.BeachRatio / landSum * 100f).ToString("F1") + "%（合计恒为 100%）");
            if (GUILayout.Button("把六项归一化为合计 1")) NormalizeLand();
            GUILayout.Label("山地 = 高度 + 0.35×坡度最高且高度 > 0.46 的那部分陆地；湿地 = 低海拔缓坡非山地中湿地得分最高部分；森林、草地 = 剩余陆地中湿度最高的部分；平原 = 剩余部分。");
            GUILayout.Label("可建设区域 = 平原 + 草地。与“地形分区”页“山脉区比例”的区别：山脉区比例是山脉起伏地形的覆盖范围（占全图、连绵山脊带）；这里的“山地占比”是陆地分类占比（占陆地），按 高度+0.35×坡度 排序取前若干并排除高度 ≤0.46 的格。山脉区低矮山坡可能被分为森林/草地，高丘陵也可能被划为山地。滑条 ← / → 单击一步、按住连续变化（步长 0.001）。");
            GUILayout.Label("提示：“山地占比”设得比山脉区实际高山范围更大时，部分丘陵顶部也会被划为山地地貌（显示为岩灰色圆包），这是分类层效果，不是山脉个数；山脉条数在“地形分区”页设置。");
            GUILayout.Label("森林与湿地可以独立存在，不依赖山脉 / 湖泊 / 河流：森林由湿度场（FBM 基础湿度 + 近水增湿）决定，湿润的平地 / 丘陵就会长森林；湿地由“低地（h < 0.48）+ 平缓（坡度 < 0.28）+ 湿润”综合得分决定，内陆低洼湿润处即可形成湿地，不需要紧挨水体或山地。");
        }

        private void DrawTabTools()
        {
            GUILayout.Label("<b>地形编辑工具</b>（左键涂抹）");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((tool == TerrainTool.Raise ? "● " : "") + "升高[1]")) tool = TerrainTool.Raise;
            if (GUILayout.Button((tool == TerrainTool.Lower ? "● " : "") + "降低[2]")) tool = TerrainTool.Lower;
            if (GUILayout.Button((tool == TerrainTool.Smooth ? "● " : "") + "平滑[3]")) tool = TerrainTool.Smooth;
            if (GUILayout.Button((tool == TerrainTool.River ? "● " : "") + "河流[4]")) tool = TerrainTool.River;
            if (GUILayout.Button((tool == TerrainTool.Lake ? "● " : "") + "湖泊[5]")) tool = TerrainTool.Lake;
            GUILayout.EndHorizontal();
            SliderRow(SL_Radius, "笔刷半径(格)", ref radius, 2f, 30f, 1f, "F0");
            SliderRow(SL_Strength, "编辑强度", ref strength, 0.005f, 0.08f, 0.001f, "F3");
            GUILayout.Label("镜头：中键拖动 / Shift+右键拖动 / WASD 平移 · 右键拖动旋转 · 滚轮缩放 · 左键涂抹地形");
            GUILayout.Label("图例：" + MapPalette.Swatch(MapPalette.OceanDeep) + " 海洋　" + MapPalette.Swatch(MapPalette.Lake) + " 湖泊　" + MapPalette.Swatch(MapPalette.River) + " 河流　" + MapPalette.Swatch(MapPalette.Wetland) + " 湿地　" + MapPalette.Swatch(MapPalette.Forest) + " 森林　" + MapPalette.Swatch(MapPalette.Grassland) + " 草地　" + MapPalette.Swatch(MapPalette.Plain) + " 平原　" + MapPalette.Swatch(MapPalette.BeachLow) + " 沙滩　山地随高度 " + MapPalette.Swatch(MapPalette.MountainRockLow) + "→" + MapPalette.Swatch(MapPalette.MountainRockHigh) + "→" + MapPalette.Swatch(MapPalette.MountainSnow));
            GUILayout.Label("滑条点击选中后可用 ← / → 微调：单击一步、按住连续变化（半径 1 格，强度 0.001）。");
        }

        // 第二阶段书签页：在已生成的地形基础上做城市宏观空间布局规划（内容较长，分 3 个子页 + 整页可滚动）
        private void DrawTabCityPlan()
        {
            GUILayout.Label("<b>第二阶段 · 城市宏观空间布局规划</b>（不生成具体建筑与详细道路，只确定城市结构、功能分区、土地状态与开发潜力）");
            if (terrain == null)
            {
                GUILayout.Label("还没有生成地形。请先切到【第一阶段 · 程序化地形】并按 Seed 生成地形，再回到本页在已生成的地形基础上进行规划。");
                return;
            }
            GUILayout.Label("规划基础地形：Seed " + terrain.Seed + " · " + terrain.Width + "×" + terrain.Height + " 格（" + terrain.CellCount.ToString("N0") + " 格）。");
            if (genTask != null) DrawProgressBar(genProgress, "地形生成：" + genStage + "（完成后自动规划）");
            if ((plan == null || planDirty) && genTask == null && planTask == null) RequestPlan(); // 刚切到本页时自动开始后台规划
            if (planTask != null) DrawProgressBar(planProgress, "城市规划：" + planStage);
            // 子页签（第 1 / 2 / 3 页）
            GUILayout.BeginHorizontal();
            for (int i = 0; i < CitySubNames.Length; i++)
                if (GUILayout.Button((citySub == i ? "● " : "") + CitySubNames[i])) { citySub = i; panelScroll = Vector2.zero; }
            GUILayout.EndHorizontal();
            if (citySub == 0) DrawCitySubParams();
            else if (citySub == 1) DrawCitySubBounds();
            else DrawCitySubResult();
            // 通用操作按钮：任何子页都能重新生成规划 / 切换两种叠加显示
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(planTask != null ? "规划计算中…" : "生成规划（基于当前地形 / 参数）")) RequestPlan();
            if (GUILayout.Button(showPlan ? "规划叠加显示：开（点击关闭）" : "规划叠加显示：关（点击开启）"))
            {
                showPlan = !showPlan;
                if (terrain != null) view.SetPlan(showPlan ? plan : null);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(showCenters ? "中心 / 线性区域显示：开（点击关闭）" : "中心 / 线性区域显示：关（点击开启）"))
            {
                showCenters = !showCenters;
                if (view != null) view.SetCenterOverlay(showCenters);
            }
            GUILayout.EndHorizontal();
            if (planDirty && planTask == null) GUILayout.Label("地形已被编辑，当前规划基于编辑前的地形；点击上方 [生成规划] 可基于编辑后的地形重新生成。");
            if (planStatus.Length > 0) GUILayout.Label(planStatus);
        }

        // 第 1 页：用地比例 / 来源倾向 / 功能分区比例 / 待更新 / 城市形态
        private void DrawCitySubParams()
        {
            GUILayout.Label("<b>土地利用比例</b>（可建设陆地 = 草地 + 平原；决定其中多少变成城市用地）");
            SliderRow(SL_PlanUndev, "土地利用比例", ref planLandUse, 0f, 1f, 0.01f, "F2");
            GUILayout.Label("土地利用比例 = 城市用地（老城 / 商业 / 住宅 / 工业 / 公共设施）占可建设草地+平原的比例，范围 0 ~ 1（可调到 100%）；其余保留为未开发土地。当前设定 → 城市用地 " + (planLandUse * 100f).ToString("F0") + "% · 未开发 " + ((1f - planLandUse) * 100f).ToString("F0") + "%。默认 0.55（未开发 45%）；实际数值受成片可建设区域、小碎块和无种子孤立块限制，见第 3 页统计。");
            GUILayout.BeginHorizontal();
            GUILayout.Label("用地来源倾向", GUILayout.Width(96));
            if (GUILayout.Button((planParams.LandSourceBias == 0 ? "● " : "") + "均衡")) planParams.LandSourceBias = 0;
            if (GUILayout.Button((planParams.LandSourceBias == 1 ? "● " : "") + "偏平原")) planParams.LandSourceBias = 1;
            if (GUILayout.Button((planParams.LandSourceBias == -1 ? "● " : "") + "偏草地")) planParams.LandSourceBias = -1;
            GUILayout.EndHorizontal();
            GUILayout.Label("来源倾向：在同一土地利用比例下决定优先把平原还是草地变成城市——均衡=按适宜度自然分配；偏平原=更多平原被转化、草地保留更多；偏草地=反之。");
            GUILayout.Label("<b>功能分区比例</b>（已开发土地中五类功能用地占比，生成时自动归一化）");
            SliderRow(SL_PlanShareOld, "老城区占比", ref planParams.OldTownShare, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_PlanShareCom, "商业区占比", ref planParams.CommercialShare, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_PlanShareRes, "住宅区占比", ref planParams.ResidentialShare, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_PlanShareInd, "工业区占比", ref planParams.IndustrialShare, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_PlanSharePub, "公共设施占比", ref planParams.PublicShare, 0f, 1f, 0.01f, "F2");
            float pShSum = Mathf.Max(1e-5f, planParams.OldTownShare + planParams.CommercialShare + planParams.ResidentialShare + planParams.IndustrialShare + planParams.PublicShare);
            GUILayout.Label("五项之和 " + pShSum.ToString("F2") + " → 归一化后占已开发：老城 " + (planParams.OldTownShare / pShSum * 100f).ToString("F1") + "% · 商业 " + (planParams.CommercialShare / pShSum * 100f).ToString("F1") + "% · 住宅 " + (planParams.ResidentialShare / pShSum * 100f).ToString("F1") + "% · 工业 " + (planParams.IndustrialShare / pShSum * 100f).ToString("F1") + "% · 公共设施 " + (planParams.PublicShare / pShSum * 100f).ToString("F1") + "%");
            SliderRow(SL_PlanRenew, "老城待更新比例", ref planParams.RenewalShare, 0.10f, 0.70f, 0.01f, "F2");
            GUILayout.Label("老城待更新比例 = 老城区中标记为“待更新（旧改）”的格数占比（另有约 12% 老工业区默认标记）。用途：这些格在规划叠加图中显示为琥珀/暗色棋盘格（3 格方块），是后续城市更新 / 旧改玩法（拆除重建、提高容积率）的基础；其高度 / 容积率潜力按再开发目标提高（旧值×0.35 + 新建潜力×0.65），不改变功能分区面积。设为 0 则不再标记待更新。");
            GUILayout.Label("<b>城市形态</b>");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button((planParams.StructureChoice == -1 ? "● " : "") + "自动形态")) planParams.StructureChoice = -1;
            if (GUILayout.Button((planParams.StructureChoice == 0 ? "● " : "") + "单中心")) planParams.StructureChoice = 0;
            if (GUILayout.Button((planParams.StructureChoice == 1 ? "● " : "") + "多中心")) planParams.StructureChoice = 1;
            if (GUILayout.Button((planParams.StructureChoice == 2 ? "● " : "") + "线性")) planParams.StructureChoice = 2;
            GUILayout.EndHorizontal();
            GUILayout.Label("形态：单中心=一个老城核心+辐射圈层；多中心=主中心+2~4 个副中心（每个副中心周边有紧贴的商业核心与住宅片区）；线性=沿河 / 海岸走廊排开中心并成带状发展。修改参数后点下方 [生成规划] 生效。");
            GUILayout.Label("中心 / 线性区域显示：亮橙点 = 主中心（权重最大者 / 老城核心），青点 = 副中心（商业 / 住宅中心），白色同心环 = 中心影响范围。青色带状走廊（走廊带 + 白边 + 深蓝轴线）只在形态为“线性”时出现；单中心 / 多中心只显示同心环与中心点。与“规划叠加显示”可同时或分别开启。");
        }

        // 第 2 页：按功能类型单独设定单片区面积上下限（每类一行：下限 + 上限）
        private void DrawCitySubBounds()
        {
            GUILayout.Label("<b>单片区面积上下限（按功能类型单独设定）</b>：每个片区目标面积占其功能类型总面积的比例范围 0~1");
            for (int q = 0; q < 5; q++) { if (planParams.ZoneMinByType[q] < 0f) planParams.ZoneMinByType[q] = planParams.ZoneShareMin; if (planParams.ZoneMaxByType[q] < 0f) planParams.ZoneMaxByType[q] = planParams.ZoneShareMax; }
            ZoneBoundRow(0, "老城区", ref planParams.ZoneMinByType[0], ref planParams.ZoneMaxByType[0]);
            ZoneBoundRow(1, "商业区", ref planParams.ZoneMinByType[1], ref planParams.ZoneMaxByType[1]);
            ZoneBoundRow(2, "住宅区", ref planParams.ZoneMinByType[2], ref planParams.ZoneMaxByType[2]);
            ZoneBoundRow(3, "工业区", ref planParams.ZoneMinByType[3], ref planParams.ZoneMaxByType[3]);
            ZoneBoundRow(4, "公共设施", ref planParams.ZoneMinByType[4], ref planParams.ZoneMaxByType[4]);
            GUILayout.Label("滑条点击选中后可用 ← / → 微调（步长 0.01）；五类互不影响，改一类不会动其他四类。");
            GUILayout.Label("每类片区数量由上下限自动决定：片区数 ≥ ceil(1/上限)、≤ floor(1/下限)（例：上限 0.10 → 每类至少 10 块；下限 0.02 → 每类最多 50 块）。当前设定 → 每类片区数范围：老城 " + ZoneCountRange(planParams.ZoneMinByType[0], planParams.ZoneMaxByType[0]) + " · 商业 " + ZoneCountRange(planParams.ZoneMinByType[1], planParams.ZoneMaxByType[1]) + " · 住宅 " + ZoneCountRange(planParams.ZoneMinByType[2], planParams.ZoneMaxByType[2]) + " · 工业 " + ZoneCountRange(planParams.ZoneMinByType[3], planParams.ZoneMaxByType[3]) + " · 公共设施 " + ZoneCountRange(planParams.ZoneMinByType[4], planParams.ZoneMaxByType[4]) + "。");
            GUILayout.Label("各片区目标占比严格落在区间内（按种子权重 + 周边可建设土地容量自适应分配），实际占比受地形围堵时优先保证类型总面积；实际片区数与占比见第 3 页统计。修改上下限后点下方 [生成规划] 生效。");
        }

        // 第 3 页：规划结果统计与配色图例
        private void DrawCitySubResult()
        {
            if (planInfo.Length > 0) GUILayout.Label(planInfo);
            else if (planTask != null) GUILayout.Label("（规划计算中…）");
            else GUILayout.Label("（当前还没有规划结果，请点下方 [生成规划]）");
            GUILayout.Label(PlanLegendText());
        }

        // 第三阶段书签页：城市交通道路网络生成
        private void DrawTabRoad()
        {
            GUILayout.Label("<b>第三阶段 · 城市交通道路网络生成</b>（道路成本图 + A* 寻路 + 放射快速路（无环线）/ 网格型 / 带状型 / 有机型 四种骨架混合）");
            if (terrain == null)
            {
                GUILayout.Label("还没有生成地形。请先在【第一阶段·地形】生成地形，并在【第二阶段·规划】完成城市规划。");
                return;
            }
            string stName = plan == null ? "尚未生成城市规划" : ("城市规划：" + (plan.Structure == UrbanStructure.SingleCenter ? "单中心" : plan.Structure == UrbanStructure.MultiCenter ? "多中心" : "线性") + " · 片区 " + plan.Zones.Count + " 个");
            GUILayout.Label("基础：Seed " + terrain.Seed + " · " + terrain.Width + "×" + terrain.Height + " 格 · " + stName);
            if (genTask != null) DrawProgressBar(genProgress, "地形生成：" + genStage);
            if (planTask != null) DrawProgressBar(planProgress, "城市规划：" + planStage);
            if (plan == null || planTask != null || genTask != null)
            {
                GUILayout.Label("道路网络依赖地形与城市规划：请先等待/完成第二阶段规划，再回到本页生成道路网络。");
                return;
            }
            if (road == null && roadTask == null) RequestRoad();
            if (roadTask != null) DrawProgressBar(roadProgress, "道路网络：" + roadStage);
            GUILayout.Label("<b>一级 / 二级道路 · 密度参数</b>（不参与面积占比）");
            SliderRow(SL_RoadGrid, "二级网格间距(×unit)", ref roadParams.GridSpacing, 0.08f, 0.30f, 0.01f, "F2");
            CountRow(SL_RoadRadialCount, "放射主干道条数", ref roadParams.RadialCount, 2, 16);
            SliderRow(SL_RoadRing1, "放射起点半径(×unit)", ref roadParams.RingRadius1, 0.05f, 0.45f, 0.01f, "F2");
            SliderRow(SL_RoadRing2, "放射覆盖半径(×unit)", ref roadParams.RingRadius2, 0.10f, 0.55f, 0.01f, "F2");
            GUILayout.Label("带状型（一级 / 二级滨水走廊）沿河 / 海岸 / 湖泊生成，范围由水系岸线长度决定。");
            GUILayout.Label("<b>三级支路 · 面积占比 + 密度参数</b>（占比 = 占已开发城市用地（老城 / 住宅 / 商业 / 工业 / 公共设施）的面积比例，两项自动归一化；网格型片区与有机型片区互斥并铺满全部城市用地）");
            SliderRow(SL_RoadRatioGrid, "网格型支路片区占比", ref roadParams.GridRatio, 0f, 1f, 0.01f, "F2");
            SliderRow(SL_RoadRatioOrganic, "有机型街巷片区占比", ref roadParams.OrganicRatio, 0f, 1f, 0.01f, "F2");
            float srSum = roadParams.GridRatio + roadParams.OrganicRatio;
            if (srSum < 1e-4f) GUILayout.Label("两项之和为 0 → 按各 50% 归一化");
            else GUILayout.Label("两项之和 " + srSum.ToString("F2") + " → 归一化后面积占比：网格型支路片区 " + (roadParams.GridRatio * 100f / srSum).ToString("F0") + "% · 有机型街巷片区 " + (roadParams.OrganicRatio * 100f / srSum).ToString("F0") + "%（滑条点击选中后可用 ← / → 微调）");
            SliderRow(SL_RoadLocalSpacing, "三级网格支路间距(×unit)", ref roadParams.LocalGridSpacing, 0.008f, 0.06f, 0.002f, "F3");
            SliderRow(SL_RoadOrganic, "有机街巷密度", ref roadParams.OrganicDensity, 0.05f, 3.0f, 0.05f, "F2");
            GUILayout.Label("三级网格支路间距越小越密（默认 0.025×unit）；有机街巷密度只控制“有机片区内部”的道路疏密（间距与密度上限，越大越密），不影响有机型 / 网格型的面积占比——片区面积比例只由上方两项占比滑条决定。网格型片区与有机型片区互斥，两类三级道路不会重叠。桥梁成本 " + roadParams.BridgeCost.ToString("F1") + "/格。修改参数后点下方 [生成道路网络]。");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(roadTask != null ? "道路计算中…" : "生成道路网络（基于当前地形与规划）")) RequestRoad();
            if (GUILayout.Button(showRoads ? "道路叠加显示：开（点击关闭）" : "道路叠加显示：关（点击开启）"))
            {
                showRoads = !showRoads;
                RefreshRoadOverlay();
            }
            GUILayout.EndHorizontal();
            if (roadStatus.Length > 0) GUILayout.Label(roadStatus);
            if (roadInfo.Length > 0) GUILayout.Label(roadInfo);
            else if (roadTask != null) GUILayout.Label("（道路计算中…）");
            if (road != null && roadTask == null)
            {
                if (GUILayout.Button("生成第四阶段：街区提取与房地产地块")) RequestParcel();
                if (parcelInfo.Length > 0) GUILayout.Label(parcelInfo);
            }
            GUILayout.Label("骨架说明：带状型 = 沿河 / 海岸 / 湖泊的滨水走廊（范围由河流决定）；放射快速路 = 主中心向外的放射主干道（已取消全部环线 / 环路，只保留放射线；密度参数：条数、放射起点 / 覆盖半径）；二级网格型 = 新区 / 未开发用地的横纵主次干道（密度参数：网格间距，可跨河架桥并穿过老城 / 生态缓坡保持连续）；三级支路 = 把已开发城市用地按面积占比划为互斥的“网格型支路片区”（按支路间距生成密集正交小网格）和“有机型街巷片区”（历史肌理质量优化：少量历史中心种子 + 道路方向场 + 吸引力；一级骨架 → 提取道路围合街区、按面积 / 开发潜力只细分过大街区生成二级（跨街区连接两侧道路、不留断头）→ 按更小街区阈值补三级；路径 Chaikin 曲线平滑、密度上限 / 最小间距 / 分叉与长度约束，减少平行重复与直角阶梯；Road Graph 优化——重复 / 平行道路取消、分区道路密度上限压减、三级支路连贯封闭化（悬空端头延伸合并、孤立碎段删除）），两片区铺满全部城市用地、不再重叠。道路成本图综合地形坡度、水域（海洋 / 湖泊禁行、河流建桥）、用地类型、开发状态；道路不会进入海洋 / 湖泊 / 陡峭山地。");
            GUILayout.Label("<b>道路配色图例</b>：" + MapPalette.Swatch(new Color(0.878f, 0.322f, 0.322f)) + " 一级 高速/快速路 #E05252（自中心向外的放射快速路，加粗显示）　" + MapPalette.Swatch(new Color(0.941f, 0.643f, 0.227f)) + " 二级 主干道/次干道 #F0A43A　" + MapPalette.Swatch(new Color(0.835f, 0.851f, 0.871f)) + " 三级 街区支路 #D5D9DE　" + MapPalette.Swatch(new Color(0.26f, 0.62f, 0.90f)) + " 桥梁");
        }


        private void DestroyShowcase()
        {
            if (showcaseGO != null) { ownObjects.Remove(showcaseGO); Destroy(showcaseGO); showcaseGO = null; }
        }

        private void DestroyBuildingMesh()
        {
            if (buildingGO != null) { ownObjects.Remove(buildingGO); Destroy(buildingGO); buildingGO = null; }
        }

        private void RequestParcel()
        {
            if (terrain == null || plan == null || road == null) { parcelInfo = "需要先完成地形、城市规划与道路网络"; return; }
            parcelPlan = ParcelPlanner.Generate(terrain, plan, road, seed);
            buildingPlan = null; buildingInfo = ""; DestroyBuildingMesh();
            parcelInfo = BuildParcelSummary(parcelPlan);
        }

        private static string UseName(ParcelUse u)
        {
            switch (u)
            {
                case ParcelUse.Undeveloped: return "未开发";
                case ParcelUse.Residential: return "住宅";
                case ParcelUse.Commercial: return "商业";
                case ParcelUse.Office: return "办公";
                case ParcelUse.Industrial: return "工业";
                case ParcelUse.Public: return "公共";
                case ParcelUse.Green: return "绿地";
                case ParcelUse.Agricultural: return "农业";
            }
            return u.ToString();
        }

        private static string BuildParcelSummary(ParcelPlan pd)
        {
            return "第四阶段街区与地块：街区 " + pd.Blocks.Count.ToString("N0") + " 个（合法 " + pd.ValidBlocks + " / 过小 " + pd.SmallBlocks + " / 过大 " + pd.OversizedBlocks + " / 过窄 " + pd.NarrowBlocks + " / 陡坡湿地剔除 " + pd.TerrainExcludedBlocks + "）· 过大街区回灌次级道路 " + pd.OversizedSubdivided + " 个街区 / " + pd.SecondaryRoads.Count + " 条 · 地块 " + pd.Parcels.Count.ToString("N0") + " 块 · 总面积 " + (pd.TotalParcelAreaM2 / 10000f).ToString("F0") + " 公顷\n" +
                "用途：未开发 " + pd.UseCount[0] + " · 住宅 " + pd.UseCount[1] + " · 商业 " + pd.UseCount[2] + " · 办公 " + pd.UseCount[3] + " · 工业 " + pd.UseCount[4] + " · 公共 " + pd.UseCount[5] + " · 绿地 " + pd.UseCount[6] + " · 农业 " + pd.UseCount[7] + " · 未开发占比 " + (pd.UndevelopedRatio * 100f).ToString("F1") + "%（≥40%）\n" +
                "临街可达：可进入 " + pd.AccessibleParcels.ToString("N0") + " / 不可进入 " + pd.InaccessibleParcels.ToString("N0") + "（不可进入地块仅作未开发 / 绿地）· 平均地价 " + pd.AvgValuePerM2.ToString("F0") + " 元/㎡ · 土地总价 " + (pd.TotalLandValue / 100000000f).ToString("F1") + " 亿元";
        }

        private void RequestBuildings()
        {
            if (parcelPlan == null) RequestParcel();
            if (parcelPlan == null) return;
            buildingPlan = BuildingPlanner.Generate(terrain, plan, parcelPlan, seed, null, road);
            DestroyBuildingMesh();
            if (showBuildings) buildingGO = BuildingMeshFactory.Build(buildingPlan, terrain, null);
            if (buildingGO != null) ownObjects.Add(buildingGO);
            buildingInfo = BuildBuildingInfo(buildingPlan);
        }

        private static string BuildBuildingInfo(BuildingPlan bp)
        {
            float avgFloors = bp.AvgFloors; int small = bp.SmallBuildings;
            return "第五阶段建筑：生成 " + bp.Buildings.Count.ToString("N0") + " 栋（小型建筑 " + small + " · 无法开发地块 " + bp.UnbuildableParcelIds.Count + "）· 平均 " + avgFloors.ToString("F2") + " 层 · 总建筑面积 " + (bp.TotalFloorAreaM2 / 10000f).ToString("F1") + " 万㎡ · 建筑基底 " + (bp.TotalFootprintAreaM2 / 10000f).ToString("F1") + " 万㎡ · 容积率 / 限高违规 " + bp.Violations + " 栋\n" +
                "类别：普通住宅 " + bp.CountByCategory[0] + " · 多层住宅 " + bp.CountByCategory[1] + " · 高层住宅 " + bp.CountByCategory[2] + " · 商铺 " + bp.CountByCategory[3] + " · 商业综合体/购物中心 " + (bp.CountByCategory[4]) + " · 办公楼 " + bp.CountByCategory[5] + " · 写字楼 " + bp.CountByCategory[6] + " · 厂房 " + bp.CountByCategory[7] + " · 仓库 " + bp.CountByCategory[8] + " · 物流 " + bp.CountByCategory[9] + " · 学校 " + bp.CountByCategory[10] + " · 医院 " + bp.CountByCategory[11] + " · 政府 " + bp.CountByCategory[12] + " · 体育场馆 " + bp.CountByCategory[13];
        }

        private static string TemplateColorHex(BuildingTemplate t, int idx)
        {
            string hint = t.RegionStyleHint ?? "";
            if (hint.Contains("老城")) { string[] c = { "#B09A7F", "#9C8468", "#A68B6E", "#8E7A66" }; return c[idx % c.Length]; }
            if (hint.Contains("工业") || hint.Contains("物流")) { string[] c = { "#7E8A96", "#8B949E", "#6F7C88", "#98A0A8" }; return c[idx % c.Length]; }
            if (hint.Contains("商业") || hint.Contains("核心") || hint.Contains("商务")) { string[] c = { "#7C93A8", "#6E879D", "#8FA3B5", "#5F778C" }; return c[idx % c.Length]; }
            if (hint.Contains("公共") || hint.Contains("校园") || hint.Contains("医院") || hint.Contains("政府")) { string[] c = { "#B9B2A2", "#C4B9A4", "#A9B1B8", "#D0C3AD" }; return c[idx % c.Length]; }
            string[] d = { "#C9C4B8", "#D6CFC2", "#B9B6AE", "#AFAEA9" }; return d[idx % d.Length];
        }

        // 面板内用 GUI 画一个 2D 建筑立面预览（底色 / 层数 / 窗格 / 屋顶），展示模板或已生成建筑的样式
        private static void DrawStylePreview(Rect r, int floors, string colorHex, bool pitchedRoof, bool glass)
        {
            Color old = GUI.color;
            Color col; if (!ColorUtility.TryParseHtmlString(colorHex ?? "#C9B9A0", out col)) col = new Color(0.75f, 0.7f, 0.62f);
            Color bg = new Color(0.16f, 0.19f, 0.18f, 1f); GUI.color = bg; GUI.DrawTexture(r, Texture2D.whiteTexture);
            float roofH = r.height * (pitchedRoof ? 0.18f : 0.08f);
            float bodyBottom = r.yMax - r.height * 0.08f, bodyTop = r.y + roofH;
            float bw = r.width * 0.62f, bx = r.x + (r.width - bw) * 0.5f;
            GUI.color = col * 0.82f; GUI.DrawTexture(new Rect(bx - r.width * 0.04f, r.y + 1f, bw + r.width * 0.08f, roofH * 0.55f), Texture2D.whiteTexture); // 屋顶
            GUI.color = col; GUI.DrawTexture(new Rect(bx, bodyTop, bw, bodyBottom - bodyTop), Texture2D.whiteTexture); // 主体
            int fl = Mathf.Clamp(floors, 1, 12);
            float fh = (bodyBottom - bodyTop) / fl;
            Color win = glass ? new Color(0.55f, 0.72f, 0.82f, 0.9f) : new Color(0.16f, 0.20f, 0.24f, 0.85f);
            int cols = glass ? 4 : 3;
            for (int f = 0; f < fl; f++)
            {
                float yy = bodyTop + f * fh + fh * 0.28f;
                GUI.color = new Color(0, 0, 0, 0.18f); GUI.DrawTexture(new Rect(bx, bodyTop + (f + 1) * fh - 0.5f, bw, 1f), Texture2D.whiteTexture); // 楼层线
                GUI.color = win;
                for (int c2 = 0; c2 < cols; c2++)
                {
                    float ww = bw / (cols * 2f + 1f);
                    GUI.DrawTexture(new Rect(bx + ww * (1f + c2 * 2f), yy, ww, fh * 0.42f), Texture2D.whiteTexture);
                }
            }
            GUI.color = old;
        }

        private BuildingData MakeShowcaseBuilding(BuildingTemplate t, int templateIdx, int gridIndex, float baseXm, float baseYm)
        {
            int floors = Mathf.Clamp(Mathf.RoundToInt((t.MinFloors + t.MaxFloors) * 0.5f), 1, 14);
            float w = Mathf.Clamp(t.MaxWidth * 0.85f, 8f, 60f), d = Mathf.Clamp(t.MaxDepth * 0.85f, 8f, 45f);
            float cx = baseXm, cy = baseYm;
            var foot = new System.Collections.Generic.List<GeoPoint> { new GeoPoint(cx - w * 0.5f, cy - d * 0.5f), new GeoPoint(cx + w * 0.5f, cy - d * 0.5f), new GeoPoint(cx + w * 0.5f, cy + d * 0.5f), new GeoPoint(cx - w * 0.5f, cy + d * 0.5f) };
            var b = new BuildingData
            {
                Id = (long)(templateIdx + 1), ParcelId = 0, BlockId = 0, Category = t.Category, TemplateName = t.Name, RegionStyle = t.RegionStyleHint ?? "",
                Floors = floors, FloorHeight = t.FloorHeight, HeightM = floors * t.FloorHeight, FootprintWidthM = w, FootprintDepthM = d,
                FootprintAreaM2 = w * d, TotalFloorAreaM2 = w * d * floors, SetbackM = t.Setback, CoverageRatio = 0.4f, FarLimit = 2f, FarUsed = floors * w * d / Mathf.Max(1f, w * d * 2f),
                HeightLimitFloors = t.MaxFloors, RotationDeg = 0f, CenterX = cx, CenterY = cy, Footprint = foot,
                MaterialStyle = t.MaterialStyle, FacadeModule = t.FacadeModule, WindowModule = t.WindowModule, RoofModule = t.RoofModule,
                ColorHex = TemplateColorHex(t, templateIdx), IsAccessible = true, DevelopmentState = 0
            };
            return b;
        }

        private void BuildStyleShowcase()
        {
            DestroyShowcase();
            var templates = BuildingTemplateLibrary.CreateDefault();
            var plan = new BuildingPlan { Width = terrain.Width, Height = terrain.Height, Seed = seed };
            int cols = 4; float spacingM = 420f; // 42 个世界单位的展示间距
            float baseX = target.x * 10f, baseY = target.z * 10f;
            for (int i = 0; i < templates.Count; i++)
            {
                int col = i % cols, row = i / cols;
                float bx = baseX + (col - (cols - 1) * 0.5f) * spacingM;
                float by = baseY + (row - 1.5f) * spacingM;
                plan.Buildings.Add(MakeShowcaseBuilding(templates[i], i, i, bx, by));
            }
            plan.TotalFloorAreaM2 = 0; foreach (var b in plan.Buildings) plan.TotalFloorAreaM2 += b.TotalFloorAreaM2;
            showcaseGO = BuildingMeshFactory.Build(plan, terrain, null, 64, true);
            if (showcaseGO != null) { ownObjects.Add(showcaseGO); showcaseGO.SetActive(showcaseVisible); }
            showcasePlacedTemplates = templates;
        }

        private System.Collections.Generic.List<BuildingTemplate> showcasePlacedTemplates;

        private void DestroySidewalkMesh()
        {
            if (sidewalkGO != null) { ownObjects.Remove(sidewalkGO); Destroy(sidewalkGO); sidewalkGO = null; }
        }

        private void RequestSidewalk()
        {
            if (terrain == null || plan == null || road == null) { sidewalkInfo = "需要先完成地形、规划与第三阶段路网"; return; }
            if (sidewalkPlan == null) sidewalkPlan = SidewalkGenerator.Generate(terrain, plan, road, seed);
            DestroySidewalkMesh();
            if (showSidewalk) { sidewalkGO = SidewalkMeshGenerator.Build(sidewalkPlan, terrain, null); if (sidewalkGO != null) ownObjects.Add(sidewalkGO); }
            RefreshRoadOverlay();
            var sw = sidewalkPlan;
            sidewalkInfo = "人行道系统：段 " + sw.Segments.Count.ToString("N0") + " · 总长 " + (sw.TotalLengthM / 1000f).ToString("F1") + " km · 平均宽 " + sw.AvgSidewalkWidthM.ToString("F1") + "m · 交叉口 " + sw.Intersections.Count + "（斑马线 " + sw.CrosswalkCount + " 处 / 无障碍坡道自动生成）\n" +
                "设施：路灯 " + sw.PropCountByKind[0] + " · 树池 " + sw.PropCountByKind[1] + " · 垃圾桶 " + sw.PropCountByKind[2] + " · 长椅 " + sw.PropCountByKind[3] + " · 公交站牌 " + sw.PropCountByKind[4] + " · 人车混行街巷 " + sw.SharedStreetCount + " 段 · 滨水步道 " + sw.WaterfrontCount + " 段\n" +
                "铺装按等级 / 区域：主干道加宽 + 绿化带 + 自行车道 + 路灯；普通路标准人行道；老城窄石板 / 砖铺、狭窄街巷人车混行；滨河沿海为木栈道 / 滨水步道。";
        }

        private void RequestSkyline()
        {
            if (buildingPlan == null) RequestBuildings();
            if (buildingPlan == null) return;
            skylinePlan = SkylinePlan.Generate(buildingPlan, terrain.Width, terrain.Height, seed, 8, parcelPlan);
            float cx = terrain.Width * 5f, cy = terrain.Height * 5f;
            var dirs = new[] { 0f, 90f, 180f, 270f };
            float[] maxElev = new float[4];
            for (int i = 0; i < 4; i++)
            {
                var prof = skylinePlan.ComputeSkyline(cx, cy, dirs[i], 120f, 90, 12000f);
                maxElev[i] = prof.MaxElevationDeg;
            }
            skylinePlan.ClassifyLods(cam != null ? cam.transform.position.x * 10f : cx, cam != null ? cam.transform.position.z * 10f : cy);
            var lastProf = skylinePlan.ComputeSkyline(cx, cy, 180f, 120f, 90, 12000f);
            skylineInfo = "第六阶段·城市天际线：建筑高度场 " + skylinePlan.HeightField.Width + "×" + skylinePlan.HeightField.Height + " 格（每格 " + (skylinePlan.HeightField.BinSize * 10) + "m）· 活跃高度格 " + skylinePlan.ActiveBins + " · 建筑 " + skylinePlan.Buildings + " 栋 · 平均高度 " + skylinePlan.AvgHeightM.ToString("F1") + "m · 最高 " + skylinePlan.MaxHeightM.ToString("F1") + "m · 建设密度 " + (skylinePlan.BuiltDensity * 100f).ToString("F1") + "%\n" +
                "天际线剪影（中心向四个方向，视场 120°）：东 " + maxElev[0].ToString("F2") + "° · 北 " + maxElev[1].ToString("F2") + "° · 西 " + maxElev[2].ToString("F2") + "° · 南 " + maxElev[3].ToString("F2") + "°（下方为向南轮廓预览）\n" +
                "远景 LOD（按到镜头距离）：完整 " + skylinePlan.LodCounts[0] + " · 简化 " + skylinePlan.LodCounts[1] + " · 低面体块 " + skylinePlan.LodCounts[2] + " · 剪影代理 " + skylinePlan.LodCounts[3] + "；玩家新建 / 拆除建筑可调用 OnBuildingChanged 只更新对应高度格与区域天际线。";
            lastSkylineProfile = lastProf;
        }

        private SkylineProfile lastSkylineProfile;

        private static void DrawSkylinePreview(Rect r, SkylineProfile prof)
        {
            if (prof == null || prof.Bins <= 0) return;
            Color old = GUI.color;
            GUI.color = new Color(0.16f, 0.22f, 0.30f, 1f); GUI.DrawTexture(r, Texture2D.whiteTexture);
            float maxH = 1f; for (int i = 0; i < prof.Bins; i++) if (prof.ElevationDeg[i] > maxH) maxH = prof.ElevationDeg[i];
            GUI.color = new Color(0.42f, 0.58f, 0.72f, 0.95f);
            float bw = r.width / prof.Bins;
            for (int i = 0; i < prof.Bins; i++)
            {
                float hh = (r.height - 4f) * (prof.ElevationDeg[i] / maxH);
                if (hh > 0.5f) GUI.DrawTexture(new Rect(r.x + i * bw, r.yMax - 2f - hh, Mathf.Max(1f, bw - 0.5f), hh), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }

        private void DrawTabBuildingDetail()
        {
            GUILayout.Label("<b>第五阶段 · 程序化建筑生成详情</b>（模板库 / 地块定位 / 退界 / 容积率 / 风格 / 模块化组成）");
            if (terrain == null || plan == null || road == null)
            {
                GUILayout.Label("需要先完成地形、城市规划与第三阶段路网。");
                return;
            }
            if (parcelPlan == null)
            {
                GUILayout.Label("第五阶段依赖第四阶段街区 / 地块数据，请先在【第四阶段·地块】生成街区与地块。");
                if (GUILayout.Button("前往第四阶段·地块")) { stage = 3; panelScroll = Vector2.zero; }
                return;
            }
            GUILayout.BeginHorizontal();
            string[] subs = { "1 概览", "2 模板样式库", "3 已生成建筑样式", "4 场景样式展示" };
            for (int i = 0; i < subs.Length; i++) if (GUILayout.Button((buildingSub == i ? "● " : "") + subs[i])) { buildingSub = i; buildingScroll = Vector2.zero; }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("生成 / 重新生成第五阶段建筑（基于当前地块）")) RequestBuildings();
            if (buildingInfo.Length > 0) GUILayout.Label(buildingInfo);

            if (buildingSub == 0)
            {
                GUILayout.Label("<b>生成概览</b>");
                if (buildingPlan == null) GUILayout.Label("尚未生成建筑，点击上方按钮生成。");
                else
                {
                    GUILayout.Label("建筑总数 " + buildingPlan.Buildings.Count + " · 平均层数 " + buildingPlan.AvgFloors.ToString("F2") + " · 总建筑面积 " + (buildingPlan.TotalFloorAreaM2 / 10000f).ToString("F1") + " 万㎡ · 总基底面积 " + (buildingPlan.TotalFootprintAreaM2 / 10000f).ToString("F1") + " 万㎡ · 容积率/限高违规 " + buildingPlan.Violations + " 栋 · 无法开发地块 " + buildingPlan.UnbuildableParcelIds.Count + ".");
                    GUILayout.Label("模板数量 " + BuildingTemplateLibrary.CreateDefault().Count + " 个；模板库 ScriptableObject 资产：菜单 RealEstateDev → Building Template Library。");
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("导出建筑 JSON")) { string p = Application.persistentDataPath + "/building_plan.json"; buildingPlan.SaveJson(p); Debug.Log("建筑 JSON 导出：" + p); }
                    if (GUILayout.Button("保存建筑二进制存档")) { string p = Application.persistentDataPath + "/building_plan.bin"; buildingPlan.Save(p); Debug.Log("建筑存档：" + p); }
                    GUILayout.EndHorizontal();
                    GUILayout.Label("导出路径：Application.persistentDataPath（building_plan.json / building_plan.bin）");
                    if (GUILayout.Button(showBuildings ? "场景全图建筑模型显示：开（点击关闭）" : "场景全图建筑模型显示：关（点击开启）"))
                    {
                        showBuildings = !showBuildings; DestroyBuildingMesh();
                        if (showBuildings) { buildingGO = BuildingMeshFactory.Build(buildingPlan, terrain, null); if (buildingGO != null) ownObjects.Add(buildingGO); }
                    }
                }
                GUILayout.Label("<b>道路人行道系统（独立 Sidewalk 模块，沿 Road Graph 生成）</b>");
                if (GUILayout.Button("生成 / 重新生成人行道（地面 + 路缘石 + 交叉口斑马线 / 坡道 + 设施）")) RequestSidewalk();
                if (sidewalkPlan != null)
                {
                    if (GUILayout.Button(showSidewalk ? "人行道 Mesh 显示：开（点击关闭）" : "人行道 Mesh 显示：关（点击开启）"))
                    {
                        showSidewalk = !showSidewalk; DestroySidewalkMesh();
                        if (showSidewalk) { sidewalkGO = SidewalkMeshGenerator.Build(sidewalkPlan, terrain, null); if (sidewalkGO != null) ownObjects.Add(sidewalkGO); }
                        RefreshRoadOverlay();
                    }
                    if (GUILayout.Button("导出人行道 JSON")) { string spath = Application.persistentDataPath + "/sidewalk_plan.json"; sidewalkPlan.SaveJson(spath); Debug.Log("人行道 JSON 导出：" + spath); }
                    if (sidewalkInfo.Length > 0) GUILayout.Label(sidewalkInfo);
                    GUILayout.Label("局部更新：修改某段道路后调用 SidewalkGenerator.RebuildRegion(plan, roads, cityPlan, terrain, cx, cy, 半径米) 只重建该区域的人行道 / 交叉口 / 设施。");
                }
                GUILayout.Label("<b>第六阶段 · 城市天际线与高度场</b>");
                if (buildingPlan != null && GUILayout.Button("分析建筑高度场 + 四向天际线剪影 + LOD 分级")) RequestSkyline();
                if (skylinePlan != null)
                {
                    if (skylineInfo.Length > 0) GUILayout.Label(skylineInfo);
                    Rect sr = GUILayoutUtility.GetRect(10f, 92f, GUILayout.ExpandWidth(true));
                    DrawSkylinePreview(sr, lastSkylineProfile);
                    GUILayout.Label("天际线剪影预览：横轴为视线方向水平角（-60°~+60°），纵轴为可见建筑最高仰角；遮挡由分箱最大仰角自然处理。");
                }
            }
            else if (buildingSub == 1)
            {
                GUILayout.Label("<b>建筑模板样式库</b>（每种模板一块样式预览：颜色 / 层数 / 窗格 / 屋顶形状）");
                buildingScroll = GUILayout.BeginScrollView(buildingScroll, GUILayout.Height(360f));
                var templates = BuildingTemplateLibrary.CreateDefault();
                for (int i = 0; i < templates.Count; i++)
                {
                    var t = templates[i];
                    GUILayout.BeginHorizontal();
                    Rect rr = GUILayoutUtility.GetRect(84f, 84f, GUILayout.Width(84f), GUILayout.Height(84f));
                    bool glass = t.WindowModule != null && (t.WindowModule.Contains("幕墙") || t.WindowModule.Contains("玻璃"));
                    bool pitched = t.RoofModule != null && (t.RoofModule.Contains("坡") || t.RoofModule.Contains("穹顶"));
                    DrawStylePreview(rr, t.Category == BuildingCategory.OfficeTower ? 12 : Mathf.Clamp(t.MaxFloors, 2, 8), TemplateColorHex(t, i), pitched, glass);
                    GUILayout.BeginVertical();
                    GUILayout.Label("<b>" + t.Name + "</b> · " + t.Category + " · 用途 " + t.Use + " · " + t.MinFloors + "~" + t.MaxFloors + " 层 · 层高 " + t.FloorHeight.ToString("F1") + "m");
                    GUILayout.Label("宽 " + t.MinWidth.ToString("F0") + "~" + t.MaxWidth.ToString("F0") + "m · 进深 " + t.MinDepth.ToString("F0") + "~" + t.MaxDepth.ToString("F0") + "m · 退界 " + t.Setback.ToString("F1") + "m · 最大密度 " + (t.MaxDensity * 100f).ToString("F0") + "%");
                    GUILayout.Label("材质：" + t.MaterialStyle + " · 外墙：" + t.FacadeModule + " · 窗：" + t.WindowModule + " · 屋顶：" + t.RoofModule);
                    GUILayout.Label("风格建议：" + t.RegionStyleHint + " · 预览色 " + TemplateColorHex(t, i));
                    GUILayout.EndVertical();
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4f);
                }
                GUILayout.EndScrollView();
            }
            else if (buildingSub == 2)
            {
                GUILayout.Label("<b>已生成建筑样式统计</b>（按模板聚合）");
                if (buildingPlan == null || buildingPlan.Buildings.Count == 0) GUILayout.Label("尚未生成建筑。");
                else
                {
                    var templates = BuildingTemplateLibrary.CreateDefault();
                    buildingScroll = GUILayout.BeginScrollView(buildingScroll, GUILayout.Height(360f));
                    for (int ti = 0; ti < templates.Count; ti++)
                    {
                        var t = templates[ti]; int cnt = 0, sumFl = 0; double sumArea = 0; string sampleColor = null;
                        for (int k = 0; k < buildingPlan.Buildings.Count; k++)
                        {
                            var b = buildingPlan.Buildings[k]; if (b.TemplateName != t.Name) continue;
                            cnt++; sumFl += b.Floors; sumArea += b.TotalFloorAreaM2; if (sampleColor == null) sampleColor = b.ColorHex;
                        }
                        if (cnt == 0) continue;
                        GUILayout.BeginHorizontal();
                        Rect rr = GUILayoutUtility.GetRect(84f, 84f, GUILayout.Width(84f), GUILayout.Height(84f));
                        bool glass = t.WindowModule != null && (t.WindowModule.Contains("幕墙") || t.WindowModule.Contains("玻璃"));
                        bool pitched = t.RoofModule != null && (t.RoofModule.Contains("坡") || t.RoofModule.Contains("穹顶"));
                        DrawStylePreview(rr, Mathf.Clamp(Mathf.RoundToInt((float)sumFl / cnt), 1, 12), sampleColor ?? TemplateColorHex(t, ti), pitched, glass);
                        GUILayout.BeginVertical();
                        GUILayout.Label("<b>" + t.Name + "</b>：已建 " + cnt + " 栋 · 平均 " + ((float)sumFl / cnt).ToString("F2") + " 层 · 总建筑面积 " + (sumArea / 10000f).ToString("F1") + " 万㎡");
                        GUILayout.Label("样本颜色 " + (sampleColor ?? "-") + " · 材质 " + t.MaterialStyle + " · 屋顶 " + t.RoofModule);
                        GUILayout.EndVertical();
                        GUILayout.EndHorizontal();
                        GUILayout.Space(3f);
                    }
                    GUILayout.Label("<b>已生成建筑样本（前 120 栋）</b>");
                    for (int k = 0; k < buildingPlan.Buildings.Count && k < 120; k++)
                    {
                        var b = buildingPlan.Buildings[k];
                        GUILayout.Label("Id " + b.Id + " · 地块 " + b.ParcelId + " · " + b.TemplateName + " · " + b.RegionStyle + " · " + b.Floors + " 层 × " + b.FloorHeight.ToString("F1") + "m = " + b.HeightM.ToString("F1") + "m · 占地 " + b.FootprintWidthM.ToString("F1") + "×" + b.FootprintDepthM.ToString("F1") + "m · FAR " + b.FarUsed.ToString("F2") + " · 退界 " + b.SetbackM.ToString("F1") + "m · 模块 " + b.Modules.Count + " · 色 " + b.ColorHex);
                    }
                    GUILayout.EndScrollView();
                }
            }
            else
            {
                GUILayout.Label("<b>场景建筑样式展示板</b>：在当前镜头目标附近，按 4×4 排布为每个建筑模板放置一栋样式样楼（合并 Mesh），用于直接观察各模板体型 / 高度 / 颜色 / 屋顶差异。");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("生成 / 重新生成样式展示板（16 种模板）")) BuildStyleShowcase();
                if (GUILayout.Button(showcaseVisible ? "展示板显示：开（点击关闭）" : "展示板显示：关（点击开启）"))
                {
                    showcaseVisible = !showcaseVisible;
                    if (showcaseGO != null) showcaseGO.SetActive(showcaseVisible);
                }
                if (GUILayout.Button("清除展示板")) DestroyShowcase();
                GUILayout.EndHorizontal();
                if (showcaseGO == null) GUILayout.Label("尚未生成展示板。");
                else GUILayout.Label("展示板已生成：每种模板一栋，共 16 栋；位置在当前镜头目标附近（可直接旋转 / 平移镜头查看）。");
                GUILayout.Label("说明：展示板样楼层数取模板最小 / 最大层数的中值（上限 14 层），宽度 / 进深取模板范围 85%，颜色按模板风格配色；与真实地块生成使用同一套 BuildingMeshFactory 合并 Mesh 渲染。");
            }
        }

        private void DrawTabParcelDetail()
        {
            GUILayout.Label("<b>第四阶段 · 街区提取与房地产地块详情</b>（道路边界 → 街区多边形 → 合法性 / 尺度检查 → 地块细分 → 用途 → 价值）");
            if (terrain == null || plan == null || road == null)
            {
                GUILayout.Label("需要先在【第一阶段·地形】【第二阶段·规划】【第三阶段·路网】完成对应步骤。");
                return;
            }
            if (parcelPlan == null)
            {
                GUILayout.Label("当前还没有街区 / 地块结果。");
                if (GUILayout.Button("生成第四阶段：街区提取与房地产地块")) RequestParcel();
                return;
            }
            GUILayout.BeginHorizontal();
            string[] subs = { "1 概览", "2 用途与价值", "3 街区列表", "4 地块列表" };
            for (int i = 0; i < subs.Length; i++) if (GUILayout.Button((parcelSub == i ? "● " : "") + subs[i])) { parcelSub = i; parcelScroll = Vector2.zero; }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("重新生成第四阶段街区与地块（基于当前路网）")) RequestParcel();
            if (parcelInfo.Length > 0) GUILayout.Label(parcelInfo);
            if (parcelSub == 0)
            {
                GUILayout.Label("<b>街区 / 地块概览</b>");
                GUILayout.Label("街区总数 " + parcelPlan.Blocks.Count + " · 合法 " + parcelPlan.ValidBlocks + " · 重复顶点 / 自相交 / 过小 / 过大 / 过窄 / 陡坡湿地剔除 见上；过大街区已回灌次级道路 " + parcelPlan.OversizedSubdivided + " 个街区（" + parcelPlan.SecondaryRoads.Count + " 条切割线）。");
                GUILayout.Label("地块总数 " + parcelPlan.Parcels.Count + " · 可临街进入 " + parcelPlan.AccessibleParcels + " · 不可进入 " + parcelPlan.InaccessibleParcels + " · 未开发占比 " + (parcelPlan.UndevelopedRatio * 100f).ToString("F1") + "% · 平均地价 " + parcelPlan.AvgValuePerM2.ToString("F0") + " 元/㎡ · 土地总价 " + (parcelPlan.TotalLandValue / 100000000f).ToString("F1") + " 亿元。");
                GUILayout.Label("地块数据：稳定 Id（种子+街区+序号）、边界多边形（米）、面积 / 临街长度 / 出入口 / 道路等级 / 坡度 / 容积率 / 限高 / 四因子评分 / 价值 / 用途 / 所属企业 / 开发状态。");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("导出地块 JSON")) { string p = Application.persistentDataPath + "/parcel_plan.json"; parcelPlan.SaveJson(p); GUILayout.Label(""); Debug.Log("地块 JSON 导出：" + p); }
                if (GUILayout.Button("保存地块二进制存档")) { string p = Application.persistentDataPath + "/parcel_plan.bin"; parcelPlan.Save(p); Debug.Log("地块存档：" + p); }
                GUILayout.EndHorizontal();
                GUILayout.Label("导出路径：Application.persistentDataPath（parcel_plan.json / parcel_plan.bin）");
                GUILayout.Label("<b>第五阶段 · 程序化建筑生成</b>");
                if (GUILayout.Button("生成第五阶段：建筑（模板 / 退界 / 容积率 / 风格 / 模块化 Mesh）")) RequestBuildings();
                if (buildingPlan != null)
                {
                    if (GUILayout.Button(showBuildings ? "建筑模型显示：开（点击关闭）" : "建筑模型显示：关（点击开启）"))
                    {
                        showBuildings = !showBuildings;
                        DestroyBuildingMesh();
                        if (showBuildings) { buildingGO = BuildingMeshFactory.Build(buildingPlan, terrain, null); if (buildingGO != null) ownObjects.Add(buildingGO); }
                    }
                    if (GUILayout.Button("导出建筑 JSON")) { string p = Application.persistentDataPath + "/building_plan.json"; buildingPlan.SaveJson(p); Debug.Log("建筑 JSON 导出：" + p); }
                    if (GUILayout.Button("保存建筑二进制存档")) { string p = Application.persistentDataPath + "/building_plan.bin"; buildingPlan.Save(p); Debug.Log("建筑存档：" + p); }
                    if (buildingInfo.Length > 0) GUILayout.Label(buildingInfo);
                }
            }
            else if (parcelSub == 1)
            {
                GUILayout.Label("<b>用途分布与价值（按用途统计）</b>");
                var cnt = new int[8]; var area = new float[8]; var valSum = new double[8]; var valArea = new double[8]; var acc = new int[8];
                for (int i = 0; i < parcelPlan.Parcels.Count; i++) { var q = parcelPlan.Parcels[i]; int u = (int)q.Use; cnt[u]++; area[u] += q.AreaM2; valSum[u] += q.TotalValue; valArea[u] += q.AreaM2; if (q.Accessible) acc[u]++; }
                for (int u = 0; u < 8; u++)
                {
                    if (cnt[u] == 0) continue;
                    GUILayout.Label(UseName((ParcelUse)u) + "：地块 " + cnt[u] + " 块 · 面积 " + (area[u] / 10000f).ToString("F1") + " 公顷 · 可临街 " + acc[u] + " · 平均地价 " + (valArea[u] > 0 ? (valSum[u] / valArea[u]).ToString("F0") : "0") + " 元/㎡ · 总价 " + (valSum[u] / 100000000f).ToString("F2") + " 亿元");
                }
                GUILayout.Label("未开发占比 " + (parcelPlan.UndevelopedRatio * 100f).ToString("F1") + "%（要求 ≥ 40%）· 不可进入地块仅作未开发 / 绿地。");
            }
            else if (parcelSub == 2)
            {
                GUILayout.Label("<b>街区列表（前 200 个）</b>");
                parcelScroll = GUILayout.BeginScrollView(parcelScroll, GUILayout.Height(300f));
                int shown = 0;
                for (int i = 0; i < parcelPlan.Blocks.Count && shown < 200; i++)
                {
                    var b = parcelPlan.Blocks[i]; shown++;
                    GUILayout.Label("#" + b.Id + " · " + (b.Valid ? "合法" : ("无效:" + b.InvalidReason)) + " · 区域 " + b.RegionUse + " · " + (b.AreaM2 / 10000f).ToString("F2") + " 公顷 · 周长 " + b.PerimeterM2.ToString("F0") + "m · 长宽比 " + b.Aspect.ToString("F1") + " · 顶点 " + b.VertexCount + " · 地块 " + b.ParcelCount + " · 邻接 " + b.Neighbors.Count + " · 坡度 " + b.Slope.ToString("F2"));
                }
                GUILayout.EndScrollView();
            }
            else
            {
                GUILayout.BeginHorizontal();
                string[] fnames = { "全部", "未开发", "住宅", "商业", "办公", "工业", "公共", "绿地", "农业" };
                for (int i = 0; i < fnames.Length; i++) if (GUILayout.Button((parcelFilter == i - 1 ? "● " : "") + fnames[i])) { parcelFilter = i - 1; parcelScroll = Vector2.zero; }
                GUILayout.EndHorizontal();
                parcelScroll = GUILayout.BeginScrollView(parcelScroll, GUILayout.Height(300f));
                int shown = 0;
                for (int i = 0; i < parcelPlan.Parcels.Count && shown < 200; i++)
                {
                    var q = parcelPlan.Parcels[i];
                    if (parcelFilter >= 0 && (int)q.Use != parcelFilter) continue;
                    shown++;
                    GUILayout.Label("Id " + q.Id + " · 街区 " + q.BlockId + " · " + UseName(q.Use) + " · " + q.AreaM2.ToString("F0") + "㎡ · 临街 " + q.FrontageM.ToString("F0") + "m" + (q.Accessible ? "可达" : "不可达") + " · 道路 " + q.AccessRoad + " · 坡度 " + q.Slope.ToString("F2") + " · FAR " + q.Far.ToString("F2") + " · 限高 " + q.HeightLimit + " 层 · 评分 " + q.ValueScore.ToString("F1") + " · 单价 " + q.ValuePerM2.ToString("F0") + " 元/㎡ · 总价 " + q.TotalValue.ToString("F0") + " · 企业 " + q.OwnerId + " · 状态 " + q.DevelopmentState + " · 顶点 " + q.Boundary.Count);
                }
                GUILayout.EndScrollView();
            }
        }

        // 进度条（地形生成 / 城市规划 / 道路网络后台任务共用）
        private void DrawProgressBar(float f, string label)
        {
            f = Mathf.Clamp01(f);
            GUILayout.Label(label + "  " + Mathf.RoundToInt(f * 100f) + "%");
            Rect r = GUILayoutUtility.GetRect(10f, 18f, GUILayout.ExpandWidth(true));
            GUI.Box(r, "");
            float wpx = Mathf.Max(0f, (r.width - 4f) * f);
            if (wpx > 0.5f)
            {
                Color old = GUI.color;
                GUI.color = new Color(0.30f, 0.72f, 0.42f, 0.95f);
                GUI.DrawTexture(new Rect(r.x + 2f, r.y + 2f, wpx, r.height - 4f), Texture2D.whiteTexture);
                GUI.color = old;
            }
        }

        // 规划用地 / 自然地貌配色图例（色块颜色取自 MapPalette，与地形渲染一致，并带实际占比）
        private string PlanLegendText()
        {
            if (plan == null) return "";
            System.Func<Color, string> sw = MapPalette.Swatch;
            float bc = Mathf.Max(1, plan.BuildableCells);
            float total = Mathf.Max(1, plan.CellCount);
            int oldN = Mathf.Max(1, plan.UseCells[(int)LandUse.OldTown]);
            int known = plan.LegacyCells[1] + plan.LegacyCells[2] + plan.LegacyCells[3] + plan.LegacyCells[4];
            int lnormal = Mathf.Max(0, plan.UseCells[(int)LandUse.OldTown] - known);
            System.Func<LandUse, string> pct = (lu) => (plan.UseCells[(int)lu] * 100f / bc).ToString("F1") + "%";
            return
                "<b>规划用地配色</b>（占比 = 占可建设陆地 " + bc.ToString("N0") + " 格）：\n" +
                sw(MapPalette.OldTownNormal) + " 老城区 " + pct(LandUse.OldTown) + "（" +
                    sw(MapPalette.OldResidential) + "老旧住宅 " + (plan.LegacyCells[1] * 100f / oldN).ToString("F1") + "% " +
                    sw(MapPalette.OldCommercial) + "低效商业 " + (plan.LegacyCells[3] * 100f / oldN).ToString("F1") + "% " +
                    sw(MapPalette.OldIndustrial) + "旧工业 " + (plan.LegacyCells[2] * 100f / oldN).ToString("F1") + "% " +
                    sw(MapPalette.OldAbandoned) + "废弃 " + (plan.LegacyCells[4] * 100f / oldN).ToString("F1") + "% " +
                    sw(MapPalette.OldTownNormal) + "正常 " + (lnormal * 100f / oldN).ToString("F1") + "%）\n" +
                sw(MapPalette.Commercial) + " 商业 " + pct(LandUse.Commercial) + "　" + sw(MapPalette.Residential) + " 住宅 " + pct(LandUse.Residential) + "　" + sw(MapPalette.Industrial) + " 工业 " + pct(LandUse.Industrial) + "　" + sw(MapPalette.Public) + " 公共设施 " + pct(LandUse.Public) + "\n" +
                sw(MapPalette.RenewalAmber) + "/" + sw(MapPalette.RenewalDark) + " 待更新 " + (plan.RenewalCells * 100f / bc).ToString("F1") + "%（所属用地上叠加琥珀/暗色棋盘格）　" + sw(MapPalette.Undeveloped) + " 未开发土地 " + (plan.UndevelopedCells * 100f / bc).ToString("F1") + "%　" + sw(MapPalette.Ecological) + " 生态保护区 " + (plan.EcologicalCells * 100f / total).ToString("F1") + "%（占全图）\n" +
                "<b>自然底色</b>：" + sw(MapPalette.OceanDeep) + " 海洋　" + sw(MapPalette.Lake) + " 湖泊　" + sw(MapPalette.River) + " 河流　" + sw(MapPalette.Wetland) + " 湿地　" + sw(MapPalette.Forest) + " 森林　" + sw(MapPalette.Grassland) + " 草地　" + sw(MapPalette.Plain) + " 平原　" + sw(MapPalette.BeachLow) + " 沙滩　山地随高度 " + sw(MapPalette.MountainRockLow) + "→" + sw(MapPalette.MountainRockHigh) + "→" + sw(MapPalette.MountainSnow) + "\n" +
                "说明：同一规划用地内高度潜力越高越亮；未开发土地 = 自然底色略去饱和；生态保护区 = 自然底色叠深绿；关闭“规划叠加显示”后地图回到纯自然地貌底色。";
        }
    }
}
