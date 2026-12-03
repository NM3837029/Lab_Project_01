using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Newtonsoft.Json;

namespace Lab_Editor;

// ───────────────────────────────────────────────
//  AnimationEditorForm - スプライトシート（コマが並んだ1枚絵）から動きを作る画面
//
//  【以前の問題】（docs/asset_hub_redesign.md の A1・A2）
//   ・ゲームの形式が「開始コマ〜終了コマの連番、全コマ同じ速さ」しか持てず、コマの並べ替え・削除・複製・
//     コマごとの長さ（決めの絵だけ長く見せる）ができなかった
//   ・範囲は「シートをクリック＝開始、右クリック＝終了」という画面に書かれていない決まりで選んだ
//   ・タイムラインもコマ送りも無く、元に戻すも無かった
//  【この作り】（Aseprite のタイムラインを手本にした）
//   上   : 動き（クリップ）の切り替え帯。「ゲームで流れる」動きに印
//   中央 : 大きなプレビュー（前のコマを薄く重ねられる）と再生の操作（再生・コマ送り・最初／最後・再生速度）
//          その下に「タイムライン」：コマの絵が流す順に並び、幅＝見せる長さ。
//            ドラッグで並べ替え、右の端をドラッグで長さを変える、Delete で削除、Ctrl+D で複製
//          さらに下にシート：クリックでそのコマを、ドラッグで範囲を、選んでいるコマの後ろへ足す
//   右   : 名前・シートの画像・コマの分け方・標準の速さ・ループ・選んだコマの長さ
//  データは animations.json の AnimationClip。コマの順番・長さを変えたときだけ frames / frameMs を書き、
//  連番・同じ速さのままなら以前と同じ書き方（startFrame / endFrame）にする（ファイルが変わらない）。
//  呼び出し側との約束（コンストラクタの引数と ResultSet）は以前のまま。
// ───────────────────────────────────────────────
public class AnimationEditorForm : EditorFormBase
{
    public AnimationSet ResultSet { get; private set; } = null!;

    private readonly string _projectRoot;
    private readonly string _assetId;
    private List<AnimationClip> _clips = new();
    private AnimationClip? _cur;
    private bool _sync;

    // 画像の記憶（パス → シート全体の絵）
    private readonly Dictionary<string, Bitmap?> _sheets = new(StringComparer.OrdinalIgnoreCase);

    private readonly HistoryManager<List<AnimationClip>> _history = new();
    private readonly System.Windows.Forms.Timer _snapTimer = new() { Interval = 500 };

