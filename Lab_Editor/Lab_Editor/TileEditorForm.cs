using System.Drawing.Drawing2D;
using Newtonsoft.Json;

namespace Lab_Editor;

// ───────────────────────────────────────────────
//  TileEditorForm - マップに敷き詰める地形タイルを登録・編集する画面
//
//  【以前の問題】（docs/asset_hub_redesign.md の T1〜T5）
//   ・左に絵つきカード、右に縦長のフォーム。表示範囲は別の小窓（固定 600×620、取り消しは1回だけ）で選んだ
//   ・1枚ずつしか直せない。「当たり判定あり」を 10 枚に付けるには 10 回選んで 10 回チェックした
//   ・並べたときの継ぎ目が見えない。削除の確認に「実際に何マス使われているか」が出ない
//   ・タイルセット画像（1枚に何マスも並んだ画像）は、1マスごとにタイルを足して範囲を選ぶ、を繰り返すしかなかった
//   ・画像を選ぶとき、プロジェクトの外のファイルを選ぶと「..\..\」のパスがそのまま保存され、配布すると絵が消えた
//  【この作り】（Tiled・Aseprite のタイルセット画面を手本にした）
//   左   : タイルの格子（タイルセット＝元の画像ごとにまとめる）。クリック／Ctrl・Shift＋クリック／ドラッグで範囲選択
//   中央 : 元画像の上で、表示範囲を直接ドラッグして決める（格子に吸い付く、ホイールで拡大）。下に 3×3 で並べた見本
//   右   : 性質。複数選んでいれば、まとめて変わる（混ざっている項目は ■ で出す）
//   ツールバー: 追加・複製・削除・タイルセットを切り分ける・壊せるブロック
//   キー  : Ctrl+C / Ctrl+V / Ctrl+D（複製）/ Delete / Ctrl+A / 矢印
//  保存先は assets/tiles.json。呼び出し側との約束（コンストラクタの引数と ResultTiles）は以前のまま。
// ───────────────────────────────────────────────
public class TileEditorForm : EditorFormBase
{
    // ゲームの1マスの大きさ（DrawPixel.cpp の TILE_SIZE）。表示範囲は、この大きさへ引き伸ばして描かれる。
    public const int GameTile = 32;

    private readonly string assetsPath;
    private readonly string _root;
    private List<TileDef> tiles;
    private readonly AssetDefinitions? assets;
    private bool _sync;

    public List<TileDef> ResultTiles => tiles;

    private readonly HistoryManager<List<TileDef>> _history = new();
    private readonly System.Windows.Forms.Timer _snapTimer = new() { Interval = 500 };
    // 画像ファイルの記憶（相対パス → 絵）。タイルセットは1枚を複数のタイルが使うので、読み込みを使い回す。
    private readonly Dictionary<string, Bitmap?> _sheets = new(StringComparer.OrdinalIgnoreCase);
    private StageIndex? _ownStages;   // 単独で開いたとき用（アセット管理の中ではウィンドウの数えを使う）

    // 選んでいるタイル（_cur は最後にクリックしたもの＝中央と右に詳しく出すもの）
    private readonly List<TileDef> _sel = new();
    private TileDef? _cur;

