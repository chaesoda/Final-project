using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 1인칭 이동과 시점 조작.
/// 걷기 / 달리기(Shift) / 살금살금(C). 살금살금은 소음과 상관없고 속도와 눈높이만 바뀐다.
/// 입력은 코드에서 직접 만든 InputAction을 쓴다 (에셋 설정 없이 바로 동작).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class PlayerController : MonoBehaviour
{
    public enum MoveState { Idle, Walk, Run, Sneak }

    [SerializeField] StageData data;
    [Tooltip("시점 회전(위아래)을 줄 카메라 Transform")]
    [SerializeField] Transform cameraRoot;

    [Header("시점")]
    [Tooltip("마우스 1픽셀당 회전 각도")]
    [SerializeField] float mouseSensitivity = 0.1f;
    [SerializeField] float pitchLimit = 85f;

    [Header("눈높이")]
    [SerializeField] float standEyeHeight = 1.4f;
    [SerializeField] float sneakEyeHeight = 1.1f;
    [SerializeField] float eyeHeightSmoothing = 10f;

    [Header("물리")]
    [Tooltip("속도 변화량 (m/s²). 높을수록 반응이 즉각적")]
    [SerializeField] float acceleration = 14f;
    [SerializeField] float gravity = -9.81f;

    /// <summary>현재 이동 상태 (발소리, 애니메이션 등에서 사용)</summary>
    public MoveState State { get; private set; }
    /// <summary>수평 이동 속도 (m/s)</summary>
    public float CurrentSpeed => horizontalVelocity.magnitude;
    /// <summary>커서가 잠긴 프레임. 잠그는 클릭이 도구 사용으로 새지 않게 할 때 쓴다.</summary>
    public static int LastCursorLockFrame { get; private set; } = -1;
    /// <summary>클리어 화면처럼 UI가 화면을 덮고 있을 때 이동·시점·커서 잠금을 멈춘다</summary>
    public static bool InputBlocked;
    /// <summary>마우스가 UI 버튼 위에 있으면 클릭해도 커서를 잠그지 않는다</summary>
    public static bool PointerOverUI;

    CharacterController controller;
    InputAction moveAction, lookAction, runAction, sneakAction;
    Vector3 horizontalVelocity;
    float verticalVelocity;
    float pitch;

    void Awake()
    {
        InputBlocked = false; // 씬을 다시 시작해도 정적 값이 남지 않게
        PointerOverUI = false;
        controller = GetComponent<CharacterController>();

        if (data == null)
        {
            Debug.LogWarning("[PlayerController] StageData가 비어 있어 기본값을 사용합니다.", this);
            data = ScriptableObject.CreateInstance<StageData>();
        }
        if (cameraRoot == null)
        {
            var cam = GetComponentInChildren<Camera>();
            if (cam != null) cameraRoot = cam.transform;
        }

        // 입력 정의 ------------------------------------------------------
        moveAction = new InputAction("Move", InputActionType.Value);
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");

        lookAction = new InputAction("Look", InputActionType.Value, "<Mouse>/delta");
        runAction = new InputAction("Run", InputActionType.Button, "<Keyboard>/leftShift");
        // Ctrl은 에디터 단축키(Ctrl+S 등)와 겹칠 수 있어 C를 쓴다.
        sneakAction = new InputAction("Sneak", InputActionType.Button, "<Keyboard>/c");
    }

    void OnEnable()
    {
        moveAction.Enable(); lookAction.Enable(); runAction.Enable(); sneakAction.Enable();
    }

    void OnDisable()
    {
        moveAction.Disable(); lookAction.Disable(); runAction.Disable(); sneakAction.Disable();
    }

    void OnDestroy()
    {
        moveAction.Dispose(); lookAction.Dispose(); runAction.Dispose(); sneakAction.Dispose();
    }

    void Start()
    {
        SetCursorLocked(true);
    }

    void Update()
    {
        if (InputBlocked) { horizontalVelocity = Vector3.zero; return; }
        HandleCursor();
        if (Cursor.lockState == CursorLockMode.Locked) Look();
        Move();
        UpdateEyeHeight();
    }

    // 커서 잠금: 화면을 클릭하면 다시 잠근다. Esc는 메뉴 창(GameMenu)이 열면서 커서를 푼다
    void HandleCursor()
    {
        var keyboard = Keyboard.current;
        var mouse = Mouse.current;
        if (Cursor.lockState == CursorLockMode.Locked)
        {
            // 메뉴가 없는 씬(테스트용)에서는 예전처럼 Esc로 커서만 푼다
            if (GameMenu.Instance == null && keyboard != null && keyboard.escapeKey.wasPressedThisFrame) SetCursorLocked(false);
        }
        else if (mouse != null && mouse.leftButton.wasPressedThisFrame && !PointerOverUI)
        {
            SetCursorLocked(true);
        }
    }

    public static void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
        if (locked) LastCursorLockFrame = Time.frameCount;
    }

    void Look()
    {
        // 마우스 delta는 이미 프레임 단위 이동량이라 deltaTime을 곱하지 않는다.
        Vector2 delta = lookAction.ReadValue<Vector2>() * mouseSensitivity;
        transform.Rotate(0f, delta.x, 0f, Space.Self);          // 좌우: 몸 전체
        pitch = Mathf.Clamp(pitch - delta.y, -pitchLimit, pitchLimit);
        if (cameraRoot != null) cameraRoot.localRotation = Quaternion.Euler(pitch, 0f, 0f); // 위아래: 카메라만
    }

    void Move()
    {
        Vector2 input = Vector2.ClampMagnitude(moveAction.ReadValue<Vector2>(), 1f);
        bool sneaking = sneakAction.IsPressed();
        bool running = !sneaking && runAction.IsPressed();

        float targetSpeed = sneaking ? data.sneakSpeed : running ? data.runSpeed : data.walkSpeed;
        Vector3 wishVelocity = (transform.right * input.x + transform.forward * input.y) * targetSpeed;

        horizontalVelocity = Vector3.MoveTowards(horizontalVelocity, wishVelocity, acceleration * Time.deltaTime);

        // 땅에 붙어 있을 때는 작은 음수로 눌러 줘야 isGrounded가 안정적이다.
        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * Time.deltaTime;

        controller.Move((horizontalVelocity + Vector3.up * verticalVelocity) * Time.deltaTime);

        if (input.sqrMagnitude < 0.01f) State = MoveState.Idle;
        else State = sneaking ? MoveState.Sneak : running ? MoveState.Run : MoveState.Walk;
    }

    void UpdateEyeHeight()
    {
        if (cameraRoot == null) return;
        float target = State == MoveState.Sneak || sneakAction.IsPressed() ? sneakEyeHeight : standEyeHeight;
        Vector3 p = cameraRoot.localPosition;
        p.y = Mathf.Lerp(p.y, target, 1f - Mathf.Exp(-eyeHeightSmoothing * Time.deltaTime));
        cameraRoot.localPosition = p;
    }
}
