using UnityEngine;

/// <summary>
/// 리깅 없는 고양이를 코드로 움직인다. 파츠: 몸통, 머리, 귀 2, 꼬리, 다리 4, 눈 2.
/// 포즈마다 '목표 값'을 정하고 매 프레임 부드럽게 따라가게(지수 감쇠) 해서 포즈 전환이 자연스럽다.
/// 모든 수치는 눈으로 맞춘 초안이다.
/// </summary>
public class CatAnimator : MonoBehaviour
{
    public enum Pose { Idle, Walk, Nap, Curious, Prank, Satisfied, Petted, Sit }

    [SerializeField] Transform body, head, earL, earR, tailPivot;
    [SerializeField] Transform[] legs;   // 앞왼, 앞오, 뒤왼, 뒤오
    [SerializeField] Transform[] eyes;
    [SerializeField] float smoothing = 10f;
    [Tooltip("꼬리가 위로 서 있는 모델(AI 고양이)이면 켠다: 좌우 흔들기 = Z축, 잘 때는 뒤로 눕혀 몸 옆으로 감는다.\n끄면 회색 상자 고양이처럼 뒤로 뻗은 꼬리(흔들기 = Y축)")]
    [SerializeField] bool tailUpright;

    Pose pose;
    float speed01;
    bool alert;
    float poseTime;

    // 기본 자세
    Vector3 bodyPos, bodyScale, eyeScale;
    Quaternion bodyRot, headRot, earLRot, earRRot, tailRot;
    Quaternion[] legRot;
    Vector3[] legScale;

    // 지금 값 (부드럽게 따라가는 값)
    float sitBlend, napBlend, lunge, tailWag, earTilt, headPitch, eyeOpen = 1f, tailLift;

    void Awake()
    {
        bodyPos = body.localPosition;
        bodyScale = body.localScale;
        bodyRot = body.localRotation;
        headRot = head.localRotation;
        earLRot = earL.localRotation;
        earRRot = earR.localRotation;
        tailRot = tailPivot.localRotation;
        eyeScale = eyes.Length > 0 ? eyes[0].localScale : Vector3.one;
        legRot = new Quaternion[legs.Length];
        legScale = new Vector3[legs.Length];
        for (int i = 0; i < legs.Length; i++) { legRot[i] = legs[i].localRotation; legScale[i] = legs[i].localScale; }
    }

