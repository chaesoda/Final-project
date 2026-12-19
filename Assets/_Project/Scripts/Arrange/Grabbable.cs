using System;
using UnityEngine;

/// <summary>
/// 집어서 옮길 수 있는 물건.
/// 피벗은 '똑바로 세웠을 때 바닥 중앙'에 둔다 (슬롯 위치와 그대로 비교하기 위해).
/// 상태: Free(물리) → Held(손에 듦) → Placed(슬롯에 맞춰짐, 다시 집을 수 있음)
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class Grabbable : MonoBehaviour
{
    public enum State { Free, Held, Placed }

    [Tooltip("슬롯의 acceptId와 같아야 들어간다. 예: Remote, Book")]
    [SerializeField] string itemId = "Item";
    [Tooltip("순서 배치용. 0이면 순서 없음. 책 1~4권은 1, 2, 3, 4")]
    [SerializeField] int order;
    [SerializeField] string displayName = "물건";

    [Header("손에 들었을 때")]
    [SerializeField] float followStrength = 0.6f;
    [SerializeField] float maxFollowSpeed = 8f;

    public string ItemId => itemId;
    public int Order => order;
    public string DisplayName => displayName;
    public State CurrentState { get; private set; } = State.Free;
    public PlacementSlot Slot { get; private set; }
    /// <summary>물건 중심 (로컬). 손에 들 때 중심이 조준점 앞에 오게 한다.</summary>
    public Vector3 LocalCenter { get; private set; }

    /// <summary>슬롯에 들어가거나 빠질 때</summary>
    public event Action<Grabbable> PlacementChanged;

    Rigidbody rb;
    Collider[] colliders;
    int[] originalLayers;
    Transform[] allTransforms;
    Collider ignoredPlayer;

    // 슬롯에 맞춰질 때의 연출
    Vector3 snapFromPos;
    Quaternion snapFromRot;
    float snapTimer;
    const float SnapTime = 0.18f;
    Vector3 baseScale;

    const int IgnoreRaycastLayer = 2;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        colliders = GetComponentsInChildren<Collider>();
        allTransforms = GetComponentsInChildren<Transform>(true);
        originalLayers = new int[allTransforms.Length];
        baseScale = transform.localScale;

        // 콜라이더들을 합친 범위의 중심 (로컬 공간)
        var bounds = new Bounds();
        bool first = true;
        foreach (var c in colliders)
        {
            var b = c.bounds;
            var localCenter = transform.InverseTransformPoint(b.center);
            if (first) { bounds = new Bounds(localCenter, Vector3.zero); first = false; }
            else bounds.Encapsulate(localCenter);
        }
        LocalCenter = bounds.center;
    }

    // ---- 들기 ---------------------------------------------------------------

    public void BeginHold(Collider player)
    {
        if (CurrentState == State.Placed) LeaveSlot();
        CurrentState = State.Held;
        snapTimer = 0f;
        transform.localScale = baseScale;

        rb.isKinematic = false;
        rb.useGravity = false;
        rb.linearDamping = 8f;
        rb.angularDamping = 8f;

        // 들고 있는 동안은 조준 레이와 착지 레이에 걸리지 않게
        for (int i = 0; i < allTransforms.Length; i++)
        {
            originalLayers[i] = allTransforms[i].gameObject.layer;
            allTransforms[i].gameObject.layer = IgnoreRaycastLayer;
        }
        ignoredPlayer = player;
        SetIgnorePlayer(true);
    }

    /// <summary>FixedUpdate에서 호출: 목표 지점(물건 중심)과 회전을 따라간다.</summary>
    public void FollowTarget(Vector3 centerTarget, Quaternion rotationTarget)
    {
        Vector3 pivotTarget = centerTarget - rotationTarget * LocalCenter;
        Vector3 velocity = (pivotTarget - rb.position) / Time.fixedDeltaTime * followStrength;
        rb.linearVelocity = Vector3.ClampMagnitude(velocity, maxFollowSpeed);
        rb.angularVelocity = Vector3.zero;
        rb.MoveRotation(Quaternion.Slerp(rb.rotation, rotationTarget, 0.35f));
    }

    /// <summary>
    /// 들고 있는 동안 다른 물체와 부딪힐지. 보는 면 위에 미리 놓는 동안에는 꺼서
    /// 탁자 모서리 같은 데 걸리지 않고 목표 지점으로 바로 간다.
    /// </summary>
    public void SetHoldCollisions(bool on)
    {
        if (CurrentState == State.Held) rb.detectCollisions = on;
    }

    public void EndHold()
    {
        if (CurrentState != State.Held) return;
        CurrentState = State.Free;
        rb.detectCollisions = true;

        for (int i = 0; i < allTransforms.Length; i++) allTransforms[i].gameObject.layer = originalLayers[i];
        SetIgnorePlayer(false);

        rb.useGravity = true;
        rb.linearDamping = 0.05f;
        rb.angularDamping = 0.05f;
        rb.linearVelocity *= 0.3f; // 놓을 때 휙 날아가지 않게
    }

    /// <summary>
    /// 보고 있는 면 위에 살짝 내려놓는다 (피벗 = 바닥 중앙이 point에 오게). 떨어지는 속도 없이 놓인다.
    /// </summary>
    public void SetDown(Vector3 point, Quaternion rotation)
    {
        if (CurrentState != State.Held) return;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        Vector3 pos = point + Vector3.up * 0.005f;
        rb.position = pos;
        rb.rotation = rotation;
        transform.SetPositionAndRotation(pos, rotation);
        EndHold();
        rb.linearVelocity = Vector3.zero;
    }

    /// <summary>
    /// 지금 놓으면 어디에 떨어질지 (피벗 기준). 들고 있는 동안에는 자기 콜라이더를 무시한다.
    /// </summary>
    public Vector3 PredictLanding(LayerMask mask)
    {
        Vector3 origin = transform.position + Vector3.up * 0.02f;
        if (Physics.Raycast(origin, Vector3.down, out var hit, 3f, mask, QueryTriggerInteraction.Ignore))
            return new Vector3(transform.position.x, hit.point.y, transform.position.z);
        return transform.position;
    }

    void SetIgnorePlayer(bool ignore)
    {
        if (ignoredPlayer == null) return;
        foreach (var c in colliders) Physics.IgnoreCollision(c, ignoredPlayer, ignore);
    }

    // ---- 슬롯 ---------------------------------------------------------------

    public void PlaceInto(PlacementSlot slot)
    {
        EndHold();
        CurrentState = State.Placed;
        Slot = slot;
        slot.SetOccupant(this);

        rb.isKinematic = true;
        snapFromPos = transform.position;
        snapFromRot = transform.rotation;
        snapTimer = SnapTime;
        PlacementChanged?.Invoke(this);
    }

    /// <summary>고양이가 툭 친다: 슬롯에서 빠지고 물리로 떨어진다.</summary>
    public void Knock(Vector3 impulse)
    {
        if (CurrentState == State.Held) return;
        if (CurrentState == State.Placed) LeaveSlot();
        snapTimer = 0f;
        transform.localScale = baseScale;
        rb.isKinematic = false;
        rb.useGravity = true;
        rb.AddForce(impulse, ForceMode.Impulse);
        rb.AddTorque(UnityEngine.Random.insideUnitSphere * 0.02f, ForceMode.Impulse);
    }

    void LeaveSlot()
    {
        if (Slot != null) Slot.SetOccupant(null);
        Slot = null;
        CurrentState = State.Free;
        PlacementChanged?.Invoke(this);
    }

    void Update()
    {
        if (snapTimer <= 0f || Slot == null) return;

        // 딸깍: 빠르게 들어가고 살짝 커졌다가 돌아온다
        snapTimer -= Time.deltaTime;
        float t = 1f - Mathf.Clamp01(snapTimer / SnapTime);
        float ease = 1f - (1f - t) * (1f - t);
        transform.SetPositionAndRotation(
            Vector3.Lerp(snapFromPos, Slot.transform.position, ease),
            Quaternion.Slerp(snapFromRot, Slot.SnapRotation(transform.rotation), ease));
        transform.localScale = baseScale * (1f + Mathf.Sin(t * Mathf.PI) * 0.08f);
        if (snapTimer <= 0f) transform.localScale = baseScale;
    }
}
