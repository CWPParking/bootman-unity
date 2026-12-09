using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Bootman.EditorTools
{
    /// <summary>
    /// Android test builds (Chris, 2026-12-09: Android phones first for testing, iOS later).
    /// Needs Unity Hub's "Android Build Support" module (with OpenJDK and Android SDK and NDK Tools) for this editor.
    /// Batch: Unity.exe -batchmode -projectPath ... -executeMethod Bootman.EditorTools.BootmanAndroidBuild.CheckAndroid -quit
    ///        Unity.exe -batchmode -projectPath ... -executeMethod Bootman.EditorTools.BootmanAndroidBuild.BuildTestApk -quit
    /// The test APK is signed with Unity's debug key: fine for sideloading, never for the Play Store (that needs a
    /// private upload key kept outside the repo).
    /// </summary>
    public static class BootmanAndroidBuild
    {
        // Placeholder application id; change before any store upload (it cannot change after the first Play release).
        public const string ApplicationId = "com.bootman.game";
        public const string ProductName = "The Bootman";
        const string ApkPath = "Builds/Android/TheBootman-test.apk";

        public static bool AndroidModuleInstalled => BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android);

        [MenuItem("Bootman/Android/Check Android Setup")]
        public static void CheckAndroid()
        {
            Debug.Log("[Bootman] Android Build Support installed: " + AndroidModuleInstalled);
            if (!AndroidModuleInstalled)
            {
                Debug.Log("[Bootman] Missing: Unity Hub > Installs > " + Application.unityVersion + " > Add modules > Android Build Support (tick OpenJDK and Android SDK & NDK Tools).");
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            ConfigurePlayer();
            Debug.Log("[Bootman] Android player settings applied: id " + PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)
                      + ", IL2CPP ARM64, min SDK " + PlayerSettings.Android.minSdkVersion);
        }

        /// <summary>Player settings for phones: IL2CPP + ARM64 (required by Google Play), auto-rotation, no splash changes.</summary>
        [MenuItem("Bootman/Android/Apply Android Player Settings")]
        public static void ConfigurePlayer()
        {
            PlayerSettings.productName = ProductName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, ApplicationId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            if (string.IsNullOrEmpty(PlayerSettings.bundleVersion) || PlayerSettings.bundleVersion == "0.1") PlayerSettings.bundleVersion = "0.1.0";
            if (PlayerSettings.Android.bundleVersionCode < 1) PlayerSettings.Android.bundleVersionCode = 1;
            // The HUD is laid out for both portrait and landscape (tested at 720x1280 and 2560x1440).
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.Android.forceInternetPermission = true; // Firebase later
            AssetDatabase.SaveAssets();
        }

        /// <summary>Development APK of the shipped Bootman scenes, for sideloading onto a test phone.</summary>
        [MenuItem("Bootman/Android/Build Test APK")]
        public static void BuildTestApk()
        {
            if (!AndroidModuleInstalled)
            {
                Debug.LogError("[Bootman] Android Build Support is not installed for Unity " + Application.unityVersion + ".");
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            ConfigurePlayer();
            EditorUserBuildSettings.buildAppBundle = false;
            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(ApkPath));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = ApkPath, target = BuildTarget.Android, targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.Development
            });
            var s = report.summary;
            long bytes = File.Exists(ApkPath) ? new FileInfo(ApkPath).Length : 0;
            Debug.Log($"[Bootman] Android build {s.result}: {s.outputPath} (APK {bytes / (1024f * 1024f):0.0} MB, {s.totalErrors} errors, {s.totalTime})");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
