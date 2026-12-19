using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 고양이용 NavMesh를 실행할 때 굽는다.
/// 기본 Humanoid 에이전트는 반지름 0.5m라 거실에서 너무 뚱뚱하므로
/// 반지름·높이를 고양이에 맞춘 설정으로 직접 만든다 (에이전트 타입은 기본값 0 그대로 사용).
/// 물건·더러움·플레이어처럼 움직이는 것은 ignoreRoots로 빼서 굽는다.
/// </summary>
[DefaultExecutionOrder(-100)]
public class CatNavMesh : MonoBehaviour
{
    [SerializeField] Vector3 size = new(6.4f, 3f, 5.4f);
    [SerializeField] Transform[] ignoreRoots;
    [SerializeField] float agentRadius = 0.15f;
    [SerializeField] float agentHeight = 0.3f;
    [SerializeField] float agentClimb = 0.08f;

    NavMeshDataInstance instance;

    void Awake() => Build();

    void OnDestroy()
    {
        if (instance.valid) instance.Remove();
    }

    public void Build()
    {
        var bounds = new Bounds(transform.position + Vector3.up * size.y * 0.5f, size);

        var markups = new List<NavMeshBuildMarkup>();
        if (ignoreRoots != null)
            foreach (var root in ignoreRoots)
                if (root != null) markups.Add(new NavMeshBuildMarkup { root = root, ignoreFromBuild = true });

        var sources = new List<NavMeshBuildSource>();
        int mask = ~(1 << 2); // Ignore Raycast(플레이어) 제외
        NavMeshBuilder.CollectSources(bounds, mask, NavMeshCollectGeometry.PhysicsColliders, 0, markups, sources);

        var settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = agentRadius;
        settings.agentHeight = agentHeight;
        settings.agentClimb = agentClimb;
        settings.agentSlope = 30f;
        settings.overrideVoxelSize = true;
        settings.voxelSize = agentRadius / 3f;

        var data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
        if (instance.valid) instance.Remove();
        instance = NavMesh.AddNavMeshData(data);
    }
}
