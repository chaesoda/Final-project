using UnityEngine;

/// <summary>
/// 판(Quad)이 항상 카메라 쪽을 보게 한다. 세로축(Y)만 돌려서 바닥에 선 채로 돈다.
/// 먼지 구름처럼 사진 한 장으로 만든 것을 입체처럼 보이게 할 때 쓴다.
/// 부모가 흔들리는 각도(Z)는 그대로 더해서 문지를 때 떨림이 남는다.
/// </summary>
public class Billboard : MonoBehaviour
{
    [Tooltip("카메라 쪽으로 살짝 눕히는 정도 (0 = 똑바로 섬, 1 = 카메라를 정면으로 봄)")]
    [Range(0f, 1f)] public float tiltToCamera = 0.35f;

    static Transform cam;

    void LateUpdate()
    {
        if (cam == null)
        {
            var main = Camera.main;
            if (main == null) return;
            cam = main.transform;
        }

        Vector3 toCam = cam.position - transform.position;
        Vector3 flat = new Vector3(toCam.x, 0f, toCam.z);
        if (flat.sqrMagnitude < 1e-6f) return;

        // Unity Quad는 −Z 쪽에서 보이므로 forward를 카메라 반대쪽으로
        Vector3 look = Vector3.Slerp(-flat.normalized, -toCam.normalized, tiltToCamera);
        float roll = transform.parent != null ? transform.parent.localEulerAngles.z : 0f;
        transform.rotation = Quaternion.LookRotation(look, Vector3.up) * Quaternion.Euler(0f, 0f, roll);
    }
}
