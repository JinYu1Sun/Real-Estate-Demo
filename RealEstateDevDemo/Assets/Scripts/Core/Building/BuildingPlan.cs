using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RealEstateDemo.Core
{
    public enum BuildingCategory : byte { ResidentialLow = 0, ResidentialMid = 1, ResidentialHigh = 2, Shop = 3, Mall = 4, Office = 5, OfficeTower = 6, Factory = 7, Warehouse = 8, Logistics = 9, School = 10, Hospital = 11, Government = 12, Stadium = 13, SmallBuilding = 14 }

    // 建筑模板（ScriptableObject 建筑模板库的 Core 镜像；字段与 Unity BuildingTemplateAsset 对应）
    public class BuildingTemplate
    {
        public string Name;
        public BuildingCategory Category;
        public ParcelUse Use;
        public int MinFloors, MaxFloors;
        public float FloorHeight;
        public float MinWidth, MaxWidth, MinDepth, MaxDepth;
        public float Setback;      // 退界距离（米）
        public float MaxDensity;   // 最大建筑密度（占地 / 地块面积）
        public string MaterialStyle; // 材质配置
        public string FacadeModule;  // 外墙模块
        public string WindowModule;  // 窗户模块
        public string RoofModule;    // 屋顶模块
        public string RegionStyleHint; // 适用区域风格建议
    }

    public class BuildingModuleData
    {
        public string Kind;      // Foundation / BaseFloor / StandardFloor / Facade / Window / Balcony / Roof / Equipment / Canopy / LoadingDock
        public int Count;        // 模块数量（楼层 / 重复段）
        public string ModuleName;
    }

    public class BuildingData
    {
        public long Id;          // 稳定编号：种子 + 地块 Id + 序号
        public long ParcelId;
        public int BlockId;
        public BuildingCategory Category;
        public string TemplateName;
        public string RegionStyle;
        public int Floors;
        public float FloorHeight, HeightM;
        public float FootprintWidthM, FootprintDepthM; // 建筑基础宽 / 进深（米）
        public float FootprintAreaM2, TotalFloorAreaM2;
        public float SetbackM, CoverageRatio, FarLimit, FarUsed, HeightLimitFloors;
        public float RotationDeg;   // 建筑朝向（度；与临街最长边对齐）
        public float CenterX, CenterY; // 建筑中心（米；1 格 = 10m）
        public List<GeoPoint> Footprint = new List<GeoPoint>(); // 建筑占地矩形（米）
        public string MaterialStyle, FacadeModule, WindowModule, RoofModule, ColorHex;
        public bool IsSmallBuilding, IsAccessible;
        public List<BuildingModuleData> Modules = new List<BuildingModuleData>();
        public byte DevelopmentState; // 0 未建 / 1 已建 / 2 待更新
        public int OwnerId = -1;
    }

    public class BuildingPlan
    {
        public int Width, Height, Seed;
        public List<BuildingData> Buildings = new List<BuildingData>();
        public List<long> UnbuildableParcelIds = new List<long>();
        public int[] CountByCategory = new int[15];
        public float TotalFloorAreaM2, TotalFootprintAreaM2;
        public float AvgFloors;
        public int SmallBuildings, Violations;
        public static readonly BuildingCategory[] AllCategories = (BuildingCategory[])Enum.GetValues(typeof(BuildingCategory));

        private const int BldMagic = 0x424C4447; // BLDG
        public void Save(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(BldMagic); bw.Write(Width); bw.Write(Height); bw.Write(Seed);
                bw.Write(TotalFloorAreaM2); bw.Write(TotalFootprintAreaM2); bw.Write(AvgFloors); bw.Write(SmallBuildings); bw.Write(Violations);
                for (int k = 0; k < 15; k++) bw.Write(CountByCategory[k]);
                bw.Write(UnbuildableParcelIds.Count); for (int i = 0; i < UnbuildableParcelIds.Count; i++) bw.Write(UnbuildableParcelIds[i]);
                bw.Write(Buildings.Count);
                for (int i = 0; i < Buildings.Count; i++)
                {
                    var b = Buildings[i];
                    bw.Write(b.Id); bw.Write(b.ParcelId); bw.Write(b.BlockId); bw.Write((byte)b.Category); bw.Write(b.TemplateName ?? ""); bw.Write(b.RegionStyle ?? "");
                    bw.Write(b.Floors); bw.Write(b.FloorHeight); bw.Write(b.HeightM); bw.Write(b.FootprintWidthM); bw.Write(b.FootprintDepthM);
                    bw.Write(b.FootprintAreaM2); bw.Write(b.TotalFloorAreaM2); bw.Write(b.SetbackM); bw.Write(b.CoverageRatio); bw.Write(b.FarLimit); bw.Write(b.FarUsed); bw.Write(b.HeightLimitFloors);
                    bw.Write(b.RotationDeg); bw.Write(b.CenterX); bw.Write(b.CenterY); bw.Write(b.MaterialStyle ?? ""); bw.Write(b.FacadeModule ?? ""); bw.Write(b.WindowModule ?? ""); bw.Write(b.RoofModule ?? ""); bw.Write(b.ColorHex ?? "");
                    bw.Write(b.IsSmallBuilding); bw.Write(b.IsAccessible); bw.Write(b.DevelopmentState); bw.Write(b.OwnerId);
                    bw.Write(b.Footprint.Count); for (int q = 0; q < b.Footprint.Count; q++) { bw.Write(b.Footprint[q].X); bw.Write(b.Footprint[q].Y); }
                    bw.Write(b.Modules.Count); for (int q = 0; q < b.Modules.Count; q++) { bw.Write(b.Modules[q].Kind ?? ""); bw.Write(b.Modules[q].Count); bw.Write(b.Modules[q].ModuleName ?? ""); }
                }
            }
        }
        public static BuildingPlan Load(string path)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (var br = new BinaryReader(fs))
            {
                if (br.ReadInt32() != BldMagic) throw new InvalidDataException("不是有效的建筑计划存档");
                var r = new BuildingPlan();
                r.Width = br.ReadInt32(); r.Height = br.ReadInt32(); r.Seed = br.ReadInt32();
                r.TotalFloorAreaM2 = br.ReadSingle(); r.TotalFootprintAreaM2 = br.ReadSingle(); r.AvgFloors = br.ReadSingle(); r.SmallBuildings = br.ReadInt32(); r.Violations = br.ReadInt32();
                for (int k = 0; k < 15; k++) r.CountByCategory[k] = br.ReadInt32();
                int nu = br.ReadInt32(); for (int i = 0; i < nu; i++) r.UnbuildableParcelIds.Add(br.ReadInt64());
                int n = br.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    var b = new BuildingData();
                    b.Id = br.ReadInt64(); b.ParcelId = br.ReadInt64(); b.BlockId = br.ReadInt32(); b.Category = (BuildingCategory)br.ReadByte(); b.TemplateName = br.ReadString(); b.RegionStyle = br.ReadString();
                    b.Floors = br.ReadInt32(); b.FloorHeight = br.ReadSingle(); b.HeightM = br.ReadSingle(); b.FootprintWidthM = br.ReadSingle(); b.FootprintDepthM = br.ReadSingle();
                    b.FootprintAreaM2 = br.ReadSingle(); b.TotalFloorAreaM2 = br.ReadSingle(); b.SetbackM = br.ReadSingle(); b.CoverageRatio = br.ReadSingle(); b.FarLimit = br.ReadSingle(); b.FarUsed = br.ReadSingle(); b.HeightLimitFloors = br.ReadSingle();
                    b.RotationDeg = br.ReadSingle(); b.CenterX = br.ReadSingle(); b.CenterY = br.ReadSingle(); b.MaterialStyle = br.ReadString(); b.FacadeModule = br.ReadString(); b.WindowModule = br.ReadString(); b.RoofModule = br.ReadString(); b.ColorHex = br.ReadString();
                    b.IsSmallBuilding = br.ReadBoolean(); b.IsAccessible = br.ReadBoolean(); b.DevelopmentState = br.ReadByte(); b.OwnerId = br.ReadInt32();
                    int nf = br.ReadInt32(); for (int q = 0; q < nf; q++) b.Footprint.Add(new GeoPoint(br.ReadSingle(), br.ReadSingle()));
                    int nm = br.ReadInt32(); for (int q = 0; q < nm; q++) { string kind = br.ReadString(); int cnt = br.ReadInt32(); string nmn = br.ReadString(); b.Modules.Add(new BuildingModuleData { Kind = kind, Count = cnt, ModuleName = nmn }); }
                    r.Buildings.Add(b);
                }
                return r;
            }
        }
        public string ToJson()
        {
            var sb = new StringBuilder(1 << 19);
            sb.Append("{\"seed\":").Append(Seed).Append(",\"buildings\":").Append(Buildings.Count).Append(",\"totalFloorArea\":").Append(TotalFloorAreaM2.ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(",\"avgFloors\":").Append(AvgFloors.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"unbuildable\":").Append(UnbuildableParcelIds.Count).Append(",\"data\":[");
            for (int i = 0; i < Buildings.Count; i++)
            {
                var b = Buildings[i]; if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(b.Id).Append(",\"parcel\":").Append(b.ParcelId).Append(",\"category\":\"").Append(b.Category).Append("\",\"template\":\"").Append(b.TemplateName).Append("\"");
                sb.Append(",\"floors\":").Append(b.Floors).Append(",\"height\":").Append(b.HeightM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"footprintArea\":").Append(b.FootprintAreaM2.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"floorArea\":").Append(b.TotalFloorAreaM2.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"setback\":").Append(b.SetbackM.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)).Append(",\"far\":").Append(b.FarUsed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.Append(",\"style\":\"").Append(b.RegionStyle).Append("\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }
        public void SaveJson(string path) { File.WriteAllText(path, ToJson(), Encoding.UTF8); }
    }

    public static class BuildingTemplateLibrary
    {
        public static List<BuildingTemplate> CreateDefault()
        {
            var l = new List<BuildingTemplate>();
            // 住宅：普通住宅 / 多层住宅 / 高层住宅
            l.Add(new BuildingTemplate { Name = "普通住宅", Category = BuildingCategory.ResidentialLow, Use = ParcelUse.Residential, MinFloors = 2, MaxFloors = 4, FloorHeight = 3.0f, MinWidth = 10, MaxWidth = 22, MinDepth = 8, MaxDepth = 12, Setback = 3f, MaxDensity = 0.50f, MaterialStyle = "砖混 / 灰泥", FacadeModule = "老城砖墙立面", WindowModule = "竖向小窗", RoofModule = "坡屋顶", RegionStyleHint = "老城 / 历史区域" });
            l.Add(new BuildingTemplate { Name = "多层住宅", Category = BuildingCategory.ResidentialMid, Use = ParcelUse.Residential, MinFloors = 4, MaxFloors = 7, FloorHeight = 2.9f, MinWidth = 16, MaxWidth = 32, MinDepth = 10, MaxDepth = 14, Setback = 3.5f, MaxDensity = 0.42f, MaterialStyle = "涂料 / 面砖", FacadeModule = "现代住宅立面", WindowModule = "规则矩形窗", RoofModule = "平屋顶 + 女儿墙", RegionStyleHint = "住宅新区" });
            l.Add(new BuildingTemplate { Name = "高层住宅", Category = BuildingCategory.ResidentialHigh, Use = ParcelUse.Residential, MinFloors = 8, MaxFloors = 24, FloorHeight = 2.9f, MinWidth = 18, MaxWidth = 36, MinDepth = 12, MaxDepth = 18, Setback = 5f, MaxDensity = 0.28f, MaterialStyle = "真石漆 / 玻璃", FacadeModule = "高层竖向线条立面", WindowModule = "条形窗", RoofModule = "平屋顶 + 设备层", RegionStyleHint = "核心区 / 江景" });
            // 商业
            l.Add(new BuildingTemplate { Name = "商铺", Category = BuildingCategory.Shop, Use = ParcelUse.Commercial, MinFloors = 1, MaxFloors = 3, FloorHeight = 3.6f, MinWidth = 8, MaxWidth = 18, MinDepth = 8, MaxDepth = 14, Setback = 2.5f, MaxDensity = 0.65f, MaterialStyle = "石材 / 玻璃", FacadeModule = "沿街橱窗立面", WindowModule = "大面积橱窗", RoofModule = "平屋顶", RegionStyleHint = "商业街 / 老城" });
            l.Add(new BuildingTemplate { Name = "商业综合体", Category = BuildingCategory.Mall, Use = ParcelUse.Commercial, MinFloors = 3, MaxFloors = 6, FloorHeight = 4.2f, MinWidth = 28, MaxWidth = 60, MinDepth = 20, MaxDepth = 40, Setback = 5f, MaxDensity = 0.55f, MaterialStyle = "玻璃幕墙 / 铝板", FacadeModule = "商业综合体力面", WindowModule = "玻璃幕墙窗格", RoofModule = "平屋顶 + 设备区", RegionStyleHint = "商业中心" });
            l.Add(new BuildingTemplate { Name = "购物中心", Category = BuildingCategory.Mall, Use = ParcelUse.Commercial, MinFloors = 2, MaxFloors = 5, FloorHeight = 4.5f, MinWidth = 40, MaxWidth = 90, MinDepth = 30, MaxDepth = 60, Setback = 6f, MaxDensity = 0.50f, MaterialStyle = "玻璃 / 浅色墙面", FacadeModule = "大型商业立面", WindowModule = "横向采光带", RoofModule = "大平屋顶 + 采光顶", RegionStyleHint = "大型商业区" });
            // 办公
            l.Add(new BuildingTemplate { Name = "办公楼", Category = BuildingCategory.Office, Use = ParcelUse.Office, MinFloors = 4, MaxFloors = 14, FloorHeight = 3.6f, MinWidth = 16, MaxWidth = 34, MinDepth = 14, MaxDepth = 24, Setback = 4f, MaxDensity = 0.45f, MaterialStyle = "玻璃 / 石材", FacadeModule = "办公规则立面", WindowModule = "规则窗格", RoofModule = "平屋顶 + 女儿墙", RegionStyleHint = "商务区" });
            l.Add(new BuildingTemplate { Name = "写字楼", Category = BuildingCategory.OfficeTower, Use = ParcelUse.Office, MinFloors = 8, MaxFloors = 30, FloorHeight = 3.8f, MinWidth = 22, MaxWidth = 44, MinDepth = 18, MaxDepth = 32, Setback = 6f, MaxDensity = 0.38f, MaterialStyle = "玻璃幕墙 / 钢结构", FacadeModule = "玻璃幕墙立面", WindowModule = "幕墙分格", RoofModule = "平屋顶 + 核心筒设备层", RegionStyleHint = "城市核心 / 商务中心" });
            // 工业
            l.Add(new BuildingTemplate { Name = "厂房", Category = BuildingCategory.Factory, Use = ParcelUse.Industrial, MinFloors = 1, MaxFloors = 3, FloorHeight = 6.0f, MinWidth = 30, MaxWidth = 90, MinDepth = 18, MaxDepth = 50, Setback = 5f, MaxDensity = 0.60f, MaterialStyle = "彩钢板 / 混凝土", FacadeModule = "工业厂房立面", WindowModule = "高侧窗", RoofModule = "大跨度坡 / 弧形屋顶", RegionStyleHint = "工业区" });
            l.Add(new BuildingTemplate { Name = "仓库", Category = BuildingCategory.Warehouse, Use = ParcelUse.Industrial, MinFloors = 1, MaxFloors = 2, FloorHeight = 7.0f, MinWidth = 24, MaxWidth = 70, MinDepth = 14, MaxDepth = 40, Setback = 4f, MaxDensity = 0.65f, MaterialStyle = "彩钢板", FacadeModule = "仓库墙面", WindowModule = "小高窗", RoofModule = "双坡轻钢屋顶", RegionStyleHint = "工业区 / 物流园" });
            l.Add(new BuildingTemplate { Name = "物流建筑", Category = BuildingCategory.Logistics, Use = ParcelUse.Industrial, MinFloors = 1, MaxFloors = 3, FloorHeight = 6.5f, MinWidth = 28, MaxWidth = 80, MinDepth = 16, MaxDepth = 45, Setback = 5f, MaxDensity = 0.60f, MaterialStyle = "彩钢 / 混凝土", FacadeModule = "物流仓储立面", WindowModule = "带形高窗", RoofModule = "平屋顶 + 装卸雨棚", RegionStyleHint = "物流通道" });
            // 公共设施
            l.Add(new BuildingTemplate { Name = "学校", Category = BuildingCategory.School, Use = ParcelUse.Public, MinFloors = 2, MaxFloors = 5, FloorHeight = 3.6f, MinWidth = 24, MaxWidth = 60, MinDepth = 14, MaxDepth = 24, Setback = 5f, MaxDensity = 0.40f, MaterialStyle = "面砖 / 涂料", FacadeModule = "校园立面", WindowModule = "教室大窗", RoofModule = "平屋顶 / 坡屋顶", RegionStyleHint = "居住区 / 公共设施" });
            l.Add(new BuildingTemplate { Name = "医院", Category = BuildingCategory.Hospital, Use = ParcelUse.Public, MinFloors = 4, MaxFloors = 12, FloorHeight = 3.8f, MinWidth = 22, MaxWidth = 50, MinDepth = 16, MaxDepth = 30, Setback = 5f, MaxDensity = 0.40f, MaterialStyle = "浅色面砖 / 玻璃", FacadeModule = "医院立面", WindowModule = "规则病房窗", RoofModule = "平屋顶 + 设备层", RegionStyleHint = "公共设施" });
            l.Add(new BuildingTemplate { Name = "政府设施", Category = BuildingCategory.Government, Use = ParcelUse.Public, MinFloors = 2, MaxFloors = 8, FloorHeight = 3.8f, MinWidth = 20, MaxWidth = 48, MinDepth = 14, MaxDepth = 28, Setback = 6f, MaxDensity = 0.40f, MaterialStyle = "石材 / 玻璃", FacadeModule = "庄重石材立面", WindowModule = "对称竖向窗", RoofModule = "平屋顶 / 檐口", RegionStyleHint = "城市中心" });
            l.Add(new BuildingTemplate { Name = "体育场馆", Category = BuildingCategory.Stadium, Use = ParcelUse.Public, MinFloors = 1, MaxFloors = 3, FloorHeight = 8.0f, MinWidth = 35, MaxWidth = 80, MinDepth = 28, MaxDepth = 60, Setback = 8f, MaxDensity = 0.45f, MaterialStyle = "钢 / 膜结构", FacadeModule = "场馆结构立面", WindowModule = "高侧采光带", RoofModule = "大跨度穹顶", RegionStyleHint = "城市体育 / 公共设施" });
            // 小型建筑（狭小地块兜底）
            l.Add(new BuildingTemplate { Name = "小型建筑", Category = BuildingCategory.SmallBuilding, Use = ParcelUse.Residential, MinFloors = 1, MaxFloors = 2, FloorHeight = 3.2f, MinWidth = 5, MaxWidth = 12, MinDepth = 5, MaxDepth = 12, Setback = 1.5f, MaxDensity = 0.70f, MaterialStyle = "混合", FacadeModule = "小型立面", WindowModule = "少量窗", RoofModule = "平 / 坡屋顶", RegionStyleHint = "任意 " });
            return l;
        }
    }

    // 第五阶段：基于第四阶段 ParcelData 生成建筑数据（模板匹配 / 退界 / 容积率 / 高度 / 密度 / 风格随机）
    // 第五阶段：以地块边界 / 道路方向 / 建筑类型为约束的程序化建筑生成。
    // 规则：建筑四角与边缘采样点必须位于地块内部；距道路边缘 ≥50m；按临街方向统一朝向（长边平行临街边）；
    // 按用途决定单地块建筑数量 / 建筑间距 / 占地覆盖率；容积率、限高、建筑密度分别约束；固定种子确定性随机变化。
    public static class BuildingPlanner
    {
        public const float MinRoadClearanceM = 50f;
        private struct SlotRect { public float cx, cy, w, d; }
        private struct Vec2 { public float x, y; public Vec2(float x, float y) { this.x = x; this.y = y; } }

        public static BuildingPlan Generate(ProceduralTerrain terrain, CityPlan plan, ParcelPlan parcelPlan, int seed = 0, List<BuildingTemplate> templates = null, RoadNetwork roads = null, Action<float, string> progress = null)
        {
            if (seed == 0) seed = parcelPlan != null ? parcelPlan.Seed : 1;
            var result = new BuildingPlan { Width = parcelPlan != null ? parcelPlan.Width : 0, Height = parcelPlan != null ? parcelPlan.Height : 0, Seed = seed };
            if (parcelPlan == null || parcelPlan.Parcels.Count == 0) return result;
            if (templates == null || templates.Count == 0) templates = BuildingTemplateLibrary.CreateDefault();
            int mapW = parcelPlan.Width, mapH = parcelPlan.Height, total = mapW * mapH;
            if (progress != null) progress(0.05f, "道路净距场 / 建筑模板");
            // 到最近道路格的距离（格；1 格 = 10m）；建筑所有采样点需 ≥5 格（50m）
            int[] roadDist = null;
            if (roads != null && roads.RoadMask != null && roads.RoadMask.Length == total)
            {
                roadDist = new int[total]; for (int i = 0; i < total; i++) roadDist[i] = -1;
                var q = new Queue<int>();
                for (int i = 0; i < total; i++) if (roads.RoadMask[i] != 0) { roadDist[i] = 0; q.Enqueue(i); }
                while (q.Count > 0)
                {
                    int cur = q.Dequeue(); int nd = roadDist[cur] + 1; int x = cur % mapW, y = cur / mapW;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= mapW || ny >= mapH) continue;
                        int n2 = ny * mapW + nx; if (roadDist[n2] >= 0) continue;
                        roadDist[n2] = nd; q.Enqueue(n2);
                    }
                }
            }
            var byUse = new Dictionary<ParcelUse, List<BuildingTemplate>>();
            foreach (var t in templates) { List<BuildingTemplate> l; if (!byUse.TryGetValue(t.Use, out l)) { l = new List<BuildingTemplate>(); byUse[t.Use] = l; } l.Add(t); }
            int nP = parcelPlan.Parcels.Count;
            for (int pi = 0; pi < nP; pi++)
            {
                if (progress != null && (pi % Math.Max(1, nP / 20)) == 0) progress(0.05f + 0.9f * pi / nP, "建筑生成 " + pi + "/" + nP);
                var p = parcelPlan.Parcels[pi];
                if (p.Use == ParcelUse.Undeveloped || p.Use == ParcelUse.Agricultural || p.Use == ParcelUse.Green) continue;
                if (!p.Accessible || p.Boundary == null || p.Boundary.Count < 3) { result.UnbuildableParcelIds.Add(p.Id); continue; }
                List<BuildingTemplate> cands; if (!byUse.TryGetValue(p.Use, out cands) || cands.Count == 0) continue;
                string style = p.RegionUse == (byte)LandUse.OldTown ? "老城历史" : p.RegionUse == (byte)LandUse.Commercial ? "商业中心" : p.RegionUse == (byte)LandUse.Residential ? "现代住宅" : p.RegionUse == (byte)LandUse.Industrial ? "工业区" : p.RegionUse == (byte)LandUse.Public ? "公共设施" : "混合";
                uint hh = Hash(seed, p.Id, 7);
                var rng = new SmallRng(hh | 1u);
                float frontAng = FrontageAngleDeg(p, roads, mapW, terrain);
                // 按用途决定单地块最多建筑数量 / 目标覆盖率 / 建筑间距
                int maxN; float targetCov, spacing;
                switch (p.Use)
                {
                    case ParcelUse.Residential: maxN = 5; targetCov = 0.34f; spacing = 10f; break;
                    case ParcelUse.Commercial: maxN = 3; targetCov = 0.42f; spacing = 6f; break;
                    case ParcelUse.Office: maxN = 2; targetCov = 0.32f; spacing = 8f; break;
                    case ParcelUse.Industrial: maxN = 2; targetCov = 0.45f; spacing = 15f; break;
                    default: maxN = 1; targetCov = 0.32f; spacing = 12f; break;
                }
                var placed = new List<SlotRect>();
                float sumFloor = 0f, sumFoot = 0f;
                int built = 0;
                float ux = (float)Math.Cos(frontAng * Math.PI / 180), uy = (float)Math.Sin(frontAng * Math.PI / 180);
                for (int slot = 0; slot < maxN; slot++)
                {
                    if (built > 0 && (sumFoot >= p.AreaM2 * targetCov * 1.15f || sumFloor >= p.Far * p.AreaM2 * 0.97f)) break;
                    bool placedThis = false;
                    int tplStart = (int)(rng.Next() % (uint)cands.Count);
                    int tplTries = Math.Min(cands.Count, 4);
                    for (int tk = 0; tk < tplTries && !placedThis; tk++)
                    {
                        var tpl = cands[(tplStart + tk) % cands.Count];
                        if (style == "老城历史" && (tpl.Category == BuildingCategory.ResidentialHigh || tpl.Category == BuildingCategory.OfficeTower)) continue;
                        BuildingData bd; SlotRect sr;
                        if (TryPlaceOnParcel(p, tpl, style, seed, ref rng, frontAng, ux, uy, roadDist, mapW, mapH, p.Boundary, placed, spacing, targetCov, sumFloor, sumFoot, built, out bd, out sr))
                        {
                            result.Buildings.Add(bd); built++; sumFoot += bd.FootprintAreaM2; sumFloor += bd.TotalFloorAreaM2; placed.Add(sr); placedThis = true;
                        }
                    }
                    if (!placedThis) break;
                }
                if (built == 0)
                {
                    // 只有地块满足 50m 道路净距 + 内部可放时才允许小型建筑兜底
                    var smallTpl = templates.Find(t => t.Category == BuildingCategory.SmallBuilding);
                    if (smallTpl != null && smallTpl.Use == p.Use || smallTpl != null)
                    {
                        BuildingData bd; SlotRect sr;
                        if (TryPlaceOnParcel(p, smallTpl, style, seed, ref rng, frontAng, ux, uy, roadDist, mapW, mapH, p.Boundary, placed, spacing, targetCov, 0f, 0f, 0, out bd, out sr))
                        { result.Buildings.Add(bd); built++; sumFoot += bd.FootprintAreaM2; sumFloor += bd.TotalFloorAreaM2; }
                    }
                }
                if (built == 0) { result.UnbuildableParcelIds.Add(p.Id); continue; }
                for (int k = result.Buildings.Count - built; k < result.Buildings.Count; k++)
                {
                    var b = result.Buildings[k]; result.CountByCategory[(int)b.Category]++;
                    result.TotalFloorAreaM2 += b.TotalFloorAreaM2; result.TotalFootprintAreaM2 += b.FootprintAreaM2;
                    if (b.IsSmallBuilding) result.SmallBuildings++;
                    if (b.TotalFloorAreaM2 > p.Far * p.AreaM2 * 1.02f || b.HeightM > Math.Max(1, p.HeightLimit) * b.FloorHeight + 0.01f || b.SetbackM < 0f) result.Violations++;
                }
            }
            result.AvgFloors = result.Buildings.Count > 0 ? (float)SumFloors(result.Buildings) / result.Buildings.Count : 0f;
            if (progress != null) progress(1.0f, "完成");
            return result;
        }

        private static double SumFloors(List<BuildingData> l) { double s = 0; foreach (var b in l) s += b.Floors; return s; }

        private static bool TryPlaceOnParcel(ParcelData p, BuildingTemplate tpl, string style, int seed, ref SmallRng rng, float frontAng, float ux, float uy,
            int[] roadDist, int mapW, int mapH, List<GeoPoint> boundary, List<SlotRect> placed, float spacing, float targetCov, float sumFloor, float sumFoot,
            int buildingIdx, out BuildingData bd, out SlotRect slotRect)
        {
            bd = null; slotRect = default(SlotRect);
            if (tpl == null || p.AreaM2 <= 0f || p.Far <= 0f) return false;
            float bx0, bx1, by0, by1; BoundaryBBox(boundary, out bx0, out bx1, out by0, out by1);
            float area = p.AreaM2;
            float heightLimit = p.HeightLimit > 0 ? p.HeightLimit : 3;
            float w = Lerp(tpl.MinWidth, tpl.MaxWidth, rng.NextFloat());
            float d = Lerp(tpl.MinDepth, tpl.MaxDepth, rng.NextFloat());
            if (d > w) { float tmp = w; w = d; d = tmp; } // 长边沿临街方向（与临街边平行）
            float farBudget = Math.Max(0f, p.Far * area - sumFloor);
            float covBudget = Math.Max(0f, area * Math.Min(0.6f, Math.Max(targetCov, tpl.MaxDensity)) - sumFoot);
            float footArea = w * d;
            // 密度 / 覆盖率上限收缩
            if (footArea > covBudget && covBudget > 1f) { float sc = (float)Math.Sqrt(covBudget / footArea); w *= sc; d *= sc; footArea = w * d; }
            if (w < Math.Max(4f, tpl.MinWidth * 0.55f) || d < Math.Max(4f, tpl.MinDepth * 0.55f)) return false;
            int minFloors = Math.Max(1, tpl.MinFloors);
            int maxByFar = (int)Math.Floor(farBudget / Math.Max(1f, footArea));
            int maxFloors = Math.Min(Math.Min(maxByFar, (int)heightLimit), tpl.MaxFloors);
            if (maxFloors < minFloors)
            {
                // 缩小占地以满足最小层数（仍须满足最小尺寸）
                float need = (minFloors * footArea) / Math.Max(1f, farBudget);
                if (need <= 1f) return false;
                float sc = 1f / (float)Math.Sqrt(need); w *= sc; d *= sc; footArea = w * d;
                if (w < Math.Max(4f, tpl.MinWidth * 0.55f) || d < Math.Max(4f, tpl.MinDepth * 0.55f)) return false;
                maxByFar = (int)Math.Floor(farBudget / Math.Max(1f, footArea));
                maxFloors = Math.Min(Math.Min(maxByFar, (int)heightLimit), tpl.MaxFloors);
                if (maxFloors < minFloors) return false;
            }
            int floors = minFloors + (int)(rng.NextFloat() * (maxFloors - minFloors + 1));
            if (floors > maxFloors) floors = maxFloors;
            float farUsed = footArea * floors / area;

            // 搜索可放置中心：地块重心 / bbox 中心 + 规则网格候选（按临街方向局部坐标系对齐）
            float cxPoly = 0, cyPoly = 0; for (int i = 0; i < boundary.Count; i++) { cxPoly += boundary[i].X; cyPoly += boundary[i].Y; } cxPoly /= boundary.Count; cyPoly /= boundary.Count;
            float vx = -uy, vy = ux; // 局部 v 轴
            float originX = (bx0 + bx1) * 0.5f, originY = (by0 + by1) * 0.5f;
            var cand = new List<Vec2>(64);
            cand.Add(new Vec2(cxPoly, cyPoly)); cand.Add(new Vec2(originX, originY));
            float step = Math.Max(8f, Math.Min(w, d) * 0.62f);
            float maxExtX = Math.Max(Math.Abs(bx1 - bx0), Math.Abs(by1 - by0)) * 0.5f + 1f;
            for (float r = step; r <= maxExtX && cand.Count < 90; r += step)
                for (int k = 0; k < 12 && cand.Count < 90; k++)
                {
                    double a2 = k * Math.PI / 6.0;
                    cand.Add(new Vec2(cxPoly + (float)Math.Cos(a2) * r, cyPoly + (float)Math.Sin(a2) * r));
                }
            // 围绕重心抖动若干随机候选
            for (int k = 0; k < 24; k++) cand.Add(new Vec2(cxPoly + (rng.NextFloat() - 0.5f) * (bx1 - bx0) * 0.7f, cyPoly + (rng.NextFloat() - 0.5f) * (by1 - by0) * 0.7f));
            int minRoadCells = (int)Math.Ceiling(MinRoadClearanceM / 10f); // ≥5 格（50m）
            for (int ci = 0; ci < cand.Count; ci++)
            {
                float ccx = cand[ci].x, ccy = cand[ci].y;
                // 四个角 + 四条边中点 + 中心
                var pts = new List<GeoPoint>(9);
                float hw = w * 0.5f, hd = d * 0.5f;
                pts.Add(new GeoPoint(ccx + ux * hw + vx * hd, ccy + uy * hw + vy * hd));
                pts.Add(new GeoPoint(ccx - ux * hw + vx * hd, ccy - uy * hw + vy * hd));
                pts.Add(new GeoPoint(ccx - ux * hw - vx * hd, ccy - uy * hw - vy * hd));
                pts.Add(new GeoPoint(ccx + ux * hw - vx * hd, ccy + uy * hw - vy * hd));
                pts.Add(new GeoPoint(ccx + vx * hd, ccy + vy * hd)); pts.Add(new GeoPoint(ccx - vx * hd, ccy - vy * hd));
                pts.Add(new GeoPoint(ccx + ux * hw, ccy + uy * hw)); pts.Add(new GeoPoint(ccx - ux * hw, ccy - uy * hw));
                pts.Add(new GeoPoint(ccx, ccy));
                bool ok = true;
                for (int q = 0; q < pts.Count && ok; q++) if (!PointInPolygon(pts[q], boundary)) ok = false;
                if (!ok) continue;
                if (roadDist != null)
                {
                    for (int q = 0; q < pts.Count && ok; q++)
                    {
                        int gx = (int)(pts[q].X / 10f), gy = (int)(pts[q].Y / 10f);
                        if (gx < 0 || gy < 0 || gx >= mapW || gy >= mapH) { ok = false; break; }
                        int rd = roadDist[gy * mapW + gx]; if (rd < 0 || rd < minRoadCells) ok = false;
                    }
                    if (!ok) continue;
                }
                // 与已放置建筑保持间距（同地块统一朝向 → 局部坐标轴对齐判断）
                float lcx = (ccx - originX) * ux + (ccy - originY) * uy;
                float lcy = (ccx - originX) * vx + (ccy - originY) * vy;
                for (int q = 0; q < placed.Count && ok; q++)
                {
                    var o = placed[q];
                    if (Math.Abs(lcx - o.cx) < (w + o.w) * 0.5f + spacing && Math.Abs(lcy - o.cy) < (d + o.d) * 0.5f + spacing) ok = false;
                }
                if (!ok) continue;
                // 放置成功
                slotRect = new SlotRect { cx = lcx, cy = lcy, w = w, d = d };
                bd = new BuildingData
                {
                    Id = MakeBuildingId(seed, p.Id, buildingIdx), ParcelId = p.Id, BlockId = p.BlockId, Category = tpl.Category, TemplateName = tpl.Name,
                    RegionStyle = style, Floors = floors, FloorHeight = tpl.FloorHeight, HeightM = floors * tpl.FloorHeight,
                    FootprintWidthM = w, FootprintDepthM = d, FootprintAreaM2 = footArea, TotalFloorAreaM2 = footArea * floors,
                    SetbackM = Math.Max(tpl.Setback, 0f), CoverageRatio = footArea / area, FarLimit = p.Far, FarUsed = farUsed, HeightLimitFloors = heightLimit,
                    RotationDeg = frontAng, Footprint = new List<GeoPoint> { pts[0], pts[1], pts[2], pts[3] },
                    MaterialStyle = tpl.MaterialStyle, FacadeModule = tpl.FacadeModule, WindowModule = tpl.WindowModule, RoofModule = tpl.RoofModule,
                    IsSmallBuilding = tpl.Category == BuildingCategory.SmallBuilding, IsAccessible = p.Accessible, ColorHex = StyleColor(style, tpl.Category, rng.Next()), DevelopmentState = 0, OwnerId = -1,
                    CenterX = ccx, CenterY = ccy
                };
                AddModules(bd, tpl, floors);
                return true;
            }
            return false;
        }

        private static void AddModules(BuildingData b, BuildingTemplate tpl, int floors)
        {
            b.Modules.Add(new BuildingModuleData { Kind = "Foundation", Count = 1, ModuleName = "地基平台" });
            b.Modules.Add(new BuildingModuleData { Kind = "BaseFloor", Count = 1, ModuleName = tpl.Category == BuildingCategory.Shop || tpl.Category == BuildingCategory.Mall ? "底层橱窗 / 入口模块" : tpl.Category == BuildingCategory.Factory || tpl.Category == BuildingCategory.Warehouse || tpl.Category == BuildingCategory.Logistics ? "底层装卸 / 大门模块" : "底层大堂 / 入口模块" });
            if (floors > 1) b.Modules.Add(new BuildingModuleData { Kind = "StandardFloor", Count = floors - 1, ModuleName = "标准楼层模块" });
            b.Modules.Add(new BuildingModuleData { Kind = "Facade", Count = floors, ModuleName = tpl.FacadeModule });
            b.Modules.Add(new BuildingModuleData { Kind = "Window", Count = floors, ModuleName = tpl.WindowModule });
            if (tpl.Use == ParcelUse.Residential && tpl.MaxFloors >= 4) b.Modules.Add(new BuildingModuleData { Kind = "Balcony", Count = Math.Max(1, floors / 2), ModuleName = "阳台模块" });
            if (tpl.Category == BuildingCategory.Mall || tpl.Category == BuildingCategory.Shop || tpl.Category == BuildingCategory.Office || tpl.Category == BuildingCategory.OfficeTower) b.Modules.Add(new BuildingModuleData { Kind = "Canopy", Count = 1, ModuleName = "入口雨棚 / 招牌模块" });
            if (tpl.Category == BuildingCategory.Factory || tpl.Category == BuildingCategory.Warehouse || tpl.Category == BuildingCategory.Logistics) b.Modules.Add(new BuildingModuleData { Kind = "LoadingDock", Count = 1, ModuleName = "装卸平台模块" });
            if (floors >= 8) b.Modules.Add(new BuildingModuleData { Kind = "Equipment", Count = 1, ModuleName = "屋顶设备层" });
            b.Modules.Add(new BuildingModuleData { Kind = "Roof", Count = 1, ModuleName = tpl.RoofModule });
        }

        // 临街方向：优先取地块边界中“紧邻道路且较长”的边的方向角（建筑长边与之平行）
        private static float FrontageAngleDeg(ParcelData p, RoadNetwork roads, int mapW, ProceduralTerrain terrain)
        {
            var poly = p.Boundary; if (poly == null || poly.Count < 2) return 0f;
            float bestScore = -1f, bestAng = 0f;
            for (int i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                float dx = b.X - a.X, dy = b.Y - a.Y; float len = (float)Math.Sqrt(dx * dx + dy * dy); if (len < 0.5f) continue;
                float mx = (a.X + b.X) * 0.5f, my = (a.Y + b.Y) * 0.5f;
                bool roadAdj = true;
                if (roads != null && roads.RoadMask != null && terrain != null)
                {
                    roadAdj = false; int gx = MathfRoundStatic(mx / 10f), gy = MathfRoundStatic(my / 10f); int w = terrain.Width, h = terrain.Height;
                    for (int rr = 1; rr <= 2 && !roadAdj; rr++)
                        for (int oy = -rr; oy <= rr && !roadAdj; oy++)
                        for (int ox = -rr; ox <= rr; ox++)
                        {
                            int x2 = gx + ox, y2 = gy + oy; if (x2 < 0 || y2 < 0 || x2 >= w || y2 >= h) continue;
                            if (roads.RoadMask[y2 * w + x2] != 0) { roadAdj = true; break; }
                        }
                }
                float score = len + (roadAdj ? 100000f : 0f);
                if (score > bestScore) { bestScore = score; float ang = (float)(Math.Atan2(dy, dx) * 180.0 / Math.PI); if (ang > 90f) ang -= 180f; else if (ang < -90f) ang += 180f; bestAng = ang; }
            }
            return bestAng;
        }

        private static int MathfRoundStatic(float v) { return (int)Math.Round(v); }
        private static bool PointInPolygon(GeoPoint p, List<GeoPoint> poly)
        {
            bool inside = false; int n = poly.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                var a = poly[i]; var b = poly[j];
                if (((a.Y > p.Y) != (b.Y > p.Y)) && (p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)) inside = !inside;
            }
            return inside;
        }
        private static void BoundaryBBox(List<GeoPoint> p, out float x0, out float x1, out float y0, out float y1)
        {
            x0 = y0 = float.MaxValue; x1 = y1 = float.MinValue;
            for (int i = 0; i < p.Count; i++) { var q = p[i]; if (q.X < x0) x0 = q.X; if (q.X > x1) x1 = q.X; if (q.Y < y0) y0 = q.Y; if (q.Y > y1) y1 = q.Y; }
        }
        private static string StyleColor(string style, BuildingCategory cat, uint r)
        {
            uint pick = (r ^ (uint)cat * 97u) % 5u;
            if (style == "老城历史") { string[] c = { "#9C8468", "#8E7A66", "#A68B6E", "#7E6F5E", "#B09A7F" }; return c[pick]; }
            if (style == "商业中心") { string[] c = { "#7C93A8", "#6E879D", "#8FA3B5", "#5F778C", "#9AAAB8" }; return c[pick]; }
            if (style == "工业区") { string[] c = { "#7E8A96", "#8B949E", "#6F7C88", "#98A0A8", "#5F6E7C" }; return c[pick]; }
            if (style == "公共设施") { string[] c = { "#B9B2A2", "#C4B9A4", "#A9B1B8", "#D0C3AD", "#B3AEA3" }; return c[pick]; }
            string[] cc = { "#C9C4B8", "#D6CFC2", "#B9B6AE", "#E0D6C6", "#AFAEA9" }; return cc[pick];
        }
        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
        private static uint Hash(int seed, long id, int idx)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u ^ (uint)(id & 0xFFFFFFFFu) * 2246822519u ^ (uint)(id >> 32) * 3266489917u ^ (uint)idx * 668265263u;
                h ^= h >> 13; h *= 1274126177u; h ^= h >> 16; return h;
            }
        }
        private static long MakeBuildingId(int seed, long parcelId, int idx)
        {
            unchecked { long h = ((long)(seed & 0xFFFFF)) << 44; h ^= (parcelId & 0xFFFFFFFFFFL) << 8; h ^= (long)(idx & 0xFF); return h; }
        }
        private struct SmallRng
        {
            private uint s;
            public SmallRng(uint seed) { s = seed == 0 ? 0x9E3779B9u : seed; }
            public uint Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
            public float NextFloat() { return (Next() & 0xFFFFFFu) / 16777215f; }
        }
    }
}
