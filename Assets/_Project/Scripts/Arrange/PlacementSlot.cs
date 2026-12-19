using System.Collections.Generic;
using UnityEngine;

public enum RotationRule
{
    Exact,    // 방향이 정확해야 함 (책 등이 방 쪽을 봐야 함)
    Flip180,  // 앞뒤가 같은 물건 (리모컨, 쿠션)
    Any,      // 방향 상관없음 (머그컵)
}

/// <summary>
/// 물건이 들어갈 자리. 피벗 = 물건 바닥 중앙이 놓일 위치, 회전(Y) = 물건이 향할 방향.
/// - 지정 위치: acceptId만 맞으면 된다 (order = 0)
/// - 순서 배치: acceptId와 order가 모두 맞아야 한다 (책 1·2·3)
/// 자리 표시(ghost)는 맞는 물건을 들고 가까이 오거나 힌트를 누르면 보인다.
/// </summary>
public class PlacementSlot : MonoBehaviour
{
    [SerializeField] string acceptId = "Item";
    [Tooltip("0이면 순서 없음")]
    [SerializeField] int order;
    [SerializeField] RotationRule rotationRule = RotationRule.Exact;
    [Tooltip("자리 표시용 반투명 모형")]
    [SerializeField] Transform ghost;
    [SerializeField] float ghostShowDistance = 2.5f;

    static readonly List<PlacementSlot> all = new();
    public static IReadOnlyList<PlacementSlot> All => all;

    public string AcceptId => acceptId;
    public int Order => order;
    public Grabbable Occupant { get; private set; }
    public bool IsOccupied => Occupant != null;
    /// <summary>스냅할 때 오차가 아주 작았는지 (클리어 점수의 "딱 맞게")</summary>
    public bool PlacedExactly { get; private set; }

    Vector3 ghostBaseScale;

    void Awake()
    {
        if (ghost != null)
        {
            ghostBaseScale = ghost.localScale;
            ghost.gameObject.SetActive(false);
        }
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    public bool MatchesId(Grabbable item) => item != null && item.ItemId == acceptId;
    public bool OrderMatches(Grabbable item) => order == 0 || item.Order == order;
    public bool Accepts(Grabbable item) => MatchesId(item) && OrderMatches(item);

    /// <summary>물건의 Y 회전이 이 자리와 몇 도 어긋났는지</summary>
    public float RotationError(Quaternion itemRotation)
    {
        if (rotationRule == RotationRule.Any) return 0f;
        float delta = Mathf.Abs(Mathf.DeltaAngle(itemRotation.eulerAngles.y, transform.eulerAngles.y));
        if (rotationRule == RotationRule.Flip180) delta = Mathf.Min(delta, 180f - delta);
        return delta;
    }

    /// <summary>스냅할 때 쓸 최종 회전 (Flip180이면 가까운 쪽, Any면 현재 Y 회전 유지)</summary>
    public Quaternion SnapRotation(Quaternion itemRotation)
    {
        float slotYaw = transform.eulerAngles.y;
        float itemYaw = itemRotation.eulerAngles.y;
        if (rotationRule == RotationRule.Any) return Quaternion.Euler(0f, itemYaw, 0f);
        if (rotationRule == RotationRule.Flip180 && Mathf.Abs(Mathf.DeltaAngle(itemYaw, slotYaw)) > 90f) slotYaw += 180f;
        return Quaternion.Euler(0f, slotYaw, 0f);
    }

    public void SetOccupant(Grabbable item)
    {
        Occupant = item;
        if (item == null) PlacedExactly = false;
    }

    public void SetAccuracy(bool exact) => PlacedExactly = exact && IsOccupied;

    void Update()
    {
        if (ghost == null) return;

        var held = GrabController.Held;
        bool near = held != null && Accepts(held) &&
                    Vector3.Distance(held.transform.position, transform.position) < ghostShowDistance;
        bool show = !IsOccupied && (near || HintState.Active);
        if (ghost.gameObject.activeSelf != show) ghost.gameObject.SetActive(show);
        if (show) ghost.localScale = ghostBaseScale * (1f + Mathf.Sin(Time.time * 4f) * 0.03f);
    }

    // ---- 전체 정리 상태 -------------------------------------------------------

    public static int PlacedCount
    {
        get
        {
            int n = 0;
            foreach (var s in all) if (s.IsOccupied) n++;
            return n;
        }
    }

    public static int TotalCount => all.Count;

    public static int ExactCount
    {
        get
        {
            int n = 0;
            foreach (var s in all) if (s.IsOccupied && s.PlacedExactly) n++;
            return n;
        }
    }
}
