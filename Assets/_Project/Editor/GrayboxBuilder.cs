using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 메뉴 Cat > Build Graybox Living Room
/// 회색 상자(블록아웃) 거실 씬과 플레이어를 한 번에 만든다.
/// 방 크기 6m(X) × 5m(Z) × 2.6m(높이), 원점이 방 중앙 바닥.
/// 에셋이 늦어도 이 씬만으로 플레이·제출이 가능하게 하는 것이 목적이다.
/// </summary>
public static partial class GrayboxBuilder
{
    const string Root = "Assets/_Project";
    const string ScenePath = Root + "/Scenes/LivingRoom.unity";
    const string MaterialFolder = Root + "/Materials/Graybox";
    const string StageDataPath = Root + "/Data/StageData_LivingRoom.asset";
    const int IgnoreRaycastLayer = 2;

    // 레퍼런스(창가를 바라보는 긴 거실)에 맞춘 비율: 폭 4.6m(X) × 깊이 6m(Z) × 높이 2.6m. 뒷벽(+Z)이 발코니 창
    const float RoomX = 4.3f, RoomZ = 5.2f, RoomH = 2.6f, Wall = 0.1f; // 2026-12-19 4.6×6에서 줄임

    // 아트 팔레트
    const string Cream = "#F6EFE4", Sand = "#E3C9A5", Wood = "#9C7A5B", Mint = "#A9CFC6",
                 Pink = "#E8B4B8", Plum = "#8E6F7A", Greige = "#B7ADA0", Accent = "#F4D35E";

    static readonly Dictionary<string, Material> matCache = new();

    [MenuItem("Cat/Build Graybox Living Room")]
    public static void Build() => Build(ask: true);

    /// <summary>확인 창 없이 덮어쓴다. 열린 씬의 저장하지 않은 변경은 버려진다.</summary>
    [MenuItem("Cat/Rebuild Graybox Living Room (No Prompt)")]
    public static void RebuildWithoutPrompt() => Build(ask: false);

