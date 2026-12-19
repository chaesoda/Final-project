using System;
using UnityEngine.UIElements;

/// <summary>
/// 조작 방법 창 (UI/Controls.uxml). 타이틀 화면과 게임 메뉴가 같이 쓴다.
/// 키 목록은 UXML에 그대로 있고, 여기서는 X·"알겠어요" 버튼 연결과 보이기/숨기기만 한다.
/// </summary>
public class ControlsWindow
{
    readonly VisualElement overlay;
    public bool IsOpen { get; private set; }

    /// <param name="root">Controls.uxml 인스턴스를 품은 문서 루트</param>
    /// <param name="onClose">X·"알겠어요"·Esc로 닫혔을 때</param>
    public ControlsWindow(VisualElement root, Action onClose)
    {
        overlay = root.Q("controls-overlay");
        if (overlay == null) return;
        UIDash.FillAll(overlay); // 줄마다 점선
        Hook(root, "controls-x", onClose);
        Hook(root, "controls-ok", onClose);
        Show(false);
    }

    public bool Valid => overlay != null && overlay.panel != null;

    public void Show(bool show)
    {
        IsOpen = show;
        if (overlay != null) overlay.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
    }

    static void Hook(VisualElement root, string name, Action action)
    {
        var b = root.Q<Button>(name);
        if (b != null) b.clicked += () => { Sfx.Click(); action?.Invoke(); };
    }
}
