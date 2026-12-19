using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 메뉴 Cat > Build Title Scene: Title 씬(Assets/_Project/Scenes/Title.unity)을 만들고
/// Build Settings를 Title(0), LivingRoom(1) 순서로 맞춘다.
/// 필요한 에셋(1280×720 PanelSettings, 배경 이미지, 왼쪽 그라데이션 텍스처)도 여기서 준비한다.
/// </summary>
public static class TitleBuilder
{
    public const string TitleScenePath = "Assets/_Project/Scenes/Title.unity";
    public const string GameScenePath = "Assets/_Project/Scenes/LivingRoom.unity";
    const string UIRoot = UIAssetSetup.UIRoot;
    const string TitlePanelPath = UIRoot + "/Title.PanelSettings.asset";
    const string ImagesFolder = UIRoot + "/Images";
    const string BgPath = ImagesFolder + "/title-bg.png";
    const string GradientPath = ImagesFolder + "/title-gradient.png";
    const string BgSource = "Docs/Screenshots/curtain_merged_open.png"; // 보고서용 캡처는 Assets 밖 Docs/로 옮김

    [MenuItem("Cat/Build Title Scene")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        BuildNoPrompt();
    }

    public static void BuildNoPrompt()
    {
        UIAssetSetup.SetupAll();
        PrepareImages();
        TitlePanel();

        // 새 씬을 만들면 쓰지 않는 에셋이 내려가므로, 참조할 에셋은 새 씬을 만든 뒤에 불러온다
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(TitlePanelPath);
        var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UIRoot + "/Title.uxml");
        if (panel == null || tree == null) Debug.LogError($"[TitleBuilder] 에셋을 못 찾음: panel={panel} tree={tree}");
        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.953f, 0.902f, 0.839f); // #F3E6D6
        camGo.AddComponent<AudioListener>();

        var title = new GameObject("TitleScreen").AddComponent<TitleScreen>();
        var so = new SerializedObject(title);
        so.FindProperty("panelSettings").objectReferenceValue = panel;
        so.FindProperty("titleTree").objectReferenceValue = tree;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.SaveScene(scene, TitleScenePath);
        SetBuildScenes();
        Debug.Log("[TitleBuilder] 타이틀 씬 생성 완료: " + TitleScenePath);
    }

    /// <summary>Build Settings = Title, LivingRoom (다른 씬은 뒤에 유지하되 끔)</summary>
    public static void SetBuildScenes()
    {
        var list = new List<EditorBuildSettingsScene>
        {
            new(TitleScenePath, true),
            new(GameScenePath, true),
        };
        foreach (var s in EditorBuildSettings.scenes)
            if (s.path != TitleScenePath && s.path != GameScenePath) list.Add(new EditorBuildSettingsScene(s.path, false));
        EditorBuildSettings.scenes = list.ToArray();
    }

    /// <summary>타이틀 전용 PanelSettings: 디자인과 같은 1280×720 기준 (HUD용은 1506×847)</summary>
    public static PanelSettings TitlePanel()
    {
        var hud = AssetDatabase.LoadAssetAtPath<PanelSettings>(UIAssetSetup.PanelSettingsPath);
        var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(TitlePanelPath);
        if (ps == null)
        {
            ps = ScriptableObject.CreateInstance<PanelSettings>();
            AssetDatabase.CreateAsset(ps, TitlePanelPath);
        }
        ps.themeStyleSheet = hud != null ? hud.themeStyleSheet : null;
        ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        ps.referenceResolution = new Vector2Int(1280, 720);
        ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        ps.match = 0.5f;
        ps.clearColor = false;
        ps.sortingOrder = 10; // 게임 씬에서 메뉴 창이 HUD·클리어 화면(UI.PanelSettings, 0) 위에 그려지게
        EditorUtility.SetDirty(ps);
        AssetDatabase.SaveAssets();
        return ps;
    }

    static void PrepareImages()
    {
        Directory.CreateDirectory(ImagesFolder);

        // 배경: 커튼을 연 거실 캡처를 복사 (Screenshots 폴더를 지워도 타이틀이 깨지지 않게)
        if (!File.Exists(BgPath) && File.Exists(BgSource)) File.Copy(BgSource, BgPath);

        // 왼쪽 그라데이션: rgba(248,240,223) 0.97 → 0.92(62%) → 0(100%)
        var tex = new Texture2D(256, 4, TextureFormat.RGBA32, false);
        var cream = new Color(248f / 255f, 240f / 255f, 223f / 255f);
        for (int x = 0; x < tex.width; x++)
        {
            float t = x / (tex.width - 1f);
            float a = t < 0.62f ? Mathf.Lerp(0.97f, 0.92f, t / 0.62f) : Mathf.Lerp(0.92f, 0f, (t - 0.62f) / 0.38f);
            for (int y = 0; y < tex.height; y++) tex.SetPixel(x, y, new Color(cream.r, cream.g, cream.b, a));
        }
        File.WriteAllBytes(GradientPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.Refresh();

        foreach (var path in new[] { BgPath, GradientPath })
        {
            if (AssetImporter.GetAtPath(path) is not TextureImporter ti) continue;
            ti.textureType = TextureImporterType.Default;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.textureCompression = path == GradientPath ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;
            ti.SaveAndReimport();
        }
        // USS의 url()은 가져올 때 이미지를 찾으므로, 이미지를 만든 뒤 다시 가져온다
        AssetDatabase.ImportAsset(UIRoot + "/Title.uss", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset(UIRoot + "/Title.uxml", ImportAssetOptions.ForceUpdate);
    }
}
