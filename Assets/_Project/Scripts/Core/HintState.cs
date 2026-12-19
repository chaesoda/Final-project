using UnityEngine;

/// <summary>
/// 힌트 버튼 상태. 켜져 있는 동안 남은 더러움이 반짝이고 빈 슬롯의 자리 표시가 보인다.
/// 힌트는 무제한이다.
/// </summary>
public static class HintState
{
    public static float Until { get; private set; } = -1f;
    public static bool Active => Time.time < Until;

    public static void Show(float seconds) => Until = Time.time + seconds;
}
