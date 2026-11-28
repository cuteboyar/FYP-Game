#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Automatically configures the generated RPG dialogue sprites with crisp 9-slice borders on import,
/// and provides a 1-click menu item to spawn an editable RPG Dialogue Canvas in the current scene.
/// </summary>
public class RPGDialogueSpritePostprocessor : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        string path = assetPath.Replace("\\", "/");
        if (!path.Contains("Resources/UI/Dialogue/"))
            return;

        var importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;

        if (path.EndsWith("UI_DialogueBox_Panel.png"))
        {
            importer.spriteBorder = new Vector4(30f, 30f, 30f, 30f);
        }
        else if (path.EndsWith("UI_DialogueBox_Nameplate.png"))
        {
            importer.spriteBorder = new Vector4(18f, 18f, 18f, 18f);
        }
        else if (path.EndsWith("UI_DialogueBox_Button.png"))
        {
            importer.spriteBorder = new Vector4(12f, 12f, 12f, 12f);
        }
    }
}

public static class RPGDialogueUISetup
{
    [MenuItem("The Awakened/UI/Create RPG Dialogue Canvas")]
    public static void CreateDialogueCanvasInScene()
    {
#if UNITY_2023_1_OR_NEWER
        var existing = Object.FindFirstObjectByType<RPGDialogueManager>();
#else
        var existing = Object.FindObjectOfType<RPGDialogueManager>();
#endif
        if (existing != null)
        {
            Selection.activeGameObject = existing.gameObject;
            EditorGUIUtility.PingObject(existing.gameObject);
            Debug.Log("[The Awakened] RPGDialogueManager already exists in the scene.");
            return;
        }

        var go = new GameObject("RPGDialogueManager");
        var mgr = go.AddComponent<RPGDialogueManager>();
        mgr.BuildDefaultDialogueUI();
        Undo.RegisterCreatedObjectUndo(go, "Create RPG Dialogue Canvas");
        Selection.activeGameObject = go;
        Debug.Log("[The Awakened] Created RPGDialogueManager + stylized RPG Dialogue Canvas in scene.");
    }
}
#endif
