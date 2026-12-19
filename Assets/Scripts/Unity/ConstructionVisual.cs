using System.Collections.Generic;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 每个在建项目各渲染一个工地（按地块区分），随形象进度切换建筑模型
    public class ConstructionVisual : MonoBehaviour
    {
        private class Site
        {
            public GameObject root; public ConstructionStage stage;
            public GameObject truck; public GameObject excavator; public float clock;
        }

        private GameCore game; private MapView mapView;
        private readonly Dictionary<int, Site> sites = new Dictionary<int, Site>();

        public void Bind(GameCore core, MapView view)
        {
            game = core; mapView = view;
            foreach (var site in sites.Values) if (site.root != null) Destroy(site.root);
            sites.Clear();
        }

        private void Update()
        {
            if (game == null || mapView == null) return;
            // 移除已完结/消失的项目工地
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
                    if (site.truck != null) site.truck.transform.localPosition = new Vector3(Mathf.PingPong(site.clock * 2.2f, 12) - 6, 0.3f, -8);
                    if (site.excavator != null) site.excavator.transform.localRotation = Quaternion.Euler(0, Mathf.Sin(site.clock * 0.7f) * 18f, 0);
                }
            }
        }

        private Site BuildSite(ProjectState project)
        {
            var lot = game.State.Lots[project.LotId];
            var site = new Site { stage = project.Stage };
            site.root = new GameObject($"Construction Site {lot.Name}");
            site.root.transform.SetParent(transform, false);
            site.root.transform.position = mapView.CellToWorld(game.Map, lot.X, lot.Y, 0.45f);
            bool owned = lot.IsOwned;
            ModelLibrary.Spawn(owned ? $"SM_Building_Stage{(int)project.Stage}" : "SM_Building_Stage0", site.root.transform, Vector3.zero);
            if (!owned || project.Stage == ConstructionStage.Delivered) return site;
            if (project.Stage == ConstructionStage.SiteGrading)
                site.excavator = ModelLibrary.Spawn("SM_Excavator", site.root.transform, new Vector3(-8, 0, -5), 0.85f);
            if (project.Stage >= ConstructionStage.PileFoundation)
                ModelLibrary.Spawn("SM_TowerCrane", site.root.transform, new Vector3(-8, 0, 5), 0.48f);
            if (project.Stage == ConstructionStage.Structure)
                ModelLibrary.Spawn("SM_PumpTruck", site.root.transform, new Vector3(8, 0, -5), 0.8f);
            site.truck = ModelLibrary.Spawn("SM_TransportTruck", site.root.transform, new Vector3(-5, 0.3f, -8), 0.75f);
            return site;
        }
    }
}
