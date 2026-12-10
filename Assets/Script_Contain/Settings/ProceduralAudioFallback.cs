using UnityEngine;

/// <summary>
/// Tạo các AudioClip tổng hợp nhẹ nhàng bằng code làm fallback khi chưa có file .mp3/.wav
/// gán trong GameAudioLibrary.asset (UI click, hover, matchmaking start/cancel/found).
/// </summary>
public static class ProceduralAudioFallback
{
    private const int SampleRate = 44100;

    private static AudioClip _uiClick;
    private static AudioClip _uiHover;
    private static AudioClip _matchmakingStart;
    private static AudioClip _matchmakingCancel;
    private static AudioClip _matchFound;
    private static AudioClip _armorBreak;

    public static AudioClip GetUiClick()
    {
        if (_uiClick == null)
            _uiClick = CreateToneSequence("Proc_UiClick", 0.055f, new[] { 980f, 1320f }, 0.30f, expDecay: 48f);
        return _uiClick;
    }

    public static AudioClip GetUiHover()
    {
        if (_uiHover == null)
            _uiHover = CreateToneSequence("Proc_UiHover", 0.035f, new[] { 720f }, 0.14f, expDecay: 68f);
        return _uiHover;
    }

    public static AudioClip GetMatchmakingStart()
    {
        if (_matchmakingStart == null)
            _matchmakingStart = CreateChordArpeggio("Proc_MMStart", new[] { 523.25f, 659.25f, 783.99f }, 0.08f, 0.22f, 0.34f);
        return _matchmakingStart;
    }

    public static AudioClip GetMatchmakingCancel()
    {
        if (_matchmakingCancel == null)
            _matchmakingCancel = CreateChordArpeggio("Proc_MMCancel", new[] { 587.33f, 440.00f }, 0.085f, 0.18f, 0.30f);
        return _matchmakingCancel;
    }

    public static AudioClip GetMatchFound()
    {
        if (_matchFound == null)
            _matchFound = CreateChordArpeggio("Proc_MMFound", new[] { 587.33f, 739.99f, 880.00f, 1174.66f }, 0.075f, 0.38f, 0.44f);
        return _matchFound;
    }

    public static AudioClip GetArmorBreak()
    {
        if (_armorBreak == null)
            _armorBreak = CreateChordArpeggio("Proc_ArmorBreak", new[] { 1480f, 920f, 410f }, 0.03f, 0.14f, 0.42f);
        return _armorBreak;
    }

    private static AudioClip CreateToneSequence(string clipName, float duration, float[] freqs, float gain, float expDecay)
    {
        int totalSamples = Mathf.Max(64, Mathf.RoundToInt(duration * SampleRate));
        float[] data = new float[totalSamples];

        for (int i = 0; i < totalSamples; i++)
        {
            float t = i / (float)SampleRate;
            float env = Mathf.Clamp01(t / 0.003f) * Mathf.Exp(-expDecay * t);
            float sum = 0f;
            for (int f = 0; f < freqs.Length; f++)
                sum += Mathf.Sin(2f * Mathf.PI * freqs[f] * t);

            data[i] = Mathf.Clamp((sum / freqs.Length) * env * gain, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateChordArpeggio(string clipName, float[] notesHz, float stepDelay, float noteDuration, float gain)
    {
        float totalDur = ((notesHz.Length - 1) * stepDelay) + noteDuration;
        int totalSamples = Mathf.Max(256, Mathf.RoundToInt(totalDur * SampleRate));
        float[] data = new float[totalSamples];

        for (int n = 0; n < notesHz.Length; n++)
        {
            float startTime = n * stepDelay;
            float freq = notesHz[n];

            int startSample = Mathf.RoundToInt(startTime * SampleRate);
            int noteSamples = Mathf.RoundToInt(noteDuration * SampleRate);

            for (int j = 0; j < noteSamples; j++)
            {
                int idx = startSample + j;
                if (idx >= totalSamples) break;

                float localT = j / (float)SampleRate;
                float attack = Mathf.Clamp01(localT / 0.006f);
                float decay = Mathf.Exp(-10.5f * localT);
                float wave = Mathf.Sin(2f * Mathf.PI * freq * localT) * 0.78f +
                             Mathf.Sin(2f * Mathf.PI * freq * 2f * localT) * 0.22f;

                data[idx] += wave * attack * decay * (gain / Mathf.Max(1f, Mathf.Sqrt(notesHz.Length * 0.6f)));
            }
        }

        for (int i = 0; i < totalSamples; i++)
            data[i] = Mathf.Clamp(data[i], -0.95f, 0.95f);

        AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, SampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
