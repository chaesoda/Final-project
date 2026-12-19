using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

/// <summary>
/// 게임 화면 UI (UI Toolkit). 화면 모양은 UI/HUD.uxml·HUD.uss가 정하고, 여기서는 요소를 이름으로 찾아 값만 넣는다.
/// - 왼쪽 위: 청소 목록 카드 (구역별 진행률 + 정리한 물건 n / 9)
/// - 오른쪽 위: 힌트 버튼(H 키, 무제한) + 메뉴 버튼
/// - 가운데: 조준점과 안내 문구 ("꾹 눌러서 털기" / "스펀지가 필요해요")
/// - 왼쪽 아래: 도구 독 (1 먼지떨이, 2 스펀지)
/// - 말풍선("조금 왼쪽!")은 월드 위치를 따라다니고, 토스트는 위 가운데에 잠깐 뜬다
/// </summary>
public class UIHud : MonoBehaviour
{
    [SerializeField] ToolController tool;
    [SerializeField] GrabController grab;
    [SerializeField] PetInteraction pet;
    [SerializeField] CatBrain cat;
    [SerializeField] CurtainFinale curtain;
    [SerializeField] GameManager game;
    [SerializeField] float hintDuration = 5f;
    [SerializeField] float bubbleDuration = 2f;

    [Header("UI Toolkit")]
    [SerializeField] PanelSettings panelSettings;
    [SerializeField] VisualTreeAsset hudTree;

    class ZoneRow
    {
        public ZoneProgress zone;
        public VisualElement fill;
        public Label percent;
        public bool wasComplete;
    }

    readonly List<ZoneRow> rows = new();
    UIDocument document;
    VisualElement root, zoneList, crosshair, prompt, toast, bubble;
    Label arrangeCount, promptText, toastText, bubbleText;
    readonly VisualElement[] toolSlots = new VisualElement[2];
    float toastUntil;
    InputAction hintAction;

    Vector3 bubbleWorldPos;
    float bubbleUntil;
    Camera cam;
    BoxContainer[] boxes;

    static readonly string[] ToolNames = { "먼지떨이", "스펀지" };
    static readonly Color CrossIdle = Color.white;
    static readonly Color CrossOn = new(0.369f, 0.478f, 0.243f); // green-dark #5E7A3E

    void Awake()
    {
        if (tool == null) tool = FindFirstObjectByType<ToolController>();
        if (grab == null) grab = FindFirstObjectByType<GrabController>();
        if (pet == null) pet = FindFirstObjectByType<PetInteraction>();
        if (cat == null) cat = FindFirstObjectByType<CatBrain>();
        if (curtain == null) curtain = FindFirstObjectByType<CurtainFinale>();
        if (game == null) game = FindFirstObjectByType<GameManager>();
        hintAction = new InputAction("Hint", InputActionType.Button, "<Keyboard>/h");
        document = CreateDocument("HUD Document", panelSettings, hudTree, 0, transform);
        BindElements();
    }

