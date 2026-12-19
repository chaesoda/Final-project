using UnityEngine;

/// <summary>
/// 회색 상자 → AI 모델 교체 표시.
/// Assets/_Project/Models/ 에 이름이 modelKey 인 모델(.fbx/.obj/.prefab, glTFast가 있으면 .glb)을 넣으면
/// 씬을 다시 만들 때(또는 메뉴 Cat > Apply Models) 자동으로 회색 상자 대신 들어간다.
///  - 모델은 회색 상자 범위 안에 맞도록 비율을 유지한 채 크기를 맞추고, 바닥 중앙을 맞춘다.
///  - 콜라이더·게임 판정은 회색 상자 것을 그대로 쓴다 (모델의 콜라이더는 지운다).
///  - 머티리얼은 팔레트 셰이더(Cat/PaletteFlat)로 바꾸고, 원래 텍스처는 명암만 남긴다.
/// 모델이 없으면 아무 일도 하지 않는다 → 회색 상자로 그대로 제출할 수 있다.
/// </summary>
[DisallowMultipleComponent]
public class ModelSwap : MonoBehaviour
{
    [Tooltip("Assets/_Project/Models/ 안의 파일 이름 (확장자 제외)")]
    public string modelKey;

    [Tooltip("팔레트 색 (팔레트 맞춤을 켜면 곱해지는 색이므로 흰색 권장). 모델 머티리얼이 여러 개면 paletteColors를 차례로 쓰고, 모자라면 이 색")]
    public Color paletteColor = Color.white;
    public Color[] paletteColors = new Color[0];

    [Tooltip("켜면 모델 텍스처의 색을 가장 가까운 팔레트 색으로 맞춘다 (여러 색이 섞인 모델용). 끄면 팔레트 색 한 가지")]
    public bool paletteSnap = true;

    [Tooltip("모델 텍스처의 명암을 얼마나 남길지 (0 = 단색)")]
    [Range(0f, 1f)] public float textureInfluence = 0.5f;

    [Tooltip("모델 회전 보정 (모델링 툴마다 앞 방향이 다를 때)")]
    public Vector3 rotationOffset;

    [Tooltip("켜면 비율을 무시하고 회색 상자 크기에 꽉 맞춘다")]
    public bool stretchToFit;

    [HideInInspector] public GameObject appliedInstance;
}
