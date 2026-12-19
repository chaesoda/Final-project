using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 장난 1: 가구 위 물건을 앞발로 툭 쳐서 떨어뜨린다.
/// 슬롯에 맞춰 둔 물건도 빠지므로 정리 개수가 줄어든다. 수습 = 주워서 다시 놓기.
/// 배송 상자 안의 물건은 건드리지 않는다.
/// </summary>
public class PrankKnockItem : PrankAction
{
    [Tooltip("이 높이(m)보다 위에 있는 물건만 노린다 (바닥에 있는 건 떨어뜨릴 수 없으니까)")]
    [SerializeField] float minHeight = 0.3f;
    [SerializeField] float pushImpulse = 0.7f;
    [SerializeField] float liftImpulse = 0.5f;
    [Tooltip("tick 0~1 중 앞발을 휘두르는 순간")]
    [SerializeField, Range(0f, 1f)] float swatAt = 0.35f;

    Grabbable[] items;
    Grabbable target;
    bool swatted;
    readonly List<Grabbable> candidates = new();

    void Start() => items = FindObjectsByType<Grabbable>(FindObjectsSortMode.None);

    public override Vector3 LookPoint => target != null ? target.transform.position : transform.position;

    bool IsCandidate(Grabbable g)
    {
        if (g == null || g.CurrentState == Grabbable.State.Held) return false;
        if (g.transform.position.y < minHeight) return false;
        if (g.GetComponentInParent<BoxContainer>() != null) return false;
        if (g.Slot != null && g.Slot.GetComponentInParent<BoxContainer>() != null) return false;
        return true;
    }

    public override bool CanExecute(CatBrain cat)
    {
        if (items == null) return false;
        foreach (var g in items) if (IsCandidate(g)) return true;
        return false;
    }

    public override bool TryGetApproachPoint(CatBrain cat, out Vector3 point)
    {
        candidates.Clear();
        foreach (var g in items) if (IsCandidate(g)) candidates.Add(g);

        // 무작위 순서로 시도해서 다가갈 수 있는 첫 물건
        for (int tries = 0; tries < candidates.Count; tries++)
        {
            var g = candidates[Random.Range(0, candidates.Count)];
            Vector3 p = g.transform.position + TowardRoomCenter(g.transform.position) * 0.3f;
            if (SampleFloor(cat, p, 0.8f, out point))
            {
                target = g;
                return true;
            }
        }
        point = default;
        return false;
    }

    public override bool StillValid(CatBrain cat) => IsCandidate(target);

    public override void Begin(CatBrain cat) => swatted = false;

    public override void Tick(CatBrain cat, float t01)
    {
        if (swatted || t01 < swatAt) return;
        swatted = true;
        if (!IsCandidate(target)) return;

        // 고양이는 방 쪽에 서 있으므로, 앞발로 끌어당기듯 고양이 쪽(가구 앞 가장자리 밖)으로 떨어뜨린다.
        // 반대 방향으로 밀면 벽에 막혀 가구 위에 그대로 남는다.
        Vector3 dir = cat.transform.position - target.transform.position;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : cat.transform.forward;
        target.Knock(dir * pushImpulse + Vector3.up * liftImpulse);
    }

    public override void End(CatBrain cat) => target = null;
}
