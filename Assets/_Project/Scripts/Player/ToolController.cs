using System;
using UnityEngine;
using UnityEngine.InputSystem;

public enum ToolType
{
    Duster = 0,  // 1번 먼지떨이
    Sponge = 1,  // 2번 스펀지
}

/// <summary>
/// 도구 선택(1, 2, 마우스 휠)과 사용(왼쪽 클릭을 누르고 있는 동안).
/// 카메라 오브젝트에 붙인다. 실제로 지우는 처리는 Cleanable 쪽에서
/// IsUsing / CurrentTool / TryGetTarget 을 읽어서 한다 (2일차).
/// </summary>
public class ToolController : MonoBehaviour
{
    [SerializeField] StageData data;
    [Tooltip("ToolType 순서대로 넣는다: 0 먼지떨이, 1 스펀지")]
    [SerializeField] Transform[] toolViews;
    [SerializeField] LayerMask hitMask = Physics.DefaultRaycastLayers;

    [Header("손 모션")]
    [SerializeField] float switchDipTime = 0.2f;
    [SerializeField] float switchDipDepth = 0.15f;

    [Header("임시 화면 표시 (UIHud가 생기면 끈다)")]
    [SerializeField] bool showDebugHud = true;

    public ToolType CurrentTool { get; private set; } = ToolType.Duster;
    /// <summary>지금 도구를 쓰는 중인가 (클릭 유지 + 커서 잠김)</summary>
    public bool IsUsing { get; private set; }
    public event Action<ToolType> ToolChanged;
    /// <summary>지금 조준 중인 더러움 (없으면 null). UI 안내 문구에 쓴다.</summary>
    public Cleanable AimedCleanable { get; private set; }
    /// <summary>이번 프레임에 실제로 무언가를 지웠는가 (효과음·손 모션용)</summary>
    public bool IsCleaning { get; private set; }

    bool suppressed;
    /// <summary>물건을 들고 있는 동안 true: 도구를 숨기고 쓰지 않는다.</summary>
    public bool Suppressed
    {
        get => suppressed;
        set
        {
            if (suppressed == value) return;
            suppressed = value;
            IsUsing = IsCleaning = false;
            AimedCleanable = null;
            useArmed = false;
            RefreshViews();
        }
    }

    InputAction useAction, tool1Action, tool2Action, scrollAction;
    bool useArmed;               // 커서가 잠긴 상태에서 누르기 시작했는지
    Vector3[] restPositions;
    Quaternion[] restRotations;
    float useBlend;              // 0 쉬는 자세 ~ 1 사용 자세
    float switchTimer;
    static Texture2D dotTexture;

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();

        useAction = new InputAction("Use", InputActionType.Button, "<Mouse>/leftButton");
        tool1Action = new InputAction("Tool1", InputActionType.Button, "<Keyboard>/1");
        tool2Action = new InputAction("Tool2", InputActionType.Button, "<Keyboard>/2");
        scrollAction = new InputAction("ToolScroll", InputActionType.Value, "<Mouse>/scroll/y");

