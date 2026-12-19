using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 방의 한 구역(소파 주변, 책장, TV 앞 …)의 청소 진행률.
/// 기본 더러움: 자식 Cleanable을 자동으로 모은다. 진행률 = 지운 점수 / 전체 점수.
/// 장난 더러움(발자국, 흙): AddMess로 '묶음' 단위로 등록한다. 총점에 더하지 않고
///   벌점 = 최대 손실(6%) × 남은 양 / 묶음 전체 로 빼서, 장난 때문에 진행률이 크게 무너지지 않게 한다.
///   묶음이 다 지워지면 콜백을 부르고 오브젝트를 정리한다.
/// </summary>
public class ZoneProgress : MonoBehaviour
{
    [SerializeField] string displayName = "구역";
    [SerializeField] StageData data;

    static readonly List<ZoneProgress> all = new();
    /// <summary>씬에 있는 모든 구역 (UI, GameManager에서 사용)</summary>
    public static IReadOnlyList<ZoneProgress> All => all;

    readonly List<Cleanable> cleanables = new();
    public IReadOnlyList<Cleanable> Cleanables => cleanables;

    class MessBatch
    {
        public List<Cleanable> items;
        public float totalPoints;
        public Action onCleaned;
    }
    readonly List<MessBatch> messes = new();

    public string DisplayName => displayName;
    public float TotalPoints { get; private set; }
    public float CleanedPoints { get; private set; }
    /// <summary>장난 때문에 깎인 진행률 (0 ~ 최대 손실)</summary>
    public float MessPenalty { get; private set; }
    /// <summary>0 ~ 1. 지울 것이 없으면 1.</summary>
    public float Progress => Mathf.Clamp01((TotalPoints <= 0f ? 1f : CleanedPoints / TotalPoints) - MessPenalty);
    public bool IsComplete => Progress >= 0.999f;

    public event Action<ZoneProgress> Changed;

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();
        foreach (var c in GetComponentsInChildren<Cleanable>(true)) Register(c);
    }

    void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    void OnDisable() { all.Remove(this); }

    public void Register(Cleanable c)
    {
        if (c == null || cleanables.Contains(c)) return;
        cleanables.Add(c);
        c.Zone = this;
        c.Changed += OnCleanableChanged;
        Recalculate();
    }

    public void Unregister(Cleanable c)
    {
        if (!cleanables.Remove(c)) return;
        c.Changed -= OnCleanableChanged;
        if (c.Zone == this) c.Zone = null;
        Recalculate();
    }

    /// <summary>장난으로 생긴 더러움 묶음을 등록한다. 다 지워지면 onCleaned를 부른다.</summary>
    public void AddMess(IList<Cleanable> batch, Action onCleaned = null)
    {
        if (batch == null || batch.Count == 0) return;
        var mess = new MessBatch { items = new List<Cleanable>(batch), onCleaned = onCleaned };
        foreach (var c in mess.items)
        {
            c.Zone = this;
            c.Changed += OnMessChanged;
            mess.totalPoints += c.Points;
        }
        messes.Add(mess);
        Recalculate();
    }

    void OnCleanableChanged(Cleanable _) => Recalculate();

    void OnMessChanged(Cleanable _)
    {
        // 다 지워진 묶음은 정리한다
        for (int i = messes.Count - 1; i >= 0; i--)
        {
            var mess = messes[i];
            bool allClean = true;
            foreach (var c in mess.items) if (!c.IsClean) { allClean = false; break; }
            if (!allClean) continue;

            messes.RemoveAt(i);
            foreach (var c in mess.items)
            {
                c.Changed -= OnMessChanged;
                Destroy(c.gameObject, 1f); // 사라지는 연출이 끝난 뒤
            }
            mess.onCleaned?.Invoke();
        }
        Recalculate();
    }

    void Recalculate()
    {
        float total = 0f, cleaned = 0f;
        foreach (var c in cleanables)
        {
            total += c.Points;
            cleaned += c.CleanedPoints;
        }
        TotalPoints = total;
        CleanedPoints = cleaned;

        float maxLoss = data.maxZoneProgressLoss;
        float penalty = 0f;
        foreach (var mess in messes)
        {
            float remaining = 0f;
            foreach (var c in mess.items) remaining += c.Points * c.Remaining01;
            if (mess.totalPoints > 0f) penalty += maxLoss * remaining / mess.totalPoints;
        }
        MessPenalty = Mathf.Min(maxLoss, penalty);

        Changed?.Invoke(this);
    }

    public int RemainingCount
    {
        get
        {
            int n = 0;
            foreach (var c in cleanables) if (!c.IsClean) n++;
            foreach (var mess in messes)
                foreach (var c in mess.items) if (!c.IsClean) n++;
            return n;
        }
    }

    /// <summary>기본 더러움 중 pos에 가장 가까운 것이 속한 구역</summary>
    public static ZoneProgress FindNearest(Vector3 pos)
    {
        ZoneProgress best = null;
        float bestDist = float.MaxValue;
        foreach (var z in all)
            foreach (var c in z.cleanables)
            {
                float d = (c.transform.position - pos).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = z; }
            }
        return best;
    }

    // ---- 방 전체 ----------------------------------------------------------

    /// <summary>모든 구역을 합친 진행률 0 ~ 1 (구역 점수로 가중 평균, 장난 벌점 포함)</summary>
    public static float OverallProgress
    {
        get
        {
            float total = 0f, weighted = 0f;
            foreach (var z in all) { total += z.TotalPoints; weighted += z.Progress * z.TotalPoints; }
            return total <= 0f ? 1f : weighted / total;
        }
    }

    public static int OverallRemainingCount
    {
        get
        {
            int n = 0;
            foreach (var z in all) n += z.RemainingCount;
            return n;
        }
    }

    /// <summary>힌트: 남은 더러움을 seconds초 동안 반짝이게 한다 (무제한 사용).</summary>
    public static void ShowHint(float seconds = 5f) => HintState.Show(seconds);
}
