using UnityEngine;

/// <summary>
/// 효과음 묶음. 에셋 위치: Assets/_Project/Resources/SfxBank.asset (Sfx가 Resources.Load로 찾는다).
/// 클립은 메뉴 Cat > Generate Sound Effects 가 코드로 만들어 Assets/_Project/Audio/ 에 넣고 여기에 연결한다.
/// </summary>
[CreateAssetMenu(menuName = "Cat/Sfx Bank")]
public class SfxBank : ScriptableObject
{
    [Header("클립")]
    public AudioClip scrub;      // 먼지 털기·문지르기 (반복)
    public AudioClip dirtGone;   // 더러움 하나 지움 (톡)
    public AudioClip zoneDone;   // 구역 완료 (맑은 차임)
    public AudioClip snap;       // 물건 스냅 (경쾌한 팝)
    public AudioClip curtain;    // 커튼 열기 (부드러운 스윕)
    public AudioClip clear;      // 클리어 (짧은 멜로디)
    public AudioClip click;      // UI 버튼
    public AudioClip catMeow;    // 고양이 호기심 (울음 1)
    public AudioClip catMeow2;   // 고양이 호기심 (울음 2, 둘 중 무작위)

    [Header("사용자 녹음/준비 소리 (있으면 위 합성음 대신)")]
    public AudioClip scrubDuster; // 먼지떨이로 털 때 반복 (없으면 scrub)
    public AudioClip snapBook;    // 책을 꽂을 때
    public AudioClip snapMug;     // 머그컵을 둘 때
    public AudioClip toast;       // 팝업 (토스트 알림, 조작 방법 패널 등 정리 힌트 말풍선 외 전부) = 팝업1
    public AudioClip arrangeHint; // 정리 힌트 말풍선("조금 왼쪽" 등)에만 = 팝업2
    public AudioClip titleBgm;    // 타이틀 배경 음악 (반복)

    [Header("볼륨 (0~1, 작게)")]
    [Range(0f, 1f)] public float master = 0.5f;
    [Range(0f, 1f)] public float scrubVolume = 0.35f;
    [Range(0f, 1f)] public float catMeowVolume = 0.7f;
    [Range(0f, 1f)] public float toastVolume = 0.5f;
    [Range(0f, 1f)] public float bgmVolume = 0.35f;
}