    /// <summary>UIDocument를 자식으로 만든다. 꺼진 상태에서 설정을 넣고 켜야 바로 화면이 생긴다.</summary>
    public static UIDocument CreateDocument(string name, PanelSettings settings, VisualTreeAsset tree, float sortingOrder, Transform parent)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var doc = go.AddComponent<UIDocument>();
        doc.panelSettings = settings;
        doc.visualTreeAsset = tree;
        doc.sortingOrder = sortingOrder;
        go.SetActive(true);
        return doc;
    }

    void BindElements()
    {
        root = document.rootVisualElement;
        zoneList = root.Q("zone-list");
        arrangeCount = root.Q<Label>("arrange-count");
        crosshair = root.Q("crosshair");
        prompt = root.Q("prompt");
        promptText = root.Q<Label>("prompt-text");
        toast = root.Q("toast");
        toastText = root.Q<Label>("toast-text");
        bubble = root.Q("bubble");
        bubbleText = root.Q<Label>("bubble-text");
        for (int i = 0; i < toolSlots.Length; i++) toolSlots[i] = root.Q($"tool-slot-{i}");

        var hintButton = root.Q<Button>("hint-button");
        var menuButton = root.Q<Button>("menu-button");
        hintButton.clicked += UseHint;
        menuButton.clicked += OpenMenu;
        TrackPointer(hintButton);
        TrackPointer(menuButton);

        bubble.style.display = DisplayStyle.None;
        toast.style.opacity = 0f;
        toast.style.display = DisplayStyle.None;
        UIDash.FillAll(root);
    }

    /// <summary>버튼 위에 마우스가 있는 동안은 클릭해도 커서를 잠그지 않게 한다</summary>
    bool introShown;

    public static void TrackPointer(VisualElement button)
    {
        button.RegisterCallback<PointerEnterEvent>(_ => PlayerController.PointerOverUI = true);
        button.RegisterCallback<PointerLeaveEvent>(_ => PlayerController.PointerOverUI = false);
        if (button is Button b) b.clicked += Sfx.Click; // UI 버튼 클릭 소리
    }

    void OnEnable()
    {
        hintAction.Enable();
        if (grab != null) grab.Hint += ShowBubble;
        if (cat != null) cat.PrankStarted += OnPrankStarted;
    }

    void OnDisable()
    {
        hintAction.Disable();
        if (grab != null) grab.Hint -= ShowBubble;
        if (cat != null) cat.PrankStarted -= OnPrankStarted;
    }

    void OnPrankStarted(PrankAction prank) => ShowToast($"고양이가 {prank.Label}!");

    void OnDestroy() => hintAction.Dispose();

    void Start()
    {
        cam = Camera.main;
        boxes = FindObjectsByType<BoxContainer>(FindObjectsSortMode.None);
        foreach (var b in boxes) b.Packed += () => ShowToast("배송 상자 포장 완료!");
        // 구역과 슬롯은 각자 OnEnable에서 등록되므로 Start에서 모은다.
        BuildZoneRows();
    }

    void Update()
    {
        // 에디터에서 Play 중 UXML/USS를 고치면 화면이 새로 만들어진다 → 요소를 다시 찾는다
        if (document.rootVisualElement != root || crosshair == null || crosshair.panel == null) { BindElements(); BuildZoneRows(); }
        if (!PlayerController.InputBlocked && hintAction.WasPressedThisFrame()) UseHint();
        UpdateProgress();
        UpdateCrosshair();
        UpdateToolSlots();
        if (!introShown) { introShown = true; ShowToast("WASD 이동 · 좌클릭 유지 청소 · E 집기 · 1/2 도구 · H 힌트", 6f); } // 시작 조작 안내
        UpdateToast();
        UpdateBubble();
    }

    /// <summary>클리어 화면이 뜨면 HUD를 숨기고, 닫히면 다시 보인다</summary>
    public void SetVisible(bool visible)
    {
        root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (visible) root.style.opacity = 1f;
    }

    /// <summary>HUD 전체 투명도 (커튼 열기 연출에서 서서히 숨길 때)</summary>
    public void SetOpacity(float alpha) => root.style.opacity = Mathf.Clamp01(alpha);

    void OpenMenu()
    {
        // 메뉴(일시정지) 창 (UI_Spec 5-2)
        if (GameMenu.Instance != null) GameMenu.Instance.Toggle();
    }

    public void UseHint()
    {
        ZoneProgress.ShowHint(hintDuration);
        int dirt = ZoneProgress.OverallRemainingCount;
        int items = PlacementSlot.TotalCount - PlacementSlot.PlacedCount;
        if (dirt == 0 && items == 0) ShowToast("다 끝났어요! 커튼을 열어 주세요");
        else if (items == 0) ShowToast($"남은 더러움 {dirt}곳이 반짝여요");
        else if (dirt == 0) ShowToast($"정리할 물건 {items}개, 자리가 보여요");
        else ShowToast($"남은 더러움 {dirt}곳 · 정리할 물건 {items}개");
    }

    /// <summary>월드 위치 위에 짧은 말풍선을 띄운다 ("조금 왼쪽", "딱 맞아요!")</summary>
    public void ShowBubble(Vector3 worldPos, string message)
    {
        Sfx.ArrangeHint(); // 팝업2: 정리 힌트 말풍선에만
        bubbleWorldPos = worldPos + Vector3.up * 0.25f;
        bubbleText.text = message;
        bubbleUntil = Time.time + bubbleDuration;
    }

    void UpdateBubble()
    {
        float remain = bubbleUntil - Time.time;
        bool visible = remain > 0f && cam != null && root.panel != null;
        Vector3 screen = visible ? cam.WorldToScreenPoint(bubbleWorldPos) : Vector3.zero;
        visible &= screen.z > 0f; // 카메라 뒤쪽이면 숨김
        bubble.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (!visible) return;

        // 화면 좌표(아래가 0) → 패널 좌표(위가 0). 말풍선은 USS translate로 아래 가운데가 이 점에 온다
        Vector2 panelPos = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screen.x, Screen.height - screen.y));
        float rise = (bubbleDuration - remain) * 12f; // 살짝 떠오르기
        bubble.style.left = panelPos.x;
        bubble.style.top = panelPos.y - rise;
        float pop = Mathf.Min(1f, (bubbleDuration - remain) / 0.12f); // 톡 튀어나오기
        float s = 0.6f + 0.4f * pop;
        bubble.style.scale = new Scale(new Vector3(s, s, 1f));
    }

    public void ShowToast(string message, float seconds = 2.5f)
    {
        Sfx.Toast();
        toastText.text = message;
        toastUntil = Time.time + seconds;
    }

    // ---- 매 프레임 갱신 -------------------------------------------------------

    void UpdateProgress()
    {
        foreach (var row in rows)
        {
            float p = row.zone.Progress;
            bool done = row.zone.IsComplete;
            row.fill.style.width = Length.Percent(p * 100f);
            row.fill.EnableInClassList("bar-fill--done", done);
            row.percent.text = done ? "완료" : $"{Mathf.FloorToInt(p * 100f)}%";

            if (done && !row.wasComplete) { ShowToast($"{row.zone.DisplayName} 깨끗해졌어요!"); Sfx.ZoneDone(); }
            row.wasComplete = done;
        }

        arrangeCount.text = $"{PlacementSlot.PlacedCount} / {PlacementSlot.TotalCount}";
    }

    void UpdateCrosshair()
    {
        var target = tool != null ? tool.AimedCleanable : null;
        bool rightTool = target != null && target.RequiredTool == tool.CurrentTool;
        bool curtainReady = curtain != null && curtain.IsAimed && game != null && game.IsReady;
        var held = GrabController.Held;
        var aimedItem = grab != null && held == null ? grab.Aimed : null;

        // 디자인 기본: 지름 5px + 테두리 2px. 조준하면 커지고, 문지르는 중엔 더 커진다
        float size = (tool != null && tool.IsCleaning ? 12f : target != null || aimedItem != null ? 8f : 5f) + 4f;
        crosshair.style.width = size;
        crosshair.style.height = size;
        crosshair.style.backgroundColor = (target != null && rightTool) || aimedItem != null || curtainReady ? CrossOn : CrossIdle;
        crosshair.style.display = held == null ? DisplayStyle.Flex : DisplayStyle.None;

        string text = PromptText(target, rightTool, held, aimedItem);
        promptText.text = text;
        prompt.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
    }

    string PromptText(Cleanable target, bool rightTool, Grabbable held, Grabbable aimedItem)
    {
        var aimedCat = pet != null ? pet.Aimed : null;

        if (UnityEngine.Cursor.lockState != CursorLockMode.Locked) return "화면을 클릭하면 마우스가 잠겨요 (Esc로 해제)";
        if (held != null) return "[E] 내려놓기 · 휠로 돌리기";
        if (curtain != null && curtain.IsAimed)
            return game != null && game.IsReady ? "[E] 커튼 열기" : "청소와 정리를 마치면 커튼을 열 수 있어요";
        if (aimedItem != null) return $"[E] {aimedItem.DisplayName} 집기";
        if (aimedCat != null)
        {
            if (aimedCat.State == CatBrain.CatState.Prank) return "장난치는 중이에요!";
            if (aimedCat.State == CatBrain.CatState.Curious) return "꼬리를 흔들어요… 뭔가 노리고 있어요";
            if (!pet.InRange) return "가까이 가서 쓰다듬어 주세요";
            if (pet.IsPetting) return aimedCat.IsNapping ? "새근새근…" : "골골골…";
            return "[F] 꾹 눌러 쓰다듬기";
        }
        if (target == null) return "";
        if (!rightTool) return $"{ToolNames[(int)target.RequiredTool]}가 필요해요 [{(int)target.RequiredTool + 1}]";
        return target.Kind == DirtKind.Dust ? "꾹 눌러서 털기" : "꾹 눌러서 문지르기";
    }

    void UpdateToolSlots()
    {
        if (tool == null) return;
        for (int i = 0; i < toolSlots.Length; i++)
            toolSlots[i].EnableInClassList("tool-slot--on", i == (int)tool.CurrentTool);
    }

    void UpdateToast()
    {
        float remain = toastUntil - Time.time;
        float a = Mathf.Clamp01(remain / 0.4f); // 마지막 0.4초 동안 흐려지며 사라짐
        toast.style.opacity = a;
        toast.style.display = a > 0f ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // ---- 구역 행 만들기 -------------------------------------------------------

    void BuildZoneRows()
    {
        zoneList.Clear();
        rows.Clear();
        // 하이어라키 순서대로 (등록 순서는 보장되지 않는다)
        var zones = new List<ZoneProgress>(ZoneProgress.All);
        zones.Sort((a, b) => a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex()));
        for (int i = 0; i < zones.Count; i++)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("zone-row");
            if (i < zones.Count - 1) row.AddToClassList("mb11");

            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("zone-head");
            var name = new Label(zones[i].DisplayName) { pickingMode = PickingMode.Ignore };
            name.AddToClassList("zone-name");
            name.AddToClassList("jua");
            var pct = new Label("0%") { pickingMode = PickingMode.Ignore };
            pct.AddToClassList("zone-pct");
            pct.AddToClassList("jua");
            head.Add(name);
            head.Add(pct);

            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.AddToClassList("bar");
            var fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList("bar-fill");
            bar.Add(fill);

            row.Add(head);
            row.Add(bar);
            zoneList.Add(row);
            rows.Add(new ZoneRow { zone = zones[i], fill = fill, percent = pct, wasComplete = zones[i].IsComplete });
        }
    }
}

/// <summary>USS에는 점선 테두리가 없어서, class="dash" 요소 안에 짧은 막대를 폭에 맞춰 채운다.</summary>
public static class UIDash
{
    const float Segment = 6f, Gap = 4f;

    public static void FillAll(VisualElement root)
    {
        root.Query(className: "dash").ForEach(dash =>
            dash.RegisterCallback<GeometryChangedEvent>(_ => Fill(dash)));
    }

    static void Fill(VisualElement dash)
    {
        int count = Mathf.Max(1, Mathf.FloorToInt((dash.resolvedStyle.width + Gap) / (Segment + Gap)));
        if (dash.childCount == count) return;
        dash.Clear();
        for (int i = 0; i < count; i++)
        {
            var seg = new VisualElement { pickingMode = PickingMode.Ignore };
            seg.AddToClassList("dash-seg");
            dash.Add(seg);
        }
    }
}
