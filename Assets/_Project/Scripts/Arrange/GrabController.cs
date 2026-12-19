using System;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 물건 집기 / 내려놓기 / 돌리기. 카메라 오브젝트에 붙인다.
/// E: 집기·내려놓기, 마우스 휠: 15°씩 돌리기 (들고 있는 동안 도구는 숨긴다).
/// 들고 있는 동안 보고 있는 곳이 위를 향한 면(바닥·탁자·선반)이면 물건이 그 위에 미리 놓인 모습으로 떠 있고,
/// E를 누르면 그 자리에 살짝 내려놓는다. 벽이나 허공을 보면 눈앞에 들고 있다가 그 아래로 떨어진다.
/// 내려놓을 때 착지 지점을 미리 계산해서
///   허용 오차 안 → 슬롯에 딸깍 맞춤
///   가깝지만 벗어남 → "조금 왼쪽" 같은 말풍선 (Hint 이벤트, UIHud가 표시)
/// </summary>
public class GrabController : MonoBehaviour
{
    [SerializeField] StageData data;
    [SerializeField] ToolController tool;
    [Tooltip("들고 있는 물건이 밀어내지 않게 충돌을 끌 플레이어 콜라이더")]
    [SerializeField] Collider playerCollider;
    [SerializeField] LayerMask mask = Physics.DefaultRaycastLayers;

    [SerializeField] float reach = 2.2f;
    [SerializeField] float holdDistance = 0.9f;
    [SerializeField] float rotateStep = 15f;
    [Tooltip("이 거리 안에서 놓쳤을 때만 방향 힌트를 준다 (m)")]
    [SerializeField] float hintRange = 0.6f;
    [Tooltip("보는 곳에 내려놓을 수 있는 최대 거리 (m)")]
    [SerializeField] float placeReach = 2.6f;
    [Tooltip("이보다 가까운 면은 미리보기를 하지 않는다 (발밑 바닥에 물건이 붙는 것 방지)")]
    [SerializeField] float minPlaceDistance = 0.45f;
    [Tooltip("이 값보다 법선 y가 크면 '위를 향한 면'으로 본다")]
    [SerializeField] float surfaceUpDot = 0.6f;
    [Tooltip("미리보기 중 면 위에 띄우는 높이 (m)")]
    [SerializeField] float previewLift = 0.015f;

    /// <summary>지금 손에 든 물건 (없으면 null). 슬롯의 자리 표시가 참조한다.</summary>
    public static Grabbable Held { get; private set; }
    /// <summary>집을 수 있게 조준된 물건</summary>
    public Grabbable Aimed { get; private set; }

    /// <summary>(말풍선 위치, 문구)</summary>
    public event Action<Vector3, string> Hint;
    public event Action<Grabbable, PlacementSlot> Placed;

    InputAction grabAction, rotateAction;
    float yawOffset; // 카메라 방향 기준 물건의 Y 회전

    // 보고 있는 면 위의 내려놓을 지점 (피벗 = 물건 바닥 중앙 기준)
    bool hasPlacePoint;
    Vector3 placePoint;

