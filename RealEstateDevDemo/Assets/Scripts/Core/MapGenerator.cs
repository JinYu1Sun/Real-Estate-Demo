using System;
using System.Collections.Generic;

namespace RealEstateDemo.Core
{
    public struct GridCell
    {
        public TerrainType Terrain; public bool IsRoad; public float Height;
    }

    public class EntityState
    {
        public int Id; public string Name; public EntityKind Kind; public int X; public int Y;
        public TeamGrade Grade; public int BaseQuote; public int Days; public float Quality; public float Risk;
        public int YearlyCost;
        public int Width = 5; public int Depth = 5; // 占地整数格（1 格 = 10m）
    }

    public class OldBuildingState
    {
        public int X, Y; public int Width, Depth; public float Height; public byte Variant;
    }

    public class MapData
    {
        public const int Size = 2000;         // 旧版地图常量（兼容旧版 MapGenerator 与存档）
        public const int CellMeters = 10;     // 1 格 = 10m
        public const int MacroSize = 100;     // 宏观规划层 100×100
        public const int MacroCells = 20;     // 每个宏观格 = 20×20 地形格
        public int Width = Size, Height = Size; // 实例尺寸：旧版 2000×2000；新随机地图为 64 的倍数
        public int Seed; public GridCell[] Cells = new GridCell[Size * Size];
        public List<LotState> Lots = new List<LotState>(); public List<EntityState> Entities = new List<EntityState>();
        public List<OldBuildingState> OldBuildings = new List<OldBuildingState>();
        // 用地分类：0 = 非建设（自然地形/道路），1 = 老城区，2 = 可开发土地（新城区）
        public byte[] MacroUse = new byte[Size * Size];
        public byte[] MacroDistrict = new byte[MacroSize * MacroSize];
        public List<int[]> DistrictCenters = new List<int[]>(); // 每个区的中心（宏观格坐标）
        public int CityX, CityY;
        // 新随机地图（阶段一~五）引用：非空表示本地图由 ProceduralWorldBuilder 生成
        public ProceduralTerrain Terrain; public CityPlan Plan; public RoadNetwork Roads;
        public ParcelPlan Parcels; public BuildingPlan Buildings; public SidewalkPlan Sidewalks; public GameWorld World;
        public GridCell Cell(int x, int y) { return Cells[y * Width + x]; }
        public bool InBounds(int x, int y) { return x >= 0 && y >= 0 && x < Width && y < Height; }
        public EntityState Entity(int id) { return Entities.Find(e => e.Id == id); }
        public TerrainType TerrainAt(int x, int y) { return Cells[y * Width + x].Terrain; }
        public string DistrictName(int x, int y)
        {
            int mx = x / MacroCells, my = y / MacroCells;
            if (mx < 0 || my < 0 || mx >= MacroSize || my >= MacroSize) return "A区";
            int d = MacroDistrict[my * MacroSize + mx];
            return ((char)('A' + d)) + "区";
        }
    }

    public class MapGenerator
    {
        // 2000×2000 = 4,000,000 格；非建筑 20%（道路 10%、丘陵类 4%、河流 2%、湖泊 2%、海岸 2%），老城 60%，可开发 20%
        public const int RoadCellsTarget = 400000;
        public const int HillCellsTarget = 80000;      // 丘陵类 160000 格 = 丘陵 80000 + 山地 40000 + 森林 40000
        public const int MountainCellsTarget = 40000;
        public const int ForestCellsTarget = 40000;
        public const int RiverCellsTarget = 80000;
        public const int LakeCellsTarget = 80000;
        public const int CoastCellsTarget = 80000;
        public const float OldTownShare = 0.60f;
        public const float DevelopableShare = 0.20f;
        public const int LotWidth = 20;    // 20×15 格 = 200m×150m = 3 公顷
        public const int LotDepth = 15;
        public const int LotStyleCount = 4;
        private const int Size = MapData.Size;
        private const int M = MapData.MacroSize;
        private const int MC = MapData.MacroCells;
        private const int MB = M * M;       // 10000 宏观格
        private const int RoadPitch = 24;   // 240m 街区路网间距
        private const int GridRoadWidth = 2;   // 街区道路 20m 宽（双车道）
        private const int ArterialWidth = 3;   // 主干道 30m 宽

        private static readonly int[] EntityWidths = { 10, 10, 10, 5, 5, 5, 10, 10, 10, 10, 10, 10, 10, 15, 10, 10, 15 };
        private static readonly int[] EntityDepths = { 10, 10, 10, 5, 5, 5, 5, 10, 5, 5, 10, 5, 10, 10, 10, 5, 10 };

        private static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }
        public static float OldTownProbability(float distanceFromCenter01)
        {
            float near = 1f - Clamp01(distanceFromCenter01);
            return 0.08f + 0.92f * near * near;
        }
        public static float NewTownProbability(float distanceFromCenter01)
        {
            float far = Clamp01(distanceFromCenter01);
            return 0.08f + 0.92f * far * far;
        }

        private struct Rng
        {
            private uint state;
            public Rng(int seed) { state = (uint)seed; if (state == 0) state = 0x9E3779B9u; }
            public uint Next() { uint x = state; x ^= x << 13; x ^= x >> 17; x ^= x << 5; state = x; return x; }
            public int Range(int min, int maxExclusive) { if (maxExclusive <= min) return min; return min + (int)(Next() % (uint)(maxExclusive - min)); }
            public float Float() { return (Next() & 0xFFFFFFu) / 16777215f; }
            public bool Chance(float p) { return Float() < p; }
        }

