using Newtonsoft.Json;

namespace Lab_Editor;

// ======================================================
// SoundWorkspaceForm - 音の登録と割り当てを1つにまとめたページ
//
// 【以前の問題】（docs/asset_hub_redesign.md の S1〜S3）
//   ・「音の登録」と「音の割り当て」が別のページで、保存も別。割り当てのページは開いた瞬間の音の一覧しか知らないので、
//     新しく登録した音を割り当てるには「登録を保存 → ページを移る」が要った
//   ・登録のページの「使われている場所」が、プレイヤー操作・編集ツール・タイトル画面の音・タイルが壊れる音・
//     ステージの BGM を見ておらず、ジャンプ音などに「どこにも割り当てられていません」と誤って出た
//   ・試聴に音量が反映されず、波形も無かった。音の ID を書き換えると、割り当てが黙って切れた
// 【この作り】
//   左   : 音の一覧（BGM・効果音・UI音ごと。小さな波形つき。▶ で試聴）。問題のある音は ⚠
//   中央 : 選んだ音の大きな波形（クリックした所から、音量を反映して鳴る）と設定、使われている場所（クリックで右の表へ）
//   右   : 割り当て表（ステージ・プレイヤー・編集ツール・タイトル・敵・ギミック・アイテム）。
//          音を一覧から表の行へドラッグ、または行を選んでから音をダブルクリックで割り当てる。✕ で外す
//   保存は1回で、音（bgm/se/ui_se.json）と割り当て（enemies/gimmicks/items.json・game_config.json・ステージ）を書く。
//   音の ID を書き換えると、その音を使っている割り当ても一緒に書き換える。
// ======================================================
public class SoundWorkspaceForm : EditorFormBase
{
    // ── 結果（保存したとき、呼び出し側がファイルへ書く）──
    public List<SoundDef> ResultBgm { get; private set; } = new();
    public List<SoundDef> ResultSe { get; private set; } = new();
    public List<SoundDef> ResultUiSe { get; private set; } = new();
    public List<EnemyDef> ResultEnemies { get; private set; } = new();
    public List<GimmickDef> ResultGimmicks { get; private set; } = new();
    public List<ItemDef> ResultItems { get; private set; } = new();
    public GameConfig ResultGameConfig { get; private set; } = new();
    // ステージの BGM を変えたときだけ値が入る（変えていなければ null で、ステージは書かない）
    public string? ResultStageBgmId { get; private set; }

    // 音1件ぶん（編集用）。履歴に JSON で積むため、公開プロパティだけで持つ。
    public class SoundRow
    {
        public string Category { get; set; } = "SE"; // "BGM" | "SE" | "UI"
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string File { get; set; } = "";
        public bool IsLoop { get; set; }
        public float Volume { get; set; } = 1.0f;
    }

    // 履歴（元に戻す）1件ぶん
    public class Snap
    {
        public List<SoundRow> Rows { get; set; } = new();
        public List<EnemyDef> Enemies { get; set; } = new();
        public List<GimmickDef> Gimmicks { get; set; } = new();
        public List<ItemDef> Items { get; set; } = new();
        public string StageBgmId { get; set; } = "";
        public string ConfigJson { get; set; } = "";
    }

    private readonly string _projectRoot;
    private List<SoundRow> _rows = new();
    private List<EnemyDef> _enemies;
    private List<GimmickDef> _gimmicks;
    private List<ItemDef> _items;
    private GameConfig _config;
    private readonly List<TileDef> _tiles;
    private readonly List<CommonEventDef> _commonEvents;
    private readonly string? _stageName;
    private string _stageBgmId;
    private readonly string _stageBgmAtOpen;
    private SoundRow? _cur;
    private bool _sync;
    private string _idAtFocus = "";

    private readonly HistoryManager<Snap> _history = new();
    private readonly System.Windows.Forms.Timer _snapTimer = new() { Interval = 500 };
    private readonly AssetThumbs _thumbs = new(Path.Combine(AppPaths.ProjectRoot, "assets"));

    // 割り当ての行定義：(表示ラベル, GameConfig 側のプロパティ名)。項目を増やすときはここへ1行足すだけ。
    private static readonly (string Label, string Prop)[] PlayerSeRows =
    {
        ("ジャンプ", "jump"), ("着地", "land"), ("ダッシュ", "dash"), ("射撃", "shoot"), ("被弾", "damage"), ("力尽きる", "death"),
    };
    private static readonly (string Label, string Prop)[] EditSeRows =
    {
        ("巻き戻し", "rewind"), ("拡大縮小を確定", "scale"), ("回転を確定", "rotate"), ("移動を確定", "move"), ("向きを反転", "flip"),
        ("編集をリセット", "reset"), ("コマ送り", "step"), ("一時停止／解除", "pause"), ("早送り切替", "fast_forward"),
        ("色フィルタ切替", "color_filter"), ("カット確定", "cut"), ("操作できない", "denied"), ("編集ゲージ切れ", "cost_empty"),
    };
    private static readonly (string Label, string Prop)[] MetaSeRows =
    {
        ("カーソル移動", "cursor"), ("決定", "decide"), ("戻る", "cancel"), ("ステージクリア", "clear"), ("ゲームオーバー", "gameover"),
    };