    /// <summary>들고 있는 물건이 지금 보는 면 위에 미리 놓여 있는지</summary>
    public bool IsPreviewingPlacement => Held != null && hasPlacePoint;

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();
        grabAction = new InputAction("Grab", InputActionType.Button, "<Keyboard>/e");
        rotateAction = new InputAction("RotateHeld", InputActionType.Value, "<Mouse>/scroll/y");
    }

    void OnEnable() { grabAction.Enable(); rotateAction.Enable(); }
    void OnDisable() { grabAction.Disable(); rotateAction.Disable(); }
    void OnDestroy() { grabAction.Dispose(); rotateAction.Dispose(); if (Held != null) Held = null; }

    float CameraYaw => transform.eulerAngles.y;

    void Update()
    {
        bool locked = Cursor.lockState == CursorLockMode.Locked;

        if (Held == null)
        {
            Aimed = null;
            if (Physics.Raycast(transform.position, transform.forward, out var hit, reach, mask, QueryTriggerInteraction.Ignore))
                Aimed = hit.collider.GetComponentInParent<Grabbable>();

            if (locked && Aimed != null && grabAction.WasPressedThisFrame()) Grab(Aimed);
        }
        else
        {
            float scroll = rotateAction.ReadValue<float>();
            if (Mathf.Abs(scroll) > 0.01f) yawOffset += scroll > 0f ? rotateStep : -rotateStep;

            if (locked && grabAction.WasPressedThisFrame()) Release();
        }
    }

    Quaternion HeldRotation => Quaternion.Euler(0f, CameraYaw + yawOffset, 0f);

    void FixedUpdate()
    {
        if (Held == null) return;
        Quaternion rot = HeldRotation;
        hasPlacePoint = FindPlacePoint(out placePoint);
        Held.SetHoldCollisions(!hasPlacePoint); // 미리보기 중엔 통과, 눈앞에 들 때는 벽에 막힘

        Vector3 center = hasPlacePoint
            ? placePoint + Vector3.up * previewLift + rot * Held.LocalCenter   // 면 위에 놓인 모습
            : transform.position + transform.forward * holdDistance;           // 눈앞에 들고 있기
        Held.FollowTarget(center, rot);
    }

    /// <summary>
    /// 카메라가 보는 곳이 위를 향한 면이고 손이 닿으면 그 점을 돌려준다.
    /// 들고 있는 물건과 플레이어는 Ignore Raycast 레이어라 레이에 걸리지 않는다.
    /// </summary>
    bool FindPlacePoint(out Vector3 point)
    {
        point = default;
        if (!Physics.Raycast(transform.position, transform.forward, out var hit, placeReach, mask, QueryTriggerInteraction.Ignore))
            return false;
        if (hit.normal.y < surfaceUpDot || hit.distance < minPlaceDistance) return false;
        // 다른 물건(Grabbable) 위에는 쌓지 않는다
        if (hit.collider.GetComponentInParent<Grabbable>() != null) return false;
        point = hit.point;
        return true;
    }

    void Grab(Grabbable item)
    {
        Held = item;
        hasPlacePoint = false;
        Aimed = null;
        // 지금 보이는 방향을 유지하되 15° 단위로 맞춘다
        float relative = Mathf.DeltaAngle(CameraYaw, item.transform.eulerAngles.y);
        yawOffset = Mathf.Round(relative / rotateStep) * rotateStep;
        item.BeginHold(playerCollider);
        if (tool != null) tool.Suppressed = true;
    }

    void Release()
    {
        var item = Held;
        Held = null;
        if (tool != null) tool.Suppressed = false;

        // 레이어를 되돌리기 전에(자기 몸을 무시한 채로) 착지 지점을 계산한다
        // 보는 면 위에 미리 놓여 있었다면 그 점, 아니면 지금 위치에서 바로 아래
        Quaternion rotation = hasPlacePoint ? HeldRotation : Quaternion.Euler(0f, item.transform.eulerAngles.y, 0f);
        Vector3 landing = hasPlacePoint ? placePoint : item.PredictLanding(mask);
        bool gentle = hasPlacePoint;
        hasPlacePoint = false;

        var result = Evaluate(item, landing, rotation, out var slot, out var message);
        if (result)
        {
            // 오차가 아주 작으면 "딱 맞게", 아니면 "대충 놓음" (클리어 점수)
            bool exact = Vector3.Distance(landing, slot.transform.position) <= data.exactPositionTolerance &&
                         slot.RotationError(rotation) <= data.exactAngleTolerance;
            item.PlaceInto(slot);
            slot.SetAccuracy(exact);
            Sfx.Snap(item.ItemId); // 책·머그컵은 전용 소리, 나머지는 팝
            // 딱 맞게 놓았을 때만 "딱 맞아요!" (클리어 점수의 '정리 정확도'와 같은 기준)
            Hint?.Invoke(slot.transform.position, exact ? "딱 맞아요!" : "좋아요! 조금만 더 맞추면 딱 맞아요");
            Placed?.Invoke(item, slot);
        }
        else
        {
            if (gentle) item.SetDown(landing, rotation); // 떨어뜨리지 않고 그 자리에 살짝
            else item.EndHold();
            if (message != null) Hint?.Invoke(landing, message);
        }
    }

    /// <summary>
    /// 놓은 자리가 어느 슬롯에 맞는지 판정한다.
    /// 맞으면 true와 slot, 아니면 false와 힌트 문구(가깝지 않으면 null).
    /// </summary>
    bool Evaluate(Grabbable item, Vector3 landing, Quaternion rotation, out PlacementSlot slot, out string message)
    {
        float posTol = data.snapPositionTolerance;
        float rotTol = data.snapAngleTolerance;
        slot = null;
        message = null;

        // 놓은 곳에서 가장 가까운 빈 슬롯 하나만 본다 (책장 칸·상자 칸처럼 붙어 있어도 옆 칸에 잘못 스냅되지 않게)
        PlacementSlot nearest = null, best = null;
        float nearestDist = float.MaxValue, bestDist = float.MaxValue;
        foreach (var s in PlacementSlot.All)
        {
            if (s.IsOccupied) continue;
            float d = Vector3.Distance(landing, s.transform.position);
            if (d < nearestDist) { nearestDist = d; nearest = s; }
            if (s.Accepts(item) && d < bestDist) { bestDist = d; best = s; } // 방향 힌트용: 이 물건이 갈 수 있는 가장 가까운 자리
        }

        if (nearest != null && nearestDist <= posTol)
        {
            // 1) 가장 가까운 자리가 이 물건(순서까지 맞음)의 자리: 회전도 오차 안이면 스냅
            if (nearest.Accepts(item))
            {
                if (nearest.RotationError(rotation) <= rotTol) { slot = nearest; return true; }
                message = DirectionHint(landing, rotation, nearest, posTol); // 위치는 맞고 회전만 틀림
                return false;
            }
            // 2) 같은 종류인데 순서가 다른 자리 (책 높이 순서)
            if (nearest.MatchesId(item)) { message = "순서가 달라요"; return false; }
            // 3) 다른 물건의 자리 (예: 상자 안 다른 라벨)
            message = "여기는 다른 물건 자리예요";
            return false;
        }

        // 4) 가까이 놓쳤을 때 방향 힌트 (스냅 오차 밖, 힌트 거리 안)
        if (best != null && bestDist <= hintRange)
            message = DirectionHint(landing, rotation, best, posTol);
        return false;
    }

    /// <summary>
    /// 놓친 자리 쪽 힌트. 위치가 스냅 오차 안이면 회전 힌트, 밖이면 "조금 왼쪽" 같은 방향 힌트
    /// </summary>
    string DirectionHint(Vector3 landing, Quaternion rotation, PlacementSlot slot, float posTol)
    {
        Vector3 delta = slot.transform.position - landing;
        if (delta.magnitude <= posTol)
        {
            float err = slot.RotationError(rotation);
            return err > 60f ? "방향을 돌려 주세요 (휠)" : "조금만 돌려 주세요 (휠)";
        }

        Vector3 right = transform.right; right.y = 0f; right.Normalize();
        Vector3 forward = transform.forward; forward.y = 0f; forward.Normalize();
        float x = Vector3.Dot(delta, right);
        float z = Vector3.Dot(delta, forward);
        float y = delta.y;

        float ax = Mathf.Abs(x), az = Mathf.Abs(z), ay = Mathf.Abs(y);
        if (ay >= ax && ay >= az) return y > 0f ? "조금 위쪽" : "조금 아래쪽";
        if (ax >= az) return x > 0f ? "조금 오른쪽" : "조금 왼쪽";
        return z > 0f ? "조금 안쪽" : "조금 앞쪽";
    }
}
