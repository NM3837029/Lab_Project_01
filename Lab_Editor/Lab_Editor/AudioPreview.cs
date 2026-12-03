using System.Diagnostics;
using System.Media;

namespace Lab_Editor;

// ======================================================
// AudioPreview - アセット管理ウィンドウ全体で1つだけの「試聴」
//
// 【なぜ1つにまとめたか】
// 以前は音の登録・音の割り当てがそれぞれ自分の SoundPlayer を持っていて、
// 片方で鳴らしたまま別の所で鳴らすと、止めるボタンがどこにあるのか分からなくなった。
// ここでは鳴っている音は常に1つで、どこで鳴らしても前の音は止まる。どこからでも Stop で止められる。
//
// 【できること】
// ・音量を反映して鳴らす（以前の試聴は音量を無視していた）。WAV の中身を読み、音の大きさを掛けた
//   WAV をメモリ上に作って鳴らす。
// ・途中から鳴らす（波形をクリックした位置から）。同じく、指定した位置より後ろだけの WAV を作る。
// ・波形（細かく区切った区間ごとの最小・最大）を作る。
// 試聴できるのは WAV だけ（Windows 標準の SoundPlayer の制約。mp3 / ogg はゲームでは鳴るが、ここでは鳴らない）。
// ======================================================
public static class AudioPreview
{
    private static SoundPlayer? _player;
    private static readonly Stopwatch _clock = new();
    private static double _startSec;      // 鳴らし始めた位置（秒）
    private static bool _loop;

    // 鳴っている音のファイル（鳴っていなければ null）
    public static string? PlayingPath { get; private set; }
    // 鳴っている音の全体の長さ（秒）
    public static double Duration { get; private set; }
    // 鳴らし始めた／止めたとき（ボタンの表示を切り替えるため）
    public static event Action? StateChanged;

    // いま鳴っている位置（秒）。鳴っていなければ -1。
    public static double Position
    {
        get
        {
            if (PlayingPath == null) return -1;
            double p = _startSec + _clock.Elapsed.TotalSeconds;
            if (Duration <= 0) return p;
            if (_loop) return p % Duration;
            if (p >= Duration) { PlayingPath = null; _clock.Reset(); StateChanged?.Invoke(); return -1; } // 最後まで鳴り終わった
            return p;
        }
    }

    public static bool IsPlaying(string? full) =>
        full != null && PlayingPath != null && string.Equals(PlayingPath, full, StringComparison.OrdinalIgnoreCase) && Position >= 0;

    public static bool CanPlay(string? full) =>
        full != null && full.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && File.Exists(full);

    // 鳴らす。volume は 0〜1（ゲームの音量と同じ意味）。startSec は鳴らし始める位置（秒）。
    // 鳴らせなかったら false（WAV でない・ファイルが無い・壊れている）。
    public static bool Play(string full, float volume = 1f, double startSec = 0, bool loop = false)
    {
        Stop();
        if (!CanPlay(full)) return false;
        try
        {
            var wav = WavData.Load(full);
            if (wav == null) return false;
            Duration = wav.Seconds;
            startSec = Math.Clamp(startSec, 0, Math.Max(0, wav.Seconds - 0.05));
            byte[] bytes = wav.Build(volume, startSec);
            _player = new SoundPlayer(new MemoryStream(bytes));
            if (loop) _player.PlayLooping(); else _player.Play();
            PlayingPath = full;
            _startSec = startSec;
            _loop = loop;
            _clock.Restart();
            StateChanged?.Invoke();
            return true;
        }
        catch { Stop(); return false; }
    }

    public static void Stop()
    {
        bool was = PlayingPath != null;
        try { _player?.Stop(); } catch { }
        _player?.Dispose();
        _player = null;
        PlayingPath = null;
        _clock.Reset();
        if (was) StateChanged?.Invoke();
    }

    // ── 波形 ──
    // ファイルごとに作った波形を覚えておく（更新日時が変われば作り直す）。
    private static readonly Dictionary<string, (DateTime when, float[] peaks)> _peakCache = new(StringComparer.OrdinalIgnoreCase);

