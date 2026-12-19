using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    public struct GridCell
    {
        public int X; public int Y; public TerrainType Terrain; public float Height; public bool IsRoad;
    }
    public class EntityState
    {
        public int Id; public string Name; public EntityKind Kind; public int X; public int Y;
        public TeamGrade Grade; public int BaseQuote; public int Days; public float Quality; public float Risk;
        // 施工期间按年支付的供养费：好队伍年费高但工期短，总供养价仍高于差队伍
        public int YearlyCost;
    }
    public class MapData
    {
        public const int Size = 100;
        public int Seed; public GridCell[] Cells = new GridCell[Size * Size];
        public List<LotState> Lots = new List<LotState>(); public List<EntityState> Entities = new List<EntityState>();
        public GridCell Cell(int x, int y) { return Cells[y * Size + x]; }
        public bool InBounds(int x, int y) { return x >= 0 && y >= 0 && x < Size && y < Size; }
        public EntityState Entity(int id) { return Entities.Find(e => e.Id == id); }
    }

    public class MapGenerator
    {
        public const int LotGrid = 5; // 5×5 棋盘，共 25 块地

        public MapData Generate(int seed)
        {
            var random = new Random(seed);
            var map = new MapData { Seed = seed };
            int coastWidth = 5 + random.Next(0, 4);
            int riverBase = 27 + random.Next(-3, 4);
            for (int y = 0; y < MapData.Size; y++)
            for (int x = 0; x < MapData.Size; x++)
            {
                float n = (float)(Math.Sin((x + seed % 31) * 0.17) * Math.Cos((y - seed % 17) * 0.13));
                TerrainType terrain = TerrainType.Plain;
                float height = 0.35f + n * 0.15f;
                if (x < coastWidth) { terrain = TerrainType.Coast; height = 0.05f; }
                int riverX = riverBase + (int)(Math.Sin(y * 0.11) * 3);
                if (Math.Abs(x - riverX) <= 1 && x > coastWidth) { terrain = TerrainType.River; height = -0.2f; }
                if ((x - 24) * (x - 24) + (y - 76) * (y - 76) < 45) { terrain = TerrainType.Lake; height = -0.15f; }
                if (x > 73 && y > 12) { terrain = TerrainType.Hill; height = 1.8f + n * 1.3f + (x - 73) * 0.045f; }
                map.Cells[y * MapData.Size + x] = new GridCell { X = x, Y = y, Terrain = terrain, Height = height, IsRoad = false };
            }
            // 主干路优先于水体，交叉处自然形成桥梁，保证连通性。
            for (int i = 0; i < MapData.Size; i++) { SetRoad(map, 50, i); SetRoad(map, i, 50); }
            for (int x = 8; x <= 88; x++) SetRoad(map, x, 48);
            for (int y = 42; y <= 66; y++) SetRoad(map, 45, y);
            for (int y = 42; y <= 66; y++) SetRoad(map, 56, y);

            Add(map, 0, "港城建材一厂", EntityKind.BuildingMaterial, 46, 49);
            Add(map, 1, "城东建材二厂", EntityKind.BuildingMaterial, 60, 51);
            Add(map, 2, "河畔木材商", EntityKind.Timber, 50, 45);
            Add(map, 3, "安达施工队（C）", EntityKind.ConstructionTeam, 38, 49, TeamGrade.C, 100000, 1050, 72, 0.14f, 400000);
            Add(map, 4, "精工建设（B）", EntityKind.ConstructionTeam, 62, 51, TeamGrade.B, 150000, 610, 91, 0.05f, 800000);
            Add(map, 5, "远山工程队（C）", EntityKind.ConstructionTeam, 50, 63, TeamGrade.C, 80000, 1200, 68, 0.18f, 350000);
            Add(map, 6, "第一小学", EntityKind.School, 43, 55);
            Add(map, 7, "市立医院", EntityKind.Hospital, 57, 43);
            Add(map, 8, "玩家公司", EntityKind.HQ, 49, 53);
            GenerateBoard(map, seed);
            string error;
            if (!Validate(map, out error)) throw new InvalidOperationException($"地图校验失败：{error}");
            return map;
        }

        // 5×5 棋盘：随机 1 工业区 + 2 商业区，区域影响各地块实际价值
        public void GenerateBoard(MapData map, int seed, GameConfig config = null)
        {
            config = config ?? GameConfig.Default();
            var random = new Random(seed * 31 + 7);
            map.Lots.Clear();
            var zones = new ZoneType[LotGrid * LotGrid];
            var order = new List<int>();
            for (int i = 0; i < zones.Length; i++) order.Add(i);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = random.Next(0, i + 1); int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }
            for (int i = 0; i < config.IndustrialZones; i++) zones[order[i]] = ZoneType.Industrial;
            for (int i = 0; i < config.CommercialZones; i++) zones[order[config.IndustrialZones + i]] = ZoneType.Commercial;

            for (int gy = 0; gy < LotGrid; gy++)
            for (int gx = 0; gx < LotGrid; gx++)
            {
                int id = gy * LotGrid + gx;
                var zone = zones[id];
                int geology = random.Next(0, 3);
                // 棋盘中心叠在城市底图上，间隔 20 格
                int px = 10 + gx * 20; int py = 10 + gy * 20;
                float modifier = ZonePriceModifier(zones, gx, gy);
                int basePrice = zone == ZoneType.Commercial ? 3000000 :
                    zone == ZoneType.Industrial ? 1200000 : (int)(2000000 * modifier / 10000) * 10000;
                int value = zone == ZoneType.Commercial ? 3200000 :
                    zone == ZoneType.Industrial ? 1400000 : (int)(2100000 * modifier / 10000) * 10000;
                var tags = new List<string>();
                if (zone == ZoneType.Commercial) tags.Add("商业区");
                else if (zone == ZoneType.Industrial) tags.Add("工业区");
                else
                {
                    tags.Add(modifier >= 1.2f ? "邻近商业,升值" : modifier <= 0.9f ? "邻近工业,贬值" : "普通住宅");
                }
                tags.Add(geology == 1 ? "山丘,碎石" : geology == 2 ? "软土" : "平地,成熟配套");
                char col = (char)('A' + gx);
                map.Lots.Add(new LotState { Id = id, Name = $"{col}{gy + 1} 地块", X = px, Y = py,
                    Geology = (GeologyType)geology, BasePrice = basePrice, Value = value,
                    Area = 5200 + random.Next(0, 3) * 800, Tags = string.Join(",", tags), IsOwned = false, Zone = zone });
            }
        }

        // 商业区邻接 +20%、距 2 格 +10%；工业区邻接 -15%、距 2 格 -5%
        public static float ZonePriceModifier(ZoneType[] zones, int gx, int gy)
        {
            float modifier = 1f;
            for (int y = 0; y < LotGrid; y++)
            for (int x = 0; x < LotGrid; x++)
            {
                if (zones[y * LotGrid + x] == ZoneType.Residential) continue;
                int dist = Math.Abs(x - gx) + Math.Abs(y - gy);
                if (dist == 0) continue;
                if (zones[y * LotGrid + x] == ZoneType.Commercial) modifier += dist == 1 ? 0.20f : dist == 2 ? 0.10f : 0f;
                else modifier += dist == 1 ? -0.15f : dist == 2 ? -0.05f : 0f;
            }
            return Math.Max(0.5f, modifier);
        }

        private static void SetRoad(MapData map, int x, int y)
        {
            int i = y * MapData.Size + x; map.Cells[i].IsRoad = true;
            if (map.Cells[i].Height < 0.2f) map.Cells[i].Height = 0.2f;
        }
        private static void Add(MapData map, int id, string name, EntityKind kind, int x, int y,
            TeamGrade grade = TeamGrade.C, int quote = 0, int days = 0, float quality = 0, float risk = 0, int yearlyCost = 0)
        {
            map.Entities.Add(new EntityState { Id = id, Name = name, Kind = kind, X = x, Y = y,
                Grade = grade, BaseQuote = quote, Days = days, Quality = quality, Risk = risk, YearlyCost = yearlyCost });
        }

        public int RoadDistance(MapData map, int ax, int ay, int bx, int by)
        {
            var start = NearestRoad(map, ax, ay); var goal = NearestRoad(map, bx, by);
            var queue = new Queue<int>(); var dist = new int[MapData.Size * MapData.Size];
            for (int i = 0; i < dist.Length; i++) dist[i] = -1;
            int s = start.Item2 * MapData.Size + start.Item1; dist[s] = 0; queue.Enqueue(s);
            int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
            while (queue.Count > 0)
            {
                int current = queue.Dequeue(); int x = current % MapData.Size; int y = current / MapData.Size;
                if (x == goal.Item1 && y == goal.Item2) return dist[current] + 2;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + dx[k], ny = y + dy[k];
                    if (!map.InBounds(nx, ny)) continue;
                    int ni = ny * MapData.Size + nx;
                    if (!map.Cells[ni].IsRoad || dist[ni] >= 0) continue;
                    dist[ni] = dist[current] + 1; queue.Enqueue(ni);
                }
            }
            return 9999;
        }

        private static Tuple<int, int> NearestRoad(MapData map, int x, int y)
        {
            int best = int.MaxValue; Tuple<int, int> result = Tuple.Create(50, 50);
            for (int i = 0; i < map.Cells.Length; i++) if (map.Cells[i].IsRoad)
            {
                int d = Math.Abs(map.Cells[i].X - x) + Math.Abs(map.Cells[i].Y - y);
                if (d < best) { best = d; result = Tuple.Create(map.Cells[i].X, map.Cells[i].Y); }
            }
            return result;
        }

        public bool Validate(MapData map, out string error)
        {
            int root = 50 * MapData.Size + 50; var seen = new bool[map.Cells.Length];
            var queue = new Queue<int>(); queue.Enqueue(root); seen[root] = true;
            int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
            while (queue.Count > 0)
            {
                int c = queue.Dequeue(); int x = c % 100, y = c / 100;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + dx[k], ny = y + dy[k]; if (!map.InBounds(nx, ny)) continue;
                    int ni = ny * 100 + nx;
                    if (map.Cells[ni].IsRoad && !seen[ni]) { seen[ni] = true; queue.Enqueue(ni); }
                }
            }
            for (int i = 0; i < map.Cells.Length; i++) if (map.Cells[i].IsRoad && !seen[i])
            { error = "存在断流道路"; return false; }
            foreach (var lot in map.Lots) if (RoadDistance(map, lot.X, lot.Y, 50, 50) >= 9999)
            { error = "住宅地块孤岛"; return false; }
            if (map.Lots.Count != LotGrid * LotGrid) { error = "棋盘必须是 5×5 共 25 块地"; return false; }
            int industrial = map.Lots.FindAll(l => l.Zone == ZoneType.Industrial).Count;
            int commercial = map.Lots.FindAll(l => l.Zone == ZoneType.Commercial).Count;
            if (industrial != 1 || commercial != 2) { error = "区域分布必须是 1 工业区 + 2 商业区"; return false; }
            error = ""; return true;
        }
    }
}