        private static float Hash2(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }
        private static float ValueNoise(float x, float y, int seed)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float tx = x - xi, ty = y - yi;
            tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
            float a = Hash2(xi, yi, seed), b = Hash2(xi + 1, yi, seed), c = Hash2(xi, yi + 1, seed), d = Hash2(xi + 1, yi + 1, seed);
            return a + (b - a) * tx + (c - a) * ty + (a - b - c + d) * tx * ty;
        }
        private static float Fbm(float x, float y, int seed, int octaves)
        {
            float sum = 0f, amp = 0.5f, freq = 1f, norm = 0f;
            for (int i = 0; i < octaves; i++) { sum += amp * ValueNoise(x * freq, y * freq, seed + i * 131); norm += amp; amp *= 0.5f; freq *= 2f; }
            return sum / norm;
        }
        private static float Dist(float ax, float ay, float bx, float by)
        { float dx = ax - bx, dy = ay - by; return (float)Math.Sqrt(dx * dx + dy * dy); }
        private static int Idx(int x, int y) { return y * Size + x; }
        private static int MIdx(int x, int y) { return y * M + x; }

        public MapData Generate(int seed)
        {
            var map = new MapData { Seed = seed };
            var rng = new Rng(seed * 31 + 7);
            int seedCoast = seed * 919 + 7, seedHill = seed * 733 + 41, seedLake = seed * 547 + 23, seedRiver = seed * 389 + 31;
            int mapCx = M / 2, mapCy = M / 2;

            // ---------- 1. 宏观自然地形（100×100，每格 = 20×20 地形格） ----------
            byte[] mk = new byte[MB]; // 0 平原 1 海岸 2 丘陵 3 湖泊 4 河流 5 山地 6 森林
            int coastSide = rng.Range(0, 4);
            var scored = new List<KeyValuePair<float, int>>(MB);
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                int edge = coastSide == 0 ? x : coastSide == 1 ? M - 1 - x : coastSide == 2 ? y : M - 1 - y;
                float noise = Fbm(x * 0.12f, y * 0.12f, seedCoast, 2);
                scored.Add(new KeyValuePair<float, int>(edge + (noise - 0.5f) * 5f + x * 0.0001f, MIdx(x, y)));
            }
            scored.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < 200 && i < scored.Count; i++) mk[scored[i].Value] = 1; // Coast 200 macros = 80000 cells

            // 丘陵/山地/森林：选 1~2 个丘陵中心，400 宏观格 = 山地 100 + 丘陵 200 + 森林 100
            var hillCenters = new List<int[]>();
            for (int h = 0; h < 2; h++)
            {
                for (int attempt = 0; attempt < 80; attempt++)
                {
                    int hx = rng.Range(8, M - 8), hy = rng.Range(8, M - 8);
                    if (Math.Max(Math.Abs(hx - mapCx), Math.Abs(hy - mapCy)) < 20) continue;
                    if (mk[MIdx(hx, hy)] != 0) continue;
                    bool close = false;
                    foreach (var hc in hillCenters) if (Math.Abs(hc[0] - hx) + Math.Abs(hc[1] - hy) < 18) close = true;
                    if (close) continue;
                    hillCenters.Add(new[] { hx, hy }); break;
                }
            }
            if (hillCenters.Count == 0) hillCenters.Add(new[] { Math.Min(M - 10, mapCx + 26), mapCy });
            scored.Clear();
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                int i = MIdx(x, y); if (mk[i] != 0) continue;
                if (Math.Max(Math.Abs(x - mapCx), Math.Abs(y - mapCy)) < 12) continue; // 市中心保持平原
                float d = float.MaxValue;
                foreach (var hc in hillCenters)
                {
                    float dd = Dist(x, y, hc[0], hc[1]) + (Fbm(x * 0.3f, y * 0.3f, seedHill + hc[0] * 7, 2) - 0.5f) * 7f;
                    if (dd < d) d = dd;
                }
                scored.Add(new KeyValuePair<float, int>(d + x * 0.0001f, i));
            }
            scored.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < 100 && i < scored.Count; i++) mk[scored[i].Value] = 5;                 // 山地 100 macros
            for (int i = 100; i < 300 && i < scored.Count; i++) mk[scored[i].Value] = 2;             // 丘陵 200 macros
            for (int i = 300; i < 400 && i < scored.Count; i++) mk[scored[i].Value] = 6;             // 森林 100 macros

            // 湖泊 200 macros：避免接触丘陵/山地/森林
            bool[] nearNature = new bool[MB];
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                int k = mk[MIdx(x, y)]; if (k != 2 && k != 5 && k != 6) continue;
                for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < M && ny < M) nearNature[MIdx(nx, ny)] = true;
                }
            }
            var lakeCenters = new List<int[]>();
            for (int l = 0; l < 2; l++)
            {
                for (int attempt = 0; attempt < 100; attempt++)
                {
                    int lx = rng.Range(5, M - 5), ly = rng.Range(5, M - 5);
                    if (mk[MIdx(lx, ly)] != 0 || nearNature[MIdx(lx, ly)]) continue;
                    if (Math.Max(Math.Abs(lx - mapCx), Math.Abs(ly - mapCy)) < 8) continue;
                    bool close = false;
                    foreach (var lc in lakeCenters) if (Math.Abs(lc[0] - lx) + Math.Abs(lc[1] - ly) < 14) close = true;
                    if (close) continue;
                    lakeCenters.Add(new[] { lx, ly }); break;
                }
            }
            if (lakeCenters.Count == 0)
            {
                for (int attempt = 0; attempt < 300; attempt++)
                {
                    int lx = rng.Range(4, M - 4), ly = rng.Range(4, M - 4);
                    if (mk[MIdx(lx, ly)] == 0 && !nearNature[MIdx(lx, ly)]) { lakeCenters.Add(new[] { lx, ly }); break; }
                }
            }
            scored.Clear();
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                int i = MIdx(x, y); if (mk[i] != 0 || nearNature[i]) continue;
                float d = float.MaxValue;
                foreach (var lc in lakeCenters)
                {
                    float dd = Dist(x, y, lc[0], lc[1]) + (Fbm(x * 0.35f, y * 0.35f, seedLake + lc[0] * 11, 2) - 0.5f) * 4f;
                    if (dd < d) d = dd;
                }
                scored.Add(new KeyValuePair<float, int>(d + x * 0.0001f, i));
            }
            scored.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < 200 && i < scored.Count; i++) mk[scored[i].Value] = 3; // 湖泊 200 macros

            // 河流 200 macros：从内陆（优先贴近丘陵/山地/森林边缘）流向海岸，避开自然地形
            bool[] riverPassable = new bool[MB];
            for (int i = 0; i < MB; i++) riverPassable[i] = mk[i] == 0;
            int riverStart = -1;
            for (int attempt = 0; attempt < 400 && riverStart < 0; attempt++)
            {
                int x = rng.Range(4, M - 4), y = rng.Range(4, M - 4), i = MIdx(x, y);
                if (!riverPassable[i]) continue;
                int edge = coastSide == 0 ? x : coastSide == 1 ? M - 1 - x : coastSide == 2 ? y : M - 1 - y;
                if (edge < 28) continue;
                bool touches = (x > 0 && !riverPassable[i - 1]) || (x < M - 1 && !riverPassable[i + 1]) || (y > 0 && !riverPassable[i - M]) || (y < M - 1 && !riverPassable[i + M]);
                if (touches || attempt > 200) riverStart = i;
            }
            if (riverStart < 0) riverStart = MIdx(mapCx, mapCy);
            var coastPlain = new List<int>();
            for (int i = 0; i < MB; i++)
            {
                if (mk[i] != 0) continue;
                int x = i % M, y = i / M;
                if ((x > 0 && mk[i - 1] == 1) || (x < M - 1 && mk[i + 1] == 1) || (y > 0 && mk[i - M] == 1) || (y < M - 1 && mk[i + M] == 1)) coastPlain.Add(i);
            }
            List<int> riverMacroCells = null;
            for (int attempt = 0; attempt < 150 && riverMacroCells == null && coastPlain.Count > 0; attempt++)
            {
                int target = coastPlain[rng.Range(0, coastPlain.Count)];
                if (!riverPassable[target] || target == riverStart) continue;
                var path = AStarMacro(riverPassable, riverStart, target, seedRiver + attempt);
                if (path == null) continue;
                var ordered = new List<int>(); var seen = new bool[MB];
                for (int r = 0; r <= 8 && ordered.Count < 200; r++)
                {
                    foreach (int c in path)
                    {
                        int cxp = c % M, cyp = c / M;
                        for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++)
                        {
                            if (r > 0 && Math.Abs(dx) + Math.Abs(dy) > r) continue;
                            int nx = cxp + dx, ny = cyp + dy; if (nx < 0 || ny < 0 || nx >= M || ny >= M) continue;
                            int ni = MIdx(nx, ny);
                            if (seen[ni] || !riverPassable[ni]) continue;
                            seen[ni] = true; ordered.Add(ni);
                        }
                    }
                }
                if (ordered.Count < 200) continue;
                ordered.Reverse();
                riverMacroCells = ordered.GetRange(0, 200);
            }
            if (riverMacroCells != null) foreach (int i in riverMacroCells) mk[i] = 4; // 河流 200 macros

            // ---------- 2. 微观地形展开（2000×2000，4M 格） ----------
            int seedTerrain = seed * 131 + 17;
            for (int my = 0; my < M; my++)
            for (int mx = 0; mx < M; mx++)
            {
                byte k = mk[MIdx(mx, my)];
                TerrainType terrain;
                switch (k)
                {
                    case 1: terrain = TerrainType.Coast; break;
                    case 2: terrain = TerrainType.Hill; break;
                    case 5: terrain = TerrainType.Mountain; break;
                    case 6: terrain = TerrainType.Forest; break;
                    case 3: terrain = TerrainType.Lake; break;
                    case 4: terrain = TerrainType.River; break;
                    default: terrain = TerrainType.Plain; break;
                }
                for (int dy = 0; dy < MC; dy++)
                {
                    int y = my * MC + dy;
                    for (int dx = 0; dx < MC; dx++)
                    {
                        int x = mx * MC + dx;
                        float height;
                        switch (terrain)
                        {
                            case TerrainType.Coast: height = 0.01f; break;
                            case TerrainType.Hill: height = 2.0f + ValueNoise(x * 0.02f, y * 0.02f, seedTerrain + 5) * 3.0f; break;      // ×5 → 100~250m
                            case TerrainType.Mountain: height = 5.0f + ValueNoise(x * 0.017f, y * 0.017f, seedTerrain + 7) * 5.0f; break;  // ×5 → 250~500m
                            case TerrainType.Forest: height = 0.03f + ValueNoise(x * 0.03f, y * 0.03f, seedTerrain + 9) * 0.02f; break;
                            case TerrainType.Lake: case TerrainType.River: height = -0.01f; break;
                            default: height = 0.02f + ValueNoise(x * 0.03f, y * 0.03f, seedTerrain + 9) * 0.015f; break;
                        }
                        map.Cells[Idx(x, y)] = new GridCell { Terrain = terrain, Height = height, IsRoad = false };
                    }
                }
            }

            // ---------- 3. 路网：街区格网 + 放射主干道（已取消所有环线）；不再限定格子占比，优先保证全局连通 ----------
            bool[] roads = new bool[Size * Size];
            int offX = rng.Range(4, 12), offY = rng.Range(4, 12);
            // 非均匀街区路网：每条道路间距 20~36 格随机，街区不再是等大的正方形
            var vLines = new List<int>(); var hLines = new List<int>();
            for (int pos = offX; pos < Size - 4; pos += rng.Range(20, 37)) vLines.Add(pos);
            for (int pos = offY; pos < Size - 4; pos += rng.Range(20, 37)) hLines.Add(pos);
            foreach (int vx in vLines)
                for (int y = 0; y < Size; y++)
                    for (int k = 0; k < GridRoadWidth; k++)
                    {
                        int x = vx + k; if (x >= Size) continue;
                        if (map.Cells[Idx(x, y)].Terrain == TerrainType.Plain) roads[Idx(x, y)] = true;
                    }
            foreach (int vy in hLines)
                for (int x = 0; x < Size; x++)
                    for (int k = 0; k < GridRoadWidth; k++)
                    {
                        int y = vy + k; if (y >= Size) continue;
                        if (map.Cells[Idx(x, y)].Terrain == TerrainType.Plain) roads[Idx(x, y)] = true;
                    }
            // 额外斜向大道：把矩形街区切成梯形/三角形等不规则形状
            for (int d = 0; d < 5; d++)
            {
                float ang = (float)(rng.Float() * Math.PI);
                float sx0 = rng.Range(400, 1600), sy0 = rng.Range(400, 1600);
                float dx = (float)Math.Cos(ang), dy = (float)Math.Sin(ang);
                for (int t = -1600; t <= 1600; t += 2)
                {
                    int px = (int)(sx0 + dx * t), py = (int)(sy0 + dy * t);
                    if (px < 1 || py < 1 || px >= Size - 2 || py >= Size - 2) continue;
                    for (int k = 0; k < 2; k++)
                    for (int w = 0; w < 2; w++)
                    {
                        int x = px + k, y = py + w;
                        if (map.Cells[Idx(x, y)].Terrain == TerrainType.Plain) roads[Idx(x, y)] = true;
                    }
                }
            }

            int cxMid = mapCx * MC + MC / 2, cyMid = mapCy * MC + MC / 2;
            // 已取消环线：不再生成任何闭合环路，只保留放射主干道 + 街区格网
            // 放射主干道：8~10 条从市中心通向边缘
            int radialCount = 8 + rng.Range(0, 3);
            for (int k = 0; k < radialCount; k++)
            {
                float a = (k + rng.Float() * 0.4f) / radialCount * (float)(Math.PI * 2.0);
                float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
                for (int t = 0; t < 2200; t++)
                {
                    int px = cxMid + (int)Math.Round(dx * t), py = cyMid + (int)Math.Round(dy * t);
                    if (px < -2 || py < -2 || px >= Size || py >= Size) break;
                    for (int w = 0; w < ArterialWidth; w++)
                    {
                        int x = px + w, y = py; if (x < 0 || x >= Size || y < 0 || y >= Size) continue;
                        if (map.Cells[Idx(x, y)].Terrain == TerrainType.Plain) roads[Idx(x, y)] = true;
                    }
                }
            }
            // 连通性修复：只保留与市中心相连的最大路网分量（不再补足固定道路格数）
            RepairRoads(map, roads, rng, cxMid, cyMid);

            // ---------- 4. 市辖区 A/B/C…（按区中心做 Voronoi 划分） ----------
            int districtCount = 7; // 市辖区 A区~G区
            var districtCenters = new List<int[]>();
            for (int d = 0; d < districtCount; d++)
            {
                for (int attempt = 0; attempt < 200; attempt++)
                {
                    int dxM = rng.Range(10, M - 10), dyM = rng.Range(10, M - 10);
                    bool close = false;
                    foreach (var c in districtCenters) if (Math.Abs(c[0] - dxM) + Math.Abs(c[1] - dyM) < 16) close = true;
                    if (close) continue;
                    districtCenters.Add(new[] { dxM, dyM }); break;
                }
            }
            while (districtCenters.Count < 7)
    districtCenters.Add(new[] { 12 + districtCenters.Count * 12, 12 + (districtCenters.Count % 2) * 70 });
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                int best = 0; float bestD = float.MaxValue;
                for (int d = 0; d < districtCenters.Count; d++)
                {
                    float dd = Dist(x, y, districtCenters[d][0], districtCenters[d][1]);
                    if (dd < bestD) { bestD = dd; best = d; }
                }
                map.MacroDistrict[MIdx(x, y)] = (byte)best;
            }
            map.DistrictCenters = districtCenters;

            // ---------- 5. 老城区 60% / 可开发土地 20%：在非自然地形的宏观格上按距离概率函数分配 ----------
            var landMacros = new List<int>();
            for (int i = 0; i < MB; i++) if (mk[i] == 0) landMacros.Add(i);
            var roleRng = new Rng(seed * 613 + 37);
            var roleScore = new Dictionary<int, float>();
            float half = (M - 1) * 0.5f;
            foreach (int i in landMacros)
            {
                int x = i % M, y = i / M;
                float d01 = Clamp01(Math.Max(Math.Abs(x - half), Math.Abs(y - half)) / half);
                float pOld = OldTownProbability(d01), pNew = NewTownProbability(d01);
                float bias = pOld / (pOld + pNew);
                float smooth = Fbm(x * 0.075f, y * 0.075f, seed * 577 + 19, 2) - 0.5f;
                roleScore[i] = bias + smooth * 3.0f + (roleRng.Float() - 0.5f) * 0.10f;
            }
            landMacros.Sort((a, b) => roleScore[b].CompareTo(roleScore[a]));
            int developMacroTarget = Math.Max(1, (int)Math.Round(landMacros.Count * 0.25f)); // 去掉道路后 25% 可开发 → 约占整图 20%
            byte[] macroBaseUse = new byte[MB]; // 1 老城 2 可开发
            for (int i = 0; i < landMacros.Count; i++) macroBaseUse[landMacros[i]] = i < landMacros.Count - developMacroTarget ? (byte)1 : (byte)2;

            // 写回用地分类与道路标记
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = Idx(x, y);
                bool isRoad = roads[i];
                if (isRoad) { var c = map.Cells[i]; c.IsRoad = true; if (c.Height < 0.02f) c.Height = 0.02f; map.Cells[i] = c; }
                if (map.Cells[i].Terrain == TerrainType.Plain && !isRoad)
                    map.MacroUse[i] = macroBaseUse[MIdx(x / MC, y / MC)];
                else map.MacroUse[i] = 0;
            }
            map.CityX = cxMid; map.CityY = cyMid;

            // ---------- 6. 老城区建筑：每个老城宏观格（200m×200m）作为一个街区簇（渲染时拆成 2×2 栋小楼 + 树） ----------
            var oldRng = new Rng(seed * 277 + 91);
            for (int my = 0; my < M; my++)
            for (int mx = 0; mx < M; mx++)
            {
                int mi = MIdx(mx, my); if (macroBaseUse[mi] != 1) continue;
                int bx = mx * MC + MC / 2, by = my * MC + MC / 2;
                if (map.Cells[Idx(bx, by)].Terrain != TerrainType.Plain || map.Cells[Idx(bx, by)].IsRoad || map.MacroUse[Idx(bx, by)] != 1)
                {
                    // 街区中心被道路/边界占用时向街区内偏移几格寻找可用平原格
                    for (int k = 1; k <= 8 && (map.Cells[Idx(bx, by)].IsRoad || map.MacroUse[Idx(bx, by)] != 1); k++)
                    { bx = mx * MC + MC / 2 + k * 2; if (bx < mx * MC + MC - 1 && map.Cells[Idx(bx, by)].Terrain == TerrainType.Plain) break; }
                    if (map.Cells[Idx(bx, by)].Terrain != TerrainType.Plain || map.Cells[Idx(bx, by)].IsRoad || map.MacroUse[Idx(bx, by)] != 1) continue;
                }
                map.OldBuildings.Add(new OldBuildingState
                {
                    X = bx, Y = by, Width = MC, Depth = MC,
                    Height = 1.0f + oldRng.Float() * 0.6f, Variant = (byte)oldRng.Range(0, 4)
                });
            }

            // ---------- 7. 小区地块（20×15 格）与 17 个配套设施：在街区格网内部，保证临路、不重叠 ----------
            var occBlocks = new List<int[]>(); // 路网围合的街区内部矩形 {x0,y0,w,h}
            for (int i = 0; i + 1 < vLines.Count; i++)
            for (int j = 0; j + 1 < hLines.Count; j++)
            {
                int x0 = vLines[i] + GridRoadWidth, x1 = vLines[i + 1];
                int y0 = hLines[j] + GridRoadWidth, y1 = hLines[j + 1];
                int w = x1 - x0, h = y1 - y0;
                if (x0 < 0 || y0 < 0 || x0 + w > Size || y0 + h > Size) continue;
                if (w < 14 || h < 12) continue;
                bool ok = true;
                for (int yy = y0; yy < y0 + h && ok; yy++)
                for (int xx = x0; xx < x0 + w; xx++)
                {
                    int ci = Idx(xx, yy);
                    if (map.MacroUse[ci] != 2 || map.Cells[ci].Terrain != TerrainType.Plain || map.Cells[ci].IsRoad) { ok = false; break; }
                }
                if (ok && !RectTouchesRoad(map, x0, y0, w, h, 3)) ok = false;
                if (ok) occBlocks.Add(new[] { x0, y0, w, h });
            }
            var blockRng = new Rng(seed * 431 + 53);
            for (int i = occBlocks.Count - 1; i > 0; i--)
            {
                int j = blockRng.Range(0, i + 1); var tmp = occBlocks[i]; occBlocks[i] = occBlocks[j]; occBlocks[j] = tmp;
            }
            var entityDefs = new[]
            {
                new { Id = 0, Name = "港城建材一厂", Kind = EntityKind.BuildingMaterial },
                new { Id = 1, Name = "城东建材二厂", Kind = EntityKind.BuildingMaterial },
                new { Id = 2, Name = "河畔木材商", Kind = EntityKind.Timber },
                new { Id = 3, Name = "安达施工队（C）", Kind = EntityKind.ConstructionTeam },
                new { Id = 4, Name = "精工建设（B）", Kind = EntityKind.ConstructionTeam },
                new { Id = 5, Name = "远山工程队（C）", Kind = EntityKind.ConstructionTeam },
                new { Id = 6, Name = "第一小学", Kind = EntityKind.School },
                new { Id = 7, Name = "市立医院", Kind = EntityKind.Hospital },
                new { Id = 8, Name = "玩家公司", Kind = EntityKind.HQ },
                new { Id = 9, Name = "城市银行", Kind = EntityKind.Bank },
                new { Id = 10, Name = "公安局", Kind = EntityKind.Police },
                new { Id = 11, Name = "地铁站", Kind = EntityKind.Subway },
                new { Id = 12, Name = "消防局", Kind = EntityKind.FireStation },
                new { Id = 13, Name = "购物中心", Kind = EntityKind.Mall },
                new { Id = 14, Name = "市图书馆", Kind = EntityKind.Library },
                new { Id = 15, Name = "邮政局", Kind = EntityKind.PostOffice },
                new { Id = 16, Name = "体育场", Kind = EntityKind.Stadium },
            };
            var entityRng = new Rng(seed * 347 + 71);
            var blockUsed = new bool[occBlocks.Count];
            var placedEntities = new Dictionary<int, EntityState>();
            for (int e = 0; e < entityDefs.Length; e++)
            {
                int w = EntityWidths[e], d = EntityDepths[e];
                int chosen = -1;
                // 按目的挑街区：学校/医院/总部/银行/公安/地铁/消防/图书馆/邮政靠中心；建材/体育偏外围；木材靠水
                float bestScore = float.MinValue;
                for (int bi = 0; bi < occBlocks.Count; bi++)
                {
                    if (blockUsed[bi]) continue;
                    int[] b = occBlocks[bi]; if (b[2] < w + 1 || b[3] < d + 1) continue;
                    float bx = b[0] + b[2] * 0.5f, by = b[1] + b[3] * 0.5f;
                    float dc = Dist(bx, by, cxMid, cyMid);
                    float score;
                    if (e == 2)
                    {
                        // 木材商：靠近森林/水体
                        float best = float.MaxValue;
                        for (int yy = Math.Max(0, (int)by / MC - 6); yy <= Math.Min(M - 1, (int)by / MC + 6); yy++)
                        for (int xx = Math.Max(0, (int)bx / MC - 6); xx <= Math.Min(M - 1, (int)bx / MC + 6); xx++)
                        {
                            byte k = mk[MIdx(xx, yy)]; if (k == 3 || k == 4 || k == 6) { float dd = Dist(bx, by, xx * MC, yy * MC); if (dd < best) best = dd; }
                        }
                        score = -best;
                    }
                    else if (e == 0 || e == 1 || e == 16) score = dc;
                    else if (e == 13) score = dc * 0.4f;
                    else score = -dc;
                    score += entityRng.Float() * 120f;
                    if (score > bestScore) { bestScore = score; chosen = bi; }
                }
                if (chosen < 0) throw new InvalidOperationException("地图生成失败：配套设施没有可放置的位置（" + entityDefs[e].Name + "）");
                blockUsed[chosen] = true;
                int[] blk = occBlocks[chosen];
                int ex = blk[0] + blk[2] / 2, ey = blk[1] + blk[3] / 2;
                var def = entityDefs[e];
                var ent = new EntityState { Id = def.Id, Name = def.Name, Kind = def.Kind, X = ex, Y = ey, Width = w, Depth = d };
                switch (e)
                {
                    case 3: ent.Grade = TeamGrade.C; ent.BaseQuote = 100000; ent.Days = 1050; ent.Quality = 72; ent.Risk = 0.14f; ent.YearlyCost = 400000; break;
                    case 4: ent.Grade = TeamGrade.B; ent.BaseQuote = 150000; ent.Days = 610; ent.Quality = 91; ent.Risk = 0.05f; ent.YearlyCost = 800000; break;
                    case 5: ent.Grade = TeamGrade.C; ent.BaseQuote = 80000; ent.Days = 1200; ent.Quality = 68; ent.Risk = 0.18f; ent.YearlyCost = 350000; break;
                    default: ent.Grade = TeamGrade.C; break;
                }
                placedEntities[e] = ent;
            }
            for (int e = 0; e < entityDefs.Length; e++) map.Entities.Add(placedEntities[e]);

            // 小区地块：最多 220 块（其余可开发土地保留为未出让土地，用草地/泥土纹理表现）
            var lotRng = new Rng(seed * 613 + 41);
            var lots = new List<LotState>();
            const int MaxLots = 220;
            // 多种小区轮廓与尺寸：不再全是同一种矩形/正方形（宽、深均在街区内部 22×22 格内）
            int[][] lotOptions = {
                new[] { 20, 15, 0 }, new[] { 18, 18, 0 }, new[] { 22, 12, 0 }, new[] { 14, 22, 0 },
                new[] { 20, 15, 1 }, new[] { 20, 15, 2 }, new[] { 18, 14, 1 }, new[] { 16, 20, 2 }
            };
            for (int bi = 0; bi < occBlocks.Count && lots.Count < MaxLots; bi++)
            {
                if (blockUsed[bi]) continue;
                int[] b = occBlocks[bi];
                int[] opt = lotOptions[lotRng.Range(0, lotOptions.Length)];
                if (opt[0] > b[2] || opt[1] > b[3])
                {
                    opt = null;
                    foreach (var cand in lotOptions) if (cand[0] <= b[2] && cand[1] <= b[3]) { opt = cand; break; }
                    if (opt == null) continue;
                }
                int lw = opt[0], ld = opt[1]; byte shape = (byte)opt[2];
                int lx0 = b[0] + (b[2] - lw) / 2, ly0 = b[1] + (b[3] - ld) / 2;
                int lcx = lx0 + lw / 2, lcy = ly0 + ld / 2;
                lots.Add(new LotState
                {
                    Id = lots.Count, Name = $"{map.DistrictName(lcx, lcy)}·{lots.Count + 1:000} 地块",
                    X = lcx, Y = lcy, Width = lw, Depth = ld, Shape = shape,
                    Geology = (GeologyType)lotRng.Range(0, 3),
                    Style = (byte)lotRng.Range(0, LotStyleCount),
                    Area = lw * ld * MapData.CellMeters * MapData.CellMeters
                });
            }
            if (lots.Count == 0) throw new InvalidOperationException("地图生成失败：没有可开发地块");

            // ---------- 8. 分区、地质与定价 ----------
            var sorted = new List<LotState>(lots);
            sorted.Sort((a, b) => Dist(a.X, a.Y, cxMid, cyMid).CompareTo(Dist(b.X, b.Y, cxMid, cyMid)));
            int commercialCount = Math.Max(1, (int)Math.Round(lots.Count * 0.20f));
            int industrialCount = Math.Max(1, (int)Math.Round(lots.Count * 0.12f));
            for (int i = 0; i < sorted.Count; i++)
            {
                var lot = sorted[i];
                lot.Zone = i < commercialCount ? ZoneType.Commercial : i >= sorted.Count - industrialCount ? ZoneType.Industrial : ZoneType.Residential;
                float d = Dist(lot.X, lot.Y, cxMid, cyMid) / (Size * 0.5f);
                float jitter = 0.94f + lotRng.Float() * 0.12f;
                int basePrice, value;
                if (lot.Zone == ZoneType.Commercial) { basePrice = 3000000; value = 3200000; }
                else if (lot.Zone == ZoneType.Industrial) { basePrice = 1200000; value = 1400000; }
                else
                {
                    float modifier = Math.Max(0.75f, Math.Min(1.25f, 1.15f - d * 0.35f)) * jitter;
                    basePrice = (int)(2000000 * modifier / 10000) * 10000;
                    value = (int)(2100000 * modifier / 10000) * 10000;
                }
                lot.BasePrice = basePrice; lot.Value = value;
                var tags = new List<string>();
                tags.Add(lot.Zone == ZoneType.Commercial ? "商业区" : lot.Zone == ZoneType.Industrial ? "工业区" : "住宅区");
                tags.Add("新城区");
                tags.Add(map.DistrictName(lot.X, lot.Y));
                lot.Tags = string.Join(",", tags);
            }
            map.Lots = lots;

            string error;
            if (!Validate(map, out error)) throw new InvalidOperationException($"地图校验失败：{error}");
            return map;
        }

        private static void RepairRoads(MapData map, bool[] roads, Rng rng, int cx, int cy)
        {
            int n = Size, total = n * n;
            int seedCell = -1;
            for (int r = 0; r < 4000 && seedCell < 0; r++)
            {
                for (int dy = -r; dy <= r && seedCell < 0; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r) continue;
                    int x = cx + dx, y = cy + dy; if (x < 0 || y < 0 || x >= n || y >= n) continue;
                    if (roads[Idx(x, y)]) { seedCell = Idx(x, y); break; }
                }
            }
            if (seedCell < 0) throw new InvalidOperationException("地图生成失败：没有可用道路");
            var keep = new bool[total]; var q = new Queue<int>(); keep[seedCell] = true; q.Enqueue(seedCell);
            while (q.Count > 0)
            {
                int cur = q.Dequeue(); int x = cur % n, y = cur / n;
                if (x + 1 < n) { int ni = cur + 1; if (roads[ni] && !keep[ni]) { keep[ni] = true; q.Enqueue(ni); } }
                if (x > 0) { int ni = cur - 1; if (roads[ni] && !keep[ni]) { keep[ni] = true; q.Enqueue(ni); } }
                if (y + 1 < n) { int ni = cur + n; if (roads[ni] && !keep[ni]) { keep[ni] = true; q.Enqueue(ni); } }
                if (y > 0) { int ni = cur - n; if (roads[ni] && !keep[ni]) { keep[ni] = true; q.Enqueue(ni); } }
            }
            for (int i = 0; i < total; i++) roads[i] = keep[i];
        }

        private static List<int> AStarMacro(bool[] passable, int start, int goal, int noiseSeed)
        {
            int n = M, total = MB;
            int[] g = new int[total]; int[] came = new int[total]; bool[] closed = new bool[total]; int[] f = new int[total];
            for (int i = 0; i < total; i++) { g[i] = int.MaxValue; came[i] = -1; f[i] = int.MaxValue; }
            var heap = new List<int>();
            g[start] = 0; f[start] = Math.Abs(start % n - goal % n) + Math.Abs(start / n - goal / n); heap.Add(start);
            int[] dx = { 1, -1, 0, 0 }, dy = { 0, 0, 1, -1 };
            while (heap.Count > 0)
            {
                int bestIdx = 0, bestF = int.MaxValue;
                for (int k = 0; k < heap.Count; k++) { int c = heap[k]; if (f[c] < bestF) { bestF = f[c]; bestIdx = k; } }
                int cur = heap[bestIdx]; heap[bestIdx] = heap[heap.Count - 1]; heap.RemoveAt(heap.Count - 1);
                if (closed[cur]) continue; closed[cur] = true;
                if (cur == goal)
                {
                    var path = new List<int>(); for (int c = cur; c != -1; c = came[c]) path.Add(c);
                    path.Reverse(); return path;
                }
                int cxp = cur % n, cyp = cur / n;
                for (int k = 0; k < 4; k++)
                {
                    int nx = cxp + dx[k], ny = cyp + dy[k];
                    if (nx < 0 || ny < 0 || nx >= n || ny >= n) continue;
                    int ni = ny * n + nx;
                    if (!passable[ni] || closed[ni]) continue;
                    int w = 1 + (Hash2(nx, ny, noiseSeed + 17) > 0.65f ? 1 : 0);
                    int ng = g[cur] + w;
                    if (ng < g[ni])
                    {
                        g[ni] = ng; came[ni] = cur;
                        f[ni] = ng + Math.Abs(nx - goal % n) + Math.Abs(ny - goal / n);
                        heap.Add(ni);
                    }
                }
            }
            return null;
        }

        private static bool RectTouchesRoad(MapData map, int x0, int y0, int w, int d, int radius)
        {
            for (int y = y0 - radius; y < y0 + d + radius; y++)
            for (int x = x0 - radius; x < x0 + w + radius; x++)
            {
                if (x < 0 || y < 0 || x >= Size || y >= Size) continue;
                if (x >= x0 && x < x0 + w && y >= y0 && y < y0 + d) continue;
                if (map.Cells[Idx(x, y)].IsRoad) return true;
            }
            return false;
        }

        private static bool RectRectUse(MapData map, int x0, int y0, int w, int d, byte use)
        {
            if (x0 < 0 || y0 < 0 || x0 + w > Size || y0 + d > Size) return false;
            for (int y = y0; y < y0 + d; y++)
            for (int x = x0; x < x0 + w; x++)
            {
                int i = Idx(x, y);
                if (map.MacroUse[i] != use || map.Cells[i].IsRoad || map.Cells[i].Terrain != TerrainType.Plain) return false;
            }
            return true;
        }

        private int NearestRoadIndex(MapData map, int x, int y)
        {
            int w = map.Width, h = map.Height;
            x = Math.Max(0, Math.Min(w - 1, x)); y = Math.Max(0, Math.Min(h - 1, y));
            for (int r = 0; r <= 40; r++)
            {
                int x0 = Math.Max(0, x - r), x1 = Math.Min(w - 1, x + r), y0 = Math.Max(0, y - r), y1 = Math.Min(h - 1, y + r);
                for (int xx = x0; xx <= x1; xx++)
                {
                    if (map.Cells[y0 * w + xx].IsRoad) return y0 * w + xx;
                    if (map.Cells[y1 * w + xx].IsRoad) return y1 * w + xx;
                }
                for (int yy = y0; yy <= y1; yy++)
                {
                    if (map.Cells[yy * w + x0].IsRoad) return yy * w + x0;
                    if (map.Cells[yy * w + x1].IsRoad) return yy * w + x1;
                }
            }
            return -1;
        }

        private int[] distCache; private Queue<int> bfsQueue;
        public int RoadDistance(MapData map, int ax, int ay, int bx, int by)
        {
            int w = map.Width, h = map.Height;
            int s = NearestRoadIndex(map, ax, ay), t = NearestRoadIndex(map, bx, by);
            if (s < 0 || t < 0) return 9999;
            if (s == t) return 2;
            int total = w * h;
            if (distCache == null || distCache.Length != total) { distCache = new int[total]; bfsQueue = new Queue<int>(); }
            for (int i = 0; i < distCache.Length; i++) distCache[i] = -1;
            bfsQueue.Clear(); distCache[s] = 0; bfsQueue.Enqueue(s);
            while (bfsQueue.Count > 0)
            {
                int cur = bfsQueue.Dequeue(); if (cur == t) return distCache[cur] + 2;
                int x = cur % w, y = cur / w; int nd = distCache[cur] + 1;
                // 8 邻域：新随机地图的路网由 8 方向 A* 折线栅格化而来（对角相邻），必须允许斜向通行才能连通
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy; if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    int ni = ny * w + nx; if (!map.Cells[ni].IsRoad || distCache[ni] >= 0) continue;
                    distCache[ni] = nd; bfsQueue.Enqueue(ni);
                }
            }
            return 9999;
        }

        public bool Validate(MapData map, out string error)
        {
            int n = Size; int total = n * n;
            // 1. 统计地形与道路
            int hill = 0, mountain = 0, forest = 0, river = 0, lake = 0, coast = 0, oldCount = 0, newCount = 0, roadCount = 0;
            int start = -1;
            for (int i = 0; i < total; i++)
            {
                var c = map.Cells[i];
                switch (c.Terrain)
                {
                    case TerrainType.Hill: hill++; break;
                    case TerrainType.Mountain: mountain++; break;
                    case TerrainType.Forest: forest++; break;
                    case TerrainType.River: river++; break;
                    case TerrainType.Lake: lake++; break;
                    case TerrainType.Coast: coast++; break;
                }
                if (map.MacroUse[i] == 1) oldCount++; else if (map.MacroUse[i] == 2) newCount++;
                if (c.IsRoad)
                {
                    roadCount++; if (start < 0) start = i;
                    if (c.Terrain != TerrainType.Plain) { error = "道路穿过丘陵/山地/森林/水域"; return false; }
                }
                if (c.Terrain != TerrainType.Plain && map.MacroUse[i] != 0) { error = "非平原地形上不应有老城/可开发用地"; return false; }
            }
            if (coast != CoastCellsTarget || hill != HillCellsTarget || mountain != MountainCellsTarget || forest != ForestCellsTarget || river != RiverCellsTarget || lake != LakeCellsTarget)
            { error = $"地形占比不符合目标（丘陵{hill}/山地{mountain}/森林{forest}/河流{river}/湖泊{lake}/海岸{coast}）"; return false; }
            if (oldCount + newCount + roadCount + coast + hill + mountain + forest + river + lake != total) { error = "用地分类合计不等于总格数"; return false; }

            // 2. 道路连通
            var seen = new bool[total]; var q = new Queue<int>(); seen[start] = true; q.Enqueue(start);
            while (q.Count > 0)
            {
                int cur = q.Dequeue(); int x = cur % n, y = cur / n;
                if (x + 1 < n) { int ni = cur + 1; if (map.Cells[ni].IsRoad && !seen[ni]) { seen[ni] = true; q.Enqueue(ni); } }
                if (x > 0) { int ni = cur - 1; if (map.Cells[ni].IsRoad && !seen[ni]) { seen[ni] = true; q.Enqueue(ni); } }
                if (y + 1 < n) { int ni = cur + n; if (map.Cells[ni].IsRoad && !seen[ni]) { seen[ni] = true; q.Enqueue(ni); } }
                if (y > 0) { int ni = cur - n; if (map.Cells[ni].IsRoad && !seen[ni]) { seen[ni] = true; q.Enqueue(ni); } }
            }
            for (int i = 0; i < total; i++) if (map.Cells[i].IsRoad && !seen[i]) { error = "存在断流道路"; return false; }

            // 3. 地块 / 配套设施 / 老城街区
            var used = new bool[total];
            if (map.Lots.Count < 6) { error = "可竞拍地块不足 6 块"; return false; }
            foreach (var lot in map.Lots)
            {
                int w = lot.Width > 0 ? lot.Width : LotWidth, d = lot.Depth > 0 ? lot.Depth : LotDepth;
                int x0 = lot.X - w / 2, y0 = lot.Y - d / 2;
                if (!RectRectUse(map, x0, y0, w, d, 2)) { error = $"{lot.Name} 不在可开发土地或压路"; return false; }
                if (RectOverlaps(used, x0, y0, w, d)) { error = $"{lot.Name} 与其他地块重叠"; return false; }
                MarkRect(used, x0, y0, w, d, true);
                if (!RectTouchesRoad(map, x0, y0, w, d, 20)) { error = $"{lot.Name} 不临路"; return false; }
            }
            int reachableLots = 0;
            foreach (var lot in map.Lots) if (NearestRoadIndex(map, lot.X, lot.Y) >= 0) reachableLots++;
            if (reachableLots < (int)Math.Ceiling(map.Lots.Count * 0.7)) { error = $"道路只能到达 {reachableLots}/{map.Lots.Count} 个小区，低于 70%"; return false; }
            foreach (var e in map.Entities)
            {
                int w = e.Width > 0 ? e.Width : 5, d = e.Depth > 0 ? e.Depth : 5;
                int x0 = e.X - w / 2, y0 = e.Y - d / 2;
                if (!RectRectUse(map, x0, y0, w, d, 2)) { error = $"{e.Name} 不在可开发土地或压路"; return false; }
                if (RectOverlaps(used, x0, y0, w, d)) { error = $"{e.Name} 与其他建筑重叠"; return false; }
                MarkRect(used, x0, y0, w, d, true);
                if (!RectTouchesRoad(map, x0, y0, w, d, 20)) { error = $"{e.Name} 不临路"; return false; }
            }
            if (map.Entities.Count != EntityWidths.Length) { error = $"经营主体数量应为 {EntityWidths.Length}"; return false; }
            foreach (var b in map.OldBuildings)
            {
                if (b.X < 0 || b.Y < 0 || b.X >= n || b.Y >= n) { error = "老城街区越界"; return false; }
                int ci = Idx(b.X, b.Y);
                if (map.MacroUse[ci] != 1 || map.Cells[ci].Terrain != TerrainType.Plain) { error = "老城街区不在老城区"; return false; }
            }
            if (map.DistrictCenters.Count < 4) { error = "市辖区数量不足"; return false; }
            error = ""; return true;
        }

        private static bool RectOverlaps(bool[] used, int x0, int y0, int w, int d)
        {
            for (int y = y0; y < y0 + d; y++) for (int x = x0; x < x0 + w; x++) if (used[Idx(x, y)]) return true;
            return false;
        }
        private static void MarkRect(bool[] used, int x0, int y0, int w, int d, bool value)
        {
            for (int y = y0; y < y0 + d; y++) for (int x = x0; x < x0 + w; x++) used[Idx(x, y)] = value;
        }
    }
}
