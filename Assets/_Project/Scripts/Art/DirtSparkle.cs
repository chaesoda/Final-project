using UnityEngine;

/// <summary>
/// 남은 더러움 위에 뜨는 반짝임 표시: 숨쉬는 후광(카메라를 보는 판) + 작은 별 파티클.
/// 켜고 끄는 건 Cleanable이 이 오브젝트를 SetActive로 한다 (구역 90% 이상 또는 힌트 5초).
/// 꺼지면 파티클도 같이 사라지고, 다시 켜지면 처음부터 반짝인다.
/// </summary>
public class DirtSparkle : MonoBehaviour
{
    [SerializeField] Renderer glow;
    [Tooltip("후광 크기 (m): 최소~최대 사이를 오간다")]
    [SerializeField] Vector2 glowSize = new(0.25f, 0.35f);
    [Tooltip("후광 투명도: 최소~최대")]
    [SerializeField] Vector2 glowAlpha = new(0.35f, 0.6f);
    [Tooltip("후광이 한 번 커졌다 작아지는 주기 (초)")]
    [SerializeField] float glowPeriod = 1.2f;
    [SerializeField] Color glowColor = new(0.957f, 0.827f, 0.369f); // 강조 노랑 #F4D35E

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    MaterialPropertyBlock block;
    float phase;

    void Awake()
    {
        block = new MaterialPropertyBlock();
        phase = Random.value; // 표시마다 박자를 어긋나게
    }

    void LateUpdate()
    {
        if (glow == null) return;
        // 0 → 1 → 0 을 glowPeriod초마다 (사인을 0~1로)
        float u = 0.5f - 0.5f * Mathf.Cos((Time.time / glowPeriod + phase) * Mathf.PI * 2f);
        glow.transform.localScale = Vector3.one * Mathf.Lerp(glowSize.x, glowSize.y, u);
        var c = glowColor;
        c.a = Mathf.Lerp(glowAlpha.x, glowAlpha.y, u);
        block.SetColor(BaseColorId, c);
        glow.SetPropertyBlock(block);
    }
}