    // 波形：buckets 個に区切った区間ごとの (最小, 最大) を、-1〜1 で交互に並べた配列。読めなければ null。
    // 素材パネルのサムネイルは別のスレッドで作るので、覚えておく表の読み書きは鍵をかけて1つずつ行う。
    public static float[]? Peaks(string full, int buckets = 600)
    {
        try
        {
            if (!full.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return null;
            var when = File.GetLastWriteTimeUtc(full);
            string key = full + "|" + buckets;
            lock (_peakCache)
                if (_peakCache.TryGetValue(key, out var c) && c.when == when) return c.peaks;
            var wav = WavData.Load(full);
            if (wav == null) return null;
            var p = wav.Peaks(buckets);
            lock (_peakCache) _peakCache[key] = (when, p);
            return p;
        }
        catch { return null; }
    }
}

// ======================================================
// WavData - WAV ファイルの中身（形式と音のデータ）
// PCM 8/16/24/32bit と、32bit 浮動小数に対応する。
// ======================================================
internal sealed class WavData
{
    public short Format;        // 1 = PCM、3 = 浮動小数
    public short Channels;
    public int SampleRate;
    public short Bits;
    public byte[] FmtChunk = Array.Empty<byte>();  // fmt チャンクの中身（作り直す WAV にそのまま書く）
    public byte[] Data = Array.Empty<byte>();      // 音のデータ本体

    public int BlockAlign => Math.Max(1, Channels * Bits / 8);
    public double Seconds => SampleRate > 0 ? (double)Data.Length / BlockAlign / SampleRate : 0;

    public static WavData? Load(string path)
    {
        using var br = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        if (new string(br.ReadChars(4)) != "RIFF") return null;
        br.ReadInt32();
        if (new string(br.ReadChars(4)) != "WAVE") return null;
        var w = new WavData();
        bool haveFmt = false;
        while (br.BaseStream.Position + 8 <= br.BaseStream.Length)
        {
            string id = new string(br.ReadChars(4));
            int size = br.ReadInt32();
            if (size < 0 || br.BaseStream.Position + size > br.BaseStream.Length) size = (int)(br.BaseStream.Length - br.BaseStream.Position);
            if (id == "fmt ")
            {
                w.FmtChunk = br.ReadBytes(size);
                w.Format = BitConverter.ToInt16(w.FmtChunk, 0);
                w.Channels = BitConverter.ToInt16(w.FmtChunk, 2);
                w.SampleRate = BitConverter.ToInt32(w.FmtChunk, 4);
                w.Bits = BitConverter.ToInt16(w.FmtChunk, 14);
                // 拡張形式（WAVE_FORMAT_EXTENSIBLE = 0xFFFE）は、中身の形式を後ろの GUID の先頭2バイトから読む
                if ((ushort)w.Format == 0xFFFE && w.FmtChunk.Length >= 26) w.Format = BitConverter.ToInt16(w.FmtChunk, 24);
                haveFmt = true;
            }
            else if (id == "data") { w.Data = br.ReadBytes(size); break; }
            else br.BaseStream.Seek(size + (size & 1), SeekOrigin.Current); // チャンクは偶数バイトにそろえてある
            if ((size & 1) == 1 && id == "fmt ") br.BaseStream.Seek(1, SeekOrigin.Current);
        }
        if (!haveFmt || w.Channels <= 0 || w.SampleRate <= 0 || w.Bits <= 0) return null;
        if (w.Format != 1 && w.Format != 3) return null;
        return w;
    }

    // 1つの音の値（-1〜1）を読む／書く
    private float Read(int byteIndex)
    {
        switch (Bits)
        {
            case 8: return (Data[byteIndex] - 128) / 128f;
            case 16: return BitConverter.ToInt16(Data, byteIndex) / 32768f;
            case 24: return ((Data[byteIndex] | Data[byteIndex + 1] << 8 | (sbyte)Data[byteIndex + 2] << 16)) / 8388608f;
            case 32: return Format == 3 ? BitConverter.ToSingle(Data, byteIndex) : BitConverter.ToInt32(Data, byteIndex) / 2147483648f;
        }
        return 0;
    }

