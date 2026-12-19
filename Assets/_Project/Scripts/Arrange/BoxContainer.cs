using System;
using UnityEngine;

/// <summary>
/// 배송 상자. 안쪽 바닥에 라벨(색 스티커) 슬롯 3개가 있고, 물건마다 같은 색 스티커가 붙어 있다.
/// 세 칸이 다 차면 덮개가 차례로 닫히고(짧은 덮개 → 긴 덮개) "포장 완료".
/// 물건을 다시 꺼내면 덮개가 열린다.
/// </summary>
public class BoxContainer : MonoBehaviour
{
    [SerializeField] PlacementSlot[] slots;
    [Tooltip("먼저 닫히는 짧은 덮개 2개, 그다음 긴 덮개 2개 순서로 넣는다")]
    [SerializeField] Transform[] flaps;
    [Tooltip("열렸을 때 바깥으로 젖혀지는 각도")]
    [SerializeField] float openAngle = 115f;
    [SerializeField] float closeSpeed = 1.5f;

    public bool IsPacked { get; private set; }
    public event Action Packed;

    Quaternion[] closedRot;
    float close01;

    void Awake()
    {
        closedRot = new Quaternion[flaps.Length];
        for (int i = 0; i < flaps.Length; i++) closedRot[i] = flaps[i].localRotation;
        ApplyFlaps();
    }

    void Update()
    {
        bool packed = slots.Length > 0;
        foreach (var s in slots) if (s == null || !s.IsOccupied) { packed = false; break; }
        if (packed && !IsPacked) Packed?.Invoke();
        IsPacked = packed;

        float target = packed ? 1f : 0f;
        if (Mathf.Approximately(close01, target)) return;
        close01 = Mathf.MoveTowards(close01, target, closeSpeed * Time.deltaTime);
        ApplyFlaps();
    }

    void ApplyFlaps()
    {
        int half = flaps.Length / 2;
        for (int i = 0; i < flaps.Length; i++)
        {
            // 앞 절반(짧은 덮개)은 0~0.5 구간, 뒤 절반(긴 덮개)은 0.5~1 구간에 닫힌다
            float local = i < half ? Mathf.Clamp01(close01 * 2f) : Mathf.Clamp01(close01 * 2f - 1f);
            float e = local * local * (3f - 2f * local); // smoothstep
            // 경첩은 로컬 X축. 닫힘 = 안쪽으로 평평, 열림 = 위·바깥으로 젖힘
            flaps[i].localRotation = closedRot[i] * Quaternion.Euler(-openAngle * (1f - e), 0f, 0f);
        }
    }
}
