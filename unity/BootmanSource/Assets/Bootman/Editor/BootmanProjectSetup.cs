using System.IO;
using System.Linq;
using Bootman.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace Bootman.EditorTools
{
    /// <summary>
    /// Reproducible editor setup for the prototype: creates the runtime UI theme + PanelSettings asset and the saved
    /// FrontLot scene (camera + BootmanGame/PatrolDirector), and puts the scene first in Build Settings.
    /// Runs once automatically after the scripts first import; also available from the Bootman menu.
    /// </summary>
    [InitializeOnLoad]
    public static class BootmanProjectSetup
    {
        const string Root = "Assets/Bootman";
        const string ScenePath = Root + "/Scenes/FrontLot.unity";
        const string PongScenePath = Root + "/Scenes/RedDoorBeerPong.unity";
        const string DerbyScenePath = Root + "/Scenes/HomeRunDerby.unity";
        const string ThemePath = Root + "/Resources/BootmanRuntimeTheme.tss";
        const string PanelPath = Root + "/Resources/BootmanPanelSettings.asset";

        static BootmanProjectSetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (!File.Exists(ScenePath) || !File.Exists(PongScenePath) || !File.Exists(DerbyScenePath) || AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath) == null) Setup(false);
            };
        }

        [MenuItem("Bootman/Set Up Prototype (scene + UI settings)")]
        public static void SetupMenu() => Setup(true);

        [MenuItem("Bootman/Open Front Lot Scene")]
        public static void OpenScene()
        {
            if (!File.Exists(ScenePath)) Setup(false);
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("Bootman/Delete Local Save (this device)")]
        public static void DeleteSave()
        {
            new LocalSaveStore().Delete();
            Debug.Log("[Bootman] Local save deleted from " + Application.persistentDataPath);
        }

        /// <summary>HUD/menu icons are UI art: no mipmaps, bilinear, uncompressed, so they stay crisp at small sizes.</summary>
        static void ConfigureUiIcons()
        {
            const string dir = Root + "/Resources/Ui/Icons";
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.png"))
            {
                var path = file.Replace('\\', '/');
                if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                if (ti.textureType == TextureImporterType.GUI && !ti.mipmapEnabled && ti.textureCompression == TextureImporterCompression.Uncompressed) continue;
                ti.textureType = TextureImporterType.GUI; ti.mipmapEnabled = false; ti.filterMode = FilterMode.Bilinear;
                ti.textureCompression = TextureImporterCompression.Uncompressed; ti.alphaIsTransparency = true;
                ti.SaveAndReimport();
            }
        }

        public static void Setup(bool openScene)
        {
            // Compile shader variants synchronously in the Editor so first frames (landing view, batch screenshots) never
            // show Unity's cyan placeholder while clear-coat/emissive variants compile.
            EditorSettings.asyncShaderCompilation = false;
            // Unity 6 URP template omits the Test Framework; the Bootman test assemblies need it (UNITY_INCLUDE_TESTS).
            var manifest = File.ReadAllText("Packages/manifest.json");
            if (!manifest.Contains("\"com.unity.test-framework\""))
            {
                UnityEditor.PackageManager.Client.Add("com.unity.test-framework");
                Debug.Log("[Bootman] Requested com.unity.test-framework; Unity will re-import before tests run.");
            }
            Directory.CreateDirectory(Root + "/Scenes");
            Directory.CreateDirectory(Root + "/Resources");
            if (!File.Exists(ThemePath)) File.WriteAllText(ThemePath, "@import url(\"unity-theme://default\");\n");
            AssetDatabase.ImportAsset(ThemePath);

            ConfigureUiIcons();

            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, PanelPath);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(540, 960);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = .5f;
            EditorUtility.SetDirty(panel);
            AssetDatabase.SaveAssets();

            if (!File.Exists(ScenePath))
            {
                var previous = EditorSceneManager.GetActiveScene().path;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var cam = new GameObject("Main Camera") { tag = "MainCamera" };
                cam.AddComponent<Camera>(); cam.AddComponent<AudioListener>();
                cam.transform.SetPositionAndRotation(new Vector3(0, 38, -24), Quaternion.Euler(56, 0, 0));
                new GameObject("BootmanGame").AddComponent<PatrolDirector>();
                EditorSceneManager.SaveScene(scene, ScenePath);
                if (!openScene && !string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
                Debug.Log("[Bootman] Created " + ScenePath);
            }

            if (!File.Exists(PongScenePath))
            {
                // Standalone Red Door Beer Pong scene (the same mini game also opens from the patrol HUD).
                var previous = EditorSceneManager.GetActiveScene().path;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("RedDoorBeerPong").AddComponent<BeerPongBoot>();
                EditorSceneManager.SaveScene(scene, PongScenePath);
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
                Debug.Log("[Bootman] Created " + PongScenePath);
            }

            if (!File.Exists(DerbyScenePath))
            {
                var previous = EditorSceneManager.GetActiveScene().path;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject("HomeRunDerby").AddComponent<DerbyBoot>();
                EditorSceneManager.SaveScene(scene, DerbyScenePath);
                if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous);
                Debug.Log("[Bootman] Created " + DerbyScenePath);
            }

            // Only Bootman scenes ship (drops the URP template's SampleScene).
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath && s.path != PongScenePath && s.path != DerbyScenePath && s.path.StartsWith(Root)).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            scenes.Insert(1, new EditorBuildSettingsScene(PongScenePath, true));
            scenes.Insert(2, new EditorBuildSettingsScene(DerbyScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            if (openScene && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }
    }
}
