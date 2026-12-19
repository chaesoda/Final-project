using UnityEngine;

/// <summary>
/// 효과음 재생 창구. 어느 씬에서든 Sfx.Play(...)만 부르면 된다.
/// 처음 부를 때 SfxBank(Resources)를 읽고, 씬이 바뀌어도 남는 "Sfx" 오브젝트(2D AudioSource 2개)를 만든다.
/// 뱅크나 클립이 없으면 조용히 아무것도 하지 않는다 (게임 진행에 영향 없음).
/// </summary>
public static class Sfx
{
    static SfxBank bank;
    static AudioSource oneShot, loop;
    static bool triedLoad;

    public static SfxBank Bank
    {
        get
        {
            if (bank == null && !triedLoad)
            {
                triedLoad = true;
                bank = Resources.Load<SfxBank>("SfxBank");
            }
            return bank;
        }
    }

    // 도메인 리로드를 꺼도 Play 모드마다 처음부터
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { bank = null; oneShot = null; loop = null; triedLoad = false; }

    static bool EnsureSources()
    {
        if (Bank == null) return false;
        if (oneShot != null) return true;
        var go = new GameObject("Sfx");
        Object.DontDestroyOnLoad(go);
        oneShot = go.AddComponent<AudioSource>();
        oneShot.playOnAwake = false;
        oneShot.spatialBlend = 0f;
        loop = go.AddComponent<AudioSource>();
        loop.playOnAwake = false;
        loop.loop = true;
        loop.spatialBlend = 0f;
        return true;
    }

    public static void Play(AudioClip clip, float volume = 1f)
    {
        if (clip == null || !EnsureSources()) return;
        oneShot.PlayOneShot(clip, volume * bank.master);
    }

    // 자주 쓰는 소리
    public static void DirtGone() { if (Bank) Play(bank.dirtGone, 0.8f); }
    public static void ZoneDone() { if (Bank) Play(bank.zoneDone); }
    public static void Snap(string itemId = null)
    {
        if (!Bank) return;
        var clip = itemId == "Book" && bank.snapBook ? bank.snapBook
                 : itemId == "Mug" && bank.snapMug ? bank.snapMug
                 : bank.snap;
        Play(clip);
    }
    public static void Toast() { if (Bank) Play(bank.toast, bank.toastVolume); }
    public static void ArrangeHint() { if (Bank) Play(bank.arrangeHint, bank.toastVolume); }
    public static void Curtain() { if (Bank) Play(bank.curtain); }
    public static void Clear() { if (Bank) Play(bank.clear); }
    public static void Click() { if (Bank) Play(bank.click, 0.8f); }

    /// <summary>문지르는 동안 반복 재생. 매 프레임 불러도 된다</summary>
    public static void SetScrub(bool on, bool duster = false)
    {
        if (!on)
        {
            if (loop != null && loop.isPlaying) loop.Stop();
            return;
        }
        if (Bank == null || !EnsureSources()) return;
        var clip = duster && bank.scrubDuster != null ? bank.scrubDuster : bank.scrub; // 먼지떨이 / 스펀지
        if (clip == null) return;
        if (loop.isPlaying && loop.clip == clip) return;
        loop.clip = clip;
        loop.volume = bank.scrubVolume * bank.master;
        loop.Play();
    }

    /// <summary>고양이 울음: 고양이 위치에서 3D로</summary>
    public static void CatMeow(Vector3 position)
    {
        if (Bank == null) return;
        var clip = bank.catMeow2 != null && (bank.catMeow == null || Random.value < 0.5f) ? bank.catMeow2 : bank.catMeow;
        if (clip == null) return;
        var go = new GameObject("CatMeow");
        go.transform.position = position;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.spatialBlend = 1f;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.minDistance = 1f;
        src.maxDistance = 12f;
        src.volume = bank.catMeowVolume * bank.master;
        src.Play();
        Object.Destroy(go, clip.length + 0.1f);
    }
}
