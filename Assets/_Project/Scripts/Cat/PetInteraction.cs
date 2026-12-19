using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 고양이 쓰다듬기. 카메라 오브젝트에 붙인다.
/// 고양이를 조준하고 수평 거리 1.5m 이내에서 F를 누르고 있으면 쓰다듬는다.
/// (눈높이가 1.6m라 직선 거리로 재면 너무 가까이 가야 해서 수평 거리로 잰다)
/// </summary>
public class PetInteraction : MonoBehaviour
{
    [SerializeField] StageData data;
    [Tooltip("고양이를 알아보는 조준 거리 (쓰다듬기 거리는 StageData.petRange)")]
    [SerializeField] float aimRange = 3f;

    /// <summary>조준 중인 고양이 (없으면 null)</summary>
    public CatBrain Aimed { get; private set; }
    /// <summary>조준 중인 고양이가 쓰다듬을 수 있는 거리 안인가</summary>
    public bool InRange { get; private set; }
    /// <summary>이번 프레임에 쓰다듬었는가</summary>
    public bool IsPetting { get; private set; }

    InputAction petAction;

    void Awake()
    {
        if (data == null) data = ScriptableObject.CreateInstance<StageData>();
        petAction = new InputAction("Pet", InputActionType.Button, "<Keyboard>/f");
    }

    void OnEnable() => petAction.Enable();
    void OnDisable() => petAction.Disable();
    void OnDestroy() => petAction.Dispose();

    void Update()
    {
        Aimed = null;
        InRange = false;
        IsPetting = false;
        if (GrabController.Held != null) return; // 물건을 들고 있으면 손이 없다

        if (!Physics.Raycast(transform.position, transform.forward, out var hit, aimRange,
                             Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide)) return;
        Aimed = hit.collider.GetComponentInParent<CatBrain>();
        if (Aimed == null) return;

        Vector3 d = Aimed.transform.position - transform.position;
        d.y = 0f;
        InRange = d.magnitude <= data.petRange;

        if (InRange && Cursor.lockState == CursorLockMode.Locked && petAction.IsPressed())
            IsPetting = Aimed.Pet(transform.position);
    }
}
