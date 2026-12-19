using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// ModelSwap 표시가 붙은 회색 상자를 Assets/_Project/Models/ 의 모델로 바꾼다.
/// GrayboxBuilder가 씬을 만들 때 자동으로 부르고, 메뉴로 지금 씬에만 다시 적용할 수도 있다.
/// </summary>
public static class ModelSwapper
{
    public const string ModelFolder = "Assets/_Project/Models";
    const string MaterialFolder = "Assets/_Project/Materials/Models";
    const string ShaderName = "Cat/PaletteFlat";

    [MenuItem("Cat/Apply Models (Current Scene)")]
    static void ApplyMenu()
    {
        int n = ApplyAll();
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log($"[ModelSwapper] 모델 {n}개 적용. 모델 폴더: {ModelFolder}");
    }

    [MenuItem("Cat/Revert Models To Graybox (Current Scene)")]
    static void RevertMenu()
    {
        foreach (var s in Object.FindObjectsByType<ModelSwap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            Revert(s);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
    }

    /// <summary>씬의 모든 ModelSwap에 모델을 적용하고, 실제로 바뀐 개수를 돌려준다.</summary>
    public static int ApplyAll()
    {
        var lookup = FindModels();
        int applied = 0;
        foreach (var s in Object.FindObjectsByType<ModelSwap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (lookup.TryGetValue(s.modelKey.ToLowerInvariant(), out var asset) && Apply(s, asset)) applied++;
        return applied;
    }

    /// <summary>모델 폴더의 GameObject 에셋을 이름(소문자) → 에셋으로. 같은 이름이면 .prefab 우선.</summary>
    static Dictionary<string, GameObject> FindModels()
    {
        var map = new Dictionary<string, GameObject>();
        if (!AssetDatabase.IsValidFolder(ModelFolder)) return map;
        foreach (var guid in AssetDatabase.FindAssets("t:GameObject", new[] { ModelFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string key = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            if (map.ContainsKey(key) && !path.EndsWith(".prefab")) continue;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go != null) map[key] = go;
        }
        return map;
    }

    static bool Apply(ModelSwap swap, GameObject asset)
    {
        Revert(swap);

        // 1) 회색 상자 범위 (swap 로컬 공간)
        var graybox = GrayboxRenderers(swap);
        if (graybox.Count == 0) return false;
        var target = LocalBounds(swap.transform, graybox);

        // 2) 모델 복제 (프리팹 연결 없이). 판정은 회색 상자 콜라이더가 하므로 모델 콜라이더는 지운다
        var inst = (GameObject)Object.Instantiate(asset, swap.transform, false);
        inst.name = "Model_" + swap.modelKey;
        inst.transform.localPosition = Vector3.zero;
        inst.transform.localRotation = Quaternion.Euler(swap.rotationOffset);
        inst.transform.localScale = Vector3.one;
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = swap.gameObject.layer;
            t.gameObject.isStatic = swap.gameObject.isStatic;
        }

        var modelRenderers = new List<Renderer>(inst.GetComponentsInChildren<Renderer>(true));
        if (modelRenderers.Count == 0)
        {
            Object.DestroyImmediate(inst);
            Debug.LogWarning($"[ModelSwapper] {swap.modelKey}: 렌더러가 없는 모델이라 건너뜀", swap);
            return false;
        }

        // 3) 크기 맞추기: 비율 유지(기본) 또는 꽉 채우기, 바닥 중앙 정렬
        var src = LocalBounds(swap.transform, modelRenderers);
        Vector3 ratio = new Vector3(
            SafeRatio(target.size.x, src.size.x),
            SafeRatio(target.size.y, src.size.y),
            SafeRatio(target.size.z, src.size.z));
        Vector3 scale = swap.stretchToFit ? ratio : Vector3.one * Mathf.Min(ratio.x, Mathf.Min(ratio.y, ratio.z));
        inst.transform.localScale = Vector3.Scale(inst.transform.localScale, scale);

        src = LocalBounds(swap.transform, modelRenderers);
        Vector3 offset = new Vector3(target.center.x - src.center.x, target.min.y - src.min.y, target.center.z - src.center.z);
        inst.transform.localPosition += offset;

        // 4) 팔레트 머티리얼로 교체
        foreach (var r in modelRenderers)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                Color color = i < swap.paletteColors.Length ? swap.paletteColors[i] : swap.paletteColor;
                mats[i] = CreatePaletteMaterial(swap.modelKey, i, mats[i], color, swap.paletteSnap, swap.textureInfluence);
            }
            r.sharedMaterials = mats;
        }

        // 5) 회색 상자는 숨기기만 한다 (콜라이더는 그대로, 되돌리기 가능)
        foreach (var r in graybox) r.enabled = false;
        swap.appliedInstance = inst;
        EditorUtility.SetDirty(swap);
        return true;
    }