    // 画面の部品
    private readonly TextBox _txtSearch = new() { Dock = DockStyle.Fill, PlaceholderText = "名前・IDで探す", BorderStyle = BorderStyle.FixedSingle };
    private readonly TilePaletteView _palette;
    private readonly Panel _paletteScroll = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = UiTheme.CardBack };
    private readonly TileSourceCanvas _canvas = new() { Dock = DockStyle.Fill };
    private readonly TileTilingPreview _tiling = new() { Dock = DockStyle.Left };
    private readonly Label _canvasInfo = new() { Dock = DockStyle.Top, Height = 24, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), BackColor = UiTheme.PanelBack, AutoEllipsis = true };
    private readonly ComboBox _snap = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Font = UiTheme.Small };
    private readonly FieldStack _form = new() { Dock = DockStyle.Fill };
    private readonly Label _selHead = new() { AutoSize = false, Height = 30, Font = UiTheme.Heading, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label _lblId = new() { AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted };
    private readonly TextBox _txtName = new() { Font = UiTheme.Base };
    private readonly ColorField _color = new();
    private readonly CheckBox _chkCollide = Tri("当たり判定あり（乗れる・ぶつかる）");
    private readonly CheckBox _chkDeadly = Tri("即死（触れるとミスになる）");
    private readonly CheckBox _chkSlam = Tri("ドッスンの落下の衝撃で壊れる");
    private readonly CheckBox _chkRam = Tri("敵の体当たり・突進で壊れる");
    private readonly CheckBox _chkBullet = Tri("弾で壊れる");
    private readonly CheckBox _chkPlayer = Tri("編集中にクリックすると壊れる");
    private readonly NumericUpDown _minScale = Kit.Num(0, 99, 2, 0.1m, 100);
    private readonly ComboBox _cmbBreakSe = new() { DropDownStyle = ComboBoxStyle.DropDown, Font = UiTheme.Base };
    private readonly Label _usage = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, Tag = "hint" };
    private readonly Label _lblSprite = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Tag = "hint" };
    private readonly Label _warn = new() { AutoSize = false, Height = 0, ForeColor = Color.Firebrick, Font = UiTheme.Small, Tag = "hint" };
    private Control _nameField = null!;
    // 何も選んでいないときに、右の性質の代わりに出す案内（前に選んでいたタイルの値が灰色で残って見えないように）
    private readonly Label _noSel = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.CardBack, Visible = false,
        Text = "タイルを選ぶと、ここで性質を変えられます。\r\n複数選ぶと、まとめて変えられます。",
    };

    // ページの中だけで使う「コピーしたタイル」（Ctrl+C → Ctrl+V）
    private static List<TileDef>? _clipboard;

    public TileEditorForm(string assetsPath, List<TileDef> currentTiles, AssetDefinitions? assets = null)
        : base("タイル", "マップに敷き詰める地形タイルの、見た目・性質・壊し方を設定します。", new Size(1240, 760), new Size(980, 620))
    {
        this.assetsPath = assetsPath;
        _root = Path.GetDirectoryName(assetsPath)!;
        this.assets = assets;
        // 呼び出し元のリストを直接書き換えないよう、各要素を複製して持つ。
        tiles = currentTiles.Select(Clone).ToList();
        _palette = new TilePaletteView(Sheet) { Location = Point.Empty };

        BuildUi();
        _snapTimer.Tick += (s, e) => { _snapTimer.Stop(); CommitNow(); };
        _history.Push(Snapshot());
        InitUndo(Undo, Redo);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
        RebuildPalette();
        var first = tiles.FirstOrDefault(t => t.id == 1) ?? tiles.FirstOrDefault();
        if (first != null) SelectOnly(first); else ShowSelection();
    }

    private static CheckBox Tri(string text) => new() { Text = text, AutoSize = true, Font = UiTheme.Base, ThreeState = true, AutoCheck = false, Margin = new Padding(0, 3, 0, 3) };

    private static TileDef Clone(TileDef t) => new()
    {
        id = t.id, name = t.name, color = t.color, collidable = t.collidable, deadly = t.deadly, sprite = t.sprite,
        srcX = t.srcX, srcY = t.srcY, srcW = t.srcW, srcH = t.srcH,
        breakBySlam = t.breakBySlam, breakByRam = t.breakByRam, breakByBullet = t.breakByBullet, breakByPlayer = t.breakByPlayer,
        breakMinScale = t.breakMinScale, breakSe = t.breakSe,
    };

    private StageIndex Stages => Hub?.Stages ?? (_ownStages ??= StageIndex.Build(assetsPath));

    // ── 画面の組み立て ───────────────────────────
    private void BuildUi()
    {
        // 左：検索＋格子＋凡例
        var left = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var searchHost = new Panel { Dock = DockStyle.Top, Height = UiTheme.S(this, 36), Padding = new Padding(8, 8, 8, 4), BackColor = UiTheme.PanelBack };
        searchHost.Controls.Add(_txtSearch);
        _txtSearch.TextChanged += (s, e) => RebuildPalette();
        var legend = new Label
        {
            Dock = DockStyle.Bottom, Height = UiTheme.S(this, 40), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack,
            Padding = new Padding(8, 3, 4, 0),
            Text = "黒い帯＝当たり判定　赤＝即死　橙＝壊せる\r\nCtrl・Shift＋クリック／囲んで複数選択",
        };
        _paletteScroll.Controls.Add(_palette);
        left.Controls.Add(_paletteScroll);
        left.Controls.Add(legend);
        left.Controls.Add(searchHost);
        _paletteScroll.SizeChanged += (s, e) => _palette.FitWidth(_paletteScroll.ClientSize.Width);
        _palette.SelectionChanged += (s, e) => { _sel.Clear(); _sel.AddRange(_palette.Selected); _cur = _palette.Primary; ShowSelection(); };
        _palette.ZoomRequested += d => { _palette.CellPx = Math.Clamp(_palette.CellPx + d * 16, 32, 96); _palette.FitWidth(_paletteScroll.ClientSize.Width); };
        _palette.KeyCommand += PaletteKey;
        _palette.ContextRequested += ShowPaletteMenu;
        _palette.ScrollToRequested += r => { var p = _paletteScroll.AutoScrollPosition; int top = -p.Y; if (r.Top < top) _paletteScroll.AutoScrollPosition = new Point(0, r.Top); else if (r.Bottom > top + _paletteScroll.ClientSize.Height) _paletteScroll.AutoScrollPosition = new Point(0, r.Bottom - _paletteScroll.ClientSize.Height); };
        // 素材パネルから画像を格子へ落とす＝その画像で新しいタイルを作る
        AssetDrop.Attach(_palette, k => k == AssetFileKind.Image, rel => AddTileFromImage(rel));

        // 中央：情報の帯＋元画像のキャンバス＋下に並べた見本
        var center = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 176), BackColor = UiTheme.PanelBack, Padding = new Padding(10, 6, 10, 6) };
        var bottomLine = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = UiTheme.CardBorder };
        _tiling.Width = UiTheme.S(this, 164);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(14, 0, 0, 0) };
        tools.Controls.Add(new Label { Text = "並べたときの見え方（ゲームの2倍）", AutoSize = true, Font = UiTheme.Bold, Margin = new Padding(0, 0, 0, 6) });
        tools.Controls.Add(new Label { Text = "ゲームは、選んだ範囲を 32×32 のマスへ引き伸ばして描きます。\r\n継ぎ目が目立たないか、ここで確かめられます。", AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 0, 0, 10) });
        var snapRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        snapRow.Controls.Add(new Label { Text = "範囲の吸い付き", AutoSize = true, Font = UiTheme.Small, Margin = new Padding(0, 6, 6, 0) });
        _snap.Items.AddRange(new object[] { "32px（1マス）", "16px", "8px", "1px（吸い付かない）" });
        _snap.SelectedIndex = 0;
        _snap.SelectedIndexChanged += (s, e) => _canvas.Snap = _snap.SelectedIndex switch { 0 => 32, 1 => 16, 2 => 8, _ => 1 };
        snapRow.Controls.Add(_snap);
        tools.Controls.Add(snapRow);
        var regionBtns = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
        regionBtns.Controls.Add(Kit.Btn("画像ぜんぶを使う", () => SetRegionOfSelected(Rectangle.Empty, commit: true)));
        regionBtns.Controls.Add(Kit.Btn("全体を見る", () => _canvas.FitToView()));
        regionBtns.Controls.Add(Kit.Btn("素材パネルで表示", () => { if (_cur?.sprite is { Length: > 0 } sp) Hub?.RevealAsset(sp); }));
        regionBtns.Controls.Add(Kit.Btn("画像を外す", RemoveImage));
        tools.Controls.Add(regionBtns);
        tools.Controls.Add(new Label { Text = "ドラッグ＝範囲を決める　クリック＝そのマスを使う　ホイール＝拡大　中ボタン＝動かす\r\nShift を押しながらだと 1px 単位。素材パネルの画像をここへ落とすと、画像を差し替えます。", AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 8, 0, 0) });
        bottom.Controls.Add(tools);
        bottom.Controls.Add(_tiling);
        center.Controls.Add(_canvas);
        center.Controls.Add(_canvasInfo);
        center.Controls.Add(bottomLine);
        center.Controls.Add(bottom);
        _canvas.RegionChanging += r => { SetRegionOfSelected(r, commit: false); };
        _canvas.RegionCommitted += r => { SetRegionOfSelected(r, commit: true); };
        AssetDrop.Attach(_canvas, k => k == AssetFileKind.Image, rel => SetImageOfSelected(rel));

        // 右：性質
        var right = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        right.Controls.Add(_form);
        right.Controls.Add(_noSel);
        BuildForm();

        // 3分割（左｜中央｜右）
        var outer = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel1, BackColor = UiTheme.CardBorder };
        var inner = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel2, BackColor = UiTheme.CardBorder };
        outer.Panel1.Controls.Add(left);
        inner.Panel1.Controls.Add(center);
        inner.Panel2.Controls.Add(right);
        outer.Panel2.Controls.Add(inner);
        Body.Controls.Add(outer);
        SplitWhenReady(outer, 240, 640, 300);
        inner.HandleCreated += (s, e) => SplitLayout.Apply(inner, 380, 300, Math.Max(381, inner.Width - 330));
        inner.SizeChanged += (s, e) => { if (inner.Panel2MinSize == 0) SplitLayout.Apply(inner, 380, 300, Math.Max(381, inner.Width - 330)); };

        var tip = new ToolTip();
        Button B(string text, Action a, string t, bool danger = false) { var b = Kit.Btn(text, a, danger: danger); tip.SetToolTip(b, t); LeftBar.Controls.Add(b); return b; }
        B("＋ 追加", Add, "新しいタイルを足します。選んでいるタイルと同じ画像の、隣のマスから始めます");
        B("複製", Duplicate, "選んでいるタイルを複製します（Ctrl+D）");
        B("削除", Delete, "選んでいるタイルを削除します（Delete）", danger: true);
        LeftBar.Controls.Add(new Panel { Width = 1, Height = UiTheme.S(this, 24), BackColor = UiTheme.CardBorder, Margin = new Padding(4, 2, 8, 0) });
        B("タイルセットを切り分け…", SliceSheet, "選んでいるタイルの画像を、マスの大きさごとに切り分けて、まとめてタイルにします");
        B("壊せるブロック…", EditBreakableGimmicks, "ギミックの「壊せるブロック」の壊れ方を、タイルと同じ言葉で決めます");
    }

    private void BuildForm()
    {
        // 破壊音の候補（効果音とUI音のID）。登録が無い／読み込めていないときは、自由入力だけになる。
        _cmbBreakSe.Items.Add("");
        if (assets != null) foreach (var d in assets.Se.Concat(assets.UiSe)) _cmbBreakSe.Items.Add(d.id);

        _form.AddItem(_selHead);
        _form.AddItem(_lblId);
        _form.AddItem(_warn);
        _nameField = Kit.Field("名前", _txtName);
        _form.AddItem(_nameField);
        _form.AddItem(Kit.Field("色", _color, "画像がないタイルは、この色で描かれます。"));
        _form.AddItem(_lblSprite);
        _form.AddItem(_usage);

        _form.AddItem(Kit.Heading("性質"));
        _form.AddItem(_chkCollide);
        _form.AddItem(_chkDeadly);

        _form.AddItem(Kit.Heading("壊し方"));
        _form.AddItem(Kit.Hint("どれにもチェックしないと、絶対に壊れない地形になります。"));
        _form.AddItem(_chkSlam);
        _form.AddItem(_chkRam);
        _form.AddItem(_chkBullet);
        _form.AddItem(_chkPlayer);
        _form.AddItem(Kit.Field("壊すのに必要な相手の大きさ", _minScale, "0 なら大きさを問いません。2 なら、2倍以上に大きくした相手でないと壊せません。"));
        var seRow = new Panel { Height = 28 };
        var btnPlay = Kit.Btn("▶", () => PlaySe(_cmbBreakSe.Text.Trim()));
        btnPlay.AutoSize = false; btnPlay.Size = new Size(UiTheme.S(this, 34), UiTheme.S(this, 26)); btnPlay.Dock = DockStyle.Right;
        new ToolTip().SetToolTip(btnPlay, "この音を試聴する");
        _cmbBreakSe.Dock = DockStyle.Fill;
        seRow.Controls.Add(_cmbBreakSe);
        seRow.Controls.Add(btnPlay);
        _form.AddItem(Kit.Field("壊れたときに鳴らす音", seRow, "空欄なら無音です。音は「音」のページで登録します。"));

        _txtName.TextChanged += (s, e) => Edit(t => t.name = _txtName.Text);
        _color.ValueChanged += (s, e) => Edit(t => t.color = _color.Value.Length == 7 ? _color.Value : "#CCCCCC");
        void Wire(CheckBox c, Action<TileDef, bool> set) => c.Click += (s, e) =>
        {
            // 混ざっている（■）ときに押したら「全部オン」にする。オンなら「全部オフ」
            bool v = c.CheckState != CheckState.Checked;
            Edit(t => set(t, v), immediate: true);
            ShowSelection();
        };
        Wire(_chkCollide, (t, v) => t.collidable = v);
        Wire(_chkDeadly, (t, v) => t.deadly = v);
        Wire(_chkSlam, (t, v) => t.breakBySlam = v);
        Wire(_chkRam, (t, v) => t.breakByRam = v);
        Wire(_chkBullet, (t, v) => t.breakByBullet = v);
        Wire(_chkPlayer, (t, v) => t.breakByPlayer = v);
        _minScale.ValueChanged += (s, e) => Edit(t => t.breakMinScale = (float)_minScale.Value);
        _cmbBreakSe.TextChanged += (s, e) => Edit(t => t.breakSe = _cmbBreakSe.Text.Trim());
    }

    // 入力欄の変更を、選んでいるタイル全部へ書き戻す（名前は1枚だけのときしか触れない）。
    private void Edit(Action<TileDef> apply, bool immediate = false)
    {
        if (_sync || _sel.Count == 0) return;
        foreach (var t in _sel) apply(t);
        Changed(immediate);
    }

    private void Changed(bool immediate = false)
    {
        MarkDirty();
        _palette.Invalidate();
        RefreshPreview();
        UpdateWarning();
        if (immediate) CommitNow(); else { _snapTimer.Stop(); _snapTimer.Start(); }
    }

    // ── 画像の読み込み ──────────────────────────
    private Bitmap? Sheet(string spritePath)
    {
        if (string.IsNullOrEmpty(spritePath)) return null;
        if (_sheets.TryGetValue(spritePath, out var b)) return b;
        b = Kit.LoadBitmap(Path.Combine(_root, spritePath.Replace('/', '\\')));
        _sheets[spritePath] = b;
        return b;
    }

    // ── 格子（左） ──────────────────────────────
    private void RebuildPalette()
    {
        string q = _txtSearch.Text.Trim();
        var shown = tiles.Where(t => q.Length == 0 || t.id.ToString() == q || t.name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _palette.SetTiles(shown, q.Length > 0 ? $"「{q}」に合うタイルがありません" : "タイルがありません");
        _palette.SetSelection(_sel, _cur);
        _palette.FitWidth(_paletteScroll.ClientSize.Width);
    }

    private void SelectOnly(TileDef t)
    {
        _sel.Clear(); _sel.Add(t); _cur = t;
        _palette.SetSelection(_sel, _cur);
        _palette.ScrollTo(t);
        ShowSelection();
    }

    private void SelectMany(List<TileDef> list)
    {
        _sel.Clear(); _sel.AddRange(list); _cur = list.LastOrDefault();
        _palette.SetSelection(_sel, _cur);
        if (_cur != null) _palette.ScrollTo(_cur);
        ShowSelection();
    }

    // 選んでいるタイルを、中央と右に映す。
    private void ShowSelection()
    {
        _form.Visible = _sel.Count > 0;
        _noSel.Visible = _sel.Count == 0;
        _sync = true;
        if (_sel.Count == 0)
        {
            _selHead.Text = "タイルを選んでください";
            _lblId.Text = "";
            _canvas.SetImage(null, Rectangle.Empty, new List<Rectangle>());
            _canvasInfo.Text = "左の格子からタイルを選ぶか、素材パネルの画像を格子へドラッグして作ります";
            _sync = false; RefreshPreview(); return;
        }
        var cur = _cur ?? _sel[0];
        bool multi = _sel.Count > 1;
        _selHead.Text = multi ? $"{_sel.Count} 枚のタイル" : (cur.name.Length > 0 ? cur.name : $"タイル {cur.id}");
        _lblId.Text = multi ? "変えた項目は、選んでいる全部のタイルに入ります。" : $"ID {cur.id}（マップのデータに入る番号。自動で決まり、変えられません）";
        _nameField.Enabled = !multi;
        _txtName.Text = multi ? "" : cur.name;
        _color.Value = cur.color ?? "";
        void Set(CheckBox c, Func<TileDef, bool> get)
        {
            int on = _sel.Count(get);
            c.CheckState = on == 0 ? CheckState.Unchecked : on == _sel.Count ? CheckState.Checked : CheckState.Indeterminate;
        }
        Set(_chkCollide, t => t.collidable); Set(_chkDeadly, t => t.deadly);
        Set(_chkSlam, t => t.breakBySlam); Set(_chkRam, t => t.breakByRam); Set(_chkBullet, t => t.breakByBullet); Set(_chkPlayer, t => t.breakByPlayer);
        Kit.SetNum(_minScale, (decimal)cur.breakMinScale);
        _cmbBreakSe.Text = cur.breakSe ?? "";
        _sync = false;

        // 使われている数（全ステージのマス）
        int total = _sel.Sum(t => Stages.TileCount(t.id).Total);
        var c1 = Stages.TileCount(cur.id);
        _usage.Text = multi ? $"ステージで使われているマス：合わせて {total}"
            : c1.Total == 0 ? "どのステージにも置かれていません" : $"ステージで {c1.Total} マス使われています（{c1.Summary()}）";
        _usage.ForeColor = total == 0 ? UiTheme.TextMuted : UiTheme.TextMain;

        // 中央：元画像と範囲。同じ画像を使うほかのタイルの範囲も、薄く重ねる。
        var sheet = Sheet(cur.sprite);
        _lblSprite.Text = string.IsNullOrEmpty(cur.sprite) ? "画像：なし（色で描かれます）" : "画像：" + cur.sprite + (sheet == null ? "　⚠ 見つかりません" : "");
        _lblSprite.ForeColor = sheet == null && !string.IsNullOrEmpty(cur.sprite) ? Color.Firebrick : UiTheme.TextMuted;
        var others = tiles.Where(t => !_sel.Contains(t) && string.Equals(t.sprite, cur.sprite, StringComparison.OrdinalIgnoreCase) && t.srcW > 0 && t.srcH > 0)
                          .Select(t => new Rectangle(t.srcX, t.srcY, t.srcW, t.srcH)).ToList();
        _canvas.SetImage(sheet, RegionOf(cur), others);
        // 複数選んでいて、同じ画像のものがあれば、その範囲も「選んでいる」色で出す
        _canvas.SetSelectedExtras(_sel.Where(t => t != cur && string.Equals(t.sprite, cur.sprite, StringComparison.OrdinalIgnoreCase) && t.srcW > 0).Select(RegionOf).ToList());
        UpdateCanvasInfo();
        RefreshPreview();
        UpdateWarning();
        RefreshAssetHint();
    }

    private static Rectangle RegionOf(TileDef t) => t.srcW > 0 && t.srcH > 0 ? new Rectangle(t.srcX, t.srcY, t.srcW, t.srcH) : Rectangle.Empty;

    private void UpdateCanvasInfo()
    {
        var cur = _cur;
        if (cur == null) return;
        var sheet = Sheet(cur.sprite);
        if (sheet == null) { _canvasInfo.Text = string.IsNullOrEmpty(cur.sprite) ? "画像が選ばれていません。素材パネルの画像を、ここへドラッグしてください" : "⚠ 画像ファイルが見つかりません：" + cur.sprite; return; }
        var r = RegionOf(cur);
        _canvasInfo.Text = $"{cur.sprite}　{sheet.Width}×{sheet.Height}px　　" +
            (r.IsEmpty ? "画像ぜんぶを 1 マスに使います" : $"使う範囲：左 {r.X}・上 {r.Y}、{r.Width}×{r.Height}px");
    }

    private void RefreshPreview()
    {
        var cur = _cur;
        _tiling.Set(cur == null ? null : Sheet(cur.sprite), cur == null ? Rectangle.Empty : RegionOf(cur), cur == null ? Color.Empty : (Kit.ParseHex(cur.color) ?? Color.Gray));
    }

    // 保存しても問題ないかを、フォームの上に赤字で知らせる。
    private void UpdateWarning()
    {
        if (_cur == null) return;
        var msgs = new List<string>();
        if (tiles.Count(t => t.id == _cur.id) > 1) msgs.Add("⚠ 同じ ID のタイルが複数あります。後に定義した方だけが有効になります。");
        if (_sel.Count == 1 && string.IsNullOrWhiteSpace(_cur.name)) msgs.Add("⚠ 名前が空です。");
        _warn.Text = string.Join("\r\n", msgs);
        _warn.Height = msgs.Count == 0 ? 0 : 20 * msgs.Count + 4;
        _warn.Visible = msgs.Count > 0;
    }

    // ── 範囲・画像 ──────────────────────────────
    // 中央のキャンバスで決めた範囲を、いま見ているタイルへ入れる（ドラッグ中は commit=false で、見本だけ動かす）。
    private void SetRegionOfSelected(Rectangle r, bool commit)
    {
        var cur = _cur;
        if (cur == null) return;
        var sheet = Sheet(cur.sprite);
        if (sheet == null) return;
        // 画像ぜんぶと同じ範囲は「0」で持つ（以前からの書き方。ゲームも 0 を画像ぜんぶとして扱う）
        if (r.IsEmpty || r == new Rectangle(0, 0, sheet.Width, sheet.Height)) { cur.srcX = cur.srcY = cur.srcW = cur.srcH = 0; }
        else { cur.srcX = r.X; cur.srcY = r.Y; cur.srcW = r.Width; cur.srcH = r.Height; }
        if (commit) { _canvas.SetRegion(RegionOf(cur)); Changed(immediate: true); }
        else { MarkDirty(); _palette.Invalidate(); RefreshPreview(); }
        UpdateCanvasInfo();
    }

    // 画像を差し替える（素材パネルから落としたとき）。選んでいるタイル全部に同じ画像を入れ、範囲は画像ぜんぶに戻す。
    private void SetImageOfSelected(string rel)
    {
        if (_sel.Count == 0) { AddTileFromImage(rel); return; }
        foreach (var t in _sel) { t.sprite = AssetLibrary.Normalize(rel); t.srcX = t.srcY = t.srcW = t.srcH = 0; }
        _sheets.Remove(rel);
        Changed(immediate: true);
        ShowSelection();
    }

    private void RemoveImage()
    {
        if (_sel.Count == 0) return;
        foreach (var t in _sel) { t.sprite = ""; t.srcX = t.srcY = t.srcW = t.srcH = 0; }
        Changed(immediate: true);
        ShowSelection();
    }

    // ── 素材パネルとの約束 ──
    public override string? DescribeUse(AssetFile f)
    {
        if (f.Kind != AssetFileKind.Image) return null;
        return _sel.Count == 0 ? "この画像で新しいタイルを作る"
            : _sel.Count == 1 ? $"「{(_cur!.name.Length > 0 ? _cur.name : _cur.id.ToString())}」の画像にする" : $"選んでいる {_sel.Count} 枚の画像にする";
    }
    public override bool UseAsset(AssetFile f) { if (f.Kind != AssetFileKind.Image) return false; SetImageOfSelected(f.Rel); return true; }
    public override void Reveal(string key)
    {
        if (int.TryParse(key, out int id) && tiles.FirstOrDefault(t => t.id == id) is TileDef t)
        {
            if (_txtSearch.Text.Length > 0) _txtSearch.Text = "";
            SelectOnly(t);
        }
    }

    // ── 操作 ────────────────────────────────────
    private int NextId() => tiles.Count > 0 ? tiles.Max(t => t.id) + 1 : 0;

    // 追加。選んでいるタイルが画像を持っていれば、同じ画像の「右隣のマス」から始める（タイルセットを続けて作りやすい）。
    private void Add()
    {
        int id = NextId();
        var t = new TileDef { id = id, name = $"新タイル{id}", color = "#888888" };
        if (_cur != null && Sheet(_cur.sprite) is Bitmap sheet)
        {
            t.sprite = _cur.sprite; t.collidable = _cur.collidable;
            var r = RegionOf(_cur);
            if (!r.IsEmpty)
            {
                var next = new Rectangle(r.Right, r.Y, r.Width, r.Height);
                if (next.Right > sheet.Width) next = new Rectangle(0, r.Bottom, r.Width, r.Height);
                if (next.Bottom <= sheet.Height) { t.srcX = next.X; t.srcY = next.Y; t.srcW = next.Width; t.srcH = next.Height; }
                else { t.srcX = r.X; t.srcY = r.Y; t.srcW = r.Width; t.srcH = r.Height; }
            }
        }
        tiles.Add(t);
        AfterStructureChange(new List<TileDef> { t });
        _txtName.Focus(); _txtName.SelectAll();
    }

    private void AddTileFromImage(string rel)
    {
        rel = AssetLibrary.Normalize(rel);
        int id = NextId();
        var t = new TileDef { id = id, name = Path.GetFileNameWithoutExtension(rel), color = "#888888", sprite = rel };
        tiles.Add(t);
        AfterStructureChange(new List<TileDef> { t });
        // 大きな画像なら、切り分けるかを聞く（タイルセットの可能性が高い）
        if (Sheet(rel) is Bitmap b && (b.Width > GameTile * 2 || b.Height > GameTile * 2)
            && MessageBox.Show($"この画像は {b.Width}×{b.Height}px です。タイルセットとして、マスごとに切り分けますか？\n\n（「いいえ」なら、画像ぜんぶを 1 マスに使うタイルを 1 つだけ作ります）",
                "タイルセット", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
        {
            tiles.Remove(t);
            SliceImage(rel, t.collidable);
        }
    }

    private void Duplicate()
    {
        if (_sel.Count == 0) return;
        var made = new List<TileDef>();
        int id = NextId();
        foreach (var src in _sel.OrderBy(x => tiles.IndexOf(x)))
        {
            var t = Clone(src);
            t.id = id++;
            t.name = src.name + "のコピー";
            tiles.Add(t);
            made.Add(t);
        }
        AfterStructureChange(made);
    }

    private void CopySelection()
    {
        if (_sel.Count == 0) return;
        _clipboard = _sel.Select(Clone).ToList();
        // ほかのアプリへ貼れるよう、文字（JSON）としてもクリップボードへ置く
        try { Clipboard.SetText(JsonConvert.SerializeObject(_clipboard, Formatting.Indented)); } catch { }
        Hub?.ShowStatus($"タイル {_clipboard.Count} 枚をコピーしました（Ctrl+V で貼り付け）");
    }

    private void Paste()
    {
        var src = _clipboard;
        if (src == null)
        {
            // 前回の起動でコピーしたものなど、文字として入っている JSON も受け付ける
            try { src = JsonConvert.DeserializeObject<List<TileDef>>(Clipboard.GetText()); } catch { src = null; }
        }
        if (src == null || src.Count == 0) return;
        int id = NextId();
        var made = src.Select(s => { var t = Clone(s); t.id = id++; return t; }).ToList();
        tiles.AddRange(made);
        AfterStructureChange(made);
    }

    private void Delete()
    {
        if (_sel.Count == 0) return;
        // ID=0 は、ゲーム側で「何も置いていない」を表す特別なタイルなので、消せない。
        var targets = _sel.Where(t => t.id != 0).ToList();
        if (targets.Count == 0) { MessageBox.Show("ID 0 のタイル（空気）は、「何も置いていない」を表す特別なタイルなので削除できません。", "削除できません", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        var used = targets.Select(t => (t, c: Stages.TileCount(t.id))).Where(x => x.c.Total > 0).ToList();
        string names = string.Join("、", targets.Take(6).Select(t => $"「{t.name}」")) + (targets.Count > 6 ? $" ほか{targets.Count - 6}枚" : "");
        string msg = $"{names}を削除しますか？";
        if (used.Count > 0)
            msg += "\n\n次のタイルはステージで使われています。削除すると、そのマスは何も描かれず、当たり判定も無くなります：\n"
                + string.Join("\n", used.Take(8).Select(x => $"・{x.t.name}：{x.c.Total} マス（{x.c.Summary(3)}）"));
        else msg += "\n\nどのステージでも使われていません。";
        if (MessageBox.Show(msg, "タイルの削除", MessageBoxButtons.YesNo, used.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        int i = tiles.IndexOf(targets[0]);
        foreach (var t in targets) tiles.Remove(t);
        _sel.Clear(); _cur = null;
        var next = tiles.Count > 0 ? tiles[Math.Clamp(i, 0, tiles.Count - 1)] : null;
        AfterStructureChange(next == null ? new List<TileDef>() : new List<TileDef> { next });
    }

    // 足す・消すなど、タイルの並びが変わったあと。
    private void AfterStructureChange(List<TileDef> select)
    {
        MarkDirty();
        RebuildPalette();
        if (select.Count > 0) SelectMany(select); else ShowSelection();
        CommitNow();
    }

    // ── タイルセットの切り分け ──
    private void SliceSheet()
    {
        if (_cur == null || Sheet(_cur.sprite) == null) { MessageBox.Show("先に、切り分けたい画像を使っているタイルを選んでください。\n（素材パネルの画像を左の格子へドラッグしても始められます）", "タイルセットを切り分け", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        SliceImage(_cur.sprite, _cur.collidable);
    }

    // 画像をマスの大きさごとに切り分け、まだタイルになっていないマスを、まとめてタイルにする。
    private void SliceImage(string rel, bool collidable)
    {
        var sheet = Sheet(rel);
        if (sheet == null) return;
        using var dlg = new Form
        {
            Text = "タイルセットを切り分ける", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, Font = UiTheme.Base, BackColor = UiTheme.CardBack, ClientSize = new Size(UiTheme.S(this, 420), UiTheme.S(this, 230)),
        };
        var size = Kit.Num(4, 512, 0, 1, 80); Kit.SetNum(size, Math.Min(GameTile, Math.Min(sheet.Width, sheet.Height)));
        var skipEmpty = new CheckBox { Text = "すべて透明なマスは作らない", Checked = true, AutoSize = true };
        var skipHave = new CheckBox { Text = "すでにタイルになっているマスは作らない", Checked = true, AutoSize = true };
        var count = new Label { AutoSize = true, Font = UiTheme.Bold };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(14) };
        stack.Controls.Add(new Label { Text = $"{rel}（{sheet.Width}×{sheet.Height}px）", AutoSize = true, ForeColor = UiTheme.TextMuted });
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 6) };
        row.Controls.Add(new Label { Text = "1マスの大きさ (px)", AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
        row.Controls.Add(size);
        stack.Controls.Add(row);
        stack.Controls.Add(skipEmpty); stack.Controls.Add(skipHave);
        stack.Controls.Add(count);
        List<Rectangle> Cells()
        {
            int n = (int)size.Value;
            var have = new HashSet<Rectangle>(tiles.Where(t => string.Equals(t.sprite, rel, StringComparison.OrdinalIgnoreCase)).Select(t => RegionOf(t).IsEmpty ? new Rectangle(0, 0, sheet.Width, sheet.Height) : RegionOf(t)));
            var res = new List<Rectangle>();
            for (int y = 0; y + n <= sheet.Height; y += n)
                for (int x = 0; x + n <= sheet.Width; x += n)
                {
                    var r = new Rectangle(x, y, n, n);
                    if (skipHave.Checked && have.Contains(r)) continue;
                    if (skipEmpty.Checked && IsTransparent(sheet, r)) continue;
                    res.Add(r);
                }
            return res;
        }
        void Recount() { int c = Cells().Count; count.Text = c == 0 ? "作るタイルはありません" : $"{c} 枚のタイルを作ります"; }
        size.ValueChanged += (s, e) => Recount(); skipEmpty.CheckedChanged += (s, e) => Recount(); skipHave.CheckedChanged += (s, e) => Recount();
        Recount();
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 46), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 8, 10, 6) };
        bar.Controls.Add(Kit.Btn("切り分ける", () => dlg.DialogResult = DialogResult.OK, primary: true));
        bar.Controls.Add(Kit.Btn("キャンセル", () => dlg.DialogResult = DialogResult.Cancel));
        dlg.Controls.Add(stack); dlg.Controls.Add(bar);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var cells = Cells();
        if (cells.Count == 0) return;
        string stem = Path.GetFileNameWithoutExtension(rel);
        int id = NextId();
        var made = new List<TileDef>();
        foreach (var r in cells)
        {
            var t = new TileDef
            {
                id = id++, name = $"{stem} {r.X / r.Width + 1}-{r.Y / r.Height + 1}", color = "#888888", sprite = AssetLibrary.Normalize(rel), collidable = collidable,
                srcX = r.X, srcY = r.Y, srcW = r.Width, srcH = r.Height,
            };
            // 画像ぜんぶと同じ範囲なら 0 で持つ（以前からの書き方）
            if (r == new Rectangle(0, 0, sheet.Width, sheet.Height)) t.srcX = t.srcY = t.srcW = t.srcH = 0;
            tiles.Add(t); made.Add(t);
        }
        AfterStructureChange(made);
    }

    private static bool IsTransparent(Bitmap b, Rectangle r)
    {
        for (int y = r.Top; y < r.Bottom; y += Math.Max(1, r.Height / 16))
            for (int x = r.Left; x < r.Right; x += Math.Max(1, r.Width / 16))
                if (b.GetPixel(x, y).A > 8) return false;
        return true;
    }

    // ── 格子のキー操作・右クリック ──
    private void PaletteKey(Keys k)
    {
        switch (k)
        {
            case Keys.Delete: Delete(); break;
            case Keys.Control | Keys.C: CopySelection(); break;
            case Keys.Control | Keys.V: Paste(); break;
            case Keys.Control | Keys.D: Duplicate(); break;
            case Keys.F2: if (_sel.Count == 1) { _txtName.Focus(); _txtName.SelectAll(); } break;
        }
    }

    private void ShowPaletteMenu(Point screen)
    {
        var m = new ContextMenuStrip { Font = UiTheme.Base };
        bool any = _sel.Count > 0;
        m.Items.Add("複製（Ctrl+D）", null, (s, e) => Duplicate()).Enabled = any;
        m.Items.Add("コピー（Ctrl+C）", null, (s, e) => CopySelection()).Enabled = any;
        m.Items.Add("貼り付け（Ctrl+V）", null, (s, e) => Paste());
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("名前を変える（F2）", null, (s, e) => { _txtName.Focus(); _txtName.SelectAll(); }).Enabled = _sel.Count == 1;
        m.Items.Add("同じ画像のタイルをすべて選ぶ", null, (s, e) =>
        {
            if (_cur == null) return;
            SelectMany(tiles.Where(t => string.Equals(t.sprite, _cur.sprite, StringComparison.OrdinalIgnoreCase)).ToList());
        }).Enabled = any;
        m.Items.Add("この画像を素材パネルで表示", null, (s, e) => { if (_cur?.sprite is { Length: > 0 } sp) Hub?.RevealAsset(sp); }).Enabled = !string.IsNullOrEmpty(_cur?.sprite) && Hub != null;
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("削除（Delete）", null, (s, e) => Delete()).Enabled = any;
        m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
        m.Show(screen);
    }

    // ── 試聴 ──
    private void PlaySe(string id)
    {
        if (assets == null || id.Length == 0) return;
        var d = assets.Se.Concat(assets.UiSe).FirstOrDefault(x => x.id == id);
        if (d == null) return;
        AudioPreview.Play(Path.Combine(_root, d.file.Replace('/', '\\')), d.volume);
    }

    // 「壊せるブロック」はタイルではなくギミックとして作られているので、タイルの画面から辿れるよう導線を置いてある。
    // gimmicks.json のうち壊せるブロック型（type_enum=3）だけを取り出し、タイルと同じ言葉で壊し方を決める。OKで gimmicks.json を書き戻す。
    private void EditBreakableGimmicks()
    {
        if (assets == null) { MessageBox.Show("アセット定義を読み込めていないため開けません。", "壊せるブロックの設定"); return; }
        var blocks = assets.Gimmicks.Where(g => g.type_enum == 3).ToList();
        if (blocks.Count == 0) { MessageBox.Show("壊せるブロック型のギミックが登録されていません。", "壊せるブロックの設定"); return; }

        using var dlg = new Form
        {
            Text = "壊せるブロック（ギミック）の設定", Size = new Size(620, 700), MinimumSize = new Size(520, 480),
            StartPosition = FormStartPosition.CenterParent, Font = UiTheme.Base, BackColor = UiTheme.PanelBack,
        };
        var stack = new FieldStack { Dock = DockStyle.Fill };
        var rows = new List<(GimmickDef g, CheckBox slam, CheckBox ram, CheckBox bullet, CheckBox player, CheckBox tip, NumericUpDown scale)>();
        stack.AddItem(Kit.Hint("壊せるブロック（ギミックの「破壊ブロック」型）ごとに、誰がどうすれば壊れるかを決めます。"));
        foreach (var g in blocks)
        {
            var slam = new CheckBox { Text = "ドッスンの落下の衝撃で壊れる", Checked = g.breakBySlam, AutoSize = true };
            var ram = new CheckBox { Text = "敵の体当たりで壊れる", Checked = g.breakByRam, AutoSize = true };
            var bullet = new CheckBox { Text = "弾で壊れる", Checked = g.breakByBullet, AutoSize = true };
            var player = new CheckBox { Text = "クリックで壊れる", Checked = g.breakByPlayer, AutoSize = true };
            // 傾けて自重で崩れるのはギミックだけの概念（タイルは傾かない）。
            var tip = new CheckBox { Text = "45度以上傾けると自重で崩れる", Checked = g.breakByTip, AutoSize = true };
            var scale = Kit.Num(0, 99, 2, 0.1m, 100); Kit.SetNum(scale, (decimal)g.breakMinScale);
            stack.AddItem(Kit.Heading($"{(g.name.Length > 0 ? g.name : g.id)}   〔{g.id}〕"));
            foreach (var c in new Control[] { slam, ram, bullet, player, tip }) stack.AddItem(c);
            stack.AddItem(Kit.Field("壊すのに必要な相手の大きさ（0＝問わない）", scale));
            rows.Add((g, slam, ram, bullet, player, tip, scale));
        }
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 10, 12, 8), BackColor = UiTheme.CardBack };
        var ok = Kit.Btn("保存", () => { dlg.DialogResult = DialogResult.OK; }, primary: true);
        var cancel = Kit.Btn("キャンセル", () => { dlg.DialogResult = DialogResult.Cancel; });
        bar.Controls.Add(ok); bar.Controls.Add(cancel);
        dlg.Controls.Add(stack);
        dlg.Controls.Add(bar);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        foreach (var (g, slam, ram, bullet, player, tip, scale) in rows)
        {
            g.breakBySlam = slam.Checked; g.breakByRam = ram.Checked; g.breakByBullet = bullet.Checked;
            g.breakByPlayer = player.Checked; g.breakByTip = tip.Checked; g.breakMinScale = (float)scale.Value;
        }
        try
        {
            // タイルの保存とは独立して、ここで gimmicks.json だけを書き戻す（SaveToFolder は9本のJSONを全部書き直すので使わない）。
            File.WriteAllText(Path.Combine(assetsPath, "gimmicks.json"), JsonConvert.SerializeObject(assets.Gimmicks, Formatting.Indented));
            Hub?.ShowStatus("壊せるブロックの設定を保存しました");
            if (Hub == null) MessageBox.Show("壊せるブロックの設定を保存しました。", "壊せるブロックの設定");
        }
        catch (Exception ex) { MessageBox.Show("保存に失敗しました: " + ex.Message, "壊せるブロックの設定"); }
    }

    // ── 元に戻す／やり直し ───────────────────────
    private List<TileDef> Snapshot() => tiles.Select(Clone).ToList();

    private void CommitNow()
    {
        _snapTimer.Stop();
        _history.Push(Snapshot());
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
        UpdateWarning();
    }

    private void Restore(List<TileDef>? list)
    {
        if (list == null) return;
        var selIds = _sel.Select(t => t.id).ToHashSet();
        int curId = _cur?.id ?? 1;
        tiles = list;
        var sel = tiles.Where(t => selIds.Contains(t.id)).ToList();
        _sel.Clear(); _sel.AddRange(sel);
        _cur = tiles.FirstOrDefault(t => t.id == curId) ?? sel.LastOrDefault() ?? tiles.FirstOrDefault();
        if (_sel.Count == 0 && _cur != null) _sel.Add(_cur);
        RebuildPalette();
        ShowSelection();
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Undo() { if (_snapTimer.Enabled) CommitNow(); if (_history.CanUndo) Restore(_history.Undo()); }
    private void Redo() { if (_history.CanRedo) Restore(_history.Redo()); }

    // ── 保存 ────────────────────────────────────
    // 保存前に、ID の重複と名前の未入力を確認する（あとから配置したステージで、意図しないタイルになりやすいため）。
    private static List<string> Validate(List<TileDef> list)
    {
        var warnings = new List<string>();
        var dup = list.GroupBy(t => t.id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dup.Count > 0) warnings.Add($"ID が重複しています: {string.Join(", ", dup)}（後に定義した方だけが有効になります）。");
        var empty = list.Where(t => string.IsNullOrWhiteSpace(t.name)).Select(t => t.id).ToList();
        if (empty.Count > 0) warnings.Add($"名前が未入力のタイルがあります (ID: {string.Join(", ", empty)})。");
        return warnings;
    }

    protected override void OnSave()
    {
        if (_snapTimer.Enabled) CommitNow();
        var warnings = Validate(tiles);
        if (warnings.Count > 0 &&
            MessageBox.Show("保存前に確認してください:\n\n" + string.Join("\n", warnings) + "\n\nこのまま保存しますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        File.WriteAllText(Path.Combine(assetsPath, "tiles.json"), JsonConvert.SerializeObject(tiles, Formatting.Indented));
        FinishSave(); // 単独なら閉じる／アセット管理ウィンドウの中なら閉じずに保存を知らせる
    }

    // Ctrl+C / Ctrl+V / Ctrl+D / Ctrl+A は、文字を打っている最中でなければタイルの操作にする
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool typing = ActiveControl is TextBoxBase || ActiveControl is ComboBox { DropDownStyle: ComboBoxStyle.DropDown } || ActiveControl is NumericUpDown;
        if (!typing)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.C: CopySelection(); return true;
                case Keys.Control | Keys.V: Paste(); return true;
                case Keys.Control | Keys.D: Duplicate(); return true;
                case Keys.Control | Keys.A: SelectMany(_palette.Shown.ToList()); return true;
                case Keys.Delete: Delete(); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _snapTimer.Dispose();
        foreach (var b in _sheets.Values) b?.Dispose();
        base.OnFormClosed(e);
    }
}

// ───────────────────────────────────────────────
// TilePaletteView - タイルの格子（左）
// 元の画像（タイルセット）ごとに見出しを付けて並べる。クリック・Ctrl/Shift＋クリック・ドラッグの囲みで選ぶ。
// 高さは中身に合わせて自分で決め、スクロールは外側の Panel に任せる。
// ───────────────────────────────────────────────
public sealed class TilePaletteView : Control
{
    private readonly Func<string, Bitmap?> _sheet;
    private List<TileDef> _tiles = new();
    private readonly List<(TileDef t, Rectangle r)> _cells = new();
    private readonly List<(string text, Rectangle r)> _heads = new();
    private readonly HashSet<TileDef> _sel = new(ReferenceEqualityComparer.Instance);
    private TileDef? _primary, _anchor;
    private string _empty = "";
    private Point? _dragFrom; private Rectangle _marquee; private bool _marqueeOn;
    private HashSet<TileDef> _selAtDrag = new(ReferenceEqualityComparer.Instance);
    private readonly ToolTip _tip = new() { InitialDelay = 500 };
    private TileDef? _tipFor;

    public int CellPx { get; set; } = 48;
    private int _nameH;   // マスの下の名前の行の高さ（0＝出さない）
    public IEnumerable<TileDef> Shown => _tiles;
    public List<TileDef> Selected => _tiles.Where(_sel.Contains).ToList();
    public TileDef? Primary => _primary;
    public event EventHandler? SelectionChanged;
    public event Action<int>? ZoomRequested;
    public event Action<Keys>? KeyCommand;
    public event Action<Point>? ContextRequested;
    public event Action<Rectangle>? ScrollToRequested;

    public TilePaletteView(Func<string, Bitmap?> sheet)
    {
        _sheet = sheet;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        BackColor = UiTheme.CardBack;
        TabStop = true;
    }

    public void SetTiles(List<TileDef> tiles, string emptyText) { _tiles = tiles; _empty = emptyText; _sel.RemoveWhere(t => !tiles.Contains(t)); Relayout(); }
    public void SetSelection(IEnumerable<TileDef> sel, TileDef? primary)
    {
        _sel.Clear(); foreach (var t in sel) if (_tiles.Contains(t)) _sel.Add(t);
        _primary = primary; _anchor = primary; Invalidate();
    }
    public void FitWidth(int w) { if (w > 0) Width = w; Relayout(); }
    public void ScrollTo(TileDef t) { var c = _cells.FirstOrDefault(x => x.t == t); if (c.t != null) ScrollToRequested?.Invoke(c.r); }

    // 並びを計算し直す：見出し（元の画像の名前）＋その画像を使うタイルの格子
    private void Relayout()
    {
        _cells.Clear(); _heads.Clear();
        int pad = UiTheme.S(this, 8), gap = UiTheme.S(this, 6), headH = UiTheme.S(this, 24);
        int cell = UiTheme.S(this, CellPx);
        // マスの下に名前を1行出す（格子だけだと、どれが何のタイルか分からないため）。小さくしたときは出さない
        _nameH = CellPx >= 48 ? UiTheme.S(this, 16) : 0;
        int cols = Math.Max(1, (Width - pad * 2 + gap) / (cell + gap));
        int y = pad;
        // まとめ方：同じ画像を2枚以上のタイルが使っていれば、それは「タイルセット」なので画像ごとに見出しを付ける。
        // 1枚の画像を1つのタイルだけが使うもの（今のプロジェクトの大半）は、1つの見出しにまとめる（見出しだらけにしない）。
        var bySprite = _tiles.GroupBy(t => t.sprite ?? "", StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        // 並び順：0＝色だけ、1＝1枚絵、2＝タイルセット（画像ごと）
        int Order(TileDef t) => string.IsNullOrEmpty(t.sprite) ? 0 : bySprite[t.sprite] >= 2 ? 2 : 1;
        var groups = _tiles.GroupBy(t => Order(t) == 2 ? "2:" + t.sprite : Order(t) + ":", StringComparer.OrdinalIgnoreCase)
                           .OrderBy(g => g.Key[0]).ThenBy(g => g.Min(t => t.id));
        foreach (var g in groups)
        {
            char kind = g.Key[0];
            string label = kind == '0' ? "画像なし（色だけ）" : kind == '1' ? "1枚絵のタイル" : "タイルセット：" + Path.GetFileNameWithoutExtension(g.Key[2..]);
            int n = g.Count();
            _heads.Add(($"{label}　{n}", new Rectangle(pad, y, Width - pad * 2, headH)));
            y += headH;
            int i = 0;
            // タイルセットは元の画像の中の位置の順（左上から）、それ以外は ID の順
            var ordered = kind == '2' ? g.OrderBy(t => t.srcY).ThenBy(t => t.srcX).ThenBy(t => t.id) : g.OrderBy(t => t.id);
            foreach (var t in ordered)
            {
                _cells.Add((t, new Rectangle(pad + (i % cols) * (cell + gap), y + (i / cols) * (cell + gap + _nameH), cell, cell)));
                i++;
            }
            y += ((n + cols - 1) / cols) * (cell + gap + _nameH) + gap;
        }
        Height = Math.Max(y + pad, Parent?.ClientSize.Height ?? 100);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_tiles.Count == 0)
        {
            TextRenderer.DrawText(g, _empty + "\r\n素材パネルの画像を、ここへドラッグして作れます", UiTheme.Base, new Rectangle(0, 20, Width, 60), UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
            return;
        }
        foreach (var (text, r) in _heads)
        {
            TextRenderer.DrawText(g, text, UiTheme.Small, new Rectangle(r.X, r.Y + 4, r.Width, r.Height - 4), UiTheme.TextMuted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            using var line = new Pen(UiTheme.CardBorder);
            g.DrawLine(line, r.X, r.Bottom - 2, r.Right, r.Bottom - 2);
        }
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        foreach (var (t, r) in _cells)
        {
            if (!e.ClipRectangle.IntersectsWith(Rectangle.Inflate(r, 3, 3))) continue;
            TileTilingPreview.DrawTile(g, _sheet(t.sprite), t, r);
            // 目印：当たり判定＝下の黒い帯、即死＝右上の赤い三角、壊せる＝左上の橙の三角
            int k = Math.Max(4, r.Width / 7);
            if (t.collidable) using (var b = new SolidBrush(Color.FromArgb(200, 30, 32, 36))) g.FillRectangle(b, r.X, r.Bottom - Math.Max(3, k / 2), r.Width, Math.Max(3, k / 2));
            if (t.deadly) using (var b = new SolidBrush(UiTheme.KindEnemy)) g.FillPolygon(b, new[] { new Point(r.Right - k * 2, r.Y), new Point(r.Right, r.Y), new Point(r.Right, r.Y + k * 2) });
            if (t.breakBySlam || t.breakByRam || t.breakByBullet || t.breakByPlayer)
                using (var b = new SolidBrush(Color.FromArgb(240, 150, 30))) g.FillPolygon(b, new[] { new Point(r.X, r.Y), new Point(r.X + k * 2, r.Y), new Point(r.X, r.Y + k * 2) });
            if (_sel.Contains(t))
            {
                using var fill = new SolidBrush(Color.FromArgb(60, UiTheme.Accent));
                g.FillRectangle(fill, r);
                using var pen = new Pen(UiTheme.Accent, t == _primary ? 3 : 2);
                g.DrawRectangle(pen, r.X - 1, r.Y - 1, r.Width + 1, r.Height + 1);
            }
            else using (var pen = new Pen(UiTheme.CardBorder)) g.DrawRectangle(pen, r);
            if (_nameH > 0)
                TextRenderer.DrawText(g, t.name.Length > 0 ? t.name : t.id.ToString(), UiTheme.Small, new Rectangle(r.X - 2, r.Bottom + 1, r.Width + 4, _nameH),
                    _sel.Contains(t) ? UiTheme.Accent : UiTheme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        if (_marqueeOn)
        {
            using var b = new SolidBrush(Color.FromArgb(40, UiTheme.Accent));
            using var p = new Pen(UiTheme.Accent) { DashStyle = DashStyle.Dash };
            g.FillRectangle(b, _marquee); g.DrawRectangle(p, _marquee);
        }
    }

    private TileDef? HitTest(Point p) => _cells.FirstOrDefault(c => c.r.Contains(p)).t;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var t = HitTest(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (t != null && !_sel.Contains(t)) { _sel.Clear(); _sel.Add(t); _primary = _anchor = t; Invalidate(); SelectionChanged?.Invoke(this, EventArgs.Empty); }
            ContextRequested?.Invoke(PointToScreen(e.Location));
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        bool ctrl = (ModifierKeys & Keys.Control) != 0, shift = (ModifierKeys & Keys.Shift) != 0;
        if (t == null)
        {
            // 何も無い所から押した＝囲んで選ぶ
            _dragFrom = e.Location; _selAtDrag = ctrl || shift ? new HashSet<TileDef>(_sel, ReferenceEqualityComparer.Instance) : new(ReferenceEqualityComparer.Instance);
            if (!ctrl && !shift) { _sel.Clear(); Invalidate(); }
            return;
        }
        if (shift && _anchor != null)
        {
            // 見えている並び順で、前に選んだものから今のものまでをまとめて選ぶ
            int a = _cells.FindIndex(c => c.t == _anchor), b = _cells.FindIndex(c => c.t == t);
            if (!ctrl) _sel.Clear();
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) if (i >= 0) _sel.Add(_cells[i].t);
            _primary = t;
        }
        else if (ctrl) { if (!_sel.Remove(t)) _sel.Add(t); _primary = _sel.Contains(t) ? t : _sel.LastOrDefault(); _anchor = t; }
        else { _sel.Clear(); _sel.Add(t); _primary = _anchor = t; }
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is Point from)
        {
            var r = Rectangle.FromLTRB(Math.Min(from.X, e.X), Math.Min(from.Y, e.Y), Math.Max(from.X, e.X), Math.Max(from.Y, e.Y));
            if (r.Width + r.Height < 6) return;
            _marqueeOn = true; _marquee = r;
            _sel.Clear(); foreach (var x in _selAtDrag) _sel.Add(x);
            foreach (var c in _cells) if (c.r.IntersectsWith(r)) _sel.Add(c.t);
            Invalidate();
            return;
        }
        var t = HitTest(e.Location);
        if (t != _tipFor)
        {
            _tipFor = t;
            if (t == null) _tip.SetToolTip(this, "");
            else
            {
                var traits = new List<string>();
                if (t.collidable) traits.Add("当たり判定あり"); else traits.Add("すり抜けられる");
                if (t.deadly) traits.Add("即死");
                if (t.breakBySlam || t.breakByRam || t.breakByBullet || t.breakByPlayer) traits.Add("壊せる");
                _tip.SetToolTip(this, $"{t.name}（ID {t.id}）\n{string.Join("・", traits)}");
            }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragFrom != null)
        {
            _dragFrom = null;
            bool was = _marqueeOn; _marqueeOn = false;
            _primary = _cells.Where(c => _sel.Contains(c.t)).Select(c => c.t).LastOrDefault();
            _anchor = _primary;
            Invalidate();
            if (was || _sel.Count == 0) SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // Ctrl＋ホイール＝マスの大きさ（ホイールだけなら、外側の Panel がスクロールする）
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0) { ZoomRequested?.Invoke(e.Delta > 0 ? 1 : -1); ((HandledMouseEventArgs)e).Handled = true; return; }
        base.OnMouseWheel(e);
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down && _cells.Count > 0)
        {
            int i = Math.Max(0, _cells.FindIndex(c => c.t == _primary));
            var cur = _cells[i].r;
            int j = e.KeyCode switch
            {
                Keys.Left => Math.Max(0, i - 1),
                Keys.Right => Math.Min(_cells.Count - 1, i + 1),
                // 上下は、同じ列でいちばん近いマス
                Keys.Up => _cells.Select((c, k) => (c, k)).Where(x => x.c.r.Bottom <= cur.Top).OrderByDescending(x => x.c.r.Top).ThenBy(x => Math.Abs(x.c.r.X - cur.X)).Select(x => x.k).DefaultIfEmpty(i).First(),
                _ => _cells.Select((c, k) => (c, k)).Where(x => x.c.r.Top >= cur.Bottom).OrderBy(x => x.c.r.Top).ThenBy(x => Math.Abs(x.c.r.X - cur.X)).Select(x => x.k).DefaultIfEmpty(i).First(),
            };
            var t = _cells[j].t;
            if (!e.Shift) _sel.Clear();
            _sel.Add(t); _primary = t; if (!e.Shift) _anchor = t;
            ScrollTo(t);
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }
        if (e.KeyCode is Keys.Delete or Keys.F2) KeyCommand?.Invoke(e.KeyCode);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
}

// ───────────────────────────────────────────────
// TileSourceCanvas - 元画像の上で、タイルに使う範囲を直接ドラッグして決めるキャンバス（中央）
// 以前の別の小窓（TileRegionEditorForm）の代わり。格子に吸い付き、ホイールで拡大、中ボタンで動かす。
// ───────────────────────────────────────────────
public sealed class TileSourceCanvas : Control
{
    private Bitmap? _img;
    private Rectangle _region;                  // 使う範囲（画像の座標。空＝画像ぜんぶ）
    private List<Rectangle> _others = new();    // 同じ画像を使うほかのタイルの範囲
    private List<Rectangle> _extras = new();    // 一緒に選んでいるタイルの範囲
    private float _zoom = 1f; private PointF _pan; private bool _fitted;
    private bool _userView; // 人が拡大・移動したら、大きさが変わっても勝手に合わせ直さない
    private int _drag; // 0 なし, 1 新しく囲む, 2 動かす, 3〜6 角（左上・右上・左下・右下）, 9 画面を動かす
    private Point _downScreen; private Point _downImg; private Rectangle _downRegion; private PointF _downPan;

    public int Snap { get; set; } = 32;
    public event Action<Rectangle>? RegionChanging;
    public event Action<Rectangle>? RegionCommitted;

    public TileSourceCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(52, 56, 62);
        Cursor = Cursors.Cross;
    }

    public void SetImage(Bitmap? img, Rectangle region, List<Rectangle> others)
    {
        bool newImg = !ReferenceEquals(img, _img);
        _img = img; _region = region; _others = others; _extras = new();
        if (newImg) { _fitted = false; _userView = false; }
        Invalidate();
    }
    public void SetRegion(Rectangle r) { _region = r; Invalidate(); }
    public void SetSelectedExtras(List<Rectangle> r) { _extras = r; Invalidate(); }

    // 画像ぜんぶが収まる大きさに戻す（整数倍にして、ドットの太さをそろえる）
    public void FitToView()
    {
        _userView = false;
        if (_img == null || Width < 20 || Height < 20) return;
        float k = Math.Min((Width - 40f) / _img.Width, (Height - 40f) / _img.Height);
        _zoom = k >= 1 ? (float)Math.Floor(k) : k;
        _zoom = Math.Clamp(_zoom, 0.1f, 32f);
        _pan = new PointF((Width - _img.Width * _zoom) / 2f, (Height - _img.Height * _zoom) / 2f);
        _fitted = true;
        Invalidate();
    }

    private RectangleF ToScreen(Rectangle r) => new(_pan.X + r.X * _zoom, _pan.Y + r.Y * _zoom, r.Width * _zoom, r.Height * _zoom);
    private Point ToImage(Point p) => new((int)Math.Floor((p.X - _pan.X) / _zoom), (int)Math.Floor((p.Y - _pan.Y) / _zoom));
    private Rectangle Whole => _img == null ? Rectangle.Empty : new Rectangle(0, 0, _img.Width, _img.Height);
    private Rectangle Effective => _region.IsEmpty ? Whole : _region;

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_userView) FitToView(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_img == null)
        {
            TextRenderer.DrawText(g, "画像が選ばれていません\r\n素材パネルの画像を、ここへドラッグしてください", UiTheme.Base, ClientRectangle, Color.FromArgb(180, 186, 194), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        if (!_fitted) FitToView();
        var ir = ToScreen(Whole);
        // 市松模様（透明な部分が分かるように）
        using (var a = new SolidBrush(Color.FromArgb(78, 82, 90))) using (var b = new SolidBrush(Color.FromArgb(64, 68, 75)))
        {
            g.FillRectangle(b, ir);
            float c = 10;
            for (float y = ir.Top; y < ir.Bottom; y += c)
                for (float x = ir.Left; x < ir.Right; x += c)
                    if ((((int)((x - ir.Left) / c)) + ((int)((y - ir.Top) / c))) % 2 == 0) g.FillRectangle(a, x, y, Math.Min(c, ir.Right - x), Math.Min(c, ir.Bottom - y));
        }
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(_img, ir);
        g.PixelOffsetMode = PixelOffsetMode.Default;

        // 格子（32px＝ゲームの1マス）。拡大していて線が詰まりすぎないときだけ
        int grid = TileEditorForm.GameTile;
        if (grid * _zoom >= 8)
            using (var gp = new Pen(Color.FromArgb(60, 255, 255, 255)))
            {
                for (int x = grid; x < _img.Width; x += grid) g.DrawLine(gp, ir.X + x * _zoom, ir.Y, ir.X + x * _zoom, ir.Bottom);
                for (int y = grid; y < _img.Height; y += grid) g.DrawLine(gp, ir.X, ir.Y + y * _zoom, ir.Right, ir.Y + y * _zoom);
            }
        // ほかのタイルが使っている範囲（点線）
        using (var op = new Pen(Color.FromArgb(150, 255, 255, 255)) { DashStyle = DashStyle.Dot })
            foreach (var o in _others) { var r = ToScreen(o); g.DrawRectangle(op, r.X, r.Y, r.Width, r.Height); }
        using (var xp = new Pen(Color.FromArgb(200, 120, 190, 255), 2))
            foreach (var o in _extras) { var r = ToScreen(o); g.DrawRectangle(xp, r.X, r.Y, r.Width, r.Height); }

        // 使う範囲：外側を暗くして、枠と角のつまみ
        var sr = ToScreen(Effective);
        using (var dim = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
        {
            var reg = new Region(ir); reg.Exclude(sr); g.FillRegion(dim, reg); reg.Dispose();
        }
        using (var pen = new Pen(Color.FromArgb(255, 255, 200, 0), 2)) g.DrawRectangle(pen, sr.X, sr.Y, sr.Width, sr.Height);
        foreach (var h in Handles(sr)) { g.FillRectangle(Brushes.White, h); g.DrawRectangle(Pens.Black, h.X, h.Y, h.Width, h.Height); }
        TextRenderer.DrawText(g, $"{Effective.Width}×{Effective.Height}", UiTheme.Small, new Point((int)sr.X + 2, (int)sr.Y - 18 < 0 ? (int)sr.Y + 2 : (int)sr.Y - 18), Color.FromArgb(255, 255, 200, 0));
        TextRenderer.DrawText(g, $"{_zoom * 100:0}%", UiTheme.Small, new Point(6, Height - 20), Color.FromArgb(170, 176, 184));
    }

    private static RectangleF[] Handles(RectangleF r)
    {
        const float s = 7;
        return new[] { new RectangleF(r.X - s / 2, r.Y - s / 2, s, s), new RectangleF(r.Right - s / 2, r.Y - s / 2, s, s), new RectangleF(r.X - s / 2, r.Bottom - s / 2, s, s), new RectangleF(r.Right - s / 2, r.Bottom - s / 2, s, s) };
    }

    private int SnapOf() => (ModifierKeys & Keys.Shift) != 0 ? 1 : Math.Max(1, Snap);
    private static int Floor(int v, int s) => (int)Math.Floor(v / (double)s) * s;
    private static int Ceil(int v, int s) => (int)Math.Ceiling(v / (double)s) * s;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_img == null) return;
        _downScreen = e.Location; _downImg = ToImage(e.Location); _downRegion = Effective; _downPan = _pan;
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && (ModifierKeys & Keys.Alt) != 0)) { _drag = 9; Cursor = Cursors.SizeAll; return; }
        if (e.Button != MouseButtons.Left) return;
        var sr = ToScreen(Effective);
        var hs = Handles(sr);
        for (int i = 0; i < 4; i++) if (RectangleF.Inflate(hs[i], 4, 4).Contains(e.Location)) { _drag = 3 + i; return; }
        _drag = sr.Contains(e.Location) && !_region.IsEmpty ? 2 : 1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_img == null) return;
        if (_drag == 0)
        {
            var sr = ToScreen(Effective);
            var hs = Handles(sr);
            Cursor = RectangleF.Inflate(hs[0], 4, 4).Contains(e.Location) || RectangleF.Inflate(hs[3], 4, 4).Contains(e.Location) ? Cursors.SizeNWSE
                   : RectangleF.Inflate(hs[1], 4, 4).Contains(e.Location) || RectangleF.Inflate(hs[2], 4, 4).Contains(e.Location) ? Cursors.SizeNESW
                   : sr.Contains(e.Location) && !_region.IsEmpty ? Cursors.SizeAll : Cursors.Cross;
            return;
        }
        if (_drag == 9) { _pan = new PointF(_downPan.X + e.X - _downScreen.X, _downPan.Y + e.Y - _downScreen.Y); _fitted = true; _userView = true; Invalidate(); return; }
        var p = ToImage(e.Location);
        int s = SnapOf();
        Rectangle r;
        if (_drag == 1)
        {
            // まだ少ししか動いていないなら、クリック（そのマスを選ぶ）として扱う
            if (Math.Abs(e.X - _downScreen.X) + Math.Abs(e.Y - _downScreen.Y) < 4) return;
            int x0 = Math.Min(_downImg.X, p.X), y0 = Math.Min(_downImg.Y, p.Y), x1 = Math.Max(_downImg.X, p.X) + 1, y1 = Math.Max(_downImg.Y, p.Y) + 1;
            r = Rectangle.FromLTRB(Floor(x0, s), Floor(y0, s), Ceil(x1, s), Ceil(y1, s));
        }
        else if (_drag == 2)
        {
            int dx = (int)Math.Round((p.X - _downImg.X) / (double)s) * s, dy = (int)Math.Round((p.Y - _downImg.Y) / (double)s) * s;
            r = new Rectangle(_downRegion.X + dx, _downRegion.Y + dy, _downRegion.Width, _downRegion.Height);
            r.X = Math.Clamp(r.X, 0, Math.Max(0, _img.Width - r.Width)); r.Y = Math.Clamp(r.Y, 0, Math.Max(0, _img.Height - r.Height));
        }
        else
        {
            // 角：反対側の角を固定して、動かした角まで（角を追い越しても破綻しない）
            var d = _downRegion;
            (int ax, int ay) = _drag switch { 3 => (d.Right, d.Bottom), 4 => (d.X, d.Bottom), 5 => (d.Right, d.Y), _ => (d.X, d.Y) };
            int fx = (int)Math.Round(p.X / (double)s) * s, fy = (int)Math.Round(p.Y / (double)s) * s;
            r = Rectangle.FromLTRB(Math.Min(ax, fx), Math.Min(ay, fy), Math.Max(ax, fx), Math.Max(ay, fy));
            if (r.Width < 1) r.Width = s; if (r.Height < 1) r.Height = s;
        }
        r.Intersect(Whole);
        if (r.Width <= 0 || r.Height <= 0) return;
        _region = r;
        Invalidate();
        RegionChanging?.Invoke(r);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_img == null) { _drag = 0; return; }
        int d = _drag; _drag = 0;
        if (d == 9) { Cursor = Cursors.Cross; return; }
        if (d == 1 && Math.Abs(e.X - _downScreen.X) + Math.Abs(e.Y - _downScreen.Y) < 4)
        {
            // クリック＝そのマス（吸い付きの大きさ。1px のときはゲームの1マス）を使う
            int s = Snap <= 1 ? TileEditorForm.GameTile : Snap;
            var p = _downImg;
            if (!Whole.Contains(p)) return;
            var r = new Rectangle(Floor(p.X, s), Floor(p.Y, s), s, s);
            r.Intersect(Whole);
            _region = r; Invalidate();
            RegionCommitted?.Invoke(r);
            return;
        }
        if (d is >= 1 and <= 6) RegionCommitted?.Invoke(_region);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_img == null) return;
        // マウスの下の点を中心に拡大・縮小する
        float old = _zoom;
        float nz = e.Delta > 0 ? (_zoom >= 1 ? _zoom + 1 : _zoom * 1.25f) : (_zoom > 1 ? _zoom - 1 : _zoom / 1.25f);
        _zoom = Math.Clamp(nz, 0.1f, 32f);
        _pan = new PointF(e.X - (e.X - _pan.X) * _zoom / old, e.Y - (e.Y - _pan.Y) * _zoom / old);
        _fitted = true; _userView = true;
        Invalidate();
    }

    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); }
}

