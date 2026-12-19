using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// 마무리 연출: 커튼 열기 (UI_Spec.md 4-1).
/// 1. GameManager가 준비 완료가 되면 토스트 "마지막으로 커튼을 열어 주세요" + 커튼 가장자리 반짝임
/// 2. 커튼을 조준하면 "[E] 커튼 열기" (조준 안내는 UIHud가 IsAimed를 보고 띄운다)
/// 3. E → 약 3초: 커튼이 양옆으로 열림(ease-out), 노을빛 0 → 목표, 환경광 올림, Volume Closed → Open 교차,
///    고양이가 햇빛 드는 자리로 가서 앉음, HUD 서서히 숨김
/// 4. 끝나면 GameManager.CompleteFinale() → 클리어 화면
/// 커튼이 닫힌 동안(플레이 중)은 노을빛을 끄고 '아늑한 저녁' 밝기로 둔다.
/// </summary>
public class CurtainFinale : MonoBehaviour
{
    [Header("참조")]
    [SerializeField] GameManager game;
    [SerializeField] UIHud hud;
    [SerializeField] CatBrain cat;
    [Tooltip("커튼 피벗 (바깥쪽 끝). 자식 Fold_n(주름 판)을 피벗 쪽으로 모아 걷는다. 주름이 없으면(모델 교체) X 크기를 줄인다")]
    [SerializeField] Transform curtainL, curtainR;
    [Tooltip("준비 완료일 때 켜는 반짝임들")]
    [SerializeField] Transform[] sparkles;
    [SerializeField] Light sun;
    [SerializeField] Volume closedVolume, openVolume;
    [Tooltip("고양이가 앉을 햇빛 드는 바닥 지점")]
    [SerializeField] Transform catSunSpot;
    [Tooltip("앉은 고양이가 바라볼 곳 (창)")]
    [SerializeField] Transform catLookAt;

    [Header("연출")]
    [Tooltip("전체 연출 시간 (초)")]
    [SerializeField] float duration = 3f;
    [Tooltip("커튼이 다 열리는 시점 (전체 시간에 대한 비율)")]
    [Range(0.2f, 1f)] [SerializeField] float curtainPortion = 0.6f;
    [Tooltip("열렸을 때 커튼 폭 비율 (1 = 닫힘 그대로)")]
    [Range(0.05f, 1f)] [SerializeField] float openWidth = 0.4f;
    [Tooltip("열릴 때 주름을 더 꺾는 각도 (모일수록 주름이 깊어짐)")]
    [SerializeField] float openFoldAngle = 30f;
    [Tooltip("커튼 조준 거리 (m). 방 가운데에서도 닿게")]
    [SerializeField] float aimRange = 4.5f;

    [Header("카메라: 커튼을 열면 뒤로 빠져 고양이가 창가로 걸어오는 걸 보여 줌")]
    [SerializeField] bool pullBackCamera = true;
    [Tooltip("뒤로 빠진 카메라 위치 (월드). 방 앞쪽 벽 가까이, 눈높이보다 조금 위")]
    [SerializeField] Vector3 wideShotPosition = new(0.1f, 1.75f, -2.25f);
    [Tooltip("뒤로 빠진 카메라가 바라볼 곳 (창과 고양이 자리 사이)")]
    [SerializeField] Vector3 wideShotLookAt = new(-0.1f, 0.75f, 1.4f);
    [Tooltip("카메라가 뒤로 빠지는 시간 (초)")]
    [SerializeField] float cameraMoveDuration = 3f;
    [Tooltip("커튼이 다 열린 뒤 고양이가 창가에 앉기를 기다리는 최대 시간 (초)")]
    [SerializeField] float catWaitTimeout = 8f;
    [Tooltip("고양이가 앉은 뒤 클리어 화면까지 (초)")]
    [SerializeField] float holdAfterCatSits = 1.5f;

    [Header("조명")]
    [Tooltip("커튼이 닫힌 동안 노을빛 세기")]
    [SerializeField] float sunClosedIntensity = 0f;
    [Tooltip("커튼을 연 뒤 노을빛 세기")]
    [SerializeField] float sunOpenIntensity = 1.6f;
    [SerializeField] Color sunOpenColor = new(1f, 0.706f, 0.541f); // #FFB48A
    [Tooltip("환경광 배율 (빌더가 정한 값 기준). 닫힘 / 열림 (명세: 1.5~2배)")]
    [SerializeField] float ambientClosedScale = 1f;
    [SerializeField] float ambientOpenScale = 1.75f;

    [Header("후처리 Volume Weight")]
    [Range(0f, 1f)] [SerializeField] float closedWeightWhenOpen = 0f;
    [Range(0f, 1f)] [SerializeField] float openWeightWhenOpen = 1f;

    public bool IsAimed { get; private set; }
    public bool IsOpening { get; private set; }
    public bool IsOpen { get; private set; }