    public static void Revert(ModelSwap swap)
    {
        if (swap.appliedInstance != null) Object.DestroyImmediate(swap.appliedInstance);
        swap.appliedInstance = null;
        foreach (var r in GrayboxRenderers(swap)) r.enabled = true;
    }

    /// <summary>이 표시가 맡는 회색 상자 렌더러: 자식 중 적용된 모델과 다른 ModelSwap 아래는 뺀다</summary>
    static List<Renderer> GrayboxRenderers(ModelSwap swap)
    {
        var list = new List<Renderer>();
        foreach (var r in swap.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (swap.appliedInstance != null && r.transform.IsChildOf(swap.appliedInstance.transform)) continue;
            if (r.GetComponentInParent<ModelSwap>(true) != swap) continue;
            list.Add(r);
        }
        return list;
    }

    static Bounds LocalBounds(Transform space, List<Renderer> renderers)
    {
        var b = new Bounds();
        bool first = true;
        foreach (var r in renderers)
        {
            Bounds mb;
            if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null) mb = mf.sharedMesh.bounds;
            else if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null) mb = smr.sharedMesh.bounds;
            else continue;

            var m = space.worldToLocalMatrix * r.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = m.MultiplyPoint3x4(corner);
                if (first) { b = new Bounds(p, Vector3.zero); first = false; }
                else b.Encapsulate(p);
            }
        }
        return b;
    }

    static float SafeRatio(float target, float source) => source > 1e-4f && target > 1e-4f ? target / source : float.PositiveInfinity;

    /// <summary>
    /// 모델용 팔레트 머티리얼 (Materials/Models/{key}_{index}.mat).
    /// snap: 원래 텍스처 색을 셰이더가 가장 가까운 팔레트 색으로 끌어당긴다 (여러 색 텍스처용, tint는 곱해지는 색).
    /// snap이 아니면 tint(팔레트 색) 한 가지에 텍스처 명암만 남긴다.
    /// </summary>
    public static Material CreatePaletteMaterial(string key, int index, Material original, Color tint, bool snap, float textureInfluence)
    {
        EnsureFolder(MaterialFolder);
        string path = $"{MaterialFolder}/{key}_{index}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find(ShaderName));
            AssetDatabase.CreateAsset(mat, path);
        }

        // AI 텍스처가 있으면 가져온다
        Texture tex = null;
        if (original != null)
            tex = original.HasProperty("_BaseMap") ? original.GetTexture("_BaseMap")
                : original.HasProperty("_MainTex") ? original.GetTexture("_MainTex") : null;
        mat.SetTexture("_BaseMap", tex);

        bool useSnap = snap && tex != null;
        mat.SetFloat("_UsePaletteSnap", useSnap ? 1f : 0f);
        if (useSnap) mat.EnableKeyword("_PALETTE_SNAP");
        else mat.DisableKeyword("_PALETTE_SNAP");
        mat.SetColor("_BaseColor", useSnap ? Color.white : tint); // 맞춤 모드에서는 색을 셰이더가 정한다
        mat.SetFloat("_TextureInfluence", tex != null ? textureInfluence : 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }
}