    // 画面の部品
    private readonly TextBox _txtSearch = new() { Dock = DockStyle.Fill, PlaceholderText = "ID・名前で探す", BorderStyle = BorderStyle.FixedSingle };
    private readonly ChipBar _chips = new();
    private readonly CheckBox _onlyProblems = new() { Text = "⚠ 問題", Appearance = Appearance.Button, AutoSize = true, FlatStyle = FlatStyle.Flat, Font = UiTheme.Small, Dock = DockStyle.Right, BackColor = UiTheme.CardBack };
    private readonly SoundListView _list = new();
    private readonly Panel _listScroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CardBack };
    private readonly AssignBoardView _board = new();
    private readonly Panel _boardScroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CardBack };
    private readonly ComboBox _boardFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Font = UiTheme.Small, Dock = DockStyle.Right };
    private readonly TextBox _boardSearch = new() { Dock = DockStyle.Fill, PlaceholderText = "割り当て先を探す", BorderStyle = BorderStyle.FixedSingle };
    private readonly Label _boardHint = new() { Dock = DockStyle.Bottom, Height = 36, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack, Padding = new Padding(8, 3, 6, 0) };

    private readonly FieldStack _detail = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.CardBack, Visible = false,
        Text = "左の一覧から音を選んでください。\r\n素材パネルの音をここへドラッグすると、新しく登録できます。",
    };
    private readonly Label _head = new() { AutoSize = false, Height = 30, Font = new Font("Meiryo UI", 12f, FontStyle.Bold), AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _warn = new() { AutoSize = false, Height = 0, ForeColor = Color.Firebrick, Font = UiTheme.Small, Tag = "hint" };
    private readonly WaveformView _wave = new() { Height = 110 };
    private Button _btnPlay = null!;
    private readonly Label _lblFile = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Tag = "hint" };
    private readonly TextBox _txtId = new() { Font = UiTheme.Base };
    private readonly TextBox _txtName = new() { Font = UiTheme.Base };
    private readonly ComboBox _cmbCategory = new() { DropDownStyle = ComboBoxStyle.DropDownList, Font = UiTheme.Base };
    private readonly CheckBox _chkLoop = new() { Text = "ループ再生する（BGM向け）", AutoSize = true, Font = UiTheme.Base };
    private readonly SliderField _volume = new(0, 1, 0.05, 2, "0 ＝ 無音", "1 ＝ 元の音量");
    private readonly FlowLayoutPanel _uses = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 2, 0, 0) };

    private static readonly string[] CatNames = { "BGM", "SE", "UI" };
    private static readonly string[] CatLabels = { "BGM（背景音楽）", "効果音（SE）", "UI音（ボタンの音など）" };

    public SoundWorkspaceForm(string projectRoot, List<SoundDef> bgm, List<SoundDef> se, List<SoundDef> uiSe,
        List<EnemyDef> enemies, List<GimmickDef> gimmicks, List<ItemDef> items, List<CommonEventDef> commonEvents, List<TileDef> tiles,
        string? stageName, string stageBgmId, GameConfig config)
        : base("音", "BGM・効果音・UI音を登録し、鳴らす場面に割り当てます。", new Size(1400, 800), new Size(1100, 640))
    {
        _projectRoot = projectRoot;
        _rows.AddRange(bgm.Select(d => ToRow("BGM", d)));
        _rows.AddRange(se.Select(d => ToRow("SE", d)));
        _rows.AddRange(uiSe.Select(d => ToRow("UI", d)));
        _enemies = CloneList(enemies); _gimmicks = CloneList(gimmicks); _items = CloneList(items);
        _commonEvents = commonEvents; _tiles = tiles;
        _stageName = stageName;
        _stageBgmId = _stageBgmAtOpen = stageBgmId ?? "";
        // 設定は JSON 経由で複製する（未知のキーも失わずに持ち越せる）。
        _config = JsonConvert.DeserializeObject<GameConfig>(JsonConvert.SerializeObject(config)) ?? new GameConfig();

        BuildUi();
        _snapTimer.Tick += (s, e) => { _snapTimer.Stop(); CommitNow(); };
        _history.Push(TakeSnap());
        InitUndo(Undo, Redo);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
        RebuildAll();
        if (_rows.Count > 0) SelectRow(_rows[0]); else ShowDetail(null);
    }

    private static List<T> CloneList<T>(List<T> src) => JsonConvert.DeserializeObject<List<T>>(JsonConvert.SerializeObject(src)) ?? new List<T>();
    private static SoundRow ToRow(string cat, SoundDef d) => new() { Category = cat, Id = d.id, Name = d.name, File = d.file, IsLoop = d.isLoop, Volume = d.volume };
    private static SoundDef ToDef(SoundRow r) => new() { id = r.Id, name = r.Name, file = r.File, isLoop = r.IsLoop, volume = r.Volume };
    private string Full(string rel) => Path.Combine(_projectRoot, rel.Replace('/', '\\'));

    // ── 画面の組み立て ───────────────────────────
    private void BuildUi()
    {
        // 左：音の一覧
        var left = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var searchHost = new Panel { Dock = DockStyle.Top, Height = UiTheme.S(this, 36), Padding = new Padding(8, 8, 8, 4), BackColor = UiTheme.PanelBack };
        _onlyProblems.FlatAppearance.BorderColor = UiTheme.CardBorder;
        _onlyProblems.FlatAppearance.CheckedBackColor = UiTheme.NoticeBack;
        searchHost.Controls.Add(_txtSearch);
        searchHost.Controls.Add(_onlyProblems);
        new ToolTip().SetToolTip(_onlyProblems, "ID が無い・ファイルが見つからない・ID が重なっている音だけを出します");
        _chips.BackColor = UiTheme.PanelBack;
        _listScroll.Controls.Add(_list);
        left.Controls.Add(_listScroll);
        left.Controls.Add(_chips);
        left.Controls.Add(searchHost);
        _txtSearch.TextChanged += (s, e) => RebuildList();
        _chips.SelectionChanged += (s, e) => RebuildList();
        _onlyProblems.CheckedChanged += (s, e) => RebuildList();
        _listScroll.SizeChanged += (s, e) => _list.FitWidth(_listScroll.ClientSize.Width);
        _list.Picked += r => SelectRow(r);
        _list.PlayRequested += r => TogglePlay(r);
        _list.Activated += r => { if (_board.SelectedSlot != null) AssignToSelected(r); else TogglePlay(r); };
        _list.DeleteRequested += () => DeleteCurrent();
        _list.ScrollToRequested += rc => EnsureVisible(_listScroll, rc);
        // 素材パネルから音のファイルを一覧へ落とす＝新しく登録する
        AssetDrop.Attach(_list, k => k == AssetFileKind.Sound, rel => RegisterFile(rel, null));

        // 右：割り当て表
        var right = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var bHead = new Panel { Dock = DockStyle.Top, Height = UiTheme.S(this, 36), Padding = new Padding(8, 8, 8, 4), BackColor = UiTheme.PanelBack };
        _boardFilter.Items.AddRange(new object[] { "すべて", "未設定がある", "問題がある" });
        _boardFilter.SelectedIndex = 0;
        bHead.Controls.Add(_boardSearch);
        bHead.Controls.Add(_boardFilter);
        _boardSearch.TextChanged += (s, e) => RebuildBoard();
        _boardFilter.SelectedIndexChanged += (s, e) => RebuildBoard();
        var bTitle = new Label { Dock = DockStyle.Top, Height = UiTheme.S(this, 24), Text = "  割り当て（どの場面で、どの音を鳴らすか）", Font = UiTheme.Bold, TextAlign = ContentAlignment.MiddleLeft, BackColor = UiTheme.PanelBack };
        _boardHint.Text = "音を左の一覧からここへドラッグして割り当てます。\r\n行を選んでから、左の音をダブルクリックしても割り当てられます。";
        _boardScroll.Controls.Add(_board);
        right.Controls.Add(_boardScroll);
        right.Controls.Add(_boardHint);
        right.Controls.Add(bHead);
        right.Controls.Add(bTitle);
        _boardScroll.SizeChanged += (s, e) => _board.FitWidth(_boardScroll.ClientSize.Width);
        _board.PlayRequested += id => PlayId(id);
        _board.SlotChanged += () => { MarkDirty(); CommitNow(); RebuildList(); UpdateUses(); UpdateWarning(); RefreshAssetHint(); };
        _board.SoundPicked += id => { var r = _rows.FirstOrDefault(x => x.Id == id); if (r != null) SelectRow(r); };
        _board.SelectionChanged += () => RefreshAssetHint();
        _board.ScrollToRequested += rc => EnsureVisible(_boardScroll, rc);
        _board.ResolveDrop = data => AssetDrop.PeekRel(data) is string rel && AssetLibrary.KindOf(rel) == AssetFileKind.Sound ? IdForFile(rel, register: false) : SoundListView.DraggedId(data);
        _board.DropCommitted = data =>
        {
            if (SoundListView.DraggedId(data) is string id) return id;
            if (AssetDrop.PeekRel(data) is string rel && AssetLibrary.KindOf(rel) == AssetFileKind.Sound) return IdForFile(rel, register: true);
            return null;
        };

        // 中央：選んだ音
        var center = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        center.Controls.Add(_detail);
        center.Controls.Add(_empty);
        BuildDetail();
        AssetDrop.Attach(_detail, k => k == AssetFileKind.Sound, rel => { if (_cur != null) SetFile(_cur, rel); else RegisterFile(rel, null); });

        var outer = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel1, BackColor = UiTheme.CardBorder };
        var inner = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel2, BackColor = UiTheme.CardBorder };
        outer.Panel1.Controls.Add(left);
        inner.Panel1.Controls.Add(center);
        inner.Panel2.Controls.Add(right);
        outer.Panel2.Controls.Add(inner);
        Body.Controls.Add(outer);
        SplitWhenReady(outer, 240, 620, 300);
        inner.HandleCreated += (s, e) => SplitLayout.Apply(inner, 300, 300, Math.Max(301, inner.Width - 400));
        inner.SizeChanged += (s, e) => { if (inner.Panel2MinSize == 0) SplitLayout.Apply(inner, 300, 300, Math.Max(301, inner.Width - 400)); };

        var tip = new ToolTip();
        Button B(string text, Action a, string t, bool danger = false) { var b = Kit.Btn(text, a, danger: danger); tip.SetToolTip(b, t); LeftBar.Controls.Add(b); return b; }
        B("＋ BGM", () => AddRow("BGM"), "BGM を1つ足します（ファイルは素材パネルから選びます）");
        B("＋ 効果音", () => AddRow("SE"), "効果音を1つ足します");
        B("＋ UI音", () => AddRow("UI"), "UI音を1つ足します");
        B("複製", Duplicate, "選んでいる音を複製します");
        B("削除", DeleteCurrent, "選んでいる音を削除します（Delete）", danger: true);
    }

    private static void EnsureVisible(Panel scroll, Rectangle r)
    {
        int top = -scroll.AutoScrollPosition.Y;
        if (r.Top < top) scroll.AutoScrollPosition = new Point(0, r.Top);
        else if (r.Bottom > top + scroll.ClientSize.Height) scroll.AutoScrollPosition = new Point(0, r.Bottom - scroll.ClientSize.Height);
    }

    private void BuildDetail()
    {
        _cmbCategory.Items.AddRange(CatLabels);
        _detail.AddItem(_head);
        _detail.AddItem(_warn);
        _detail.AddItem(_wave);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 4, 0, 0) };
        _btnPlay = Kit.Btn("▶ 試聴", () => { if (_cur != null) TogglePlay(_cur); }, primary: true);
        row.Controls.Add(_btnPlay);
        row.Controls.Add(Kit.Btn("素材パネルで表示", () => { if (_cur?.File is { Length: > 0 } f) Hub?.RevealAsset(f); }));
        _detail.AddItem(row);
        _detail.AddItem(_lblFile);
        _detail.AddItem(Kit.Hint("波形をクリックすると、その位置から鳴らします（音量も反映）。ファイルを替えるには、素材パネルの音をここへドラッグします。"));

        _detail.AddItem(Kit.Heading("設定"));
        _detail.AddItem(Kit.Field("ID（ゲームがこの名前で音を呼ぶ。書き換えると、割り当ても一緒に書き換わります）", _txtId));
        _detail.AddItem(Kit.Field("表示名", _txtName));
        _detail.AddItem(Kit.Field("種類", _cmbCategory, "効果音と UI音は、ゲームの中では同じ名前の置き場を使います。同じ ID は使えません。"));
        _detail.AddItem(_chkLoop);
        _detail.AddItem(Kit.Field("音量", _volume));

        _detail.AddItem(Kit.Heading("使われている場所"));
        _detail.AddItem(_uses);

        _txtId.Enter += (s, e) => _idAtFocus = _cur?.Id ?? "";
        _txtId.TextChanged += (s, e) => Edit(r => r.Id = _txtId.Text.Trim());
        _txtId.Leave += (s, e) => PropagateRename();
        _txtName.TextChanged += (s, e) => Edit(r => r.Name = _txtName.Text);
        _cmbCategory.SelectedIndexChanged += (s, e) =>
        {
            if (_sync || _cur == null || _cmbCategory.SelectedIndex < 0) return;
            _cur.Category = CatNames[_cmbCategory.SelectedIndex];
            AfterEdit(immediate: true);
        };
        _chkLoop.CheckedChanged += (s, e) => Edit(r => r.IsLoop = _chkLoop.Checked, immediate: true);
        _volume.ValueChanged += (s, e) => { Edit(r => r.Volume = (float)_volume.Value); _wave.Volume = (float)_volume.Value; _wave.Invalidate(); };
        AudioPreview.StateChanged += OnAudioState;
    }

    private void OnAudioState()
    {
        if (IsDisposed || !IsHandleCreated) return;
        BeginInvoke(() =>
        {
            if (IsDisposed) return;
            _btnPlay.Text = _cur != null && AudioPreview.IsPlaying(Full(_cur.File)) ? "■ 止める" : "▶ 試聴";
            _list.PlayingPath = AudioPreview.PlayingPath;
            _list.Invalidate();
        });
    }

    // ── 編集 ────────────────────────────────────
    private void Edit(Action<SoundRow> apply, bool immediate = false)
    {
        if (_sync || _cur == null) return;
        apply(_cur);
        AfterEdit(immediate);
    }

    private void AfterEdit(bool immediate)
    {
        MarkDirty();
        RebuildList();
        RebuildBoard();
        UpdateWarning();
        _head.Text = _cur == null ? "" : (_cur.Name.Length > 0 ? _cur.Name : _cur.Id.Length > 0 ? _cur.Id : "（名前なし）");
        if (immediate) CommitNow(); else { _snapTimer.Stop(); _snapTimer.Start(); }
    }

    // ID を書き換え終えたとき（入力欄から離れたとき）、古い ID を使っていた割り当てを、新しい ID へ書き換える。
    private void PropagateRename()
    {
        if (_cur == null) return;
        string from = _idAtFocus, to = _cur.Id;
        _idAtFocus = to;
        if (from.Length == 0 || from == to) return;
        // 同じ古い ID の音がまだほかにあるなら、そちらを指している割り当てかもしれないので、書き換えない
        if (_rows.Any(r => r != _cur && r.Id == from)) return;
        int n = 0;
        foreach (var slot in AllSlots()) if (slot.Get() == from) { slot.Set(to); n++; }
        if (n > 0)
        {
            Hub?.ShowStatus($"ID を「{from}」→「{to}」に変えたので、割り当て {n} か所も書き換えました");
            RebuildBoard(); UpdateUses();
            CommitNow();
        }
    }

    // ── 一覧（左） ──────────────────────────────
    private void RebuildAll() { RebuildList(); RebuildBoard(); }

    private List<string> ProblemsOf(SoundRow r)
    {
        var p = new List<string>();
        if (string.IsNullOrWhiteSpace(r.Id)) p.Add("ID が空です");
        else if (_rows.Any(x => x != r && x.Id == r.Id && (x.Category == r.Category || (x.Category != "BGM" && r.Category != "BGM"))))
            p.Add(r.Category == "BGM" ? "同じ ID の BGM がほかにもあります" : "同じ ID の効果音・UI音がほかにもあります（ゲームでは置き場が同じ）");
        if (string.IsNullOrWhiteSpace(r.File)) p.Add("ファイルが選ばれていません");
        else if (!File.Exists(Full(r.File))) p.Add("ファイルが見つかりません：" + r.File);
        return p;
    }

    private void RebuildList()
    {
        string q = _txtSearch.Text.Trim();
        string chip = _chips.SelectedValue;
        _chips.SetChips(new[]
        {
            ("all", "すべて"), ("BGM", $"BGM {_rows.Count(r => r.Category == "BGM")}"),
            ("SE", $"効果音 {_rows.Count(r => r.Category == "SE")}"), ("UI", $"UI音 {_rows.Count(r => r.Category == "UI")}"),
        }, chip.Length > 0 ? chip : "all");
        chip = _chips.SelectedValue;
        int problems = _rows.Count(r => ProblemsOf(r).Count > 0);
        _onlyProblems.Text = problems > 0 ? $"⚠ 問題 {problems}" : "問題なし";
        _onlyProblems.Enabled = problems > 0 || _onlyProblems.Checked;
        var usage = UsageCounts();
        var shown = new List<SoundListView.Item>();
        foreach (var cat in CatNames)
        {
            if (chip != "all" && chip != cat) continue;
            foreach (var r in _rows.Where(x => x.Category == cat))
            {
                if (q.Length > 0 && !r.Id.Contains(q, StringComparison.OrdinalIgnoreCase) && !r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var probs = ProblemsOf(r);
                if (_onlyProblems.Checked && probs.Count == 0) continue;
                shown.Add(new SoundListView.Item
                {
                    Row = r, Group = cat == "BGM" ? "BGM" : cat == "UI" ? "UI音" : "効果音（SE）", Problem = probs.Count > 0 ? probs[0] : null,
                    Full = r.File.Length > 0 ? Full(r.File) : null, Uses = r.Id.Length > 0 ? usage.GetValueOrDefault(r.Id) : 0,
                    Tint = cat == "BGM" ? UiTheme.KindTrigger : cat == "UI" ? UiTheme.KindItem : UiTheme.KindGimmick,
                });
            }
        }
        _list.EmptyText = q.Length > 0 ? $"「{q}」に合う音がありません" : "音がありません。素材パネルの音をここへドラッグすると登録できます";
        _list.SetItems(shown, _cur);
        _list.FitWidth(_listScroll.ClientSize.Width);
    }

    private void SelectRow(SoundRow r)
    {
        _cur = r;
        _list.SetSelected(r);
        ShowDetail(r);
        _board.HighlightId = r.Id;
        RefreshAssetHint();
    }

    private void ShowDetail(SoundRow? r)
    {
        _empty.Visible = r == null;
        _detail.Visible = r != null;
        if (r == null) { _wave.File = null; return; }
        _sync = true;
        _head.Text = r.Name.Length > 0 ? r.Name : r.Id.Length > 0 ? r.Id : "（名前なし）";
        _txtId.Text = r.Id;
        _txtName.Text = r.Name;
        _cmbCategory.SelectedIndex = Math.Max(0, Array.IndexOf(CatNames, r.Category));
        _chkLoop.Checked = r.IsLoop;
        _volume.Value = r.Volume;
        _sync = false;
        _idAtFocus = r.Id;
        UpdateFile();
        UpdateUses();
        UpdateWarning();
        OnAudioState();
        _detail.ScrollToTop();
    }

    private void UpdateFile()
    {
        if (_cur == null) return;
        string full = _cur.File.Length > 0 ? Full(_cur.File) : "";
        bool exists = full.Length > 0 && File.Exists(full);
        _wave.WaveColor = _cur.Category == "BGM" ? UiTheme.KindTrigger : _cur.Category == "UI" ? UiTheme.KindItem : UiTheme.KindGimmick;
        _wave.Volume = _cur.Volume;
        _wave.File = exists ? full : null;
        _wave.EmptyText = full.Length == 0 ? "ファイルが選ばれていません" : !exists ? "ファイルが見つかりません" : "WAV ファイルでないため、波形を出せません（ゲームでは鳴ります）";
        var secs = exists ? Kit.WavSeconds(full) : null;
        _lblFile.Text = _cur.File.Length == 0 ? "ファイル：なし" : $"ファイル：{_cur.File}" + (exists ? $"　{(secs != null ? $"{secs:0.0#}秒　" : "")}{new FileInfo(full).Length / 1024.0:0.#} KB" : "　⚠ 見つかりません");
        _lblFile.ForeColor = exists || _cur.File.Length == 0 ? UiTheme.TextMuted : Color.Firebrick;
    }

    private void UpdateWarning()
    {
        if (_cur == null) return;
        var p = ProblemsOf(_cur);
        _warn.Text = string.Join("\r\n", p.Select(x => "⚠ " + x));
        _warn.Height = p.Count == 0 ? 0 : 20 * p.Count + 4;
        _warn.Visible = p.Count > 0;
    }

    // 「使われている場所」：割り当て表の行（クリックで右の表のその行へ）と、このページでは変えない参照（タイル・コモンイベント）
    private void UpdateUses()
    {
        _uses.SuspendLayout();
        foreach (Control c in _uses.Controls.Cast<Control>().ToList()) { _uses.Controls.Remove(c); c.Dispose(); }
        if (_cur == null || _cur.Id.Length == 0) { _uses.ResumeLayout(); return; }
        int n = 0;
        foreach (var (target, slot) in _board.Targets.SelectMany(t => t.Slots.Select(s => (t, s))).Where(x => x.s.Get() == _cur.Id))
        {
            var t = target; var sl = slot;
            var link = new LinkLabel { Text = $"{t.Title}：{sl.Label}", AutoSize = true, Font = UiTheme.Base, LinkColor = UiTheme.Accent, Margin = new Padding(0, 1, 0, 1) };
            link.LinkClicked += (s, e) => _board.SelectSlot(sl);
            _uses.Controls.Add(link);
            n++;
        }
        foreach (var t in _tiles.Where(t => t.breakSe == _cur.Id))
        {
            var tile = t;
            var link = new LinkLabel { Text = $"タイル「{t.name}」が壊れる音（タイルのページで変えます）", AutoSize = true, Font = UiTheme.Base, LinkColor = UiTheme.Accent, Margin = new Padding(0, 1, 0, 1) };
            link.LinkClicked += (s, e) => Hub?.Navigate(new AssetUse { Page = AssetHubPages.Tiles, Key = tile.id.ToString() });
            _uses.Controls.Add(link);
            n++;
        }
        foreach (var ce in _commonEvents)
            foreach (var act in ce.actions)
                if ((act.action == "ChangeBgm" || act.action == "PlaySe") && act.param1 == _cur.Id)
                {
                    _uses.Controls.Add(new Label { Text = $"コモンイベント「{ce.id}」の{(act.action == "ChangeBgm" ? "BGM切り替え" : "SE再生")}", AutoSize = true, Font = UiTheme.Base, Margin = new Padding(0, 1, 0, 1) });
                    n++;
                }
        if (n == 0) _uses.Controls.Add(new Label { Text = "どこにも割り当てられていません。右の表へドラッグして割り当てられます。", AutoSize = true, MaximumSize = new Size(UiTheme.S(this, 360), 0), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted });
        _uses.ResumeLayout();
    }

    // 音 ID → 使われている数（割り当て表＋タイル＋コモンイベント）
    private Dictionary<string, int> UsageCounts()
    {
        var d = new Dictionary<string, int>();
        void Add(string id) { if (!string.IsNullOrEmpty(id)) d[id] = d.GetValueOrDefault(id) + 1; }
        foreach (var s in AllSlots()) Add(s.Get());
        foreach (var t in _tiles) Add(t.breakSe);
        foreach (var ce in _commonEvents) foreach (var a in ce.actions) if (a.action is "ChangeBgm" or "PlaySe") Add(a.param1);
        return d;
    }

    // ── 割り当て表（右） ─────────────────────────
    private IEnumerable<AssignBoardView.Slot> AllSlots() => BuildTargets().SelectMany(t => t.Slots);

    private List<AssignBoardView.Target> BuildTargets()
    {
        var list = new List<AssignBoardView.Target>();
        int px = UiTheme.S(this, 28);
        var st = new AssignBoardView.Target { Key = "stage", Group = "ステージ", Title = _stageName != null ? $"ステージ「{Path.GetFileNameWithoutExtension(_stageName)}」の BGM" : "ステージの BGM（ステージ未選択）", Icon = _thumbs.ForEmoji("🎵", UiTheme.KindTrigger, px) };
        if (_stageName != null) st.Slots.Add(new AssignBoardView.Slot { Label = "流す BGM", IsBgm = true, Get = () => _stageBgmId, Set = v => _stageBgmId = v });
        list.Add(st);
        list.Add(ConfigTarget("player", "プレイヤー・システム", "プレイヤー操作の音", "🏃", PlayerSeRows, _config.player_se));
        list.Add(ConfigTarget("edit", "プレイヤー・システム", "編集ツールの音", "✏️", EditSeRows, _config.edit_se));
        list.Add(ConfigTarget("meta", "プレイヤー・システム", "タイトル・リザルトの音", "🏁", MetaSeRows, _config.meta_se));
        foreach (var en in _enemies)
        {
            var e = en;
            list.Add(new AssignBoardView.Target
            {
                Key = "enemy:" + e.id, Group = "敵", Title = e.name.Length > 0 ? e.name : e.id, Icon = _thumbs.ForEnemy(e, px),
                Slots =
                {
                    new() { Label = "出現したとき", Get = () => e.seSpawn, Set = v => e.seSpawn = v },
                    new() { Label = "攻撃するとき", Get = () => e.seAttack, Set = v => e.seAttack = v },
                    new() { Label = "ダメージを受けたとき", Get = () => e.seDamage, Set = v => e.seDamage = v },
                    new() { Label = "倒されたとき", Get = () => e.seDeath, Set = v => e.seDeath = v },
                },
            });
        }
        foreach (var gi in _gimmicks)
        {
            var g = gi;
            list.Add(new AssignBoardView.Target { Key = "gimmick:" + g.id, Group = "ギミック", Title = g.name.Length > 0 ? g.name : g.id, Icon = _thumbs.ForGimmick(g, px), Slots = { new() { Label = "作動したとき", Get = () => g.seActivate, Set = v => g.seActivate = v } } });
        }
        foreach (var it in _items)
        {
            var i = it;
            list.Add(new AssignBoardView.Target { Key = "item:" + i.id, Group = "アイテム", Title = i.name.Length > 0 ? i.name : i.id, Icon = _thumbs.ForItem(i, px), Slots = { new() { Label = "取ったとき", Get = () => i.seCollect, Set = v => i.seCollect = v } } });
        }
        foreach (var t in list) foreach (var s in t.Slots) s.Owner = t;
        return list;
    }

    // GameConfig の項目群（プレイヤー・編集・メタ）を、プロパティ名のリフレクションで読み書きする割り当て先にする。
    private AssignBoardView.Target ConfigTarget(string key, string group, string title, string emoji, (string Label, string Prop)[] rows, object target)
    {
        var t = new AssignBoardView.Target { Key = key, Group = group, Title = title, Icon = _thumbs.ForEmoji(emoji, UiTheme.KindSpecial, UiTheme.S(this, 28)) };
        foreach (var (label, prop) in rows)
        {
            var pi = target.GetType().GetProperty(prop);
            if (pi == null) continue;
            t.Slots.Add(new AssignBoardView.Slot { Label = label, Get = () => pi.GetValue(target) as string ?? "", Set = v => pi.SetValue(target, v) });
        }
        return t;
    }

    private void RebuildBoard()
    {
        var targets = BuildTargets();
        var ids = new HashSet<string>(_rows.Where(r => r.Id.Length > 0).Select(r => r.Id));
        var bgmIds = new HashSet<string>(_rows.Where(r => r.Category == "BGM" && r.Id.Length > 0).Select(r => r.Id));
        string q = _boardSearch.Text.Trim();
        var shown = targets.Where(t =>
        {
            if (q.Length > 0 && !t.Title.Contains(q, StringComparison.OrdinalIgnoreCase) && !t.Key.Contains(q, StringComparison.OrdinalIgnoreCase)) return false;
            if (_boardFilter.SelectedIndex == 1) return t.Slots.Any(s => s.Get().Length == 0);
            if (_boardFilter.SelectedIndex == 2) return t.Slots.Any(s => s.Get().Length > 0 && !ids.Contains(s.Get()));
            return true;
        }).ToList();
        string NameOf(string id) => _rows.FirstOrDefault(r => r.Id == id) is SoundRow r ? (r.Name.Length > 0 ? r.Name : r.Id) : id;
        _board.SetTargets(targets, shown, id => ids.Contains(id), id => bgmIds.Contains(id), NameOf);
        _board.FitWidth(_boardScroll.ClientSize.Width);
    }

    // 選んでいる割り当て先の行へ、音を入れる（左の一覧のダブルクリック・素材パネルのダブルクリック）
    private void AssignToSelected(SoundRow r)
    {
        var slot = _board.SelectedSlot;
        if (slot == null || r.Id.Length == 0) return;
        if (slot.IsBgm != (r.Category == "BGM"))
        {
            Hub?.ShowStatus(slot.IsBgm ? "ここには BGM を割り当てます" : "ここには効果音・UI音を割り当てます（BGM は使えません）");
            System.Media.SystemSounds.Beep.Play();
            return;
        }
        slot.Set(r.Id);
        MarkDirty(); CommitNow();
        RebuildAll(); UpdateUses();
        Hub?.ShowStatus($"「{slot.Owner?.Title}：{slot.Label}」に「{(r.Name.Length > 0 ? r.Name : r.Id)}」を割り当てました");
    }

    // ── 試聴 ──
    private void TogglePlay(SoundRow r)
    {
        if (r.File.Length == 0) return;
        string full = Full(r.File);
        if (AudioPreview.IsPlaying(full)) { AudioPreview.Stop(); return; }
        if (!AudioPreview.Play(full, r.Volume, 0, false))
            Hub?.ShowStatus(File.Exists(full) ? "試聴できるのは WAV ファイルだけです（ゲームでは鳴ります）" : "ファイルが見つかりません：" + r.File);
    }

    private void PlayId(string id)
    {
        var r = _rows.FirstOrDefault(x => x.Id == id);
        if (r != null) TogglePlay(r);
    }

    // ── 素材パネルとの約束 ──
    public override string? DescribeUse(AssetFile f)
    {
        if (f.Kind != AssetFileKind.Sound) return null;
        if (_board.SelectedSlot is AssignBoardView.Slot s) return $"「{s.Owner?.Title}：{s.Label}」に割り当てる（登録されていなければ登録して）";
        return _cur != null ? $"「{(_cur.Name.Length > 0 ? _cur.Name : _cur.Id)}」のファイルにする" : "新しい音として登録する";
    }

    public override bool UseAsset(AssetFile f)
    {
        if (f.Kind != AssetFileKind.Sound) return false;
        if (_board.SelectedSlot != null)
        {
            string? id = IdForFile(f.Rel, register: true);
            var r = _rows.FirstOrDefault(x => x.Id == id);
            if (r != null) AssignToSelected(r);
            return true;
        }
        if (_cur != null) SetFile(_cur, f.Rel); else RegisterFile(f.Rel, null);
        return true;
    }

    public override void Reveal(string key)
    {
        var r = _rows.FirstOrDefault(x => x.Id == key);
        if (r == null) return;
        _txtSearch.Text = ""; _chips.SetChips(new[] { ("all", "すべて") }, "all"); _onlyProblems.Checked = false;
        RebuildList();
        SelectRow(r);
    }

    // そのファイルを使っている音の ID。無ければ（register=true なら）新しく登録して、その ID を返す。
    private string? IdForFile(string rel, bool register)
    {
        rel = AssetLibrary.Normalize(rel);
        var hit = _rows.FirstOrDefault(r => string.Equals(AssetLibrary.Normalize(r.File), rel, StringComparison.OrdinalIgnoreCase) && r.Id.Length > 0);
        if (hit != null) return hit.Id;
        if (!register) return Path.GetFileNameWithoutExtension(rel); // ドラッグ中の表示用（まだ登録はしない）
        return RegisterFile(rel, _board.SelectedSlot?.IsBgm == true || rel.StartsWith("sound/", StringComparison.OrdinalIgnoreCase) && !rel.Contains("/50on/") ? "BGM" : "SE")?.Id;
    }

    // 音のファイルを、新しい音として登録する（ID と名前はファイル名から仮に入れる）
    private SoundRow? RegisterFile(string rel, string? category)
    {
        rel = AssetLibrary.Normalize(rel);
        string stem = Path.GetFileNameWithoutExtension(rel);
        string id = stem; int n = 2;
        while (_rows.Any(r => r.Id == id)) id = $"{stem}_{n++}";
        category ??= rel.StartsWith("sound/", StringComparison.OrdinalIgnoreCase) ? "BGM" : "SE";
        var row = new SoundRow { Category = category, Id = id, Name = stem, File = rel, IsLoop = category == "BGM", Volume = 1f };
        _rows.Add(row);
        MarkDirty();
        RebuildAll();
        SelectRow(row);
        CommitNow();
        Hub?.ShowStatus($"「{rel}」を {(category == "BGM" ? "BGM" : "効果音")}「{id}」として登録しました");
        return row;
    }

    private void SetFile(SoundRow r, string rel)
    {
        r.File = AssetLibrary.Normalize(rel);
        if (string.IsNullOrWhiteSpace(r.Id)) r.Id = Path.GetFileNameWithoutExtension(rel);
        if (string.IsNullOrWhiteSpace(r.Name)) r.Name = Path.GetFileNameWithoutExtension(rel);
        MarkDirty();
        ShowDetail(r);
        RebuildAll();
        CommitNow();
    }

    // ── 操作 ────────────────────────────────────
    private void AddRow(string category)
    {
        var r = new SoundRow { Category = category, IsLoop = category == "BGM", Volume = 1f };
        _rows.Add(r);
        MarkDirty();
        RebuildAll();
        SelectRow(r);
        CommitNow();
        _txtId.Focus();
        Hub?.ShowStatus("ID を入れ、素材パネルの音をダブルクリックかドラッグして、ファイルを選んでください");
    }

    private void Duplicate()
    {
        if (_cur == null) return;
        string baseId = _cur.Id + "_copy", id = baseId; int n = 2;
        while (_rows.Any(r => r.Id == id)) id = $"{baseId}{n++}";
        var c = new SoundRow { Category = _cur.Category, Id = id, Name = _cur.Name, File = _cur.File, IsLoop = _cur.IsLoop, Volume = _cur.Volume };
        _rows.Insert(_rows.IndexOf(_cur) + 1, c);
        MarkDirty(); RebuildAll(); SelectRow(c); CommitNow();
    }

    // 削除。使われている音は、どこが無音になるかを出して確かめる。
    private void DeleteCurrent()
    {
        if (_cur == null) return;
        int uses = _cur.Id.Length > 0 && !_rows.Any(r => r != _cur && r.Id == _cur.Id) ? UsageCounts().GetValueOrDefault(_cur.Id) : 0;
        string msg = $"音「{(_cur.Name.Length > 0 ? _cur.Name : _cur.Id)}」を削除しますか？" + (uses > 0 ? $"\n\n{uses} か所で使われています。削除すると、そこは無音になります。" : "") + "\n（元に戻す（Ctrl+Z）で戻せます）";
        if (MessageBox.Show(msg, "音の削除", MessageBoxButtons.YesNo, uses > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        int i = _rows.IndexOf(_cur);
        _rows.Remove(_cur);
        _cur = null;
        MarkDirty();
        RebuildAll();
        if (_rows.Count > 0) SelectRow(_rows[Math.Min(i, _rows.Count - 1)]); else ShowDetail(null);
        CommitNow();
    }

    // ── 元に戻す／やり直し ───────────────────────
    private Snap TakeSnap() => new()
    {
        Rows = _rows.Select(r => new SoundRow { Category = r.Category, Id = r.Id, Name = r.Name, File = r.File, IsLoop = r.IsLoop, Volume = r.Volume }).ToList(),
        Enemies = CloneList(_enemies), Gimmicks = CloneList(_gimmicks), Items = CloneList(_items),
        StageBgmId = _stageBgmId, ConfigJson = JsonConvert.SerializeObject(_config),
    };

    private void CommitNow()
    {
        _snapTimer.Stop();
        _history.Push(TakeSnap());
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Restore(Snap? s)
    {
        if (s == null) return;
        int idx = _cur == null ? 0 : _rows.IndexOf(_cur);
        _rows = s.Rows; _enemies = s.Enemies; _gimmicks = s.Gimmicks; _items = s.Items; _stageBgmId = s.StageBgmId;
        _config = JsonConvert.DeserializeObject<GameConfig>(s.ConfigJson) ?? new GameConfig();
        _cur = _rows.Count > 0 ? _rows[Math.Clamp(idx, 0, _rows.Count - 1)] : null;
        RebuildAll();
        if (_cur != null) SelectRow(_cur); else ShowDetail(null);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Undo() { if (_snapTimer.Enabled) CommitNow(); if (_history.CanUndo) Restore(_history.Undo()); }
    private void Redo() { if (_history.CanRedo) Restore(_history.Redo()); }

    // ── 保存 ────────────────────────────────────
    protected override void OnSave()
    {
        if (_snapTimer.Enabled) CommitNow();
        // 使っていない空の行（ID もファイルも無い）は保存しない。
        var rows = _rows.Where(r => !(string.IsNullOrWhiteSpace(r.Id) && string.IsNullOrWhiteSpace(r.File))).ToList();
        var bgm = rows.Where(r => r.Category == "BGM").ToList();
        var se = rows.Where(r => r.Category == "SE").ToList();
        var ui = rows.Where(r => r.Category == "UI").ToList();
        string? error = Validate("BGM", bgm) ?? Validate("効果音", se) ?? Validate("UI音", ui);
        if (error == null)
        {
            // SE と UI音は、ゲーム側では同じ辞書（seMap）に入る。カテゴリをまたぐ重複があると片方が上書きされて鳴らなくなる。
            var seIds = new HashSet<string>(se.Where(d => !string.IsNullOrWhiteSpace(d.Id)).Select(d => d.Id));
            var cross = ui.Select(d => d.Id).FirstOrDefault(id => !string.IsNullOrWhiteSpace(id) && seIds.Contains(id));
            if (cross != null) error = $"ID「{cross}」が効果音と UI音の両方にあります。\nゲーム内では同じ名前の置き場を共有するため、どちらかの ID を変えてください。";
        }
        if (error != null) { MessageBox.Show(error, "保存できません", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

        ResultBgm = bgm.Select(ToDef).ToList();
        ResultSe = se.Select(ToDef).ToList();
        ResultUiSe = ui.Select(ToDef).ToList();
        ResultEnemies = CloneList(_enemies);
        ResultGimmicks = CloneList(_gimmicks);
        ResultItems = CloneList(_items);
        ResultGameConfig = _config;
        ResultStageBgmId = _stageName != null && _stageBgmId != _stageBgmAtOpen ? _stageBgmId : null;
        FinishSave(); // 単独なら閉じる／アセット管理ウィンドウの中なら閉じずに保存を知らせる
    }

    private static string? Validate(string label, List<SoundRow> defs)
    {
        var seen = new HashSet<string>();
        foreach (var d in defs)
        {
            if (string.IsNullOrWhiteSpace(d.Id) && !string.IsNullOrWhiteSpace(d.File))
                return $"[{label}] ファイル「{d.File}」に ID がありません。\nID がないと、ゲームから呼べない無効なデータになります。";
            if (!string.IsNullOrWhiteSpace(d.Id) && string.IsNullOrWhiteSpace(d.File))
                return $"[{label}] ID「{d.Id}」にファイルが選ばれていません。\n素材パネルの音をダブルクリックかドラッグして選んでください。";
            if (!string.IsNullOrWhiteSpace(d.Id) && !seen.Add(d.Id))
                return $"[{label}] ID「{d.Id}」が重複しています。ID は一意にしてください。";
        }
        return null;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool typing = ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || ActiveControl is ComboBox;
        if (!typing && keyData == Keys.Space && _cur != null) { TogglePlay(_cur); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        AudioPreview.StateChanged -= OnAudioState;
        _snapTimer.Dispose();
        _thumbs.Dispose();
        base.OnFormClosed(e);
    }
}

// ───────────────────────────────────────────────
// SoundListView - 音の一覧（左）。種類ごとの見出し・小さな波形・▶ ボタン・使われている数・問題の ⚠
// 一覧の行を割り当て表へドラッグできる。高さは中身に合わせ、スクロールは外側の Panel に任せる。
// ───────────────────────────────────────────────
public sealed class SoundListView : Control
{
    public const string DragFormat = "Lab_Editor.SoundId";
    public sealed class Item
    {
        public SoundWorkspaceForm.SoundRow Row = null!;
        public string Group = "";
        public string? Problem;
        public string? Full;
        public int Uses;
        public Color Tint;
    }

    private List<Item> _items = new();
    private readonly List<(Item it, Rectangle r)> _rows = new();
    private readonly List<(string text, Rectangle r)> _heads = new();
    private SoundWorkspaceForm.SoundRow? _sel;
    private Point _downAt; private Item? _downItem;
    public string EmptyText { get; set; } = "";
    public string? PlayingPath { get; set; }

    public event Action<SoundWorkspaceForm.SoundRow>? Picked;
    public event Action<SoundWorkspaceForm.SoundRow>? PlayRequested;
    public event Action<SoundWorkspaceForm.SoundRow>? Activated;
    public event Action? DeleteRequested;
    public event Action<Rectangle>? ScrollToRequested;

    public SoundListView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        BackColor = UiTheme.CardBack;
        TabStop = true;
    }

    // ドラッグで運ばれている音の ID
    public static string? DraggedId(IDataObject? d) => d != null && d.GetDataPresent(DragFormat) ? d.GetData(DragFormat) as string : null;

    public void SetItems(List<Item> items, SoundWorkspaceForm.SoundRow? sel) { _items = items; _sel = sel; Relayout(); }
    public void SetSelected(SoundWorkspaceForm.SoundRow r) { _sel = r; Invalidate(); var row = _rows.FirstOrDefault(x => x.it.Row == r); if (row.it != null) ScrollToRequested?.Invoke(row.r); }
    public void FitWidth(int w) { if (w > 0) Width = w; Relayout(); }

    private int RowH => UiTheme.S(this, 46);

    private void Relayout()
    {
        _rows.Clear(); _heads.Clear();
        int y = UiTheme.S(this, 4), hh = UiTheme.S(this, 24);
        foreach (var g in _items.GroupBy(i => i.Group))
        {
            _heads.Add(($"{g.Key}　{g.Count()}", new Rectangle(8, y, Width - 16, hh)));
            y += hh;
            foreach (var it in g) { _rows.Add((it, new Rectangle(0, y, Width, RowH))); y += RowH; }
        }
        Height = Math.Max(y + 8, Parent?.ClientSize.Height ?? 100);
        Invalidate();
    }

    private Rectangle PlayRect(Rectangle r) => new(r.X + UiTheme.S(this, 8), r.Y + (r.Height - UiTheme.S(this, 26)) / 2, UiTheme.S(this, 26), UiTheme.S(this, 26));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_items.Count == 0) { TextRenderer.DrawText(g, EmptyText, UiTheme.Base, new Rectangle(10, 20, Width - 20, 60), UiTheme.TextMuted, TextFormatFlags.WordBreak); return; }
        foreach (var (text, r) in _heads)
        {
            TextRenderer.DrawText(g, text, UiTheme.Small, new Rectangle(r.X, r.Y + 5, r.Width, r.Height - 5), UiTheme.TextMuted, TextFormatFlags.Left);
            using var line = new Pen(UiTheme.CardBorder); g.DrawLine(line, r.X, r.Bottom - 2, r.Right, r.Bottom - 2);
        }
        foreach (var (it, r) in _rows)
        {
            if (!e.ClipRectangle.IntersectsWith(r)) continue;
            bool sel = it.Row == _sel;
            if (sel) using (var b = new SolidBrush(UiTheme.CardSelectedBack)) g.FillRectangle(b, r);
            using (var strip = new SolidBrush(it.Tint)) g.FillRectangle(strip, r.X, r.Y + 4, 3, r.Height - 8);
            // ▶（試聴）
            var pr = PlayRect(r);
            bool playing = it.Full != null && PlayingPath != null && string.Equals(PlayingPath, it.Full, StringComparison.OrdinalIgnoreCase);
            using (var pb = new SolidBrush(playing ? it.Tint : Color.FromArgb(236, 238, 241))) g.FillEllipse(pb, pr);
            TextRenderer.DrawText(g, playing ? "■" : "▶", UiTheme.Small, pr, playing ? Color.White : UiTheme.TextMain, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            int x = pr.Right + UiTheme.S(this, 8);
            int waveW = UiTheme.S(this, 64);
            var r1 = new Rectangle(x, r.Y + 5, r.Right - x - waveW - 14, 18);
            string title = (it.Problem != null ? "⚠ " : "") + (it.Row.Name.Length > 0 ? it.Row.Name : it.Row.Id.Length > 0 ? it.Row.Id : "（名前なし）");
            TextRenderer.DrawText(g, title, UiTheme.Bold, r1, it.Problem != null ? Color.Firebrick : UiTheme.TextMain, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            string sub = it.Problem ?? $"{(it.Row.Id.Length > 0 ? it.Row.Id : "ID なし")}　{(it.Uses > 0 ? $"使用 {it.Uses}" : "未使用")}";
            TextRenderer.DrawText(g, sub, UiTheme.Small, new Rectangle(x, r.Y + 24, r1.Width, 16), it.Problem != null ? Color.Firebrick : UiTheme.TextMuted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            // 小さな波形
            if (it.Full != null && AudioPreview.Peaks(it.Full, 48) is float[] pk && pk.Length > 0)
            {
                float max = Math.Max(0.0001f, pk.Max(Math.Abs));
                var wr = new Rectangle(r.Right - waveW - 8, r.Y + 8, waveW, r.Height - 16);
                float mid = wr.Y + wr.Height / 2f;
                using var wp = new Pen(Color.FromArgb(sel ? 220 : 150, it.Tint));
                for (int k = 0; k < 48; k++)
                {
                    float xx = wr.X + k * wr.Width / 48f;
                    g.DrawLine(wp, xx, mid - pk[k * 2 + 1] / max * (wr.Height / 2f), xx, mid - pk[k * 2] / max * (wr.Height / 2f) + 1);
                }
            }
            using (var sep = new Pen(Color.FromArgb(238, 240, 243))) g.DrawLine(sep, r.X + 8, r.Bottom - 1, r.Right - 8, r.Bottom - 1);
        }
    }

    private Item? HitTest(Point p) => _rows.FirstOrDefault(x => x.r.Contains(p)).it;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var row = _rows.FirstOrDefault(x => x.r.Contains(e.Location));
        if (row.it == null) return;
        if (e.Button == MouseButtons.Left && PlayRect(row.r).Contains(e.Location)) { PlayRequested?.Invoke(row.it.Row); return; }
        _downAt = e.Location; _downItem = row.it;
        _sel = row.it.Row; Invalidate();
        Picked?.Invoke(row.it.Row);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_downItem != null && (Math.Abs(e.X - _downAt.X) + Math.Abs(e.Y - _downAt.Y)) > 6 && _downItem.Row.Id.Length > 0)
        {
            var it = _downItem; _downItem = null;
            var data = new DataObject();
            data.SetData(DragFormat, it.Row.Id);
            DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Link);
        }
        Cursor = _rows.Any(x => PlayRect(x.r).Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _downItem = null; }
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); if (HitTest(PointToClient(MousePosition)) is Item it) Activated?.Invoke(it.Row); }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int i = _rows.FindIndex(x => x.it.Row == _sel);
        if (e.KeyCode == Keys.Down && i + 1 < _rows.Count) Picked?.Invoke(_rows[i + 1].it.Row);
        else if (e.KeyCode == Keys.Up && i > 0) Picked?.Invoke(_rows[i - 1].it.Row);
        else if (e.KeyCode == Keys.Enter && i >= 0) Activated?.Invoke(_rows[i].it.Row);
        else if (e.KeyCode == Keys.Delete) DeleteRequested?.Invoke();
    }
}

// ───────────────────────────────────────────────
// AssignBoardView - 割り当て表（右）。割り当て先（敵・ギミック…）ごとに、場面の行を並べる。
// 行：場面の名前｜割り当てた音（無ければ「鳴らさない」）｜▶｜✕。音をドラッグして落とすと割り当てる。
// ───────────────────────────────────────────────
public sealed class AssignBoardView : Control
{
    public sealed class Slot
    {
        public string Label = "";
        public bool IsBgm;
        public Func<string> Get = () => "";
        public Action<string> Set = _ => { };
        public Target? Owner;
    }
    public sealed class Target
    {
        public string Key = "", Group = "", Title = "";
        public Image? Icon;
        public List<Slot> Slots = new();
    }

    public List<Target> Targets { get; private set; } = new();
    private List<Target> _shown = new();
    private readonly List<(object o, Rectangle r)> _layout = new();   // string（見出し）／Target／Slot
    private Func<string, bool> _registered = _ => true;
    private Func<string, bool> _isBgm = _ => false;
    private Func<string, string> _nameOf = id => id;
    private Slot? _selSlot; private Slot? _dropSlot; private string? _dropPreview;
    private (string key, string label)? _selKey;
    public string? HighlightId { get; set; }
    public Slot? SelectedSlot => _selSlot;

    public event Action<string>? PlayRequested;
    public event Action? SlotChanged;
    public event Action<string>? SoundPicked;
    public event Action? SelectionChanged;
    public event Action<Rectangle>? ScrollToRequested;
    // ドラッグ中に「何が割り当たるか」を出すための問い合わせ（音の ID か、仮の名前）
    public Func<IDataObject?, string?> ResolveDrop = _ => null;
    // 落としたときに、割り当てる音の ID を決める（素材パネルのファイルなら登録してから）
    public Func<IDataObject?, string?> DropCommitted = _ => null;

    public AssignBoardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        BackColor = UiTheme.CardBack;
        AllowDrop = true;
        TabStop = true;
    }

    public void SetTargets(List<Target> all, List<Target> shown, Func<string, bool> registered, Func<string, bool> isBgm, Func<string, string> nameOf)
    {
        Targets = all; _shown = shown; _registered = registered; _isBgm = isBgm; _nameOf = nameOf;
        // 作り直しても、選んでいた行（割り当て先と場面の名前）は選んだままにする
        _selSlot = _selKey is var (k, l) ? all.FirstOrDefault(t => t.Key == k)?.Slots.FirstOrDefault(s => s.Label == l) : null;
        Relayout();
    }

    public void FitWidth(int w) { if (w > 0) Width = w; Relayout(); }

    public void SelectSlot(Slot s)
    {
        var t = s.Owner;
        var real = t == null ? s : Targets.FirstOrDefault(x => x.Key == t.Key)?.Slots.FirstOrDefault(x => x.Label == s.Label) ?? s;
        _selSlot = real; _selKey = (real.Owner?.Key ?? "", real.Label);
        Invalidate();
        var r = _layout.FirstOrDefault(x => ReferenceEquals(x.o, real) || (x.o is Slot sl && sl.Owner?.Key == real.Owner?.Key && sl.Label == real.Label));
        if (r.o != null) ScrollToRequested?.Invoke(Rectangle.Inflate(r.r, 0, 30));
        SelectionChanged?.Invoke();
    }

    private int SlotH => UiTheme.S(this, 30);

    private void Relayout()
    {
        _layout.Clear();
        int y = UiTheme.S(this, 4);
        foreach (var g in _shown.GroupBy(t => t.Group))
        {
            _layout.Add((g.Key, new Rectangle(8, y, Width - 16, UiTheme.S(this, 24)))); y += UiTheme.S(this, 24);
            foreach (var t in g)
            {
                _layout.Add((t, new Rectangle(0, y, Width, UiTheme.S(this, 32)))); y += UiTheme.S(this, 32);
                foreach (var s in t.Slots) { _layout.Add((s, new Rectangle(0, y, Width, SlotH))); y += SlotH; }
                y += 4;
            }
        }
        Height = Math.Max(y + 8, Parent?.ClientSize.Height ?? 100);
        Invalidate();
    }

    private Rectangle PlayRect(Rectangle r) => new(r.Right - UiTheme.S(this, 62), r.Y + 3, UiTheme.S(this, 26), r.Height - 6);
    private Rectangle ClearRect(Rectangle r) => new(r.Right - UiTheme.S(this, 32), r.Y + 3, UiTheme.S(this, 26), r.Height - 6);
    private Rectangle SoundRect(Rectangle r) => new(r.X + UiTheme.S(this, 150), r.Y + 3, r.Width - UiTheme.S(this, 150) - UiTheme.S(this, 68), r.Height - 6);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_shown.Count == 0) { TextRenderer.DrawText(g, "当てはまる割り当て先がありません", UiTheme.Base, new Rectangle(10, 20, Width - 20, 40), UiTheme.TextMuted); return; }
        foreach (var (o, r) in _layout)
        {
            if (!e.ClipRectangle.IntersectsWith(r)) continue;
            if (o is string head)
            {
                TextRenderer.DrawText(g, head, UiTheme.Small, new Rectangle(r.X, r.Y + 6, r.Width, r.Height - 6), UiTheme.TextMuted);
                using var line = new Pen(UiTheme.CardBorder); g.DrawLine(line, r.X, r.Bottom - 2, r.Right, r.Bottom - 2);
            }
            else if (o is Target t)
            {
                int filled = t.Slots.Count(s => s.Get().Length > 0);
                if (t.Icon != null) g.DrawImage(t.Icon, r.X + 8, r.Y + 2, r.Height - 4, r.Height - 4);
                TextRenderer.DrawText(g, t.Title, UiTheme.Bold, new Rectangle(r.X + r.Height + 10, r.Y, r.Width - r.Height - 90, r.Height), UiTheme.TextMain, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (t.Slots.Count > 0)
                    TextRenderer.DrawText(g, $"{filled}/{t.Slots.Count}", UiTheme.Small, new Rectangle(r.Right - 70, r.Y, 60, r.Height), filled == t.Slots.Count ? UiTheme.KindSpecial : UiTheme.TextMuted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
            }
            else if (o is Slot s)
            {
                bool sel = s == _selSlot, drop = s == _dropSlot;
                string id = s.Get();
                bool hi = HighlightId != null && id == HighlightId && id.Length > 0;
                if (drop) using (var b = new SolidBrush(Color.FromArgb(255, 244, 214))) g.FillRectangle(b, r);
                else if (sel) using (var b = new SolidBrush(UiTheme.CardSelectedBack)) g.FillRectangle(b, r);
                else if (hi) using (var b = new SolidBrush(Color.FromArgb(240, 246, 255))) g.FillRectangle(b, r);
                TextRenderer.DrawText(g, s.Label, UiTheme.Base, new Rectangle(r.X + UiTheme.S(this, 24), r.Y, UiTheme.S(this, 124), r.Height), UiTheme.TextMain, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                var sr = SoundRect(r);
                using (var box = new Pen(drop ? Color.FromArgb(230, 160, 0) : UiTheme.CardBorder)) g.DrawRectangle(box, sr);
                string text; Color col;
                if (drop && _dropPreview != null) { text = "→ " + _dropPreview; col = UiTheme.NoticeFore; }
                else if (id.Length == 0) { text = "— 鳴らさない"; col = UiTheme.TextMuted; }
                else if (!_registered(id)) { text = $"⚠ {id}（登録されていない音）"; col = Color.Firebrick; }
                else if (s.IsBgm != _isBgm(id)) { text = $"⚠ {_nameOf(id)}（{(s.IsBgm ? "BGM でない" : "BGM")}）"; col = Color.Firebrick; }
                else { text = _nameOf(id); col = hi ? UiTheme.Accent : UiTheme.TextMain; }
                TextRenderer.DrawText(g, text, UiTheme.Base, Rectangle.Inflate(sr, -6, 0), col, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (id.Length > 0)
                {
                    TextRenderer.DrawText(g, "▶", UiTheme.Small, PlayRect(r), UiTheme.TextMain, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    TextRenderer.DrawText(g, "✕", UiTheme.Small, ClearRect(r), UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    private (Slot? s, Rectangle r) SlotAt(Point p) { var x = _layout.FirstOrDefault(a => a.o is Slot && a.r.Contains(p)); return (x.o as Slot, x.r); }

    private readonly ToolTip _tip = new() { InitialDelay = 400 };
    private object? _tipFor;
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var (s, r) = SlotAt(e.Location);
        bool btn = s != null && s.Get().Length > 0 && (PlayRect(r).Contains(e.Location) || ClearRect(r).Contains(e.Location));
        Cursor = btn ? Cursors.Hand : Cursors.Default;
        object? tipKey = s == null ? null : btn ? (PlayRect(r).Contains(e.Location) ? "play" : "clear") + s.GetHashCode() : s;
        if (!Equals(tipKey, _tipFor))
        {
            _tipFor = tipKey;
            _tip.SetToolTip(this, s == null ? "" : btn ? (PlayRect(r).Contains(e.Location) ? "試聴する" : "外す（鳴らさない）") : "音をここへドラッグして割り当てます。クリックで選び、左の音をダブルクリックしても割り当てられます");
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var (s, r) = SlotAt(e.Location);
        if (s == null) return;
        string id = s.Get();
        if (id.Length > 0 && PlayRect(r).Contains(e.Location)) { PlayRequested?.Invoke(id); return; }
        if (id.Length > 0 && ClearRect(r).Contains(e.Location)) { s.Set(""); SlotChanged?.Invoke(); Invalidate(); return; }
        _selSlot = s; _selKey = (s.Owner?.Key ?? "", s.Label);
        Invalidate();
        SelectionChanged?.Invoke();
        if (id.Length > 0 && SoundRect(r).Contains(e.Location)) SoundPicked?.Invoke(id);
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Delete || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Delete or Keys.Back && _selSlot != null && _selSlot.Get().Length > 0) { _selSlot.Set(""); SlotChanged?.Invoke(); Invalidate(); e.Handled = true; }
    }

    // ── ドラッグして落とす ──
    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        var (s, _) = SlotAt(PointToClient(new Point(e.X, e.Y)));
        string? id = s == null ? null : ResolveDrop(e.Data);
        e.Effect = s != null && id != null ? DragDropEffects.Copy : DragDropEffects.None;
        if (s != _dropSlot || _dropPreview != id) { _dropSlot = s; _dropPreview = id; Invalidate(); }
    }
    protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }
    protected override void OnDragLeave(EventArgs e) { base.OnDragLeave(e); _dropSlot = null; _dropPreview = null; Invalidate(); }
    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        var (s, _) = SlotAt(PointToClient(new Point(e.X, e.Y)));
        _dropSlot = null; _dropPreview = null;
        if (s == null) { Invalidate(); return; }
        _selSlot = s; _selKey = (s.Owner?.Key ?? "", s.Label);
        string? id = DropCommitted(e.Data);
        // 登録で表が作り直されていることがあるので、名前で選び直してから書く
        var real = Targets.FirstOrDefault(t => t.Key == _selKey.Value.key)?.Slots.FirstOrDefault(x => x.Label == _selKey.Value.label) ?? s;
        if (id != null) { real.Set(id); SlotChanged?.Invoke(); }
        Invalidate();
    }
}
