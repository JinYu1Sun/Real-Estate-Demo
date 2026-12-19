using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RealEstateDemo.Editor
{
    public class DemoEditorTools : AssetPostprocessor
    {
        private void OnPreprocessModel()
        {
            if (!assetPath.Contains("Resources/Models")) return;
            var importer = (ModelImporter)assetImporter;
            importer.globalScale = 1f; importer.importAnimation = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.optimizeMeshVertices = true;
        }

        [MenuItem("房地产 Demo/一键生成主场景")]
        public static void CreateMainScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
            AssetDatabase.Refresh();
            Debug.Log("主场景已生成。直接点击 Play，C# 会自动创建地图、镜头、UI 与经营内核。");
        }

        [MenuItem("房地产 Demo/检查 Demo 资源")]
        public static void ValidateResources()
        {
            string[] required = { "SM_Building_Stage0", "SM_Building_Stage1", "SM_Building_Stage2", "SM_Building_Stage3",
                "SM_Building_Stage4", "SM_TowerCrane", "SM_Excavator", "SM_PumpTruck", "SM_TransportTruck", "SM_Supplier" };
            foreach (var name in required)
            {
                var model = Resources.Load<GameObject>("Models/" + name);
                if (model == null) throw new FileNotFoundException("Unity 尚未导入模型：" + name);
            }
            if (Resources.Load<TextAsset>("Config/game_config") == null) throw new FileNotFoundException("缺少数值配置");
            Debug.Log("资源检查通过：五阶段建筑、施工机械与数值配置均可从 Resources 加载。");
        }

        [MenuItem("房地产 Demo/打包 Windows x64")]
        public static void BuildWindows()
        {
            if (EditorBuildSettings.scenes.Length == 0)
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
            Directory.CreateDirectory("Builds/Windows");
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Main.unity" }, locationPathName = "Builds/Windows/RealEstateDemo.exe",
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new System.Exception("Windows 打包失败，请查看 Console");
            Debug.Log("Windows Demo 打包完成：" + options.locationPathName);
        }
    }
}