    // 画面の部品
    private readonly FlowLayoutPanel _clipBar = new() { Dock = DockStyle.Fill, WrapContents = false, AutoScroll = false, Padding = new Padding(8, 6, 0, 0), BackColor = UiTheme.PanelBack };
    private readonly Label _gameNote = new() { Dock = DockStyle.Right, AutoSize = false, Width = 380, TextAlign = ContentAlignment.MiddleRight, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Padding = new Padding(0, 0, 10, 0), BackColor = UiTheme.PanelBack };
    private readonly AnimPreviewView _preview = new() { Dock = DockStyle.Fill };
    private readonly AnimTimelineView _timeline = new();
    private readonly Panel _timelineScroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CardBack };
    private readonly ImageViewport _sheetView = new() { Dock = DockStyle.Fill, Placeholder = "シートの画像がありません。素材パネルの画像を、ここへドラッグしてください" };
    private readonly Label _lblTime = new() { AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Margin = new Padding(10, 8, 0, 0) };
    private Button _btnPlay = null!;
    private readonly CheckBox _chkOnion = new() { Text = "前のコマを薄く重ねる", AutoSize = true, Font = UiTheme.Small, Margin = new Padding(12, 7, 0, 0) };
    private readonly ComboBox _speed = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 96, Font = UiTheme.Small, Margin = new Padding(8, 4, 0, 0) };
    private readonly FieldStack _form = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.CardBack, Visible = false,
        Text = "まだ動きがありません。\r\n上の「＋ 動きを追加」で作るか、素材パネルのスプライトシートを、ここへドラッグしてください。",
    };

    private readonly TextBox _txtName = new() { Font = UiTheme.Base };
    private readonly Label _lblSprite = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Tag = "hint" };
    private readonly NumericUpDown _fcx = Kit.Num(1, 64, 0, 1, 80);
    private readonly NumericUpDown _fcy = Kit.Num(1, 64, 0, 1, 80);
    private readonly SliderField _fps = new(1, 60, 1, 0, "ゆっくり", "はやい");
    private readonly CheckBox _loop = new() { Text = "最後のコマまで行ったら最初に戻る（ループ）", AutoSize = true, Font = UiTheme.Base };
    private readonly NumericUpDown _frameMs = Kit.Num(0, 10000, 0, 10, 90);
    private readonly Label _lblFrame = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Tag = "hint" };
    private readonly Label _lblTotal = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, Tag = "hint" };

    // 再生
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private double _elapsedInFrame;   // いまのコマを見せはじめてからの時間（秒）
    private int _seq;                 // いま見せているのが「流す順で何コマ目」か
    private bool _playing;

    public AnimationEditorForm(string projectRoot, AnimationSet animSet)
        : base("アニメーション", "スプライトシートのコマを並べて、動きを作ります。", new Size(1280, 780), new Size(1040, 640))
    {
        _projectRoot = projectRoot;
        _assetId = animSet.assetId ?? "";
        _clips = (animSet.clips ?? new List<AnimationClip>()).Select(CloneClip).ToList();
        foreach (var c in _clips) Materialize(c);

        BuildUi();
        _timer.Tick += Tick;
        _snapTimer.Tick += (s, e) => { _snapTimer.Stop(); CommitNow(); };
        _history.Push(Snapshot());
        InitUndo(Undo, Redo);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
        RebuildClipBar();
        if (_clips.Count > 0) SelectClip(_clips[0]); else ShowClip(null);
    }

    private static AnimationClip CloneClip(AnimationClip c) => new()
    {
        name = c.name, sprite = c.sprite, frameCountX = c.frameCountX, frameCountY = c.frameCountY,
        startFrame = c.startFrame, endFrame = c.endFrame, fps = c.fps, loop = c.loop,
        frames = c.frames?.ToList(), frameMs = c.frameMs?.ToList(),
    };

    // 編集しやすいよう、どの動きも「コマの順番」と「コマごとの長さ」を必ず持つ形にする（保存のときに元の書き方へ戻す）。
    private static void Materialize(AnimationClip c)
    {
        if (c.frames == null || c.frames.Count == 0)
            c.frames = c.endFrame >= c.startFrame ? Enumerable.Range(c.startFrame, c.endFrame - c.startFrame + 1).ToList() : new List<int> { c.startFrame };
        c.frameMs ??= new List<int>();
        while (c.frameMs.Count < c.frames.Count) c.frameMs.Add(0);
        if (c.frameMs.Count > c.frames.Count) c.frameMs.RemoveRange(c.frames.Count, c.frameMs.Count - c.frames.Count);
    }

    // 保存用の形にする：連番で、全部「標準の長さ」なら、以前と同じ startFrame / endFrame だけの書き方へ戻す。
    private static AnimationClip Normalize(AnimationClip src)
    {
        var c = CloneClip(src);
        var f = c.frames ?? new List<int> { c.startFrame };
        var ms = c.frameMs ?? new List<int>();
        bool sequential = f.Count > 0 && f.Select((v, i) => v == f[0] + i).All(x => x);
        bool defaultLen = ms.All(x => x <= 0);
        c.startFrame = f.Count > 0 ? f[0] : c.startFrame;
        c.endFrame = f.Count > 0 ? f[^1] : c.endFrame;
        if (sequential && defaultLen) { c.frames = null; c.frameMs = null; }
        else { c.frames = f.ToList(); c.frameMs = defaultLen ? null : ms.Take(f.Count).ToList(); }
        return c;
    }

    // ── 画面の組み立て ───────────────────────────
    private void BuildUi()
    {
        // 上：動きの切り替え帯
        var top = new Panel { Dock = DockStyle.Top, Height = UiTheme.S(this, 40), BackColor = UiTheme.PanelBack };
        top.Controls.Add(_clipBar);
        top.Controls.Add(_gameNote);
        var topLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.CardBorder };

        // 中央上：プレビュー＋再生の操作
        var pvHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var transport = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 38), WrapContents = false, Padding = new Padding(8, 4, 0, 0), BackColor = UiTheme.PanelBack };
        var tip = new ToolTip();
        Button T(string text, Action a, string t) { var b = Kit.Btn(text, a); b.Margin = new Padding(0, 0, 4, 0); tip.SetToolTip(b, t); transport.Controls.Add(b); return b; }
        T("|◀", () => Seek(0), "最初のコマ（Home）");
        T("◀ 前", () => Step(-1), "前のコマ（←）");
        _btnPlay = T("▶ 再生", TogglePlay, "再生／一時停止（Space）");
        _btnPlay.MinimumSize = new Size(UiTheme.S(this, 84), 0);
        T("次 ▶", () => Step(1), "次のコマ（→）");
        T("▶|", () => Seek(int.MaxValue), "最後のコマ（End）");
        _speed.Items.AddRange(new object[] { "速さ ×0.25", "速さ ×0.5", "速さ ×1", "速さ ×2" });
        _speed.SelectedIndex = 2;
        tip.SetToolTip(_speed, "プレビューの再生速度（保存はされません。ゲームでは ×1 で流れます）");
        transport.Controls.Add(_speed);
        transport.Controls.Add(_chkOnion);
        transport.Controls.Add(_lblTime);
        _chkOnion.CheckedChanged += (s, e) => { _preview.Onion = _chkOnion.Checked; ShowFrame(); };
        pvHost.Controls.Add(_preview);
        pvHost.Controls.Add(transport);
        AssetDrop.Attach(_preview, k => k == AssetFileKind.Image, SetSheet);

        // 下：タイムライン（横いっぱい）。上：プレビュー｜シート を横に並べる（画面の横幅を活かし、どちらも十分な高さで見せる）
        var tlHost = new Panel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 138), BackColor = UiTheme.CardBack };
        var tlCap = new Label
        {
            Dock = DockStyle.Top, Height = UiTheme.S(this, 22), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true,
            Text = "タイムライン（幅＝見せる長さ）　ドラッグで並べ替え・右の端で長さ　Delete 削除　Ctrl+D 複製",
        };
        _timelineScroll.Controls.Add(_timeline);
        tlHost.Controls.Add(_timelineScroll);
        tlHost.Controls.Add(tlCap);
        _timelineScroll.SizeChanged += (s, e) => _timeline.FitHeight(_timelineScroll.ClientSize.Height);
        _timeline.SeekRequested += i => { Pause(); Seek(i); };
        _timeline.FramesEdited += (immediate) => { AfterFramesEdit(immediate); };
        _timeline.KeyCommand += TimelineKey;
        _timeline.ContextRequested += ShowTimelineMenu;
        var shHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var shCap = new Label
        {
            Dock = DockStyle.Top, Height = UiTheme.S(this, 36), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true,
            Text = "スプライトシート（青＝使っているコマ）\r\nクリックでそのコマを、ドラッグで範囲を、選んでいるコマの後ろへ足す",
        };
        shHost.Controls.Add(_sheetView);
        shHost.Controls.Add(shCap);
        _sheetView.Overlay = DrawSheetOverlay;
        _sheetView.MouseDown += SheetMouseDown;
        _sheetView.MouseMove += SheetMouseMove;
        _sheetView.MouseUp += SheetMouseUp;
        AssetDrop.Attach(_sheetView, k => k == AssetFileKind.Image, SetSheet);

        var viewSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, BackColor = UiTheme.CardBorder };
        viewSplit.Panel1.Controls.Add(pvHost);
        viewSplit.Panel2.Controls.Add(shHost);
        viewSplit.HandleCreated += (s, e) => SplitLayout.Apply(viewSplit, 220, 180, Math.Max(221, (int)(viewSplit.Width * 0.55)));
        viewSplit.SizeChanged += (s, e) => { if (viewSplit.Panel1MinSize == 0) SplitLayout.Apply(viewSplit, 220, 180, Math.Max(221, (int)(viewSplit.Width * 0.55))); };
        var centerSplit = new Panel { Dock = DockStyle.Fill };
        centerSplit.Controls.Add(viewSplit);
        centerSplit.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.CardBorder });
        centerSplit.Controls.Add(tlHost);

        // 右：設定
        var right = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        right.Controls.Add(_form);
        BuildForm();

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel2, BackColor = UiTheme.CardBorder };
        split.Panel1.Controls.Add(centerSplit);
        split.Panel2.Controls.Add(right);
        split.HandleCreated += (s, e) => SplitLayout.Apply(split, 360, 280, Math.Max(361, split.Width - 300));
        split.SizeChanged += (s, e) => { if (split.Panel2MinSize == 0) SplitLayout.Apply(split, 360, 280, Math.Max(361, split.Width - 300)); };

        Body.Controls.Add(split);
        Body.Controls.Add(_empty);
        Body.Controls.Add(topLine);
        Body.Controls.Add(top);

        var tip2 = new ToolTip();
        Button B(string text, Action a, string t, bool danger = false) { var b = Kit.Btn(text, a, danger: danger); tip2.SetToolTip(b, t); LeftBar.Controls.Add(b); return b; }
        B("＋ 動きを追加", AddClip, "新しい動き（クリップ）を作ります。選んでいる動きと同じシートから始めます");
        B("複製", DuplicateClip, "選んでいる動きを複製します");
        B("削除", DeleteClip, "選んでいる動きを削除します", danger: true);
    }

    private void BuildForm()
    {
        _form.AddItem(Kit.Field("動きの名前", _txtName, "ゲームのスクリプトが、この名前で動きを呼び出します（例: Idle＝待機、Walk＝歩く）。"));
        _form.AddItem(Kit.Heading("スプライトシート"));
        _form.AddItem(_lblSprite);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 0) };
        row.Controls.Add(Kit.Btn("素材パネルで表示", () => { if (_cur?.sprite is { Length: > 0 } sp) Hub?.RevealAsset(sp); }));
        row.Controls.Add(Kit.Btn("分け方を推定", GuessDivision));
        _form.AddItem(row);
        _form.AddItem(Kit.Hint("シートは、素材パネルの画像をダブルクリックするか、プレビュー・シートへドラッグして選びます。"));
        var cut = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        cut.Controls.Add(Kit.Field("横に何コマ", _fcx, null, 110));
        cut.Controls.Add(new Panel { Width = 10, Height = 1 });
        cut.Controls.Add(Kit.Field("縦に何コマ", _fcy, null, 110));
        _form.AddItem(cut);

        _form.AddItem(Kit.Heading("速さ"));
        _form.AddItem(Kit.Field("標準の速さ（1秒に切り替えるコマ数）", _fps, "長さを「標準」にしたコマは、この速さで切り替わります。歩きなら 8〜12、速い攻撃なら 16〜24 くらいが目安です。"));
        _form.AddItem(_loop);
        _form.AddItem(_lblTotal);

        _form.AddItem(Kit.Heading("選んでいるコマ"));
        _form.AddItem(_lblFrame);
        _form.AddItem(Kit.Field("このコマを見せる長さ（ミリ秒）", _frameMs, "0 にすると「標準」（標準の速さどおり）。決めの絵だけ長く見せたいときに使います。タイムラインでコマの右の端をドラッグしても変えられます。"));

        _txtName.TextChanged += (s, e) => Edit(c => c.name = _txtName.Text, rebuildBar: true);
        _fcx.ValueChanged += (s, e) => Edit(c => c.frameCountX = (int)_fcx.Value);
        _fcy.ValueChanged += (s, e) => Edit(c => c.frameCountY = (int)_fcy.Value);
        _fps.ValueChanged += (s, e) => Edit(c => c.fps = (float)_fps.Value);
        _loop.CheckedChanged += (s, e) => Edit(c => c.loop = _loop.Checked, immediate: true);
        _frameMs.ValueChanged += (s, e) =>
        {
            if (_sync || _cur?.frameMs == null) return;
            foreach (int i in _timeline.SelectedIndices) if (i < _cur.frameMs.Count) _cur.frameMs[i] = (int)_frameMs.Value;
            AfterFramesEdit(immediate: false);
        };
    }

    // 入力欄の変更を、選択中の動きへ書き戻す。
    private void Edit(Action<AnimationClip> apply, bool immediate = false, bool rebuildBar = false)
    {
        if (_sync || _cur == null) return;
        apply(_cur);
        MarkDirty();
        if (rebuildBar) RebuildClipBar();
        RefreshViews();
        if (immediate) CommitNow(); else { _snapTimer.Stop(); _snapTimer.Start(); }
    }

    // タイムラインでコマの順番・長さを変えたあと
    private void AfterFramesEdit(bool immediate)
    {
        MarkDirty();
        if (_cur != null) _seq = Math.Clamp(_seq, 0, Math.Max(0, (_cur.frames?.Count ?? 1) - 1));
        RefreshViews();
        if (immediate) CommitNow(); else { _snapTimer.Stop(); _snapTimer.Start(); }
    }

    // ── 画像 ────────────────────────────────────
    private Bitmap? Sheet(string rel)
    {
        if (string.IsNullOrEmpty(rel)) return null;
        if (_sheets.TryGetValue(rel, out var b)) return b;
        b = Kit.LoadBitmap(Path.Combine(_projectRoot, rel.Replace('/', '\\')));
        _sheets[rel] = b;
        return b;
    }

    // シートから、指定コマの位置（シート上の矩形）。範囲外なら空。
    private static Rectangle FrameRect(Bitmap? sheet, AnimationClip c, int index)
    {
        if (sheet == null || c.frameCountX <= 0 || c.frameCountY <= 0) return Rectangle.Empty;
        int cw = sheet.Width / c.frameCountX, ch = sheet.Height / c.frameCountY;
        if (cw <= 0 || ch <= 0 || index < 0) return Rectangle.Empty;
        int col = index % c.frameCountX, row = index / c.frameCountX;
        if (row >= c.frameCountY) return Rectangle.Empty;
        return new Rectangle(col * cw, row * ch, cw, ch);
    }

    // ゲームで実際に流れる動き（クリップ）の名前。
    // ゲーム本体は動きを切り替えず、std::map（名前の順）の最初の1つだけを流す（AnimationController::LoadForAsset）。
    // std::map の並びは UTF-8 のバイト順なので、ここでも文字コードの順（Ordinal）で比べる。
    public static string? GameClipName(List<AnimationClip> clips) =>
        clips.Select(c => c.name ?? "").OrderBy(n => n, StringComparer.Ordinal).FirstOrDefault();

    // ── 動きの切り替え帯 ─────────────────────────
    private void RebuildClipBar()
    {
        _clipBar.SuspendLayout();
        foreach (Control c in _clipBar.Controls.Cast<Control>().ToList()) { _clipBar.Controls.Remove(c); c.Dispose(); }
        string? game = GameClipName(_clips);
        foreach (var clip in _clips)
        {
            var c = clip;
            var rb = new RadioButton
            {
                Appearance = Appearance.Button, AutoSize = true, FlatStyle = FlatStyle.Flat, Font = UiTheme.Base, Checked = c == _cur,
                Text = (c.name.Length > 0 ? c.name : "（名前なし）") + (c.name == game && _clips.Count > 1 ? "  ★" : ""),
                Margin = new Padding(0, 0, 4, 0), Padding = new Padding(6, 1, 6, 1), BackColor = UiTheme.CardBack, TextAlign = ContentAlignment.MiddleCenter,
            };
            rb.FlatAppearance.BorderColor = UiTheme.CardBorder;
            rb.FlatAppearance.CheckedBackColor = UiTheme.CardSelectedBack;
            rb.Click += (s, e) => { if (_cur != c) SelectClip(c); };
            _clipBar.Controls.Add(rb);
        }
        _clipBar.ResumeLayout();
        _gameNote.Text = _clips.Count == 0 ? "" : $"ゲームで流れるのは、名前の順で最初の動き「{game}」です" + (_clips.Count > 1 ? "（★）" : "");
    }

    private void SelectClip(AnimationClip c)
    {
        _cur = c;
        foreach (RadioButton rb in _clipBar.Controls.OfType<RadioButton>()) rb.Checked = rb.Text.StartsWith(c.name.Length > 0 ? c.name : "（名前なし）") && _clipBar.Controls.IndexOf(rb) == _clips.IndexOf(c);
        ShowClip(c);
    }

    private void ShowClip(AnimationClip? c)
    {
        _empty.Visible = c == null;
        Pause();
        if (c == null) { _timeline.SetClip(null, null); _preview.SetFrame(null, Rectangle.Empty, Rectangle.Empty); _sheetView.Image = null; RefreshAssetHint(); return; }
        _empty.SendToBack();
        _sync = true;
        _txtName.Text = c.name;
        _fcx.Value = Math.Clamp(c.frameCountX, 1, 64);
        _fcy.Value = Math.Clamp(c.frameCountY, 1, 64);
        _fps.Value = c.fps;
        _loop.Checked = c.loop;
        _sync = false;
        _seq = 0;
        _timeline.SetClip(c, Sheet(c.sprite));
        _timeline.Select(0);
        _form.ScrollToTop();
        RefreshViews();
        StartPlay();
        RefreshAssetHint();
    }

    // プレビュー・タイムライン・シート・右の表示を、いまの動きに合わせて描き直す。
    private void RefreshViews()
    {
        if (_cur == null) return;
        var sheet = Sheet(_cur.sprite);
        _lblSprite.Text = string.IsNullOrEmpty(_cur.sprite) ? "シートの画像：なし" : $"{_cur.sprite}" + (sheet == null ? "　⚠ 見つかりません" : $"　{sheet.Width}×{sheet.Height}px（1コマ {sheet.Width / Math.Max(1, _cur.frameCountX)}×{sheet.Height / Math.Max(1, _cur.frameCountY)}）");
        _lblSprite.ForeColor = sheet == null && !string.IsNullOrEmpty(_cur.sprite) ? Color.Firebrick : UiTheme.TextMuted;
        _sheetView.Image = sheet;
        _sheetView.Invalidate();
        _timeline.SetClip(_cur, sheet);
        int n = _cur.frames?.Count ?? 0;
        double total = Enumerable.Range(0, n).Sum(i => DurationOf(_cur, i));
        _lblTotal.Text = $"全体 {total:0.00}秒（{n}コマ）　{(_cur.loop ? "くり返す" : "1回で止まる")}";
        UpdateFrameFields();
        ShowFrame();
    }

    private void UpdateFrameFields()
    {
        if (_cur?.frames == null) return;
        var sel = _timeline.SelectedIndices;
        _sync = true;
        if (sel.Count == 0) { _lblFrame.Text = "タイムラインでコマを選んでください"; _frameMs.Enabled = false; }
        else
        {
            int i = sel[0];
            _frameMs.Enabled = true;
            _lblFrame.Text = sel.Count > 1 ? $"{sel.Count} コマを選んでいます（長さは全部に入ります）" : $"{i + 1} コマ目（シートの {_cur.frames[i]} 番）　見せる長さ {DurationOf(_cur, i) * 1000:0}ms";
            Kit.SetNum(_frameMs, _cur.frameMs != null && i < _cur.frameMs.Count ? _cur.frameMs[i] : 0);
        }
        _sync = false;
    }

    // n コマ目（流す順）を見せる長さ（秒）。ゲームの AnimationClip::DurationAt と同じ決まり。
    private static double DurationOf(AnimationClip c, int seq)
    {
        if (c.frameMs != null && seq < c.frameMs.Count && c.frameMs[seq] > 0) return c.frameMs[seq] / 1000.0;
        return c.fps > 0 ? 1.0 / c.fps : 0;
    }

    // ── 再生 ────────────────────────────────────
    private double SpeedFactor => _speed.SelectedIndex switch { 0 => 0.25, 1 => 0.5, 3 => 2, _ => 1 };

    private void StartPlay()
    {
        if (_cur == null || Sheet(_cur.sprite) == null || (_cur.frames?.Count ?? 0) == 0) { UpdatePlayButton(); return; }
        if (!_cur.loop && _seq >= _cur.frames!.Count - 1) _seq = 0; // 1回だけの動きが終わっていたら、最初から
        _playing = true;
        _elapsedInFrame = 0;
        _clock.Restart();
        _timer.Start();
        UpdatePlayButton();
    }

    private void Pause() { _playing = false; _timer.Stop(); UpdatePlayButton(); }
    private void TogglePlay() { if (_playing) Pause(); else StartPlay(); }
    private void UpdatePlayButton() { if (_btnPlay != null) _btnPlay.Text = _playing ? "⏸ 止める" : "▶ 再生"; }

    private void Tick(object? sender, EventArgs e)
    {
        if (_cur?.frames == null || _cur.frames.Count == 0) return;
        _elapsedInFrame += _clock.Elapsed.TotalSeconds * SpeedFactor;
        _clock.Restart();
        bool changed = false;
        for (int guard = 0; guard < 200; guard++)
        {
            double d = DurationOf(_cur, _seq);
            if (d <= 0 || _elapsedInFrame < d) break;
            _elapsedInFrame -= d;
            if (_seq + 1 >= _cur.frames.Count)
            {
                if (_cur.loop) _seq = 0;
                else { Pause(); break; }
            }
            else _seq++;
            changed = true;
        }
        if (changed) ShowFrame();
    }

    private void Step(int d)
    {
        if (_cur?.frames == null || _cur.frames.Count == 0) return;
        Pause();
        int n = _cur.frames.Count;
        _seq = ((_seq + d) % n + n) % n;
        _timeline.Select(_seq);
        UpdateFrameFields();
        ShowFrame();
    }

    private void Seek(int i)
    {
        if (_cur?.frames == null || _cur.frames.Count == 0) return;
        _seq = Math.Clamp(i, 0, _cur.frames.Count - 1);
        _elapsedInFrame = 0;
        if (!_playing) { _timeline.Select(_seq); UpdateFrameFields(); }
        ShowFrame();
    }

    private void ShowFrame()
    {
        if (_cur?.frames == null || _cur.frames.Count == 0) { _preview.SetFrame(null, Rectangle.Empty, Rectangle.Empty); _lblTime.Text = ""; return; }
        _seq = Math.Clamp(_seq, 0, _cur.frames.Count - 1);
        var sheet = Sheet(_cur.sprite);
        var r = FrameRect(sheet, _cur, _cur.frames[_seq]);
        int prev = _seq > 0 ? _seq - 1 : (_cur.loop ? _cur.frames.Count - 1 : -1);
        var pr = prev >= 0 && prev != _seq ? FrameRect(sheet, _cur, _cur.frames[prev]) : Rectangle.Empty;
        _preview.SetFrame(sheet, r, pr);
        _timeline.Playhead = _seq;
        double at = Enumerable.Range(0, _seq).Sum(i => DurationOf(_cur, i));
        _lblTime.Text = $"{_seq + 1} / {_cur.frames.Count} コマ　{at:0.00}秒";
        _sheetView.Invalidate();
    }

    // ── シートの重ね描きとクリック・ドラッグ ──────
    private int _sheetDragFrom = -1, _sheetDragTo = -1;

    private int SheetCellAt(Point p)
    {
        if (_cur == null || _sheetView.Image == null || _sheetView.ImageRect.IsEmpty) return -1;
        var r = _sheetView.ImageRect;
        if (!r.Contains(p)) return -1;
        int fx = Math.Max(1, _cur.frameCountX), fy = Math.Max(1, _cur.frameCountY);
        int col = Math.Clamp((int)((p.X - r.X) / (r.Width / fx)), 0, fx - 1);
        int row = Math.Clamp((int)((p.Y - r.Y) / (r.Height / fy)), 0, fy - 1);
        return row * fx + col;
    }

    private void DrawSheetOverlay(Graphics g, RectangleF r, float k)
    {
        if (_cur == null) return;
        int fx = Math.Max(1, _cur.frameCountX), fy = Math.Max(1, _cur.frameCountY);
        float cw = r.Width / fx, ch = r.Height / fy;
        var used = new HashSet<int>(_cur.frames ?? new List<int>());
        using var usedBrush = new SolidBrush(Color.FromArgb(70, 0, 160, 255));
        using var gridPen = new Pen(Color.FromArgb(120, 255, 255, 255));
        using var curPen = new Pen(Color.FromArgb(255, 255, 200, 0), 2);
        using var dragBrush = new SolidBrush(Color.FromArgb(90, 255, 200, 0));
        foreach (int i in used) if (i >= 0 && i < fx * fy) g.FillRectangle(usedBrush, r.X + (i % fx) * cw, r.Y + (i / fx) * ch, cw, ch);
        if (_sheetDragFrom >= 0)
            for (int i = Math.Min(_sheetDragFrom, _sheetDragTo); i <= Math.Max(_sheetDragFrom, _sheetDragTo); i++)
                g.FillRectangle(dragBrush, r.X + (i % fx) * cw, r.Y + (i / fx) * ch, cw, ch);
        for (int x = 0; x <= fx; x++) g.DrawLine(gridPen, r.X + x * cw, r.Y, r.X + x * cw, r.Bottom);
        for (int y = 0; y <= fy; y++) g.DrawLine(gridPen, r.X, r.Y + y * ch, r.Right, r.Y + y * ch);
        if (_cur.frames != null && _seq < _cur.frames.Count)
        {
            int f = _cur.frames[_seq];
            if (f < fx * fy) g.DrawRectangle(curPen, r.X + (f % fx) * cw + 2, r.Y + (f / fx) * ch + 2, cw - 4, ch - 4);
        }
        for (int i = 0; i < fx * fy && cw > 26 && ch > 18; i++)
            TextRenderer.DrawText(g, i.ToString(), UiTheme.Small, new Point((int)(r.X + (i % fx) * cw + 3), (int)(r.Y + (i / fx) * ch + 1)), Color.White);
    }

    private void SheetMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        int i = SheetCellAt(e.Location);
        if (i < 0) return;
        _sheetDragFrom = _sheetDragTo = i;
        _sheetView.Invalidate();
    }

    private void SheetMouseMove(object? sender, MouseEventArgs e)
    {
        if (_sheetDragFrom < 0) return;
        int i = SheetCellAt(e.Location);
        if (i >= 0 && i != _sheetDragTo) { _sheetDragTo = i; _sheetView.Invalidate(); }
    }

    // 離したとき：押した所から離した所までのコマを、タイムラインで選んでいるコマの後ろへ足す
    private void SheetMouseUp(object? sender, MouseEventArgs e)
    {
        if (_sheetDragFrom < 0 || _cur?.frames == null) { _sheetDragFrom = -1; return; }
        int a = _sheetDragFrom, b = _sheetDragTo;
        _sheetDragFrom = _sheetDragTo = -1;
        var add = a <= b ? Enumerable.Range(a, b - a + 1).ToList() : Enumerable.Range(b, a - b + 1).Reverse().ToList();
        var sel = _timeline.SelectedIndices;
        int at = sel.Count > 0 ? sel.Max() + 1 : _cur.frames.Count;
        _cur.frames.InsertRange(at, add);
        _cur.frameMs!.InsertRange(at, add.Select(_ => 0));
        _timeline.SelectRange(at, at + add.Count - 1);
        _seq = at;
        AfterFramesEdit(immediate: true);
    }

    // ── タイムラインの操作 ──
    private void TimelineKey(Keys k)
    {
        switch (k)
        {
            case Keys.Delete: DeleteFrames(); break;
            case Keys.Control | Keys.D: DuplicateFrames(); break;
            case Keys.Left: Step(-1); break;
            case Keys.Right: Step(1); break;
            case Keys.Home: Pause(); Seek(0); break;
            case Keys.End: Pause(); Seek(int.MaxValue); break;
            case Keys.Space: TogglePlay(); break;
        }
    }

    private void DeleteFrames()
    {
        if (_cur?.frames == null) return;
        var sel = _timeline.SelectedIndices.OrderByDescending(x => x).ToList();
        if (sel.Count == 0) return;
        if (sel.Count >= _cur.frames.Count) { Hub?.ShowStatus("動きには、少なくとも1コマ要ります"); System.Media.SystemSounds.Beep.Play(); return; }
        foreach (int i in sel) { _cur.frames.RemoveAt(i); _cur.frameMs!.RemoveAt(i); }
        int next = Math.Min(sel.Min(), _cur.frames.Count - 1);
        _timeline.Select(next);
        _seq = next;
        AfterFramesEdit(immediate: true);
    }

    private void DuplicateFrames()
    {
        if (_cur?.frames == null) return;
        var sel = _timeline.SelectedIndices.OrderBy(x => x).ToList();
        if (sel.Count == 0) return;
        int at = sel.Max() + 1;
        var f = sel.Select(i => _cur.frames[i]).ToList();
        var ms = sel.Select(i => _cur.frameMs![i]).ToList();
        _cur.frames.InsertRange(at, f);
        _cur.frameMs!.InsertRange(at, ms);
        _timeline.SelectRange(at, at + f.Count - 1);
        _seq = at;
        AfterFramesEdit(immediate: true);
    }

    private void ShowTimelineMenu(Point screen)
    {
        var m = new ContextMenuStrip { Font = UiTheme.Base };
        bool any = _timeline.SelectedIndices.Count > 0;
        m.Items.Add("複製（Ctrl+D）", null, (s, e) => DuplicateFrames()).Enabled = any;
        m.Items.Add("削除（Delete）", null, (s, e) => DeleteFrames()).Enabled = any;
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("長さを標準に戻す", null, (s, e) => SetSelectedMs(_ => 0)).Enabled = any;
        m.Items.Add("長さを2倍にする", null, (s, e) => SetSelectedMs(i => (int)Math.Round(DurationOf(_cur!, i) * 2000))).Enabled = any;
        m.Items.Add("全部のコマの長さを標準に戻す", null, (s, e) => { if (_cur?.frameMs == null) return; for (int i = 0; i < _cur.frameMs.Count; i++) _cur.frameMs[i] = 0; AfterFramesEdit(true); });
        m.Items.Add("並びを逆にする", null, (s, e) =>
        {
            if (_cur?.frames == null) return;
            _cur.frames.Reverse(); _cur.frameMs!.Reverse(); AfterFramesEdit(true);
        });
        m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
        m.Show(screen);
    }

    private void SetSelectedMs(Func<int, int> f)
    {
        if (_cur?.frameMs == null) return;
        foreach (int i in _timeline.SelectedIndices) _cur.frameMs[i] = f(i);
        AfterFramesEdit(immediate: true);
    }

    // ── 動きの操作 ──────────────────────────────
    private void AddClip()
    {
        // 直前の動きと同じシート・分け方から始めると、続けて作りやすい。
        string name = UniqueName(_clips.Count == 0 ? "Idle" : "clip");
        var c = new AnimationClip { name = name, fps = 12f };
        if (_cur != null) { c.sprite = _cur.sprite; c.frameCountX = _cur.frameCountX; c.frameCountY = _cur.frameCountY; }
        Materialize(c);
        _clips.Add(c);
        AfterClipsChange(c);
        _txtName.Focus(); _txtName.SelectAll();
    }

    private string UniqueName(string stem)
    {
        if (!_clips.Any(c => c.name == stem)) return stem;
        int n = 2;
        while (_clips.Any(c => c.name == stem + n)) n++;
        return stem + n;
    }

    private void DuplicateClip()
    {
        if (_cur == null) return;
        var c = CloneClip(_cur);
        c.name = UniqueName(_cur.name + "_copy");
        _clips.Insert(_clips.IndexOf(_cur) + 1, c);
        AfterClipsChange(c);
    }

    private void DeleteClip()
    {
        if (_cur == null) return;
        if (MessageBox.Show($"動き「{_cur.name}」を削除しますか？\n（元に戻す（Ctrl+Z）で戻せます）", "動きの削除", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        int i = _clips.IndexOf(_cur);
        _clips.Remove(_cur);
        AfterClipsChange(_clips.Count > 0 ? _clips[Math.Min(i, _clips.Count - 1)] : null);
    }

    private void AfterClipsChange(AnimationClip? select)
    {
        MarkDirty();
        _cur = select;
        RebuildClipBar();
        ShowClip(select);
        CommitNow();
    }

    // シートの画像を差し替える（素材パネルから）。動きが1つも無ければ、その画像で動きを作る。
    private void SetSheet(string rel)
    {
        rel = AssetLibrary.Normalize(rel);
        if (_cur == null)
        {
            var c = new AnimationClip { name = UniqueName("Idle"), fps = 12f, sprite = rel };
            Materialize(c);
            _clips.Add(c);
            _cur = c;
            GuessDivision();
            AfterClipsChange(c);
            return;
        }
        _cur.sprite = rel;
        _sheets.Remove(rel);
        // 分け方が 1×1 のままなら、画像の形から推定する（横長のシートを1コマとして読んでしまわないように）
        if (_cur.frameCountX <= 1 && _cur.frameCountY <= 1) GuessDivision();
        MarkDirty();
        ShowClip(_cur);
        CommitNow();
    }

    // コマの分け方を、画像の形から推定する：コマは正方形だと仮定し、短い辺を1コマの大きさとみなす。
    private void GuessDivision()
    {
        if (_cur == null || Sheet(_cur.sprite) is not Bitmap b) return;
        int cell = Math.Min(b.Width, b.Height);
        if (cell <= 0) return;
        int fx = Math.Max(1, b.Width / cell), fy = Math.Max(1, b.Height / cell);
        _cur.frameCountX = Math.Min(64, fx); _cur.frameCountY = Math.Min(64, fy);
        // コマの数が変わったので、範囲外になったコマを外し、空なら全部のコマを並べる
        int total = _cur.frameCountX * _cur.frameCountY;
        for (int i = _cur.frames!.Count - 1; i >= 0; i--) if (_cur.frames[i] >= total) { _cur.frames.RemoveAt(i); _cur.frameMs!.RemoveAt(i); }
        if (_cur.frames.Count <= 1) { _cur.frames = Enumerable.Range(0, total).ToList(); _cur.frameMs = Enumerable.Repeat(0, total).ToList(); }
        _sync = true; _fcx.Value = _cur.frameCountX; _fcy.Value = _cur.frameCountY; _sync = false;
        MarkDirty();
        RefreshViews();
        CommitNow();
    }

    // ── 素材パネルとの約束 ──
    public override string? DescribeUse(AssetFile f) =>
        f.Kind != AssetFileKind.Image ? null : _cur == null ? "このシートで動きを作る" : $"動き「{_cur.name}」のシートにする";
    public override bool UseAsset(AssetFile f) { if (f.Kind != AssetFileKind.Image) return false; SetSheet(f.Rel); return true; }

    // ── 元に戻す／やり直し ───────────────────────
    private List<AnimationClip> Snapshot() => _clips.Select(CloneClip).ToList();

    private void CommitNow()
    {
        _snapTimer.Stop();
        _history.Push(Snapshot());
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Restore(List<AnimationClip>? list)
    {
        if (list == null) return;
        int idx = _cur == null ? 0 : _clips.IndexOf(_cur);
        _clips = list;
        foreach (var c in _clips) Materialize(c);
        _cur = _clips.Count > 0 ? _clips[Math.Clamp(idx, 0, _clips.Count - 1)] : null;
        RebuildClipBar();
        ShowClip(_cur);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Undo() { if (_snapTimer.Enabled) CommitNow(); if (_history.CanUndo) Restore(_history.Undo()); }
    private void Redo() { if (_history.CanRedo) Restore(_history.Redo()); }

    // ── 保存 ────────────────────────────────────
    protected override void OnSave()
    {
        if (_snapTimer.Enabled) CommitNow();
        var dup = _clips.GroupBy(c => c.name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dup.Count > 0)
        {
            // ゲームは名前で動きを引くので、同じ名前があると片方が消える
            MessageBox.Show($"同じ名前の動きがあります：{string.Join("、", dup)}\nゲームは名前で動きを見分けるので、名前を変えてください。", "保存できません", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ResultSet = new AnimationSet { assetId = _assetId, clips = _clips.Select(Normalize).ToList() };
        FinishSave(); // 単独なら閉じる／アセット管理ウィンドウの中なら閉じずに保存を知らせる
    }

    // Space＝再生、←→＝コマ送り（文字を打っている最中は、入力欄に任せる）
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool typing = ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || ActiveControl is ComboBox || ActiveControl is TrackBar;
        if (!typing)
        {
            switch (keyData)
            {
                case Keys.Space: TogglePlay(); return true;
                case Keys.Left: Step(-1); return true;
                case Keys.Right: Step(1); return true;
                case Keys.Home: Pause(); Seek(0); return true;
                case Keys.End: Pause(); Seek(int.MaxValue); return true;
                case Keys.Delete: DeleteFrames(); return true;
                case Keys.Control | Keys.D: DuplicateFrames(); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop(); _timer.Dispose(); _snapTimer.Dispose();
        foreach (var b in _sheets.Values) b?.Dispose();
        base.OnFormClosed(e);
    }
}

// ───────────────────────────────────────────────
// AnimPreviewView - いまのコマを大きく見せる（前のコマを薄く重ねることもできる）
// ───────────────────────────────────────────────
public sealed class AnimPreviewView : Control
{
    private Bitmap? _sheet; private Rectangle _src, _prev;
    public bool Onion { get; set; }

    public AnimPreviewView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(52, 56, 62);
    }

    public void SetFrame(Bitmap? sheet, Rectangle src, Rectangle prev) { _sheet = sheet; _src = src; _prev = prev; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_sheet == null || _src.IsEmpty)
        {
            TextRenderer.DrawText(g, _sheet == null ? "シートの画像がありません\r\n素材パネルの画像を、ここへドラッグしてください" : "コマがありません", UiTheme.Base, ClientRectangle, Color.FromArgb(180, 186, 194), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        float k = Math.Min((Width - 24f) / _src.Width, (Height - 30f) / _src.Height);
        if (k >= 1) k = (float)Math.Floor(k);   // 整数倍にして、ドットの太さをそろえる
        k = Math.Max(0.05f, k);
        float w = _src.Width * k, h = _src.Height * k;
        var r = new RectangleF((Width - w) / 2f, (Height - h) / 2f, w, h);
        using (var a = new SolidBrush(Color.FromArgb(78, 82, 90))) using (var b = new SolidBrush(Color.FromArgb(64, 68, 75)))
        {
            g.FillRectangle(b, r);
            float c = Math.Max(6, k * 4);
            for (float y = r.Top; y < r.Bottom; y += c)
                for (float x = r.Left; x < r.Right; x += c)
                    if ((((int)((x - r.Left) / c)) + ((int)((y - r.Top) / c))) % 2 == 0) g.FillRectangle(a, x, y, Math.Min(c, r.Right - x), Math.Min(c, r.Bottom - y));
        }
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        if (Onion && !_prev.IsEmpty)
        {
            // 前のコマを 35% の濃さで、下に重ねる（動きの差が見える）
            using var ia = new ImageAttributes();
            ia.SetColorMatrix(new ColorMatrix { Matrix33 = 0.35f });
            g.DrawImage(_sheet, Rectangle.Round(r), _prev.X, _prev.Y, _prev.Width, _prev.Height, GraphicsUnit.Pixel, ia);
            using var ib = new ImageAttributes();
            ib.SetColorMatrix(new ColorMatrix { Matrix33 = 0.75f });
            g.DrawImage(_sheet, Rectangle.Round(r), _src.X, _src.Y, _src.Width, _src.Height, GraphicsUnit.Pixel, ib);
        }
        else g.DrawImage(_sheet, r, _src, GraphicsUnit.Pixel);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        TextRenderer.DrawText(g, $"{_src.Width}×{_src.Height}px　×{k:0.##}", UiTheme.Small, new Point(8, Height - 20), Color.FromArgb(170, 176, 184));
    }
}

// ───────────────────────────────────────────────
// AnimTimelineView - タイムライン。コマの絵を流す順に並べ、幅を「見せる長さ」にする。
// ドラッグで並べ替え、右の端のドラッグで長さ、クリックで選択（Ctrl・Shift で複数）。
// 幅は中身に合わせて自分で決め、横スクロールは外側の Panel に任せる。
// ───────────────────────────────────────────────
public sealed class AnimTimelineView : Control
{
    private AnimationClip? _clip; private Bitmap? _sheet;
    private readonly List<Rectangle> _cells = new();
    private readonly SortedSet<int> _sel = new();
    private int _anchor;
    private float _pxPerSec = 520;   // 1秒が何ピクセルか（標準の 12fps で 1コマ 43px ほど）
    private int _playhead = -1;
    // ドラッグの状態
    private int _dragIndex = -1, _resizeIndex = -1, _dropAt = -1;
    private Point _downAt;
    private bool _moved;

    public event Action<int>? SeekRequested;
    public event Action<bool>? FramesEdited;
    public event Action<Keys>? KeyCommand;
    public event Action<Point>? ContextRequested;

    public List<int> SelectedIndices => _sel.ToList();
    public int Playhead { get => _playhead; set { if (_playhead != value) { _playhead = value; Invalidate(); } } }

    public AnimTimelineView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.CardBack;
        TabStop = true;
        Height = 100;
    }

    public void SetClip(AnimationClip? c, Bitmap? sheet)
    {
        if (!ReferenceEquals(c, _clip)) _sel.Clear();
        _clip = c; _sheet = sheet;
        int n = c?.frames?.Count ?? 0;
        _sel.RemoveWhere(i => i >= n);
        Relayout();
    }
    public void Select(int i) { _sel.Clear(); if (_clip?.frames != null && i >= 0 && i < _clip.frames.Count) _sel.Add(i); _anchor = i; Invalidate(); ScrollIntoView(i); }
    public void SelectRange(int a, int b) { _sel.Clear(); for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) _sel.Add(i); _anchor = a; Invalidate(); ScrollIntoView(b); }
    public void FitHeight(int h) { Height = Math.Max(60, h); Relayout(); }

    private double Dur(int i)
    {
        if (_clip == null) return 0.1;
        if (_clip.frameMs != null && i < _clip.frameMs.Count && _clip.frameMs[i] > 0) return _clip.frameMs[i] / 1000.0;
        return _clip.fps > 0 ? 1.0 / _clip.fps : 0.1;
    }

    private void Relayout()
    {
        _cells.Clear();
        int x = UiTheme.S(this, 8), top = UiTheme.S(this, 6), h = Height - top - UiTheme.S(this, 8);
        int minW = UiTheme.S(this, 34);
        if (_clip?.frames != null)
            for (int i = 0; i < _clip.frames.Count; i++)
            {
                int w = Math.Max(minW, (int)Math.Round(Dur(i) * _pxPerSec));
                _cells.Add(new Rectangle(x, top, w, h));
                x += w + 2;
            }
        Width = Math.Max(x + UiTheme.S(this, 40), Parent?.ClientSize.Width ?? 200);
        Invalidate();
    }

    private void ScrollIntoView(int i)
    {
        if (i < 0 || i >= _cells.Count || Parent is not ScrollableControl sc) return;
        var r = _cells[i];
        int left = -sc.AutoScrollPosition.X;
        if (r.Left < left) sc.AutoScrollPosition = new Point(r.Left - 8, 0);
        else if (r.Right > left + sc.ClientSize.Width) sc.AutoScrollPosition = new Point(r.Right - sc.ClientSize.Width + 8, 0);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_clip?.frames == null || _cells.Count == 0)
        {
            TextRenderer.DrawText(g, "コマがありません。下のシートをクリックして足してください", UiTheme.Base, new Rectangle(10, 0, 600, Height), UiTheme.TextMuted, TextFormatFlags.VerticalCenter);
            return;
        }
        int fx = Math.Max(1, _clip.frameCountX), fy = Math.Max(1, _clip.frameCountY);
        for (int i = 0; i < _cells.Count; i++)
        {
            var r = _cells[i];
            if (!e.ClipRectangle.IntersectsWith(Rectangle.Inflate(r, 4, 4))) continue;
            bool sel = _sel.Contains(i);
            using (var bg = new SolidBrush(sel ? UiTheme.CardSelectedBack : Color.FromArgb(246, 247, 249))) g.FillRectangle(bg, r);
            // コマの絵（長さ分の幅の中に、縦横比を保って）
            if (_sheet != null)
            {
                int f = _clip.frames[i];
                int cw = _sheet.Width / fx, ch = _sheet.Height / fy;
                if (f >= 0 && f < fx * fy && cw > 0 && ch > 0)
                {
                    var src = new Rectangle((f % fx) * cw, (f / fx) * ch, cw, ch);
                    int ih = r.Height - UiTheme.S(this, 34);
                    float k = Math.Min((r.Width - 6f) / cw, (float)ih / ch);
                    if (k > 0)
                    {
                        float w = cw * k, h = ch * k;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(_sheet, new RectangleF(r.X + (r.Width - w) / 2f, r.Y + UiTheme.S(this, 16) + (ih - h) / 2f, w, h), src, GraphicsUnit.Pixel);
                        g.PixelOffsetMode = PixelOffsetMode.Default;
                    }
                }
            }
            bool custom = _clip.frameMs != null && i < _clip.frameMs.Count && _clip.frameMs[i] > 0;
            TextRenderer.DrawText(g, $"{i + 1}", UiTheme.Small, new Rectangle(r.X + 2, r.Y + 1, r.Width - 4, 14), UiTheme.TextMuted, TextFormatFlags.Left | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, $"#{_clip.frames[i]}", UiTheme.Small, new Rectangle(r.X + 2, r.Y + 1, r.Width - 4, 14), UiTheme.TextMuted, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            // 長さ（標準と違う長さは太字の色で）
            TextRenderer.DrawText(g, $"{Dur(i) * 1000:0}ms", custom ? UiTheme.Bold : UiTheme.Small, new Rectangle(r.X, r.Bottom - 16, r.Width, 15),
                custom ? UiTheme.Accent : UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            using (var pen = new Pen(sel ? UiTheme.Accent : UiTheme.CardBorder, sel ? 2 : 1)) g.DrawRectangle(pen, r);
            // 右の端（長さを変えるつまみ）
            using (var grip = new SolidBrush(Color.FromArgb(sel ? 160 : 70, UiTheme.Accent))) g.FillRectangle(grip, r.Right - 3, r.Y + r.Height / 3, 3, r.Height / 3);
            if (i == _playhead)
                using (var ph = new Pen(Color.FromArgb(255, 230, 170, 0), 3)) g.DrawRectangle(ph, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
        }
        if (_dropAt >= 0)
        {
            int x = _dropAt < _cells.Count ? _cells[_dropAt].X - 2 : _cells[^1].Right + 1;
            using var p = new Pen(Color.FromArgb(220, 214, 69, 65), 3);
            g.DrawLine(p, x, 2, x, Height - 2);
        }
    }

    private int CellAt(Point p) => _cells.FindIndex(r => r.Contains(p));
    private int EdgeAt(Point p) => _cells.FindIndex(r => Math.Abs(p.X - r.Right) <= 4 && p.Y >= r.Top && p.Y <= r.Bottom);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_clip?.frames == null) return;
        _downAt = e.Location; _moved = false;
        int edge = EdgeAt(e.Location);
        int i = CellAt(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (i >= 0 && !_sel.Contains(i)) { _sel.Clear(); _sel.Add(i); Invalidate(); }
            ContextRequested?.Invoke(PointToScreen(e.Location));
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (edge >= 0) { _resizeIndex = edge; return; }
        if (i < 0) return;
        bool ctrl = (ModifierKeys & Keys.Control) != 0, shift = (ModifierKeys & Keys.Shift) != 0;
        if (shift) { _sel.Clear(); for (int k = Math.Min(_anchor, i); k <= Math.Max(_anchor, i); k++) _sel.Add(k); }
        else if (ctrl) { if (!_sel.Remove(i)) _sel.Add(i); _anchor = i; }
        else { if (!_sel.Contains(i)) { _sel.Clear(); _sel.Add(i); } _anchor = i; }
        _dragIndex = i;
        Invalidate();
        SeekRequested?.Invoke(i);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_clip?.frames == null) return;
        if (_resizeIndex >= 0)
        {
            // 長さ：10ms 単位に丸める（標準と同じ長さに戻ったら「標準」の 0 にする）
            var r = _cells[_resizeIndex];
            int ms = Math.Max(10, (int)Math.Round((e.X - r.X) / _pxPerSec * 100.0) * 10);
            int std = _clip.fps > 0 ? (int)Math.Round(1000.0 / _clip.fps) : 0;
            int v = Math.Abs(ms - std) < 5 ? 0 : ms;
            var targets = _sel.Contains(_resizeIndex) ? _sel.ToList() : new List<int> { _resizeIndex };
            bool changed = false;
            foreach (int k in targets) if (_clip.frameMs![k] != v) { _clip.frameMs[k] = v; changed = true; }
            if (changed) { Relayout(); FramesEdited?.Invoke(false); }
            return;
        }
        if (_dragIndex >= 0)
        {
            if (!_moved && Math.Abs(e.X - _downAt.X) < 6) return;
            _moved = true;
            // 差し込む位置：マウスがコマの左半分ならその前、右半分なら後ろ
            int at = _cells.Count;
            for (int k = 0; k < _cells.Count; k++) if (e.X < _cells[k].X + _cells[k].Width / 2) { at = k; break; }
            if (at != _dropAt) { _dropAt = at; Invalidate(); }
            return;
        }
        Cursor = EdgeAt(e.Location) >= 0 ? Cursors.SizeWE : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_resizeIndex >= 0) { _resizeIndex = -1; FramesEdited?.Invoke(true); return; }
        if (_dragIndex >= 0 && _moved && _dropAt >= 0 && _clip?.frames != null)
        {
            // 選んでいるコマ（ひとまとまり）を、差し込む位置へ移す
            var moving = _sel.Contains(_dragIndex) ? _sel.ToList() : new List<int> { _dragIndex };
            var f = moving.Select(i => _clip.frames[i]).ToList();
            var ms = moving.Select(i => _clip.frameMs![i]).ToList();
            int at = _dropAt - moving.Count(i => i < _dropAt);
            foreach (int i in moving.OrderByDescending(x => x)) { _clip.frames.RemoveAt(i); _clip.frameMs!.RemoveAt(i); }
            _clip.frames.InsertRange(at, f);
            _clip.frameMs!.InsertRange(at, ms);
            _sel.Clear(); for (int i = 0; i < f.Count; i++) _sel.Add(at + i);
            _anchor = at;
            Relayout();
            FramesEdited?.Invoke(true);
            SeekRequested?.Invoke(at);
        }
        _dragIndex = -1; _dropAt = -1; _moved = false;
        Invalidate();
    }

    // Ctrl＋ホイール＝拡大・縮小（横の詰まり具合）。ホイールだけなら、外側の Panel が横へ流れない（縦スクロールしかしない）ので、
    // ホイールで横へ送れるようにする。
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0) { _pxPerSec = Math.Clamp(_pxPerSec * (e.Delta > 0 ? 1.25f : 0.8f), 60, 2000); Relayout(); }
        else if (Parent is ScrollableControl sc) sc.AutoScrollPosition = new Point(Math.Max(0, -sc.AutoScrollPosition.X - e.Delta), 0);
        if (e is HandledMouseEventArgs h) h.Handled = true;
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.Space || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        KeyCommand?.Invoke(e.KeyData);
        e.Handled = true;
    }
}
