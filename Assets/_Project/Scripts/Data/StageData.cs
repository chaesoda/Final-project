using UnityEngine;

/// <summary>
/// 스테이지 하나의 조정 수치를 모아 두는 ScriptableObject.
/// 코드에 숫자를 흩어 두지 않고 여기서만 바꾸도록 한다.
/// 모든 값은 플레이테스트로 검증하지 않은 초안이다.
/// </summary>
[CreateAssetMenu(menuName = "Cat/Stage Data", fileName = "StageData")]
public class StageData : ScriptableObject
{
    [Header("이동 (m/s)")]
    public float walkSpeed = 3.0f;
    public float runSpeed = 4.8f;
    public float sneakSpeed = 1.5f;

    [Header("도구")]
    [Tooltip("화면 중앙에서 도구가 닿는 거리 (m)")]
    public float toolRange = 2.0f;

    [Header("청소")]
    public int dustCount = 6;
    [Tooltip("먼지 1점을 지우는 데 걸리는 시간 (초)")]
    public float dustTimePerPoint = 0.6f;
    [Tooltip("얼룩 1점을 지우는 데 걸리는 시간 (초)")]
    public float stainTimePerPoint = 2.0f;
    [Tooltip("이 진행률(0~1)부터 남은 더러움이 반짝인다")]
    [Range(0f, 1f)] public float hintThreshold = 0.9f;

    [Header("정리 (스냅 허용 오차)")]
    [Tooltip("위치 오차 (m). 놓은 곳에서 가장 가까운 빈 슬롯이 이 안이면 판정 (2026-12-19 완화: 0.15 → 0.30)")]
    public float snapPositionTolerance = 0.30f;
    [Tooltip("회전 오차 (도). 넘으면 '돌려 주세요' (2026-12-19 완화: 15 → 35)")]
    public float snapAngleTolerance = 35f;
    [Tooltip("이 안이면 '딱 맞게', 스냅 오차 안이지만 벗어나면 '대충 놓음' (클리어 점수). 지금은 스냅 오차와 같아서 스냅되면 항상 '딱 맞게'")]
    public float exactPositionTolerance = 0.30f;
    public float exactAngleTolerance = 35f;

    [Header("고양이 상태 시간 (초)")]
    public float napDuration = 30f;
    public float curiousWarningDuration = 1.5f;
    public float prankDuration = 2f;
    public float satisfiedDuration = 5f;

    [Header("고양이 장난기 게이지 (0~100)")]
    public float mischiefPerSecond = 1.6f;
    public float mischiefAfterPrank = 20f;

    [Header("빠른 장난 모드 (테스트·플레이 영상용). 켜면 아래 값을 쓰고, 끄면 위의 기존 값")]
    [Tooltip("장난이 대략 25~30초마다 한 번 (낮잠 8 + 게이지 20→100 약 13 + 예고 1.5 + 장난 2 + 만족 3초 + 이동)")]
    public bool fastPrankMode = false;
    public float fastNapDuration = 8f;
    public float fastMischiefPerSecond = 6f;
    public float fastSatisfiedDuration = 3f;
    // 예고(curiousWarningDuration)·장난(prankDuration) 시간과 처벌 없음 규칙(손실 6%, 수습 8초)은 모드와 상관없이 같다

    /// <summary>고양이가 실제로 쓰는 값: 빠른 장난 모드면 빠른 값, 아니면 기존 값</summary>
    public float NapDuration => fastPrankMode ? fastNapDuration : napDuration;
    public float MischiefPerSecond => fastPrankMode ? fastMischiefPerSecond : mischiefPerSecond;
    public float SatisfiedDuration => fastPrankMode ? fastSatisfiedDuration : satisfiedDuration;

    [Header("장난 수습")]
    public float prankCleanupWindow = 8f;
    [Tooltip("장난 1회로 잃을 수 있는 구역 진행률 최대치 (0~1)")]
    [Range(0f, 1f)] public float maxZoneProgressLoss = 0.06f;

    [Header("쓰다듬기")]
    public float petRange = 1.5f; // 쓰다듬기는 반응만 (게이지·하트 없음)
}