    private static void Write(byte[] dst, int i, float v, short bits, short format)
    {
        v = Math.Clamp(v, -1f, 1f);
        switch (bits)
        {
            case 8: dst[i] = (byte)Math.Clamp((int)Math.Round(v * 127 + 128), 0, 255); break;
            case 16: BitConverter.TryWriteBytes(dst.AsSpan(i), (short)Math.Clamp((int)Math.Round(v * 32767), -32768, 32767)); break;
            case 24:
                int s = Math.Clamp((int)Math.Round(v * 8388607), -8388608, 8388607);
                dst[i] = (byte)s; dst[i + 1] = (byte)(s >> 8); dst[i + 2] = (byte)(s >> 16); break;
            case 32:
                if (format == 3) BitConverter.TryWriteBytes(dst.AsSpan(i), v);
                else BitConverter.TryWriteBytes(dst.AsSpan(i), (int)Math.Clamp(Math.Round(v * 2147483647.0), int.MinValue, int.MaxValue));
                break;
        }
    }

    // 音量 volume を掛け、startSec より後ろだけを残した WAV ファイルの中身を作る。
    public byte[] Build(float volume, double startSec)
    {
        int bytesPerSample = Bits / 8;
        int start = (int)(startSec * SampleRate) * BlockAlign;
        start = Math.Clamp(start - start % BlockAlign, 0, Data.Length);
        int len = Data.Length - start;
        var body = new byte[len];
        if (Math.Abs(volume - 1f) < 0.001f) Buffer.BlockCopy(Data, start, body, 0, len);
        else
            for (int i = 0; i + bytesPerSample <= len; i += bytesPerSample)
                Write(body, i, Read(start + i) * volume, Bits, Format);

        using var ms = new MemoryStream(44 + FmtChunk.Length + len);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8.ToArray()); bw.Write(4 + 8 + FmtChunk.Length + 8 + len); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(FmtChunk.Length); bw.Write(FmtChunk);
        bw.Write("data"u8.ToArray()); bw.Write(len); bw.Write(body);
        bw.Flush();
        return ms.ToArray();
    }

    // 波形の山と谷（最初のチャンネルだけを見る。左右でほぼ同じなので、見た目には十分）
    public float[] Peaks(int buckets)
    {
        var res = new float[buckets * 2];
        int frames = Data.Length / BlockAlign;
        if (frames == 0) return res;
        int bytesPerSample = Bits / 8;
        for (int b = 0; b < buckets; b++)
        {
            int f0 = (int)((long)frames * b / buckets), f1 = Math.Max(f0 + 1, (int)((long)frames * (b + 1) / buckets));
            // 長い BGM で全部の値を読むと重いので、1区間あたり最大 256 個を飛び飛びに読む
            int step = Math.Max(1, (f1 - f0) / 256);
            float lo = 0, hi = 0;
            for (int f = f0; f < f1; f += step)
            {
                int i = f * BlockAlign;
                if (i + bytesPerSample > Data.Length) break;
                float v = Read(i);
                if (v < lo) lo = v; if (v > hi) hi = v;
            }
            res[b * 2] = lo; res[b * 2 + 1] = hi;
        }
        return res;
    }
}

