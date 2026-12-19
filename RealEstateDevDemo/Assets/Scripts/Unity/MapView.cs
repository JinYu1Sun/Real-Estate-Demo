using System;
using System.Collections.Generic;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    public class MapView : MonoBehaviour
    {
        private const float CellSize = 2f;
        private GameObject gridRoot;
        private readonly Dictionary<int, GameObject> lotTiles = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, GameObject> lotArrows = new Dictionary<int, GameObject>();
        private readonly Dictionary<int, Vector3> arrowBase = new Dictionary<int, Vector3>();
        private float arrowClock;
        public event Action<int> LotClicked;

        public Vector3 CellToWorld(MapData map, int x, int y, float offset = 0)
        {
            float h = map.InBounds(x, y) ? map.Cell(x, y).Height : 0;
            return new Vector3((x - 49.5f) * CellSize, h + offset, (y - 49.5f) * CellSize);
        }

        public void Rebuild(GameCore game)
        {
            lotTiles.Clear();
            lotArrows.Clear();
            arrowBase.Clear();
            for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
            BuildTerrain(game.Map); BuildRoads(game.Map); BuildGrid(game.Map);
            foreach (var lot in game.State.Lots) BuildLot(game, lot);
            foreach (var entity in game.Map.Entities) BuildEntity(game.Map, entity);
        }

        // 只刷新地块颜色与标签（选地、竞标进行时调用，避免整图重建）
        public void RefreshTiles(GameCore game)
        {
            SyncArrows(game);
            // 选地阶段只显示本年可竞标的地块和已有地块，其余暂时隐藏，避免误点
            bool picking = game.State.Phase == GamePhase.YearSelect && game.State.Auction.Active;
            foreach (var lot in game.State.Lots)
            {
                GameObject tile;
                if (!lotTiles.TryGetValue(lot.Id, out tile) || tile == null) continue;
                bool visible = !picking || lot.IsOwned || game.State.Auction.OfferedLotIds.Contains(lot.Id);
                if (tile.activeSelf != visible) tile.SetActive(visible);
                if (!visible) continue;
                var renderer = tile.GetComponent<Renderer>();
                if (renderer != null) renderer.sharedMaterial = FlatMaterial(TileColor(game, lot));
                var label = tile.GetComponentInChildren<TextMesh>();
                if (label != null) label.text = TileLabel(game, lot);
            }
        }

        // 箭头指示：选地阶段指向玩家已勾选的地块，竞拍阶段指向当前标的
        private void SyncArrows(GameCore game)
        {
            var wanted = new HashSet<int>();
            var auction = game.State.Auction;
            if (game.State.Phase == GamePhase.YearSelect && auction.Active)
                foreach (int id in auction.PlayerPicks) wanted.Add(id);
            if (game.State.Phase == GamePhase.Auction && auction.Current != null)
                wanted.Add(auction.Current.LotId);
            var stale = new List<int>();
            foreach (var pair in lotArrows)
                if (!wanted.Contains(pair.Key)) { if (pair.Value != null) Destroy(pair.Value); stale.Add(pair.Key); }
            foreach (int id in stale) { lotArrows.Remove(id); arrowBase.Remove(id); }
            foreach (int id in wanted)
            {
                if (lotArrows.ContainsKey(id)) continue;
                var lot = game.State.Lots.Find(l => l.Id == id);
                if (lot == null) continue;
                lotArrows[id] = CreateArrow(id, CellToWorld(game.Map, lot.X, lot.Y, 3.2f));
            }
        }

        private GameObject CreateArrow(int lotId, Vector3 basePosition)
        {
            var root = new GameObject("Lot arrow " + lotId);
            root.transform.SetParent(transform, false);
            root.transform.position = basePosition;
            root.transform.localScale = Vector3.one * 1.6f;
            arrowBase[lotId] = basePosition;
            var shaft = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shaft.name = "Arrow shaft";
            Destroy(shaft.GetComponent<Collider>());
            shaft.transform.SetParent(root.transform, false);
            shaft.transform.localPosition = new Vector3(0, 1.15f, 0);
            shaft.transform.localScale = new Vector3(.5f, 1.6f, .5f);
            shaft.GetComponent<Renderer>().sharedMaterial = FlatMaterial(new Color(1f, .30f, .12f));
            var vertices = new List<Vector3>
            {
                new Vector3(0, -.9f, 0),
                new Vector3(-.85f, .35f, -.85f), new Vector3(.85f, .35f, -.85f),
                new Vector3(.85f, .35f, .85f), new Vector3(-.85f, .35f, .85f)
            };
            var triangles = new List<int> { 0, 2, 1, 0, 3, 2, 0, 4, 3, 0, 1, 4, 1, 3, 2, 1, 4, 3 };
            var mesh = new Mesh { name = "Arrow head" };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var head = new GameObject("Arrow head");
            head.transform.SetParent(root.transform, false);
            head.AddComponent<MeshFilter>().sharedMesh = mesh;
            head.AddComponent<MeshRenderer>().sharedMaterial = FlatMaterial(new Color(1f, .45f, .08f));
            return root;
        }

        private void Update()
        {
            if (lotArrows.Count == 0) return;
            arrowClock += Time.deltaTime;
            foreach (var pair in lotArrows)
            {
                if (pair.Value == null) continue;
                Vector3 basePosition;
                if (!arrowBase.TryGetValue(pair.Key, out basePosition)) continue;
                pair.Value.transform.position = basePosition + new Vector3(0, Mathf.Sin(arrowClock * 3f) * .45f, 0);
                pair.Value.transform.localRotation = Quaternion.Euler(0, arrowClock * 90f, 0);
            }
        }

        private static Color TileColor(GameCore game, LotState lot)
        {
            var a = game.State.Auction;
            if (a.Current != null && a.Current.LotId == lot.Id) return new Color(0.85f, 0.30f, 0.25f);
            if (lot.IsOwned)
                return lot.OwnerCompanyId == 0 ? new Color(0.18f, 0.65f, 0.42f) : new Color(0.30f, 0.35f, 0.45f);
            if (game.State.Phase == GamePhase.YearSelect && a.PlayerPicks.Contains(lot.Id))
                return new Color(0.30f, 0.85f, 0.55f);
            switch (lot.Zone)
            {
                case ZoneType.Commercial: return new Color(0.95f, 0.75f, 0.20f);
                case ZoneType.Industrial: return new Color(0.45f, 0.42f, 0.48f);
                default: return new Color(0.95f, 0.62f, 0.15f);
            }
        }

        private static string TileLabel(GameCore game, LotState lot)
        {
            string zone = lot.Zone == ZoneType.Commercial ? "商业" : lot.Zone == ZoneType.Industrial ? "工业" : "住宅";
            string price = (lot.BasePrice / 10000) + "万";
            if (lot.IsOwned)
            {
                var owner = game.State.Companies.Find(c => c.Id == lot.OwnerCompanyId);
                return $"{lot.Name}\n{zone} · {(owner != null ? owner.Name : "")}";
            }
            return $"{lot.Name}\n{zone} 底价{price}";
        }

        private void BuildTerrain(MapData map)
        {
            var vertices = new List<Vector3>(40000); var triangles = new List<int>(60000); var colors = new List<Color>(40000);
            foreach (var cell in map.Cells)
            {
                int start = vertices.Count; float h = cell.Height;
                vertices.Add(new Vector3((cell.X - 50) * CellSize, h, (cell.Y - 50) * CellSize));
                vertices.Add(new Vector3((cell.X - 49) * CellSize, h, (cell.Y - 50) * CellSize));
                vertices.Add(new Vector3((cell.X - 49) * CellSize, h, (cell.Y - 49) * CellSize));
                vertices.Add(new Vector3((cell.X - 50) * CellSize, h, (cell.Y - 49) * CellSize));
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
                Color color = TerrainColor(cell.Terrain);
                float variation = 0.94f + ((cell.X * 17 + cell.Y * 31 + map.Seed) % 9) * 0.01f;
                for (int k = 0; k < 4; k++) colors.Add(color * variation);
            }
            var mesh = new Mesh { name = "100x100 Terrain" };
            mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.SetColors(colors);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var go = new GameObject("Terrain"); go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var shader = Shader.Find("RealEstate/GridTerrain");
            renderer.sharedMaterial = shader != null ? new Material(shader) : new Material(Shader.Find("Standard"));
        }

        private static Color TerrainColor(TerrainType type)
        {
            switch (type)
            {
                case TerrainType.Coast: return new Color(0.70f, 0.65f, 0.43f);
                case TerrainType.Hill: return new Color(0.30f, 0.43f, 0.26f);
                case TerrainType.Lake: return new Color(0.12f, 0.43f,0.62f);
                case TerrainType.River: return new Color(0.10f, 0.38f, 0.58f);
                default: return new Color(0.43f, 0.57f, 0.35f);
            }
        }

        private void BuildRoads(MapData map)
        {
            var vertices = new List<Vector3>(); var triangles = new List<int>();
            foreach (var cell in map.Cells)
            {
                if (!cell.IsRoad) continue;
                int start = vertices.Count; float h = cell.Height + 0.07f;
                vertices.Add(new Vector3((cell.X - 50) * CellSize, h, (cell.Y - 50) * CellSize));
                vertices.Add(new Vector3((cell.X - 49) * CellSize, h, (cell.Y - 50) * CellSize));
                vertices.Add(new Vector3((cell.X - 49) * CellSize, h, (cell.Y - 49) * CellSize));
                vertices.Add(new Vector3((cell.X - 50) * CellSize, h, (cell.Y - 49) * CellSize));
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1); triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
            }
            var mesh = new Mesh { name = "Connected Roads" }; mesh.SetVertices(vertices); mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals();
            var go = new GameObject("Roads"); go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh; go.AddComponent<MeshRenderer>().sharedMaterial = FlatMaterial(new Color(0.12f, 0.14f, 0.16f));
        }

        private void BuildGrid(MapData map)
        {
            gridRoot = new GameObject("Grid"); gridRoot.transform.SetParent(transform, false);
            var material = new Material(Shader.Find("Unlit/Color")) { color = new Color(1, 1, 1, 0.25f) };
            for (int row = 0; row <= 100; row += 5) AddGridLine(map, gridRoot, material, true, row);
            for (int col = 0; col <= 100; col += 5) AddGridLine(map, gridRoot, material, false, col);
            gridRoot.SetActive(false);
        }

        private void AddGridLine(MapData map, GameObject parent, Material material, bool horizontal, int index)
        {
            var go = new GameObject(horizontal ? "Row" + index : "Col" + index); go.transform.SetParent(parent.transform, false);
            var line = go.AddComponent<LineRenderer>(); line.material = material; line.widthMultiplier = 0.10f; line.positionCount = 100;
            for (int i = 0; i < 100; i++)
            {
                int x = horizontal ? i : Math.Min(99, index), y = horizontal ? Math.Min(99, index) : i;
                line.SetPosition(i, CellToWorld(map, x, y, 0.12f));
            }
        }

        private void BuildLot(GameCore game, LotState lot)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = lot.Name;
            go.transform.SetParent(transform, false); go.transform.position = CellToWorld(game.Map, lot.X, lot.Y, 0.30f);
            go.transform.localScale = new Vector3(30, 0.6f, 30);
            go.GetComponent<Renderer>().sharedMaterial = FlatMaterial(TileColor(game, lot));
            var click = go.AddComponent<ClickableLot>(); click.LotId = lot.Id; click.Owner = this;
            var text = new GameObject("Lot label"); text.transform.SetParent(go.transform, false);
            text.transform.localPosition = new Vector3(0, 1.4f, 0); text.transform.localScale = new Vector3(0.10f, 0.10f, 0.10f);
            var label = text.AddComponent<TextMesh>(); label.text = TileLabel(game, lot); label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center; label.fontSize = 48; label.color = Color.white;
            lotTiles[lot.Id] = go;
        }

        private void BuildEntity(MapData map, EntityState entity)
        {
            string model = entity.Kind == EntityKind.BuildingMaterial || entity.Kind == EntityKind.Timber ? "SM_Supplier" :
                entity.Kind == EntityKind.ConstructionTeam ? "SM_TeamOffice" : entity.Kind == EntityKind.School ? "SM_School" :
                entity.Kind == EntityKind.Hospital ? "SM_Hospital" : "SM_HQ";
            float scale = entity.Kind == EntityKind.ConstructionTeam ? 0.8f : 0.65f;
            var go = ModelLibrary.Spawn(model, transform, CellToWorld(map, entity.X, entity.Y, 0.05f), scale);
            go.name = entity.Name;
        }

        public void ToggleGrid() { if (gridRoot != null) gridRoot.SetActive(!gridRoot.activeSelf); }
        public void RaiseLotClicked(int lotId) { LotClicked?.Invoke(lotId); }

        private static readonly Dictionary<Color, Material> materialCache = new Dictionary<Color, Material>();
        private static Material FlatMaterial(Color color)
        {
            Material material;
            if (!materialCache.TryGetValue(color, out material) || material == null)
            { material = new Material(Shader.Find("Standard")) { color = color }; materialCache[color] = material; }
            return material;
        }
    }

    public class ClickableLot : MonoBehaviour
    {
        public int LotId; public MapView Owner;
        private void OnMouseDown() { if (Owner != null) Owner.RaiseLotClicked(LotId); }
    }
}
