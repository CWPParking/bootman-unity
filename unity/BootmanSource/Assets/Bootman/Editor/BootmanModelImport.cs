using UnityEditor;
using UnityEngine;

namespace Bootman.EditorTools
{
    /// <summary>Import settings for Chris's rigged Bootman FBX: Humanoid avatar created from the model, metre scale,
    /// axis conversion baked, demo clips imported (Idle looping).</summary>
    public class BootmanModelImport : AssetPostprocessor
    {
        bool IsBootman => assetPath.Replace('\\', '/').EndsWith("Characters/Bootman_Rigged.fbx");

        void OnPreprocessModel()
        {
            if (!IsBootman) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;
            mi.bakeAxisConversion = true;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            mi.importAnimation = true;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            mi.importBlendShapes = false;
            mi.isReadable = false;
        }

        void OnPreprocessAnimation()
        {
            if (!IsBootman) return;
            var mi = (ModelImporter)assetImporter;
            var clips = mi.defaultClipAnimations;
            foreach (var c in clips) c.loopTime = c.name.Contains("Idle");
            mi.clipAnimations = clips;
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!IsBootman) return;
            var anim = root.GetComponentInChildren<Animator>();
            Debug.Log($"[Bootman] Imported rigged model: animator={(anim != null)} avatarValid={(anim != null && anim.avatar != null && anim.avatar.isValid)} human={(anim != null && anim.avatar != null && anim.avatar.isHuman)}");
        }
    }
}
