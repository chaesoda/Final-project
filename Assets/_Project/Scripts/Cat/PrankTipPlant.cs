using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 장난 3: 화분을 엎는다. 흙 먼지 3점(먼지떨이 3 × 0.6초)이 쏟아지고,
/// 흙을 다 치우면 화분이 저절로 다시 선다.
/// </summary>
public class PrankTipPlant : PrankAction
{
    [Tooltip("엎어질 화분 (피벗 = 바닥 중앙)")]
    [SerializeField] Transform plant;
    [SerializeField] float potRadius = 0.18f;
    [Tooltip("비활성 상태로 씬에 둔 흙 원본 (Cleanable, 먼지)")]
    [SerializeField] Cleanable soilTemplate;
    [SerializeField] int soilCount = 3;
    [SerializeField, Range(0f, 1f)] float tipAt = 0.35f;
    [SerializeField] float tipAngle = 80f;
    [SerializeField] float tipSpeed = 5f;
    [Tooltip("흙이 쏟아지는 좌우 거리 (m). 누운 잎(반지름 약 0.28m)에 가리지 않게 그보다 멀리")]
    [SerializeField] float soilSideOffset = 0.38f;

    Collider[] plantColliders;

    bool tipped;        // 논리 상태
    float tip01;        // 연출 상태 0 서 있음 ~ 1 엎어짐
    Vector3 tipDir;
    Vector3 uprightPos;
    Quaternion uprightRot;
    readonly List<Cleanable> batch = new();

    void Awake()
    {
        uprightPos = plant.position;
        uprightRot = plant.rotation;
        tipDir = TowardRoomCenter(uprightPos);
        plantColliders = plant.GetComponentsInChildren<Collider>();
    }

    // 엎어진 화분이 흙을 가려 도구 레이가 화분에 맞지 않도록, 누워 있는 동안 콜라이더를 끈다
    void SetPlantColliders(bool on)
    {
        foreach (var c in plantColliders) if (c != null) c.enabled = on;
    }

    public override Vector3 LookPoint => uprightPos;

    public override bool CanExecute(CatBrain cat) => plant != null && soilTemplate != null && !tipped && tip01 <= 0.01f;

    public override bool TryGetApproachPoint(CatBrain cat, out Vector3 point)
    {
        return SampleFloor(cat, uprightPos + TowardRoomCenter(uprightPos) * 0.45f, 0.8f, out point);
    }

    public override void Tick(CatBrain cat, float t01)
    {
        if (tipped || t01 < tipAt) return;

        // 방 안쪽으로 넘어진다 (화분은 구석에 있어서 고양이 반대쪽으로 밀면 벽을 뚫고 흙이 벽 밖에 쏟아진다)
        tipDir = Quaternion.Euler(0f, Random.Range(-20f, 20f), 0f) * TowardRoomCenter(uprightPos);
        tipped = true;
        SetPlantColliders(false);
        SpillSoil();
    }

    void SpillSoil()
    {
        batch.Clear();
        Vector3 side = Vector3.Cross(Vector3.up, tipDir);
        for (int i = 0; i < soilCount; i++)
        {
            // 화분 입구(약 0.4m) 근처에서 좌우로 번갈아 쏟아진다. 누운 잎 옆으로 비켜나 있어야 보이고 조준된다
            float along = Mathf.Lerp(0.3f, 0.8f, soilCount > 1 ? i / (soilCount - 1f) : 0.5f);
            float lateral = (i % 2 == 0 ? 1f : -1f) * (soilSideOffset + Random.Range(0f, 0.08f));
            Vector3 pos = uprightPos + tipDir * along + side * lateral;
            pos.y = 0f;
            // 혹시 벽·가구 속이면 가장 가까운 바닥으로 옮긴다
            if (UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 0.5f, UnityEngine.AI.NavMesh.AllAreas) && hit.position.y < 0.05f)
                pos = new Vector3(hit.position.x, 0f, hit.position.z);
            var soil = Instantiate(soilTemplate, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            soil.gameObject.name = $"Soil_{i + 1}";
            soil.gameObject.SetActive(true);
            batch.Add(soil);
        }

        var zone = ZoneProgress.FindNearest(uprightPos);
        if (zone != null) zone.AddMess(batch, () => tipped = false); // 흙을 다 치우면 다시 선다
        else tipped = false;
    }

    void Update()
    {
        float target = tipped ? 1f : 0f;
        if (Mathf.Approximately(tip01, target)) return;
        tip01 = Mathf.MoveTowards(tip01, target, tipSpeed * Time.deltaTime);

        // 넘어질 때는 툭 떨어지듯(가속), 일어날 때는 부드럽게
        float e = tipped ? tip01 * tip01 : 1f - (1f - tip01) * (1f - tip01);
        Vector3 pivot = uprightPos + tipDir * potRadius;           // 화분 바닥 가장자리를 축으로
        Vector3 axis = Vector3.Cross(Vector3.up, tipDir);
        Quaternion r = Quaternion.AngleAxis(tipAngle * e, axis);
        plant.SetPositionAndRotation(pivot + r * (uprightPos - pivot), r * uprightRot);

        // 다 일어선 뒤에 콜라이더를 다시 켠다
        if (!tipped && tip01 <= 0f) SetPlantColliders(true);
    }
}