    InputAction openAction;
    Color ambSky, ambEquator, ambGround;
    Vector3 scaleL, scaleR;
    Transform camT;
    Vector3 camLocalPos;
    Quaternion camLocalRot;
    bool cameraOverridden;

    struct Fold { public Transform t; public Vector3 pos; public Quaternion rot; public float sign; }
    Fold[] folds = new Fold[0];

    void Awake()
    {
        if (game == null) game = FindFirstObjectByType<GameManager>();
        if (hud == null) hud = FindFirstObjectByType<UIHud>();
        if (cat == null) cat = FindFirstObjectByType<CatBrain>();
        openAction = new InputAction("OpenCurtain", InputActionType.Button, "<Keyboard>/e");

        ambSky = RenderSettings.ambientSkyColor;
        ambEquator = RenderSettings.ambientEquatorColor;
        ambGround = RenderSettings.ambientGroundColor;
        if (curtainL != null) scaleL = curtainL.localScale;
        if (curtainR != null) scaleR = curtainR.localScale;
        var list = new System.Collections.Generic.List<Fold>();
        foreach (var c in new[] { curtainL, curtainR })
        {
            if (c == null) continue;
            foreach (Transform t in c)
                if (t.name.StartsWith("Fold_"))
                {
                    float y = t.localEulerAngles.y;
                    list.Add(new Fold { t = t, pos = t.localPosition, rot = t.localRotation, sign = y > 180f ? -1f : 1f });
                }
        }
        folds = list.ToArray();
        ApplyState(0f, 0f);
        SetSparkles(false);
    }

    void OnEnable()
    {
        openAction.Enable();
        if (game != null) game.ReadyChanged += OnReadyChanged;
    }

    void OnDisable()
    {
        openAction.Disable();
        if (game != null) game.ReadyChanged -= OnReadyChanged;
    }

    void OnDestroy()
    {
        openAction.Dispose();
        // 씬을 나갈 때 환경광을 빌더 값으로 되돌린다 (RenderSettings는 씬 밖에서도 남아 보일 수 있다)
        RenderSettings.ambientSkyColor = ambSky;
        RenderSettings.ambientEquatorColor = ambEquator;
        RenderSettings.ambientGroundColor = ambGround;
    }

    void OnReadyChanged(bool ready)
    {
        SetSparkles(ready);
        if (ready && hud != null) hud.ShowToast("마지막으로 커튼을 열어 주세요", 4f);
    }

    void Update()
    {
        // 클리어 화면을 '방 둘러보기'로 닫아 조작이 돌아오면 카메라도 플레이어 눈으로
        if (cameraOverridden && IsOpen && !PlayerController.InputBlocked) RestoreCamera();

        IsAimed = !IsOpening && !IsOpen && AimingAtCurtain();
        if (game != null && game.IsReady) AnimateSparkles();

        bool locked = UnityEngine.Cursor.lockState == CursorLockMode.Locked;
        if (IsAimed && locked && game != null && game.IsReady && GrabController.Held == null &&
            openAction.WasPressedThisFrame())
            StartCoroutine(Open());
    }

    bool AimingAtCurtain()
    {
        var cam = Camera.main;
        if (cam == null || GrabController.Held != null) return false;
        if (!Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, aimRange,
                             Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
        var t = hit.collider.transform;
        return (curtainL != null && t.IsChildOf(curtainL)) || (curtainR != null && t.IsChildOf(curtainR));
    }

    /// <summary>테스트·디버그용: 조건과 상관없이 바로 연출을 시작한다</summary>
    [ContextMenu("Open Now (테스트)")]
    public void OpenNow()
    {
        if (!IsOpening && !IsOpen) StartCoroutine(Open(force: true));
    }

    IEnumerator Open(bool force = false)
    {
        // 준비 완료일 때만 시작 (테스트용 OpenNow는 조건 없이)
        if (game != null && !game.BeginFinale() && !force) yield break;
        IsOpening = true;
        Sfx.Curtain();
        SetSparkles(false);
        PlayerController.InputBlocked = true; // 연출을 보는 동안 시점을 고정
        SetInteractions(false);                // 손 도구를 숨기고 도구·집기·쓰다듬기 끔
        if (pullBackCamera) StartCoroutine(PullBackCamera());
        if (cat != null && catSunSpot != null)
            cat.GoSunbathe(catSunSpot.position, catLookAt != null ? catLookAt.position : catSunSpot.position + Vector3.forward);

        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            float u = t / duration;
            float curtain = EaseOut(Mathf.Clamp01(u / curtainPortion));
            ApplyState(curtain, Mathf.SmoothStep(0f, 1f, u));
            if (hud != null) hud.SetOpacity(1f - Mathf.Clamp01(u / 0.5f)); // 앞 절반 동안 HUD를 흐리게
            yield return null;
        }
        ApplyState(1f, 1f);
        if (hud != null) hud.SetOpacity(0f);
        IsOpening = false;
        IsOpen = true;

        // 고양이가 창가에 걸어와 앉을 때까지 (장난 중이었거나 길이 막혀도 최대 catWaitTimeout초)
        for (float w = 0f; cat != null && !cat.IsSunbathing && w < catWaitTimeout; w += Time.deltaTime)
            yield return null;
        yield return new WaitForSeconds(holdAfterCatSits);

        if (game != null) game.CompleteFinale(); // 클리어 화면. '방 둘러보기'로 닫으면 카메라를 플레이어 눈으로 되돌림
        else { RestoreCamera(); PlayerController.InputBlocked = false; SetInteractions(true); }
    }

