using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 가구 배치 (AI 모델 또는 회색 상자).
/// 모델은 가장 긴 변이 1m로 정규화되어 오므로, 실제 크기(폭 또는 높이)를 정해 균일 비율로 키운다.
/// 모델이든 회색 상자든 '앞 = 로컬 +Z, 피벗 = 바닥 중앙'으로 맞춘 뒤 벽에 붙이고,
/// 콜라이더에 레이를 쏴서 윗면 높이·선반 칸을 잰다. 그 값으로 슬롯·먼지·물건 시작 위치를 정한다
/// (= 모델을 바꾸거나 회색 상자로 돌아가도 게임 기준점이 따라온다).
///
/// 배치 (레퍼런스: 창가 쪽을 바라보는 긴 거실)
///   뒷벽(+Z) = 발코니 큰 창 / 왼쪽 벽 = 소파(방 쪽 +X를 봄) / 오른쪽 벽 = TV 장(−X를 봄)
///   창가 오른쪽 구석 = 사다리 책장 / 가운데 = 타원 탁자(긴 쪽이 Z)
/// </summary>
public static partial class GrayboxBuilder
{
    // 모델 파일 위치. 다른 모델로 바꾸려면 여기 경로만 바꾸면 된다
    static readonly Dictionary<string, string> ModelPaths = new()
    {
        ["Sofa"] = "Assets/TripoModels/white_sofa_3d_model/white_sofa_3d_model.fbx",
        ["CoffeeTable"] = Tripo("wooden_coffee_table"), // 12-19 교체 (예전: oval_coffee_table)
        ["TVStand"] = "Assets/TripoModels/wooden_cabinet_3d_model/wooden_cabinet_3d_model.fbx",
        ["Bookshelf"] = "Assets/TripoModels/wooden_shelf_3d_model/wooden_shelf_3d_model.fbx",
        ["Cushion"] = "Assets/TripoModels/pink_heart_pillow_3d_model/pink_heart_pillow_3d_model.fbx",
        ["TV"] = Tripo("television"),
        ["Plant"] = Tripo("potted_plant"),
        ["Stool"] = Tripo("wooden_stool"),          // 협탁과 창가 원탁 둘 다
        ["Chair"] = Tripo("wooden_chair"),
        ["FloorLamp"] = Tripo("floor_lamp"),
        ["HangingPlant"] = Tripo("hanging_plant"),
        ["FlowerCushion"] = Tripo("flower_cushion"),
        ["Remote"] = Tripo("remote_control"),
        ["Mug"] = Tripo("ceramic_mug"),
        ["Yarn"] = Tripo("pink_yarn_ball"),
        ["ToyMouse"] = Tripo("gray_mouse"),
        ["Duster"] = Tripo("pink_flower_wand"),     // 손에 든 먼지떨이
        ["Sponge"] = Tripo("soap_bar"),             // 손에 든 스펀지 (노랑 몸통 + 초록 수세미면)
        ["Book"] = Tripo("light_blue_book"),        // 누운 책 (책등 +X). tripo_part_1 = 겉표지 → 권마다 색을 바꾼다
        ["SnackCan"] = Tripo("fish_canned_food"),   // 납작한 생선 통조림 (지름 10cm)
        ["CatBed"] = Tripo("pink_pet_bed"),         // 둥근 방석 (지름 0.7m, 테두리가 높음)
    };

    static string Tripo(string name) => $"Assets/TripoModels/{name}_3d_model/{name}_3d_model.fbx";

    /// <summary>크기를 맞출 기준 축: 폭(모델 X), 높이(Y), 깊이(Z), 가장 긴 변</summary>
    enum SizeBy { Width, Height, Depth, Max }

    static bool HasModel(string key) => ModelPaths.TryGetValue(key, out var p) && AssetDatabase.LoadAssetAtPath<GameObject>(p) != null;

    // 가구 자리 (방 중심이 원점)
    const float SofaZ = -0.1f, TableX = 0.1f, TableZ = -0.1f, StandZ = -0.1f, ShelfZ = RoomZ * 0.5f - 0.5f; // 뒷벽(창 벽)에서 0.5m