// ======================================================
// WaveformView - 波形を描き、クリックした位置から鳴らす表示欄
// 鳴っている間は、いまの位置に縦線を出す。
// ======================================================
public sealed class WaveformView : Control
{
    private string? _full;
    private float[]? _peaks;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 33 };

    // 鳴らすときの音量（0〜1）。音の設定の「音量」と同じ値を入れておくと、聞こえ方が一致する。
    public float Volume { get; set; } = 1f;
    // 線の色（種類ごとに変える）
    public Color WaveColor { get; set; } = Color.FromArgb(52, 120, 214);
    public string EmptyText { get; set; } = "WAV ファイルでないため、波形を出せません";
    // 小さな表示（一覧の行の中など）では、文字を出さない
    public bool Compact { get; set; }

    public WaveformView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(250, 251, 252);
        Height = 90;
        Cursor = Cursors.Hand;
        _tick.Tick += (s, e) => { Invalidate(); if (!AudioPreview.IsPlaying(_full)) _tick.Stop(); };
        AudioPreview.StateChanged += OnAudioState;
    }

    private void OnAudioState()
    {
        if (IsDisposed) return;
        if (AudioPreview.IsPlaying(_full)) _tick.Start();
        Invalidate();
    }

    // 表示する音のファイル（絶対パス）。null で空にする。
    public string? File
    {
        get => _full;
        set
        {
            _full = value;
            _peaks = value == null ? null : AudioPreview.Peaks(value, 600);
            _peakMax = _peaks == null || _peaks.Length == 0 ? 0 : _peaks.Max(Math.Abs);
            Invalidate();
        }
    }

    // ファイルの中でいちばん大きな音の大きさ（0〜1）。小さな音のファイルでも形が見えるよう、波形はこれを基準に描く。
    // （実データでも jump01.wav などは最大 -36dB しかなく、そのまま描くと平らな線にしか見えなかった）
    private float _peakMax;
    public static string PeakText(float peak) => peak <= 0.00001f ? "無音" : $"最大 {20 * Math.Log10(peak):0} dB" + (peak < 0.05f ? "（とても小さい音）" : "");

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var r = ClientRectangle;
        using (var border = new Pen(UiTheme.CardBorder)) g.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1);
        if (_peaks == null)
        {
            if (!Compact) TextRenderer.DrawText(g, _full == null ? "" : EmptyText, UiTheme.Small, r, UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int n = _peaks.Length / 2;
        float mid = r.Height / 2f, amp = r.Height / 2f - 3;
        using (var axis = new Pen(Color.FromArgb(225, 228, 233))) g.DrawLine(axis, 1, mid, r.Width - 2, mid);
        using var pen = new Pen(WaveColor);
        // いちばん大きな所が枠いっぱいになるよう拡大し、そこへ音量を掛ける（音量を下げると波形も小さくなる＝聞こえ方とそろう）
        float gain = (_peakMax > 0.0001f ? 1f / _peakMax : 1f) * Volume;
        for (int x = 1; x < r.Width - 1; x++)
        {
            int b = Math.Clamp((x - 1) * n / Math.Max(1, r.Width - 2), 0, n - 1);
            float lo = _peaks[b * 2] * gain, hi = _peaks[b * 2 + 1] * gain;
            g.DrawLine(pen, x, mid - hi * amp, x, mid - lo * amp + 1);
        }
        if (!Compact)
            TextRenderer.DrawText(g, PeakText(_peakMax), UiTheme.Small, new Rectangle(0, 3, r.Width - 6, 16), _peakMax < 0.05f ? UiTheme.NoticeFore : UiTheme.TextMuted, TextFormatFlags.Right);
        if (AudioPreview.IsPlaying(_full) && AudioPreview.Duration > 0)
        {
            float px = 1 + (float)(AudioPreview.Position / AudioPreview.Duration) * (r.Width - 2);
            using var head = new Pen(Color.FromArgb(220, 214, 69, 65), 2);
            g.DrawLine(head, px, 1, px, r.Height - 2);
        }
        if (!Compact && AudioPreview.Duration > 0 && AudioPreview.IsPlaying(_full))
            TextRenderer.DrawText(g, $"{AudioPreview.Position:0.0} / {AudioPreview.Duration:0.0} 秒", UiTheme.Small, new Point(6, 4), UiTheme.TextMuted);
    }

    // クリックした位置から鳴らす。鳴っている音をもう一度クリックすると止める（同じ位置付近なら）。
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_full == null || _peaks == null || e.Button != MouseButtons.Left) return;
        var wav = Kit.WavSeconds(_full) ?? 0;
        double at = Math.Clamp((e.X - 1.0) / Math.Max(1, Width - 2), 0, 1) * wav;
        AudioPreview.Play(_full, Volume, at);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { AudioPreview.StateChanged -= OnAudioState; _tick.Dispose(); }
        base.Dispose(disposing);
    }
}
