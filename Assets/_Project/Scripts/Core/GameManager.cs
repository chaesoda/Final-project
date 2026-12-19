using System;
using UnityEngine;

/// <summary>
/// 클리어 흐름과 점수 계산.
/// 진행 중 → (청소 100% + 정리 슬롯 전부) 준비 완료 → 커튼 열기 연출(CurtainFinale) → 클리어 화면.
/// 준비 완료는 조건이 된 뒤 잠깐 기다렸다가(스냅·토스트 연출) 켜고, 고양이 장난으로 조건이 깨지면 다시 꺼진다.
/// 점수 = 청소 55 × 진행률 + 정리 45 × (딱 맞게 + 대충 놓음 × 0.5) / 전체 물건 수
/// 별 = 클리어 ★, 70점 이상 ★★, 90점 이상 ★★★
/// </summary>
public class GameManager : MonoBehaviour
{
    public const int CleanMax = 55, ArrangeMax = 45;
    public const int TwoStarScore = 70, ThreeStarScore = 90;

    public enum Phase { Playing, Ready, Finale, Cleared }

    [Tooltip("조건이 된 뒤 '커튼을 열어 주세요'까지 기다리는 시간 (초)")]
    [SerializeField] float readyDelay = 1.2f;
    [SerializeField] CatBrain cat;

    public struct Result
    {
        public float progress;   // 0~1
        public int exact, rough, total;
        public int cleanScore, arrangeScore, score, stars;
    }

    public Phase Current { get; private set; }
    public bool IsReady => Current == Phase.Ready;
    public bool IsCleared => Current == Phase.Cleared;

    /// <summary>준비 완료가 켜지거나(true) 꺼질 때(false)</summary>
    public event Action<bool> ReadyChanged;
    public event Action<Result> Cleared;

    float conditionSince = -1f;

    void Awake()
    {
        if (cat == null) cat = FindFirstObjectByType<CatBrain>();
    }

    void Update()
    {
        if (Current != Phase.Playing && Current != Phase.Ready) return;

        bool met = ConditionMet();
        if (!met) conditionSince = -1f;
        else if (conditionSince < 0f) conditionSince = Time.time;

        bool ready = met && Time.time - conditionSince >= readyDelay;
        if (ready == IsReady) return;

        Current = ready ? Phase.Ready : Phase.Playing;
        if (cat != null) cat.Calm = ready; // 다 정리된 방을 커튼 열기 전에 다시 어지르지 않게
        ReadyChanged?.Invoke(ready);
    }

    static bool ConditionMet()
    {
        int total = PlacementSlot.TotalCount;
        return ZoneProgress.All.Count > 0 && ZoneProgress.OverallProgress >= 0.999f &&
               total > 0 && PlacementSlot.PlacedCount == total;
    }

    /// <summary>커튼 열기 연출 시작 (준비 완료일 때만)</summary>
    public bool BeginFinale()
    {
        if (Current != Phase.Ready) return false;
        Current = Phase.Finale;
        return true;
    }

    /// <summary>연출이 끝나면 부른다 → 클리어 화면</summary>
    public void CompleteFinale()
    {
        if (Current == Phase.Cleared) return;
        Current = Phase.Cleared;
        Cleared?.Invoke(Calculate());
    }

    public static Result Calculate()
    {
        var r = new Result
        {
            progress = ZoneProgress.OverallProgress,
            total = PlacementSlot.TotalCount,
            exact = PlacementSlot.ExactCount,
        };
        r.rough = PlacementSlot.PlacedCount - r.exact;
        r.cleanScore = Mathf.RoundToInt(CleanMax * r.progress);
        r.arrangeScore = r.total > 0 ? Mathf.RoundToInt(ArrangeMax * (r.exact + r.rough * 0.5f) / r.total) : ArrangeMax;
        r.score = r.cleanScore + r.arrangeScore;
        r.stars = r.score >= ThreeStarScore ? 3 : r.score >= TwoStarScore ? 2 : 1;
        return r;
    }

#if UNITY_EDITOR
    /// <summary>테스트용: 조건과 상관없이 클리어 화면을 띄운다</summary>
    [ContextMenu("Force Clear (테스트)")]
    public void ForceClear() => CompleteFinale();
#endif
}
