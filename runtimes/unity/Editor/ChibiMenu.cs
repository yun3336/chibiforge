#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using System.IO;
using System.Linq;

public static class ChibiMenu
{
    [MenuItem("Assets/Chibi/从 JSON 生成播放器")]
    static void Build()
    {
        var obj = Selection.activeObject;
        var path = AssetDatabase.GetAssetPath(obj);
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".json"))
        {
            EditorUtility.DisplayDialog("Chibi", "请先选中 ChibiData.json", "OK");
            return;
        }
        var dir = Path.GetDirectoryName(path).Replace("\\", "/");
        var go = new GameObject("Chibi");
        var player = go.AddComponent<ChibiPlayer>();
        var text = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        var atlas = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/character.png");
        var sprites = AssetDatabase.FindAssets("t:Sprite", new[] { dir + "/sprites" })
            .Select(AssetDatabase.GUIDToAssetPath)
            .Select(p => AssetDatabase.LoadAssetAtPath<Sprite>(p))
            .Where(s => s != null)
            .ToArray();
        var so = new SerializedObject(player);
        so.FindProperty("dataAsset").objectReferenceValue = text;
        so.FindProperty("atlasTex").objectReferenceValue = atlas;
        var pages = so.FindProperty("atlasPages");
        var more = new System.Collections.Generic.List<Texture2D> { atlas };
        for (int n = 2; ; n++)
        {
            var page = AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "/character_" + n + ".png");
            if (page == null) break;
            more.Add(page);
        }
        pages.arraySize = more.Count;
        for (int i = 0; i < more.Count; i++)
            pages.GetArrayElementAtIndex(i).objectReferenceValue = more[i];
        var arr = so.FindProperty("sprites");
        arr.arraySize = sprites.Length;
        for (int i = 0; i < sprites.Length; i++)
            arr.GetArrayElementAtIndex(i).objectReferenceValue = sprites[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        var prefabPath = dir + "/Chibi.prefab";
        PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
        Object.DestroyImmediate(go);
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("Chibi", "已生成 " + prefabPath + "，拖进场景即可。", "OK");
    }
}
#endif