// ───────────────────────────────────────────────
// TileTilingPreview - 同じタイルを 3×3 に並べた見本（ゲームの2倍の大きさ）
// ゲームは、選んだ範囲を 32×32 のマスへ引き伸ばして描く（DrawPixel.cpp の DrawRectExtendGraph）。それと同じに描く。
// ───────────────────────────────────────────────
public sealed class TileTilingPreview : Control
{
    private Bitmap? _sheet; private Rectangle _region; private Color _color;

    public TileTilingPreview()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = UiTheme.PanelBack;
    }

    public void Set(Bitmap? sheet, Rectangle region, Color color) { _sheet = sheet; _region = region; _color = color; Invalidate(); }

    // タイル1マスを、ゲームと同じに描く（画像があれば範囲を引き伸ばして、無ければ色で塗る）。格子・左のパレットでも使う。
    public static void DrawTile(Graphics g, Bitmap? sheet, TileDef t, Rectangle dst)
    {
        var src = t.srcW > 0 && t.srcH > 0 ? new Rectangle(t.srcX, t.srcY, t.srcW, t.srcH) : Rectangle.Empty;
        DrawTile(g, sheet, src, Kit.ParseHex(t.color) ?? Color.Gray, dst);
    }

    public static void DrawTile(Graphics g, Bitmap? sheet, Rectangle src, Color color, Rectangle dst)
    {
        if (sheet == null)
        {
            using var b = new SolidBrush(color.IsEmpty ? Color.Gray : color);
            g.FillRectangle(b, dst);
            return;
        }
        if (src.IsEmpty) src = new Rectangle(0, 0, sheet.Width, sheet.Height);
        var old = g.InterpolationMode; var oldP = g.PixelOffsetMode;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(sheet, dst, src, GraphicsUnit.Pixel);
        g.InterpolationMode = old; g.PixelOffsetMode = oldP;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int cell = Math.Min((Width - 2) / 3, (Height - 2) / 3);
        cell = Math.Max(8, Math.Min(cell, TileEditorForm.GameTile * 2));
        int ox = (Width - cell * 3) / 2, oy = (Height - cell * 3) / 2;
        // 空の色（透明な部分）。ゲームの背景が見える場所なので、薄い空色にしておく
        using (var sky = new SolidBrush(Color.FromArgb(150, 196, 232))) g.FillRectangle(sky, ox, oy, cell * 3, cell * 3);
        if (_color.IsEmpty && _sheet == null) return;
        for (int y = 0; y < 3; y++) for (int x = 0; x < 3; x++) DrawTile(g, _sheet, _region, _color, new Rectangle(ox + x * cell, oy + y * cell, cell, cell));
        using var pen = new Pen(UiTheme.CardBorder);
        g.DrawRectangle(pen, ox - 1, oy - 1, cell * 3 + 1, cell * 3 + 1);
    }
}