    /// <summary>가구 표면에서 잰 게임 기준점 (BuildFurniture가 채운다)</summary>
    sealed class Anchors
    {
        public Vector3 cushionSlot, flowerSlot;
        public float cushionSlotYaw;
        public Vector3 sofaDust;
        public float tableTopY = 0.4f;
        public float standTopY = 0.5f;
        public Vector3 mugStart, standDust;
        public float bookY = 1f, bookX = 2f;
        public float sideTopY = 0.55f;      // 협탁 윗면
        public Vector3 roundTableTop = new(-1.2f, 0.5f, 2.15f); // 창가 원탁 윗면 가운데 (머그 자리)
        public Vector3 shelfBottomDust, shelfTopDust;
        public float catBedY = 0f;          // 방석 안쪽 쿠션 윗면 높이 (고양이를 그만큼 올려 앉힘)
    }

    static Anchors anchors = new();

    // ---- 가구 ------------------------------------------------------------------

    /// <summary>소파: 왼쪽 벽에 붙여 방 쪽(+X)을 본다. 좌석·등받이 위치를 재서 쿠션 자리와 먼지를 맞춘다</summary>
    static void BuildSofa(Transform parent)
    {
        var sofa = PlaceModel("Sofa", parent, "Sofa", 1.9f, SizeBy.Width) ?? SofaGraybox(parent);
        var b = AgainstWall(sofa, 90f, -1, SofaZ);
        float front = b.max.x;

        // 좌석 높이: 앞에서 25cm 들어간 곳 / 등받이 앞면: 좌석 위 15cm에서 벽 쪽으로
        float seatY = CastDown(sofa, new Vector3(front - 0.25f, 0f, SofaZ), 0.45f);
        float backX = CastAlong(sofa, new Vector3(front + 0.1f, seatY + 0.15f, SofaZ), Vector3.left, b.min.x + 0.2f).x;

        // 쿠션 자리: 창가 쪽 끝 (레퍼런스처럼), 하트 앞면이 방 쪽을 보게
        var cushionSize = ItemModelSize("Cushion", CushionWidth, new Vector3(0.4f, 0.38f, 0.12f));
        float cz = SofaZ + 0.45f;
        float cy = CastDown(sofa, new Vector3(backX + 0.2f, 0f, cz), seatY);
        anchors.cushionSlot = new Vector3(backX + cushionSize.z * 0.5f + 0.01f, cy, cz);
        anchors.cushionSlotYaw = 90f;

        // 꽃 방석 자리: 반대쪽 끝(앞쪽), 하트 쿠션처럼 등받이에 세워 기댄다 (같은 yaw)
        var flowerSize = FlowerCushionSize();
        float fz = SofaZ - 0.45f;
        float fy = CastDown(sofa, new Vector3(backX + 0.2f, 0f, fz), seatY);
        anchors.flowerSlot = new Vector3(backX + flowerSize.z * 0.5f + 0.01f, fy, fz);

        // 먼지는 두 쿠션 사이 좌석 가운데
        float dz = SofaZ, dx = (front + backX) * 0.5f;
        anchors.sofaDust = new Vector3(dx, CastDown(sofa, new Vector3(dx, 0f, dz), seatY), dz);
    }

    static void BuildCoffeeTable(Transform parent)
    {
        var table = PlaceModel("CoffeeTable", parent, "CoffeeTable", 1.1f, SizeBy.Width) ?? TableGraybox(parent);
        table.SetPositionAndRotation(new Vector3(TableX, 0f, TableZ), Quaternion.Euler(0f, 90f, 0f)); // 긴 쪽이 방 깊이 방향
        anchors.tableTopY = CastDown(table, new Vector3(TableX, 0f, TableZ + 0.25f), 0.4f);
    }

