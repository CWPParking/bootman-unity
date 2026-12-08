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
        const string ThemePath = Root + "/Resources/BootmanRuntimeTheme.tss";
        const string PanelPath = Root + "/Resources/BootmanPanelSettings.asset";

        static BootmanProjectSetup()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (!File.Exists(ScenePath) || AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelPath) == null) Setup(false);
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

        public static void Setup(bool openScene)
        {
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

            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            if (openScene && EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }
    }
}
