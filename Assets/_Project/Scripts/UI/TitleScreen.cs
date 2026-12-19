using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// 타이틀 화면 (UI_Spec 5-1, Design/Title.dc.html). Title 씬에 하나.
/// 시작하기 → LivingRoom 씬 / 조작 방법 → 조작 방법 창(ControlsWindow: X·"알겠어요"·Esc) / 종료 → Application.Quit
/// </summary>
public class TitleScreen : MonoBehaviour
{
    [SerializeField] PanelSettings panelSettings;
    [SerializeField] VisualTreeAsset titleTree;
    [SerializeField] string gameSceneName = "LivingRoom";

    UIDocument document;
    VisualElement root;
    ControlsWindow controls; // 조작 방법 창 (UI/Controls.uxml, 게임 메뉴와 같음)
    bool loading;

    void Awake()
    {
        Time.timeScale = 1f;
        UnityEngine.Cursor.lockState = CursorLockMode.None;
        UnityEngine.Cursor.visible = true;
        document = UIHud.CreateDocument("Title Document", panelSettings, titleTree, 0, transform);

        // 타이틀 배경 음악 (씬과 함께 사라지므로 게임 씬에서는 멈춘다)
        var bank = Sfx.Bank;
        if (bank != null && bank.titleBgm != null)
        {
            var bgm = gameObject.AddComponent<AudioSource>();
            bgm.clip = bank.titleBgm;
            bgm.loop = true;
            bgm.spatialBlend = 0f;
            bgm.volume = bank.bgmVolume * bank.master;
            bgm.Play();
        }
    }

    void Start() => Bind();

    void Bind()
    {
        root = document.rootVisualElement;
        Hook("start-button", StartGame);
        Hook("controls-button", () => { Sfx.Toast(); ShowControls(true); }); // 팝업1
        Hook("quit-button", Quit);
        controls = new ControlsWindow(root, () => ShowControls(false)); // X·"알겠어요"
    }

    void Hook(string name, System.Action action)
    {
        var b = root.Q<Button>(name);
        if (b == null) { Debug.LogWarning($"[TitleScreen] 버튼 '{name}'이 없어요"); return; }
        b.clicked += () => { Sfx.Click(); action(); };
    }

    void Update()
    {
        // Play 중 UXML/USS를 고쳐 트리가 다시 만들어지면 다시 연결
        if (document.rootVisualElement != root || (controls != null && !controls.Valid)) Bind();

        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame && IsControlsOpen) ShowControls(false);
    }

    bool IsControlsOpen => controls != null && controls.IsOpen;

    void ShowControls(bool show)
    {
        if (controls != null) controls.Show(show);
    }

    void StartGame()
    {
        if (loading) return;
        loading = true;
        SceneManager.LoadScene(gameSceneName);
    }

    void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
