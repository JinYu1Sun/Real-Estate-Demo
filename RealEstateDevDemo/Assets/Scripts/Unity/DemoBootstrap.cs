using System;
using System.Threading.Tasks;
using RealEstateDemo.Core;
using UnityEngine;

namespace RealEstateDemo.Unity
{
    // 经营游戏入口：地图来自阶段一~五的新随机地图。
    // 启动流程：主场景先进入 TerrainLab（地形实验室）逐阶段点击生成 →「保存地图」（名称 = 生成时间）→「用当前地图开始经营游戏」；
    // 也可以直接由 DemoBootstrap 自行按默认参数后台生成（Reroll / Restart/读档时沿用当前地图的尺寸与生成参数）。
    public class DemoBootstrap : MonoBehaviour
    {
        public GameCore Game { get; private set; }
        public MapView MapView { get; private set; }
        public CameraRig CameraRig { get; private set; }
        public ScreenPostFX PostFX { get; private set; }
        public bool Paused { get; private set; } // 仅用于 Esc 菜单打开时标记
        private GameHUD hud; private ConstructionVisual constructionVisual;
        private float uiClock;
        private GameConfig config;
        private bool sceneReady;
        private const int StartSeed = 202611;
        private GameWorld templateWorld; // 当前地图（重摇 / 新地图 / 读档时沿用其尺寸与生成参数）

        // 后台生成新随机地图（不卡界面；OnGUI 显示进度）
        private Task<GameWorld> worldTask;
        private volatile float worldProgress;
        private volatile string worldStage = "";
        private string worldError;
        private int pendingWorldSeed;
        private Action<int, GameWorld> worldReady;
        private GUIStyle loadingStyle, loadingSubStyle;