        int n = toolViews != null ? toolViews.Length : 0;
        restPositions = new Vector3[n];
        restRotations = new Quaternion[n];
        for (int i = 0; i < n; i++)
        {
            if (toolViews[i] == null) continue;
            restPositions[i] = toolViews[i].localPosition;
            restRotations[i] = toolViews[i].localRotation;
        }
    }

    void OnEnable() { useAction.Enable(); tool1Action.Enable(); tool2Action.Enable(); scrollAction.Enable(); }
    void OnDisable() { useAction.Disable(); tool1Action.Disable(); tool2Action.Disable(); scrollAction.Disable(); IsUsing = false; Sfx.SetScrub(false); }
    void OnDestroy() { useAction.Dispose(); tool1Action.Dispose(); tool2Action.Dispose(); scrollAction.Dispose(); }

    void Start()
    {
        RefreshViews();
    }

    void Update()
    {
        switchTimer = Mathf.Max(0f, switchTimer - Time.deltaTime);
        if (suppressed) { Sfx.SetScrub(false); return; }
        HandleSwitch();
        HandleUse();
        HandleCleaning();
        Sfx.SetScrub(IsCleaning, CurrentTool == ToolType.Duster); // 문지르는 동안 반복 (먼지떨이 / 스펀지 소리)
        AnimateViews();
    }

    void HandleCleaning()
    {
        TryGetTarget(out Cleanable target);
        AimedCleanable = target != null && !target.IsClean ? target : null;
        IsCleaning = IsUsing && AimedCleanable != null && AimedCleanable.Clean(CurrentTool, Time.deltaTime);
    }

    void HandleSwitch()
    {
        if (tool1Action.WasPressedThisFrame()) SelectTool(ToolType.Duster);
        else if (tool2Action.WasPressedThisFrame()) SelectTool(ToolType.Sponge);
        else
        {
            float scroll = scrollAction.ReadValue<float>();
            if (Mathf.Abs(scroll) > 0.01f)
            {
                int count = Enum.GetValues(typeof(ToolType)).Length;
                int next = ((int)CurrentTool + (scroll < 0f ? 1 : -1) + count) % count;
                SelectTool((ToolType)next);
            }
        }
    }

    public void SelectTool(ToolType tool)
    {
        if (tool == CurrentTool) return;
        CurrentTool = tool;
        switchTimer = switchDipTime;
        useBlend = 0f;
        RefreshViews();
        ToolChanged?.Invoke(tool);
    }

    void HandleUse()
    {
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        // 커서를 잠그려고 누른 클릭은 도구 사용으로 치지 않는다.
        if (useAction.WasPressedThisFrame())
            useArmed = locked && Time.frameCount != PlayerController.LastCursorLockFrame;
        if (!useAction.IsPressed()) useArmed = false;

        IsUsing = useArmed && locked && switchTimer <= 0f;
    }

    /// <summary>
    /// 화면 중앙에서 레이를 쏴서 맞은 오브젝트(또는 부모)에 T 컴포넌트가 있으면 돌려준다.
    /// 예: if (tool.IsUsing && tool.TryGetTarget(out Cleanable c, out var hit)) ...
    /// </summary>
    public bool TryGetTarget<T>(out T target, out RaycastHit hit) where T : Component
    {
        target = null;
        if (Physics.Raycast(transform.position, transform.forward, out hit, data.toolRange, hitMask, QueryTriggerInteraction.Collide))
            target = hit.collider.GetComponentInParent<T>();
        return target != null;
    }

    public bool TryGetTarget<T>(out T target) where T : Component => TryGetTarget(out target, out _);

    // ---- 1인칭 손에 든 도구 모습 -------------------------------------------

    void RefreshViews()
    {
        if (toolViews == null) return;
        for (int i = 0; i < toolViews.Length; i++)
            if (toolViews[i] != null) toolViews[i].gameObject.SetActive(!suppressed && i == (int)CurrentTool);
    }

    void AnimateViews()
    {
        int i = (int)CurrentTool;
        if (toolViews == null || i >= toolViews.Length || toolViews[i] == null) return;

        float dt = Time.deltaTime;
        useBlend = Mathf.MoveTowards(useBlend, IsUsing ? 1f : 0f, dt * 6f);

        float t = Time.time;
        Vector3 offset;
        Quaternion tilt;
        if (CurrentTool == ToolType.Duster)
        {
            // 먼지떨이: 손잡이 끝(도구 원점)을 축으로 좌우로 살랑살랑 (와이퍼처럼)
            float s = Mathf.Sin(t * 12f);
            offset = new Vector3(0f, 0f, 0.05f);
            tilt = Quaternion.Euler(0f, 0f, s * 15f * useBlend);
        }
        else
        {
            // 스펀지: 작은 원을 그리며 문지르기
            offset = new Vector3(Mathf.Cos(t * 9f) * 0.03f, Mathf.Sin(t * 9f) * 0.03f, 0.1f);
            tilt = Quaternion.identity;
        }

        // 바꿀 때 아래로 내려갔다 올라오는 모션 (0→1→0)
        float dip = switchDipTime > 0f ? Mathf.Sin(switchTimer / switchDipTime * Mathf.PI) * switchDipDepth : 0f;

        Transform view = toolViews[i];
        view.localPosition = restPositions[i] + offset * useBlend + Vector3.down * dip;
        view.localRotation = restRotations[i] * tilt;
    }

    // ---- 임시 HUD: 조준점과 현재 도구 (UIHud 만들면 showDebugHud를 끈다) -------

    void OnGUI()
    {
        if (!showDebugHud) return;
        if (dotTexture == null)
        {
            dotTexture = new Texture2D(1, 1);
            dotTexture.SetPixel(0, 0, Color.white);
            dotTexture.Apply();
        }

        float size = IsUsing ? 8f : 5f;
        GUI.color = new Color(1f, 1f, 1f, 0.85f);
        GUI.DrawTexture(new Rect((Screen.width - size) * 0.5f, (Screen.height - size) * 0.5f, size, size), dotTexture);

        GUI.color = Color.white;
        string a = CurrentTool == ToolType.Duster ? "<b>[1] 먼지떨이</b>" : "[1] 먼지떨이";
        string b = CurrentTool == ToolType.Sponge ? "<b>[2] 스펀지</b>" : "[2] 스펀지";
        var style = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 18 };
        GUI.Label(new Rect(20, Screen.height - 40, 400, 30), $"{a}    {b}", style);

        if (Cursor.lockState != CursorLockMode.Locked)
            GUI.Label(new Rect(20, 20, 500, 30), "화면을 클릭하면 마우스가 잠깁니다 (Esc로 해제)", style);
    }
}
