using System;
using UnityEngine;

public enum DirtKind
{
    Dust,   // 먼지: 먼지떨이로 털면 작아지며 사라진다
    Stain,  // 얼룩: 스펀지로 문지르면 점점 투명해진다
}

/// <summary>
/// 지울 수 있는 더러움 하나 (먼지 오브젝트 또는 얼룩 쿼드).
/// 점수(points) × 점당 시간(StageData) 만큼 알맞은 도구로 문지르면 깨끗해진다.
/// 구역 진행률은 '지운 점수 / 전체 점수'로 계산된다 (ZoneProgress).
/// 고양이 장난으로 다시 더러워질 수 있게 오브젝트는 끄지 않고 보이는 부분만 숨긴다.
/// </summary>
public class Cleanable : MonoBehaviour
{
    [SerializeField] StageData data;
    [SerializeField] DirtKind kind = DirtKind.Dust;
    [Tooltip("진행률에 기여하는 점수. 지우는 데 걸리는 시간 = 점수 × 점당 시간")]
    [SerializeField, Min(1)] int points = 1;

    [Header("보이는 부분")]
    [Tooltip("먼지: 크기가 줄어드는 대상 / 얼룩: 투명도가 줄어드는 렌더러의 부모")]
    [SerializeField] Transform visual;
    [Tooltip("90% 이상이거나 힌트를 눌렀을 때 켜지는 반짝이 표시")]
    [SerializeField] Transform sparkle;

    public DirtKind Kind => kind;
    public ToolType RequiredTool => kind == DirtKind.Dust ? ToolType.Duster : ToolType.Sponge;
    public int Points => points;
    /// <summary>남은 더러움 1 → 0</summary>
    public float Remaining01 { get; private set; } = 1f;
    public bool IsClean => Remaining01 <= 0f;
    public float CleanedPoints => points * (1f - Remaining01);
    public ZoneProgress Zone { get; set; }

    /// <summary>더러움 양이 바뀔 때마다 (지우는 중, 다시 더러워질 때)</summary>
    public event Action<Cleanable> Changed;
    /// <summary>완전히 깨끗해진 순간 한 번</summary>
    public event Action<Cleanable> Cleaned;

    Renderer[] renderers;
    Collider[] colliders;
    MaterialPropertyBlock block;
    Color[] baseColors;
    Vector3 visualBaseScale;
    Quaternion visualBaseRotation;
    float scrubTimer;      // 지금 문질러지는 중인지 (흔들림 연출용)
    float vanishTimer;     // 깨끗해진 직후 사라지는 연출
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    const float VanishTime = 0.2f;

    float TimeToClean => points * (kind == DirtKind.Dust ? data.dustTimePerPoint : data.stainTimePerPoint);

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();
        if (visual == null) visual = transform;

