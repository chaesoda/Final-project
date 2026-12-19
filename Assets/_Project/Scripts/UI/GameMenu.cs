using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// 메뉴(일시정지) 창 (UI_Spec 5-2, Design/Pause.dc.html). HUD 오른쪽 위 메뉴 버튼이나 Esc로 연다.
/// 열린 동안: Time.timeScale = 0, PlayerController.InputBlocked, 커서 풀림, 도구·집기·쓰다듬기 꺼짐.
/// 메인 화면 → Title 씬 / 조작 방법 → 조작 방법 창(X·"알겠어요"·Esc로 메뉴로) / 종료하기 → Application.Quit.
/// 커튼 연출 중이나 클리어 화면이 떠 있을 때는 열리지 않는다.
/// </summary>
public class GameMenu : MonoBehaviour
{
    [SerializeField] PanelSettings panelSettings;   // Title.PanelSettings (1280×720, 디자인 px 그대로)
    [SerializeField] VisualTreeAsset pauseTree;     // UI/Pause.uxml
    [SerializeField] GameManager game;
    [SerializeField] ClearScreen clearScreen;
    [SerializeField] string titleSceneName = "Title";

    public static GameMenu Instance { get; private set; }
    public bool IsOpen { get; private set; }

    UIDocument document;
    VisualElement root, pauseOverlay;
    ControlsWindow controls;
    float savedTimeScale = 1f;
    Behaviour[] interactions;
    bool[] interactionsWasOn;

    void Awake()
    {
        Instance = this;
        document = UIHud.CreateDocument("Pause Document", panelSettings, pauseTree, 100, transform); // HUD·클리어 화면보다 위
        interactions = new Behaviour[]
        {
            FindFirstObjectByType<ToolController>(),
            FindFirstObjectByType<GrabController>(),
            FindFirstObjectByType<PetInteraction>(),
        };
        interactionsWasOn = new bool[interactions.Length];
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (IsOpen) Time.timeScale = 1f; // 씬을 떠날 때 멈춘 시간이 남지 않게
    }

    void Start() => Bind();

    void Bind()
    {
        root = document.rootVisualElement;
        pauseOverlay = root.Q("pause-overlay");
        Hook("pause-x", Close);
        Hook("pause-title-button", GoTitle);
        Hook("pause-controls-button", () => ShowControls(true));
        Hook("pause-quit-button", Quit);
        controls = new ControlsWindow(root, () => ShowControls(false));
        Refresh();
    }

    void Hook(string name, System.Action action)
    {
        var b = root.Q<Button>(name);
        if (b == null) { Debug.LogWarning($"[GameMenu] 버튼 '{name}'이 없어요"); return; }
        b.clicked += () => { Sfx.Click(); action(); };
    }

    void Update()
    {
        // Play 중 UXML/USS를 고쳐 트리가 다시 만들어지면 다시 연결
        if (document.rootVisualElement != root || (pauseOverlay != null && pauseOverlay.panel == null)) Bind();

        var kb = Keyboard.current;
        if (kb == null || !kb.escapeKey.wasPressedThisFrame) return;
        if (!IsOpen) { if (CanOpen) Open(); }
        else if (controls != null && controls.IsOpen) ShowControls(false); // 조작 방법 → 메뉴로
        else Close();
    }

    /// <summary>커튼 연출 중이거나 클리어 화면이 떠 있으면 열지 않는다</summary>
    public bool CanOpen =>
        !(game != null && game.Current == GameManager.Phase.Finale) &&
        !(clearScreen != null && clearScreen.IsShowing);

    /// <summary>HUD 메뉴 버튼</summary>
    public void Toggle()
    {
        if (IsOpen) Close();
        else if (CanOpen) Open();
    }

    public void Open()
    {
        if (IsOpen) return;
        IsOpen = true;
        savedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        PlayerController.InputBlocked = true;
        PlayerController.SetCursorLocked(false);
        for (int i = 0; i < interactions.Length; i++)
        {
            var c = interactions[i];
            interactionsWasOn[i] = c != null && c.enabled;
            if (c != null) c.enabled = false; // 메뉴 버튼 클릭이 청소·집기로 새지 않게
        }
        if (controls != null) controls.Show(false);
        Sfx.Toast(); // 팝업1
        Refresh();
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        if (controls != null) controls.Show(false);
        Time.timeScale = savedTimeScale;
        PlayerController.InputBlocked = false;
        PlayerController.PointerOverUI = false;
        for (int i = 0; i < interactions.Length; i++)
            if (interactions[i] != null && interactionsWasOn[i]) interactions[i].enabled = true;
        PlayerController.SetCursorLocked(true);
        Refresh();
    }

    void ShowControls(bool show)
    {
        if (controls == null) return;
        if (show) Sfx.Toast(); // 팝업1
        controls.Show(show);
        Refresh();
    }

    /// <summary>메뉴 카드는 조작 방법 창이 떠 있으면 숨기고, 아무것도 안 열렸으면 문서 전체를 숨김(아래 HUD 클릭이 막히지 않게)</summary>
    void Refresh()
    {
        if (root == null) return;
        bool controlsOpen = controls != null && controls.IsOpen;
        root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
        if (pauseOverlay != null) pauseOverlay.style.display = IsOpen && !controlsOpen ? DisplayStyle.Flex : DisplayStyle.None;
    }

    void GoTitle()
    {
        Time.timeScale = 1f;
        IsOpen = false;
        PlayerController.InputBlocked = false;
        PlayerController.SetCursorLocked(false);
        SceneManager.LoadScene(titleSceneName);
    }

    void Quit()
    {
#if UNITY_EDITOR
        Time.timeScale = 1f;
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
