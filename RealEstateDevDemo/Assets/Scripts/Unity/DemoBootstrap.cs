using System;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    public class DemoBootstrap : MonoBehaviour
    {
        public GameCore Game { get; private set; }
        public MapView MapView { get; private set; }
        public CameraRig CameraRig { get; private set; }
        public bool Paused { get; private set; } // 仅用于 Esc 菜单打开时标记
        private GameHUD hud; private ConstructionVisual constructionVisual;
        private float uiClock;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            if (FindFirstObjectByType<DemoBootstrap>() == null)
                new GameObject("RealEstateDemo").AddComponent<DemoBootstrap>();
        }

        private void Awake()
        {
            Game = new GameCore(SaveSystem.LoadConfig());
            CreateScene(); RebuildWorld();
        }

        private void CreateScene()
        {
            var cameraObject = new GameObject("Isometric Camera"); cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>(); CameraRig = cameraObject.AddComponent<CameraRig>();
            cameraObject.AddComponent<AudioListener>();
            var lightObject = new GameObject("Sun");
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional;
            light.intensity = 1.15f; light.shadows = LightShadows.Soft;
            lightObject.transform.rotation = Quaternion.Euler(48, -32, 0);
            RenderSettings.ambientLight = new Color(0.56f, 0.60f, 0.64f);
            MapView = new GameObject("Map").AddComponent<MapView>();
            MapView.LotClicked += OnLotClicked;
            constructionVisual = new GameObject("Construction").AddComponent<ConstructionVisual>();
            hud = FindFirstObjectByType<GameHUD>();
            if (hud == null) hud = new GameObject("HUD").AddComponent<GameHUD>();
            hud.Build(this);
        }

        private void RebuildWorld()
        {
            MapView.Rebuild(Game); constructionVisual.Bind(Game, MapView);
            if (hud != null) hud.RefreshAll();
        }

        private void OnLotClicked(int lotId)
        {
            var s = Game.State;
            if (s.Phase == GamePhase.YearSelect && s.Auction.Active)
            {
                string message;
                Game.TogglePick(lotId, out message);
                Notify(message);
                MapView.RefreshTiles(Game);
                return;
            }
            if (s.Phase == GamePhase.Auction && s.Auction.Active)
            { Notify("竞标进行中：请用左侧按钮出价、等待或退出"); return; }
            CameraRig.Focus(MapView.CellToWorld(Game.Map, s.Lots[lotId].X, s.Lots[lotId].Y));
        }

        private void Update()
        {
            uiClock += Time.deltaTime;
            if (uiClock >= 0.25f) { uiClock = 0; hud.RefreshAll(); MapView.RefreshTiles(Game); }
        }

        public void Notify(string message)
        {
            Debug.Log(message); hud?.ShowMessage(message); hud?.RefreshAll();
        }
        public void Reroll()
        {
            if (Game.Reroll()) RebuildWorld(); else Notify("当前不能重摇，或三次机会已用完");
        }
        public void Restart(bool sameSeed)
        {
            int seed = sameSeed ? Game.State.Seed : Game.State.Seed + 7919;
            Game.NewGame(seed); RebuildWorld();
        }
        public void Save()
        {
            try { SaveSystem.Save(Game.State); Notify("已保存到单槽：" + Application.persistentDataPath); }
            catch (Exception e) { Notify("保存失败：" + e.Message); }
        }
        public void Load()
        {
            try { Game.Restore(SaveSystem.Load(), SaveSystem.LoadConfig()); RebuildWorld(); Notify("读档成功"); }
            catch (Exception e) { Notify("读档失败：" + e.Message); }
        }
        public void TogglePause() { Paused = !Paused; hud.RefreshAll(); }
        public void SetPaused(bool paused) { Paused = paused; hud.RefreshAll(); }
    }
}