        renderers = visual.GetComponentsInChildren<Renderer>(true);
        colliders = GetComponents<Collider>();
        block = new MaterialPropertyBlock();
        baseColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            var mat = renderers[i].sharedMaterial;
            baseColors[i] = mat != null && mat.HasProperty(BaseColorId) ? mat.GetColor(BaseColorId) : Color.white;
        }
        visualBaseScale = visual.localScale;
        visualBaseRotation = visual.localRotation;

        if (sparkle != null) sparkle.gameObject.SetActive(false);
    }

    /// <summary>
    /// 도구로 dt초 만큼 문지른다. 도구가 맞지 않거나 이미 깨끗하면 false.
    /// </summary>
    public bool Clean(ToolType tool, float dt)
    {
        if (IsClean || tool != RequiredTool) return false;

        Remaining01 = Mathf.Max(0f, Remaining01 - dt / TimeToClean);
        scrubTimer = 0.1f;
        ApplyVisual();
        Changed?.Invoke(this);

        if (IsClean)
        {
            vanishTimer = VanishTime;
            SetCollidersEnabled(false);
            Cleaned?.Invoke(this);
            Sfx.DirtGone(); // 톡
        }
        return true;
    }

    /// <summary>다시 더럽힌다 (고양이 장난용, 4일차). amount01만큼 더러움이 늘어난다.</summary>
    public void MakeDirty(float amount01 = 1f)
    {
        bool wasClean = IsClean;
        Remaining01 = Mathf.Clamp01(Remaining01 + amount01);
        if (wasClean && !IsClean)
        {
            vanishTimer = 0f;
            SetCollidersEnabled(true);
            SetRenderersEnabled(true);
        }
        ApplyVisual();
        Changed?.Invoke(this);
    }

    void Update()
    {
        float dt = Time.deltaTime;

        // 깨끗해진 직후: 작게 줄어들며 사라진다
        if (vanishTimer > 0f)
        {
            vanishTimer -= dt;
            float k = Mathf.Clamp01(vanishTimer / VanishTime);
            visual.localScale = visualBaseScale * (kind == DirtKind.Dust ? 0.35f * k : 1f);
            if (vanishTimer <= 0f) SetRenderersEnabled(false);
        }

        // 문지르는 중: 살짝 떨린다 (손맛)
        if (scrubTimer > 0f && !IsClean)
        {
            scrubTimer -= dt;
            float wobble = Mathf.Sin(Time.time * 40f) * (kind == DirtKind.Dust ? 12f : 0f);
            visual.localRotation = visualBaseRotation * Quaternion.Euler(0f, wobble, wobble * 0.5f);
        }
        else
        {
            visual.localRotation = visualBaseRotation;
        }

        UpdateSparkle();
    }

    void UpdateSparkle()
    {
        if (sparkle == null) return;

        bool zoneNearlyDone = Zone != null && Zone.Progress >= data.hintThreshold;
        bool on = !IsClean && (zoneNearlyDone || HintState.Active);
        if (sparkle.gameObject.activeSelf != on) sparkle.gameObject.SetActive(on);
        if (!on || sparkle.TryGetComponent<DirtSparkle>(out _)) return; // 후광·파티클 표시는 스스로 움직인다

        // (예전 노란 마름모 대체 표시) 통통 튀며 돌고, 크기가 숨쉬듯 변한다
        float t = Time.time + GetInstanceID() * 0.37f; // 개체마다 박자를 어긋나게
        sparkle.localPosition = new Vector3(0f, 0.18f + Mathf.Sin(t * 3f) * 0.03f, 0f);
        sparkle.localRotation = Quaternion.Euler(45f, t * 120f, 45f);
        sparkle.localScale = Vector3.one * (0.07f + Mathf.Sin(t * 6f) * 0.015f);
    }

    void ApplyVisual()
    {
        if (kind == DirtKind.Dust)
        {
            // 끝까지 형태가 보이도록 35%까지만 줄인다. 먼지 구름(반투명)은 함께 옅어진다
            visual.localScale = visualBaseScale * Mathf.Lerp(0.35f, 1f, Remaining01);
            SetAlpha(Mathf.Lerp(0.55f, 1f, Remaining01));
        }
        else
        {
            // 처음엔 빨리, 끝에는 천천히 옅어지게 (끝까지 흔적이 보이도록)
            SetAlpha(Mathf.Sqrt(Remaining01));
        }
    }

    void SetAlpha(float alpha)
    {
        for (int i = 0; i < renderers.Length; i++)
        {
            Color c = baseColors[i];
            c.a *= alpha;
            renderers[i].GetPropertyBlock(block);
            block.SetColor(BaseColorId, c);
            renderers[i].SetPropertyBlock(block);
        }
    }

    void SetRenderersEnabled(bool on)
    {
        foreach (var r in renderers) r.enabled = on;
        if (on) visual.localScale = visualBaseScale;
    }

    void SetCollidersEnabled(bool on)
    {
        foreach (var c in colliders) c.enabled = on;
    }
}
