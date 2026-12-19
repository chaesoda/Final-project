using System;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 고양이 행동 순환: 낮잠(30초) → 돌아다님 → 호기심(꼬리 흔들기 1.5초 예고) → 장난(2초) → 만족(5초) → 낮잠
/// 장난기 게이지 0~100: 돌아다닐 때 초당 +1.6, 100이 되면 장난 시작, 장난 후 20, 낮잠 중 정지.
/// 쓰다듬기는 반응만 한다 (멈춰 서서 눈 감기·그르릉·귀 뒤로). 게이지는 바뀌지 않고 하트도 없다.
/// 장난을 막는 수단은 없다: 예고(꼬리 흔들기, 울음소리) 뒤 장난은 그대로 일어나고 플레이어는 흔적을 치운다.
/// 그래서 호기심(예고)·장난 중에는 쓰다듬기를 받지 않는다 (멈춰 세워서 장난을 미루지 못하게).
/// 실패·깨움은 없다. 낮잠 중에 쓰다듬어도 깨지 않는다.
/// </summary>
[RequireComponent(typeof(NavMeshAgent))]
public class CatBrain : MonoBehaviour
{
    public enum CatState { Nap, Wander, Curious, Prank, Satisfied, Sunbathe }

    [SerializeField] StageData data;
    [SerializeField] CatAnimator anim;
    [Tooltip("낮잠 자는 방석")]
    [SerializeField] Transform bed;
    [Tooltip("방석 안쪽 쿠션 높이 (m). 방석 안에 들어가면 모델을 이만큼 올린다 (빌더가 레이로 재서 넣음)")]
    [SerializeField] float bedHeight = 0f;
    [Tooltip("방석 안쪽으로 치는 반지름 (m)")]
    [SerializeField] float bedInnerRadius = 0.28f;
    [SerializeField] PrankAction[] pranks;

    [Header("이동")]
    [SerializeField] float walkSpeed = 0.8f;
    [SerializeField] float runSpeed = 1.6f;
    [Tooltip("커튼 연출 때 창가로 걸어가는 속도 (m/s)")]
    [SerializeField] float sunbatheSpeed = 1.0f;
    [SerializeField] Vector2 roomMin = new(-2.6f, -2.1f);
    [SerializeField] Vector2 roomMax = new(2.6f, 2.1f);
    [SerializeField] Vector2 idlePause = new(1f, 3f);

    [Header("게이지")]
    [SerializeField] float startMischief = 20f;

    public CatState State { get; private set; }
    public float Mischief { get; private set; }
    public PrankAction CurrentPrank { get; private set; }
    /// <summary>호기심 단계에서 목표 지점에 도착해 꼬리를 흔드는 중 (예고)</summary>
    public bool IsWarning => State == CatState.Curious && arrived;
    public bool IsBeingPetted => Time.time - lastPetTime < 0.15f;
    public bool IsNapping => State == CatState.Nap && arrived;
    /// <summary>커튼 연출: 햇빛 자리에 도착해 앉았는가</summary>
    public bool IsSunbathing => State == CatState.Sunbathe && arrived;
    public NavMeshAgent Agent => agent;
    /// <summary>방이 다 정리돼 커튼 열기를 기다리는 동안 true: 게이지가 오르지 않고 새 장난을 시작하지 않는다</summary>
    public bool Calm { get; set; }

    public event Action<CatState> StateChanged;
    public event Action<PrankAction> PrankStarted;