        // 由 TerrainLab 传入已逐阶段生成好的地图，直接进入经营循环
        private static GameWorld pendingLabWorld;
        private static int pendingLabSeed;
        private static string pendingLabMessage;
        public static void LaunchWithWorld(GameWorld world, int seed, string message = null)
        {
            pendingLabWorld = world; pendingLabSeed = seed; pendingLabMessage = message;
            new GameObject("RealEstateDemo").AddComponent<DemoBootstrap>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStart()
        {
            // 启动主流程：阶段一~五随机地图实验室（逐个阶段手动点击生成、可保存地图 / 用当前地图开始经营）
            if (FindFirstObjectByType<TerrainLab>() == null && FindFirstObjectByType<DemoBootstrap>() == null)
                new GameObject("TerrainLab").AddComponent<TerrainLab>();
        }

        private void Awake()
        {
            config = SaveSystem.LoadConfig();
            Game = new GameCore(config, false);
            if (pendingLabWorld != null)
            {
                var world = pendingLabWorld; int sd = pendingLabSeed; string msg = pendingLabMessage;
                pendingLabWorld = null; pendingLabMessage = null; pendingLabSeed = 0;
                templateWorld = world;
                Game.NewGame(sd, world);
                EnsureScene();
                RebuildWorld();
                if (!string.IsNullOrEmpty(msg)) Notify(msg);
                return;
            }
            RequestWorld(StartSeed, (seed, world) =>
            {
                templateWorld = world;
                Game.NewGame(seed, world);
                EnsureScene();
                RebuildWorld();
            });
        }

        private void RequestWorld(int seed, Action<int, GameWorld> done)
        {
            if (worldTask != null) { Notify("地图仍在生成中，请稍候…"); return; }
            pendingWorldSeed = seed; worldReady = done; worldProgress = 0.01f; worldStage = "准备中"; worldError = null;
            int w = templateWorld != null ? templateWorld.Width : GameCore.WorldSize;
            int h = templateWorld != null ? templateWorld.Height : GameCore.WorldSize;
            var tg = templateWorld != null ? templateWorld.TerrainParams : null;
            var cp = templateWorld != null ? templateWorld.CityPlanParams : null;
            var rg = templateWorld != null ? templateWorld.RoadGenParams : null;
            float plu = templateWorld != null ? templateWorld.PlanLandUse : 0.85f;
            worldTask = Task.Run(() =>
            {
                try { return ProceduralWorldBuilder.Build(seed, w, h, (f, st) => { worldProgress = f; worldStage = st; }, tg, cp, rg, plu); }
                catch (Exception e) { worldError = e.Message; return null; }
            });
        }

        private void CompleteWorldIfReady()
        {
            if (worldTask == null || !worldTask.IsCompleted) return;
            var t = worldTask; worldTask = null;
            GameWorld world = null; string err = worldError;
            if (t.IsFaulted) err = t.Exception != null && t.Exception.InnerException != null ? t.Exception.InnerException.Message : "地图生成失败";
            else if (t.IsCanceled) err = "地图生成已取消";
            else world = t.Result;
            if (world == null) { worldReady = null; Debug.LogError("随机地图生成失败：" + err); Notify("随机地图生成失败：" + err); return; }
            var cb = worldReady; worldReady = null; int seed = pendingWorldSeed;
            if (cb != null)
            {
                try { cb(seed, world); }
                catch (Exception e) { Debug.LogException(e); Notify("进入游戏失败：" + e.Message); }
            }
        }

        private void Update()
        {
            CompleteWorldIfReady();
            if (worldTask != null) return; // 生成地图期间不刷新经营界面
            if (Game == null || Game.State == null || MapView == null || hud == null) return;
            uiClock += Time.deltaTime;
            if (uiClock >= 0.25f) { uiClock = 0; hud.RefreshAll(); MapView.RefreshTiles(Game); }
        }

        // 生成地图期间的全屏进度提示（IMGUI，保证与 UGUI 主界面无依赖）
        private void OnGUI()
        {
            if (worldTask == null) return;
            if (loadingStyle == null)
            {
                loadingStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                loadingSubStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            }
            float w = Screen.width, h = Screen.height;
            GUI.color = new Color(0.04f, 0.06f, 0.08f, 0.94f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(0, h * 0.5f - 76, w, 40), "正在生成随机地图（地形 / 城市规划 / 路网 / 街区地块 / 程序化建筑 / 人行道）…", loadingStyle);
            GUI.Label(new Rect(0, h * 0.5f - 28, w, 28), Mathf.RoundToInt(Mathf.Clamp01(worldProgress) * 100f) + "%  ·  " + worldStage, loadingSubStyle);
            int mw = templateWorld != null ? templateWorld.Width : GameCore.WorldSize, mh = templateWorld != null ? templateWorld.Height : GameCore.WorldSize;
            GUI.Label(new Rect(0, h * 0.5f + 2, w, 28), "第 " + pendingWorldSeed + " 号种子 · " + mw + "×" + mh + " 格（1 格 = 10m）", loadingSubStyle);
            GUI.color = new Color(1f, 1f, 1f, 0.22f);
            GUI.DrawTexture(new Rect(w * 0.25f, h * 0.5f + 46, w * 0.5f, 12), Texture2D.whiteTexture);
            GUI.color = new Color(0.35f, 0.75f, 0.55f, 1f);
            GUI.DrawTexture(new Rect(w * 0.25f, h * 0.5f + 46, w * 0.5f * Mathf.Clamp01(worldProgress), 12), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        // 首次地图生成完成后才创建场景与经营界面（经营循环本身与旧版完全一致）
        private void EnsureScene()
        {
            if (sceneReady) return;
            sceneReady = true;
            var cameraObject = new GameObject("Isometric Camera"); cameraObject.tag = "MainCamera";
            cameraObject.AddComponent<Camera>(); CameraRig = cameraObject.AddComponent<CameraRig>(); PostFX = cameraObject.AddComponent<ScreenPostFX>();
            // 避免场景里已有 AudioListener 时重复添加导致每帧刷警告
            if (FindObjectsByType<AudioListener>(FindObjectsSortMode.None).Length == 0)
                cameraObject.AddComponent<AudioListener>();
            // 画质：4x MSAA、高质量软阴影、三色环境光，提升画面清晰度与层次
            QualitySettings.antiAliasing = 4;
            QualitySettings.shadows = ShadowQuality.All;
            QualitySettings.shadowResolution = ShadowResolution.High;
            QualitySettings.shadowDistance = 160f;
            QualitySettings.shadowCascades = 2;
            QualitySettings.pixelLightCount = 4;
            QualitySettings.vSyncCount = 1;
            var lightObject = new GameObject("Sun");
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional;
            light.intensity = 0.88f; light.color = new Color(1f, 0.95f, 0.88f);
            light.shadows = LightShadows.Soft; light.shadowStrength = 0.85f; light.shadowBias = 0.02f; light.shadowNormalBias = 0.3f;
            lightObject.transform.rotation = Quaternion.Euler(60, -35, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.36f, 0.44f);
            RenderSettings.ambientEquatorColor = new Color(0.25f, 0.28f, 0.30f);
            RenderSettings.ambientGroundColor = new Color(0.15f, 0.17f, 0.16f);
            MapView = new GameObject("Map").AddComponent<MapView>();
            MapView.LotClicked += OnLotClicked;
            constructionVisual = new GameObject("Construction").AddComponent<ConstructionVisual>();
            hud = FindFirstObjectByType<GameHUD>();
            if (hud == null) hud = new GameObject("HUD").AddComponent<GameHUD>();
            hud.Build(this);
            if (CameraRig != null && Game != null && Game.Map != null)
            {
                float groundY = Game.Map.Terrain != null ? Game.Map.Terrain.SeaLevel * Game.Map.Terrain.WorldHeightScale + 2f : 0f;
                CameraRig.FrameMap(Mathf.Max(Game.Map.Width, Game.Map.Height), groundY);
            }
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

        public void Notify(string message)
        {
            Debug.Log(message); hud?.ShowMessage(message); hud?.RefreshAll();
        }
        public void Reroll()
        {
            if (Game == null || Game.State == null || worldTask != null) return;
            var s = Game.State;
            if (s.Phase != GamePhase.MapPreview || s.RerollsLeft <= 0) { Notify("当前不能重摇，或三次机会已用完"); return; }
            int left = s.RerollsLeft - 1; int seed = s.Seed + 7919;
            RequestWorld(seed, (sd, world) =>
            {
                templateWorld = world;
                Game.NewGame(sd, world); Game.State.RerollsLeft = left; Game.State.Log("剩余重摇 " + left + " 次");
                RebuildWorld();
            });
        }
        public void Restart(bool sameSeed)
        {
            if (Game == null || Game.State == null || worldTask != null) return;
            int seed = sameSeed ? Game.State.Seed : Game.State.Seed + 7919;
            RequestWorld(seed, (sd, world) => { templateWorld = world; Game.NewGame(sd, world); RebuildWorld(); });
        }
        public void Save()
        {
            try { SaveSystem.Save(Game.State); Notify("已保存到单槽：" + Application.persistentDataPath); }
            catch (Exception e) { Notify("保存失败：" + e.Message); }
        }
        public void Load()
        {
            if (worldTask != null) return;
            GameState saved; try { saved = SaveSystem.Load(); } catch (Exception e) { Notify("读档失败：" + e.Message); return; }
            if (saved == null) { Notify("还没有存档"); return; }
            RequestWorld(saved.Seed, (sd, world) =>
            {
                try { templateWorld = world; Game.Restore(saved, config, world); RebuildWorld(); Notify("读档成功"); }
                catch (Exception e) { Notify("读档失败：" + e.Message); }
            });
        }
        public void TogglePause() { Paused = !Paused; hud?.RefreshAll(); }
        public void SetPaused(bool paused) { Paused = paused; hud?.RefreshAll(); }
    }
}
