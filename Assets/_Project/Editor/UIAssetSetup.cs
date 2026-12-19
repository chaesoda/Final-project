using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

/// <summary>
/// UI Toolkit 준비물을 만든다 (메뉴 Cat > Setup UI Assets).
/// - 글꼴: UI/Fonts의 TTF → 동적 SDF Font Asset (한글은 쓰는 글자만 그때그때 아틀라스에 채워 넣음)
/// - 아이콘: UI/Icons의 PNG → Sprite
/// - PanelSettings: Scale With Screen Size, 1506×847 (디자인 1280×720을 0.85배로), Match 0.5
/// 이미 있는 파일은 다시 만들지 않는다.
/// </summary>
public static class UIAssetSetup
{
    public const string UIRoot = "Assets/_Project/UI";
    public const string PanelSettingsPath = UIRoot + "/UI.PanelSettings.asset";
    const string ThemePath = UIRoot + "/UIRuntimeTheme.tss";

    [MenuItem("Cat/Setup UI Assets")]
    public static void SetupAll()
    {
        MakeFont("Jua-Regular");
        MakeFont("GowunDodum-Regular");
        SetupIcons();
        MakePanelSettings();
        AssetDatabase.SaveAssets();
        Debug.Log("[UIAssetSetup] 글꼴·아이콘·PanelSettings 준비 완료");
    }

    static void MakeFont(string name)
    {
        string src = $"{UIRoot}/Fonts/{name}.ttf";
        string dst = $"{UIRoot}/Fonts/{name} SDF.asset";
        if (AssetDatabase.LoadAssetAtPath<FontAsset>(dst) != null) return;

        var font = AssetDatabase.LoadAssetAtPath<Font>(src);
        if (font == null) { Debug.LogWarning($"[UIAssetSetup] 글꼴 없음: {src}"); return; }

        // 샘플 90, 여백 9, 1024 아틀라스, 동적(여러 장 허용) → 한글 글자가 많아도 아틀라스를 늘려 담는다
        var fa = FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024,
                                           AtlasPopulationMode.Dynamic, true);
        fa.name = name + " SDF";
        AssetDatabase.CreateAsset(fa, dst);
        for (int i = 0; i < fa.atlasTextures.Length; i++)
        {
            fa.atlasTextures[i].name = $"{name} Atlas {i}";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[i], fa);
        }
        fa.material.name = name + " Material";
        AssetDatabase.AddObjectToAsset(fa.material, fa);
        EditorUtility.SetDirty(fa);
    }

    static void SetupIcons()
    {
        foreach (var file in Directory.GetFiles($"{UIRoot}/Icons", "*.png"))
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(file.Replace('\\', '/'));
            if (ti == null || ti.textureType == TextureImporterType.Sprite) continue;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
        }
    }

    static void MakePanelSettings()
    {
        // 기본 런타임 테마 (버튼 등 기본 스타일)
        if (!File.Exists(ThemePath))
        {
            File.WriteAllText(ThemePath, "@import url(\"unity-theme://default\");\n");
            AssetDatabase.ImportAsset(ThemePath);
        }

        var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
        if (ps == null)
        {
            ps = ScriptableObject.CreateInstance<PanelSettings>();
            AssetDatabase.CreateAsset(ps, PanelSettingsPath);
        }
        ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
        ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        ps.referenceResolution = new Vector2Int(1506, 847);
        ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        ps.match = 0.5f;
        ps.clearColor = false;
        EditorUtility.SetDirty(ps);
    }
}