    NavMeshAgent agent;
    float stateTimer;
    bool arrived;          // Nap: 방석 도착 / Curious: 장난 위치 도착
    float idleTimer;
    float retryTimer;
    float lastPetTime = -1f;
    Vector3 petFrom;
    Vector3 approachPoint;
    PrankAction lastPrank;
    bool sunbatheRequested;
    Vector3 sunSpot, sunLookAt;
    NavMeshPath path; // 필드 초기화에서 new 하면 네이티브 객체가 안 만들어진다 → Awake에서 생성

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();
        agent = GetComponent<NavMeshAgent>();
        path = new NavMeshPath();
        agent.enabled = false; // NavMesh가 구워진 뒤(Start)에 켠다
        Mischief = startMischief;
    }

    void Start()
    {
        if (NavMesh.SamplePosition(transform.position, out var hit, 1f, NavMesh.AllAreas))
            transform.position = hit.position;
        agent.enabled = true;
        agent.Warp(transform.position);
        Enter(CatState.Nap);
    }

    // ---- 상태 전환 ------------------------------------------------------------

    void Enter(CatState next)
    {
        if (next == CatState.Curious && State != CatState.Curious) Sfx.CatMeow(transform.position + Vector3.up * 0.25f); // 장난 예고 울음 (3D)
        State = next;
        stateTimer = 0f;
        arrived = false;
        agent.speed = walkSpeed;

        switch (next)
        {
            case CatState.Nap:
                if (bed != null) MoveTo(bed.position, walkSpeed);
                break;
            case CatState.Wander:
                idleTimer = 0f;
                PickWanderTarget();
                break;
            case CatState.Curious:
                MoveTo(approachPoint, walkSpeed * 1.3f);
                break;
            case CatState.Prank:
                agent.ResetPath();
                CurrentPrank.Begin(this);
                PrankStarted?.Invoke(CurrentPrank);
                break;
            case CatState.Satisfied:
                agent.ResetPath();
                break;
            case CatState.Sunbathe:
                MoveTo(sunSpot, sunbatheSpeed); // 창가로 천천히 걸어감 (뒤로 빠진 카메라에 보이게)
                break;
        }
        StateChanged?.Invoke(next);
    }

    Transform modelRoot;
    float bedLift;

    /// <summary>방석 안이면 모델을 쿠션 높이로 올린다 (NavMesh는 바닥이라 그대로면 방석에 파묻힘)</summary>
    void LateUpdate()
    {
        if (bed == null || bedHeight <= 0.001f) return;
        if (modelRoot == null) modelRoot = transform.Find("Model");
        if (modelRoot == null) return;
        Vector3 d = transform.position - bed.position;
        d.y = 0f;
        float target = d.magnitude < bedInnerRadius ? bedHeight : 0f;
        bedLift = Mathf.MoveTowards(bedLift, target, 1.2f * Time.deltaTime); // 폴짝 올라가는 느낌
        modelRoot.localPosition = new Vector3(0f, bedLift, 0f);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        stateTimer += dt;
        bool petted = IsBeingPetted;
        if (agent.isOnNavMesh) agent.isStopped = petted && State != CatState.Prank;

        // 커튼 열기 연출: 장난 중이면 끝난 뒤, 아니면 바로 햇빛 자리로
        if (sunbatheRequested && State != CatState.Prank && State != CatState.Sunbathe)
        {
            CurrentPrank = null;
            Enter(CatState.Sunbathe);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugForcePrankKey();
#endif

        switch (State)
        {
            case CatState.Sunbathe:
                if (!arrived && Reached()) arrived = true;
                if (arrived) FaceTowards(sunLookAt);
                break;
            case CatState.Nap: UpdateNap(); break;
            case CatState.Wander: UpdateWander(dt); break;
            case CatState.Curious: UpdateCurious(); break;
            case CatState.Prank: UpdatePrank(); break;
            case CatState.Satisfied:
                if (stateTimer >= data.SatisfiedDuration) Enter(CatState.Nap);
                break;
        }

        if (petted) FaceTowards(petFrom);
        UpdateAnimation(petted);
    }

    void UpdateNap()
    {
        if (!arrived)
        {
            if (Reached())
            {
                arrived = true;
                stateTimer = 0f; // 방석에 도착한 뒤부터 30초
            }
            return;
        }
        if (stateTimer >= data.NapDuration) Enter(CatState.Wander);
    }

    void UpdateWander(float dt)
    {
        if (!Calm) Mischief = Mathf.Min(100f, Mischief + data.MischiefPerSecond * dt);

        if (Reached())
        {
            idleTimer -= dt;
            if (idleTimer <= 0f) PickWanderTarget();
        }

        if (Mischief >= 100f)
        {
            retryTimer -= dt;
            if (retryTimer <= 0f && TryChoosePrank()) Enter(CatState.Curious);
            else if (retryTimer <= 0f) retryTimer = 2f; // 할 수 있는 장난이 없으면 잠시 뒤 다시
        }
    }

    void UpdateCurious()
    {
        // 그 사이 장난 대상이 사라졌으면(플레이어가 먼저 치웠다 등) 다른 장난을 찾으러 돌아다닌다
        if (Calm || !CurrentPrank.StillValid(this))
        {
            CurrentPrank = null;
            Enter(CatState.Wander);
            return;
        }

        if (!arrived)
        {
            if (Reached()) { arrived = true; stateTimer = 0f; }
            return;
        }

        FaceTowards(CurrentPrank.LookPoint);
        if (stateTimer >= data.curiousWarningDuration) Enter(CatState.Prank);
    }

    void UpdatePrank()
    {
        float t01 = Mathf.Clamp01(stateTimer / data.prankDuration);
        CurrentPrank.Tick(this, t01);
        if (t01 >= 1f)
        {
            CurrentPrank.End(this);
            lastPrank = CurrentPrank;
            CurrentPrank = null;
            Mischief = data.mischiefAfterPrank;
            Enter(CatState.Satisfied);
        }
    }

    bool TryChoosePrank()
    {
        if (pranks == null || pranks.Length == 0) return false;

        // 할 수 있는 장난 중 무작위 (직전과 같은 건 가능하면 피한다)
        PrankAction pick = null;
        int count = 0;
        foreach (var p in pranks)
        {
            if (p == null || !p.CanExecute(this)) continue;
            int weight = p == lastPrank ? 1 : 3;
            for (int w = 0; w < weight; w++)
            {
                count++;
                if (UnityEngine.Random.Range(0, count) == 0) pick = p;
            }
        }
        if (pick == null) return false;

        if (!pick.TryGetApproachPoint(this, out approachPoint)) return false;
        CurrentPrank = pick;
        return true;
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    // ---- 테스트용: F9 = 지금 바로 예고 → 장난 (에디터·Development Build에서만) ----
    static readonly Type[] DebugPrankOrder = { typeof(PrankKnockItem), typeof(PrankFootprints), typeof(PrankTipPlant) };
    int debugPrankIndex;

    void DebugForcePrankKey()
    {
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb == null || !kb.f9Key.wasPressedThisFrame) return;
        // 커튼 준비(Calm)·연출 중, 이미 예고·장난 중이면 하지 않는다
        if (Calm || sunbatheRequested || State == CatState.Curious || State == CatState.Prank || State == CatState.Sunbathe) return;

        var type = DebugPrankOrder[debugPrankIndex % DebugPrankOrder.Length];
        debugPrankIndex++;
        if (!DebugForcePrank(type)) Debug.Log($"[CatBrain] F9: {type.Name}을(를) 지금 할 수 없어요 (대상이 없음)");
    }

    /// <summary>테스트용: 지정한 장난으로 바로 예고(호기심)에 들어간다. 할 수 없으면 false</summary>
    public bool DebugForcePrank(Type prankType)
    {
        if (pranks == null) return false;
        foreach (var p in pranks)
        {
            if (p == null || p.GetType() != prankType || !p.CanExecute(this)) continue;
            if (!p.TryGetApproachPoint(this, out approachPoint)) return false;
            CurrentPrank = p;
            Mischief = 100f;
            Enter(CatState.Curious);
            return true;
        }
        return false;
    }
#endif

    /// <summary>커튼 열기 연출: 햇빛 드는 바닥 지점으로 달려가 창 쪽을 보고 앉는다 (이후 계속 앉아 있음)</summary>
    public void GoSunbathe(Vector3 spot, Vector3 lookAt)
    {
        sunbatheRequested = true;
        sunSpot = NavMesh.SamplePosition(spot, out var hit, 0.6f, NavMesh.AllAreas) ? hit.position : spot;
        sunLookAt = lookAt;
    }

    // ---- 쓰다듬기 -------------------------------------------------------------

    /// <summary>쓰다듬는다 (반응만: 멈춰서 플레이어 쪽을 보고 눈 감고 그르릉). 예고·장난 중에는 받아 주지 않는다.</summary>
    public bool AcceptsPetting => State != CatState.Prank && State != CatState.Curious && State != CatState.Sunbathe;

    public bool Pet(Vector3 from)
    {
        if (!AcceptsPetting) return false;
        lastPetTime = Time.time;
        petFrom = from;
        return true;
    }

    // ---- 이동 도우미 ----------------------------------------------------------

    public void MoveTo(Vector3 target, float speed)
    {
        if (!agent.isOnNavMesh) return;
        agent.speed = speed;
        agent.SetDestination(target);
    }

    public bool Reached()
    {
        if (!agent.isOnNavMesh || agent.pathPending) return false;
        return !agent.hasPath || agent.remainingDistance <= agent.stoppingDistance + 0.05f;
    }

    void PickWanderTarget()
    {
        idleTimer = UnityEngine.Random.Range(idlePause.x, idlePause.y);
        if (TryRandomFloorPoint(out var p)) MoveTo(p, walkSpeed);
    }

    /// <summary>방 바닥(가구 위 제외)의 무작위 지점 중 실제로 갈 수 있는 곳</summary>
    public bool TryRandomFloorPoint(out Vector3 point)
    {
        for (int i = 0; i < 12; i++)
        {
            var p = new Vector3(UnityEngine.Random.Range(roomMin.x, roomMax.x), 0f, UnityEngine.Random.Range(roomMin.y, roomMax.y));
            if (!NavMesh.SamplePosition(p, out var hit, 0.4f, NavMesh.AllAreas) || hit.position.y > 0.05f) continue;
            if (agent.isOnNavMesh && agent.CalculatePath(hit.position, path) && path.status == NavMeshPathStatus.PathComplete)
            {
                point = hit.position;
                return true;
            }
        }
        point = transform.position;
        return false;
    }

    public bool CanReach(Vector3 target)
    {
        return agent.isOnNavMesh && agent.CalculatePath(target, path) && path.status == NavMeshPathStatus.PathComplete;
    }

    void FaceTowards(Vector3 target)
    {
        Vector3 dir = target - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;
        var look = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, look, 360f * Time.deltaTime);
    }

    void UpdateAnimation(bool petted)
    {
        if (anim == null) return;
        float speed = agent.isOnNavMesh ? agent.velocity.magnitude : 0f;
        bool moving = speed > 0.05f;

        CatAnimator.Pose pose;
        if (State == CatState.Prank) pose = CatAnimator.Pose.Prank;
        else if (State == CatState.Sunbathe && arrived) pose = CatAnimator.Pose.Sit;
        else if (petted && !IsNapping) pose = CatAnimator.Pose.Petted;
        else if (moving) pose = CatAnimator.Pose.Walk;
        else if (IsNapping) pose = CatAnimator.Pose.Nap;
        else if (IsWarning) pose = CatAnimator.Pose.Curious;
        else if (State == CatState.Satisfied) pose = CatAnimator.Pose.Satisfied;
        else pose = CatAnimator.Pose.Idle;

        anim.SetPose(pose, Mathf.Clamp01(speed / runSpeed), State == CatState.Curious);
    }
}
