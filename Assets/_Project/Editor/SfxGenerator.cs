using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 메뉴 Cat > Generate Sound Effects: 짧은 효과음 wav를 코드로 합성해 Assets/_Project/Audio/ 에 쓰고,
/// Assets/_Project/Resources/SfxBank.asset 에 연결한다. 모두 44.1kHz 16비트 모노, 최대 진폭 0.5 이하(작게).
/// Audio/cat_meow.wav가 있으면 고양이 울음으로 연결한다 (없으면 비워 둠).
/// </summary>
public static class SfxGenerator
{
    const string AudioFolder = "Assets/_Project/Audio";
    const string BankPath = "Assets/_Project/Resources/SfxBank.asset";
    const int Rate = 44100;

    [MenuItem("Cat/Generate Sound Effects")]
    public static void GenerateAll()
    {
        Directory.CreateDirectory(AudioFolder);
        Directory.CreateDirectory("Assets/_Project/Resources");

        Write("sfx_scrub", Scrub(), fadeOut: false); // 반복 재생: 끝을 줄이면 이음매가 끊긴다
        Write("sfx_dirt_gone", Tok());
        Write("sfx_zone_done", Chime());
        Write("sfx_snap", Pop());
        Write("sfx_curtain", Sweep());
        Write("sfx_clear", Melody());
        Write("sfx_click", Click());
        AssetDatabase.Refresh();

        var bank = AssetDatabase.LoadAssetAtPath<SfxBank>(BankPath);
        if (bank == null)
        {
            bank = ScriptableObject.CreateInstance<SfxBank>();
            AssetDatabase.CreateAsset(bank, BankPath);
        }
        bank.scrub = Load("sfx_scrub");
        bank.dirtGone = Load("sfx_dirt_gone");
        bank.zoneDone = Load("sfx_zone_done");
        bank.snap = Load("sfx_snap");
        bank.curtain = Load("sfx_curtain");
        bank.clear = Load("sfx_clear");
        bank.click = Load("sfx_click");
        bank.catMeow = Load("cat_meow");
        AssignUserClips(bank);
        EditorUtility.SetDirty(bank);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SfxGenerator] 효과음 7개 생성 → {AudioFolder} (고양이 울음: {(bank.catMeow != null ? "있음" : "없음")})");
    }

    static AudioClip Load(string name) => AssetDatabase.LoadAssetAtPath<AudioClip>($"{AudioFolder}/{name}.wav");

    /// <summary>
    /// 사용자가 준비한 mp3(Assets 바로 아래 또는 Audio 폴더)를 Audio 폴더로 옮기고 뱅크에 연결한다.
    /// 있는 것만 합성음 대신 쓰이고, 없으면 합성음 그대로.
    /// </summary>
    static void AssignUserClips(SfxBank bank)
    {
        AudioClip User(string file, bool streaming = false)
        {
            string target = $"{AudioFolder}/{file}";
            if (!File.Exists(target) && File.Exists($"Assets/{file}"))
            {
                string err = AssetDatabase.MoveAsset($"Assets/{file}", target);
                if (!string.IsNullOrEmpty(err)) Debug.LogWarning($"[SfxGenerator] {file} 옮기기 실패: {err}");
            }
            if (AssetImporter.GetAtPath(target) is AudioImporter ai)
            {
                var st = ai.defaultSampleSettings;
                st.loadType = streaming ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
                st.compressionFormat = AudioCompressionFormat.Vorbis;
                st.quality = 0.7f;
                ai.defaultSampleSettings = st;
                ai.forceToMono = !streaming;
                ai.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<AudioClip>(target);
        }
        AudioClip Pick(AudioClip user, AudioClip fallback) => user != null ? user : fallback;

        bank.click = Pick(User("UI 버튼.mp3"), bank.click);
        bank.catMeow = Pick(User("고양이소리1.mp3"), bank.catMeow);
        bank.catMeow2 = User("고양이소리2.mp3");
        bank.snapMug = User("머그컵 두는 소리.mp3");
        bank.snapBook = User("책꽂는 소리.mp3");
        bank.scrubDuster = User("먼지떨이.mp3");
        bank.clear = Pick(User("정리 완료.mp3"), bank.clear);
        bank.toast = User("팝업1.mp3");        // 정리 힌트 말풍선 외 모든 팝업
        bank.arrangeHint = User("팝업2.mp3");  // 정리 힌트 말풍선에만
        bank.titleBgm = User("메인화면브금.mp3", streaming: true);
    }

    // ---- 합성 ------------------------------------------------------------------

    static float[] Buffer(float seconds) => new float[Mathf.CeilToInt(seconds * Rate)];

    /// <summary>먼지 털기·문지르기: 낮게 거른 노이즈에 느린 '쓱싹' 물결. 반복해도 이음매가 튀지 않게 양 끝을 짧게 겹친다</summary>
    static float[] Scrub()
    {
        const float len = 0.8f;
        var raw = Noise(len + 0.1f, 0.06f, 7);
        var s = Buffer(len);
        int fade = (int)(0.1f * Rate);
        for (int i = 0; i < s.Length; i++)
        {
            float v = raw[i];
            if (i < fade) v = Mathf.Lerp(raw[s.Length + i], raw[i], (float)i / fade); // 끝을 처음에 섞어 루프 이음매 제거
            float t = (float)i / s.Length;
            float wave = 0.6f + 0.4f * Mathf.Sin(t * Mathf.PI * 4f); // 한 바퀴에 쓱싹 두 번
            s[i] = v * wave * 0.32f;
        }
        return s;
    }

    /// <summary>더러움 하나 지움: 짧고 부드러운 '톡' (내려가는 사인)</summary>
    static float[] Tok()
    {
        var s = Buffer(0.12f);
        float phase = 0f;
        for (int i = 0; i < s.Length; i++)
        {
            float t = (float)i / Rate;
            float f = Mathf.Lerp(950f, 520f, t / 0.12f);
            phase += 2f * Mathf.PI * f / Rate;
            s[i] = Mathf.Sin(phase) * Mathf.Exp(-t * 38f) * Attack(t, 0.002f) * 0.45f;
        }
        return s;
    }

    /// <summary>구역 완료: 맑은 차임 두 음 (C6 → G6), 종소리 배음</summary>
    static float[] Chime()
    {
        var s = Buffer(1.4f);
        AddBell(s, 1046.5f, 0f, 0.28f, 3.2f);
        AddBell(s, 1568f, 0.12f, 0.24f, 3f);
        return s;
    }

    /// <summary>물건 스냅: 위로 튀는 경쾌한 팝 + 작은 딸깍</summary>
    static float[] Pop()
    {
        var s = Buffer(0.18f);
        float phase = 0f;
        for (int i = 0; i < s.Length; i++)
        {
            float t = (float)i / Rate;
            float f = Mathf.Lerp(420f, 1250f, Mathf.Sqrt(t / 0.06f > 1f ? 1f : t / 0.06f));
            phase += 2f * Mathf.PI * f / Rate;
            s[i] = Mathf.Sin(phase) * Mathf.Exp(-t * 26f) * Attack(t, 0.003f) * 0.42f;
        }
        AddBell(s, 1760f, 0.05f, 0.1f, 18f); // 끝에 반짝
        return s;
    }

    /// <summary>커튼 열기: 2초짜리 부드러운 '쉬익' (거른 노이즈 + 밝아지는 고음 대역)</summary>
    static float[] Sweep()
    {
        const float len = 2.0f;
        var low = Noise(len, 0.05f, 11);
        var high = Noise(len, 0.25f, 23);
        var s = Buffer(len);
        for (int i = 0; i < s.Length; i++)
        {
            float t = (float)i / s.Length;
            float env = Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.7f));           // 천천히 커졌다가 잦아듦
            float bright = Mathf.SmoothStep(0f, 1f, t);                    // 뒤로 갈수록 밝게
            s[i] = (low[i] * (1f - bright * 0.6f) + high[i] * bright * 0.35f) * env * 0.3f;
        }
        AddBell(s, 2093f, 1.05f, 0.05f, 2.5f); // 끝에 작은 반짝임
        return s;
    }

    /// <summary>클리어: 짧은 멜로디 C5 E5 G5 C6 (마지막 음을 길게)</summary>
    static float[] Melody()
    {
        var s = Buffer(1.9f);
        float[] notes = { 523.25f, 659.25f, 783.99f, 1046.5f };
        for (int n = 0; n < notes.Length; n++)
        {
            bool last = n == notes.Length - 1;
            AddBell(s, notes[n], n * 0.15f, last ? 0.26f : 0.2f, last ? 2.2f : 6f);
        }
        AddBell(s, 1318.5f, 0.45f, 0.08f, 2.4f); // 마지막 화음에 E6
        return s;
    }

    /// <summary>UI 클릭: 아주 짧은 '틱'</summary>
    static float[] Click()
    {
        var s = Buffer(0.05f);
        for (int i = 0; i < s.Length; i++)
        {
            float t = (float)i / Rate;
            s[i] = Mathf.Sin(2f * Mathf.PI * 1500f * t) * Mathf.Exp(-t * 90f) * Attack(t, 0.001f) * 0.3f;
        }
        return s;
    }

    // ---- 재료 ------------------------------------------------------------------

    /// <summary>종소리: 기본음 + 비정수 배음 몇 개, 지수 감쇠</summary>
    static void AddBell(float[] s, float freq, float start, float amp, float decay)
    {
        float[] ratios = { 1f, 2.01f, 3.02f, 4.17f };
        float[] gains = { 1f, 0.35f, 0.12f, 0.05f };
        int from = (int)(start * Rate);
        for (int i = from; i < s.Length; i++)
        {
            float t = (float)(i - from) / Rate;
            float env = Mathf.Exp(-t * decay) * Attack(t, 0.004f);
            if (env < 1e-4f && t > 0.1f) break;
            float v = 0f;
            for (int k = 0; k < ratios.Length; k++)
                v += Mathf.Sin(2f * Mathf.PI * freq * ratios[k] * t) * gains[k] * Mathf.Exp(-t * decay * k * 0.6f);
            s[i] += v * env * amp;
        }
    }

    /// <summary>1차 저역 통과 노이즈. alpha가 작을수록 부드럽다(낮은 소리). 진폭을 약 ±1로 맞춘다</summary>
    static float[] Noise(float seconds, float alpha, int seed)
    {
        var rng = new System.Random(seed);
        var s = Buffer(seconds);
        float y = 0f, y2 = 0f, peak = 1e-4f;
        for (int i = 0; i < s.Length; i++)
        {
            float x = (float)(rng.NextDouble() * 2.0 - 1.0);
            y += alpha * (x - y);
            y2 += alpha * (y - y2); // 두 번 걸러 더 부드럽게
            s[i] = y2;
            peak = Mathf.Max(peak, Mathf.Abs(y2));
        }
        for (int i = 0; i < s.Length; i++) s[i] /= peak;
        return s;
    }

    static float Attack(float t, float time) => t >= time ? 1f : t / time;

    // ---- wav 쓰기 ---------------------------------------------------------------

    static void Write(string name, float[] samples, bool fadeOut = true)
    {
        // 끝 5ms 페이드 아웃 (딸깍 방지)
        int fade = fadeOut ? Mathf.Min(samples.Length, (int)(0.005f * Rate)) : 0;
        for (int i = 0; i < fade; i++) samples[samples.Length - 1 - i] *= (float)i / fade;

        string path = $"{AudioFolder}/{name}.wav";
        using var bw = new BinaryWriter(File.Create(path));
        int dataBytes = samples.Length * 2;
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + dataBytes);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1);       // PCM
        bw.Write((short)1);       // 모노
        bw.Write(Rate);
        bw.Write(Rate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(dataBytes);
        foreach (var v in samples) bw.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 32767f));
    }
}