    static void Build(bool ask)
    {
        if (ask)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath) &&
                !EditorUtility.DisplayDialog("회색 상자 거실", "LivingRoom 씬이 이미 있습니다. 새로 만들어 덮어쓸까요?", "덮어쓰기", "취소"))
                return;
        }

        EnsureFolder(Root + "/Scenes");
        EnsureFolder(MaterialFolder);
        EnsureFolder(Root + "/Data");
        EnsureFolder(ModelSwapper.ModelFolder); // AI 모델을 넣는 곳
        matCache.Clear();
        anchors = new Anchors(); // 가구 모델을 놓으면서 다시 잰다

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var stageData = GetOrCreateStageData();

        BuildLighting();
        var room = new GameObject("Room").transform;
        BuildShell(room);
        var furniture = new GameObject("Furniture").transform;
        BuildFurniture(furniture);
        BuildDecor(new GameObject("Decor").transform);
        var curtains = BuildCurtains(new GameObject("Curtains").transform);
        var dirt = BuildDirt(stageData);
        var (items, slots) = BuildArrangement();
        BuildShippingBox(furniture.Find("ShippingBox"), items, slots);
        var tool = BuildPlayer(stageData);
        var grab = tool.GetComponent<GrabController>();
        var pet = tool.GetComponent<PetInteraction>();
        var (cat, templates) = BuildCat(stageData, furniture);
        BuildNavigation(items, dirt, slots, templates, cat.transform, tool.transform.root, curtains.root); // 커튼은 움직이니 NavMesh에서 뺀다
        // UI Toolkit HUD + 클리어 화면 (글꼴·아이콘·PanelSettings가 없으면 먼저 만든다)
        UIAssetSetup.SetupAll();
        var panel = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.PanelSettings>(UIAssetSetup.PanelSettingsPath);
        var hudTree = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(UIAssetSetup.UIRoot + "/HUD.uxml");
        var clearTree = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(UIAssetSetup.UIRoot + "/Clear.uxml");
        var game = new GameObject("GameManager").AddComponent<GameManager>();
        SetRefs(game, ("cat", cat));
        var hud = new GameObject("UIHud").AddComponent<UIHud>();
        var clear = hud.gameObject.AddComponent<ClearScreen>();
        SetRefs(clear, ("game", game), ("hud", hud), ("panelSettings", panel), ("clearTree", clearTree));

        // 마무리 연출: 커튼 열기 (UI_Spec 4-1)
        var finale = game.gameObject.AddComponent<CurtainFinale>();
        SetRefs(finale, ("game", game), ("hud", hud), ("cat", cat), ("curtainL", curtains.left), ("curtainR", curtains.right),
            ("sun", GameObject.Find(SunName).GetComponent<Light>()),
            ("closedVolume", GameObject.Find(ClosedVolumeName).GetComponent<Volume>()),
            ("openVolume", GameObject.Find(OpenVolumeName).GetComponent<Volume>()),
            ("catSunSpot", curtains.sunSpot), ("catLookAt", curtains.lookAt));
        var fso = new SerializedObject(finale);
        var sp = fso.FindProperty("sparkles");
        sp.arraySize = curtains.sparkles.Length;
        for (int i = 0; i < curtains.sparkles.Length; i++) sp.GetArrayElementAtIndex(i).objectReferenceValue = curtains.sparkles[i];
        fso.ApplyModifiedPropertiesWithoutUndo();
        SetRefs(hud, ("tool", tool), ("grab", grab), ("pet", pet), ("cat", cat), ("curtain", finale), ("game", game),
            ("panelSettings", panel), ("hudTree", hudTree));

        // 메뉴(일시정지) 창 (UI_Spec 5-2): 1280×720 기준 타이틀 패널을 같이 써서 디자인 px 그대로
        var menu = hud.gameObject.AddComponent<GameMenu>();
        SetRefs(menu, ("panelSettings", TitleBuilder.TitlePanel()), ("game", game), ("clearScreen", clear),
            ("pauseTree", AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.VisualTreeAsset>(UIAssetSetup.UIRoot + "/Pause.uxml")));

        // 5일차: 모델 교체 표시. Models 폴더에 같은 이름의 모델이 있으면 회색 상자 대신 들어간다
        MarkModelSwaps(furniture, items);
        int swapped = ModelSwapper.ApplyAll();
        if (swapped > 0) Debug.Log($"[GrayboxBuilder] AI 모델 {swapped}개로 교체");

        EditorSceneManager.SaveScene(scene, ScenePath);
        AddSceneToBuildSettings(ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[GrayboxBuilder] 회색 상자 거실 생성 완료: {ScenePath}");
    }

    // ---- 조명 ---------------------------------------------------------------
    // 레퍼런스 분위기: 해 질 녘. 창으로 낮게 들어오는 복숭아빛 햇빛 + 방 안 따뜻한 스탠드 불빛.
    // 빛 번짐(블룸) 없이 '빛나는 것처럼' 보이게: 전등갓은 조명을 받지 않는 밝은 색(Unlit) + 근처에 포인트 라이트.

    const string SunName = "Directional Light (Sunset)";
    const string ClosedVolumeName = "Post Volume (Closed)", OpenVolumeName = "Post Volume (Open)";

    static void BuildLighting()
    {
        // 창(+Z) 쪽에서 낮게 들어오는 노을빛. 창문 벽 조각들이 그림자를 드리워 바닥에 창 모양 빛이 떨어진다
        // 플레이 중엔 커튼이 닫혀 있어 CurtainFinale가 끄고, 커튼을 열면 이 세기로 켠다 (에디터에서는 열린 모습)
        var sun = new GameObject(SunName).AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = HexColor("#FFB48A");
        sun.intensity = 1.5f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.8f;
        sun.transform.rotation = Quaternion.Euler(17f, 196f, 0f);

        // 방 전체를 아주 약하게 채우는 빛 (천장 등은 꺼 둔 느낌)
        var fill = new GameObject("Room Fill").AddComponent<Light>();
        fill.type = LightType.Point;
        fill.color = HexColor("#FFE2C4");
        fill.intensity = 0.35f;
        fill.range = 7f;
        fill.shadows = LightShadows.None;
        fill.transform.position = new Vector3(0f, 1.5f, -0.5f); // 천장 가까이 두면 천장에 뜨거운 얼룩이 생긴다

        // 간접광: 해 질 녘 하늘(분홍빛 크림) / 벽(크림) / 바닥 반사(모래)
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = HexColor("#F3DCD2") * 0.5f;
        RenderSettings.ambientEquatorColor = HexColor("#F6EFE4") * 0.42f;
        RenderSettings.ambientGroundColor = HexColor("#E3C9A5") * 0.38f;

        BuildPostVolume();
    }

    /// <summary>따뜻한 스탠드 불빛 하나 (그림자 없음, Forward+라 여러 개 켜도 가볍다)</summary>
    static void LampLight(Transform parent, string name, Vector3 worldPos, float intensity, float range)
    {
        var l = new GameObject(name).AddComponent<Light>();
        l.transform.SetParent(parent, true);
        l.transform.position = worldPos;
        l.type = LightType.Point;
        l.color = HexColor("#FFC98E");
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
    }

    /// <summary>
    /// 후처리: 색을 정돈하는 것만 쓴다 (톤 매핑·색 보정·화이트 밸런스·스플릿 토닝·약한 비네트).
    /// 흐림 계열(피사계 심도·모션 블러)과 번짐(블룸)은 쓰지 않는다.
    /// </summary>
    static void BuildPostVolume()
    {
        string path = Root + "/Data/LivingRoom_Volume.asset";
        AssetDatabase.DeleteAsset(path);
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, path);

        // Neutral: ACES보다 색상이 덜 틀어져 팔레트 색이 그대로 보인다
        var tone = profile.Add<Tonemapping>(true);
        tone.mode.Override(TonemappingMode.Neutral);

        var color = profile.Add<ColorAdjustments>(true);
        color.postExposure.Override(-0.1f);
        color.contrast.Override(-10f);   // 레퍼런스처럼 부드러운 대비
        color.saturation.Override(-4f);  // 살짝 빛바랜 파스텔

        var wb = profile.Add<WhiteBalance>(true);
        wb.temperature.Override(14f);    // 노을 쪽으로 따뜻하게
        wb.tint.Override(5f);            // 살짝 분홍

        // 어두운 곳은 자두색, 밝은 곳은 복숭아색으로
        var split = profile.Add<SplitToning>(true);
        split.shadows.Override(HexColor("#8E6F7A"));
        split.highlights.Override(HexColor("#F6D3B4"));
        split.balance.Override(10f);

        var vignette = profile.Add<Vignette>(true);
        vignette.color.Override(HexColor("#8E6F7A"));
        vignette.intensity.Override(0.2f);
        vignette.smoothness.Override(0.55f);

        foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
        EditorUtility.SetDirty(profile);

        var volume = new GameObject(ClosedVolumeName).AddComponent<Volume>();
        volume.isGlobal = true;
        volume.sharedProfile = profile;

        // 커튼을 연 뒤의 후처리. 이미 있으면 Inspector에서 고친 값을 지키도록 다시 만들지 않는다
        var open = new GameObject(OpenVolumeName).AddComponent<Volume>();
        open.isGlobal = true;
        open.priority = 1f;
        open.weight = 0f; // CurtainFinale가 0 → 1로 올린다
        open.sharedProfile = GetOrCreateOpenProfile();
    }

    /// <summary>
    /// 커튼을 연 뒤: 조금 더 밝고(노출 +), 덜 바래고(채도 +), 더 따뜻한 노을. 비네트는 약하게.
    /// Data/LivingRoom_Volume_Open.asset. 파일이 있으면 그대로 쓴다 (Inspector 조절값 유지)
    /// </summary>
    static VolumeProfile GetOrCreateOpenProfile()
    {
        string path = Root + "/Data/LivingRoom_Volume_Open.asset";
        var existing = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if (existing != null) return existing;

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        AssetDatabase.CreateAsset(profile, path);
        var tone = profile.Add<Tonemapping>(true);
        tone.mode.Override(TonemappingMode.Neutral);
        var color = profile.Add<ColorAdjustments>(true);
        color.postExposure.Override(0.15f);
        color.contrast.Override(-4f);
        color.saturation.Override(6f);
        color.colorFilter.Override(HexColor("#FFF1E4"));
        var wb = profile.Add<WhiteBalance>(true);
        wb.temperature.Override(20f);
        wb.tint.Override(6f);
        var split = profile.Add<SplitToning>(true);
        split.shadows.Override(HexColor("#8E6F7A"));
        split.highlights.Override(HexColor("#F8C9A0"));
        split.balance.Override(20f);
        var vignette = profile.Add<Vignette>(true);
        vignette.color.Override(HexColor("#8E6F7A"));
        vignette.intensity.Override(0.12f);
        vignette.smoothness.Override(0.6f);
        foreach (var c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
        EditorUtility.SetDirty(profile);
        return profile;
    }

    // ---- 방 껍데기 -----------------------------------------------------------

    // 발코니 창 구멍 (뒷벽, X 범위와 높이)
    const float WinMinX = -1.55f, WinMaxX = 1.25f, WinTop = 2.3f;

    static void BuildShell(Transform parent)
    {
        float hx = RoomX * 0.5f, hz = RoomZ * 0.5f, hy = RoomH * 0.5f;

        // 밝은 나무 바닥 + 크림 벽
        Box("Floor", parent, new Vector3(0f, -0.05f, 0f), new Vector3(RoomX, 0.1f, RoomZ), Sand);

        // 천장: 그림자 없음. 가장자리를 한 단 내린 우물 천장 + 시스템 에어컨 (레퍼런스)
        var ceiling = Box("Ceiling", parent, new Vector3(0f, RoomH + 0.05f, 0f), new Vector3(RoomX, 0.1f, RoomZ), Cream);
        ceiling.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        const float band = 0.4f, drop = 0.14f;
        foreach (var (n, pos, size) in new[]
        {
            ("Tray_L", new Vector3(-hx + band * 0.5f, RoomH - drop * 0.5f, 0f), new Vector3(band, drop, RoomZ)),
            ("Tray_R", new Vector3(hx - band * 0.5f, RoomH - drop * 0.5f, 0f), new Vector3(band, drop, RoomZ)),
            ("Tray_F", new Vector3(0f, RoomH - drop * 0.5f, -hz + band * 0.5f), new Vector3(RoomX, drop, band)),
            ("Tray_B", new Vector3(0f, RoomH - drop * 0.5f, hz - band * 0.5f), new Vector3(RoomX, drop, band)),
        })
        {
            var t = Box(n, parent, pos, size, Cream, collider: false);
            t.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        var ac = Box("AirConditioner", parent, new Vector3(0f, RoomH - 0.035f, -0.9f), new Vector3(0.85f, 0.07f, 0.85f), Cream, collider: false);
        ac.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        Box("AC_Vent", parent, new Vector3(0f, RoomH - 0.072f, -0.9f), new Vector3(0.55f, 0.005f, 0.55f), Greige, collider: false)
            .GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;

        Box("Wall_Front", parent, new Vector3(0f, hy, -hz - Wall * 0.5f), new Vector3(RoomX + Wall * 2f, RoomH, Wall), Cream);
        Box("Wall_Left", parent, new Vector3(-hx - Wall * 0.5f, hy, 0f), new Vector3(Wall, RoomH, RoomZ), Cream);
        Box("Wall_Right", parent, new Vector3(hx + Wall * 0.5f, hy, 0f), new Vector3(Wall, RoomH, RoomZ), Cream);

        // 뒷벽은 창 구멍을 남기고 세 조각으로. 조각들이 노을빛을 막아 바닥에 창 모양 빛이 생긴다
        float bz = hz + Wall * 0.5f, left = -hx - Wall;
        Box("Wall_Back_L", parent, new Vector3((left + WinMinX) * 0.5f, hy, bz), new Vector3(WinMinX - left, RoomH, Wall), Cream);
        Box("Wall_Back_R", parent, new Vector3((WinMaxX + hx + Wall) * 0.5f, hy, bz), new Vector3(hx + Wall - WinMaxX, RoomH, Wall), Cream);
        Box("Wall_Back_Top", parent, new Vector3((WinMinX + WinMaxX) * 0.5f, (WinTop + RoomH) * 0.5f, bz), new Vector3(WinMaxX - WinMinX, RoomH - WinTop, Wall), Cream);

        // 걸레받이: 레퍼런스처럼 벽과 비슷한 밝은 색
        Box("Baseboard_Front", parent, new Vector3(0f, 0.04f, -hz + 0.01f), new Vector3(RoomX, 0.08f, 0.02f), Cream, collider: false);
        Box("Baseboard_Left", parent, new Vector3(-hx + 0.01f, 0.04f, 0f), new Vector3(0.02f, 0.08f, RoomZ), Cream, collider: false);
        Box("Baseboard_Right", parent, new Vector3(hx - 0.01f, 0.04f, 0f), new Vector3(0.02f, 0.08f, RoomZ), Cream, collider: false);
        Box("Baseboard_Back_L", parent, new Vector3((-hx + WinMinX) * 0.5f, 0.04f, hz - 0.01f), new Vector3(WinMinX + hx, 0.08f, 0.02f), Cream, collider: false);
        Box("Baseboard_Back_R", parent, new Vector3((WinMaxX + hx) * 0.5f, 0.04f, hz - 0.01f), new Vector3(hx - WinMaxX, 0.08f, 0.02f), Cream, collider: false);

        BuildWindow(parent, hz);
        BuildOutside(parent, hz);
    }

    /// <summary>발코니 창: 흰 창틀 + 가운데 창살 + 얇은 비침 커튼 + 커튼 레일. 유리 자리에는 보이지 않는 벽</summary>
    static void BuildWindow(Transform parent, float hz)
    {
        var win = Group("Window", parent, Vector3.zero);
        float cx = (WinMinX + WinMaxX) * 0.5f, w = WinMaxX - WinMinX;
        const float f = 0.06f, depth = 0.1f;
        Box("Frame_Top", win, new Vector3(cx, WinTop - f * 0.5f, hz + 0.02f), new Vector3(w, f, depth), Cream, collider: false);
        Box("Frame_Bottom", win, new Vector3(cx, 0.03f, hz + 0.02f), new Vector3(w, 0.06f, depth + 0.04f), Cream, collider: false);
        Box("Frame_L", win, new Vector3(WinMinX + f * 0.5f, WinTop * 0.5f, hz + 0.02f), new Vector3(f, WinTop, depth), Cream, collider: false);
        Box("Frame_R", win, new Vector3(WinMaxX - f * 0.5f, WinTop * 0.5f, hz + 0.02f), new Vector3(f, WinTop, depth), Cream, collider: false);
        Box("Mullion", win, new Vector3(cx + 0.25f, WinTop * 0.5f, hz + 0.02f), new Vector3(0.05f, WinTop, 0.07f), Cream, collider: false);
        Box("Transom", win, new Vector3(cx, 1.95f, hz + 0.04f), new Vector3(w, 0.035f, 0.04f), Cream, collider: false);
        foreach (var r in win.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = ShadowCastingMode.Off;

        // 유리 자리: 플레이어·물건·고양이가 발코니로 나가지 않게 (보이지 않음)
        var glass = new GameObject("Glass_Blocker").AddComponent<BoxCollider>();
        glass.transform.SetParent(win, false);
        glass.transform.position = new Vector3(cx, WinTop * 0.5f, hz + 0.03f);
        glass.size = new Vector3(w, WinTop, 0.04f);
        glass.gameObject.isStatic = true;

        // 커튼 레일. 커튼 자체는 BuildCurtains (열고 닫는 커튼 하나로 합침)
        Box("CurtainRail", win, new Vector3(-0.15f, RoomH - 0.17f, hz - 0.12f), new Vector3(RoomX - 0.5f, 0.03f, 0.04f), Cream, collider: false);
    }

    /// <summary>창밖: 발코니 바닥·난간, 노을 하늘(그라데이션 텍스처), 멀어질수록 하늘색에 묻히는 건물 실루엣</summary>
    static void BuildOutside(Transform parent, float hz)
    {
        var outside = Group("Outside", parent, Vector3.zero);
        Box("Balcony_Floor", outside, new Vector3(0f, -0.05f, hz + 0.65f), new Vector3(RoomX, 0.1f, 1.1f), Greige, collider: false);
        Box("Balcony_Wall_L", outside, new Vector3(-RoomX * 0.5f - 0.05f, 1.3f, hz + 0.65f), new Vector3(0.1f, 2.6f, 1.1f), Cream, collider: false);
        Box("Balcony_Wall_R", outside, new Vector3(RoomX * 0.5f + 0.05f, 1.3f, hz + 0.65f), new Vector3(0.1f, 2.6f, 1.1f), Cream, collider: false);
        float rz = hz + 1.15f;
        Box("Rail_Top", outside, new Vector3(0f, 1.05f, rz), new Vector3(RoomX, 0.04f, 0.05f), Cream, collider: false);
        Box("Rail_Mid", outside, new Vector3(0f, 0.12f, rz), new Vector3(RoomX, 0.03f, 0.04f), Cream, collider: false);
        for (float x = -RoomX * 0.5f + 0.1f; x < RoomX * 0.5f; x += 0.13f)
            Box("Rail_Bar", outside, new Vector3(x, 0.58f, rz), new Vector3(0.018f, 0.92f, 0.018f), Cream, collider: false);

        // 하늘: 조명을 받지 않는 그라데이션 판 (위 민트빛 하늘 → 분홍 → 지평선 복숭아)
        var sky = GameObject.CreatePrimitive(PrimitiveType.Quad);
        sky.name = "Sky";
        Object.DestroyImmediate(sky.GetComponent<Collider>());
        sky.transform.SetParent(outside, false);
        sky.transform.position = new Vector3(0f, 6f, hz + 26f);
        sky.transform.localScale = new Vector3(90f, 40f, 1f);
        sky.GetComponent<MeshRenderer>().sharedMaterial = GetSkyMaterial();

        // 아파트 단지 실루엣: 고층이라 건물들이 눈높이보다 아래로 깔린다. 먼 줄일수록 하늘색에 가깝게(대기 원근)
        var rows = new[] { (z: 9f, hex: "#BFAFAE", hMin: -6f, hMax: 0.5f), (z: 15f, hex: "#D2BDBB", hMin: -4f, hMax: 2.5f), (z: 21f, hex: "#DFC9C3", hMin: -2f, hMax: 4.5f) };
        var rng = new System.Random(7);
        foreach (var row in rows)
        {
            var mat = GetUnlitMaterial("City_" + row.hex.TrimStart('#'), row.hex);
            for (float x = -22f; x < 22f; )
            {
                float w = 1.2f + (float)rng.NextDouble() * 2.2f;
                float top = Mathf.Lerp(row.hMin, row.hMax, (float)rng.NextDouble());
                const float bottom = -25f;
                var b = Box("Building", outside, new Vector3(x + w * 0.5f, (top + bottom) * 0.5f, hz + row.z + (float)rng.NextDouble()), new Vector3(w, top - bottom, 1.5f), Cream, collider: false);
                var r = b.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                x += w + 0.3f + (float)rng.NextDouble() * 1.2f;
            }
        }
        foreach (var r in outside.GetComponentsInChildren<MeshRenderer>()) r.shadowCastingMode = ShadowCastingMode.Off;
        foreach (var t in outside.GetComponentsInChildren<Transform>()) t.gameObject.isStatic = true;
    }

    // ---- 가구 ---------------------------------------------------------------

    // 협탁(소파 앞쪽 끝, 레퍼런스의 버섯 스탠드 자리)
    static readonly Vector3 SideTablePos = new(-RoomX * 0.5f + 0.45f, 0f, -1.48f); // 왼쪽 벽에서 0.45m
    const float SideTableH = 0.55f;

    static void BuildFurniture(Transform parent)
    {
        // 큰 크림색 러그 (밟고 지나가도 걸리지 않게 콜라이더 없음)
        Box("Rug", parent, new Vector3(0.1f, 0.006f, -0.1f), new Vector3(2.3f, 0.012f, 2.8f), Cream, collider: false);

        // AI 모델이 있으면 모델, 없으면 회색 상자. 놓은 뒤 표면을 재서 anchors를 채운다
        BuildSofa(parent);
        BuildCoffeeTable(parent);
        BuildTVStand(parent);
        BuildBookshelf(parent);

        // 협탁: 나무 스툴 모델 (없으면 둥근 크림색 탁자). 윗면 높이를 재서 머그컵 자리·먼지·스탠드를 올린다
        var side = PlaceProp("Stool", parent, "SideTable", SideTablePos, 20f, SideTableH, SizeBy.Height);
        if (side == null)
        {
            side = Group("SideTable", parent, SideTablePos);
            Box("Top", side, new Vector3(0f, SideTableH - 0.02f, 0f), new Vector3(0.48f, 0.02f, 0.48f), Cream, PrimitiveType.Cylinder);
            Box("Stem", side, new Vector3(0f, (SideTableH - 0.04f) * 0.5f, 0f), new Vector3(0.07f, (SideTableH - 0.04f) * 0.5f, 0.07f), Cream, PrimitiveType.Cylinder);
            Box("Base", side, new Vector3(0f, 0.015f, 0f), new Vector3(0.32f, 0.015f, 0.32f), Cream, PrimitiveType.Cylinder);
        }
        anchors.sideTopY = CastDown(side, SideTablePos, SideTableH);

        // 화분: 창가 오른쪽 (장난 '화분 엎기' 대상)
        var plantPos = new Vector3(0.75f, 0f, RoomZ * 0.5f - 0.45f);
        if (PlaceProp("Plant", parent, "Plant", plantPos, 0f, 1.0f, SizeBy.Height) == null)
        {
            var plant = Group("Plant", parent, plantPos);
            Box("Pot", plant, new Vector3(0f, 0.2f, 0f), new Vector3(0.32f, 0.2f, 0.32f), Sand, PrimitiveType.Cylinder);
            Box("Leaves", plant, new Vector3(0f, 0.68f, 0f), new Vector3(0.5f, 0.55f, 0.5f), Mint, PrimitiveType.Sphere);
            Box("Leaves_Top", plant, new Vector3(0.06f, 0.98f, -0.04f), new Vector3(0.3f, 0.3f, 0.3f), Mint, PrimitiveType.Sphere, false);
        }

        // 고양이 방석: 앞쪽 오른쪽 구석
        // 콜라이더 없음: 고양이가 걸어 올라가야 하고, 플레이어가 걸려도 안 된다
        var bedPos = new Vector3(RoomX * 0.5f - 0.6f, 0f, -RoomZ * 0.5f + 0.65f);
        var bedModel = PlaceProp("CatBed", parent, "CatBed", bedPos, 0f, 0.7f, SizeBy.Width);
        if (bedModel != null)
        {
            // 쿠션 윗면을 레이로 잰 뒤 콜라이더는 지운다 (고양이 NavMesh·플레이어 이동에 걸리지 않게)
            anchors.catBedY = CastDown(bedModel, bedPos, 0.05f);
            foreach (var c in bedModel.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c);
        }
        else
        {
            Box("CatBed", parent, bedPos + Vector3.up * 0.03f, new Vector3(0.7f, 0.03f, 0.7f), Pink, PrimitiveType.Cylinder, false);
            anchors.catBedY = 0f;
        }

        // 배송 상자: 앞쪽 왼쪽 바닥 (윗면이 열린 상자)
        var box = Group("ShippingBox", parent, new Vector3(-RoomX * 0.5f + 0.75f, 0f, -RoomZ * 0.5f + 0.5f));
        const float bw = 0.6f, bh = 0.35f, bd = 0.45f, t = 0.02f;
        Box("Bottom", box, new Vector3(0f, t * 0.5f, 0f), new Vector3(bw, t, bd), Sand);
        Box("Side_F", box, new Vector3(0f, bh * 0.5f, -bd * 0.5f + t * 0.5f), new Vector3(bw, bh, t), Sand);
        Box("Side_B", box, new Vector3(0f, bh * 0.5f, bd * 0.5f - t * 0.5f), new Vector3(bw, bh, t), Sand);
        Box("Side_L", box, new Vector3(-bw * 0.5f + t * 0.5f, bh * 0.5f, 0f), new Vector3(t, bh, bd), Sand);
        Box("Side_R", box, new Vector3(bw * 0.5f - t * 0.5f, bh * 0.5f, 0f), new Vector3(t, bh, bd), Sand);
    }

    // ---- 소품·분위기 (레퍼런스) ------------------------------------------------
    // 플로어 스탠드, 창가 의자와 작은 원탁, 행잉 플랜트, 액자, 캔들 (꽃 방석은 12-19부터 정리 물건)
    // (2026-12-19 뺌: 버섯 스탠드, 창가 미니 스탠드, TV 장 무드등, 니트 푸프, 튤립 꽃병. 스탠드에 달린 조명도 함께)

    // ---- 마무리 연출용 커튼 (UI_Spec 4-1) -----------------------------------------
    // 닫힌 커튼 2장: 창 앞(비침 커튼보다 방 쪽), 레일 아래. 피벗 = 창 바깥쪽 가장자리라서 X 크기를 줄이면 양옆으로 걷힌다.
    // 모델이 없어 크림색 얇은 큐브. ModelSwap 키 Curtain_L / Curtain_R (Models 폴더에 넣으면 교체)

    static (Transform root, Transform left, Transform right, Transform[] sparkles, Transform sunSpot, Transform lookAt) BuildCurtains(Transform parent)
    {
        float hz = RoomZ * 0.5f;
        const float overlap = 0.03f, z = -0.15f, bottom = 0.04f;
        float top = RoomH - 0.19f; // 레일 바로 아래
        float cx = (WinMinX + WinMaxX) * 0.5f;
        float h = top - bottom;
        var sheer = GetSheerMaterial();

        // 주름 = 앞뒤로 엇갈리고 ±12° 꺾인 얇은 반투명 판 (예전 비침 커튼과 같은 모양).
        // 피벗 = 바깥쪽 끝. 열 때 CurtainFinale가 주름을 피벗 쪽으로 모으고 더 꺾는다
        Transform Panel(string name, float edgeX, float dir)
        {
            float w = Mathf.Abs(cx - edgeX) + overlap;
            var pivot = Group(name, parent, new Vector3(edgeX, 0f, hz + z));
            int folds = Mathf.Max(3, Mathf.RoundToInt(w / 0.14f));
            float step = w / folds;
            for (int i = 0; i < folds; i++)
            {
                var fold = Box($"Fold_{i}", pivot, new Vector3(dir * step * (i + 0.5f), bottom + h * 0.5f, i % 2 == 0 ? 0f : -0.04f),
                               new Vector3(step * 1.15f, h, 0.006f), Cream);
                var r = fold.GetComponent<MeshRenderer>();
                r.sharedMaterial = sheer;
                r.shadowCastingMode = ShadowCastingMode.Off;
                fold.transform.localRotation = Quaternion.Euler(0f, i % 2 == 0 ? 12f : -12f, 0f);
            }
            AddSwap(pivot, name, Cream);
            return pivot;
        }
        // 바깥쪽 끝은 예전 비침 커튼 자리 (왼쪽은 벽 모서리 가까이, 오른쪽은 창틀 바깥)
        var left = Panel("Curtain_L", -RoomX * 0.5f + 0.1f, 1f);
        var right = Panel("Curtain_R", WinMaxX + 0.35f, -1f);

        // 준비 완료 때 켜지는 반짝임: 두 커튼이 만나는 가장자리를 따라
        var sparkRoot = Group("CurtainSparkles", parent, new Vector3(cx, 0f, hz + z - 0.2f)); // 주름 판에 안 가리게 방 쪽으로
        var sparkles = new Transform[4];
        float[] ys = { 0.7f, 1.15f, 1.6f, 2.05f };
        for (int i = 0; i < sparkles.Length; i++)
        {
            sparkles[i] = DirtSparkleFx(sparkRoot, 0f, 2f, alphaBlend: true); // 같은 후광 + 별을 2배로, 흰 커튼 위라 Alpha Blended (Additive면 흰색에 묻힘)
            sparkles[i].name = $"Sparkle_{i}";
            sparkles[i].localPosition = new Vector3(i % 2 == 0 ? -0.05f : 0.05f, ys[i], 0f);
            // 흰 커튼 위에서 보이게: 후광을 더 진하게, 별은 크림 없이 금빛만
            if (sparkles[i].TryGetComponent<DirtSparkle>(out var fx)) // 텍스처가 없어 마름모로 대체됐으면 건너뜀
            {
                var ds = new SerializedObject(fx);
                ds.FindProperty("glowAlpha").vector2Value = new Vector2(0.6f, 0.95f);
                ds.ApplyModifiedPropertiesWithoutUndo();
                var main = sparkles[i].GetComponentInChildren<ParticleSystem>().main;
                main.startColor = HexColor(Accent);
            }
        }

        // 고양이가 앉을 햇빛 드는 바닥(창 앞, 탁자와 책장 사이)과 바라볼 창
        var sunSpot = Group("CatSunSpot", parent, new Vector3(0.35f, 0f, 1.45f));
        var lookAt = Group("CatLookAt", parent, new Vector3(cx, 1f, hz));

        foreach (var t in parent.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false; // 움직이는 커튼
        return (parent, left, right, sparkles, sunSpot, lookAt);
    }

    static void BuildDecor(Transform parent)
    {
        var glow = GetUnlitMaterial("Lamp_Glow", "#FFE7C4"); // 켜진 전등갓 (조명을 받지 않아 빛나 보인다)
        float hz = RoomZ * 0.5f;

        // 플로어 스탠드: 창가 왼쪽 구석
        var lampPos = new Vector3(-RoomX * 0.5f + 0.4f, 0f, hz - 0.35f);
        var floorLamp = PlaceProp("FloorLamp", parent, "FloorLamp", lampPos, 0f, 1.6f, SizeBy.Height);
        if (floorLamp == null)
        {
            floorLamp = Group("FloorLamp", parent, lampPos);
            Box("Base", floorLamp, new Vector3(0f, 0.015f, 0f), new Vector3(0.28f, 0.015f, 0.28f), Wood, PrimitiveType.Cylinder);
            Box("Pole", floorLamp, new Vector3(0f, 0.78f, 0f), new Vector3(0.025f, 0.76f, 0.025f), Wood, PrimitiveType.Cylinder, false);
            var shade = Box("Shade", floorLamp, new Vector3(0f, 1.55f, 0f), new Vector3(0.42f, 0.14f, 0.42f), Cream, PrimitiveType.Cylinder, false);
            shade.GetComponent<MeshRenderer>().sharedMaterial = glow;
            shade.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        else
        {
            // 모델 갓은 조명을 받는 재질이라 안쪽에 빛나는 원판을 하나 넣어 '켜진 갓'처럼 보이게
            var bulb = Box("Bulb_Glow", parent, lampPos + new Vector3(0f, 1.42f, 0f), new Vector3(0.16f, 0.02f, 0.16f), Cream, PrimitiveType.Cylinder, false);
            bulb.GetComponent<MeshRenderer>().sharedMaterial = glow;
            bulb.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        LampLight(floorLamp, "Light", lampPos + new Vector3(0.1f, 1.35f, -0.1f), 1.6f, 3.4f);

        // 창가: 작은 원탁 + 나무 의자
        var roundPos = new Vector3(-1.2f, 0f, hz - 0.45f);
        var round = PlaceProp("Stool", parent, "RoundTable", roundPos, -30f, 0.5f, SizeBy.Height);
        if (round == null)
        {
            round = Group("RoundTable", parent, roundPos);
            Box("Top", round, new Vector3(0f, 0.6f, 0f), new Vector3(0.42f, 0.015f, 0.42f), Cream, PrimitiveType.Cylinder);
            Box("Leg", round, new Vector3(0f, 0.3f, 0f), new Vector3(0.04f, 0.3f, 0.04f), Cream, PrimitiveType.Cylinder, false);
        }
        // 원탁 윗면을 레이로 재서 머그컵 자리로 쓴다
        anchors.roundTableTop = new Vector3(roundPos.x, CastDown(round, roundPos, 0.5f), roundPos.z);

        var chairPos = new Vector3(-0.2f, 0f, hz - 0.55f);
        if (PlaceProp("Chair", parent, "Chair", chairPos, 160f, 0.82f, SizeBy.Height) == null) // 방 쪽을 비스듬히 본다
        {
        var chair = Group("Chair", parent, chairPos);
        chair.localRotation = Quaternion.Euler(0f, 160f, 0f);
        Box("Seat", chair, new Vector3(0f, 0.44f, 0f), new Vector3(0.44f, 0.03f, 0.4f), Sand);
        foreach (var (x, z) in new[] { (-0.19f, -0.16f), (0.19f, -0.16f), (-0.19f, 0.16f), (0.19f, 0.16f) })
            Box("Leg", chair, new Vector3(x, 0.215f, z), new Vector3(0.03f, 0.43f, 0.03f), Sand, collider: false);
        Box("BackRail", chair, new Vector3(0f, 0.72f, -0.18f), new Vector3(0.44f, 0.05f, 0.03f), Sand, collider: false);
        Box("BackPost_L", chair, new Vector3(-0.19f, 0.6f, -0.18f), new Vector3(0.03f, 0.3f, 0.03f), Sand, collider: false);
        Box("BackPost_R", chair, new Vector3(0.19f, 0.6f, -0.18f), new Vector3(0.03f, 0.3f, 0.03f), Sand, collider: false);
        Box("BackSplat", chair, new Vector3(0f, 0.6f, -0.18f), new Vector3(0.025f, 0.22f, 0.02f), Sand, collider: false);
        }

        // 행잉 플랜트: 창 앞 천장에 매달림 (줄 3개 + 화분 + 늘어진 잎줄기)
        const float hangH = 0.85f;
        if (PlaceProp("HangingPlant", parent, "HangingPlant", new Vector3((WinMinX + WinMaxX) * 0.5f, RoomH - 0.02f - hangH, hz - 0.35f), 0f, hangH, SizeBy.Height, collider: false) == null)
        {
        var hang = Group("HangingPlant", parent, new Vector3((WinMinX + WinMaxX) * 0.5f, 1.7f, hz - 0.35f)); // 창 가운데
        for (int i = 0; i < 3; i++)
        {
            float a = i * 120f * Mathf.Deg2Rad;
            Box("Cord", hang, new Vector3(Mathf.Cos(a) * 0.05f, 0.45f, Mathf.Sin(a) * 0.05f), new Vector3(0.004f, 0.85f, 0.004f), Wood, collider: false);
        }
        Box("Pot", hang, Vector3.zero, new Vector3(0.18f, 0.08f, 0.18f), Greige, PrimitiveType.Cylinder, false);
        var rng = new System.Random(3);
        for (int i = 0; i < 9; i++)
        {
            float a = i * 40f * Mathf.Deg2Rad, len = 0.25f + (float)rng.NextDouble() * 0.45f;
            Box("Vine", hang, new Vector3(Mathf.Cos(a) * 0.08f, -len * 0.5f + 0.04f, Mathf.Sin(a) * 0.08f), new Vector3(0.03f, len, 0.012f), Mint, collider: false)
                .transform.localRotation = Quaternion.Euler(0f, -i * 40f, 0f);
        }
        }

        // 액자: TV 위쪽 오른쪽 벽. 크림 테두리 + 그림 (팔레트 색)
        var frames = Group("PhotoFrames", parent, Vector3.zero);
        float wx = RoomX * 0.5f - 0.012f;
        var pics = new[] { (z: 0.25f, y: 1.72f, w: 0.24f, h: 0.3f, hex: Mint), (z: 0.58f, y: 1.78f, w: 0.3f, h: 0.22f, hex: Pink),
                           (z: 0.92f, y: 1.7f, w: 0.22f, h: 0.28f, hex: Sand), (z: 0.4f, y: 1.4f, w: 0.28f, h: 0.2f, hex: Plum),
                           (z: 0.75f, y: 1.42f, w: 0.2f, h: 0.26f, hex: Mint), (z: 1.08f, y: 1.42f, w: 0.24f, h: 0.2f, hex: Pink) };
        foreach (var pc in pics)
        {
            Box("Frame", frames, new Vector3(wx, pc.y, pc.z), new Vector3(0.012f, pc.h, pc.w), Cream, collider: false);
            Box("Photo", frames, new Vector3(wx - 0.008f, pc.y, pc.z), new Vector3(0.004f, pc.h - 0.05f, pc.w - 0.05f), pc.hex, collider: false);
        }


        // 탁자 위 캔들
        var candle = Box("Candle", parent, new Vector3(TableX - 0.1f, anchors.tableTopY + 0.03f, TableZ + 0.2f), new Vector3(0.06f, 0.03f, 0.06f), Cream, PrimitiveType.Cylinder, false);
        candle.GetComponent<MeshRenderer>().sharedMaterial = glow;

        foreach (var t in parent.GetComponentsInChildren<Transform>(true))
            if (t.GetComponent<Light>() == null) t.gameObject.isStatic = true;
    }

    // ---- 플레이어 ------------------------------------------------------------

    static ToolController BuildPlayer(StageData stageData)
    {
        var player = new GameObject("Player");
        player.layer = IgnoreRaycastLayer;   // 도구 레이가 자기 몸에 맞지 않게
        player.transform.SetPositionAndRotation(new Vector3(0.3f, 0f, -RoomZ * 0.5f + 0.55f), Quaternion.identity); // 현관 쪽에서 창가를 바라본다 (레퍼런스 구도)

        var cc = player.AddComponent<CharacterController>();
        cc.height = 1.7f;
        cc.radius = 0.3f;
        cc.center = new Vector3(0f, 0.85f, 0f);
        cc.stepOffset = 0.3f;
        cc.skinWidth = 0.03f;

        var camGo = new GameObject("Main Camera");
        camGo.tag = "MainCamera";
        camGo.layer = IgnoreRaycastLayer;
        camGo.transform.SetParent(player.transform, false);
        camGo.transform.localPosition = new Vector3(0f, 1.4f, 0f);
        var cam = camGo.AddComponent<Camera>();
        cam.nearClipPlane = 0.05f;
        cam.fieldOfView = 70f;
        var camData = cam.GetUniversalAdditionalCameraData();
        camData.renderPostProcessing = true;                       // 색 보정 볼륨 적용
        camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing; // 계단 현상만 정리 (흐림 없음)
        camGo.AddComponent<AudioListener>();

        // 손에 든 도구 (회색 상자 버전)
        var hand = new GameObject("ToolViews").transform;
        hand.SetParent(camGo.transform, false);

        var duster = Group("Duster", hand, new Vector3(0.36f, -0.46f, 0.6f)); // 원점 = 손잡이 끝 (화면 오른쪽 아래 밖)
        duster.localRotation = Quaternion.Euler(-20f, 0f, 14f); // 살짝 왼쪽으로 세워 둬야 좌우로 흔들 때 양쪽이 고르게 보인다
        // 먼지떨이 모델은 옆으로 누워 있어서 깃털이 위(+Y)로 가게 Z축으로 세운다
        if (!AttachToolModel(duster, "Duster", 0.42f, SizeBy.Max, new Vector3(0f, 0f, -58f), Vector3.zero, gripAtLowest: true))
        {
            Box("Handle", duster, new Vector3(0f, 0f, 0f), new Vector3(0.025f, 0.15f, 0.025f), Wood, PrimitiveType.Cylinder, false);
            Box("Feathers", duster, new Vector3(0f, 0.19f, 0f), new Vector3(0.08f, 0.11f, 0.08f), Pink, PrimitiveType.Sphere, false);
        }

        var sponge = Group("Sponge", hand, new Vector3(0.4f, -0.37f, 0.62f));
        sponge.localRotation = Quaternion.Euler(-15f, -15f, -8f); // 세로로 세워 들고 살짝 기울임
        // 스펀지 모델: Z 90°로 세워서 긴 변이 세로 (높이 17cm)
        if (!AttachToolModel(sponge, "Sponge", 0.17f, SizeBy.Height, new Vector3(0f, 0f, 90f), Vector3.zero))
        {
            Box("Body", sponge, Vector3.zero, new Vector3(0.12f, 0.05f, 0.08f), Accent, PrimitiveType.Cube, false);
            Box("Scrub", sponge, new Vector3(0f, -0.032f, 0f), new Vector3(0.12f, 0.015f, 0.08f), Mint, PrimitiveType.Cube, false);
        }
        sponge.gameObject.SetActive(false); // 시작 도구는 먼지떨이

        foreach (var r in hand.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.gameObject.layer = IgnoreRaycastLayer;
        }

        var pc = player.AddComponent<PlayerController>();
        SetRefs(pc, ("data", stageData), ("cameraRoot", camGo.transform));

        var tc = camGo.AddComponent<ToolController>();
        var so = new SerializedObject(tc);
        so.FindProperty("data").objectReferenceValue = stageData;
        var views = so.FindProperty("toolViews");
        views.arraySize = 2;
        views.GetArrayElementAtIndex((int)ToolType.Duster).objectReferenceValue = duster;
        views.GetArrayElementAtIndex((int)ToolType.Sponge).objectReferenceValue = sponge;
        so.FindProperty("showDebugHud").boolValue = false; // UIHud가 대신 그린다
        so.ApplyModifiedPropertiesWithoutUndo();

        var grab = camGo.AddComponent<GrabController>();
        SetRefs(grab, ("data", stageData), ("tool", tc), ("playerCollider", cc));
        var pet = camGo.AddComponent<PetInteraction>();
        SetRefs(pet, ("data", stageData));
        return tc;
    }

    // ---- 정리 (3일차) ---------------------------------------------------------
    // 지정 위치 4 (리모컨, 하트 쿠션, 꽃 방석, 머그컵) + 순서 배치 3 (책 1·2·3권, 키 순서).
    // 물건 피벗 = 세웠을 때 바닥 중앙. 슬롯 피벗 = 그 바닥이 놓일 자리.

    static (Transform items, Transform slots) BuildArrangement()
    {
        var items = new GameObject("Items").transform;
        var slots = new GameObject("Slots").transform;

        // 리모컨 → 거실 탁자 위
        var remoteSize = new Vector3(0.06f, 0.026f, 0.2f);
        var remote = Item(items, "Remote", "Remote", 0, "리모컨", new Vector3(0.9f, 0f, 1.7f), Quaternion.Euler(0f, 40f, 0f));
        // 리모컨 모델은 서 있으므로 X축 −90°로 눕혀 버튼이 위를 보게 (길이 20cm)
        var remoteModel = AttachItemModel(remote, "Remote", 0.2f, SizeBy.Depth, new Vector3(-90f, 0f, 0f));
        if (remoteModel.HasValue) remoteSize = remoteModel.Value;
        else
        {
            Box("Body", remote, new Vector3(0f, remoteSize.y * 0.5f, 0f), remoteSize, Plum);
            Box("Button", remote, new Vector3(0f, remoteSize.y + 0.002f, 0.05f), new Vector3(0.02f, 0.006f, 0.02f), Accent, collider: false);
        }
        // 탁자 앞쪽 끝에 TV(+X 벽)를 향해 세로로 똑바로: 길이 방향이 X축 (yaw 90)
        Slot(slots, "Slot_Remote", "Remote", 0, RotationRule.Flip180, new Vector3(TableX, anchors.tableTopY, TableZ - 0.38f), 90f, remoteSize);

        // 쿠션 → 소파 왼쪽, 등받이에 기대어
        var cushionSize = new Vector3(0.4f, 0.38f, 0.12f);
        var cushion = Item(items, "Cushion", "Cushion", 0, "쿠션", new Vector3(-0.6f, 0f, -1.55f), Quaternion.Euler(0f, 70f, 0f));
        var cushionModelSize = AttachItemModel(cushion, "Cushion", CushionWidth); // 하트 쿠션 모델
        if (cushionModelSize.HasValue) cushionSize = cushionModelSize.Value;
        else Box("Body", cushion, new Vector3(0f, cushionSize.y * 0.5f, 0f), cushionSize, Accent);
        // 바닥에 누워 있게: 앞면(+Z)이 하늘을 보도록 X −90°. 피벗(세웠을 때 바닥)이 옆으로 가므로 두께 절반만큼 띄운다
        cushion.rotation = Quaternion.Euler(0f, 70f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        cushion.position = new Vector3(cushion.position.x, cushionSize.z * 0.5f + 0.005f, cushion.position.z);
        Slot(slots, "Slot_Cushion", "Cushion", 0, RotationRule.Flip180, anchors.cushionSlot, anchors.cushionSlotYaw, cushionSize);

        // 꽃 방석 → 소파 반대쪽 끝, 등받이에 세워 기대어 (TV 쪽 바닥에 누워 있다)
        var flowerSize = FlowerCushionSize();
        var flower = Item(items, "FlowerCushion", "FlowerCushion", 0, "꽃 방석", new Vector3(1.3f, 0f, 1.25f), Quaternion.Euler(0f, 15f, 0f));
        var flowerModel = AttachItemModel(flower, "FlowerCushion", FlowerCushionWidth, SizeBy.Width, FlowerCushionRotation);
        if (flowerModel.HasValue) flowerSize = flowerModel.Value;
        else Box("Body", flower, new Vector3(0f, flowerSize.y * 0.5f, 0f), flowerSize, Cream);
        flower.rotation = Quaternion.Euler(0f, 15f, 0f) * Quaternion.Euler(-90f, 0f, 0f); // 바닥에 누움 (앞면이 위)
        flower.position = new Vector3(flower.position.x, flowerSize.z * 0.5f + 0.005f, flower.position.z);
        Slot(slots, "Slot_FlowerCushion", "FlowerCushion", 0, RotationRule.Flip180, anchors.flowerSlot, anchors.cushionSlotYaw, flowerSize);

        // 머그컵 → 소파 옆 협탁 (TV 장 위에 놓여 있다)
        var mugSize = new Vector3(0.11f, 0.1f, 0.08f);
        var mug = Item(items, "Mug", "Mug", 0, "머그컵", anchors.mugStart, Quaternion.identity);
        var mugModel = AttachItemModel(mug, "Mug", 0.09f, SizeBy.Height);
        if (mugModel.HasValue) mugSize = mugModel.Value;
        else
        {
            Box("Body", mug, new Vector3(0f, 0.05f, 0f), new Vector3(0.08f, 0.05f, 0.08f), Cream, PrimitiveType.Cylinder);
            Box("Handle", mug, new Vector3(0.05f, 0.05f, 0f), new Vector3(0.02f, 0.05f, 0.025f), Cream, collider: false);
        }
        // 머그컵 → 창가 원탁 가운데 (TV 장 위에서 시작)
        Slot(slots, "Slot_Mug", "Mug", 0, RotationRule.Any, anchors.roundTableTop, 0f, mugSize);

        // 책 1~4권 → 책장 가운데 칸, 키 작은 순서로. 책등(+X)이 방 쪽을 본다.
        // 모델(light_blue_book)이 있으면 모델 + 겉표지(tripo_part_1)만 권마다 다른 팔레트 색
        var books = new[]
        {
            (order: 1, h: 0.20f, hex: Pink,  start: new Vector3(-0.5f, 0f, 1.3f),   yaw: 20f),
            (order: 2, h: 0.23f, hex: Mint,  start: new Vector3(1.25f, 0f, -1.25f), yaw: -35f),
            (order: 3, h: 0.26f, hex: Wood,  start: new Vector3(TableX + 0.02f, anchors.tableTopY, TableZ - 0.1f), yaw: 80f),
            (order: 4, h: 0.29f, hex: Plum,  start: new Vector3(0.95f, 0f, 0.6f),   yaw: 120f),
        };
        const float bookGap = 0.11f; // 슬롯 간격 (책 두께 4~6cm + 여유)
        foreach (var b in books)
        {
            var book = Item(items, $"Book{b.order}", "Book", b.order, $"책 {b.order}권", b.start, Quaternion.identity);
            // 모델은 누워 있다(길이 = 모델 Z) → X −90°로 세워 길이가 위(+Y), 책등은 +X 그대로
            Vector3 size;
            var model = AttachItemModel(book, "Book", b.h, SizeBy.Height, new Vector3(-90f, 0f, 0f));
            if (model.HasValue)
            {
                size = model.Value;
                foreach (var r in book.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.name == "tripo_part_1")
                        r.sharedMaterial = ModelSwapper.CreatePaletteMaterial($"Book_Cover{b.order}", 0, r.sharedMaterial,
                                                                             HexColor(b.hex), snap: false, textureInfluence: 0.35f);
            }
            else
            {
                size = new Vector3(0.18f, b.h, 0.05f);
                Box("Body", book, new Vector3(0f, b.h * 0.5f, 0f), size, b.hex);
                Box("Spine", book, new Vector3(0.091f, b.h * 0.5f, 0f), new Vector3(0.004f, b.h * 0.9f, 0.052f), Cream, collider: false);
            }
            // 바닥·탁자 위에 눕혀 둔다 (X축 90°: 두께 방향이 위). 피벗이 두께 가운데에 오도록 두께/2 올림
            book.rotation = Quaternion.Euler(90f, b.yaw, 0f);
            book.position = new Vector3(b.start.x, b.start.y + size.z * 0.5f + 0.003f, b.start.z);
            // 책장 가운데를 중심으로. 방에서 볼 때 왼쪽(+Z)부터 1→4권, 책등(+X)이 방 쪽(−X)을 보게 180°
            float z = ShelfZ - (b.order - 2.5f) * bookGap;
            Slot(slots, $"Slot_Book{b.order}", "Book", b.order, RotationRule.Exact, new Vector3(anchors.bookX, anchors.bookY, z), 180f, size);
        }

        foreach (var t in items.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        foreach (var t in slots.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        return (items, slots);
    }

    // ---- 배송 상자 (4일차) ------------------------------------------------------
    // 안쪽 바닥에 색 스티커(라벨) 3칸. 물건에도 같은 색 스티커. 다 차면 덮개가 닫힌다.

    static void BuildShippingBox(Transform box, Transform items, Transform slots)
    {
        const float bw = 0.6f, bh = 0.35f, bd = 0.45f, floorY = 0.02f;
        Vector3 boxPos = box.position;

        var labels = new[]
        {
            (id: "Yarn",     name: "털실 공",     hex: Pink,   dx: -0.18f, start: new Vector3(0.6f, 0f, -1.2f), size: new Vector3(0.12f, 0.12f, 0.12f)),
            (id: "ToyMouse", name: "장난감 쥐",   hex: Greige, dx: 0f,     start: new Vector3(1.1f, 0f, 1.55f),  size: new Vector3(0.06f, 0.05f, 0.11f)),
            (id: "SnackCan", name: "간식 캔",     hex: Mint,   dx: 0.18f,  start: new Vector3(-1.0f, 0f, 1.75f),  size: new Vector3(0.09f, 0.1f, 0.09f)),
        };

        var slotList = new List<PlacementSlot>();
        foreach (var l in labels)
        {
            // 상자 바닥의 색 스티커
            Box($"Label_{l.id}", box, new Vector3(l.dx, floorY + 0.001f, 0f), new Vector3(0.13f, 0.002f, 0.13f), l.hex, collider: false);

            var item = Item(items, l.id, l.id, 0, l.name, l.start, Quaternion.Euler(0f, l.dx * 300f, 0f));
            var size = l.size;
            // 털실 공(폭 13cm)·장난감 쥐(길이 11cm)는 모델이 있으면 모델
            Vector3? model = l.id == "Yarn" ? AttachItemModel(item, "Yarn", 0.13f, SizeBy.Max)
                           : l.id == "ToyMouse" ? AttachItemModel(item, "ToyMouse", 0.11f, SizeBy.Max)
                           : AttachItemModel(item, "SnackCan", 0.1f, SizeBy.Width); // 간식 캔
            if (model.HasValue) size = model.Value;
            else if (l.id == "Yarn")
                Box("Body", item, new Vector3(0f, l.size.y * 0.5f, 0f), l.size, l.hex, PrimitiveType.Sphere);
            else if (l.id == "SnackCan")
                Box("Body", item, new Vector3(0f, l.size.y * 0.5f, 0f), new Vector3(l.size.x, l.size.y * 0.5f, l.size.z), l.hex, PrimitiveType.Cylinder);
            else
            {
                Box("Body", item, new Vector3(0f, l.size.y * 0.5f, 0f), l.size, l.hex);
                Box("Ear", item, new Vector3(0f, l.size.y, 0.035f), new Vector3(0.05f, 0.02f, 0.01f), Pink, collider: false);
                Box("Tail", item, new Vector3(0f, 0.01f, -0.09f), new Vector3(0.008f, 0.008f, 0.08f), Pink, collider: false);
            }
            // (예전 노란 스티커 '상자에 넣는 물건' 표시는 2026-12-19 사용자 요청으로 뺌)

            slotList.Add(Slot(slots, $"Slot_{l.id}", l.id, 0, RotationRule.Any, boxPos + new Vector3(l.dx, floorY, 0f), 0f, size));
        }

        // 덮개: 경첩(피벗)은 윗면 가장자리, 로컬 +Z가 상자 안쪽. 짧은 덮개(좌우) 먼저, 긴 덮개(앞뒤) 나중에 닫힌다.
        Transform Flap(string name, Vector3 hinge, float yaw, float length, float width, float lift)
        {
            var pivot = Group(name, box, hinge + Vector3.up * lift);
            pivot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Box("Panel", pivot, new Vector3(0f, 0f, width * 0.5f), new Vector3(length, 0.006f, width), Sand, collider: false);
            return pivot;
        }
        var flaps = new[]
        {
            Flap("Flap_L", new Vector3(-bw * 0.5f, bh, 0f), 90f, bd, bw * 0.5f, 0.003f),
            Flap("Flap_R", new Vector3(bw * 0.5f, bh, 0f), -90f, bd, bw * 0.5f, 0.003f),
            Flap("Flap_F", new Vector3(0f, bh, -bd * 0.5f), 0f, bw, bd * 0.5f, 0.01f),
            Flap("Flap_B", new Vector3(0f, bh, bd * 0.5f), 180f, bw, bd * 0.5f, 0.01f),
        };

        var container = box.gameObject.AddComponent<BoxContainer>();
        var so = new SerializedObject(container);
        var sp = so.FindProperty("slots");
        sp.arraySize = slotList.Count;
        for (int i = 0; i < slotList.Count; i++) sp.GetArrayElementAtIndex(i).objectReferenceValue = slotList[i];
        var fp = so.FindProperty("flaps");
        fp.arraySize = flaps.Length;
        for (int i = 0; i < flaps.Length; i++) fp.GetArrayElementAtIndex(i).objectReferenceValue = flaps[i];
        so.ApplyModifiedPropertiesWithoutUndo();

        foreach (var t in box.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        foreach (var t in items.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        foreach (var t in slots.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
    }

    // ---- 고양이 (4일차) -------------------------------------------------------
    // 리깅 없이 분리 파츠: 몸통, 머리, 귀 2, 꼬리, 다리 4, 눈 2. CatAnimator가 코드로 움직인다.

    const string CatOrange = "#F2B26B";

    static (CatBrain cat, Transform templates) BuildCat(StageData data, Transform furniture)
    {
        var bed = furniture.Find("CatBed");
        var cat = Group("Cat", null, new Vector3(bed.position.x, 0f, bed.position.z));
        cat.localRotation = Quaternion.Euler(0f, -120f, 0f);

        var col = cat.gameObject.AddComponent<BoxCollider>();
        col.isTrigger = true; // 쓰다듬기 조준용. 플레이어·물건과 부딪치지 않는다
        col.size = new Vector3(0.26f, 0.38f, 0.52f);
        col.center = new Vector3(0f, 0.19f, 0.02f);

        var agent = cat.gameObject.AddComponent<UnityEngine.AI.NavMeshAgent>();
        agent.radius = 0.15f;
        agent.height = 0.3f;
        agent.speed = 0.8f;
        agent.angularSpeed = 360f;
        agent.acceleration = 6f;
        agent.stoppingDistance = 0.05f;
        agent.baseOffset = 0f;
        agent.enabled = false;

        var model = Group("Model", cat, Vector3.zero);
        Transform body, head, earL, earR, tailPivot;
        var legs = new Transform[4];
        var eyes = new Transform[2];
        // 파츠가 나뉜 고양이 모델이 있으면 그걸 관절에 연결하고, 없으면 회색 상자 고양이
        bool catModel = BuildCatModel(model, out body, out head, out earL, out earR, out tailPivot, legs, eyes);
        if (!catModel)
        {
            for (int i = model.childCount - 1; i >= 0; i--) Object.DestroyImmediate(model.GetChild(i).gameObject); // 반쯤 만든 관절 정리
            for (int i = 0; i < 4; i++) legs[i] = null;
            for (int i = 0; i < 2; i++) eyes[i] = null;
            body = Group("Body", model, new Vector3(0f, 0.2f, 0f));
            Box("Torso", body, Vector3.zero, new Vector3(0.2f, 0.18f, 0.38f), CatOrange, PrimitiveType.Sphere, false);

            head = Group("Head", body, new Vector3(0f, 0.09f, 0.2f));
            Box("Skull", head, Vector3.zero, new Vector3(0.16f, 0.14f, 0.14f), CatOrange, PrimitiveType.Sphere, false);
            Box("Muzzle", head, new Vector3(0f, -0.025f, 0.06f), new Vector3(0.07f, 0.05f, 0.04f), Cream, PrimitiveType.Sphere, false);
            Box("Nose", head, new Vector3(0f, -0.01f, 0.08f), new Vector3(0.015f, 0.01f, 0.01f), Pink, PrimitiveType.Cube, false);

            Transform Ear(string name, float x)
            {
                var pivot = Group(name, head, new Vector3(x, 0.05f, -0.005f));
                pivot.localRotation = Quaternion.Euler(0f, 0f, x > 0 ? -12f : 12f);
                var ear = Box("Ear", pivot, new Vector3(0f, 0.02f, 0f), new Vector3(0.04f, 0.04f, 0.018f), CatOrange, PrimitiveType.Cube, false);
                ear.transform.localRotation = Quaternion.Euler(0f, 0f, 45f); // 마름모 → 반쯤 묻혀 삼각형처럼
                return pivot;
            }
            earL = Ear("Ear_L", -0.045f);
            earR = Ear("Ear_R", 0.045f);

            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -0.035f : 0.035f;
                eyes[i] = Box(i == 0 ? "Eye_L" : "Eye_R", head, new Vector3(x, 0.012f, 0.062f), new Vector3(0.018f, 0.024f, 0.01f), Plum, PrimitiveType.Sphere, false).transform;
            }

            var legPos = new[] { new Vector3(-0.055f, -0.06f, 0.12f), new Vector3(0.055f, -0.06f, 0.12f), new Vector3(-0.055f, -0.06f, -0.12f), new Vector3(0.055f, -0.06f, -0.12f) };
            for (int i = 0; i < 4; i++)
            {
                legs[i] = Group($"Leg_{i}", body, legPos[i]);
                Box("Paw", legs[i], new Vector3(0f, -0.07f, 0f), new Vector3(0.045f, 0.07f, 0.045f), i < 2 ? CatOrange : CatOrange, PrimitiveType.Cylinder, false);
            }

            tailPivot = Group("TailPivot", body, new Vector3(0f, 0.03f, -0.18f));
            tailPivot.localRotation = Quaternion.Euler(50f, 0f, 0f);
            var tail = Box("Tail", tailPivot, new Vector3(0f, 0f, -0.12f), new Vector3(0.035f, 0.12f, 0.035f), CatOrange, PrimitiveType.Cylinder, false);
            tail.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }

        var anim = cat.gameObject.AddComponent<CatAnimator>();
        var aso = new SerializedObject(anim);
        aso.FindProperty("tailUpright").boolValue = catModel; // 모델 꼬리는 위로 서 있다
        aso.FindProperty("body").objectReferenceValue = body;
        aso.FindProperty("head").objectReferenceValue = head;
        aso.FindProperty("earL").objectReferenceValue = earL;
        aso.FindProperty("earR").objectReferenceValue = earR;
        aso.FindProperty("tailPivot").objectReferenceValue = tailPivot;
        var lp = aso.FindProperty("legs");
        lp.arraySize = 4;
        for (int i = 0; i < 4; i++) lp.GetArrayElementAtIndex(i).objectReferenceValue = legs[i];
        var ep = aso.FindProperty("eyes");
        ep.arraySize = 2;
        for (int i = 0; i < 2; i++) ep.GetArrayElementAtIndex(i).objectReferenceValue = eyes[i];
        aso.ApplyModifiedPropertiesWithoutUndo();

        // ---- 장난 ----
        var templates = new GameObject("PrankTemplates").transform; // 비활성: 원본 보관용
        var pawTex = GetOrCreatePawTexture();
        var footprint = Stain(templates, "Footprint", Vector3.zero, new Vector2(0.11f, 0.11f), "Paw", Wood, pawTex, data, points: 1, sparkleScale: 0.3f); // 발자국 0.08 → 0.11m, 반짝임은 0.3배라 발자국을 가리지 않게
        footprint.localRotation = Quaternion.identity;
        var soil = Dust(templates, "Soil", Vector3.zero, data, Wood, Wood); // 흙 먼지 = 나무색 구름 (모래 바닥 위에서도 보이게)
        templates.gameObject.SetActive(false);

        var plant = furniture.Find("Plant");
        foreach (var t in plant.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;

        var pranksRoot = Group("Pranks", cat, Vector3.zero);
        var knock = Group("KnockItem", pranksRoot, Vector3.zero).gameObject.AddComponent<PrankKnockItem>();
        SetString(knock, "label", "물건을 툭 떨어뜨렸어요");
        var prints = Group("Footprints", pranksRoot, Vector3.zero).gameObject.AddComponent<PrankFootprints>();
        SetString(prints, "label", "발자국을 남겼어요");
        SetRefs(prints, ("footprintTemplate", footprint.GetComponent<Cleanable>()));
        var tip = Group("TipPlant", pranksRoot, Vector3.zero).gameObject.AddComponent<PrankTipPlant>();
        SetString(tip, "label", "화분을 엎었어요");
        SetRefs(tip, ("plant", plant), ("soilTemplate", soil.GetComponent<Cleanable>()));

        var brain = cat.gameObject.AddComponent<CatBrain>();
        var bso = new SerializedObject(brain);
        bso.FindProperty("data").objectReferenceValue = data;
        bso.FindProperty("anim").objectReferenceValue = anim;
        bso.FindProperty("bed").objectReferenceValue = bed;
        bso.FindProperty("bedHeight").floatValue = anchors.catBedY;
        // 돌아다닐 범위: 벽에서 30cm 안쪽
        bso.FindProperty("roomMin").vector2Value = new Vector2(-RoomX * 0.5f + 0.3f, -RoomZ * 0.5f + 0.3f);
        bso.FindProperty("roomMax").vector2Value = new Vector2(RoomX * 0.5f - 0.3f, RoomZ * 0.5f - 0.3f);
        var pp = bso.FindProperty("pranks");
        pp.arraySize = 3;
        pp.GetArrayElementAtIndex(0).objectReferenceValue = knock;
        pp.GetArrayElementAtIndex(1).objectReferenceValue = prints;
        pp.GetArrayElementAtIndex(2).objectReferenceValue = tip;
        bso.ApplyModifiedPropertiesWithoutUndo();

        foreach (var t in cat.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        foreach (var t in templates.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        return (brain, templates);
    }

    static void BuildNavigation(params Transform[] ignoreRoots)
    {
        var nav = new GameObject("CatNavMesh").AddComponent<CatNavMesh>();
        var so = new SerializedObject(nav);
        var p = so.FindProperty("ignoreRoots");
        p.arraySize = ignoreRoots.Length;
        for (int i = 0; i < ignoreRoots.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = ignoreRoots[i];
        so.FindProperty("size").vector3Value = new Vector3(RoomX + 0.3f, 3f, RoomZ + 0.3f); // 발코니(창 밖)는 넣지 않는다
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void SetString(Object target, string field, string value)
    {
        var so = new SerializedObject(target);
        so.FindProperty(field).stringValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>고양이 발자국 텍스처: 큰 발바닥 1 + 발가락 4 (부드러운 가장자리)</summary>
    static Texture2D GetOrCreatePawTexture()
    {
        string folder = Root + "/Textures";
        string path = folder + "/Paw_Print.png";
        var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing != null) return existing;
        EnsureFolder(folder);

        const int n = 64;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var blobs = new[]
        {
            (c: new Vector2(0f, -0.28f), r: new Vector2(0.42f, 0.34f)), // 발바닥
            (c: new Vector2(-0.52f, 0.22f), r: new Vector2(0.16f, 0.2f)),
            (c: new Vector2(-0.19f, 0.5f), r: new Vector2(0.16f, 0.2f)),
            (c: new Vector2(0.19f, 0.5f), r: new Vector2(0.16f, 0.2f)),
            (c: new Vector2(0.52f, 0.22f), r: new Vector2(0.16f, 0.2f)),
        };
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            var p = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f);
            float a = 0f;
            foreach (var (c, r) in blobs)
            {
                var q = new Vector2((p.x - c.x) / r.x, (p.y - c.y) / r.y);
                float d = q.magnitude; // 1 = 타원 가장자리
                a = Mathf.Max(a, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1f, d)));
            }
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * 0.9f));
        }
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Transform Item(Transform parent, string name, string id, int order, string displayName, Vector3 pos, Quaternion rot)
    {
        var t = Group(name, parent, pos);
        t.localRotation = rot;
        var rb = t.gameObject.AddComponent<Rigidbody>();
        rb.mass = 0.4f;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        var g = t.gameObject.AddComponent<Grabbable>();
        var so = new SerializedObject(g);
        so.FindProperty("itemId").stringValue = id;
        so.FindProperty("order").intValue = order;
        so.FindProperty("displayName").stringValue = displayName;
        so.ApplyModifiedPropertiesWithoutUndo();
        return t;
    }

    static PlacementSlot Slot(Transform parent, string name, string acceptId, int order, RotationRule rule, Vector3 pos, float yaw, Vector3 itemSize)
    {
        var t = Group(name, parent, pos);
        t.localRotation = Quaternion.Euler(0f, yaw, 0f);

        // 자리 표시: 물건 크기의 반투명 노란 상자
        var ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ghost.name = "Ghost";
        Object.DestroyImmediate(ghost.GetComponent<Collider>());
        ghost.transform.SetParent(t, false);
        ghost.transform.localPosition = new Vector3(0f, itemSize.y * 0.5f, 0f);
        ghost.transform.localScale = itemSize;
        var r = ghost.GetComponent<MeshRenderer>();
        r.sharedMaterial = GetGhostMaterial();
        r.shadowCastingMode = ShadowCastingMode.Off;
        ghost.SetActive(false);

        var slot = t.gameObject.AddComponent<PlacementSlot>();
        var so = new SerializedObject(slot);
        so.FindProperty("acceptId").stringValue = acceptId;
        so.FindProperty("order").intValue = order;
        so.FindProperty("rotationRule").enumValueIndex = (int)rule;
        so.FindProperty("ghost").objectReferenceValue = ghost.transform;
        so.ApplyModifiedPropertiesWithoutUndo();
        return slot;
    }

    /// <summary>비침 커튼: 조명을 받지 않는 반투명 크림 (창빛을 머금은 듯 밝게)</summary>
    static Material GetSheerMaterial()
    {
        string path = $"{MaterialFolder}/Unlit_Sheer.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        var c = HexColor("#FFF3E6");
        c.a = 0.55f;
        mat.SetColor("_BaseColor", c);
        MakeTransparent(mat);
        mat.SetFloat("_Cull", (float)CullMode.Off); // 얇은 판이라 양면
        EditorUtility.SetDirty(mat);
        return mat;
    }

    /// <summary>노을 하늘: 세로 그라데이션 텍스처를 코드로 그린다 (위 → 아래: 푸른 민트 → 분홍 → 복숭아)</summary>
    static Material GetSkyMaterial()
    {
        string texPath = Root + "/Textures/Sky_Sunset.png";
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        if (tex == null)
        {
            EnsureFolder(Root + "/Textures");
            const int n = 256;
            var t = new Texture2D(4, n, TextureFormat.RGB24, false);
            var keys = new[] { (0f, "#F7D6B4"), (0.22f, "#F2C3B6"), (0.5f, "#E8B4B8"), (0.78f, "#C9C3D2"), (1f, "#A9C4CF") };
            for (int y = 0; y < n; y++)
            {
                float v = y / (n - 1f);
                int k = 0;
                while (k < keys.Length - 2 && v > keys[k + 1].Item1) k++;
                float f = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(keys[k].Item1, keys[k + 1].Item1, v));
                var c = Color.Lerp(HexColor(keys[k].Item2), HexColor(keys[k + 1].Item2), f);
                for (int x = 0; x < 4; x++) t.SetPixel(x, y, c);
            }
            File.WriteAllBytes(texPath, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(texPath);
            var imp = (TextureImporter)AssetImporter.GetAtPath(texPath);
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
            tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        string path = $"{MaterialFolder}/Unlit_Sky.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void MakeTransparent(Material mat)
    {
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetShaderPassEnabled("DepthOnly", false);
        mat.SetShaderPassEnabled("ShadowCaster", false);
    }

    /// <summary>URP Unlit 반투명 노랑 (슬롯 자리 표시)</summary>
    static Material GetGhostMaterial()
    {
        string path = $"{MaterialFolder}/Unlit_Ghost.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        var c = HexColor(Accent);
        c.a = 0.35f;
        mat.SetColor("_BaseColor", c);
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetShaderPassEnabled("DepthOnly", false);
        mat.SetShaderPassEnabled("ShadowCaster", false);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ---- 더러움 (2일차) -------------------------------------------------------
    // 구역 3개, 먼지 6개(각 1점), 얼룩 2개(각 2점). 위치는 가구 윗면 높이에 맞췄다.

    static Transform BuildDirt(StageData data)
    {
        var root = new GameObject("Dirt").transform;
        var stainTex = GetOrCreateStainTexture();

        var sofa = Zone("Zone_Sofa", "소파 주변", root, data);
        Dust(sofa, "Dust_SofaSeat", anchors.sofaDust, data);
        Dust(sofa, "Dust_SideTable", SideTablePos + new Vector3(-0.1f, anchors.sideTopY, -0.12f), data);
        Stain(sofa, "Stain_Rug", new Vector3(-0.7f, 0.014f, 0.6f), new Vector2(0.5f, 0.4f), "Juice", Plum, stainTex, data);

        var shelf = Zone("Zone_Shelf", "책장", root, data);
        Dust(shelf, "Dust_ShelfBottom", anchors.shelfBottomDust, data); // 책 칸은 비워 둔다
        Dust(shelf, "Dust_ShelfTop", anchors.shelfTopDust, data);

        var tv = Zone("Zone_TV", "TV 앞", root, data);
        Dust(tv, "Dust_TVStand", anchors.standDust, data);
        Dust(tv, "Dust_Floor", new Vector3(1.35f, 0f, -0.95f), data);
        Stain(tv, "Stain_Floor", new Vector3(0.95f, 0.004f, -RoomZ * 0.5f + 0.8f), new Vector2(0.55f, 0.45f), "Coffee", Wood, stainTex, data);

        // 크기·투명도가 바뀌므로 정적 배칭에서 빼야 한다
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        return root;
    }

    static Transform Zone(string name, string displayName, Transform parent, StageData data)
    {
        var t = Group(name, parent, Vector3.zero);
        var zone = t.gameObject.AddComponent<ZoneProgress>();
        var so = new SerializedObject(zone);
        so.FindProperty("displayName").stringValue = displayName;
        so.FindProperty("data").objectReferenceValue = data;
        so.ApplyModifiedPropertiesWithoutUndo();
        return t;
    }

    static Transform Dust(Transform zone, string name, Vector3 pos, StageData data, string hexA = Plum, string hexB = Greige)
    {
        var root = Group(name, zone, pos);
        root.localRotation = Quaternion.Euler(0f, Mathf.Abs(pos.x * 97f + pos.z * 53f) % 360f, 0f); // 개체마다 다른 방향

        // 조준이 쉽도록 보이는 것보다 조금 큰 트리거
        var col = root.gameObject.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = 0.13f;
        col.center = new Vector3(0f, 0.05f, 0f);

        var visual = Group("Visual", root, Vector3.zero);
        var cloud = GetDustCloudTexture();
        if (cloud != null)
        {
            // 먼지 구름 사진(Textures/Dust_Cloud.png)을 카메라를 보는 판 2장으로: 큰 덩어리 + 옆의 작은 덩어리
            float aspect = (float)cloud.height / cloud.width;
            // 먼지 기본색은 그레이지를 모래 쪽으로 데운 색 (회색 그대로면 노을빛 방에서 차갑게 떠 보임)
            string tint = hexB == Greige ? DustWarm : hexB;
            DustPuff(visual, "Puff", new Vector3(0f, 0f, 0f), 0.4f, aspect, GetDustMaterial(tint, cloud));
            DustPuff(visual, "Puff_Small", new Vector3(0.11f, 0f, -0.06f), 0.24f, aspect, GetDustMaterial(tint, cloud));
        }
        else
        {
            visual.localScale = Vector3.one * 1.4f;
            Box("Fluff", visual, new Vector3(0f, 0.03f, 0f), new Vector3(0.13f, 0.06f, 0.11f), hexA, PrimitiveType.Sphere, false);
            Box("Fluff", visual, new Vector3(0.06f, 0.022f, 0.03f), new Vector3(0.08f, 0.045f, 0.07f), hexA, PrimitiveType.Sphere, false);
            Box("Fluff", visual, new Vector3(-0.05f, 0.018f, -0.03f), new Vector3(0.07f, 0.035f, 0.06f), hexB, PrimitiveType.Sphere, false);
        }

        var sparkle = DirtSparkleFx(root, 0.28f); // 먼지 구름 위쪽
        AddCleanable(root, data, DirtKind.Dust, 1, visual, sparkle);
        return root;
    }

    const string DustWarm = "#CDBBA6"; // 그레이지 #B7ADA0와 모래 #E3C9A5의 중간

    /// <summary>먼지 구름 판 하나: 아래쪽 가장자리가 바닥에 닿게 세우고 Billboard로 카메라를 본다</summary>
    static void DustPuff(Transform visual, string name, Vector3 basePos, float width, float aspect, Material mat)
    {
        float h = width * aspect;
        var pivot = Group(name, visual, basePos + new Vector3(0f, h * 0.42f, 0f)); // 구름 아래는 흐려서 살짝 묻혀도 자연스럽다
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Quad";
        Object.DestroyImmediate(quad.GetComponent<Collider>());
        quad.transform.SetParent(pivot, false);
        quad.transform.localScale = new Vector3(width, h, 1f);
        var r = quad.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        pivot.gameObject.AddComponent<Billboard>().tiltToCamera = 0.2f;
    }

    static Texture2D GetDustCloudTexture()
    {
        string path = Root + "/Textures/Dust_Cloud.png";
        if (AssetImporter.GetAtPath(path) is TextureImporter imp)
        {
            bool changed = !imp.alphaIsTransparency || imp.wrapMode != TextureWrapMode.Clamp || imp.mipmapEnabled == false;
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            if (changed) imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>먼지 구름 재질: URP Unlit 반투명 + 팔레트 색 틴트. 색 이름마다 하나 (먼지 = 그레이지, 화분 흙 = 모래)</summary>
    static Material GetDustMaterial(string hex, Texture2D tex)
    {
        string path = $"{MaterialFolder}/Unlit_Dust_{hex.TrimStart('#')}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        // 조명을 받지 않으므로 팔레트 색보다 조금 어둡게 해서 방 밝기에 맞춘다
        var c = HexColor(hex) * 0.95f;
        c.a = 1f;
        mat.SetColor("_BaseColor", c);
        mat.SetTexture("_BaseMap", tex);
        MakeTransparent(mat);
        mat.SetFloat("_Cull", (float)CullMode.Off);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Transform Stain(Transform zone, string name, Vector3 pos, Vector2 size, string matName, string hex, Texture2D tex, StageData data, int points = 2, float sparkleScale = 1f)
    {
        var root = Group(name, zone, pos);
        root.localRotation = Quaternion.Euler(0f, Mathf.Abs(pos.x * 71f + pos.z * 37f) % 360f, 0f);

        // 작은 얼룩(발자국)도 조준하기 쉽게 최소 16cm
        var col = root.gameObject.AddComponent<BoxCollider>();
        col.isTrigger = true;
        col.size = new Vector3(Mathf.Max(size.x, 0.16f), 0.04f, Mathf.Max(size.y, 0.16f));
        col.center = new Vector3(0f, 0.02f, 0f);

        var visual = Group("Visual", root, Vector3.zero);
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = "Decal";
        Object.DestroyImmediate(quad.GetComponent<Collider>());
        quad.transform.SetParent(visual, false);
        quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // 위를 보게 눕힌다
        quad.transform.localScale = new Vector3(size.x, size.y, 1f);
        var r = quad.GetComponent<MeshRenderer>();
        r.sharedMaterial = GetStainMaterial(matName, hex, tex);
        r.shadowCastingMode = ShadowCastingMode.Off;

        var sparkle = DirtSparkleFx(root, 0.1f, sparkleScale); // 바닥 얼룩 위 0.1m (발자국은 작게 해서 발자국을 덮지 않게)
        AddCleanable(root, data, DirtKind.Stain, points, visual, sparkle);
        return root;
    }

    /// <summary>
    /// 남은 더러움 표시: 후광(fx-glow, 카메라를 봄, 크기·알파가 숨쉼) + 반짝이 파티클(fx-sparkle).
    /// 텍스처가 없으면 예전 노란 마름모로 대체. 처음엔 꺼 둠 (Cleanable이 켬)
    /// </summary>
    static Transform DirtSparkleFx(Transform parent, float height, float scale = 1f, bool alphaBlend = false)
    {
        var glowTex = GetFxTexture("fx-glow");
        var starTex = GetFxTexture("fx-sparkle");
        if (glowTex == null || starTex == null) return Sparkle(parent);

        var root = Group("Sparkle", parent, new Vector3(0f, height, 0f));
        root.localScale = Vector3.one * scale; // 후광·파티클(Hierarchy 스케일)이 함께 커짐
        string suffix = alphaBlend ? "_Alpha" : "";

        // 1) 후광: 카메라를 정면으로 보는 판
        var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
        glow.name = "Glow";
        Object.DestroyImmediate(glow.GetComponent<Collider>());
        glow.transform.SetParent(root, false);
        glow.transform.localScale = Vector3.one * 0.3f;
        var gr = glow.GetComponent<MeshRenderer>();
        gr.sharedMaterial = GetParticleMaterial("Fx_Glow" + suffix, glowTex, "Universal Render Pipeline/Unlit", alphaBlend); // 일반 메시라 정점 색이 없어서 파티클 셰이더 대신 Unlit
        gr.shadowCastingMode = ShadowCastingMode.Off;
        gr.receiveShadows = false;
        glow.AddComponent<Billboard>().tiltToCamera = 1f;

        // 2) 반짝이: 초당 3개, 표시 하나당 최대 6개
        var fx = new GameObject("Stars");
        fx.transform.SetParent(root, false);
        var ps = fx.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.9f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
        main.startColor = new ParticleSystem.MinMaxGradient(HexColor("#F6EFE4"), HexColor(Accent)); // 크림 ~ 금빛
        main.maxParticles = 6;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var emission = ps.emission;
        emission.rateOverTime = 3f;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.15f;
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(0f);
        vel.y = new ParticleSystem.MinMaxCurve(0.05f); // 살짝 위로
        vel.z = new ParticleSystem.MinMaxCurve(0f);
        var size = ps.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0f))); // 0 → 1 → 0
        var pr = fx.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = GetParticleMaterial("Fx_Sparkle" + suffix, starTex, alphaBlend: alphaBlend);
        pr.renderMode = ParticleSystemRenderMode.Billboard;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;

        var ds = root.gameObject.AddComponent<DirtSparkle>();
        var so = new SerializedObject(ds);
        so.FindProperty("glow").objectReferenceValue = gr;
        so.ApplyModifiedPropertiesWithoutUndo();

        root.gameObject.SetActive(false);
        return root;
    }

    /// <summary>Textures/{name}.png: 알파 투명 Default 텍스처로 맞춰서 불러옴</summary>
    static Texture2D GetFxTexture(string name)
    {
        string path = $"{Root}/Textures/{name}.png";
        if (AssetImporter.GetAtPath(path) is TextureImporter ti &&
            (ti.textureType != TextureImporterType.Default || !ti.alphaIsTransparency || ti.wrapMode != TextureWrapMode.Clamp))
        {
            ti.textureType = TextureImporterType.Default;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.mipmapEnabled = true;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>Additive 반투명 (빛이 더해지는 반짝임). 기본은 URP Particles/Unlit. 색·알파는 파티클 색 / MaterialPropertyBlock으로</summary>
    static Material GetParticleMaterial(string name, Texture2D tex, string shaderName = "Universal Render Pipeline/Particles/Unlit", bool alphaBlend = false)
    {
        string path = $"{MaterialFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find(shaderName));
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.shader.name != shaderName) mat.shader = Shader.Find(shaderName);
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", alphaBlend ? 0f : 2f); // Alpha / Additive
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
        mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        mat.SetFloat("_DstBlendAlpha", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_Cull", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Transform Sparkle(Transform parent)
    {
        var go = Box("Sparkle", parent, new Vector3(0f, 0.18f, 0f), Vector3.one * 0.05f, Accent, PrimitiveType.Cube, false);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = GetUnlitMaterial("Sparkle", Accent);
        r.shadowCastingMode = ShadowCastingMode.Off;
        go.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
        go.SetActive(false);
        return go.transform;
    }

    static void AddCleanable(Transform root, StageData data, DirtKind kind, int points, Transform visual, Transform sparkle)
    {
        var c = root.gameObject.AddComponent<Cleanable>();
        var so = new SerializedObject(c);
        so.FindProperty("data").objectReferenceValue = data;
        so.FindProperty("kind").enumValueIndex = (int)kind;
        so.FindProperty("points").intValue = points;
        so.FindProperty("visual").objectReferenceValue = visual;
        so.FindProperty("sparkle").objectReferenceValue = sparkle;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// 얼룩 모양 텍스처를 코드로 그린다: 울퉁불퉁한 가장자리 + 얼룩덜룩한 안쪽
    /// + 가장자리가 진한 링(커피 얼룩처럼) + 튄 방울 2개. 흰색이고 색은 머티리얼에서 입힌다.
    /// </summary>
    static Texture2D GetOrCreateStainTexture()
    {
        string folder = Root + "/Textures";
        string path = folder + "/Stain_Blob.png";
        var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing != null) return existing;
        EnsureFolder(folder);

        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var droplets = new[] { (new Vector2(0.72f, 0.38f), 0.09f), (new Vector2(-0.55f, -0.66f), 0.06f) };
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            var p = new Vector2((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f);
            float d = p.magnitude;
            float ang = Mathf.Atan2(p.y, p.x);

            float radius = 0.6f + 0.07f * Mathf.Sin(ang * 3f + 1.3f) + 0.04f * Mathf.Sin(ang * 5f + 0.4f)
                         + 0.08f * (Mathf.PerlinNoise(Mathf.Cos(ang) * 1.5f + 3f, Mathf.Sin(ang) * 1.5f + 7f) - 0.5f);
            float body = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius - 0.05f, radius, d));
            float mottled = 0.6f + 0.3f * Mathf.PerlinNoise(p.x * 3f + 10f, p.y * 3f + 10f);
            float ring = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius - 0.16f, radius - 0.03f, d)) * 0.35f;
            float a = body * Mathf.Clamp01(mottled + ring);

            foreach (var (c, r) in droplets)
            {
                float dd = (p - c).magnitude;
                a = Mathf.Max(a, (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(r - 0.03f, r, dd))) * 0.85f);
            }
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);

        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>URP Lit 반투명 머티리얼 (얼룩용)</summary>
    static Material GetStainMaterial(string name, string hex, Texture2D tex)
    {
        string path = $"{MaterialFolder}/Stain_{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        var color = HexColor(hex);
        color.a = 0.85f;
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", 0.2f);

        // 반투명 설정 (머티리얼 인스펙터의 Surface Type = Transparent 와 같다)
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        // URP 기본값인 'Preserve Specular'가 켜져 있으면 투명한 부분에도 하이라이트가 남아 네모가 보인다.
        mat.SetFloat("_BlendModePreserveSpecular", 0f);
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.DisableKeyword("_ALPHAMODULATE_ON");
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetShaderPassEnabled("DepthOnly", false);
        mat.SetShaderPassEnabled("ShadowCaster", false);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material GetUnlitMaterial(string name, string hex)
    {
        string path = $"{MaterialFolder}/Unlit_{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", HexColor(hex));
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ---- 도우미 --------------------------------------------------------------

    static Transform Group(string name, Transform parent, Vector3 localPos)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        t.localPosition = localPos;
        return t;
    }

    static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 scale, string hex,
                          PrimitiveType shape = PrimitiveType.Cube, bool collider = true)
    {
        var go = GameObject.CreatePrimitive(shape);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = GetMaterial(hex);

        var col = go.GetComponent<Collider>();
        if (!collider) Object.DestroyImmediate(col);
        else if (shape == PrimitiveType.Cylinder)
        {
            // 기본 캡슐 콜라이더는 납작한 원기둥에서 튀어나오므로 박스로 바꾼다.
            Object.DestroyImmediate(col);
            go.AddComponent<BoxCollider>();
        }
        go.isStatic = parent != null && parent.GetComponentInParent<Camera>() == null;
        return go;
    }

    static Material GetMaterial(string hex)
    {
        if (matCache.TryGetValue(hex, out var cached)) return cached;

        string path = $"{MaterialFolder}/Graybox_{hex.TrimStart('#')}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(PaletteShader());
            AssetDatabase.CreateAsset(mat, path);
        }
        // 예전 Lit 머티리얼이 남아 있으면 팔레트 셰이더로 바꾼다
        if (mat.shader != PaletteShader()) mat.shader = PaletteShader();
        var color = HexColor(hex);
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_TextureInfluence", 0f);
        EditorUtility.SetDirty(mat);

        matCache[hex] = mat;
        return mat;
    }

    /// <summary>팔레트 틴트 + 플랫 셰이딩 셰이더. 없으면(컴파일 실패 등) URP Lit로 대신한다</summary>
    static Shader PaletteShader() => Shader.Find("Cat/PaletteFlat") ?? Shader.Find("Universal Render Pipeline/Lit");

    // ---- 모델 교체 표시 (5일차) -------------------------------------------------

    static void MarkModelSwaps(Transform furniture, Transform items)
    {
        // 가구: 키 = Models 폴더의 파일 이름
        (string name, string key, string hex)[] furnitureSwaps =
        {
            ("Sofa", "Sofa", Mint), ("SideTable", "SideTable", Wood), ("CoffeeTable", "CoffeeTable", Wood),
            ("TVStand", "TVStand", Sand), ("TV", "TV", Plum), ("Bookshelf", "Bookshelf", Sand),
            ("Plant", "Plant", Mint), ("CatBed", "CatBed", Pink),
        };
        foreach (var (name, key, hex) in furnitureSwaps) AddSwap(furniture.Find(name), key, hex);

        // 물건: 판정(콜라이더·피벗)은 회색 상자 그대로, 겉모습만 바뀐다
        foreach (Transform item in items)
        {
            string key = item.name; // Remote, Cushion, FlowerCushion, Mug, Book1~4, Yarn, ToyMouse, SnackCan
            var r = item.GetComponentInChildren<MeshRenderer>();
            string hex = r != null ? "#" + ColorUtility.ToHtmlStringRGB(r.sharedMaterial.GetColor("_BaseColor")) : Greige;
            AddSwap(item, key, hex);
        }
        // 배송 상자(덮개 애니메이션)와 고양이(코드로 움직이는 파츠)는 회색 상자 파츠를 유지한다
    }

    static bool HasBuiltModel(Transform t)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true))
            if (c.name.EndsWith("_Model")) return true;
        return false;
    }

    static void AddSwap(Transform t, string key, string hex)
    {
        if (t == null || HasBuiltModel(t)) return; // 빌더가 이미 AI 모델로 만든 가구·물건
        var swap = t.gameObject.AddComponent<ModelSwap>();
        swap.modelKey = key;
        swap.paletteColor = HexColor(hex);
    }

    static StageData GetOrCreateStageData()
    {
        var data = AssetDatabase.LoadAssetAtPath<StageData>(StageDataPath);
        if (data != null) return data;
        data = ScriptableObject.CreateInstance<StageData>();
        AssetDatabase.CreateAsset(data, StageDataPath);
        return data;
    }

    static void SetRefs(Object target, params (string field, Object value)[] refs)
    {
        var so = new SerializedObject(target);
        foreach (var (field, value) in refs) so.FindProperty(field).objectReferenceValue = value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    static void AddSceneToBuildSettings(string path)
    {
        // 타이틀 씬이 있으면 Title(0) → LivingRoom(1) 순서로 맞춘다
        if (File.Exists(TitleBuilder.TitleScenePath)) { TitleBuilder.SetBuildScenes(); return; }
        var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (scenes.Exists(s => s.path == path)) return;
        scenes.Insert(0, new EditorBuildSettingsScene(path, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static Color HexColor(string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out var c);
        return c;
    }
}