    /// <param name="speed01">이동 속도 0~1 (걸음 빠르기)</param>
    /// <param name="alert">호기심/장난 직전: 꼬리를 세운다</param>
    public void SetPose(Pose newPose, float speed01, bool alert)
    {
        if (newPose != pose) poseTime = 0f;
        pose = newPose;
        this.speed01 = speed01;
        this.alert = alert;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        float t = Time.time;
        poseTime += dt;
        float k = 1f - Mathf.Exp(-smoothing * dt);

        // ---- 포즈별 목표 값 ----
        float tNap = pose == Pose.Nap ? 1f : 0f;
        float tSit = pose == Pose.Sit ? 1f : 0f; // 햇볕 쬐며 앉기 (커튼 열기 연출)
        float tLunge = pose == Pose.Prank ? Mathf.Max(0f, Mathf.Sin(poseTime * 9f)) : 0f; // 앞발로 툭툭
        float tEar = pose switch
        {
            Pose.Curious => -15f,  // 앞으로 쫑긋
            Pose.Petted => 35f,    // 뒤로 납작 (기분 좋음)
            Pose.Nap => 25f,
            _ => 0f,
        };
        float tHead = pose switch
        {
            Pose.Nap => 25f,
            Pose.Curious => -12f,
            Pose.Prank => 15f,
            Pose.Petted => -8f,
            Pose.Sit => -10f,  // 창밖을 올려다봄
            _ => 0f,
        };
        float tEye = pose switch
        {
            Pose.Nap or Pose.Petted => 0.12f,
            Pose.Satisfied or Pose.Sit => 0.5f,
            _ => 1f,
        };
        float tTailLift = alert || pose == Pose.Curious ? 1f : pose == Pose.Nap ? -1f : 0f;

        napBlend = Mathf.Lerp(napBlend, tNap, k * 0.5f);
        sitBlend = Mathf.Lerp(sitBlend, tSit, k * 0.5f);
        lunge = Mathf.Lerp(lunge, tLunge, k * 2f);
        earTilt = Mathf.Lerp(earTilt, tEar, k);
        headPitch = Mathf.Lerp(headPitch, tHead, k);
        eyeOpen = Mathf.Lerp(eyeOpen, tEye, k);
        tailLift = Mathf.Lerp(tailLift, tTailLift, k);

        // 눈 깜빡임 (깨어 있을 때 가끔)
        float blink = eyeOpen > 0.9f && Mathf.Repeat(t, 3.7f) < 0.12f ? 0.1f : 1f;

        // ---- 몸통: 걸을 때 통통, 잘 때 낮고 숨쉬기, 쓰다듬으면 골골 떨림 ----
        bool walking = pose == Pose.Walk;
        float stepFreq = Mathf.Lerp(8f, 16f, speed01);
        float bob = walking ? Mathf.Abs(Mathf.Sin(t * stepFreq)) * 0.012f : 0f;
        float breathe = Mathf.Sin(t * (pose == Pose.Nap ? 1.6f : 2.4f)) * 0.025f;
        float purr = pose == Pose.Petted ? Mathf.Sin(t * 60f) * 0.002f : 0f;
        float hop = pose == Pose.Satisfied && poseTime < 0.4f ? Mathf.Sin(poseTime / 0.4f * Mathf.PI) * 0.05f : 0f;

        body.localPosition = bodyPos + new Vector3(purr, bob + hop - napBlend * 0.07f - sitBlend * 0.025f, lunge * 0.06f - sitBlend * 0.02f);
        body.localRotation = bodyRot * Quaternion.Euler(-sitBlend * 12f, 0f, 0f); // 앉기: 엉덩이를 내리고 앞을 든다
        body.localScale = new Vector3(
            bodyScale.x * (1f + napBlend * 0.2f),
            bodyScale.y * (1f - napBlend * 0.15f + breathe),
            bodyScale.z * (1f - napBlend * 0.2f));

        // ---- 머리, 귀, 눈 ----
        float headTilt = pose == Pose.Petted ? Mathf.Sin(t * 1.5f) * 10f : 0f;
        head.localRotation = headRot * Quaternion.Euler(headPitch, 0f, headTilt);
        earL.localRotation = earLRot * Quaternion.Euler(earTilt, 0f, 0f);
        earR.localRotation = earRRot * Quaternion.Euler(earTilt, 0f, 0f);
        foreach (var e in eyes)
            e.localScale = new Vector3(eyeScale.x, eyeScale.y * eyeOpen * blink, eyeScale.z);

        // ---- 꼬리: 호기심이면 빠르게 좌우(예고), 만족이면 느긋하게, 잘 때는 몸에 감는다 ----
        float wagSpeed = pose switch { Pose.Curious => 18f, Pose.Satisfied or Pose.Sit => 3f, Pose.Walk => 5f, _ => 2f };
        float wagAmp = pose switch { Pose.Curious => 35f, Pose.Satisfied => 25f, Pose.Nap => 0f, _ => 12f };
        tailWag = Mathf.Lerp(tailWag, Mathf.Sin(t * wagSpeed) * wagAmp, k * 2f);
        float curl = napBlend * 110f;
        if (tailUpright)
        {
            // 선 꼬리: 평소 살짝 뒤로 기울고(−15°), 호기심이면 꼿꼿이(0°), 잘 때는 뒤로 눕혀(−100°) 옆으로 감는다
            float back = tailLift >= 0f ? -15f * (1f - tailLift) : -15f + tailLift * 85f;
            tailPivot.localRotation = tailRot * Quaternion.Euler(back, napBlend * 70f, tailWag);
        }
        else
        {
            tailPivot.localRotation = tailRot * Quaternion.Euler(tailLift * 30f, tailWag + curl, 0f); // +X가 꼬리를 세운다
        }

        // ---- 다리: 대각선끼리 같이 움직이는 걸음, 잘 때는 접는다 ----
        for (int i = 0; i < legs.Length; i++)
        {
            float phase = (i == 0 || i == 3) ? 0f : Mathf.PI;
            float swing = walking ? Mathf.Sin(t * stepFreq + phase) * 30f : 0f;
            legs[i].localRotation = legRot[i] * Quaternion.Euler(swing, 0f, 0f);
            float fold = napBlend * 0.7f + (i >= 2 ? sitBlend * 0.5f : 0f); // 앉으면 뒷다리를 접는다
            legs[i].localScale = new Vector3(legScale[i].x, legScale[i].y * (1f - fold), legScale[i].z);
        }
    }
}