    static void SetInteractions(bool on)
    {
        var tool = FindFirstObjectByType<ToolController>();
        if (tool != null) { tool.Suppressed = !on; tool.enabled = on; }
        var grab = FindFirstObjectByType<GrabController>();
        if (grab != null) grab.enabled = on;
        var pet = FindFirstObjectByType<PetInteraction>();
        if (pet != null) pet.enabled = on;
    }

    /// <summary>플레이어 눈에서 방 뒤쪽 넓은 화면으로 부드럽게 빠진다 (카메라는 플레이어 자식이라 월드 좌표로 옮김)</summary>
    IEnumerator PullBackCamera()
    {
        var cam = Camera.main;
        if (cam == null) yield break;
        camT = cam.transform;
        camLocalPos = camT.localPosition;
        camLocalRot = camT.localRotation;
        cameraOverridden = true;

        Vector3 fromPos = camT.position;
        Quaternion fromRot = camT.rotation;
        Quaternion toRot = Quaternion.LookRotation(wideShotLookAt - wideShotPosition);
        for (float t = 0f; t < cameraMoveDuration; t += Time.deltaTime)
        {
            float e = Mathf.SmoothStep(0f, 1f, t / cameraMoveDuration);
            camT.SetPositionAndRotation(Vector3.Lerp(fromPos, wideShotPosition, e), Quaternion.Slerp(fromRot, toRot, e));
            yield return null;
        }
        camT.SetPositionAndRotation(wideShotPosition, toRot);
    }

    /// <summary>카메라를 플레이어 눈으로 되돌린다</summary>
    void RestoreCamera()
    {
        if (!cameraOverridden || camT == null) return;
        camT.localPosition = camLocalPos;
        camT.localRotation = camLocalRot;
        cameraOverridden = false;
    }

    /// <summary>curtain01: 커튼 열림 정도, light01: 조명·후처리 전환 정도</summary>
    void ApplyState(float curtain01, float light01)
    {
        float width = Mathf.Lerp(1f, openWidth, curtain01);
        if (folds.Length > 0)
        {
            // 주름 판을 바깥쪽 끝으로 모으고 더 꺾는다 (판 크기는 그대로라 진짜 커튼처럼 겹쳐 쌓인다)
            foreach (var f in folds)
            {
                f.t.localPosition = new Vector3(f.pos.x * width, f.pos.y, f.pos.z);
                f.t.localRotation = f.rot * Quaternion.Euler(0f, f.sign * openFoldAngle * curtain01, 0f);
            }
        }
        else
        {
            if (curtainL != null) curtainL.localScale = new Vector3(scaleL.x * width, scaleL.y, scaleL.z);
            if (curtainR != null) curtainR.localScale = new Vector3(scaleR.x * width, scaleR.y, scaleR.z);
        }

        if (sun != null)
        {
            sun.intensity = Mathf.Lerp(sunClosedIntensity, sunOpenIntensity, light01);
            sun.color = sunOpenColor;
            // 끄지 말 것: 메인 Directional Light를 끄면 반투명 Lit 얼룩이 청록 사각형으로 깨져 보인다 (세기 0으로만)
            sun.enabled = true;
        }

        float amb = Mathf.Lerp(ambientClosedScale, ambientOpenScale, light01);
        RenderSettings.ambientSkyColor = ambSky * amb;
        RenderSettings.ambientEquatorColor = ambEquator * amb;
        RenderSettings.ambientGroundColor = ambGround * amb;

        if (closedVolume != null) closedVolume.weight = Mathf.Lerp(1f, closedWeightWhenOpen, light01);
        if (openVolume != null) openVolume.weight = Mathf.Lerp(0f, openWeightWhenOpen, light01);
    }

    static float EaseOut(float x) => 1f - (1f - x) * (1f - x) * (1f - x);

    void SetSparkles(bool on)
    {
        if (sparkles == null) return;
        foreach (var s in sparkles) if (s != null) s.gameObject.SetActive(on);
    }

    void AnimateSparkles()
    {
        if (sparkles == null) return;
        float t = Time.time;
        for (int i = 0; i < sparkles.Length; i++)
        {
            var s = sparkles[i];
            if (s == null || s.TryGetComponent<DirtSparkle>(out _)) continue; // 후광·별 표시는 스스로 움직임
            float p = t + i * 0.7f;
            s.localRotation = Quaternion.Euler(45f, p * 120f, 45f);
            s.localScale = Vector3.one * (0.07f + Mathf.Sin(p * 6f) * 0.02f);
        }
    }
}
