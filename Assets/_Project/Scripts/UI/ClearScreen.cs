using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// 클리어 화면 (UI Toolkit, UI/Clear.uxml). GameManager.Cleared를 받으면 점수·별·고양이 한마디를 채워 띄운다.
/// - 다시 하기: 지금 씬을 다시 불러옴
/// - 방 둘러보기: 화면을 닫고 조작을 돌려줌
/// - 타이틀로: 타이틀 씬이 빌드 설정에 있으면 이동, 없으면 로그만
/// </summary>
public class ClearScreen : MonoBehaviour
{
    [SerializeField] GameManager game;
    [SerializeField] UIHud hud;
    [SerializeField] PanelSettings panelSettings;
    [SerializeField] VisualTreeAsset clearTree;
    [SerializeField] string titleSceneName = "Title";

    UIDocument document;
    VisualElement root;
    Label scoreValue; // 다시 만들어졌는지 확인하는 표시 (떨어져 나가면 panel이 null)
    Behaviour[] controls; // 클리어 화면 동안 끌 조작 (도구, 집기, 쓰다듬기)

    void Awake()
    {
        if (game == null) game = FindFirstObjectByType<GameManager>();
        if (hud == null) hud = FindFirstObjectByType<UIHud>();
        document = UIHud.CreateDocument("Clear Document", panelSettings, clearTree, 10, transform);
        Bind();
        root.style.display = DisplayStyle.None;

        controls = new Behaviour[]
        {
            FindFirstObjectByType<ToolController>(),
            FindFirstObjectByType<GrabController>(),
            FindFirstObjectByType<PetInteraction>(),
        };
    }

    /// <summary>요소를 찾고 버튼을 연결한다. 에디터에서 Play 중 UXML/USS를 고치면 화면이 새로 만들어져서 다시 부른다.</summary>
    void Bind()
    {
        root = document.rootVisualElement;
        scoreValue = root.Q<Label>("score-value");
        var look = root.Q<Button>("look-button");
        var retry = root.Q<Button>("retry-button");
        var title = root.Q<Button>("title-button");
        look.clicked += Close;
        retry.clicked += Retry;
        title.clicked += GoTitle;
        foreach (var b in new[] { look, retry, title }) UIHud.TrackPointer(b);
        UIDash.FillAll(root);
    }

    void Update()
    {
        if (document.rootVisualElement == root && scoreValue != null && scoreValue.panel != null) return;
        bool shown = root.style.display != DisplayStyle.None;
        Bind();
        if (shown && game != null && game.IsCleared) Show(GameManager.Calculate());
        else root.style.display = DisplayStyle.None;
    }

    void OnEnable() { if (game != null) game.Cleared += Show; }
    void OnDisable() { if (game != null) game.Cleared -= Show; }

    public void Show(GameManager.Result r)
    {
        Sfx.Clear();
        root.Q<Label>("score-value").text = r.score.ToString();
        root.Q<Label>("clean-sub").text = $"· 진행률 {Mathf.FloorToInt(r.progress * 100f + 0.001f)}%";
        root.Q<Label>("clean-score").text = $"{r.cleanScore} / {GameManager.CleanMax}";
        // 스냅되면 항상 '딱 맞게'라 대충 놓음은 보통 0 → 0이면 숨긴다 (Inspector에서 exact 오차를 줄여 다시 생기면 표시)
        root.Q<Label>("arrange-sub").text = r.rough > 0 ? $"· 딱 맞게 {r.exact}, 대충 놓음 {r.rough}" : $"· 딱 맞게 {r.exact}";
        root.Q<Label>("arrange-score").text = $"{r.arrangeScore} / {GameManager.ArrangeMax}";
        for (int i = 0; i < 3; i++) root.Q($"star-{i}").EnableInClassList("star--on", i < r.stars);
        root.Q<Label>("memo-text").text = r.stars < 3
            ? $"별 세 개까지 {GameManager.ThreeStarScore - r.score}점!\n딱 맞게 놓아 봐냥"
            : "완벽하다냥!";

        root.style.display = DisplayStyle.Flex;
        if (hud != null) hud.SetVisible(false);
        SetControls(false);
    }

    /// <summary>클리어 화면이 떠 있는가 (메뉴 창이 이때는 열리지 않음)</summary>
    public bool IsShowing => root != null && root.style.display == DisplayStyle.Flex;

    void Close()
    {
        root.style.display = DisplayStyle.None;
        if (hud != null) hud.SetVisible(true);
        SetControls(true);
        PlayerController.SetCursorLocked(true);
    }

    void Retry()
    {
        PlayerController.InputBlocked = false;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name); // 이름으로 (빌드 순서와 무관)
    }

    void GoTitle()
    {
        if (Application.CanStreamedLevelBeLoaded(titleSceneName))
        {
            PlayerController.InputBlocked = false;
            PlayerController.SetCursorLocked(false);
            SceneManager.LoadScene(titleSceneName);
        }
        else Debug.Log($"[ClearScreen] 타이틀로: '{titleSceneName}' 씬이 아직 없어요");
    }

    void SetControls(bool on)
    {
        PlayerController.InputBlocked = !on;
        PlayerController.PointerOverUI = false;
        foreach (var c in controls)
        {
            if (c == null) continue;
            if (c is ToolController tool) tool.Suppressed = !on; // 손에 든 도구도 숨겨서 방이 잘 보이게
            c.enabled = on;
        }
        if (!on) PlayerController.SetCursorLocked(false);
    }
}
