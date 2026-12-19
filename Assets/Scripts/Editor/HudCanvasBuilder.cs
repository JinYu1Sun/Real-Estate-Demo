using System.IO;
using RealEstateDemo.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RealEstateDemo.Editor
{
    // 在场景里生成一套与代码版完全对应的 HUD 画布，让 UI 可以在编辑器里可视化调整。
    // 生成后选中 HUDCanvas 即可在 Scene/Inspector 里拖位置、改颜色字号；
    // 左侧动态按钮的样式改 Assets/Prefabs/ActionButton.prefab。
    public static class HudCanvasBuilder
    {
        [MenuItem("房地产 Demo/生成可编辑 UI 画布（HUD）")]
        public static void CreateHudCanvas()
        {
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/Fonts/NotoSansSC.otf");
            var hud = Object.FindObjectOfType<GameHUD>();
            GameObject root;
            if (hud == null)
                root = new GameObject("HUDCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(GameHUD));
            else
            {
                root = hud.gameObject;
                if (root.GetComponent<Canvas>() == null) root.AddComponent<Canvas>();
                if (root.GetComponent<CanvasScaler>() == null) root.AddComponent<CanvasScaler>();
                if (root.GetComponent<GraphicRaycaster>() == null) root.AddComponent<GraphicRaycaster>();
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                    Object.DestroyImmediate(root.transform.GetChild(i).gameObject);
            }
            hud = root.GetComponent<GameHUD>();
            var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600, 900); scaler.matchWidthOrHeight = 0.5f;

            // 顶栏（按钮已移入 Esc 菜单，这里只留状态文字）
            var top = Panel(root.transform, "Top bar", new Color(0.035f, 0.06f, 0.08f, 0.96f));
            Anchor(top, new Vector2(0, 1), new Vector2(1, 1), new Vector2(0, -64), new Vector2(0, 0));
            var topText = Label(top, "Status", 19, TextAnchor.MiddleLeft, font);
            Anchor(topText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 0), new Vector2(-16, 0));

            // 左侧操作列表
            var left = Panel(root.transform, "Actions", new Color(0.055f, 0.08f, 0.10f, 0.95f));
            Anchor(left, new Vector2(0, 0), new Vector2(0, 1), new Vector2(12, 158), new Vector2(372, -76));
            var scroll = left.gameObject.AddComponent<ScrollRect>(); scroll.horizontal = false;
            var viewport = Panel(left, "Viewport", new Color(0, 0, 0, 0));
            Anchor(viewport, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = Panel(viewport, "Content", new Color(0, 0, 0, 0));
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = new Vector2(8, 0); content.offsetMax = new Vector2(-8, 0);
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>(); layout.spacing = 7;
            layout.childControlHeight = true; layout.childControlWidth = true; layout.childForceExpandHeight = false;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>(); fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewport; scroll.content = content; scroll.movementType = ScrollRect.MovementType.Clamped;

            // 右侧信息栏
            var right = Panel(root.transform, "Information", new Color(0.055f, 0.08f, 0.10f, 0.94f));
            Anchor(right, new Vector2(1, 0), new Vector2(1, 1), new Vector2(-372, 158), new Vector2(-12, -76));
            var infoText = Label(right, "Info", 16, TextAnchor.UpperLeft, font);
            Anchor(infoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 12), new Vector2(-16, -12));

            // 底部日志
            var bottom = Panel(root.transform, "Log", new Color(0.035f, 0.06f, 0.08f, 0.95f));
            Anchor(bottom, new Vector2(0, 0), new Vector2(1, 0), new Vector2(12, 12), new Vector2(-12, 146));
            var logText = Label(bottom, "Log text", 15, TextAnchor.UpperLeft, font);
            Anchor(logText.rectTransform, Vector2.zero, Vector2.one, new Vector2(16, 10), new Vector2(-16, -10));

            // 提示条（默认隐藏）
            var toast = Panel(root.transform, "Toast", new Color(0.12f, 0.22f, 0.26f, 0.96f));
            Anchor(toast, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(-360, -126), new Vector2(360, -78));
            var toastText = Label(toast, "Message", 17, TextAnchor.MiddleCenter, font);
            Anchor(toastText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12, 4), new Vector2(-12, -4));
            toast.gameObject.SetActive(false);

            // 新手教程条
            var tutorial = Panel(root.transform, "Tutorial", new Color(0.95f, 0.72f, 0.20f, 0.97f));
            Anchor(tutorial, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(-330, 158), new Vector2(330, 204));
            var guide = Label(tutorial, "Guide", 16, TextAnchor.MiddleLeft, font);
            guide.color = new Color(0.12f, 0.14f, 0.15f);
            Anchor(guide.rectTransform, Vector2.zero, Vector2.one, new Vector2(14, 2), new Vector2(-80, -2));
            var close = MakeButton(tutorial, "知道了", font);
            var closeRect = close.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1, 0); closeRect.anchorMax = new Vector2(1, 1);
            closeRect.offsetMin = new Vector2(-76, 4); closeRect.offsetMax = new Vector2(-4, -4);

            // 左侧动态按钮的样式预制体
            Directory.CreateDirectory("Assets/Prefabs");
            var prefabRoot = new GameObject("ActionButton", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            var prefabImage = prefabRoot.GetComponent<Image>(); prefabImage.color = new Color(0.16f, 0.28f, 0.34f, 1);
            var prefabButton = prefabRoot.GetComponent<Button>(); prefabButton.targetGraphic = prefabImage;
            var colors = prefabButton.colors;
            colors.highlightedColor = new Color(0.28f, 0.48f, 0.55f); colors.disabledColor = new Color(0.16f, 0.17f, 0.18f);
            prefabButton.colors = colors;
            var prefabLabel = Label(prefabRoot.transform, "Text", 16, TextAnchor.MiddleCenter, font);
            prefabLabel.text = "按钮文字";
            Anchor(prefabLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(5, 2), new Vector2(-5, -2));
            prefabRoot.GetComponent<LayoutElement>().preferredHeight = 40;
            var prefab = PrefabUtility.SaveAsPrefabAsset(prefabRoot, "Assets/Prefabs/ActionButton.prefab");
            Object.DestroyImmediate(prefabRoot);

            if (Object.FindObjectOfType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            // 把场景对象绑定到 GameHUD 的序列化字段上
            var so = new SerializedObject(hud);
            so.FindProperty("topText").objectReferenceValue = topText;
            so.FindProperty("infoText").objectReferenceValue = infoText;
            so.FindProperty("logText").objectReferenceValue = logText;
            so.FindProperty("toastText").objectReferenceValue = toastText;
            so.FindProperty("tutorialText").objectReferenceValue = guide;
            so.FindProperty("actionContent").objectReferenceValue = content;
            so.FindProperty("tutorialPanel").objectReferenceValue = tutorial.gameObject;
            so.FindProperty("actionButtonPrefab").objectReferenceValue = prefab.GetComponent<Button>();
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(root);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("可编辑 HUD 画布已生成：选中 HUDCanvas 即可在编辑器里调整各面板位置、颜色、字号；" +
                      "左侧动态按钮样式改 Assets/Prefabs/ActionButton.prefab。直接点 Play 生效。");
        }

        private static RectTransform Panel(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image)); go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color; return (RectTransform)go.transform;
        }
        private static Text Label(Transform parent, string name, int size, TextAnchor anchor, Font font)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text)); go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>(); text.font = font; text.fontSize = size; text.color = new Color(0.90f, 0.94f, 0.95f);
            text.alignment = anchor; text.supportRichText = true; text.horizontalOverflow = HorizontalWrapMode.Wrap; text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }
        private static void Anchor(RectTransform rect, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        { rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = offsetMin; rect.offsetMax = offsetMax; }
        private static Button MakeButton(Transform parent, string label, Font font)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button)); go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>(); image.color = new Color(0.16f, 0.28f, 0.34f, 1);
            var button = go.GetComponent<Button>(); button.targetGraphic = image;
            var colors = button.colors; colors.highlightedColor = new Color(0.28f, 0.48f, 0.55f); colors.disabledColor = new Color(0.16f, 0.17f, 0.18f); button.colors = colors;
            var text = Label(go.transform, "Text", 16, TextAnchor.MiddleCenter, font); text.text = label;
            Anchor(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(5, 2), new Vector2(-5, -2));
            return button;
        }
    }
}
