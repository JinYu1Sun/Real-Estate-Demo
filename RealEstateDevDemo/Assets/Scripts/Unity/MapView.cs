using System;
using System.Collections.Generic;
using RealEstateDemo.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace RealEstateDemo.Unity
{
    public class MapView : MonoBehaviour
    {
        private const float CellSize = 1f;        // 1 格 = 1 Unity 单位 = 10m
        public const float HeightScale = 5f;      // 视觉高度夸张倍数
        private GameObject gridRoot;
        private Material terrainMaterial;
        private float gridStrength = 1f;
        private readonly Dictionary<int, GameObject> lotTiles = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, GameObject> lotArrows = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, Vector3> arrowBase = new Dictionary<int, Vector3>();
        private float arrowClock;
        public event Action<int> LotClicked;

        private readonly List<Matrix4x4>[] oldWalls = { new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>() };
        private readonly List<Matrix4x4>[] oldRoofs = { new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>() };
        private Mesh oldWallMesh, oldRoofMesh;
        private Material[] oldWallMats, oldRoofMats;
        private readonly List<Matrix4x4> treeMatrices = new List<Matrix4x4>();
        private Mesh treeMesh; private Material treeMat;
        private readonly List<Matrix4x4> lampMatrices = new List<Matrix4x4>();
        private Material lampMat; private Mesh lampMesh;
        private readonly Matrix4x4[] batchBuffer = new Matrix4x4[1023];
        private ProceduralTerrain worldTerrain; // 新随机地图的地形（非空时用新地形高度与新渲染模块）

        // 旧版地形视觉高度：普通地面 ×5，丘陵/山地再额外 ×3（仅旧版 MapView 自带地形使用）
        private static float VisualHeight(GridCell cell)
        {
            float mul = (cell.Terrain == TerrainType.Hill || cell.Terrain == TerrainType.Mountain) ? HeightScale * 3f : HeightScale;
            return cell.Height * mul;
        }

        // 世界高度：新随机地图 = 阶段一地形高度 × WorldHeightScale（与 TerrainRenderer / 人行道 / 建筑 Mesh 一致）；旧版 = VisualHeight
        private float HeightAt(MapData map, int x, int y)
        {
            if (worldTerrain != null)
            {
                int w = worldTerrain.Width, h = worldTerrain.Height;
                x = Mathf.Clamp(x, 0, w - 1); y = Mathf.Clamp(y, 0, h - 1);
                return worldTerrain.Heights[y * w + x] * worldTerrain.WorldHeightScale;
            }
            return VisualHeight(map.Cell(Mathf.Clamp(x, 0, map.Width - 1), Mathf.Clamp(y, 0, map.Height - 1)));
        }

        public Vector3 CellToWorld(MapData map, int x, int y, float offset = 0)
        {
            int w = map.Width, h = map.Height;
            x = Mathf.Clamp(x, 0, w - 1); y = Mathf.Clamp(y, 0, h - 1);
            float hh = HeightAt(map, x, y);
            return new Vector3((x - w * 0.5f + 0.5f) * CellSize, hh + offset, (y - h * 0.5f + 0.5f) * CellSize);
        }

        private Vector3 WorldPos(MapData map, float fx, float fz, float offset)
        {
            int cx = Mathf.Clamp((int)fx, 0, map.Width - 1), cy = Mathf.Clamp((int)fz, 0, map.Height - 1);
            float h = HeightAt(map, cx, cy);
            return new Vector3((fx - map.Width * 0.5f + 0.5f) * CellSize, h + offset, (fz - map.Height * 0.5f + 0.5f) * CellSize);
        }

        public void Rebuild(GameCore game)
        {
            lotTiles.Clear(); lotArrows.Clear(); arrowBase.Clear();
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i);
                if (ch == null) continue;
                var oldTr = ch.GetComponent<TerrainRenderer>();
                if (oldTr != null) oldTr.Clear();
                Destroy(ch.gameObject);
            }
            treeMatrices.Clear(); lampMatrices.Clear();
            for (int v = 0; v < oldWalls.Length; v++) { oldWalls[v].Clear(); oldRoofs[v].Clear(); }
            var map = game.Map;
            worldTerrain = map != null ? map.Terrain : null;
            if (game.World != null && worldTerrain != null)
            {
                // 新随机地图（阶段一~五）：地形 / 规划贴图 + 3D 道路与人行道 + 程序化建筑由新渲染模块统一生成；
                // 坐标系与旧 MapView 对齐（地图中心在原点），父节点整体平移到 (-W/2+0.5, 0, -H/2+0.5)。
                var rootGo = new GameObject("ProceduralWorld");
                rootGo.transform.SetParent(transform, false);
                rootGo.transform.localPosition = new Vector3(-map.Width * 0.5f + 0.5f, 0f, -map.Height * 0.5f + 0.5f);
                var tr = rootGo.AddComponent<TerrainRenderer>();
                tr.Build(worldTerrain, null); // 自然地貌底色（关闭规划叠加色块）；道路格用沥青灰底，红色等级色只用在路网页
                tr.SetRoad(map.Roads, true);
                if (map.Sidewalks != null) SidewalkMeshGenerator.Build(map.Sidewalks, worldTerrain, rootGo.transform);
                if (map.Buildings != null) BuildingMeshFactory.Build(map.Buildings, worldTerrain, rootGo.transform, 30000, false);
            }
            else
            {
                BuildTerrain(game.Map); BuildOldTown(game.Map); BuildForest(game.Map); BuildStreetFurniture(game.Map); AddLotGreenery(game);
            }
            BuildDistrictLabels(game.Map);
            foreach (var lot in game.State.Lots) BuildLot(game, lot);
            foreach (var entity in game.Map.Entities) BuildEntity(game.Map, entity);
        }

        public void RefreshTiles(GameCore game)
        {
            if (game == null || game.State == null) return;
            if (game.State.Auction == null) game.State.Auction = new AuctionState();
            SyncArrows(game);
            var auction = game.State.Auction;
            bool picking = game.State.Phase == GamePhase.YearSelect && auction.Active;
            foreach (var lot in game.State.Lots)
            {
                GameObject tile;
                if (!lotTiles.TryGetValue(lot.Id, out tile) || tile == null) continue;
                bool offered = picking && auction.OfferedLotIds.Contains(lot.Id);
                bool current = auction.Current != null && auction.Current.LotId == lot.Id;
                bool hasProject = game.State.ProjectOf(lot.Id) != null;
                bool visible = lot.IsOwned || current || offered || hasProject;
                if (tile.activeSelf != visible) tile.SetActive(visible);
                if (!visible) continue;
                var renderer = tile.GetComponent<Renderer>();
                if (renderer != null) renderer.sharedMaterial = FlatMaterial(TileColor(game, lot));
                var label = tile.GetComponentInChildren<TextMesh>();
                if (label != null)
                {
                    label.text = TileLabel(game, lot);
                    bool zoomedIn = Camera.main != null && Vector3.Distance(Camera.main.transform.position, tile.transform.position) <= 460f;
                    var lr = label.GetComponent<MeshRenderer>();
                    if (lr != null) lr.enabled = zoomedIn && (offered || current || lot.IsOwned);
                }
            }
        }

        private void SyncArrows(GameCore game)
        {
            if (game == null || game.State == null) return;
            if (game.State.Auction == null) game.State.Auction = new AuctionState();
            var wanted = new HashSet<int>();
            var auction = game.State.Auction;
            if (game.State.Phase == GamePhase.YearSelect && auction.Active)
                foreach (int id in auction.PlayerPicks) wanted.Add(id);
            if (game.State.Phase == GamePhase.Auction && auction.Current != null) wanted.Add(auction.Current.LotId);
            var stale = new List<int>();
            foreach (var pair in lotArrows)
                if (!wanted.Contains(pair.Key)) { if (pair.Value != null) Destroy(pair.Value); stale.Add(pair.Key); }
            foreach (int id in stale) { lotArrows.Remove(id); arrowBase.Remove(id); }
            foreach (int id in wanted)
            {
                if (lotArrows.ContainsKey(id)) continue;
                var lot = game.State.Lots.Find(l => l.Id == id);
                if (lot == null) continue;
                lotArrows[id] = CreateArrow(id, CellToWorld(game.Map, lot.X, lot.Y, 4f));
            }
        }

        private GameObject CreateArrow(int lotId, Vector3 basePosition)
        {
            var root = new GameObject("Lot arrow " + lotId);
            root.transform.SetParent(transform, false);
            root.transform.position = basePosition;
            root.transform.localScale = Vector3.one * 8f;
            arrowBase[lotId] = basePosition;
            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shaft.name = "Arrow shaft"; Destroy(shaft.GetComponent<Collider>());
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localPosition = new Vector3(0, 1.15f, 0);
            shaft.transform.localScale = new Vector3(.5f, 1.6f, .5f);
            shaft.GetComponent<Renderer>().sharedMaterial = FlatMaterial(new Color(1f, .30f, .12f));
            var vertices = new List<Vector3>
            {
                new Vector3(0, -.9f, 0), new Vector3(-.85f, .35f, -.85f), new Vector3(.85f, .35f, -.85f),
                new Vector3(.85f, .35f, .85f), new Vector3(-.85f, .35f, .85f)
            };
            var triangles = new List<int> { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 1, 3, 2, 1, 4, 3 };
            var mesh = new Mesh { name = "Arrow head" };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var head = new GameObject("Arrow head"); head.transform.SetParent(root.transform, false);
            head.AddComponent<MeshFilter>().sharedMesh = mesh;
            head.AddComponent<MeshRenderer>().sharedMaterial = FlatMaterial(new Color(1f, .45f, .08f));
            return root;
        }

        private void Update()
        {
            if (lotArrows.Count > 0)
            {
                arrowClock += Time.deltaTime;
                foreach (var pair in lotArrows)
                {
                    if (pair.Value == null) continue;
                    Vector3 basePosition;
                    if (!arrowBase.TryGetValue(pair.Key, out basePosition)) continue;
                    pair.Value.transform.position = basePosition + new Vector3(0, Mathf.Sin(arrowClock * 3f) * 2f, 0);
                    pair.Value.transform.localRotation = Quaternion.Euler(0, arrowClock * 90f, 0);
                }
            }
            DrawOldTown();
            DrawForest();
            DrawLamps();
        }

        private static Color TileColor(GameCore game, LotState lot)
        {
            var a = game.State.Auction;
            if (a.Current != null && a.Current.LotId == lot.Id) return new Color(0.85f, 0.30f, 0.25f);
            if (lot.IsOwned)
                return lot.OwnerCompanyId == 0 ? new Color(0.18f, 0.65f, 0.42f) : new Color(0.30f, 0.35f, 0.45f);
            if (game.State.Phase == GamePhase.YearSelect && a.PlayerPicks.Contains(lot.Id)) return new Color(0.30f, 0.80f, 0.50f);
            if (game.State.Phase == GamePhase.YearSelect && a.OfferedLotIds.Contains(lot.Id)) return new Color(0.70f, 0.60f, 0.42f);
            return new Color(0.48f, 0.40f, 0.30f); // 未出让土地：泥土色，不用高亮黄色
        }

        private static string TileLabel(GameCore game, LotState lot)
        {
            if (lot.IsOwned)
            {
                var owner = game.State.Companies.Find(c => c.Id == lot.OwnerCompanyId);
                return owner != null ? owner.Name : "";
            }
            return lot.Name;
        }

        // ---------- 地形：4000×4000 贴图（2×2 像素/格）+ 逐格网格 Shader ----------
        private Texture2D terrainPlainTex;

        private void BuildTerrain(MapData map)
        {
            int size = MapData.Size;
            var cellColors = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int idx = y * size + x;
                var cell = map.Cells[idx];
                Color c = TerrainColor(cell.Terrain);
                if (cell.Terrain == TerrainType.Mountain)
                {
                    float elevT = Mathf.Clamp01((cell.Height - 5f) / 5f);
                    c = Color.Lerp(c, new Color(0.80f, 0.79f, 0.76f), elevT * 0.85f); // 越高越接近裸露岩石/雪顶
                }
                else if (cell.Terrain == TerrainType.Hill)
                {
                    float elevT = Mathf.Clamp01((cell.Height - 2f) / 3f);
                    c = Color.Lerp(c, new Color(0.46f, 0.45f, 0.34f), elevT * 0.55f);
                }
                if (cell.IsRoad) c = new Color(0.16f, 0.17f, 0.19f);
                else
                {
                    byte use = map.MacroUse[idx];
                    bool nearRoad = (x > 0 && map.Cells[idx - 1].IsRoad) || (x < size - 1 && map.Cells[idx + 1].IsRoad) || (y > 0 && map.Cells[idx - size].IsRoad) || (y < size - 1 && map.Cells[idx + size].IsRoad);
                    if (use == 1)
                    {
                        c = Color.Lerp(c, new Color(0.44f, 0.40f, 0.35f), 0.76f); // 老城区：灰褐石板/屋顶肌理
                        float ov = 0.93f + Hash(x >> 1, y >> 1, map.Seed + 17) * 0.14f;
                        c = new Color(c.r * ov, c.g * ov, c.b * ov, 1f);
                        if (nearRoad) c = new Color(0.52f, 0.50f, 0.45f);         // 老城区沿路人行道（浅灰石材，避免过亮发白）
                    }
                    else if (use == 2)
                    {
                        // 可开发/未出让土地：黄褐色裸土与田块纹理；沿道路一圈为绿色绿化带
                        float pk = Hash(x >> 2, y >> 2, map.Seed + 33);
                        Color earth = Color.Lerp(new Color(0.58f, 0.47f, 0.28f), new Color(0.49f, 0.42f, 0.25f), pk);
                        c = Color.Lerp(c, earth, 0.88f);
                        float dv = 0.90f + Hash(x >> 2, y >> 2, map.Seed + 35) * 0.20f;
                        c = new Color(c.r * dv, c.g * dv, c.b * dv, 1f);
                        if (nearRoad) c = new Color(0.27f, 0.52f, 0.22f);
                    }
                    float hl = map.Cell(Mathf.Max(0, x - 1), y).Height, hr = map.Cell(Mathf.Min(size - 1, x + 1), y).Height;
                    float hd = map.Cell(x, Mathf.Max(0, y - 1)).Height, hu = map.Cell(x, Mathf.Min(size - 1, y + 1)).Height;
                    float shade = Mathf.Clamp(1f + (hl - hr) * 42f + (hd - hu) * 30f, 0.72f, 1.28f);
                    int d = map.MacroDistrict[(y / MapData.MacroCells) * MapData.MacroSize + (x / MapData.MacroCells)];
                    float dt = 0.96f + (d % 3) * 0.03f;
                    c = new Color(c.r * shade * dt, c.g * shade * dt, c.b * shade * (dt + (d % 2 == 0 ? 0f : 0.02f)), 1f);
                }
                cellColors[idx] = c;
            }

            // 未画网格线的地形贴图：4000×4000（每格 2×2 像素）
            const int plainSize = 4000;
            var plainPixels = new Color32[plainSize * plainSize];
            for (int py = 0; py < plainSize; py++)
            {
                int cy = py >> 1;
                for (int px = 0; px < plainSize; px++)
                    plainPixels[py * plainSize + px] = cellColors[cy * size + (px >> 1)];
            }
            terrainPlainTex = new Texture2D(plainSize, plainSize, TextureFormat.RGBA32, true);
            terrainPlainTex.filterMode = FilterMode.Trilinear; terrainPlainTex.wrapMode = TextureWrapMode.Clamp; terrainPlainTex.anisoLevel = 4;
            terrainPlainTex.SetPixels32(plainPixels); terrainPlainTex.Apply(true, true);

            // 粗地形网格：每 10 格（100m）一个顶点
            int step = 5, vps = size / step + 1;
            var vertices = new Vector3[vps * vps]; var uvs = new Vector2[vps * vps];
            var triangles = new int[(vps - 1) * (vps - 1) * 6];
            for (int j = 0; j < vps; j++)
            for (int i = 0; i < vps; i++)
            {
                int gx = Mathf.Min(size - 1, i * step), gy = Mathf.Min(size - 1, j * step);
                vertices[j * vps + i] = new Vector3((gx - size * 0.5f) * CellSize, VisualHeight(map.Cells[gy * size + gx]), (gy - size * 0.5f) * CellSize);
                uvs[j * vps + i] = new Vector2(gx / (float)size, gy / (float)size);
            }
            int t = 0;
            for (int j = 0; j < vps - 1; j++)
            for (int i = 0; i < vps - 1; i++)
            {
                int a = j * vps + i, b = a + 1, c = a + vps, d = c + 1;
                triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
            }
            var mesh = new Mesh { name = "2000x2000 Terrain" };
            mesh.indexFormat = IndexFormat.UInt32; // 401×401=160801 个顶点，必须用 32 位索引
            mesh.vertices = vertices; mesh.uv = uvs; mesh.triangles = triangles;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject("Terrain"); go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            // 使用 Unity 内置 Standard 材质直接显示 4000×4000 地形贴图（最稳定，颜色不会被自定义 Shader 影响）
            var shader = Shader.Find("Standard");
            terrainMaterial = new Material(shader);
            terrainMaterial.mainTexture = terrainPlainTex;
            terrainMaterial.SetFloat("_Glossiness", 0.05f); terrainMaterial.SetFloat("_Metallic", 0f);
            renderer.sharedMaterial = terrainMaterial; renderer.receiveShadows = true; renderer.shadowCastingMode = ShadowCastingMode.On;
        }

        private static Color TerrainColor(TerrainType type)
        {
            switch (type)
            {
                case TerrainType.Coast: return new Color(0.70f, 0.65f, 0.43f);
                case TerrainType.Hill: return new Color(0.30f, 0.43f, 0.26f);
                case TerrainType.Mountain: return new Color(0.50f, 0.48f, 0.45f);
                case TerrainType.Forest: return new Color(0.16f, 0.34f, 0.17f);
                case TerrainType.Lake: return new Color(0.12f, 0.43f, 0.62f);
                case TerrainType.River: return new Color(0.10f, 0.38f, 0.58f);
                default: return new Color(0.43f, 0.57f, 0.35f);
            }
        }

        // ---------- 街道家具：沿道路分布的路灯 ----------
        private void BuildStreetFurniture(MapData map)
        {
            for (int y = 1; y < MapData.Size - 1; y += 1)
            for (int x = 1; x < MapData.Size - 1; x += 1)
            {
                int i = y * MapData.Size + x;
                if (!map.Cells[i].IsRoad) continue;
                if (Hash(x, y, map.Seed + 61) > 0.0022f) continue;
                Vector3 p = CellToWorld(map, x, y, 0.05f);
                lampMatrices.Add(Matrix4x4.TRS(p, Quaternion.identity, new Vector3(0.12f, 1.3f, 0.12f)));
            }
        }

        private void DrawLamps()
        {
            if (lampMatrices.Count == 0) return;
            if (lampMesh == null) lampMesh = CreateBoxMesh();
            if (lampMat == null)
            {
                lampMat = new Material(Shader.Find("Standard")) { color = new Color(0.32f, 0.34f, 0.36f) };
                lampMat.enableInstancing = true; lampMat.SetFloat("_Glossiness", 0.25f);
            }
            DrawInstanced(lampMesh, lampMat, lampMatrices);
        }

        // ---------- 小区内部与四角绿植 ----------
        private void AddLotGreenery(GameCore game)
        {
            var map = game.Map;
            foreach (var lot in game.State.Lots)
            {
                int w = lot.Width > 0 ? lot.Width : MapGenerator.LotWidth, d = lot.Depth > 0 ? lot.Depth : MapGenerator.LotDepth;
                float[][] spots =
                {
                    new[] { -0.5f, -0.5f }, new[] { 0.5f, -0.5f }, new[] { -0.5f, 0.5f }, new[] { 0.5f, 0.5f },
                    new[] { -0.15f, 0f }, new[] { 0.15f, 0f }
                };
                for (int k = 0; k < spots.Length; k++)
                {
                    float fx = lot.X + spots[k][0] * (w - 4);
                    float fz = lot.Y + spots[k][1] * (d - 4) + (Hash(lot.Id, k, map.Seed + 71) - 0.5f) * 1.5f;
                    float sc = 0.32f + Hash(lot.Id + k, 5, map.Seed + 73) * 0.18f;
                    float hh = 0.9f + Hash(lot.Id, k + 3, map.Seed + 79) * 0.45f;
                    treeMatrices.Add(Matrix4x4.TRS(WorldPos(map, fx, fz, 0.04f), Quaternion.Euler(0, Hash(lot.Id, k, 7) * 360f, 0), new Vector3(sc, hh, sc)));
                }
            }
        }

        // ---------- 市辖区标签 A区/B区/C区… ----------
        private void BuildDistrictLabels(MapData map)
        {
            for (int d = 0; d < map.DistrictCenters.Count; d++)
            {
                int mx = map.DistrictCenters[d][0], my = map.DistrictCenters[d][1];
                int cx = Mathf.Clamp(mx * MapData.MacroCells + MapData.MacroCells / 2, 0, map.Width - 1);
                int cy = Mathf.Clamp(my * MapData.MacroCells + MapData.MacroCells / 2, 0, map.Height - 1);
                var go = new GameObject("District " + (char)('A' + d));
                go.transform.SetParent(transform, false);
                go.transform.position = CellToWorld(map, cx, cy, 14f);
                go.transform.rotation = Quaternion.Euler(52f, 45f, 0f);
                var text = go.AddComponent<TextMesh>();
                text.text = ((char)('A' + d)) + "区";
                text.fontSize = 72; text.characterSize = 2.5f;
                text.anchor = TextAnchor.MiddleCenter; text.alignment = TextAlignment.Center;
                text.color = new Color(1f, 1f, 1f, 0.88f);
            }
        }

        // ---------- 老城区：每个 200m×200m 街区簇里生成 2×2 栋小楼 + 少量行道树 ----------
        private void BuildOldTown(MapData map)
        {
            if (map.OldBuildings.Count == 0) return;
            if (oldWallMesh == null) oldWallMesh = CreateBoxMesh();
            if (oldRoofMesh == null) oldRoofMesh = CreateHipRoofMesh();
            EnsureOldTownMaterials();
            // 不再按 3×3 规则方格摆放；在每个老城片区内随机散点布置小楼，并避开道路/人行道（≥2 格）
            foreach (var b in map.OldBuildings)
            {
                for (int k = 0; k < 10; k++)
                {
                    float fx = b.X + (Hash(b.X + k * 13, b.Y + k * 5, map.Seed + 3) - 0.5f) * 17f;
                    float fy = b.Y + (Hash(b.X + k * 7, b.Y + k * 17, map.Seed + 7) - 0.5f) * 17f;
                    int hx = Mathf.Clamp(Mathf.RoundToInt(fx), 0, MapData.Size - 1);
                    int hy = Mathf.Clamp(Mathf.RoundToInt(fy), 0, MapData.Size - 1);
                    int ci = hy * MapData.Size + hx;
                    if (map.Cells[ci].IsRoad || map.MacroUse[ci] != 1 || map.Cells[ci].Terrain != TerrainType.Plain) continue;
                    if (NearRoad(map, hx, hy, 2)) continue;
                    int variant = (b.Variant + k + (int)(Hash(hx, hy, map.Seed + 11) * 4f)) % 4;
                    float wallH = 1.7f + Hash(hx, hy, map.Seed + 13) * 1.1f;
                    Vector3 p = CellToWorld(map, hx, hy, 0.05f);
                    float w = 2.5f, dp = 2.3f;
                    Matrix4x4 wall = Matrix4x4.TRS(p, Quaternion.identity, new Vector3(w, wallH, dp));
                    Matrix4x4 roof = Matrix4x4.TRS(p + new Vector3(0, wallH, 0), Quaternion.identity, new Vector3(w * 1.08f, 0.8f + Hash(hx, hy, map.Seed + 17) * 0.35f, dp * 1.08f));
                    oldWalls[variant].Add(wall); oldRoofs[variant].Add(roof);
                }
                for (int k = 0; k < 2; k++)
                {
                    float fx = b.X + (Hash(b.X + k * 31, b.Y, map.Seed + 21) - 0.5f) * 15f;
                    float fz = b.Y + (Hash(b.X, b.Y + k * 37, map.Seed + 23) - 0.5f) * 15f;
                    int cx = Mathf.Clamp((int)fx, 0, MapData.Size - 1), cy = Mathf.Clamp((int)fz, 0, MapData.Size - 1);
                    if (map.Cells[cy * MapData.Size + cx].IsRoad || NearRoad(map, cx, cy, 2)) continue;
                    float sc = 0.35f + Hash(cx + k, cy, map.Seed + 29) * 0.2f;
                    float hh = 0.9f + Hash(cx, cy + k, map.Seed + 31) * 0.5f;
                    treeMatrices.Add(Matrix4x4.TRS(WorldPos(map, fx, fz, 0.03f), Quaternion.Euler(0, Hash(cx, cy, k) * 360f, 0), new Vector3(sc, hh, sc)));
                }
            }
        }

        private void EnsureOldTownMaterials()
        {
            if (oldWallMats != null) return;
            var shader = Shader.Find("Standard");
            Color[] wallColors = { new Color(0.62f, 0.55f, 0.46f), new Color(0.55f, 0.50f, 0.44f), new Color(0.68f, 0.60f, 0.48f), new Color(0.50f, 0.47f, 0.43f) };
            Color[] roofColors = { new Color(0.55f, 0.24f, 0.16f), new Color(0.42f, 0.40f, 0.38f), new Color(0.48f, 0.30f, 0.20f), new Color(0.35f, 0.38f, 0.42f) };
            oldWallMats = new Material[4]; oldRoofMats = new Material[4];
            for (int i = 0; i < 4; i++)
            {
                oldWallMats[i] = new Material(shader) { color = wallColors[i] }; oldWallMats[i].enableInstancing = true; oldWallMats[i].SetFloat("_Glossiness", 0.06f); oldWallMats[i].SetFloat("_Metallic", 0f);
                oldRoofMats[i] = new Material(shader) { color = roofColors[i] }; oldRoofMats[i].enableInstancing = true; oldRoofMats[i].SetFloat("_Glossiness", 0.12f); oldRoofMats[i].SetFloat("_Metallic", 0f);
            }
        }

        private void DrawOldTown()
        {
            if (oldWallMesh == null || oldWallMats == null) return;
            for (int v = 0; v < oldWalls.Length; v++)
            {
                DrawInstanced(oldWallMesh, oldWallMats[v], oldWalls[v]);
                DrawInstanced(oldRoofMesh, oldRoofMats[v], oldRoofs[v]);
            }
        }

        // ---------- 森林：每个森林宏观格种一片松树 ----------
        private void BuildForest(MapData map)
        {
            int mc = MapData.MacroCells;
            for (int my = 0; my < MapData.MacroSize; my++)
            for (int mx = 0; mx < MapData.MacroSize; mx++)
            {
                int cx = mx * mc + mc / 2, cy = my * mc + mc / 2;
                if (map.Cell(cx, cy).Terrain != TerrainType.Forest) continue;
                for (int k = 0; k < 16; k++)
                {
                    float fx = mx * mc + Hash(mx * 13 + k, my, map.Seed + 41) * mc;
                    float fz = my * mc + Hash(mx, my * 17 + k, map.Seed + 43) * mc;
                    int gx = Mathf.Clamp((int)fx, 0, MapData.Size - 1), gy = Mathf.Clamp((int)fz, 0, MapData.Size - 1);
                    if (map.Cells[gy * MapData.Size + gx].Terrain != TerrainType.Forest) continue;
                    float sc = 0.32f + Hash(gx + k, gy, map.Seed + 47) * 0.22f;
                    float hh = 1.0f + Hash(gx, gy + k, map.Seed + 49) * 0.7f;
                    treeMatrices.Add(Matrix4x4.TRS(WorldPos(map, fx, fz, 0.03f), Quaternion.Euler(0, Hash(gx, gy, k * 3) * 360f, 0), new Vector3(sc, hh, sc)));
                }
            }
        }

        private void DrawForest()
        {
            if (treeMatrices.Count == 0) return;
            if (treeMesh == null) treeMesh = CreateTreeMesh();
            if (treeMat == null)
            {
                treeMat = new Material(Shader.Find("Standard")) { color = new Color(0.10f, 0.30f, 0.12f) };
                treeMat.enableInstancing = true; treeMat.SetFloat("_Glossiness", 0.04f); treeMat.SetFloat("_Metallic", 0f);
            }
            DrawInstanced(treeMesh, treeMat, treeMatrices);
        }

        private void DrawInstanced(Mesh mesh, Material material, List<Matrix4x4> matrices)
        {
            const int max = 1023;
            for (int start = 0; start < matrices.Count; start += max)
            {
                int count = Mathf.Min(max, matrices.Count - start);
                for (int i = 0; i < count; i++) batchBuffer[i] = matrices[start + i];
                Graphics.DrawMeshInstanced(mesh, 0, material, batchBuffer, count, null, ShadowCastingMode.On, true, 0, null);
            }
        }

        private static Mesh CreateBoxMesh()
        {
            var v = new[]
            {
                new Vector3(-.5f,0,-.5f), new Vector3(.5f,0,-.5f), new Vector3(.5f,0,.5f), new Vector3(-.5f,0,.5f),
                new Vector3(-.5f,1,-.5f), new Vector3(.5f,1,-.5f), new Vector3(.5f,1,.5f), new Vector3(-.5f,1,.5f)
            };
            var tris = new[] { 0,2,1, 0,3,2, 4,5,6, 4,6,7, 0,1,5, 0,5,4, 1,2,6, 1,6,5, 2,3,7, 2,7,6, 3,0,4, 3,4,7 };
            var mesh = new Mesh { name = "OldWallBox" }; mesh.vertices = v; mesh.triangles = tris; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }

        private static Mesh CreateHipRoofMesh()
        {
            var v = new[] { new Vector3(-.5f,0,-.5f), new Vector3(.5f,0,-.5f), new Vector3(.5f,0,.5f), new Vector3(-.5f,0,.5f), new Vector3(0,1,0) };
            var tris = new[] { 0,4,1, 1,4,2, 2,4,3, 3,4,0, 0,1,2, 0,2,3 };
            var mesh = new Mesh { name = "OldHipRoof" }; mesh.vertices = v; mesh.triangles = tris; mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }

        private static Mesh CreateTreeMesh()
        {
            var verts = new List<Vector3> { new Vector3(0, 1f, 0) };
            for (int i = 0; i < 6; i++) { float a = i / 6f * Mathf.PI * 2f; verts.Add(new Vector3(Mathf.Cos(a) * 0.5f, 0f, Mathf.Sin(a) * 0.5f)); }
            var tris = new List<int>();
            for (int i = 0; i < 6; i++) { tris.Add(0); tris.Add(1 + (i + 1) % 6); tris.Add(1 + i); }
            tris.Add(1); tris.Add(2); tris.Add(3); tris.Add(1); tris.Add(3); tris.Add(4); tris.Add(1); tris.Add(4); tris.Add(5); tris.Add(1); tris.Add(5); tris.Add(6);
            var mesh = new Mesh { name = "Tree" }; mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds(); return mesh;
        }

        private void BuildLot(GameCore game, LotState lot)
        {
            int w = lot.Width > 0 ? lot.Width : MapGenerator.LotWidth, d = lot.Depth > 0 ? lot.Depth : MapGenerator.LotDepth;
            bool newWorld = worldTerrain != null;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = lot.Name;
            go.transform.SetParent(transform, false); go.transform.position = CellToWorld(game.Map, lot.X, lot.Y, newWorld ? 0.30f : 0.18f);
            go.transform.localScale = new Vector3(w, newWorld ? 0.6f : 0.35f, d);
            go.GetComponent<Renderer>().sharedMaterial = FlatMaterial(TileColor(game, lot));
            var click = go.AddComponent<ClickableLot>(); click.LotId = lot.Id; click.Owner = this;
            var text = new GameObject("Lot label"); text.transform.SetParent(go.transform, false);
            text.transform.localPosition = new Vector3(0, 0.75f, 0);
            text.transform.localScale = new Vector3(0.03f, 1.9f, 0.03f);
            var label = text.AddComponent<TextMesh>(); label.text = TileLabel(game, lot); label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center; label.fontSize = 40; label.color = Color.white;
            var lr = label.GetComponent<MeshRenderer>(); if (lr != null) lr.enabled = false;
            lotTiles[lot.Id] = go;
        }

        private void BuildEntity(MapData map, EntityState entity)
        {
            string model;
            switch (entity.Kind)
            {
                case EntityKind.BuildingMaterial: case EntityKind.Timber: model = "SM_Supplier"; break;
                case EntityKind.ConstructionTeam: model = "SM_TeamOffice"; break;
                case EntityKind.School: model = "SM_School"; break;
                case EntityKind.Hospital: model = "SM_Hospital"; break;
                case EntityKind.Bank: model = "SM_Bank"; break;
                case EntityKind.Police: model = "SM_Police"; break;
                case EntityKind.Subway: model = "SM_Subway"; break;
                case EntityKind.FireStation: model = "SM_FireStation"; break;
                case EntityKind.Mall: model = "SM_Mall"; break;
                case EntityKind.Library: model = "SM_Library"; break;
                case EntityKind.PostOffice: model = "SM_PostOffice"; break;
                case EntityKind.Stadium: model = "SM_Stadium"; break;
                default: model = "SM_HQ"; break;
            }
            // 模型按 1 单位 = 50m 建模；当前 1 格 = 10m，缩放 5 倍回到真实尺寸
            var go = ModelLibrary.Spawn(model, transform, CellToWorld(map, entity.X, entity.Y, 0.05f), 5f);
            go.name = entity.Name;
            AddEntitySign(map, entity);
        }

        // 特殊建筑顶部的标识牌（医院/公安/银行/地铁/消防/商场/图书馆/邮政/体育场/学校/总部/建材/木材/施工队）
        private void AddEntitySign(MapData map, EntityState entity)
        {
            string text; Color bg; float top;
            switch (entity.Kind)
            {
                case EntityKind.Hospital: text = "医院"; bg = new Color(0.82f, 0.16f, 0.14f); top = 6.8f; break;
                case EntityKind.Police: text = "公安"; bg = new Color(0.12f, 0.30f, 0.72f); top = 5.8f; break;
                case EntityKind.Bank: text = "银行"; bg = new Color(0.78f, 0.58f, 0.12f); top = 6.5f; break;
                case EntityKind.Subway: text = "地铁"; bg = new Color(0.10f, 0.52f, 0.45f); top = 4.0f; break;
                case EntityKind.FireStation: text = "消防"; bg = new Color(0.85f, 0.25f, 0.08f); top = 5.6f; break;
                case EntityKind.Mall: text = "商场"; bg = new Color(0.82f, 0.38f, 0.12f); top = 7.0f; break;
                case EntityKind.Library: text = "图书馆"; bg = new Color(0.42f, 0.28f, 0.62f); top = 6.2f; break;
                case EntityKind.PostOffice: text = "邮政"; bg = new Color(0.12f, 0.50f, 0.22f); top = 5.0f; break;
                case EntityKind.Stadium: text = "体育场"; bg = new Color(0.10f, 0.50f, 0.58f); top = 7.4f; break;
                case EntityKind.School: text = "学校"; bg = new Color(0.18f, 0.42f, 0.70f); top = 5.2f; break;
                case EntityKind.HQ: text = "总部"; bg = new Color(0.78f, 0.58f, 0.10f); top = 5.0f; break;
                case EntityKind.Timber: text = "木材"; bg = new Color(0.46f, 0.30f, 0.14f); top = 7.0f; break;
                case EntityKind.ConstructionTeam: text = "施工队"; bg = new Color(0.80f, 0.42f, 0.10f); top = 4.0f; break;
                default: text = "建材"; bg = new Color(0.46f, 0.34f, 0.22f); top = 7.0f; break;
            }
            var root = new GameObject("Sign " + text);
            root.transform.SetParent(transform, false);
            root.transform.position = CellToWorld(map, entity.X, entity.Y, top);
            root.AddComponent<Billboard>();
            float width = text.Length * 2.4f + 1.6f;
            var board = GameObject.CreatePrimitive(PrimitiveType.Cube);
            board.name = "Board"; Destroy(board.GetComponent<Collider>());
            board.transform.SetParent(root.transform, false);
            board.transform.localScale = new Vector3(width, 3.4f, 0.25f);
            board.GetComponent<Renderer>().sharedMaterial = FlatMaterial(bg);
            var txtGo = new GameObject("Text");
            txtGo.transform.SetParent(root.transform, false);
            txtGo.transform.localPosition = new Vector3(0, 0, -0.2f);
            txtGo.transform.localScale = Vector3.one * 0.75f;
            var tm = txtGo.AddComponent<TextMesh>();
            tm.text = text; tm.fontSize = 72; tm.characterSize = 0.42f;
            tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center;
            tm.color = Color.white;
        }

        public void ToggleGrid()
        {
            // 网格线改由独立 Shader 绘制期间暂时关闭；保留接口供 UI 调用
            gridStrength = gridStrength > 0.5f ? 0f : 1f;
        }
        public void RaiseLotClicked(int lotId) { LotClicked?.Invoke(lotId); }

        private static bool NearRoad(MapData map, int x, int y, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int nx = x + dx, ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= map.Width || ny >= map.Height) continue;
                if (map.Cells[ny * map.Width + nx].IsRoad) return true;
            }
            return false;
        }

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
                h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }

        private static readonly Dictionary<Color, Material> materialCache = new Dictionary<Color, Material>();
        private static Material FlatMaterial(Color color)
        {
            Material material;
            if (!materialCache.TryGetValue(color, out material) || material == null)
            {
                var shader = Shader.Find("Unlit/Color");
                material = shader != null ? new Material(shader) { color = color } : new Material(Shader.Find("Standard")) { color = color };
                if (shader == null) { material.SetFloat("_Glossiness", 0.02f); material.SetFloat("_Metallic", 0f); }
                materialCache[color] = material;
            }
            return material;
        }
    }

    public class ClickableLot : MonoBehaviour
    {
        public int LotId; public MapView Owner;
        private void OnMouseDown() { if (Owner != null) Owner.RaiseLotClicked(LotId); }
    }
}
