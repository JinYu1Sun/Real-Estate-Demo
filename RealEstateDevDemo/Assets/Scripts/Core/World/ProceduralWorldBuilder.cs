using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    // 一局游戏使用的新随机地图（阶段一~五）：地形 / 城市规划 / 路网 / 街区与房地产地块 / 程序化建筑 / 人行道，
    // 以及把它适配成经营循环所需 MapData（竞拍地块、17 个经营主体、市辖区、道路格）。
    public class GameWorld
    {
        public int Seed, Width, Height;
        public ProceduralTerrain Terrain;
        public CityPlan Plan;
        public RoadNetwork Roads;
        public ParcelPlan Parcels;
        public BuildingPlan Buildings;
        public SidewalkPlan Sidewalks;
        public MapData Map;
        public int MainCenterX, MainCenterY;
        public List<long> LotParcelIds = new List<long>(); // 竞拍地块对应的阶段四 ParcelData.Id（按 LotState.Id 顺序）
        // 地图生成时间 / 名称（名称 = 生成地图时的时间日期）与生成参数（游戏内重摇 / 新地图时沿用同一套参数与尺寸）
        public string MapName;
        public DateTime GeneratedAt;
        public TerrainGenParams TerrainParams;
        public CityPlanParams CityPlanParams;
        public RoadGenParams RoadGenParams;
        public float PlanLandUse = 0.85f;
        public string ParamSignature;
        public bool FromExisting; // true = 由实验室已生成数据适配（未写入种子缓存）
    }

    public static class ProceduralWorldBuilder
    {
        public const int DefaultSize = 1024; // 游戏地图默认 1024×1024 格（1 格 = 10m，10.24km 见方）；必须是 64 的倍数
        public const int MinSize = 256;
        public const int MaxLots = 160;
        private const int CacheCapacity = 4;
        private static readonly List<GameWorld> cache = new List<GameWorld>();
        private static readonly object cacheLock = new object();

        // 确定性种子缓存（同种子 + 同尺寸 + 同参数直接复用；测试与读档反复生成同一地图时避免重复计算）
        public static GameWorld Build(int seed, int size = DefaultSize, Action<float, string> progress = null)
        {
            return Build(seed, size, size, progress, null, null, null, -1f);
        }

        public static GameWorld Build(int seed, int width, int height, Action<float, string> progress = null,
            TerrainGenParams terrainParams = null, CityPlanParams planParams = null, RoadGenParams roadParams = null, float planLandUse = -1f)
        {
            width = SnapSize(width); height = SnapSize(height);
            var tg = terrainParams != null ? terrainParams.Clone() : new TerrainGenParams();
            var cp = planParams != null ? planParams.Clone() : new CityPlanParams();
            var rg = roadParams != null ? roadParams.Clone() : new RoadGenParams();
            if (planLandUse < 0f) planLandUse = Math.Max(0f, Math.Min(1f, 1f - cp.UndevelopedRatio));
            string sig = ParamsSignature(tg, cp, rg);
            lock (cacheLock)
            {
                for (int i = 0; i < cache.Count; i++)
                {
                    var c = cache[i];
                    if (c != null && !c.FromExisting && c.Seed == seed && c.Width == width && c.Height == height && c.ParamSignature == sig)
                    {
                        if (progress != null) progress(1.0f, "复用已生成的地图");
                        return c;
                    }
                }
            }
            if (progress != null) progress(0.01f, "生成地形");
            var generatedAt = DateTime.Now;
            var w = new GameWorld
            {
                Seed = seed, Width = width, Height = height, TerrainParams = tg, CityPlanParams = cp, RoadGenParams = rg,
                PlanLandUse = planLandUse, ParamSignature = sig, GeneratedAt = generatedAt, MapName = generatedAt.ToString("yyyy-MM-dd_HH-mm-ss")
            };
            w.Terrain = ProceduralTerrainFactory.Generate(seed, width, height, tg, (f, st) => Report(progress, 0.00f, 0.18f, f, st));
            w.Plan = CityPlanner.Generate(w.Terrain, seed, cp, (f, st) => Report(progress, 0.18f, 0.34f, f, st));
            w.Roads = RoadPlanner.Generate(w.Terrain, w.Plan, seed, rg, (f, st) => Report(progress, 0.34f, 0.70f, f, st));
            w.Parcels = ParcelPlanner.Generate(w.Terrain, w.Plan, w.Roads, seed, (f, st) => Report(progress, 0.70f, 0.80f, f, st));
            w.Buildings = BuildingPlanner.Generate(w.Terrain, w.Plan, w.Parcels, seed, null, w.Roads, (f, st) => Report(progress, 0.80f, 0.92f, f, st));
            w.Sidewalks = SidewalkGenerator.Generate(w.Terrain, w.Plan, w.Roads, seed, (f, st) => Report(progress, 0.92f, 0.97f, f, st));
            if (progress != null) progress(0.98f, "适配经营系统：竞拍地块 / 经营主体 / 市辖区");
            w.Map = BuildMapData(w);
            lock (cacheLock)
            {
                cache.Add(w);
                if (cache.Count > CacheCapacity) cache.RemoveAt(0);
            }
            if (progress != null) progress(1.0f, "完成");
            return w;
        }

        // 由实验室（阶段一~五逐个点击生成）的现有数据适配为经营循环使用的 GameWorld（不重新生成地形 / 规划 / 路网 / 地块 / 建筑）
        public static GameWorld BuildFromExisting(int seed, ProceduralTerrain terrain, CityPlan plan, RoadNetwork roads, ParcelPlan parcels, BuildingPlan buildings, SidewalkPlan sidewalks,
            TerrainGenParams terrainParams = null, CityPlanParams planParams = null, RoadGenParams roadParams = null, float planLandUse = 0.85f, string mapName = null, DateTime? generatedAt = null)
        {
            if (terrain == null || plan == null || roads == null || parcels == null) throw new ArgumentException("需要已完成地形 / 城市规划 / 路网 / 街区地块后才能开始经营游戏");
            BuildingPlan bp = null;
            if (buildings != null)
            {
                // 复制建筑列表：适配时会移除竞拍地块上的预生成建筑，不能改动实验室手里的 BuildingPlan
                bp = new BuildingPlan
                {
                    Width = buildings.Width, Height = buildings.Height, Seed = buildings.Seed, AvgFloors = buildings.AvgFloors,
                    SmallBuildings = buildings.SmallBuildings, Violations = buildings.Violations,
                    TotalFloorAreaM2 = buildings.TotalFloorAreaM2, TotalFootprintAreaM2 = buildings.TotalFootprintAreaM2,
                    Buildings = new List<BuildingData>(buildings.Buildings)
                };
                if (buildings.CountByCategory != null) bp.CountByCategory = (int[])buildings.CountByCategory.Clone();
                if (buildings.UnbuildableParcelIds != null) bp.UnbuildableParcelIds = new List<long>(buildings.UnbuildableParcelIds);
            }
            var tg = terrainParams != null ? terrainParams.Clone() : new TerrainGenParams();
            var cp = planParams != null ? planParams.Clone() : new CityPlanParams();
            var rg = roadParams != null ? roadParams.Clone() : new RoadGenParams();
            var at = generatedAt ?? DateTime.Now;
            var w = new GameWorld
            {
                Seed = seed, Width = terrain.Width, Height = terrain.Height, Terrain = terrain, Plan = plan, Roads = roads, Parcels = parcels, Buildings = bp,
                Sidewalks = sidewalks != null ? sidewalks : SidewalkGenerator.Generate(terrain, plan, roads, seed),
                TerrainParams = tg, CityPlanParams = cp, RoadGenParams = rg, PlanLandUse = planLandUse,
                GeneratedAt = at, MapName = string.IsNullOrEmpty(mapName) ? at.ToString("yyyy-MM-dd_HH-mm-ss") : mapName,
                ParamSignature = ParamsSignature(tg, cp, rg), FromExisting = true
            };
            w.Map = BuildMapData(w);
            return w;
        }

        // 参数签名（用于种子缓存比对）
        public static string ParamsSignature(TerrainGenParams tg, CityPlanParams cp, RoadGenParams rg)
        {
            var sb = new System.Text.StringBuilder(512);
            AppendFields(sb, tg); AppendFields(sb, cp); AppendFields(sb, rg);
            return sb.ToString();
        }

        private static void AppendFields(System.Text.StringBuilder sb, object o)
        {
            if (o == null) { sb.Append("-;"); return; }
            var fs = o.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < fs.Length; i++)
            {
                object v = fs[i].GetValue(o);
                if (v is float) sb.Append(((float)v).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                else if (v is float[]) { var fa = (float[])v; for (int k = 0; k < fa.Length; k++) { sb.Append(fa[k].ToString("R", System.Globalization.CultureInfo.InvariantCulture)); sb.Append(','); } }
                else if (v is int[]) { var ia = (int[])v; for (int k = 0; k < ia.Length; k++) { sb.Append(ia[k]); sb.Append(','); } }
                else sb.Append(v != null ? v.ToString() : "null");
                sb.Append('|');
            }
            sb.Append(';');
        }

        public static int SnapSize(int size)
        {
            if (size < MinSize) size = MinSize;
            return Math.Max(MinSize, (size / 64) * 64);
        }

        private static void Report(Action<float, string> progress, float lo, float hi, float f, string st)
        {
            if (progress != null) progress(lo + (hi - lo) * Math.Max(0f, Math.Min(1f, f)), st);
        }

        // ==================== MapData 适配 ====================
        private static MapData BuildMapData(GameWorld world)
        {
            var terrain = world.Terrain; var plan = world.Plan; var roads = world.Roads;
            int w = terrain.Width, h = terrain.Height, total = w * h;
            int mainIdx = 0; float bestW = -1f;
            for (int k = 0; k < plan.CenterX.Count; k++) if (plan.CenterWeight[k] > bestW) { bestW = plan.CenterWeight[k]; mainIdx = k; }
            int mainX = plan.CenterX.Count > 0 ? plan.CenterX[mainIdx] : w / 2;
            int mainY = plan.CenterY.Count > 0 ? plan.CenterY[mainIdx] : h / 2;
            world.MainCenterX = mainX; world.MainCenterY = mainY;

            var map = new MapData
            {
                Seed = world.Seed, Width = w, Height = h, CityX = mainX, CityY = mainY,
                Cells = new GridCell[total], MacroUse = new byte[total], MacroDistrict = new byte[MapData.MacroSize * MapData.MacroSize],
                Terrain = terrain, Plan = plan, Roads = roads, Parcels = world.Parcels, Buildings = world.Buildings, Sidewalks = world.Sidewalks, World = world
            };
            for (int i = 0; i < total; i++)
            {
                var cell = new GridCell { Terrain = MapTerrain(terrain, i), Height = terrain.Heights[i], IsRoad = roads.RoadMask != null && roads.RoadMask[i] != 0 };
                map.Cells[i] = cell;
                byte lu = plan.LandUse[i];
                if (terrain.WaterKind[i] == 0 && !cell.IsRoad && lu != (byte)LandUse.None)
                    map.MacroUse[i] = lu == (byte)LandUse.OldTown ? (byte)1 : (lu >= (byte)LandUse.Residential && lu <= (byte)LandUse.Public ? (byte)2 : (byte)0);
            }
            BuildDistricts(world, map, mainIdx);
            BuildLots(world, map);
            BuildEntities(world, map);
            return map;
        }

        private static TerrainType MapTerrain(ProceduralTerrain t, int i)
        {
            byte wk = t.WaterKind[i];
            if (wk == 3) return TerrainType.River;
            if (wk == 2 || wk == 4) return TerrainType.Lake;
            if (wk == 1) return TerrainType.Coast;
            BiomeType b = (BiomeType)t.Biomes[i];
            if (b == BiomeType.Mountain) return TerrainType.Mountain;
            if (b == BiomeType.Forest) return TerrainType.Forest;
            if (b == BiomeType.Beach) return TerrainType.Coast;
            if (t.Region != null && t.Region[i] == 2) return TerrainType.Mountain;
            if (t.Region != null && t.Region[i] == 1) return TerrainType.Hill;
            return TerrainType.Plain;
        }

        // ---------- 市辖区：沿用旧版 100×100 宏观格 / 每格 20 格，中心取规划主中心 + 副中心 + 主要片区质心 ----------
        private static void BuildDistricts(GameWorld world, MapData map, int mainIdx)
        {
            var plan = world.Plan; int w = map.Width, h = map.Height;
            var centers = new List<int[]>(8);
            Action<int, int> tryAdd = (x, y) =>
            {
                if (x < 0 || y < 0 || x >= w || y >= h || centers.Count >= 7) return;
                for (int i = 0; i < centers.Count; i++)
                    if (Math.Abs(centers[i][0] - x) + Math.Abs(centers[i][1] - y) < 70) return;
                centers.Add(new[] { x, y });
            };
            tryAdd(world.MainCenterX, world.MainCenterY);
            var order = new List<int>();
            for (int k = 0; k < plan.CenterX.Count; k++) if (k != mainIdx) order.Add(k);
            order.Sort((a, b) => plan.CenterWeight[b].CompareTo(plan.CenterWeight[a]));
            for (int i = 0; i < order.Count; i++) tryAdd(plan.CenterX[order[i]], plan.CenterY[order[i]]);
            // 片区质心（按实际面积降序）
            int nz = plan.Zones.Count;
            if (nz > 0)
            {
                var zsx = new long[nz]; var zsy = new long[nz]; var zcnt = new int[nz];
                for (int i = 0; i < plan.LandUse.Length; i++)
                {
                    int zid = plan.ZoneId != null && i < plan.ZoneId.Length ? plan.ZoneId[i] - 1 : -1;
                    if (zid < 0 || zid >= nz) continue;
                    zsx[zid] += i % w; zsy[zid] += i / w; zcnt[zid]++;
                }
                var zOrder = new List<int>();
                for (int z = 0; z < nz; z++) if (zcnt[z] > 200) zOrder.Add(z);
                zOrder.Sort((a, b) => zcnt[b].CompareTo(zcnt[a]));
                for (int i = 0; i < zOrder.Count; i++) { int z = zOrder[i]; tryAdd((int)(zsx[z] / zcnt[z]), (int)(zsy[z] / zcnt[z])); }
            }
            int qk = 0;
            while (centers.Count < 4 && qk < 8)
            {
                int ox = (qk % 2 == 0) ? w / 3 : -w / 3, oy = ((qk / 2) % 2 == 0) ? h / 3 : -h / 3;
                tryAdd(world.MainCenterX + ox, world.MainCenterY + oy); qk++;
            }
            map.DistrictCenters.Clear();
            for (int i = 0; i < centers.Count; i++)
                map.DistrictCenters.Add(new[] { centers[i][0] / MapData.MacroCells, centers[i][1] / MapData.MacroCells });
            int mcx = Math.Min(MapData.MacroSize, (w + MapData.MacroCells - 1) / MapData.MacroCells);
            int mcy = Math.Min(MapData.MacroSize, (h + MapData.MacroCells - 1) / MapData.MacroCells);
            for (int my = 0; my < mcy; my++)
            for (int mx = 0; mx < mcx; mx++)
            {
                int cx = Math.Min(w - 1, mx * MapData.MacroCells + MapData.MacroCells / 2);
                int cy = Math.Min(h - 1, my * MapData.MacroCells + MapData.MacroCells / 2);
                int best = 0; float bd = float.MaxValue;
                for (int k = 0; k < centers.Count; k++)
                {
                    float dx = centers[k][0] - cx, dy = centers[k][1] - cy; float d2 = dx * dx + dy * dy;
                    if (d2 < bd) { bd = d2; best = k; }
                }
                map.MacroDistrict[my * MapData.MacroSize + mx] = (byte)best;
            }
        }

        // ---------- 竞拍地块（拿地）：从阶段四地块中挑选空地，保持旧版地块语义（Zone / BasePrice / Value / Width / Depth / Geology） ----------
        private static void BuildLots(GameWorld world, MapData map)
        {
            var terrain = world.Terrain; var plan = world.Plan; var parcels = world.Parcels; var buildings = world.Buildings;
            int w = map.Width, h = map.Height;
            var hasBuilding = new HashSet<long>();
            if (buildings != null) foreach (var b in buildings.Buildings) hasBuilding.Add(b.ParcelId);
            var cand = new List<ParcelData>();
            for (int pass = 0; pass < 2; pass++)
            {
                float minArea = pass == 0 ? 3000f : 1200f;
                cand.Clear();
                for (int i = 0; i < parcels.Parcels.Count; i++)
                {
                    var p = parcels.Parcels[i];
                    if (!p.Accessible || hasBuilding.Contains(p.Id) || p.Boundary == null || p.Boundary.Count < 3) continue;
                    if (p.Use != ParcelUse.Residential && p.Use != ParcelUse.Commercial && p.Use != ParcelUse.Office && p.Use != ParcelUse.Industrial) continue;
                    if (p.AreaM2 < minArea) continue;
                    // 几何筛选：排除过窄 / 过长 / 远离道路的异形地块（例如 1 格宽的长条），保证竞拍地块位置与道路连通
                    float mnx = float.MaxValue, mxx = float.MinValue, mny = float.MaxValue, mxy = float.MinValue, sx0 = 0f, sy0 = 0f;
                    for (int q = 0; q < p.Boundary.Count; q++)
                    {
                        var pt = p.Boundary[q]; sx0 += pt.X; sy0 += pt.Y;
                        if (pt.X < mnx) mnx = pt.X; if (pt.X > mxx) mxx = pt.X; if (pt.Y < mny) mny = pt.Y; if (pt.Y > mxy) mxy = pt.Y;
                    }
                    int bw = (int)Math.Round((mxx - mnx) / MapData.CellMeters), bd = (int)Math.Round((mxy - mny) / MapData.CellMeters);
                    if (Math.Min(bw, bd) < 4 || Math.Max(bw, bd) > 45) continue;
                    int ccx = Math.Max(1, Math.Min(w - 2, (int)Math.Round(sx0 / p.Boundary.Count / MapData.CellMeters)));
                    int ccy = Math.Max(1, Math.Min(h - 2, (int)Math.Round(sy0 / p.Boundary.Count / MapData.CellMeters)));
                    bool roadNear = false;
                    for (int ry = -40; ry <= 40 && !roadNear; ry++)
                    {
                        int yy = ccy + ry; if (yy < 0 || yy >= h) continue;
                        for (int rx = -40; rx <= 40; rx++)
                        {
                            int xx = ccx + rx; if (xx < 0 || xx >= w) continue;
                            if (map.Cells[yy * w + xx].IsRoad) { roadNear = true; break; }
                        }
                    }
                    if (!roadNear) continue;
                    cand.Add(p);
                }
                if (cand.Count >= 24) break;
            }
            var rng = new Rng(unchecked((int)(world.Seed * 613 + 41)));
            // 分区排序（面积 × 价值分），按配额挑选：住宅 80 / 商业 60 / 工业 20，配额不足由其它区补足
            Func<ParcelData, float> score = p => p.AreaM2 * (0.5f + p.ValueScore / 100f);
            cand.Sort((a, b) => score(b).CompareTo(score(a)));
            var chosen = new List<ParcelData>(MaxLots);
            var used = new bool[cand.Count];
            int[] quota = { 80, 60, 20 }; // 0 住宅 1 商业 2 工业
            for (int zi = 0; zi < 3; zi++)
            {
                int picked = 0;
                for (int i = 0; i < cand.Count && picked < quota[zi] && chosen.Count < MaxLots; i++)
                {
                    if (used[i]) continue;
                    if (ZoneIndex(cand[i]) != zi) continue;
                    used[i] = true; chosen.Add(cand[i]); picked++;
                }
            }
            for (int i = 0; i < cand.Count && chosen.Count < MaxLots; i++) if (!used[i]) { used[i] = true; chosen.Add(cand[i]); }
            // 按空间位置排序（保证确定性、便于按区分布）
            chosen.Sort((a, b) =>
            {
                float ax = 0, ay = 0, bx = 0, by = 0;
                for (int q = 0; q < a.Boundary.Count; q++) { ax += a.Boundary[q].X; ay += a.Boundary[q].Y; }
                for (int q = 0; q < b.Boundary.Count; q++) { bx += b.Boundary[q].X; by += b.Boundary[q].Y; }
                ax /= a.Boundary.Count; ay /= a.Boundary.Count; bx /= b.Boundary.Count; by /= b.Boundary.Count;
                int cmp = ax.CompareTo(bx); return cmp != 0 ? cmp : ay.CompareTo(by);
            });

            var lots = new List<LotState>(chosen.Count);
            var lotParcels = new List<long>(chosen.Count);
            var lotsList = map.Lots; lotsList.Clear();
            for (int i = 0; i < chosen.Count && i < MaxLots; i++)
            {
                var p = chosen[i];
                float sx = 0, sy = 0, minx = float.MaxValue, maxx = float.MinValue, miny = float.MaxValue, maxy = float.MinValue;
                for (int q = 0; q < p.Boundary.Count; q++)
                {
                    var pt = p.Boundary[q]; sx += pt.X; sy += pt.Y;
                    if (pt.X < minx) minx = pt.X; if (pt.X > maxx) maxx = pt.X; if (pt.Y < miny) miny = pt.Y; if (pt.Y > maxy) maxy = pt.Y;
                }
                int cx = Math.Max(1, Math.Min(w - 2, (int)Math.Round(sx / p.Boundary.Count / MapData.CellMeters)));
                int cy = Math.Max(1, Math.Min(h - 2, (int)Math.Round(sy / p.Boundary.Count / MapData.CellMeters)));
                // 地块可视化尺寸（格）：取地块外包框向内收 2 格并夹在 4~14 格，避免地块方块盖到相邻地块 / 道路
                int bboxW = Math.Max(1, (int)Math.Round((maxx - minx) / MapData.CellMeters));
                int bboxD = Math.Max(1, (int)Math.Round((maxy - miny) / MapData.CellMeters));
                int lw = Math.Max(4, Math.Min(14, bboxW - 2)), ld = Math.Max(4, Math.Min(14, bboxD - 2));
                int zi = ZoneIndex(p);
                ZoneType zone = zi == 1 ? ZoneType.Commercial : zi == 2 ? ZoneType.Industrial : ZoneType.Residential;
                // 定价沿用旧版拿地规则（商业 300 万 / 工业 120 万 / 住宅 200 万 × 距中心修正），保持竞标与开发经济不变
                float dc = (float)Math.Sqrt((cx - world.MainCenterX) * (cx - world.MainCenterX) + (cy - world.MainCenterY) * (cy - world.MainCenterY)) / (w * 0.5f);
                float jitter = 0.94f + rng.Float() * 0.12f;
                int basePrice, value;
                if (zone == ZoneType.Commercial) { basePrice = 3000000; value = 3200000; }
                else if (zone == ZoneType.Industrial) { basePrice = 1200000; value = 1400000; }
                else
                {
                    float modifier = Math.Max(0.75f, Math.Min(1.25f, 1.15f - dc * 0.35f)) * jitter;
                    basePrice = (int)(2000000 * modifier / 10000f) * 10000;
                    value = (int)(2100000 * modifier / 10000f) * 10000;
                }
                var lot = new LotState
                {
                    Id = lots.Count, Name = $"{map.DistrictName(cx, cy)}·{lots.Count + 1:000} 地块", X = cx, Y = cy, Width = lw, Depth = ld, Shape = 0,
                    Style = (byte)rng.Range(0, MapGenerator.LotStyleCount),
                    Geology = DeriveGeology(terrain, p, cx, cy),
                    Area = (int)Math.Round(p.AreaM2), BasePrice = basePrice, Value = value, Zone = zone
                };
                var tags = new List<string>(3);
                tags.Add(zone == ZoneType.Commercial ? "商业区" : zone == ZoneType.Industrial ? "工业区" : "住宅区");
                tags.Add("新城区"); tags.Add(map.DistrictName(cx, cy));
                lot.Tags = string.Join(",", tags);
                lots.Add(lot); lotParcels.Add(p.Id);
            }
            // 竞拍地块保持为空地：移除落在这些地块上的预生成建筑
            if (buildings != null && buildings.Buildings.Count > 0)
            {
                var lotParcelSet = new HashSet<long>(lotParcels);
                buildings.Buildings.RemoveAll(b => lotParcelSet.Contains(b.ParcelId));
            }
            map.Lots = lots; world.LotParcelIds = lotParcels;
        }

        private static int ZoneIndex(ParcelData p)
        {
            if (p.Use == ParcelUse.Commercial || p.Use == ParcelUse.Office) return 1;
            if (p.Use == ParcelUse.Industrial) return 2;
            return 0;
        }

        private static GeologyType DeriveGeology(ProceduralTerrain t, ParcelData p, int cx, int cy)
        {
            int w = t.Width, h = t.Height; int ci = cy * w + cx;
            if ((t.Region != null && t.Region[ci] == 2) || p.Slope > 0.10f) return GeologyType.RockyHill;
            if (t.Heights[ci] < t.SeaLevel + 0.05f) return GeologyType.CoastalSoftSoil;
            for (int r = 4; r <= 24; r += 4)
            {
                for (int dy = -r; dy <= r; dy += 4)
                for (int dx = -r; dx <= r; dx += 4)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    int x = cx + dx, y = cy + dy; if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    if (t.WaterKind[y * w + x] == 1) return GeologyType.CoastalSoftSoil;
                }
            }
            return GeologyType.Plain;
        }

        // ---------- 17 个经营主体 / 配套设施（编号、名称、等级、报价、工期、年费与旧版完全一致，位置按新地图重新选址） ----------
        private static readonly int[] EntityWidths = { 10, 10, 10, 5, 5, 5, 10, 10, 10, 10, 10, 10, 10, 15, 10, 10, 15 };
        private static readonly int[] EntityDepths = { 10, 10, 10, 5, 5, 5, 5, 10, 5, 5, 10, 5, 10, 10, 10, 5, 10 };

        private static void BuildEntities(GameWorld world, MapData map)
        {
            var plan = world.Plan; var terrain = world.Terrain; var roads = world.Roads; var buildings = world.Buildings;
            int w = map.Width, h = map.Height, total = w * h;
            var defs = new[]
            {
                new { Name = "港城建材一厂", Kind = EntityKind.BuildingMaterial },
                new { Name = "城东建材二厂", Kind = EntityKind.BuildingMaterial },
                new { Name = "河畔木材商", Kind = EntityKind.Timber },
                new { Name = "安达施工队（C）", Kind = EntityKind.ConstructionTeam },
                new { Name = "精工建设（B）", Kind = EntityKind.ConstructionTeam },
                new { Name = "远山工程队（C）", Kind = EntityKind.ConstructionTeam },
                new { Name = "第一小学", Kind = EntityKind.School },
                new { Name = "市立医院", Kind = EntityKind.Hospital },
                new { Name = "玩家公司", Kind = EntityKind.HQ },
                new { Name = "城市银行", Kind = EntityKind.Bank },
                new { Name = "公安局", Kind = EntityKind.Police },
                new { Name = "地铁站", Kind = EntityKind.Subway },
                new { Name = "消防局", Kind = EntityKind.FireStation },
                new { Name = "购物中心", Kind = EntityKind.Mall },
                new { Name = "市图书馆", Kind = EntityKind.Library },
                new { Name = "邮政局", Kind = EntityKind.PostOffice },
                new { Name = "体育场", Kind = EntityKind.Stadium },
            };
            // 竞拍地块附近不放经营主体；已有新地图建筑附近也尽量避开
            var blocked = new bool[total];
            for (int li = 0; li < map.Lots.Count; li++)
            {
                var lot = map.Lots[li]; int rad = Math.Max(lot.Width, lot.Depth) / 2 + 3;
                for (int dy = -rad; dy <= rad; dy++)
                for (int dx = -rad; dx <= rad; dx++)
                {
                    int x = lot.X + dx, y = lot.Y + dy; if (x < 0 || y < 0 || x >= w || y >= h) continue;
                    blocked[y * w + x] = true;
                }
            }
            if (buildings != null)
            {
                for (int bi = 0; bi < buildings.Buildings.Count; bi++)
                {
                    var b = buildings.Buildings[bi];
                    int bx = (int)Math.Round(b.CenterX / MapData.CellMeters), by = (int)Math.Round(b.CenterY / MapData.CellMeters);
                    int rad = (int)Math.Max(b.FootprintWidthM, b.FootprintDepthM) / 2 / MapData.CellMeters + 2;
                    for (int dy = -rad; dy <= rad; dy++)
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        int x = bx + dx, y = by + dy; if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        blocked[y * w + x] = true;
                    }
                }
            }
            // 候选点：城市建设用地、非水域 / 非道路 / 非遮挡、附近 8 格内有道路
            var candCells = new List<int>(4096);
            int step = Math.Max(4, w / 160);
            for (int y = 3; y < h - 3; y += step)
            for (int x = 3; x < w - 3; x += step)
            {
                int i = y * w + x;
                if (terrain.WaterKind[i] != 0 || map.Cells[i].IsRoad || blocked[i]) continue;
                byte lu = plan.LandUse[i]; if (lu < (byte)LandUse.Residential) continue;
                bool roadNear = false;
                for (int ry = -8; ry <= 8 && !roadNear; ry++)
                for (int rx = -8; rx <= 8; rx++)
                {
                    int nx = x + rx, ny = y + ry; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    if (roads.RoadMask[ny * w + nx] != 0) { roadNear = true; break; }
                }
                if (roadNear) candCells.Add(i);
            }
            if (candCells.Count < defs.Length) // 极端情况放宽：不要求附近道路
            {
                candCells.Clear();
                for (int y = 3; y < h - 3; y += step)
                for (int x = 3; x < w - 3; x += step)
                {
                    int i = y * w + x;
                    if (terrain.WaterKind[i] == 0 && !map.Cells[i].IsRoad && !blocked[i]) candCells.Add(i);
                }
            }
            // 木材商：到最近森林的格距
            var forestDist = new int[total];
            for (int i = 0; i < total; i++) forestDist[i] = -1;
            var q = new Queue<int>();
            for (int i = 0; i < total; i++) if (terrain.WaterKind[i] == 0 && terrain.Biomes[i] == (byte)BiomeType.Forest) { forestDist[i] = 0; q.Enqueue(i); }
            while (q.Count > 0)
            {
                int cur = q.Dequeue(); int nd = forestDist[cur] + 1; int x = cur % w, y = cur / w;
                if (x > 0 && forestDist[cur - 1] < 0) { forestDist[cur - 1] = nd; q.Enqueue(cur - 1); }
                if (x < w - 1 && forestDist[cur + 1] < 0) { forestDist[cur + 1] = nd; q.Enqueue(cur + 1); }
                if (y > 0 && forestDist[cur - w] < 0) { forestDist[cur - w] = nd; q.Enqueue(cur - w); }
                if (y < h - 1 && forestDist[cur + w] < 0) { forestDist[cur + w] = nd; q.Enqueue(cur + w); }
            }
            var rng = new Rng(unchecked((int)(world.Seed * 347 + 71)));
            var placed = new List<int[]>(defs.Length); // {x, y}
            map.Entities.Clear();
            for (int e = 0; e < defs.Length; e++)
            {
                float bestScore = float.MinValue; int bestCell = -1;
                for (int ci = 0; ci < candCells.Count; ci++)
                {
                    int i = candCells[ci]; int x = i % w, y = i / w;
                    bool tooClose = false;
                    for (int k = 0; k < placed.Count; k++)
                    {
                        int dx = placed[k][0] - x, dy = placed[k][1] - y;
                        if (dx * dx + dy * dy < 144) { tooClose = true; break; } // 12 格内不重复
                    }
                    if (tooClose) continue;
                    float dc = (float)Math.Sqrt((x - world.MainCenterX) * (x - world.MainCenterX) + (y - world.MainCenterY) * (y - world.MainCenterY));
                    float score;
                    if (e == 2) score = forestDist[i] >= 0 ? -forestDist[i] : -9999f;
                    else if (e == 0 || e == 1 || e == 16) score = dc;
                    else if (e == 13) score = dc * 0.4f;
                    else score = -dc;
                    byte lu = plan.LandUse[i];
                    if (e >= 6) score += lu == (byte)LandUse.Public ? 45f : lu == (byte)LandUse.Commercial ? 15f : 0f;
                    if (e >= 3 && e <= 5) score += (lu == (byte)LandUse.Industrial || lu == (byte)LandUse.Commercial) ? 30f : 0f;
                    if (e == 0 || e == 1 || e == 2) score += lu == (byte)LandUse.Industrial ? 30f : 0f;
                    score += rng.Float() * 60f;
                    if (score > bestScore) { bestScore = score; bestCell = i; }
                }
                if (bestCell < 0) { // 兜底：取任意未占用地块
                    for (int ci = 0; ci < candCells.Count && bestCell < 0; ci++)
                    {
                        int i = candCells[ci]; int x = i % w, y = i / w; bool tooClose = false;
                        for (int k = 0; k < placed.Count; k++) { int dx = placed[k][0] - x, dy = placed[k][1] - y; if (dx * dx + dy * dy < 64) { tooClose = true; break; } }
                        if (!tooClose) bestCell = i;
                    }
                }
                int ex = bestCell >= 0 ? bestCell % w : world.MainCenterX, ey = bestCell >= 0 ? bestCell / w : world.MainCenterY;
                placed.Add(new[] { ex, ey });
                var ent = new EntityState { Id = e, Name = defs[e].Name, Kind = defs[e].Kind, X = ex, Y = ey, Width = EntityWidths[e], Depth = EntityDepths[e] };
                switch (e)
                {
                    case 3: ent.Grade = TeamGrade.C; ent.BaseQuote = 100000; ent.Days = 1050; ent.Quality = 72; ent.Risk = 0.14f; ent.YearlyCost = 400000; break;
                    case 4: ent.Grade = TeamGrade.B; ent.BaseQuote = 150000; ent.Days = 610; ent.Quality = 91; ent.Risk = 0.05f; ent.YearlyCost = 800000; break;
                    case 5: ent.Grade = TeamGrade.C; ent.BaseQuote = 80000; ent.Days = 1200; ent.Quality = 68; ent.Risk = 0.18f; ent.YearlyCost = 350000; break;
                    default: ent.Grade = TeamGrade.C; break;
                }
                map.Entities.Add(ent);
            }
        }

        private struct Rng
        {
            private uint state;
            public Rng(int seed) { state = (uint)seed; if (state == 0) state = 0x9E3779B9u; }
            public uint Next() { uint x = state; x ^= x << 13; x ^= x >> 17; x ^= x << 5; state = x; return x; }
            public int Range(int min, int maxExclusive) { if (maxExclusive <= min) return min; return min + (int)(Next() % (uint)(maxExclusive - min)); }
            public float Float() { return (Next() & 0xFFFFFFu) / 16777215f; }
        }
    }
}