    /// <summary>TV 장: 오른쪽 벽에 붙여 방 쪽(−X)을 본다. TV(회색 상자)는 윗면 벽 쪽에 올린다</summary>
    static void BuildTVStand(Transform parent)
    {
        var stand = PlaceModel("TVStand", parent, "TVStand", 1.6f, SizeBy.Width) ?? StandGraybox(parent);
        var b = AgainstWall(stand, -90f, +1, StandZ);

        float top = CastDown(stand, new Vector3(b.center.x, 0f, StandZ), 0.5f);
        anchors.standTopY = top;
        float frontX = b.min.x + 0.1f;
        anchors.mugStart = new Vector3(frontX, CastDown(stand, new Vector3(frontX, 0f, StandZ - 0.5f), top), StandZ - 0.5f);
        anchors.standDust = new Vector3(frontX, CastDown(stand, new Vector3(frontX, 0f, StandZ + 0.35f), top), StandZ + 0.35f);

        // TV: 화면이 −X를 본다. 모델이 있으면 모델을 TV 장 윗면 벽 쪽에
        var tvModel = PlaceModel("TV", parent, "TV", 1.15f, SizeBy.Width);
        if (tvModel != null)
        {
            AgainstWall(tvModel, -90f, +1, StandZ);
            tvModel.position += Vector3.up * top;
        }
        else
        {
            const float tvH = 0.65f;
            var tv = Group("TV", parent, new Vector3(b.max.x - 0.08f, top + 0.005f, StandZ));
            Box("Screen", tv, new Vector3(0f, tvH * 0.5f + 0.06f, 0f), new Vector3(0.04f, tvH, 1.15f), Plum);
            Box("Foot", tv, new Vector3(0f, 0.03f, 0f), new Vector3(0.12f, 0.06f, 0.3f), Plum);
        }
    }

    /// <summary>
    /// 사다리 책장: 오른쪽 벽 창가 구석, 방 쪽(−X)을 본다.
    /// 위에서 아래로 레이를 여러 줄 쏴서 선반 판(윗면)을 찾고, 책 3권이 들어갈 칸을 고른다.
    /// </summary>
    static void BuildBookshelf(Transform parent)
    {
        var shelf = PlaceModel("Bookshelf", parent, "Bookshelf", 1.7f, SizeBy.Height) ?? ShelfGraybox(parent);
        var b = AgainstWall(shelf, -90f, +1, ShelfZ);

        var boards = FindBoards(shelf, b, ShelfZ);
        if (boards.Count == 0)
        {
            Debug.LogWarning("[GrayboxBuilder] 책장에서 선반 판을 찾지 못했습니다");
            boards.Add(new Board { y = 1f, xMin = b.min.x, xMax = b.max.x });
        }

        // 책 칸: 위 칸까지 36cm 이상 비어 있고 깊이 20cm 이상인 판 중 가슴 높이(0.95m)에 가장 가까운 것
        Board book = boards[0];
        float best = float.MaxValue;
        for (int i = 0; i < boards.Count; i++)
        {
            float clearance = i + 1 < boards.Count ? boards[i + 1].y - boards[i].y : b.max.y - boards[i].y;
            if (clearance < 0.36f || boards[i].Depth < 0.2f) continue;
            float score = Mathf.Abs(boards[i].y - 0.95f);
            if (score < best) { best = score; book = boards[i]; }
        }
        anchors.bookY = book.y;
        anchors.bookX = Mathf.Clamp(book.Mid, book.xMin + 0.1f, book.xMax - 0.1f); // 책 깊이 0.18m가 판 안에

        var low = boards[0];
        var high = boards[boards.Count - 1];
        anchors.shelfBottomDust = new Vector3(low.Mid, low.y, ShelfZ - 0.2f);
        anchors.shelfTopDust = new Vector3(high.Mid, high.y, ShelfZ + 0.2f);
    }

