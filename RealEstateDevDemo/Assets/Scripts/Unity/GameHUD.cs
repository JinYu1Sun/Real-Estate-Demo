using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using RealEstateDemo.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RealEstateDemo.Unity
{
    public class GameHUD : MonoBehaviour
    {
        private DemoBootstrap app; private Font font;
        // 这些字段既可由编辑器菜单"生成可编辑 UI 画布"在场景里绑定，也可由下方代码在运行时自动生成。
        [SerializeField] private Text topText; [SerializeField] private Text infoText; [SerializeField] private Text logText;
        [SerializeField] private Text toastText; [SerializeField] private Text tutorialText;
        [SerializeField] private RectTransform actionContent; [SerializeField] private GameObject tutorialPanel;
        [SerializeField] private Button actionButtonPrefab;
        private GamePhase builtPhase; private bool actionsDirty = true;
        private float toastUntil;
        private GameObject menuPanel; private bool menuOpen; private bool sceneBound; private bool highQuality = true;
        private string currentInfoTab = InfoTabs[0];
        private static readonly string[] InfoTabs = { "总览", "竞标", "地块", "财务", "操作日志" };
        private readonly List<Button> infoTabButtons = new List<Button>();
        private readonly List<string> currentHeaders = new List<string>();
        private string hoverText;
        private static readonly string[] TopButtonNames = { "保存", "读取", "格网" };

        public void Build(DemoBootstrap bootstrap)
        {
            app = bootstrap; font = Resources.Load<Font>("Fonts/NotoSansSC");
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            sceneBound = actionContent != null && topText != null;
            if (sceneBound)
            {
                // 场景里已有可编辑画布：只绑定按钮事件，不再生成 UI。
                WireSceneButtons();
            }
            else
            {
                var canvas = gameObject.AddComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = gameObject.AddComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1600, 900); scaler.matchWidthOrHeight = 0.5f;
                gameObject.AddComponent<GraphicRaycaster>();
                BuildTop(); BuildPanels(); BuildToast(); BuildTutorial();
            }
            BuildInfoTabs();
            BuildMenu();
            // 场景画布模式下左侧列表的 ScrollRect 来自场景，统一保证滚轮灵敏度（默认 1 几乎滚不动）
            var actionScroll = actionContent != null ? actionContent.GetComponentInParent<ScrollRect>() : null;
            if (actionScroll != null && actionScroll.scrollSensitivity < 10) actionScroll.scrollSensitivity = 30;
            SetupDraggablePanels();
            SetupPanelBookmarks();
            if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var events = new GameObject("EventSystem"); events.AddComponent<UnityEngine.EventSystems.EventSystem>(); events.AddComponent<StandaloneInputModule>();
            }
            builtPhase = (GamePhase)(-1); RefreshAll();
        }

        private void Update()
        {
            if (menuPanel != null && Input.GetKeyDown(KeyCode.Escape)) ToggleMenu();
        }
        public void ToggleMenu() { SetMenu(!menuOpen); }
        private void SetMenu(bool open)
        {
            menuOpen = open;
            if (menuPanel != null) menuPanel.SetActive(open);
            if (app != null) app.SetPaused(open);
        }

        // Esc 菜单：继续 / 退出 + 原顶栏按钮。场景画布模式下会把顶栏按钮整体移进菜单。
        private void BuildMenu()
        {
            menuPanel = Panel(transform, "Menu", new Color(0.04f, 0.06f, 0.08f, 0.97f)).gameObject;
            var rect = (RectTransform)menuPanel.transform;
            Anchor(rect, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-270, -380), new Vector2(270, 380));
            var layout = menuPanel.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6; layout.padding = new RectOffset(18, 18, 14, 14);
            layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false;

            MenuButton("继续游戏（Esc）", () => SetMenu(false));
            if (sceneBound)
            {
                Transform top = topText != null ? topText.transform.parent : null;
                foreach (var name in TopButtonNames) MoveIntoMenu(top, name);
            }
            else
            {
                MenuButton("保存", () => app.Save()); MenuButton("读取", () => app.Load()); MenuButton("格网开关", () => app.MapView.ToggleGrid());
            }
            MenuButton("俯视视角（1）", () => app.CameraRig.SetViewPreset(0));
            MenuButton("等轴视角（2）", () => app.CameraRig.SetViewPreset(1));
            MenuButton("低角视角（3）", () => app.CameraRig.SetViewPreset(2));
            MenuButton("街景视角（4）", () => app.CameraRig.SetViewPreset(3));
            MenuButton("切换视角（V）", () => app.CameraRig.CycleView());
            MenuButton("镜头复位（Home）", () => app.CameraRig.ResetView());
            Button qualityButton = null;
            qualityButton = MenuButton(highQuality ? "画质：高清" : "画质：标准", () =>
            {
                highQuality = !highQuality;
                QualitySettings.shadows = highQuality ? ShadowQuality.All : ShadowQuality.Disable;
                QualitySettings.antiAliasing = highQuality ? 4 : 0;
                QualitySettings.shadowDistance = highQuality ? 140f : 60f;
                var t = qualityButton != null ? qualityButton.GetComponentInChildren<Text>() : null;
                if (t != null) t.text = highQuality ? "画质：高清" : "画质：标准";
            });
            Button contrastButton = null;
            contrastButton = MenuButton("对比度：" + Mathf.RoundToInt(app.PostFX != null ? app.PostFX.ContrastPercent : 60f), () =>
            {
                if (app.PostFX == null) return;
                app.PostFX.CycleContrast();
                var t = contrastButton != null ? contrastButton.GetComponentInChildren<Text>() : null;
                if (t != null) t.text = "对比度：" + Mathf.RoundToInt(app.PostFX.ContrastPercent);
            });
            Button dofButton = null;
            dofButton = MenuButton("景深：" + (app.PostFX != null ? app.PostFX.DofLabel : "大"), () =>
            {
                if (app.PostFX == null) return;
                app.PostFX.CycleDof();
                var t = dofButton != null ? dofButton.GetComponentInChildren<Text>() : null;
                if (t != null) t.text = "景深：" + app.PostFX.DofLabel;
            });
            MenuButton("退出游戏", QuitGame);
            var hint = Label(menuPanel.transform, "ControlHint", 13, TextAnchor.MiddleCenter);
            hint.color = new Color(0.72f, 0.80f, 0.84f);
            hint.text = "WASD/方向键 移动 · 右键拖动 旋转视角 · 中键拖动 平移 · 滚轮 缩放\n1 俯视 · 2 等轴 · 3 低角 · 4 街景 · V 切换视角 · Home 复位 · Esc 开关菜单";
            hint.gameObject.AddComponent<LayoutElement>().preferredHeight = 46;
            menuPanel.SetActive(false);
        }
        private Button MenuButton(string label, Action action)
        {
            var button = Button(menuPanel.transform, label, action);
            button.gameObject.AddComponent<LayoutElement>().preferredHeight = 40; return button;
        }
        private void MoveIntoMenu(Transform top, string name)
        {
            if (top == null) return;
            var child = top.Find(name); if (child == null) return;
            child.SetParent(menuPanel.transform, false);
            var rect = child as RectTransform;
            if (rect != null) { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero; }
            var element = child.GetComponent<LayoutElement>(); if (element == null) element = child.gameObject.AddComponent<LayoutElement>();
            element.preferredHeight = 40;
            WireButton(menuPanel.transform, name, ActionFor(name));
        }
        private Action ActionFor(string name)
        {
            switch (name)
            {
                case "保存": return () => app.Save();
                case "读取": return () => app.Load();
                default: return () => app.MapView.ToggleGrid();
            }
        }
        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // 场景画布模式下，按名字给生成器创建的按钮接上原有逻辑。
        private void WireSceneButtons()
        {
            WireButton(tutorialPanel != null ? tutorialPanel.transform : null, "知道了",
                () => { app.Game.State.TutorialEnabled = false; tutorialPanel.SetActive(false); });
        }
        private void WireButton(Transform parent, string childName, Action action)
        {
            if (parent == null) return;
            var child = parent.Find(childName); if (child == null) return;
            var button = child.GetComponent<Button>(); if (button == null) return;
            button.onClick.AddListener(() => { try { action(); actionsDirty = true; RefreshAll(); } catch (Exception e) { app.Notify(e.Message); } });
        }

        private void BuildTop()
        {
            var top = Panel(transform, "Top bar", new Color(0.035f, 0.06f, 0.08f, 0.96f));
            Anchor(top, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -64), new Vector2(0, 0));
            topText = Label(top, "Status", 19, TextAnchor.MiddleLeft);
            Anchor(topText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 0), new Vector2(-16, 0));
        }

        private void BuildPanels()
        {
            var left = Panel(transform, "Actions", new Color(0.055f, 0.08f, 0.10f, 0.95f));
            Anchor(left, new Vector2(0, 0), new Vector2(0, 1), new Vector2(12, 200), new Vector2(372, -76));
            var scroll = left.gameObject.AddComponent<ScrollRect>(); scroll.horizontal = false;
            var viewport = Panel(left, "Viewport", new Color(0, 0, 0, 0));
            Anchor(viewport, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -26));
            viewport.gameObject.AddComponent<RectMask2D>();
            actionContent = Panel(viewport, "Content", new Color(0, 0, 0, 0));
            actionContent.anchorMin = new Vector2(0, 1); actionContent.anchorMax = new Vector2(1, 1); actionContent.pivot = new Vector2(0.5f, 1);
            actionContent.offsetMin = new Vector2(8, 0); actionContent.offsetMax = new Vector2(-8, 0);
            var layout = actionContent.gameObject.AddComponent<VerticalLayoutGroup>(); layout.spacing = 7;
            layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false;
            var fitter = actionContent.gameObject.AddComponent<ContentSizeFitter>(); fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport; scroll.content = actionContent; scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30;

            var right = Panel(transform, "Information", new Color(0.055f, 0.08f, 0.10f, 0.94f));
            Anchor(right, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-372, 200), new Vector2(-12, -76));
            infoText = Label(right, "Info", 16, TextAnchor.UpperLeft);
            Anchor(infoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 12), new Vector2(-16, -12));

            var bottom = Panel(transform, "Log", new Color(0.035f, 0.06f, 0.08f, 0.95f));
            Anchor(bottom, new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 12), new Vector2(-12, 190));
            logText = Label(bottom, "Log text", 14, TextAnchor.UpperLeft);
            Anchor(logText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 10), new Vector2(-16, -34));
        }

        // 三块边栏（行动 / 情报 / 日志）加顶部拖动把手：按住把手拖动即可移动面板，位置自动记忆。
        // 场景画布模式下同样生效（把手在运行时挂到已有面板上）。
        private void SetupDraggablePanels()
        {
            var left = actionContent != null ? actionContent.GetComponentInParent<ScrollRect>() : null;
            if (left != null) MakeDraggable((RectTransform)left.transform, "行动", "HUD.Actions");
            var right = infoText != null ? infoText.GetComponentInParent<ScrollRect>() : null;
            if (right != null) MakeDraggable((RectTransform)right.transform, "情报", "HUD.Info");
            var bottom = logText != null ? logText.transform.parent as RectTransform : null;
            if (bottom != null) MakeDraggable(bottom, "日志", "HUD.Log");
        }

        // 边栏书签：点击藏在屏幕边缘的书签，可收起/展开 操作、信息、日志 三个面板
        private void SetupPanelBookmarks()
        {
            if (actionContent != null)
            {
                var scroll = actionContent.GetComponentInParent<ScrollRect>();
                if (scroll != null) AddBookmark((RectTransform)scroll.transform, "操作", new Vector2(0, 1), new Vector2(4, -118), new Vector2(88, -74));
            }
            if (infoText != null)
            {
                var scroll = infoText.GetComponentInParent<ScrollRect>();
                if (scroll != null) AddBookmark((RectTransform)scroll.transform, "信息", new Vector2(1, 1), new Vector2(-88, -118), new Vector2(-4, -74));
            }
            if (logText != null)
            {
                var bottom = logText.transform.parent as RectTransform;
                if (bottom != null) AddBookmark(bottom, "日志", new Vector2(1, 0), new Vector2(-96, 0), new Vector2(-8, 26));
            }
        }

        private void AddBookmark(RectTransform panel, string title, Vector2 anchor, Vector2 offsetMin, Vector2 offsetMax)
        {
            if (panel == null) return;
            Text label = null;
            Button button = null;
            button = Button(transform, title, () =>
            {
                bool open = !panel.gameObject.activeSelf;
                panel.gameObject.SetActive(open);
                if (label != null) label.text = title + (open ? " ◀" : " ▶");
            });
            var rect = button.GetComponent<RectTransform>();
            rect.anchorMin = anchor; rect.anchorMax = anchor;
            rect.offsetMin = offsetMin; rect.offsetMax = offsetMax;
            label = button.GetComponentInChildren<Text>();
            if (label != null) { label.fontSize = 13; label.text = title + (panel.gameObject.activeSelf ? " ◀" : " ▶"); }
            button.transform.SetAsLastSibling();
        }

        private void MakeDraggable(RectTransform panel, string title, string prefsKey)
        {
            if (panel == null || panel.Find("DragHandle") != null) return;
            var bar = Panel(panel, "DragHandle", new Color(1f, 1f, 1f, 0.10f));
            bar.anchorMin = new Vector2(0, 1); bar.anchorMax = new Vector2(1, 1);
            bar.offsetMin = new Vector2(0, -26); bar.offsetMax = Vector2.zero;
            var label = Label(bar, "Grip", 13, TextAnchor.MiddleCenter);
            label.text = "≡ " + title + " · 按住拖动";
            label.color = new Color(0.75f, 0.82f, 0.85f);
            Anchor(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(6, 0), new Vector2(-6, 0));
            var handle = bar.gameObject.AddComponent<PanelDragHandle>();
            handle.Target = panel; handle.PrefsKey = prefsKey; handle.Restore();
        }

        // 右侧信息栏顶部的分类 Tab：点击切换 BuildInfo 输出的段落。
        // 同时把 infoText 包进可滚动内容区，文字超长时不再画出面板。
        private void BuildInfoTabs()
        {
            if (infoText == null) return;
            var right = infoText.transform.parent;
            if (right == null || right.Find("InfoTabs") != null) return;
            // Tab 条固定在面板顶部（顶部 26px 留给拖动把手）。
            var bar = Panel(right, "InfoTabs", new Color(0, 0, 0, 0));
            Anchor(bar, new Vector2(0, 1), new Vector2(1, 1), new Vector2(10, -70), new Vector2(-10, -34));
            var layout = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 6; layout.childControlWidth = true; layout.childControlHeight = true;
            layout.childForceExpandWidth = true; layout.childForceExpandHeight = false;
            foreach (var tab in InfoTabs)
            {
                string t = tab;
                var button = Button(bar, t, () => { currentInfoTab = t; });
                button.gameObject.AddComponent<LayoutElement>().preferredHeight = 34;
                infoTabButtons.Add(button);
            }

            // 可滚动内容区：InfoContent 是固定窗口（viewport），infoText 是滚动内容。
            right.gameObject.AddComponent<RectMask2D>();
            var scroll = right.gameObject.AddComponent<ScrollRect>(); scroll.horizontal = false;
            var viewport = Panel(right, "InfoContent", new Color(0, 0, 0, 0));
            viewport.anchorMin = new Vector2(0, 0); viewport.anchorMax = new Vector2(1, 1);
            viewport.offsetMin = new Vector2(16, 12); viewport.offsetMax = new Vector2(-16, -76);
            viewport.gameObject.AddComponent<RectMask2D>();
            infoText.transform.SetParent(viewport, false);
            var rect = infoText.rectTransform;
            rect.anchorMin = new Vector2(0, 1); rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(0.5f, 1); rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            infoText.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport; scroll.content = rect;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 20;
        }

        private void HighlightInfoTabs()
        {
            foreach (var button in infoTabButtons)
            {
                var colors = button.colors;
                colors.normalColor = button.name == currentInfoTab
                    ? new Color(0.98f, 0.75f, 0.30f) : new Color(0.16f, 0.28f, 0.34f);
                button.colors = colors;
            }
        }

        private void BuildToast()
        {
            var toast = Panel(transform, "Toast", new Color(0.12f, 0.22f, 0.26f, 0.96f));
            Anchor(toast, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-360, -126), new Vector2(360, -78));
            toastText = Label(toast, "Message", 17, TextAnchor.MiddleCenter);
            Anchor(toastText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12, 4), new Vector2(-12, -4));
            toastText.transform.parent.gameObject.SetActive(false);
        }

        private void BuildTutorial()
        {
            tutorialPanel = Panel(transform, "Tutorial", new Color(0.95f, 0.72f, 0.20f, 0.97f)).gameObject;
            var rect = (RectTransform)tutorialPanel.transform;
            Anchor(rect, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-330, 198), new Vector2(330, 244));
            tutorialText = Label(tutorialPanel.transform, "Guide", 16, TextAnchor.MiddleLeft);
            tutorialText.color = new Color(0.12f, 0.14f, 0.15f);
            Anchor(tutorialText.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 2), new Vector2(-80, -2));
            var close = Button(tutorialPanel.transform, "知道了", () => { app.Game.State.TutorialEnabled = false; tutorialPanel.SetActive(false); });
            var closeRect = close.GetComponent<RectTransform>(); closeRect.anchorMin = new Vector2(1, 0); closeRect.anchorMax = new Vector2(1, 1);
            closeRect.offsetMin = new Vector2(-76, 4); closeRect.offsetMax = new Vector2(-4, -4);
        }

        public void RefreshAll()
        {
            if (app == null || app.Game == null) return;
            var s = app.Game.State;
            var player = s.Player();
            int buildingCount = s.Projects.Count(p => p.Started && p.Progress < 100);
            topText.text = $"¥{s.Cash:N0}   贷款 ¥{s.Debt:N0}   净资产 ¥{s.NetAssets():N0}   {s.Year}-{s.Month:00}-{s.Day:00}" +
                (s.Auction.Year > 0 ? $"   第{s.Auction.Year}回合 竞拍额度 ¥{(player != null ? player.YearPurse : 0):N0}" : "") +
                (buildingCount > 0 ? $"   在建 {buildingCount} 项" : "") +
                "   阶段回合制";
            infoText.text = BuildInfo(); HighlightInfoTabs(); RefreshBottomBar();
            tutorialPanel.SetActive(s.TutorialEnabled && s.Phase != GamePhase.Settlement);
            tutorialText.text = s.TutorialStep == 0 ? "第 1 步：每个操作回合分为 选地块→竞标→开发→建设→售卖 五个阶段。现在先点击地块选择最多 3 块意向地（AI 意向公开可见），然后开始竞标，用加价牌与其他公司竞价。" :
                s.TutorialStep == 1 ? "第 2 步：竞标结束后进入开发阶段：选择一块地开发，勘测、设计、比较施工队与运距，然后正式开工。" :
                s.TutorialStep == 2 ? "第 3 步：建设阶段每回合推进一年；建好的前一年（开工后的下一个回合）才能在售卖阶段开盘预售。评分越高卖得越快：最快交付当回合售罄，最慢多卖 3 回合；评分过低最多只能卖出 70%。" : "核心流程已完成：完成五个阶段进入下一回合，等待交付和全部回款，查看最终评级。";
            if (toastText.transform.parent.gameObject.activeSelf && Time.unscaledTime > toastUntil)
                toastText.transform.parent.gameObject.SetActive(false);
            if (builtPhase != s.Phase || actionsDirty) { builtPhase = s.Phase; RebuildActions(); }
        }

        public void ShowMessage(string message)
        {
            toastText.text = message; toastText.transform.parent.gameObject.SetActive(true); toastUntil = Time.unscaledTime + 3.5f;
            actionsDirty = true;
        }

        private void RebuildActions()
        {
            actionsDirty = false;
            for (int i = actionContent.childCount - 1; i >= 0; i--) Destroy(actionContent.GetChild(i).gameObject);
            currentHeaders.Clear();
            hoverText = null;
            var game = app.Game; var s = game.State;
            Header(PhaseName(s.Phase));
            switch (s.Phase)
            {
                case GamePhase.MapPreview:
                    ActionButton("进入第 1 回合（选地块）", () => { game.BeginFirstYear(); app.MapView.RefreshTiles(game); });
                    ActionButton($"重摇地图（剩 {s.RerollsLeft} 次）", () => app.Reroll());
                    ActionButton("格网开关", () => app.MapView.ToggleGrid());
                    break;
                case GamePhase.YearSelect:
                    Header($"【选地块阶段】已选 {s.Auction.PlayerPicks.Count}/{game.Auction.Config.MaxPicksPerYear} 块（点击地图地块或下方按钮）");
                    var rivalInfos = new List<string>();
                    foreach (int lotId in s.Auction.OfferedLotIds)
                    {
                        var lot = s.Lots[lotId];
                        string zone = lot.Zone == ZoneType.Commercial ? "商业" : lot.Zone == ZoneType.Industrial ? "工业" : "住宅";
                        bool picked = s.Auction.PlayerPicks.Contains(lotId);
                        ActionButton($"{(picked ? "✓ " : "")}{lot.Name} [{zone}] 底价{(lot.BasePrice / 10000)}万", () =>
                        { string m; app.Notify(game.TogglePick(lotId, out m) ? m : m); app.MapView.RefreshTiles(game); }, LotTip(lot) + $"｜竞争：{game.Auction.RivalsOn(lotId)}");
                        rivalInfos.Add($"{lot.Name}：{game.Auction.RivalsOn(lotId)}");
                    }
                    Header("竞争 " + string.Join("；", rivalInfos));
                    ActionButton("开始竞标（逐块开标）", () => { string m; app.Notify(game.StartAuctions(out m) ? m : m); });
                    break;
                case GamePhase.Auction:
                    if (s.Auction.Active)
                    {
                        var pa = s.Auction.Current;
                        ActionButton($"付款方式：{(s.Auction.UseLoan ? "贷款（出价不受现金限制）" : "现金")}", () =>
                        { string m; app.Game.Auction.TogglePayMode(out m); app.Notify(m); },
                            "现金：出价不超过现金，成交扣现金；贷款：出价不受现金限制（贷款无上限），成交后地价全额计入负债");
                        if (pa != null)
                        {
                            var hand = pa.PlayerHand;
                            BidButton(BidCard.Up200, $"加价 +200万（剩 {hand.Up200}）");
                            BidButton(BidCard.Up100, $"加价 +100万（剩 {hand.Up100}）");
                            BidButton(BidCard.Up50, $"加价 +50万（剩 {hand.Up50}）");
                            BidButton(BidCard.Up10, $"加价 +10万（剩 {hand.Up10}）");
                            BidButton(BidCard.Up5, $"加价 +5万（剩 {hand.Up5}）");
                            BidButton(BidCard.Wait, $"等待一轮（剩 {hand.Wait}）");
                            ActionButton("退出本地块竞标", () => { string m; app.Notify(game.Auction.Exit(out m) ? m : m); });
                        }
                        else Header("正在开标其他地块……");
                    }
                    else
                    {
                        var developable = game.PlayerUndevelopedLots();
                        if (developable.Count > 0)
                        {
                            Header($"选择一块地开发（{developable.Count} 块待开发）");
                            foreach (var lot in developable)
                                ActionButton($"开发 {lot.Name}（{lot.Tags}）", () =>
                                { string m; app.Notify(game.BeginDevelopment(lot.Id, out m) ? m : m); }, LotTip(lot));
                        }
                        ActionButton("不开发，直接进入下一回合", () => app.Notify(game.SkipDevelopment()));
                    }
                    break;
                case GamePhase.SurveyDesign:
                    {
                        var active = game.ActiveProject();
                        var drafting = s.Projects.FindAll(p => !p.Started);
                        if (active == null)
                        {
                            Header("【开发阶段】选择要开发的地块（可连续开发多块地）");
                        }
                        else
                        {
                            var activeLot = s.Lots[active.LotId];
                            Header($"【开发阶段】当前设置地块：{activeLot.Name}（{activeLot.Tags}）" + (active.Started ? " · 已开工" : ""));
                            foreach (var dp in drafting)
                            {
                                if (dp.LotId == active.LotId) continue;
                                var dproj = dp; var dpl = s.Lots[dp.LotId];
                                ActionButton($"⇄ 切换设置到 {dpl.Name}", () => { string m; game.SelectProject(dproj.LotId, out m); app.Notify(m); },
                                    $"切换后，下面的设计/施工队/供应商设置都作用于 {dpl.Name}");
                            }
                        }
                        var developable = game.PlayerUndevelopedLots();
                        foreach (var lot in developable)
                        {
                            var l = lot;
                            ActionButton($"＋ 开发 {l.Name}（{l.Tags}）", () => { string m; game.BeginDevelopment(l.Id, out m); app.Notify(m); }, LotTip(l));
                        }
                        if (active != null && !active.Started)
                        {
                            ActionButton($"钻孔勘测 · 现金（¥{game.Config.SurveyFee:N0}）", () => { string m; app.Notify(game.Survey(out m) ? m : m); },
                                $"用现金为【{s.Lots[active.LotId].Name}】支付勘测费，完成地质勘测");
                            ActionButton($"钻孔勘测 · 贷款（¥{game.Config.SurveyFee:N0}）", () => { string m; app.Notify(game.Survey(out m, true) ? m : m); },
                                $"授信内借入 {game.Config.SurveyFee / 10000} 万支付【{s.Lots[active.LotId].Name}】勘测费：现金不动、债务增加，回款时自动优先还贷");
                            Header($"设计方案 · 【{s.Lots[active.LotId].Name}】（开工前均可调整，层数与配置等级会影响施工队报价）");
                            DesignButtons(active);
                            Header($"施工队 · 【{s.Lots[active.LotId].Name}】（速度 vs 总价：快的队伍年费高）");
                            foreach (var team in game.Map.Entities.Where(e => e.Kind == EntityKind.ConstructionTeam))
                            {
                                var t = team;
                                int years = game.Costs.BuildYears(s, game.Map, t, active);
                                long total = game.Costs.TeamUpkeepTotal(s, game.Map, t, active);
                                ActionButton($"{(active.TeamId == t.Id ? "✓ " : "")}{t.Name}（工期 {years} 回合）", () => game.SelectTeam(t.Id),
                                    $"{t.Name}｜等级 {t.Grade}｜质量 {t.Quality:0}｜风险 {t.Risk:P0}｜进场费 ¥{game.Costs.TeamQuote(s, game.Map, t, active):N0}｜供养年费 ¥{t.YearlyCost:N0}｜预计工期 {years} 回合（1 回合 = 1 年）｜预计供养总价 ¥{total:N0}（年费×年数，不含进场费）");
                            }
                            ActionButton("施工队讲价一次（进场费与年费各 -5%）", () => { string m; app.Notify(game.Negotiate(out m) ? m : m); },
                                $"与【{s.Lots[active.LotId].Name}】当前选中的施工队议价：进场费与供养年费各降低 5%，每队一次，换队伍后可再讲");
                            Header($"建材供应商 · 【{s.Lots[active.LotId].Name}】（运距不同，到场价不同）");
                            int timberId = active.TimberSupplierId < 0 ? 2 : active.TimberSupplierId;
                            var timberSupplier = game.Map.Entity(timberId);
                            foreach (var supplier in game.Map.Entities.Where(e => e.Kind == EntityKind.BuildingMaterial))
                            {
                                var e = supplier;
                                var quote = game.Costs.MaterialQuote(s, game.Map, e.Id, timberId, active);
                                var other = game.Map.Entities.First(x => x.Kind == EntityKind.BuildingMaterial && x.Id != e.Id);
                                int otherTotal = game.Costs.MaterialQuote(s, game.Map, other.Id, timberId, active).Total;
                                int distance = game.MapGenerator.RoadDistance(game.Map, s.Lots[active.LotId].X, s.Lots[active.LotId].Y, e.X, e.Y);
                                int diff = quote.Total - otherTotal;
                                string compare = diff == 0 ? "与另一家到场价相同" : diff < 0 ? $"比{other.Name}省 ¥{-diff:N0}" : $"比{other.Name}贵 ¥{diff:N0}";
                                bool selected = (active.SupplierId < 0 ? 0 : active.SupplierId) == e.Id;
                                ActionButton($"{(selected ? "✓ " : "")}{e.Name} 到场 ¥{quote.Total:N0}", () => game.SelectSupplier(e.Id),
                                    $"{e.Name}｜位置：{SupplierDirection(e)}（地图坐标 {e.X},{e.Y}）｜到{s.Lots[active.LotId].Name}道路运距 {distance} 格｜四类材料到场合计 ¥{quote.Total:N0}，{compare}｜木材固定由{timberSupplier.Name}供应（{SupplierDirection(timberSupplier)} {timberSupplier.X},{timberSupplier.Y}）");
                            }
                            ActionButton("采购四类现货材料 · 现金", () => { string m; app.Notify(game.PurchaseMaterials(out m) ? m : m); },
                                $"用现金为【{s.Lots[active.LotId].Name}】按当前选中的建材商与木材商到场价一次性采购四类材料；开工前换供应商会自动退货退款");
                            ActionButton("采购四类现货材料 · 贷款", () => { string m; app.Notify(game.PurchaseMaterials(out m, true) ? m : m); },
                                "授信内全额借入材料款：现金不动、债务增加；退货退款优先冲回贷款本金");
                            ActionButton("正式开工 · 现金付进场费", () => { string m; app.Notify(game.StartConstruction(out m) ? m : m); },
                                $"【{s.Lots[active.LotId].Name}】用现金支付施工队进场费后进场施工；开工后可继续开发其他地块，该地块的设计、队伍、材料不可再改");
                            ActionButton("正式开工 · 贷款付进场费", () => { string m; app.Notify(game.StartConstruction(out m, true) ? m : m); },
                                "授信内全额借入进场费：现金不动、债务增加，回款时自动优先还贷");
                        }
                        ActionButton("完成开发阶段 ▶（进入建设阶段）", () => app.Notify(game.FinishDevelopmentPhase()),
                            "所有已选定地块都必须开工后才能完成本阶段；未选地块可直接跳过");
                    }
                    LoanButtons(); break;
                case GamePhase.Construction:
                    {
                        Header("【建设阶段】");
                        int building = 0, delivered = 0;
                        foreach (var project in s.Projects)
                        {
                            var pl = s.Lots[project.LotId];
                            if (project.Started && project.Progress < 100)
                            {
                                building++;
                                int years = game.Costs.BuildYears(s, game.Map, game.Map.Entity(project.TeamId), project);
                                int buildTurn = Math.Min(years, (int)(project.Progress * years / 100f) + 1);
                                Header($"【{pl.Name}】第 {buildTurn}/{years} 回合 · {ConstructionSystem.StageName(project.Stage)} {project.Progress:0.0}%");
                            }
                            else if (project.Progress >= 100) { delivered++; Header($"【{pl.Name}】已交付，等待售罄"); }
                        }
                        if (building == 0 && delivered == 0) Header("本回合无项目在建");
                        ActionButton("完成建设阶段 ▶（所有在建项目推进一年）", () => app.Notify(game.AdvanceConstructionPhase()),
                            "结束本回合的建设阶段：所有在建项目各推进一年（1 回合 = 1 年），随后进入售卖阶段");
                    }
                    break;
                case GamePhase.Sales:
                    Header("【售卖阶段】");
                    if (s.Projects.Count == 0) Header("本回合没有可售房源");
                    foreach (var project in s.Projects)
                    {
                        var pl = s.Lots[project.LotId]; var proj = project;
                        if (!project.SalesOpen)
                        {
                            if (game.Sales.CanPresale(project))
                            {
                                int recommended = game.Costs.RecommendedUnitPrice(s, project);
                                Header($"【{pl.Name}】可预售 · 评分 {project.Design.Score()} 决定去化速度");
                                ActionButton($"【{pl.Name}】分批开盘（推荐 ¥{recommended:N0}）", () => OpenSales(proj, SalesMode.Batch, recommended),
                                    "按推荐价分批推出：开盘当回合（建好的前一年）开始去化，评分 ≥75 交付当回合售罄，每低一档多卖 1 回合，最慢多卖 3 回合");
                                ActionButton($"【{pl.Name}】一次性开盘（推荐价 97 折）", () => OpenSales(proj, SalesMode.OneShot, recommended),
                                    "全部房源一次推出给 97 折：比同评分的分批开盘快 1 个回合，但单套让价 3%");
                                ActionButton($"【{pl.Name}】低价快销（¥{(int)(recommended * 0.9f):N0}）", () => OpenSales(proj, SalesMode.Batch, (int)(recommended * 0.9f)),
                                    "低于推荐价 10%：在评分决定的销售窗口上再快 1 个回合，适合现金紧张时快速回款");
                                ActionButton($"【{pl.Name}】高价试探（¥{(int)(recommended * 1.15f):N0}）", () => OpenSales(proj, SalesMode.Batch, (int)(recommended * 1.15f)),
                                    "高于推荐价 15%：利润优先，但销售窗口慢 1 个回合；评分低于 55 最多只能卖出 70%");
                            }
                            else Header($"【{pl.Name}】预售未开放：第 {Math.Max(1, project.StartTurn) + 1} 个回合（建好的前一年）可预售，当前第 {s.Auction.Year} 回合");
                        }
                        else Header($"【{pl.Name}】已售 {project.UnitsSold}/{project.UnitsTotal}（可售上限 {game.Sales.SellableCap(project)}），单价 ¥{project.UnitPrice:N0}，评分 {project.Design.Score()}，销售窗口 {game.Sales.SaleWindowTurns(project)} 回合（第 {project.SaleTurn} 回合）");
                    }
                    ActionButton("完成售卖阶段 ▶（去化一年，进入下一回合）", () => app.Notify(game.FinishSalesPhase()),
                        "结束本回合的售卖阶段：开盘项目按销售窗口去化一年，并做年度结算（管理费/利息/施工队年费），五个阶段全部完成，进入下一回合");
                    LoanButtons(); break;
                case GamePhase.Settlement:
                    ActionButton("重玩同一地图种子", () => app.Restart(true));
                    ActionButton("开始新地图", () => app.Restart(false)); break;
            }
            ActionButton("保存游戏", () => app.Save()); ActionButton("读取游戏", () => app.Load());
            actionContent.anchoredPosition = Vector2.zero;
        }

        private void BidButton(BidCard card, string label)
        {
            var button = ActionButton(label, () => { string m; app.Notify(app.Game.Auction.PlayCard(card, out m) ? m : m); });
            var pa = app.Game.State.Auction.Current;
            bool usable = app.Game.State.Auction.WaitingPlayer && pa != null && pa.PlayerHand.Count(card) > 0;
            if (card != BidCard.Wait && pa != null && pa.LeaderId == 0) usable = false;
            button.interactable = usable;
        }

        private void OpenSales(ProjectState project, SalesMode mode, int price)
        {
            string message; app.Notify(app.Game.Sales.Open(project, mode, price, out message) ? message : message);
        }
        private void LoanButtons()
        {
            ActionButton("开发贷 +¥3,000,000", () => { string m; app.Notify(app.Game.TakeLoan(3000000, out m) ? m : m); },
                "借入 300 万开发贷（贷款无上限）：现金增加、债务增加；项目开盘前为宽限期不计息，开售后利息按月计入债务并从回款自动冲抵");
            ActionButton("还贷 ¥1,000,000", () => { string m; app.Notify(app.Game.RepayLoan(1000000, out m) ? m : m); },
                "用现金提前偿还 100 万贷款本金；销售回款到账时也会自动优先冲抵贷款");
        }

        // 设计选项按钮：作用于传入的项目（当前设置地块），开工前均可反复调整。
        // 园林/物业/车库的评分与层数挂钩：达到层数要求等级不扣分，每超 1 级加分，每低 1 级扣分。
        private void DesignButtons(ProjectState project)
        {
            var d = project.Design;
            int req = d.RequiredLevel();
            ActionButton($"户型：{new[] { "刚需", "改善", "豪宅" }[d.Layout]}（评分+{d.Layout * 4} · 成本+¥{d.Layout * 18000:N0}）", () => app.Game.CycleDesign(DesignOption.Layout), DesignOptionTip(DesignOption.Layout, project));
            ActionButton($"层数：{d.Floors}（成本{((d.Floors / 6 - 1) * 35000 >= 0 ? "+" : "")}¥{(d.Floors / 6 - 1) * 35000:N0}{(d.Floors >= 12 ? " · 评分+4" : "")} · 配置要求 Lv{req}）", () => app.Game.CycleDesign(DesignOption.Floors), DesignOptionTip(DesignOption.Floors, project));
            ActionButton($"园林等级：Lv{d.Landscaping}（评分{Signed((d.Landscaping - req) * 5)} · 成本+¥{d.Landscaping * 16000:N0}）", () => app.Game.CycleDesign(DesignOption.Landscaping), DesignOptionTip(DesignOption.Landscaping, project));
            ActionButton($"物业等级：Lv{d.Property}（评分{Signed((d.Property - req) * 4)} · 成本+¥{d.Property * 12000:N0}）", () => app.Game.CycleDesign(DesignOption.Property), DesignOptionTip(DesignOption.Property, project));
            ActionButton($"车库/储物：Lv{d.Parking}（评分{Signed((d.Parking - req) * 3)} · 成本+¥{d.Parking * 20000:N0}）", () => app.Game.CycleDesign(DesignOption.Parking), DesignOptionTip(DesignOption.Parking, project));
        }

        // 设计选项的悬停说明：当前档位 → 下一档位的评分/成本/推荐售价变化（均针对当前设置地块）。
        private string DesignOptionTip(DesignOption option, ProjectState project)
        {
            var game = app.Game; var s = game.State; var d = project.Design;
            int old = GetOptionValue(option, d);
            int next = NextOptionValue(option, old);
            int beforeScore = d.Score(), beforeCost = d.ExtraCost();
            int beforePrice = game.Costs.RecommendedUnitPrice(s, project);
            SetOptionValue(option, d, next);
            int afterScore = d.Score(), afterCost = d.ExtraCost();
            int afterPrice = game.Costs.RecommendedUnitPrice(s, project);
            SetOptionValue(option, d, old);
            string scoreDelta = Signed(afterScore - beforeScore), costDelta = SignedMoney(afterCost - beforeCost);
            var tip = new StringBuilder();
            tip.AppendLine($"【{s.Lots[project.LotId].Name}】{GameCore.DesignOptionName(option)}：{OptionValueText(option, old)} → {OptionValueText(option, next)}")
                .AppendLine($"设计评分 {scoreDelta}　附加成本 {costDelta}");
            tip.AppendLine($"推荐售价约 {SignedMoney(afterPrice - beforePrice)}/套");
            tip.Append(OptionMechanics(option));
            return tip.ToString();
        }

        private static int GetOptionValue(DesignOption option, DesignState d)
        {
            switch (option)
            {
                case DesignOption.Layout: return d.Layout;
                case DesignOption.Floors: return d.Floors;
                case DesignOption.Landscaping: return d.Landscaping;
                case DesignOption.Property: return d.Property;
                default: return d.Parking;
            }
        }
        private static void SetOptionValue(DesignOption option, DesignState d, int value)
        {
            switch (option)
            {
                case DesignOption.Layout: d.Layout = value; break;
                case DesignOption.Floors: d.Floors = value; break;
                case DesignOption.Landscaping: d.Landscaping = value; break;
                case DesignOption.Property: d.Property = value; break;
                default: d.Parking = value; break;
            }
        }
        private static int NextOptionValue(DesignOption option, int current)
        {
            switch (option)
            {
                case DesignOption.Floors: return current == 10 ? 22 : current == 22 ? 40 : 10;
                case DesignOption.Layout: return (current + 1) % 3;
                case DesignOption.Landscaping: return (current + 1) % 3;
                case DesignOption.Property: return (current + 1) % 3;
                default: return (current + 1) % 3;
            }
        }
        private static string OptionValueText(DesignOption option, int value)
        {
            switch (option)
            {
                case DesignOption.Layout: return new[] { "刚需", "改善", "豪宅" }[value];
                case DesignOption.Floors: return value + " 层";
                default: return "Lv" + value;
            }
        }
        // 各选项对评分与成本的固定规则（与 DesignState.Score/ExtraCost 对应）。
        private static string OptionMechanics(DesignOption option)
        {
            switch (option)
            {
                case DesignOption.Layout: return "户型每提一档：评分 +4，附加成本 +¥18,000；档次越高越好卖";
                case DesignOption.Floors: return "层数档位 10/22/40：附加成本 (层数÷6-1)×¥35,000；≥12 层评分 +4；层数越高小区配置要求越高（10/22 层要求 Lv1，40 层要求 Lv2）；工期系数 0.85+层数÷40，1 回合 = 1 年，且施工队进场费随层数与配置等级上浮";
                case DesignOption.Landscaping: return "园林与层数要求挂钩：达到要求不扣分，每超 1 级评分 +5，每低 1 级评分 -5；附加成本 +¥16,000/级";
                case DesignOption.Property: return "物业与层数要求挂钩：达到要求不扣分，每超 1 级评分 +4，每低 1 级评分 -4；附加成本 +¥12,000/级";
                default: return "车库/储物与层数要求挂钩：40 层要求 Lv2，其余层要求 Lv1，低于要求每级评分 -3，达到不扣分；附加成本 +¥20,000/级";
            }
        }
        private static string Signed(int delta) { return (delta >= 0 ? "+" : "") + delta; }
        private static string SignedMoney(int delta)
        { return (delta >= 0 ? "+¥" : "-¥") + Math.Abs(delta).ToString("N0"); }

        // 用相对市中心的方位描述实体在地图上的位置。
        private string SupplierDirection(EntityState e)
        {
            var map = app.Game.Map;
            string h = e.X < map.CityX - 80 ? "西" : e.X > map.CityX + 80 ? "东" : "";
            string v = e.Y < map.CityY - 80 ? "北" : e.Y > map.CityY + 80 ? "南" : "";
            string dir = v + h;
            return string.IsNullOrEmpty(dir) ? "市中心" : "市中心" + dir + "侧";
        }

        private string BuildInfo()
        {
            var text = new StringBuilder();
            text.Append(BuildInfoHeader());
            switch (currentInfoTab)
            {
                case "竞标": text.Append(BuildAuctionInfo()); break;
                case "地块": text.Append(BuildLotInfo()); break;
                case "财务": text.Append(BuildFinanceInfo()); break;
                case "操作日志": text.Append(BuildLogInfo()); break;
                default: text.Append(BuildOverviewInfo()); break;
            }
            return text.ToString();
        }

        private string BuildInfoHeader()
        {
            var s = app.Game.State; var m = app.Game.Map;
            int mw = m != null ? m.Width : MapData.Size, mh = m != null ? m.Height : MapData.Size;
            string mapKind = m != null && m.World != null ? "新随机地图" : "旧版地图";
            return $"<b>地图 #{s.Seed}</b>（{mapKind} {mw}×{mh} 格 · 1 格 = 10m）\n阶段：{PhaseName(s.Phase)}\n净资产：¥{s.NetAssets():N0}\n\n";
        }

        private string BuildAuctionInfo()
        {
            var game = app.Game; var s = game.State; var text = new StringBuilder();
            if (s.Auction.Year > 0)
            {
                text.AppendLine($"<b>第 {s.Auction.Year}/{game.Auction.Config.MaxYears} 回合</b>（1 回合 = 1 年）").AppendLine("<b>各公司资金</b>");
                foreach (var c in s.Companies)
                    text.AppendLine($"{(c.IsPlayer ? "▶ " : "")}{c.Name}：竞拍额度 ¥{c.YearPurse:N0}，净资产 ¥{(c.IsPlayer ? s.NetAssets() : c.NetWorth):N0}");
                text.AppendLine();
            }
            if (s.Phase == GamePhase.YearSelect && s.Auction.Active)
            {
                text.AppendLine($"<b>本年预选地块与 AI 意向</b>");
                foreach (int lotId in s.Auction.OfferedLotIds)
                {
                    var lot = s.Lots[lotId];
                    text.AppendLine($"{lot.Name}（底价 ¥{lot.BasePrice:N0}）：{game.Auction.RivalsOn(lotId)}");
                }
                text.AppendLine();
            }
            if (s.Phase == GamePhase.Auction && s.Auction.Active && s.Auction.Current != null)
            {
                var pa = s.Auction.Current; var lot = s.Lots[pa.LotId];
                var leader = s.Companies.Find(c => c.Id == pa.LeaderId);
                text.AppendLine($"<b>{lot.Name} 竞标中</b>").AppendLine($"底价：¥{pa.BasePrice:N0}").AppendLine($"当前价：¥{pa.CurrentBid:N0}")
                    .AppendLine($"领先：{(leader != null ? leader.Name : "—")}").AppendLine($"回合：{pa.Round}/{pa.MaxRounds}");
                text.AppendLine("<b>在场公司</b>");
                foreach (var b in pa.Bidders)
                {
                    var c = s.Companies.Find(x => x.Id == b.CompanyId);
                    text.AppendLine($"{c.Name}：{(b.Active ? (pa.LeaderId == b.CompanyId ? "领先" : "在场") : "已退出")}，最近出价 ¥{b.LastBid:N0}");
                }
                text.AppendLine();
            }
            return text.ToString();
        }

        private string BuildLotInfo()
        {
            var game = app.Game; var s = game.State; var text = new StringBuilder();
            // 项目一览：每块地的设置/进度/销售都带地块名，明确属于哪块地
            foreach (var project in s.Projects)
            {
                var p = project;
                var lot = s.Lots[p.LotId];
                text.AppendLine($"<b>【{lot.Name}】</b>（{lot.Tags}）")
                    .AppendLine($"面积：{lot.Area:N0} ㎡　地质：{lot.Geology}　区域：{(lot.Zone == ZoneType.Commercial ? "商业区" : lot.Zone == ZoneType.Industrial ? "工业区" : "住宅")}");
                if (s.Phase == GamePhase.SurveyDesign && !p.Started)
                {
                    var d = p.Design;
                    int req = d.RequiredLevel();
                    text.AppendLine($"户型：{new[] { "刚需", "改善", "豪宅" }[d.Layout]}　层数：{d.Floors}（小区配置要求 Lv{req}）　评分 {d.Score()}　附加成本 ¥{d.ExtraCost():N0}　勘测：{(p.Surveyed ? "完成" : "未完成")}")
                        .AppendLine($"园林 Lv{d.Landscaping}（评分{Signed((d.Landscaping - req) * 5)}）　物业 Lv{d.Property}（评分{Signed((d.Property - req) * 4)}）　车库/储物 Lv{d.Parking}（评分{Signed((d.Parking - req) * 3)}）");
                    if (p.TeamId >= 0)
                    {
                        var team = game.Map.Entity(p.TeamId);
                        int years = game.Costs.BuildYears(s, game.Map, team, p);
                        text.AppendLine($"施工队：{team.Name}（等级 {team.Grade}）　进场费 ¥{p.TeamQuote:N0}　供养年费 ¥{game.Costs.TeamUpkeep(s, team, p):N0}　预计 {years} 回合");
                    }
                    var quote = game.Costs.MaterialQuote(s, game.Map, Math.Max(0, p.SupplierId), p.TimberSupplierId < 0 ? 2 : p.TimberSupplierId, p);
                    text.AppendLine($"材料到场价合计 ¥{quote.Total:N0}");
                }
                else if (p.Started)
                {
                    text.AppendLine($"施工：{(p.Progress >= 100 ? "已交付" : $"{ConstructionSystem.StageName(p.Stage)} {p.Progress:0.0}%")}　停工剩余 {p.DelayDays} 天" +
                        (p.SalesOpen ? $"　销售：{p.UnitsSold}/{p.UnitsTotal}（窗口 {game.Sales.SaleWindowTurns(p)} 回合，第 {p.SaleTurn} 回合）　累计回款 ¥{p.SalesRevenue:N0}" : ""));
                }
                text.AppendLine();
            }
            return text.ToString();
        }

        private string BuildFinanceInfo()
        {
            var game = app.Game; var s = game.State; var text = new StringBuilder();
            if (s.Phase == GamePhase.Construction || s.Phase == GamePhase.Sales)
                text.AppendLine("未来 6 回合现金预测：" + string.Join(" / ", game.CashForecast().Select(v => (v / 10000) + "万"))).AppendLine();
            if (s.Phase == GamePhase.Settlement)
            {
                text.AppendLine($"<size=28><b>评级 {game.Grade()}（第 {game.Rank()} 名）</b></size>").AppendLine(s.EndReason)
                    .AppendLine($"累计投入（已完结项目）：¥{s.LifetimeSpent:N0}").AppendLine($"累计销售回款：¥{s.LifetimeRevenue:N0}")
                    .AppendLine($"在管项目：{s.Projects.Count} 个").AppendLine($"最终现金：¥{s.Cash:N0}　贷款：¥{s.Debt:N0}");
                text.AppendLine("<b>公司排名（净资产）</b>");
                var standings = s.Companies.OrderByDescending(c => c.IsPlayer ? s.NetAssets() : c.NetWorth).ToList();
                for (int i = 0; i < standings.Count; i++)
                    text.AppendLine($"{i + 1}. {standings[i].Name}：¥{(standings[i].IsPlayer ? s.NetAssets() : standings[i].NetWorth):N0}");
            }
            return text.ToString();
        }

        private string BuildLogInfo()
        {
            var s = app.Game.State;
            var text = new StringBuilder();
            text.AppendLine($"<b>操作日志</b>（共 {s.Logs.Count} 条）").AppendLine();
            text.Append(string.Join("\n", s.Logs.Skip(Math.Max(0, s.Logs.Count - 15))));
            return text.ToString();
        }

        private string BuildOverviewInfo()
        {
            var game = app.Game; var s = game.State; var text = new StringBuilder();
            if (s.Auction.Year > 0)
                text.AppendLine($"<b>第 {s.Auction.Year}/{game.Auction.Config.MaxYears} 回合</b>（1 回合 = 1 年），竞拍额度 ¥{s.Player().YearPurse:N0}").AppendLine();
            foreach (var p in s.Projects)
            {
                var lot = s.Lots[p.LotId];
                text.AppendLine($"<b>【{lot.Name}】</b>（{lot.Tags}）");
                if (p.Started && s.Phase >= GamePhase.Construction && s.Phase != GamePhase.Settlement)
                    text.AppendLine($"施工：{(p.Progress >= 100 ? "已交付" : $"{ConstructionSystem.StageName(p.Stage)} {p.Progress:0.0}%")}　销售：{(p.SalesOpen ? $"{p.UnitsSold}/{p.UnitsTotal}" : "未开盘")}");
                text.AppendLine();
            }
            if (s.Phase == GamePhase.Settlement)
                text.AppendLine($"<b>评级 {game.Grade()}（第 {game.Rank()} 名）</b>：{s.EndReason}").AppendLine();
            text.AppendLine("<b>各公司净资产</b>");
            var standings = s.Companies.OrderByDescending(c => c.IsPlayer ? s.NetAssets() : c.NetWorth).ToList();
            foreach (var c in standings)
                text.AppendLine($"{(c.IsPlayer ? "▶ " : "")}{c.Name}：¥{(c.IsPlayer ? s.NetAssets() : c.NetWorth):N0}");
            return text.ToString();
        }

        private static string PhaseName(GamePhase phase)
        {
            switch (phase)
            {
                case GamePhase.MapPreview: return "开局预览"; case GamePhase.YearSelect: return "选地块阶段";
                case GamePhase.Auction: return "竞标阶段"; case GamePhase.SurveyDesign: return "开发阶段";
                case GamePhase.Construction: return "建设阶段";
                case GamePhase.Sales: return "售卖阶段"; default: return "结算评价";
            }
        }

        private RectTransform Panel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color; return (RectTransform)go.transform;
        }
        private Text Label(Transform parent, string name, int size, TextAnchor anchor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>(); text.font = font; text.fontSize = size; text.color = new Color(0.90f, 0.94f, 0.95f);
            text.alignment = anchor; text.supportRichText = true; text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }
        private static void Anchor(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        { rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax; }
        private Button Button(Transform parent, string label, Action action)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button)); go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>(); image.color = new Color(0.16f, 0.28f, 0.34f, 1);
            var button = go.GetComponent<Button>(); button.targetGraphic = image;
            var colors = button.colors; colors.highlightedColor = new Color(0.28f, 0.48f, 0.55f); colors.disabledColor = new Color(0.16f, 0.17f, 0.18f); button.colors = colors;
            var text = Label(go.transform, "Text", 16, TextAnchor.MiddleCenter); text.text = label; Anchor(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(5, 2), new Vector2(-5, -2));
            button.onClick.AddListener(() => { try { action(); actionsDirty = true; RefreshAll(); } catch (Exception e) { app.Notify(e.Message); } });
            return button;
        }
        private Button ActionButton(string label, Action action, string hover = null)
        {
            Button button;
            if (actionButtonPrefab != null && actionContent != null)
            {
                button = Instantiate(actionButtonPrefab, actionContent, false);
                var text = button.GetComponentInChildren<Text>();
                if (text != null) { text.text = label; if (font != null) text.font = font; }
                button.onClick.AddListener(() => { try { action(); actionsDirty = true; RefreshAll(); } catch (Exception e) { app.Notify(e.Message); } });
            }
            else
            {
                button = Button(actionContent, label, action);
                button.gameObject.AddComponent<LayoutElement>().preferredHeight = 40;
            }
            AttachHoverTip(button, hover);
            return button;
        }

        private static void AttachHoverTip(Button button, string hover)
        {
            if (button == null || string.IsNullOrEmpty(hover)) return;
            var tip = button.gameObject.AddComponent<HUDHoverTip>();
            tip.info = hover; tip.hud = button.GetComponentInParent<GameHUD>();
        }

        // 地块的悬停说明：底价、面积、地质、区域、标签。
        private static string LotTip(LotState lot)
        {
            string zone = lot.Zone == ZoneType.Commercial ? "商业区" : lot.Zone == ZoneType.Industrial ? "工业区" : "住宅区";
            return $"{lot.Name}｜{zone}｜底价 ¥{lot.BasePrice:N0}｜面积 {lot.Area:N0} ㎡｜地质 {lot.Geology}｜标签 {lot.Tags}";
        }
        // 悬停提示：鼠标移到按钮上时把详细说明显示到底部信息条，移出后恢复阶段提示。
        public void ShowHoverTip(string info)
        {
            hoverText = info;
            if (logText != null) { logText.color = new Color(0.90f, 0.94f, 0.95f); logText.text = info; }
        }

        public void HideHoverTip()
        {
            hoverText = null;
            RefreshBottomBar();
        }

        // 底部信息条：优先悬停提示；有进行中的地块项目时展示地块栏内容（含已选选项）；
        // 其余阶段显示操作提示头。
        private void RefreshBottomBar()
        {
            if (logText == null || hoverText != null) return;
            string lotInfo = BuildLotInfo();
            if (!string.IsNullOrEmpty(lotInfo))
            {
                logText.color = new Color(0.90f, 0.94f, 0.95f);
                logText.text = lotInfo;
                return;
            }
            RefreshHeaderBar();
        }

        private void RefreshHeaderBar()
        {
            if (logText == null || hoverText != null) return;
            logText.color = new Color(0.98f, 0.75f, 0.30f);
            logText.text = string.Join("    ", currentHeaders);
        }

        private void Header(string label)
        {
            // 说明文字不再占左侧按钮栏的位置，统一汇总到底部信息条显示。
            currentHeaders.Add(label);
            RefreshHeaderBar();
        }
    }

    // 面板顶部拖动把手：按住拖动改变目标面板位置，松手后用 PlayerPrefs 记忆，下次启动自动恢复。
    public class PanelDragHandle : MonoBehaviour, IDragHandler, IEndDragHandler
    {
        public RectTransform Target; public string PrefsKey;
        public void OnDrag(PointerEventData eventData)
        {
            if (Target == null) return;
            var canvas = Target.GetComponentInParent<Canvas>();
            float scale = canvas != null ? Mathf.Max(0.01f, canvas.scaleFactor) : 1f;
            Target.anchoredPosition += eventData.delta / scale;
        }
        public void OnEndDrag(PointerEventData eventData)
        {
            if (Target == null || string.IsNullOrEmpty(PrefsKey)) return;
            PlayerPrefs.SetFloat(PrefsKey + ".x", Target.anchoredPosition.x);
            PlayerPrefs.SetFloat(PrefsKey + ".y", Target.anchoredPosition.y);
            PlayerPrefs.Save();
        }
        public void Restore()
        {
            if (Target == null || string.IsNullOrEmpty(PrefsKey) || !PlayerPrefs.HasKey(PrefsKey + ".x")) return;
            Target.anchoredPosition = new Vector2(PlayerPrefs.GetFloat(PrefsKey + ".x"), PlayerPrefs.GetFloat(PrefsKey + ".y"));
        }
    }
}
