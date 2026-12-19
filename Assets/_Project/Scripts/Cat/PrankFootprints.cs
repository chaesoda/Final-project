using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 장난 2: 바닥을 우다다 달리며 발자국 4개를 남긴다.
/// 발자국 = 얼룩(스펀지) 1점짜리 4개 → 4 × 2초 = 8초면 수습된다.
/// </summary>
public class PrankFootprints : PrankAction
{
    [Tooltip("비활성 상태로 씬에 둔 발자국 원본 (Cleanable, 얼룩)")]
    [SerializeField] Cleanable footprintTemplate;
    [Tooltip("발자국을 찍는 높이 (m). 러그 윗면 0.012보다 높아야 러그 밑에 묻히지 않는다")]
    [SerializeField] float printHeight = 0.016f;
    [SerializeField] int count = 4;
    [SerializeField] float pathLength = 1.6f;
    [SerializeField] float minPathLength = 0.9f;
    [Tooltip("왼발·오른발 좌우 간격의 절반")]
    [SerializeField] float stride = 0.05f;
    [SerializeField] float runSpeed = 1.6f;

    Vector3 start, end;
    int spawned;
    readonly List<Cleanable> batch = new();
    bool messActive;

    public override Vector3 LookPoint => end;

    public override bool CanExecute(CatBrain cat) => footprintTemplate != null && !messActive;

    public override bool TryGetApproachPoint(CatBrain cat, out Vector3 point)
    {
        for (int i = 0; i < 10; i++)
        {
            if (!cat.TryRandomFloorPoint(out start)) break;
            float angle = Random.Range(0f, 360f);
            Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
            Vector3 goal = start + dir * pathLength;
            // 벽·가구에 막히면 거기까지만
            end = NavMesh.Raycast(start, goal, out var hit, NavMesh.AllAreas) ? hit.position : goal;
            if (Vector3.Distance(start, end) >= minPathLength)
            {
                point = start;
                return true;
            }
        }
        point = default;
        return false;
    }

    public override void Begin(CatBrain cat)
    {
        spawned = 0;
        batch.Clear();
        cat.MoveTo(end, runSpeed);
    }

    public override void Tick(CatBrain cat, float t01)
    {
        // 2초 중 앞쪽 90% 동안 고르게 찍는다
        while (spawned < count && t01 >= (spawned + 0.5f) / count * 0.9f)
        {
            var t = cat.transform;
            float side = spawned % 2 == 0 ? -1f : 1f;
            Vector3 pos = t.position + t.right * side * stride;
            pos.y = printHeight; // 러그(윗면 0.012m, 콜라이더 없음) 위로 지나가도 묻히지 않게
            var print = Instantiate(footprintTemplate, pos, Quaternion.Euler(0f, t.eulerAngles.y, 0f));
            print.gameObject.name = $"Footprint_{spawned + 1}";
            print.gameObject.SetActive(true);
            batch.Add(print);
            spawned++;
        }
    }

    public override void End(CatBrain cat)
    {
        if (batch.Count == 0) return;
        var zone = ZoneProgress.FindNearest(batch[batch.Count / 2].transform.position);
        if (zone == null) return;
        messActive = true;
        zone.AddMess(batch, () => messActive = false);
    }
}