    /// <summary>
    /// 피벗을 yaw로 돌리고 옆벽(side −1 왼쪽, +1 오른쪽)에 뒷면이 2cm 떨어지게 붙인다. 배치 후 범위를 돌려준다.
    /// </summary>
    static Bounds AgainstWall(Transform t, float yaw, int side, float z)
    {
        t.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, yaw, 0f));
        var b = ModelBounds(t);
        float halfDepth = b.size.x * 0.5f;
        float x = side * (RoomX * 0.5f - 0.02f - halfDepth) - (b.center.x - t.position.x);
        t.position = new Vector3(x, 0f, z - (b.center.z - t.position.z));
        return ModelBounds(t);
    }

    // ---- 회색 상자 (모델이 없을 때). 모두 앞 = +Z, 피벗 = 바닥 중앙 --------------------

    static Transform SofaGraybox(Transform parent)
    {
        var sofa = Group("Sofa", parent, Vector3.zero);
        Box("Seat", sofa, new Vector3(0f, 0.22f, 0f), new Vector3(2.0f, 0.44f, 0.85f), Cream);
        Box("Back", sofa, new Vector3(0f, 0.65f, -0.35f), new Vector3(2.0f, 0.5f, 0.15f), Cream);
        Box("Arm_L", sofa, new Vector3(-0.92f, 0.55f, 0f), new Vector3(0.16f, 0.25f, 0.85f), Cream);
        Box("Arm_R", sofa, new Vector3(0.92f, 0.55f, 0f), new Vector3(0.16f, 0.25f, 0.85f), Cream);
        return sofa;
    }

    static Transform TableGraybox(Transform parent)
    {
        var table = Group("CoffeeTable", parent, Vector3.zero);
        Box("Top", table, new Vector3(0f, 0.42f, 0f), new Vector3(1.1f, 0.04f, 0.55f), Cream);
        foreach (var (x, z) in new[] { (-0.45f, -0.18f), (0.45f, -0.18f), (-0.45f, 0.18f), (0.45f, 0.18f) })
            Box("Leg", table, new Vector3(x, 0.2f, z), new Vector3(0.04f, 0.4f, 0.04f), Sand);
        return table;
    }

    static Transform StandGraybox(Transform parent)
    {
        var stand = Group("TVStand", parent, Vector3.zero);
        Box("Body", stand, new Vector3(0f, 0.22f, 0f), new Vector3(1.6f, 0.42f, 0.45f), Sand);
        return stand;
    }

    static Transform ShelfGraybox(Transform parent)
    {
        var shelf = Group("Bookshelf", parent, Vector3.zero);
        const float depth = 0.35f, width = 0.8f, height = 1.7f;
        Box("BackPanel", shelf, new Vector3(0f, height * 0.5f, -depth * 0.5f + 0.02f), new Vector3(width, height, 0.04f), Sand);
        Box("Side_A", shelf, new Vector3(-width * 0.5f + 0.02f, height * 0.5f, 0f), new Vector3(0.04f, height, depth), Sand);
        Box("Side_B", shelf, new Vector3(width * 0.5f - 0.02f, height * 0.5f, 0f), new Vector3(0.04f, height, depth), Sand);
        foreach (float y in new[] { 0.17f, 0.57f, 1.0f, 1.42f })
            Box("Shelf", shelf, new Vector3(0f, y - 0.02f, 0f), new Vector3(width, 0.04f, depth), Sand);
        return shelf;
    }

    // ---- 물건 모델 ------------------------------------------------------------

    const float CushionWidth = 0.5f;          // 하트 쿠션 폭 (0.42 → 0.5)
    const float FlowerCushionWidth = 0.42f;   // 꽃 방석 지름 (소파에 세워 기댈 크기)
    // 꽃 방석 모델은 바닥에 누운 모양(+Y가 윗면) → X +90°로 세워 윗면이 앞(+Z)을 보게
    static readonly Vector3 FlowerCushionRotation = new(90f, 0f, 0f);

    /// <summary>세운 꽃 방석의 크기 (모델이 없으면 회색 상자 크기)</summary>
    static Vector3 FlowerCushionSize()
    {
        var flat = ItemModelSize("FlowerCushion", FlowerCushionWidth, new Vector3(0.42f, 0.1f, 0.42f));
        return new Vector3(flat.x, flat.z, flat.y); // 세우면 깊이 ↔ 높이
    }

    /// <summary>
    /// 물건(Grabbable) 안에 모델을 넣고 범위에 맞는 BoxCollider를 단다. 모델이 없으면 null.
    /// rotation: 모델을 눕히거나 돌리는 보정 (예: 서 있는 리모컨을 눕힘)
    /// </summary>
    static Vector3? AttachItemModel(Transform item, string key, float size, SizeBy by = SizeBy.Width, Vector3 rotation = default)
    {
        var pivot = PlaceModel(key, item, "Model", size, by, meshCollider: false, modelRotation: rotation);
        if (pivot == null) return null;
        pivot.localPosition = Vector3.zero;
        pivot.localRotation = Quaternion.identity;
        foreach (var t in pivot.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;

        // 들기·스냅 판정은 단순한 상자로 (오목한 메시는 Rigidbody에 못 쓴다)
        var local = LocalBounds(item, pivot);
        var col = item.gameObject.AddComponent<BoxCollider>();
        col.center = local.center;
        col.size = local.size;
        return local.size;
    }

    /// <summary>손에 든 도구 모델: 콜라이더 없음, 정적 아님. 도구 그룹 원점에 둔다</summary>
    /// gripAtLowest: 모델에서 가장 낮은 점(먼지떨이 손잡이 끝)을 도구 그룹의 원점에 맞춘다.
    /// 그러면 ToolController가 그룹을 돌릴 때 손잡이 끝을 축으로 흔들린다.
    static bool AttachToolModel(Transform tool, string key, float size, SizeBy by, Vector3 rotation, Vector3 offset, bool gripAtLowest = false)
    {
        var pivot = PlaceModel(key, tool, "Model", size, by, meshCollider: false, modelRotation: rotation);
        if (pivot == null) return false;
        pivot.localPosition = offset;
        pivot.localRotation = Quaternion.identity;
        if (gripAtLowest)
        {
            // 그룹 좌표계에서 가장 낮은 정점을 찾는다
            Vector3 lowest = Vector3.zero; float minY = float.MaxValue;
            foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                foreach (var v in mf.sharedMesh.vertices)
                {
                    Vector3 p = tool.InverseTransformPoint(mf.transform.TransformPoint(v));
                    if (p.y < minY) { minY = p.y; lowest = p; }
                }
            }
            if (minY < float.MaxValue) pivot.localPosition += offset - lowest;
        }
        foreach (var t in pivot.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        // 손에 든 도구는 늘 눈앞에 있어서 원래 텍스처 색(노란 스펀지, 분홍 깃털)을 살린다
        ApplyTextureLit(pivot, "Tool_" + key);
        return true;
    }

    /// <summary>
    /// 렌더러 재질을 URP Lit + 원래 텍스처로 바꾼다 (Materials/Models/{prefix}_{n}.mat).
    /// 팔레트 셰이더는 맞춤을 끄면 텍스처의 명암만 쓰므로, 원래 색이 중요한 것(도구, 고양이)에 쓴다.
    /// </summary>
    static void ApplyTextureLit(Transform root, string prefix)
    {
        int n = 0;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
            {
                var src = mats[i];
                Texture tex = null;
                if (src != null) tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
                string path = $"{Root}/Materials/Models/{prefix}_{n++}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                    AssetDatabase.CreateAsset(mat, path);
                }
                mat.SetTexture("_BaseMap", tex);
                mat.SetColor("_BaseColor", Color.white);
                mat.SetFloat("_Smoothness", 0.15f);
                mat.SetFloat("_Metallic", 0f);
                EditorUtility.SetDirty(mat);
                mats[i] = mat;
            }
            r.sharedMaterials = mats;
        }
    }

    // ---- 고양이 모델 (파츠 분리, 리깅 없음) ----------------------------------------
    // Tripo 파츠 번호: 0·5 눈, 1 몸통, 2·8 귀, 3 꼬리, 4·9 뒷발, 6 코, 7 머리, 10·11 앞발.
    // 번호 대신 위치로 판별해서, 다시 뽑은 모델이라도 파츠 구성이 같으면 동작한다.

    const string CatModelPath = "Assets/TripoModels/orange_cat_3d_model/orange_cat_3d_model.fbx";
    const float CatLength = 0.5f; // 코끝~꼬리 끝 (m)

    /// <summary>
    /// 고양이 모델을 크기에 맞춰 놓고, CatAnimator가 돌릴 관절(몸통·목·귀 뿌리·꼬리 뿌리·다리 위·눈 중심)을 만든 뒤
    /// 각 파츠를 관절 아래로 옮긴다. 모델이 없으면 false (회색 상자 고양이를 쓴다).
    /// </summary>
    static bool BuildCatModel(Transform model, out Transform body, out Transform head, out Transform earL, out Transform earR,
                              out Transform tailPivot, Transform[] legs, Transform[] eyes)
    {
        body = head = earL = earR = tailPivot = null;
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(CatModelPath);
        if (asset == null) return false;

        // 고양이 루트를 잠시 정면으로 돌려 놓고 측정한다 (월드 AABB가 정확하도록)
        var root = model.parent;
        var savedRot = root.rotation;
        root.rotation = Quaternion.identity;

        var inst = (GameObject)Object.Instantiate(asset, model, false);
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        var all = ModelBounds(inst.transform);
        inst.transform.localScale *= CatLength / Mathf.Max(all.size.z, 1e-4f);
        all = ModelBounds(inst.transform);
        inst.transform.position -= new Vector3(all.center.x - model.position.x, all.min.y - model.position.y, all.center.z - model.position.z);
        all = ModelBounds(inst.transform);

        // 파츠를 위치로 분류
        var parts = new List<(Transform t, Bounds b)>();
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true)) parts.Add((r.transform, r.bounds));
        if (parts.Count < 8) { Object.DestroyImmediate(inst); root.rotation = savedRot; return false; }

        float vol(Bounds b) => b.size.x * b.size.y * b.size.z;
        parts.Sort((a, b) => vol(b.b).CompareTo(vol(a.b)));
        var bodyPart = parts[0];                 // 가장 큰 것 = 몸통
        var headPart = parts[1];                 // 두 번째 = 머리
        var rest = parts.GetRange(2, parts.Count - 2);

        Transform Joint(string name, Transform parent, Vector3 worldPos)
        {
            var j = Group(name, parent, Vector3.zero);
            j.position = worldPos;
            return j;
        }
        void Move(Transform part, Transform joint) => part.SetParent(joint, true);

        var hb = headPart.b;
        body = Joint("Body", model, bodyPart.b.center);
        Move(bodyPart.t, body);
        // 목: 머리 아래쪽 뒤 (여기를 축으로 끄덕인다)
        head = Joint("Head", body, new Vector3(hb.center.x, hb.min.y + hb.size.y * 0.25f, hb.center.z - hb.size.z * 0.2f));
        Move(headPart.t, head);

        var legList = new List<(Transform t, Bounds b)>();
        var eyeList = new List<(Transform t, Bounds b)>();
        foreach (var p in rest)
        {
            var b = p.b;
            bool onHead = hb.Contains(b.center) || (b.center.y > hb.min.y && b.center.z > bodyPart.b.center.z && b.min.y > all.min.y + 0.05f);
            if (b.max.y < all.min.y + all.size.y * 0.25f) legList.Add(p);                  // 바닥 근처 = 발
            else if (b.center.z < bodyPart.b.center.z - bodyPart.b.extents.z * 0.4f) // 뒤쪽 = 꼬리
            {
                tailPivot = Joint("TailPivot", body, new Vector3(b.center.x, b.min.y + b.size.y * 0.08f, b.max.z - b.size.z * 0.3f));
                Move(p.t, tailPivot);
            }
            else if (b.min.y > hb.center.y)                                           // 머리 위 = 귀
            {
                bool left = b.center.x < hb.center.x;
                var ear = Joint(left ? "Ear_L" : "Ear_R", head, new Vector3(b.center.x, b.min.y + b.size.y * 0.15f, b.center.z));
                Move(p.t, ear);
                if (left) earL = ear; else earR = ear;
            }
            else if (onHead && Mathf.Abs(b.center.x - hb.center.x) > 0.01f)                // 얼굴 좌우 = 눈
                eyeList.Add(p);
            else Move(p.t, head);                                                           // 코 등
        }

        // 눈: 가운데를 축으로 위아래로 납작해지게(감기) 관절을 눈 중심에
        eyeList.Sort((a, b) => a.b.center.x.CompareTo(b.b.center.x));
        for (int i = 0; i < eyes.Length && i < eyeList.Count; i++)
        {
            eyes[i] = Joint(i == 0 ? "Eye_L" : "Eye_R", head, eyeList[i].b.center);
            Move(eyeList[i].t, eyes[i]);
        }

        // 다리: 발 윗면을 축으로 흔든다. 순서 앞왼, 앞오, 뒤왼, 뒤오
        float midZ = bodyPart.b.center.z;
        foreach (var p in legList)
        {
            bool front = p.b.center.z > midZ, left = p.b.center.x < bodyPart.b.center.x; // 월드 0이 아니라 몸통 중심 기준
            int i = front ? (left ? 0 : 1) : (left ? 2 : 3);
            if (i >= legs.Length || legs[i] != null) continue;
            legs[i] = Joint($"Leg_{i}", body, new Vector3(p.b.center.x, p.b.max.y, p.b.center.z));
            Move(p.t, legs[i]);
        }

        Object.DestroyImmediate(inst); // 빈 원본 루트
        ApplyTextureLit(model, "Cat");
        // 노을빛 방의 어두운 쪽에서도 주황 털이 갈색으로 죽지 않게, 텍스처 색으로 아주 약하게 스스로 빛나게 한다
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            foreach (var m in r.sharedMaterials)
            {
                m.EnableKeyword("_EMISSION");
                m.SetTexture("_EmissionMap", m.GetTexture("_BaseMap"));
                m.SetColor("_EmissionColor", new Color(0.22f, 0.2f, 0.18f));
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                EditorUtility.SetDirty(m);
            }
        foreach (var r in model.GetComponentsInChildren<Renderer>(true)) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

        root.rotation = savedRot;
        bool ok = earL != null && earR != null && tailPivot != null && eyes[0] != null && eyes[1] != null;
        for (int i = 0; i < legs.Length; i++) ok &= legs[i] != null;
        if (!ok) Debug.LogWarning("고양이 모델 파츠를 다 찾지 못했어요 (귀·꼬리·눈·다리). 없는 파츠는 회색 상자 관절이 비어 있을 수 있어요.");
        return ok;
    }

    /// <summary>장식·가구 모델을 바닥 위치에 놓는다 (콜라이더는 선택). 모델이 없으면 null</summary>
    static Transform PlaceProp(string key, Transform parent, string name, Vector3 pos, float yaw, float size, SizeBy by, bool collider = true)
    {
        var t = PlaceModel(key, parent, name, size, by, meshCollider: collider);
        if (t == null) return null;
        t.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        return t;
    }

    /// <summary>슬롯 표시 크기를 미리 알기 위한 계산 (모델 폭 기준 균일 비율)</summary>
    static Vector3 ItemModelSize(string key, float width, Vector3 fallback)
    {
        if (!ModelPaths.TryGetValue(key, out var path)) return fallback;
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) return fallback;
        var tmp = (GameObject)Object.Instantiate(asset);
        tmp.transform.position = Vector3.zero;
        var b = ModelBounds(tmp.transform);
        Object.DestroyImmediate(tmp);
        return b.size * (width / b.size.x);
    }

    // ---- 공통 도우미 ------------------------------------------------------------

    /// <summary>
    /// 모델을 parent 아래 피벗(name)에 넣는다. 피벗 = 모델 바닥 중앙, 앞 = +Z (Tripo 모델 기본).
    /// size: by 축(폭·높이·깊이·가장 긴 변)이 이 값이 되도록 균일 비율. 모델이 없으면 null.
    /// modelRotation: 크기를 재기 전에 모델에 적용하는 회전 보정 (오일러 각)
    /// </summary>
    static Transform PlaceModel(string key, Transform parent, string name, float size, SizeBy by, bool meshCollider = true, Vector3 modelRotation = default)
    {
        if (!ModelPaths.TryGetValue(key, out var path)) return null;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) return null;
        EnsureReadable(path); // 실행 중 NavMesh를 구울 때 MeshCollider의 메시를 읽어야 한다
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);

        var pivot = Group(name, parent, Vector3.zero);
        pivot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var inst = (GameObject)Object.Instantiate(asset, pivot, false);
        inst.name = key + "_Model";
        if (modelRotation != Vector3.zero) inst.transform.localRotation = Quaternion.Euler(modelRotation) * inst.transform.localRotation;
        foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

        // 모델 공간 범위 → 바닥 중앙을 피벗에 맞추고 크기 비율 계산
        var b = ModelBounds(pivot);
        inst.transform.localPosition -= new Vector3(b.center.x, b.min.y, b.center.z);
        float measured = by switch
        {
            SizeBy.Height => b.size.y,
            SizeBy.Depth => b.size.z,
            SizeBy.Max => Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)),
            _ => b.size.x,
        };
        pivot.localScale = Vector3.one * (size / Mathf.Max(measured, 1e-4f));

        int index = 0;
        foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                mats[i] = ModelSwapper.CreatePaletteMaterial(key, index++, mats[i], Color.white, snap: true, textureInfluence: 0.6f);
            r.sharedMaterials = mats;
        }

        if (meshCollider)
            foreach (var mf in inst.GetComponentsInChildren<MeshFilter>(true))
                mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;

        foreach (var t in pivot.GetComponentsInChildren<Transform>(true))
            t.gameObject.isStatic = true;
        return pivot;
    }

    static void EnsureReadable(string path)
    {
        if (AssetImporter.GetAtPath(path) is ModelImporter mi && !mi.isReadable)
        {
            mi.isReadable = true;
            mi.SaveAndReimport();
        }
    }

    static Bounds ModelBounds(Transform root)
    {
        var rs = root.GetComponentsInChildren<Renderer>(true);
        var b = rs.Length > 0 ? rs[0].bounds : new Bounds(root.position, Vector3.zero);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>space 기준 로컬 범위 (메시 범위의 8 꼭짓점을 변환)</summary>
    static Bounds LocalBounds(Transform space, Transform root)
    {
        var b = new Bounds();
        bool first = true;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var mb = mf.sharedMesh.bounds;
            var m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                if (first) { b = new Bounds(p, Vector3.zero); first = false; }
                else b.Encapsulate(p);
            }
        }
        return b;
    }

    /// <summary>이 가구의 콜라이더(모델 MeshCollider든 회색 상자 BoxCollider든)에만 레이를 쏜다</summary>
    static bool Cast(Transform furniture, Ray ray, out RaycastHit hit)
    {
        Physics.SyncTransforms();
        hit = default;
        bool found = false;
        foreach (var c in furniture.GetComponentsInChildren<Collider>())
            if (!c.isTrigger && c.Raycast(ray, out var h, 10f) && (!found || h.distance < hit.distance)) { hit = h; found = true; }
        return found;
    }

    /// <summary>(x, z) 위에서 아래로 쏴서 윗면 높이. 못 맞히면 fallback</summary>
    static float CastDown(Transform furniture, Vector3 xz, float fallback)
    {
        return Cast(furniture, new Ray(new Vector3(xz.x, 5f, xz.z), Vector3.down), out var hit) ? hit.point.y : fallback;
    }

    static Vector3 CastAlong(Transform furniture, Vector3 from, Vector3 dir, float fallbackX)
    {
        return Cast(furniture, new Ray(from, dir), out var hit) ? hit.point : new Vector3(fallbackX, from.y, from.z);
    }

    struct Board
    {
        public float y, xMin, xMax;
        public float Depth => xMax - xMin;
        public float Mid => (xMin + xMax) * 0.5f;
    }

    /// <summary>
    /// 책장 선반 판 찾기: 방 깊이(X) 방향으로 3cm 간격의 줄마다 위에서 아래로 쏘고,
    /// 맞은 윗면을 높이 3cm 이내끼리 묶는다. 판 아랫면은 레이와 같은 방향이라 맞지 않으므로
    /// 맞은 점 바로 아래에서 다시 쏘면 다음 판이 나온다.
    /// </summary>
    static List<Board> FindBoards(Transform shelf, Bounds b, float z)
    {
        var hits = new List<Vector2>(); // (x, y)
        for (float x = b.min.x + 0.015f; x < b.max.x; x += 0.03f)
        {
            float y = b.max.y + 0.5f;
            for (int i = 0; i < 12; i++)
            {
                if (!Cast(shelf, new Ray(new Vector3(x, y, z), Vector3.down), out var h)) break;
                if (h.normal.y > 0.8f) hits.Add(new Vector2(x, h.point.y));
                y = h.point.y - 0.003f;
            }
        }

        hits.Sort((a, c) => a.y.CompareTo(c.y));
        var boards = new List<Board>();
        foreach (var p in hits)
        {
            int last = boards.Count - 1;
            if (last >= 0 && p.y - boards[last].y < 0.03f)
            {
                var bd = boards[last];
                bd.y = Mathf.Max(bd.y, p.y);
                bd.xMin = Mathf.Min(bd.xMin, p.x);
                bd.xMax = Mathf.Max(bd.xMax, p.x);
                boards[last] = bd;
            }
            else boards.Add(new Board { y = p.y, xMin = p.x, xMax = p.x });
        }
        // 다리 끝 같은 작은 면은 뺀다
        boards.RemoveAll(bd => bd.Depth < 0.12f);
        return boards;
    }
}
