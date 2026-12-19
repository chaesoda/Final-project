using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 고양이 장난 하나. CatBrain이 다음 순서로 부른다.
///   CanExecute → TryGetApproachPoint (대상·위치 결정) → [이동 + 호기심 1.5초, 그동안 StillValid 확인]
///   → Begin → Tick(0~1, 2초 동안) → End
/// 장난 결과는 8초 안에 수습할 수 있는 크기로 만든다.
/// </summary>
public abstract class PrankAction : MonoBehaviour
{
    [SerializeField] string label = "장난";
    public string Label => label;

    /// <summary>지금 이 장난을 할 수 있는가</summary>
    public abstract bool CanExecute(CatBrain cat);

    /// <summary>대상을 정하고 고양이가 서 있을 곳(바닥 NavMesh 위)을 돌려준다.</summary>
    public abstract bool TryGetApproachPoint(CatBrain cat, out Vector3 point);

    /// <summary>호기심 단계에서 고양이가 바라볼 곳</summary>
    public abstract Vector3 LookPoint { get; }

    /// <summary>예고하는 동안에도 정한 대상이 그대로 유효한가 (플레이어가 물건을 집어 갔으면 false)</summary>
    public virtual bool StillValid(CatBrain cat) => true;

    public virtual void Begin(CatBrain cat) { }
    public virtual void Tick(CatBrain cat, float t01) { }
    public virtual void End(CatBrain cat) { }

    /// <summary>p 근처 바닥(가구 위 제외)에서 고양이가 갈 수 있는 점</summary>
    protected static bool SampleFloor(CatBrain cat, Vector3 p, float radius, out Vector3 result)
    {
        p.y = 0f;
        if (NavMesh.SamplePosition(p, out var hit, radius, NavMesh.AllAreas) && hit.position.y < 0.05f && cat.CanReach(hit.position))
        {
            result = hit.position;
            return true;
        }
        result = p;
        return false;
    }

    /// <summary>방 가운데 쪽으로 향하는 수평 방향</summary>
    protected static Vector3 TowardRoomCenter(Vector3 from)
    {
        var dir = -from;
        dir.y = 0f;
        return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
    }
}
