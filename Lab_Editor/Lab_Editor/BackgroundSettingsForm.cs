using System.Drawing.Drawing2D;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Lab_Editor;

// ───────────────────────────────────────────────
//  BackgroundSettingsForm - ステージの背景レイヤー（遠景・中景・近景）を設定する画面
//
//  【以前の問題】（docs/asset_hub_redesign.md の B1・B2）
//   ・プレビューが画像を枠の高さに引き伸ばし、速さに表示用の係数 0.3 を掛けていた。ゲームは画像を原寸で、
//     640×480 の画面に「カメラの位置 × 速さ」で描くので、見え方がまったく違った（大きさも、流れる速さも）
//   ・地形やプレイヤーとの関係が見えない（背景だけが流れる）。位置は数字でしか動かせず、元に戻すも無かった
//   ・いま開いているステージの背景しか触れなかった
//  【この作り】
//   左   : レイヤーの一覧（上ほど手前）。目のマークで一時的に隠す（保存されない）、ドラッグで重ね順を入れ替え
//   中央 : ゲームと同じ計算で描いた 640×480 の画面（DrawPixel.cpp の背景描画をそのまま移した）。地形と開始位置を重ねる。
//          選んだレイヤーを画面の上でドラッグすると、位置（ずらし）が変わる。右ボタン／中ボタンのドラッグ・ホイールでカメラを動かす
//   下   : ステージ全体の帯。ドラッグでカメラを動かす。「流してみる」でカメラが自動で往復する
//   右   : 選んだレイヤーの設定（画像・色・速さ・ループ・位置）
//   上   : どのステージの背景かを選べる（いま開いているステージ以外も直せる）
//  保存：いま開いているステージは、呼び出し側（Form1）がいつもの保存で書く。ほかのステージは、この画面がそのファイルの
//        "backgrounds" だけを書き換える（ほかの中身は触らない）。
// ───────────────────────────────────────────────
public class BackgroundSettingsForm : EditorFormBase
{
    // ゲームの画面の大きさとマスの大きさ（DrawPixel.cpp の SCREEN_WIDTH / SCREEN_HEIGHT / TILE_SIZE）
    public const int ScreenW = 640, ScreenH = 480, Tile = 32;

    // 保存した時点でのレイヤー一覧（いま開いているステージを編集していたときに、呼び出し側が読む）
    public List<BackgroundLayer> ResultLayers { get; private set; } = new();
    // いま編集しているのが、メイン画面で開いているステージか
    public bool EditingCurrentStage => _stageFile != null && _stageFile == _currentStageFile;

    private readonly string _projectRoot, _assetsPath;
    private readonly string? _currentStageFile;
    private readonly StageData? _currentStage;
    private readonly AssetDefinitions _assets;
    private string? _stageFile;           // 編集しているステージのファイル名（例 first_object.json）
    private StageData? _stage;            // そのステージ（地形を重ねて描くため）
    private List<BackgroundLayer> _layers = new();
    private BackgroundLayer? _cur;
    private readonly HashSet<BackgroundLayer> _hidden = new(ReferenceEqualityComparer.Instance); // 目のマークで隠しているもの（保存しない）
    private bool _sync;

    private readonly HistoryManager<List<BackgroundLayer>> _history = new();
    private readonly System.Windows.Forms.Timer _snapTimer = new() { Interval = 500 };
    private readonly Dictionary<string, Image?> _imgCache = new(StringComparer.OrdinalIgnoreCase);

    // 画面の部品
    private readonly ComboBox _cmbStage = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, Font = UiTheme.Base, Margin = new Padding(0, 3, 10, 0) };
    private readonly BgLayerListView _list = new() { Dock = DockStyle.Fill };
    private readonly GameScreenView _screen = new() { Dock = DockStyle.Fill };
    private readonly StageStripView _strip = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _chkTerrain = new() { Text = "地形を重ねる", Checked = true, AutoSize = true, Font = UiTheme.Small, Margin = new Padding(10, 6, 0, 0) };
    private readonly CheckBox _chkFrame = new() { Text = "画面の外も見る", AutoSize = true, Font = UiTheme.Small, Margin = new Padding(10, 6, 0, 0) };
    private Button _btnAuto = null!;
    private readonly Label _lblCam = new() { AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Margin = new Padding(10, 7, 0, 0) };
    private readonly System.Windows.Forms.Timer _autoTimer = new() { Interval = 16 };
    private int _autoDir = 1;

    private readonly FieldStack _detail = new() { Dock = DockStyle.Fill };
    private readonly Label _empty = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.CardBack, Visible = false,
        Text = "レイヤーがありません。\r\n「＋ レイヤー」で作るか、素材パネルの画像を画面へドラッグしてください。",
    };
    private readonly ImageViewport _imgView = new() { Height = 110, Placeholder = "画像なし（色だけのレイヤー）" };
    private readonly Label _lblFile = new() { AutoSize = false, Height = 20, ForeColor = UiTheme.TextMuted, Font = UiTheme.Small, Tag = "hint" };
    private readonly ColorField _color = new();
    private readonly SliderField _rate = new(0, 2, 0.05, 2, "0 ＝ 動かない（遠景）", "1 ＝ 地形と同じ速さ");
    private readonly Label _lblRate = new() { AutoSize = false, Height = 20, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Tag = "hint" };
    private readonly CheckBox _loop = new() { Text = "横にくり返し並べる（ループ）", AutoSize = true, Font = UiTheme.Base };
    private readonly NumericUpDown _offX = Kit.Num(-9999, 9999, 0, 1, 100);
    private readonly NumericUpDown _offY = Kit.Num(-9999, 9999, 0, 1, 100);
    private readonly Label _lblOrder = new() { AutoSize = false, Height = 20, ForeColor = UiTheme.TextMuted, Font = UiTheme.Small, Tag = "hint" };

    public BackgroundSettingsForm(string projectRoot, string assetsPath, string? currentStageFile, StageData? currentStage, AssetDefinitions assets)
        : base("背景", "遠景・中景・近景を重ねて、奥行きのある背景を作ります。ゲームと同じ計算で描いた画面で確かめながら調整できます。",
               new Size(1300, 780), new Size(1040, 640))
    {
        _projectRoot = projectRoot;
        _assetsPath = assetsPath;
        _currentStageFile = currentStageFile;
        _currentStage = currentStage;
        _assets = assets;

        BuildUi();
        _snapTimer.Tick += (s, e) => { _snapTimer.Stop(); CommitNow(); };
        _autoTimer.Tick += (s, e) => AutoScroll();
        InitUndo(Undo, Redo);

        // ステージの一覧（作業用の _ から始まるファイルは出さない）
        string dir = Path.Combine(assetsPath, "stages");
        var files = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Select(Path.GetFileName).Where(n => n != null && !n.StartsWith("_")).Select(n => n!).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>();
        foreach (var f in files) _cmbStage.Items.Add(new StageItem(f, f == currentStageFile));
        int start = files.FindIndex(f => f == currentStageFile);
        _sync = true;
        _cmbStage.SelectedIndex = start >= 0 ? start : (files.Count > 0 ? 0 : -1);
        _sync = false;
        if (_cmbStage.SelectedItem is StageItem si) LoadStage(si.File); else ShowDetail(null);
    }

    // ステージの選択肢（いま開いているステージには印を付ける）
    private sealed class StageItem
    {
        public readonly string File; private readonly bool _open;
        public StageItem(string f, bool open) { File = f; _open = open; }
        public override string ToString() => Path.GetFileNameWithoutExtension(File) + (_open ? "（編集中のステージ）" : "");
    }

    private static BackgroundLayer CloneLayer(BackgroundLayer l) => new()
    {
        drawOrder = l.drawOrder, sprite = l.sprite, color = l.color, scrollRate = l.scrollRate, loop = l.loop, offsetX = l.offsetX, offsetY = l.offsetY,
    };

    // ── ステージを読み込む ──
    private void LoadStage(string file)
    {
        _stageFile = file;
        if (file == _currentStageFile && _currentStage != null) _stage = _currentStage;
        else
        {
            try { _stage = StageData.LoadFromFile(Path.Combine(_assetsPath, "stages", file)); }
            catch (Exception ex) { _stage = null; MessageBox.Show("ステージを読み込めませんでした：\n" + ex.Message, "背景", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        _layers = (_stage?.Backgrounds ?? new List<BackgroundLayer>()).Select(CloneLayer).ToList();
        _hidden.Clear();
        _history.Clear();
        _history.Push(Snapshot());
        UpdateUndoState(false, false);
        SetHeading($"背景 — ステージ「{Path.GetFileNameWithoutExtension(file)}」");
        // カメラは、ゲームが始まったときと同じ位置（プレイヤーの 300px 左。端では止まる）から
        _screen.SetStage(_stage, _assets, Img);
        _strip.SetStage(_stage, _assets, Img);
        float camX = (_stage?.PlayerStartX ?? 0) - 300f, camY = (_stage?.PlayerStartY ?? 0) - 240f;
        SetCamera(camX, camY);
        RebuildList();
        var front = _layers.OrderByDescending(l => l.drawOrder).FirstOrDefault();
        if (front != null) SelectLayer(front); else ShowDetail(null);
    }

    // ── 画面の組み立て ───────────────────────────
    private void BuildUi()
    {
        // 左：レイヤー一覧
        var left = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var leftHead = new Label
        {
            Dock = DockStyle.Top, Height = UiTheme.S(this, 26), Text = "  レイヤー（上ほど手前）", Font = UiTheme.Bold, BackColor = UiTheme.PanelBack,
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = UiTheme.TextMain,
        };
        var leftFoot = new Label
        {
            Dock = DockStyle.Bottom, Height = UiTheme.S(this, 36), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack, Padding = new Padding(8, 3, 4, 0),
            Text = "ドラッグで重ね順を入れ替え。目のマークは画面で\r\n一時的に隠すだけで、保存されません。",
        };
        left.Controls.Add(_list);
        left.Controls.Add(leftFoot);
        left.Controls.Add(leftHead);
        _list.Picked += l => SelectLayer(l);
        _list.VisibilityToggled += l => { if (!_hidden.Remove(l)) _hidden.Add(l); _list.Hidden = _hidden; _list.Invalidate(); RefreshScreen(); };
        _list.Reordered += ApplyOrder;
        _list.KeyCommand += k => { if (k == Keys.Delete) Delete(); else if (k == (Keys.Control | Keys.D)) Duplicate(); };
        AssetDrop.Attach(_list, k => k == AssetFileKind.Image, rel => AddLayer(rel));

        // 中央：ゲーム画面＋その下の操作＋ステージの帯
        var center = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        var ops = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 34), WrapContents = false, Padding = new Padding(8, 3, 0, 0), BackColor = UiTheme.PanelBack };
        _btnAuto = Kit.Btn("▶ 流してみる", ToggleAuto);
        var tip = new ToolTip();
        tip.SetToolTip(_btnAuto, "カメラを左右へ自動で往復させて、背景の流れ方を見ます");
        tip.SetToolTip(_chkFrame, "ゲームの画面（640×480）の外まで描いて、画像の端がどこにあるかを見ます");
        ops.Controls.Add(_btnAuto);
        ops.Controls.Add(Kit.Btn("開始位置へ", () => SetCamera((_stage?.PlayerStartX ?? 0) - 300f, (_stage?.PlayerStartY ?? 0) - 240f)));
        ops.Controls.Add(_chkTerrain);
        ops.Controls.Add(_chkFrame);
        ops.Controls.Add(_lblCam);
        _chkTerrain.CheckedChanged += (s, e) => { _screen.ShowTerrain = _chkTerrain.Checked; RefreshScreen(); };
        _chkFrame.CheckedChanged += (s, e) => { _screen.ShowOutside = _chkFrame.Checked; RefreshScreen(); };
        var stripHost = new Panel { Dock = DockStyle.Bottom, Height = UiTheme.S(this, 64), BackColor = UiTheme.PanelBack, Padding = new Padding(8, 4, 8, 4) };
        stripHost.Controls.Add(_strip);
        var hint = new Label
        {
            Dock = DockStyle.Top, Height = UiTheme.S(this, 22), Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, BackColor = UiTheme.PanelBack, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0), AutoEllipsis = true,
            Text = "ゲームと同じ計算で描いた画面　左ドラッグ＝選んだレイヤーを動かす　右ドラッグ・ホイール＝カメラを動かす　下の帯＝ステージ全体",
        };
        center.Controls.Add(_screen);
        center.Controls.Add(hint);
        center.Controls.Add(ops);
        center.Controls.Add(stripHost);
        _screen.LayerDragged += (l, dx, dy, done) =>
        {
            if (l != _cur) SelectLayer(l);
            l.offsetX += dx; l.offsetY += dy;
            _sync = true; Kit.SetNum(_offX, (decimal)l.offsetX); Kit.SetNum(_offY, (decimal)l.offsetY); _sync = false;
            MarkDirty();
            RefreshScreen();
            if (done) { RebuildList(); CommitNow(); }
        };
        _screen.LayerPicked += l => { if (l != null) SelectLayer(l); };
        _screen.CameraMoved += (dx, dy) => SetCamera(_screen.CamX + dx, _screen.CamY + dy);
        _strip.CameraRequested += (x, y) => SetCamera(x, y);
        AssetDrop.Attach(_screen, k => k == AssetFileKind.Image, rel => AddLayer(rel));

        // 右：設定
        var right = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
        right.Controls.Add(_detail);
        right.Controls.Add(_empty);
        BuildDetailForm();

        var outer = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel1, BackColor = UiTheme.CardBorder };
        var inner = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel2, BackColor = UiTheme.CardBorder };
        outer.Panel1.Controls.Add(left);
        inner.Panel1.Controls.Add(center);
        inner.Panel2.Controls.Add(right);
        outer.Panel2.Controls.Add(inner);
        Body.Controls.Add(outer);
        SplitWhenReady(outer, 200, 640, 240);
        inner.HandleCreated += (s, e) => SplitLayout.Apply(inner, 380, 280, Math.Max(381, inner.Width - 300));
        inner.SizeChanged += (s, e) => { if (inner.Panel2MinSize == 0) SplitLayout.Apply(inner, 380, 280, Math.Max(381, inner.Width - 300)); };

        // ツールバー：ステージの選択＋レイヤーの操作
        LeftBar.Controls.Add(new Label { Text = "ステージ", AutoSize = true, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Margin = new Padding(0, 8, 4, 0) });
        LeftBar.Controls.Add(_cmbStage);
        _cmbStage.SelectedIndexChanged += (s, e) => SwitchStage();
        tip.SetToolTip(_cmbStage, "どのステージの背景を直すか。メイン画面で開いていないステージも直せます");
        Button B(string text, Action a, string t, bool danger = false) { var b = Kit.Btn(text, a, danger: danger); tip.SetToolTip(b, t); LeftBar.Controls.Add(b); return b; }
        B("＋ レイヤー", () => AddLayer(null), "いちばん手前に、新しいレイヤーを足します");
        B("複製", Duplicate, "選んでいるレイヤーを複製します（Ctrl+D）");
        B("削除", Delete, "選んでいるレイヤーを削除します（Delete）", danger: true);
        B("手前へ", () => MoveLayer(+1), "重ね順を1つ手前へ");
        B("奥へ", () => MoveLayer(-1), "重ね順を1つ奥へ");
    }

    private void BuildDetailForm()
    {
        _detail.AddItem(Kit.Heading("画像"));
        _detail.AddItem(_imgView);
        _detail.AddItem(_lblFile);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 0) };
        row.Controls.Add(Kit.Btn("素材パネルで表示", () => { if (_cur?.sprite is { Length: > 0 } sp) Hub?.RevealAsset(sp); }));
        row.Controls.Add(Kit.Btn("画像を外す", () => { if (_cur == null) return; _cur.sprite = ""; Changed(immediate: true); LoadImage(); }));
        _detail.AddItem(row);
        _detail.AddItem(Kit.Hint("画像は、素材パネルの画像をダブルクリックするか、画面・一覧へドラッグして選びます。"));

        _detail.AddItem(Kit.Heading("色（下地）"));
        _detail.AddItem(Kit.Field("色", _color, "画像がないレイヤーは、この色で画面いっぱいに塗られます。画像があるときは、画像の下に敷かれます。"));
        _color.ValueChanged += (s, e) => { if (_sync || _cur == null) return; _cur.color = _color.Value; Changed(); };

        _detail.AddItem(Kit.Heading("動き"));
        _detail.AddItem(Kit.Field("流れる速さ（カメラに対する割合）", _rate));
        _detail.AddItem(_lblRate);
        _rate.ValueChanged += (s, e) => { if (_sync || _cur == null) return; _cur.scrollRate = (float)_rate.Value; UpdateRateText(); Changed(); };
        _detail.AddItem(_loop);
        _loop.CheckedChanged += (s, e) => { if (_sync || _cur == null) return; _cur.loop = _loop.Checked; Changed(immediate: true); };
        _detail.AddItem(Kit.Hint("オフにすると、画像は1枚だけ流れていき、端まで行くと画面の外へ出ていきます。"));

        _detail.AddItem(Kit.Heading("位置"));
        var offs = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        offs.Controls.Add(Kit.Field("ずらし 横 (px)", _offX, null, 120));
        offs.Controls.Add(new Panel { Width = 12, Height = 1 });
        offs.Controls.Add(Kit.Field("ずらし 縦 (px)", _offY, null, 120));
        _detail.AddItem(offs);
        _detail.AddItem(Kit.Hint("画面の上でレイヤーをドラッグしても変えられます。プラスで右・下へずれます。"));
        _offX.ValueChanged += (s, e) => { if (_sync || _cur == null) return; _cur.offsetX = (float)_offX.Value; Changed(); };
        _offY.ValueChanged += (s, e) => { if (_sync || _cur == null) return; _cur.offsetY = (float)_offY.Value; Changed(); };
        _detail.AddItem(_lblOrder);
    }

    private void UpdateRateText()
    {
        if (_cur == null) return;
        _lblRate.Text = $"カメラが 100px 進むと、このレイヤーは {_cur.scrollRate * 100:0.#}px 流れます。空や山は 0.1〜0.3、手前の草むらは 0.8〜1.0 が目安。";
    }

    // ── 一覧 ────────────────────────────────────
    private string Full(string rel) => Path.Combine(_projectRoot, rel.Replace('/', '\\'));

    private Image? Img(string rel)
    {
        if (string.IsNullOrEmpty(rel)) return null;
        if (_imgCache.TryGetValue(rel, out var img)) return img;
        img = Kit.LoadBitmap(Full(rel));
        _imgCache[rel] = img;
        return img;
    }

    private void RebuildList()
    {
        _list.Hidden = _hidden;
        _list.SetLayers(_layers.OrderByDescending(x => x.drawOrder).ToList(), _cur, Img);
        RefreshScreen();
    }

    private void SelectLayer(BackgroundLayer l)
    {
        _cur = l;
        _list.SetSelected(l);
        _screen.Selected = l;
        ShowDetail(l);
        RefreshScreen();
        RefreshAssetHint();
    }

    // 選んだレイヤーの内容をフォームへ映す（映している最中は変更イベントを無視する）。
    private void ShowDetail(BackgroundLayer? l)
    {
        _empty.Visible = l == null;
        _detail.Visible = l != null;
        if (l == null) { _screen.Selected = null; RefreshScreen(); return; }
        _sync = true;
        _color.Value = l.color ?? "";
        _rate.Value = l.scrollRate;
        _loop.Checked = l.loop;
        Kit.SetNum(_offX, (decimal)l.offsetX);
        Kit.SetNum(_offY, (decimal)l.offsetY);
        _sync = false;
        var ordered = _layers.OrderByDescending(x => x.drawOrder).ToList();
        _lblOrder.Text = $"重ね順 {l.drawOrder}（手前から {ordered.IndexOf(l) + 1} 番目）。左の一覧でドラッグして入れ替えます。";
        UpdateRateText();
        LoadImage();
    }

    private void LoadImage()
    {
        if (_cur == null) return;
        var img = Img(_cur.sprite);
        _imgView.Image = img;
        _lblFile.Text = string.IsNullOrEmpty(_cur.sprite) ? "画像：なし" : $"{_cur.sprite}" + (img == null ? "　⚠ 見つかりません" : $"　{img.Width}×{img.Height}px（ゲームでもこの大きさで描かれます）");
        _lblFile.ForeColor = img == null && !string.IsNullOrEmpty(_cur.sprite) ? Color.Firebrick : UiTheme.TextMuted;
        RefreshScreen();
    }

    // 設定が変わったとき。一覧の1行とゲーム画面を描き直す。
    private void Changed(bool immediate = false)
    {
        MarkDirty();
        RebuildList();
        if (immediate) CommitNow(); else { _snapTimer.Stop(); _snapTimer.Start(); }
    }

    private void RefreshScreen()
    {
        _screen.SetLayers(_layers, _hidden);
        _strip.Invalidate();
    }

    // ── カメラ ──
    private void SetCamera(float x, float y)
    {
        // ゲームと同じ範囲に収める（左右：0〜ステージ幅−640、上下：0〜ステージ高さ−480。小さいステージは 0）
        float sw = (_stage?.MapW ?? 20) * Tile, sh = (_stage?.MapH ?? 15) * Tile;
        x = Math.Clamp(x, 0, Math.Max(0, sw - ScreenW));
        y = Math.Clamp(y, 0, Math.Max(0, sh - ScreenH));
        _screen.CamX = x; _screen.CamY = y;
        _strip.SetCamera(x, y);
        _lblCam.Text = $"カメラ {x:0}, {y:0}　ステージ {sw:0}×{sh:0}px";
        RefreshScreen();
    }

    private void ToggleAuto()
    {
        if (_autoTimer.Enabled) { _autoTimer.Stop(); _btnAuto.Text = "▶ 流してみる"; return; }
        _autoTimer.Start(); _btnAuto.Text = "■ 止める";
    }

    // カメラを左右に往復させる（1回に 3px＝走るプレイヤーを追うくらいの速さ）
    private void AutoScroll()
    {
        float sw = (_stage?.MapW ?? 20) * Tile;
        float max = Math.Max(0, sw - ScreenW);
        float x = _screen.CamX + 3 * _autoDir;
        if (x >= max) { x = max; _autoDir = -1; }
        if (x <= 0) { x = 0; _autoDir = 1; }
        SetCamera(x, _screen.CamY);
    }

    // ── ステージの切り替え ──
    private void SwitchStage()
    {
        if (_sync || _cmbStage.SelectedItem is not StageItem si || si.File == _stageFile) return;
        if (HasUnsavedChanges)
        {
            var r = MessageBox.Show($"ステージ「{Path.GetFileNameWithoutExtension(_stageFile)}」の背景に、保存していない変更があります。\n保存してから切り替えますか？", "背景",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel || (r == DialogResult.Yes && !SaveFromHostOrSelf()))
            {
                _sync = true; _cmbStage.SelectedIndex = _cmbStage.Items.Cast<StageItem>().ToList().FindIndex(x => x.File == _stageFile); _sync = false;
                return;
            }
            ClearDirty();
        }
        LoadStage(si.File);
    }

    private bool SaveFromHostOrSelf() => Hosted ? SaveFromHost() : TrySaveSelf();
    private bool TrySaveSelf() { OnSave(); return !HasUnsavedChanges; }

    // ── 操作 ────────────────────────────────────
    private void AddLayer(string? rel)
    {
        // 新しいレイヤーは、いちばん手前（最大の重ね順+1）へ置く。
        var l = new BackgroundLayer { drawOrder = _layers.Count == 0 ? 0 : _layers.Max(x => x.drawOrder) + 1, sprite = rel == null ? "" : AssetLibrary.Normalize(rel) };
        _layers.Add(l);
        MarkDirty();
        RebuildList();
        SelectLayer(l);
        CommitNow();
    }

    private void Duplicate()
    {
        if (_cur == null) return;
        var c = CloneLayer(_cur);
        c.drawOrder = _layers.Max(x => x.drawOrder) + 1;
        _layers.Add(c);
        MarkDirty(); RebuildList(); SelectLayer(c); CommitNow();
    }

    private void Delete()
    {
        if (_cur == null) return;
        var ordered = _layers.OrderByDescending(x => x.drawOrder).ToList();
        int i = ordered.IndexOf(_cur);
        _layers.Remove(_cur);
        _hidden.Remove(_cur);
        _cur = null;
        MarkDirty();
        RebuildList();
        var next = _layers.OrderByDescending(x => x.drawOrder).Skip(Math.Max(0, i - 1)).FirstOrDefault();
        if (next != null) SelectLayer(next); else ShowDetail(null);
        CommitNow();
        Hub?.ShowStatus("レイヤーを削除しました（Ctrl+Z で戻せます）");
    }

    // 重ね順を、隣のレイヤーと入れ替える。dir=+1で手前へ、-1で奥へ。
    private void MoveLayer(int dir)
    {
        if (_cur == null) return;
        var ordered = _layers.OrderByDescending(x => x.drawOrder).ToList();   // 手前が先頭
        int i = ordered.IndexOf(_cur), j = i - dir;
        if (j < 0 || j >= ordered.Count) return;
        (ordered[i], ordered[j]) = (ordered[j], ordered[i]);
        ApplyOrder(ordered);
    }

    // 一覧の並び（手前が先頭）どおりに、重ね順の数字を振り直す。
    // もとの数字の組み合わせ（例 0,5,10）はできるだけそのまま使い、並びだけを入れ替える（ファイルの差分を小さくするため）。
    // 同じ数字が重なっていて順番が決まらないときだけ、0,1,2… に振り直す。
    private void ApplyOrder(List<BackgroundLayer> frontFirst)
    {
        var values = _layers.Select(l => l.drawOrder).OrderByDescending(v => v).ToList();
        bool distinct = values.Distinct().Count() == values.Count;
        for (int k = 0; k < frontFirst.Count; k++)
            frontFirst[k].drawOrder = distinct ? values[k] : frontFirst.Count - 1 - k;
        MarkDirty();
        RebuildList();
        if (_cur != null) ShowDetail(_cur);
        CommitNow();
    }

    // ── 素材パネルとの約束 ──
    public override string? DescribeUse(AssetFile f) =>
        f.Kind != AssetFileKind.Image ? null : _cur == null ? "この画像で新しいレイヤーを作る" : "選んでいるレイヤーの画像にする";
    public override bool UseAsset(AssetFile f)
    {
        if (f.Kind != AssetFileKind.Image) return false;
        if (_cur == null) { AddLayer(f.Rel); return true; }
        _cur.sprite = f.Rel;
        Changed(immediate: true);
        LoadImage();
        return true;
    }
    // 「使われている場所」から来たとき：key はステージのファイル（stages/xxx.json）
    public override void Reveal(string key)
    {
        string file = Path.GetFileName(key);
        int i = _cmbStage.Items.Cast<StageItem>().ToList().FindIndex(x => x.File == file);
        if (i >= 0) _cmbStage.SelectedIndex = i;
    }

    // ── 元に戻す／やり直し ───────────────────────
    private List<BackgroundLayer> Snapshot() => _layers.Select(CloneLayer).ToList();

    private void CommitNow()
    {
        _snapTimer.Stop();
        _history.Push(Snapshot());
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Restore(List<BackgroundLayer>? list)
    {
        if (list == null) return;
        var ordered = _layers.OrderByDescending(x => x.drawOrder).ToList();
        int idx = _cur == null ? 0 : ordered.IndexOf(_cur);
        _layers = list;
        _hidden.Clear();
        var no = _layers.OrderByDescending(x => x.drawOrder).ToList();
        _cur = no.Count > 0 ? no[Math.Clamp(idx, 0, no.Count - 1)] : null;
        RebuildList();
        if (_cur != null) SelectLayer(_cur); else ShowDetail(null);
        UpdateUndoState(_history.CanUndo, _history.CanRedo);
    }

    private void Undo() { if (_snapTimer.Enabled) CommitNow(); if (_history.CanUndo) Restore(_history.Undo()); }
    private void Redo() { if (_history.CanRedo) Restore(_history.Redo()); }

    // ── 保存 ────────────────────────────────────
    protected override void OnSave()
    {
        if (_snapTimer.Enabled) CommitNow();
        ResultLayers = _layers.OrderBy(l => l.drawOrder).Select(l => new BackgroundLayer
        {
            drawOrder = l.drawOrder, sprite = l.sprite ?? "", color = l.color ?? "", scrollRate = l.scrollRate,
            loop = l.loop, offsetX = l.offsetX, offsetY = l.offsetY,
        }).ToList();
        if (!EditingCurrentStage && _stageFile != null)
        {
            // メイン画面で開いていないステージ：そのファイルの "backgrounds" だけを書き換える（ほかの中身は触らない）
            try
            {
                string path = Path.Combine(_assetsPath, "stages", _stageFile);
                var j = JObject.Parse(File.ReadAllText(path));
                j["backgrounds"] = new JArray(ResultLayers.Select(b => JToken.FromObject(b)));
                File.WriteAllText(path, j.ToString(Formatting.Indented));
            }
            catch (Exception ex)
            {
                MessageBox.Show("ステージに保存できませんでした：\n" + ex.Message, "背景", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }
        FinishSave(); // 単独なら閉じる／アセット管理ウィンドウの中なら閉じずに保存を知らせる
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool typing = ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || ActiveControl is ComboBox;
        if (!typing)
        {
            if (keyData == Keys.Delete) { Delete(); return true; }
            if (keyData == (Keys.Control | Keys.D)) { Duplicate(); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _autoTimer.Stop(); _autoTimer.Dispose(); _snapTimer.Dispose();
        foreach (var i in _imgCache.Values) i?.Dispose();
        base.OnFormClosed(e);
    }
}

// ───────────────────────────────────────────────
// GameScreenView - ゲームの 640×480 の画面を、ゲームと同じ計算で描く
// 背景（DrawPixel.cpp の「背景レイヤーの描画」と同じ式）→ 地形（奥の飾り・地形・手前の飾り）→ プレイヤーの開始位置。
// ───────────────────────────────────────────────
public sealed class GameScreenView : Control
{
    private const int W = BackgroundSettingsForm.ScreenW, H = BackgroundSettingsForm.ScreenH, T = BackgroundSettingsForm.Tile;
    private StageData? _stage; private AssetDefinitions? _assets; private Func<string, Image?> _img = _ => null;
    private List<BackgroundLayer> _layers = new(); private HashSet<BackgroundLayer> _hidden = new();
    private readonly Dictionary<int, TileDef> _tiles = new();
    public float CamX, CamY;
    public bool ShowTerrain = true, ShowOutside;
    public BackgroundLayer? Selected;
    // 画面の座標 → ゲームの座標の換算
    private RectangleF _screenRect; private float _k = 1;
    private Point _down; private int _drag; // 0 なし, 1 レイヤーを動かす, 2 カメラを動かす
    private BackgroundLayer? _dragLayer; private PointF _acc;

    public event Action<BackgroundLayer, float, float, bool>? LayerDragged;   // (レイヤー, 横, 縦, 離したか)
    public event Action<BackgroundLayer?>? LayerPicked;
    public event Action<float, float>? CameraMoved;

    public GameScreenView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(40, 43, 48);
    }

    public void SetStage(StageData? st, AssetDefinitions a, Func<string, Image?> img)
    {
        _stage = st; _assets = a; _img = img;
        _tiles.Clear(); foreach (var t in a.Tiles) _tiles[t.id] = t;
        Invalidate();
    }
    public void SetLayers(List<BackgroundLayer> l, HashSet<BackgroundLayer> hidden) { _layers = l; _hidden = hidden; Invalidate(); }

    // 1つのレイヤーを、ゲームと同じに描く（clip はゲームの画面の範囲。画面の外も見るときは広げる）
    private void DrawLayer(Graphics g, BackgroundLayer bl, RectangleF clip)
    {
        if (Kit.ParseHex(bl.color) is Color c) using (var b = new SolidBrush(c)) g.FillRectangle(b, clip);
        var img = _img(bl.sprite);
        if (img == null || img.Width <= 0 || img.Height <= 0) return;
        float pcx = CamX * bl.scrollRate, pcy = CamY * bl.scrollRate;
        float drawY = -pcy + bl.offsetY;
        if (bl.loop)
        {
            float x = -(pcx % img.Width) + bl.offsetX;
            while (x > clip.Left) x -= img.Width;
            for (; x < clip.Right; x += img.Width) g.DrawImage(img, (int)x, (int)drawY, img.Width, img.Height);
        }
        else g.DrawImage(img, (int)(-pcx + bl.offsetX), (int)drawY, img.Width, img.Height);
    }

    // レイヤーの画像が、いまどこに描かれているか（ゲームの画面の座標。ループなら画面に入っている1枚目）
    private RectangleF LayerBounds(BackgroundLayer bl)
    {
        var img = _img(bl.sprite);
        if (img == null) return Kit.ParseHex(bl.color) != null ? new RectangleF(0, 0, W, H) : RectangleF.Empty;
        float pcx = CamX * bl.scrollRate, pcy = CamY * bl.scrollRate;
        float drawY = -pcy + bl.offsetY;
        if (!bl.loop) return new RectangleF(-pcx + bl.offsetX, drawY, img.Width, img.Height);
        float x = -(pcx % img.Width) + bl.offsetX;
        while (x > 0) x -= img.Width;
        return new RectangleF(x, drawY, img.Width * (float)Math.Ceiling((W - x) / img.Width), img.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        // 何倍で見せるか：ゲームの画面が収まる大きさ（画面の外も見るときは、上下左右に半画面ぶんの余白を取る）
        float mx = ShowOutside ? W * 0.5f : 0, my = ShowOutside ? H * 0.5f : 0;
        _k = Math.Min((Width - 16f) / (W + mx * 2), (Height - 16f) / (H + my * 2));
        if (_k <= 0) return;
        float ox = (Width - (W + mx * 2) * _k) / 2f + mx * _k, oy = (Height - (H + my * 2) * _k) / 2f + my * _k;
        _screenRect = new RectangleF(ox, oy, W * _k, H * _k);
        var state = g.Save();
        g.TranslateTransform(ox, oy);
        g.ScaleTransform(_k, _k);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var clip = ShowOutside ? new RectangleF(-mx, -my, W + mx * 2, H + my * 2) : new RectangleF(0, 0, W, H);
        g.SetClip(clip);
        g.FillRectangle(Brushes.Black, clip);   // ゲームは何も描かない所が黒（ClearDrawScreen）
        foreach (var bl in _layers.OrderBy(l => l.drawOrder))
            if (!_hidden.Contains(bl)) DrawLayer(g, bl, clip);
        if (ShowTerrain && _stage != null) DrawTerrain(g, clip);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        // 選んでいるレイヤーの枠
        if (Selected != null && !_hidden.Contains(Selected))
        {
            var b = LayerBounds(Selected);
            if (!b.IsEmpty) using (var p = new Pen(Color.FromArgb(255, 255, 200, 0), 2 / _k) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, b.X, b.Y, b.Width, b.Height);
        }
        g.ResetClip();
        g.Restore(state);
        // ゲームの画面の枠（外も見るときに、どこまでが画面か分かるように）
        using (var fp = new Pen(ShowOutside ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(90, 255, 255, 255), ShowOutside ? 2 : 1)) g.DrawRectangle(fp, _screenRect.X, _screenRect.Y, _screenRect.Width, _screenRect.Height);
        if (ShowOutside)
            using (var dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
            {
                var reg = new Region(new RectangleF(ox - mx * _k, oy - my * _k, (W + mx * 2) * _k, (H + my * 2) * _k)); reg.Exclude(_screenRect); g.FillRegion(dim, reg); reg.Dispose();
            }
        TextRenderer.DrawText(g, $"ゲームの画面 640×480（×{_k:0.##}）", UiTheme.Small, new Point((int)_screenRect.X + 4, (int)_screenRect.Bottom + 2), Color.FromArgb(170, 176, 184));
        if (_layers.Count == 0)
            TextRenderer.DrawText(g, "レイヤーがありません。素材パネルの画像を、ここへドラッグしてください", UiTheme.Base, Rectangle.Round(_screenRect), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    // 地形（奥の飾り → 地形 → 手前の飾り）と、プレイヤーの開始位置を、カメラの位置に合わせて描く
    private void DrawTerrain(Graphics g, RectangleF clip)
    {
        if (_stage == null) return;
        int x0 = Math.Max(0, (int)Math.Floor((CamX + clip.Left) / T)), x1 = Math.Min(_stage.MapW - 1, (int)Math.Ceiling((CamX + clip.Right) / T));
        int y0 = Math.Max(0, (int)Math.Floor((CamY + clip.Top) / T)), y1 = Math.Min(_stage.MapH - 1, (int)Math.Ceiling((CamY + clip.Bottom) / T));
        void Layer(int[,]? m)
        {
            if (m == null) return;
            for (int y = y0; y <= y1 && y < m.GetLength(0); y++)
                for (int x = x0; x <= x1 && x < m.GetLength(1); x++)
                {
                    int id = m[y, x];
                    if (id == 0 || !_tiles.TryGetValue(id, out var td)) continue;
                    var dst = new Rectangle((int)(x * T - CamX), (int)(y * T - CamY), T, T);
                    TileTilingPreview.DrawTile(g, _img(td.sprite) as Bitmap, td, dst);
                }
        }
        Layer(_stage.DecoLayerBack); Layer(_stage.Map); Layer(_stage.DecoLayerFront);
        // プレイヤーの開始位置（大きさの目安）
        var pl = _img("img/プレイヤー.png");
        float px = _stage.PlayerStartX - CamX, py = _stage.PlayerStartY - CamY;
        // 大きさの目安なので、横 32px（ゲームの1マス）にそろえ、縦は絵の比率で描く
        if (pl != null) g.DrawImage(pl, px, py, 32f, 32f * pl.Height / Math.Max(1, pl.Width));
        else using (var b = new SolidBrush(Color.FromArgb(200, 46, 160, 100))) g.FillRectangle(b, px, py, 32, 32);
    }

    private PointF ToGame(Point p) => new((p.X - _screenRect.X) / _k, (p.Y - _screenRect.Y) / _k);

    // その点に描かれている、いちばん手前のレイヤー（画像の透明な所はすり抜ける）
    private BackgroundLayer? LayerAt(PointF gp)
    {
        foreach (var bl in _layers.OrderByDescending(l => l.drawOrder))
        {
            if (_hidden.Contains(bl)) continue;
            var img = _img(bl.sprite) as Bitmap;
            if (img != null)
            {
                var b = LayerBounds(bl);
                if (!b.Contains(gp)) continue;
                int ix = (int)((gp.X - b.X) % img.Width), iy = (int)(gp.Y - b.Y);
                if (ix >= 0 && iy >= 0 && ix < img.Width && iy < img.Height && img.GetPixel(ix, iy).A < 16) continue;
                return bl;
            }
            if (Kit.ParseHex(bl.color) != null) return bl;
        }
        return null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        _down = e.Location; _acc = PointF.Empty;
        if (e.Button is MouseButtons.Right or MouseButtons.Middle) { _drag = 2; Cursor = Cursors.SizeAll; return; }
        if (e.Button != MouseButtons.Left) return;
        var gp = ToGame(e.Location);
        // 選んでいるレイヤーの上なら、そのレイヤーを動かす。違う所なら、そこに見えているレイヤーを選んで動かす
        var hit = Selected != null && LayerBounds(Selected).Contains(gp) ? Selected : LayerAt(gp);
        if (hit == null) return;
        if (hit != Selected) LayerPicked?.Invoke(hit);
        _dragLayer = hit; _drag = 1; Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag == 0) return;
        float dx = (e.X - _down.X) / _k, dy = (e.Y - _down.Y) / _k;
        _down = e.Location;
        if (_drag == 2) { CameraMoved?.Invoke(-dx, -dy); return; }
        if (_drag == 1 && _dragLayer != null)
        {
            // 1px 単位で動かす（端数はためておく）。Shift を押していると、動きの大きい方向だけ
            _acc.X += dx; _acc.Y += dy;
            int ix = (int)_acc.X, iy = (int)_acc.Y;
            if ((ModifierKeys & Keys.Shift) != 0) { if (Math.Abs(ix) >= Math.Abs(iy)) iy = 0; else ix = 0; }
            if (ix != 0 || iy != 0) { _acc.X -= ix; _acc.Y -= iy; LayerDragged?.Invoke(_dragLayer, ix, iy, false); }
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == 1 && _dragLayer != null) LayerDragged?.Invoke(_dragLayer, 0, 0, true);
        _drag = 0; _dragLayer = null; Cursor = Cursors.Default;
    }

    // ホイール＝カメラを横へ（Shift で縦へ）
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float d = -e.Delta / 120f * 64;
        if ((ModifierKeys & Keys.Shift) != 0) CameraMoved?.Invoke(0, d); else CameraMoved?.Invoke(d, 0);
    }
}

// ───────────────────────────────────────────────
// StageStripView - ステージ全体を小さく描いた帯と、いまのカメラの範囲。ドラッグでカメラを動かす。
// ───────────────────────────────────────────────
public sealed class StageStripView : Control
{
    private StageData? _stage; private Bitmap? _cache;
    private float _camX, _camY;
    public event Action<float, float>? CameraRequested;

    public StageStripView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(150, 196, 232);
        Cursor = Cursors.Hand;
    }

    public void SetStage(StageData? st, AssetDefinitions a, Func<string, Image?> img)
    {
        _stage = st;
        _cache?.Dispose(); _cache = null;
        if (st?.Map == null) { Invalidate(); return; }
        // 1マス 4px で、地形だけを色で描いた絵を作っておく（毎回描くと重いので）
        var colors = a.Tiles.ToDictionary(t => t.id, t => AverageColor(t, img));
        int h = st.MapH, w = st.MapW;
        _cache = new Bitmap(Math.Max(1, w * 4), Math.Max(1, h * 4));
        using var g = Graphics.FromImage(_cache);
        g.Clear(Color.Transparent);
        for (int y = 0; y < h && y < st.Map.GetLength(0); y++)
            for (int x = 0; x < w && x < st.Map.GetLength(1); x++)
            {
                int id = st.Map[y, x];
                if (id == 0 || !colors.TryGetValue(id, out var c)) continue;
                using var b = new SolidBrush(c);
                g.FillRectangle(b, x * 4, y * 4, 4, 4);
            }
        Invalidate();
    }

    // タイルの見た目のだいたいの色（画像があれば、その真ん中あたりの色）
    private static Color AverageColor(TileDef t, Func<string, Image?> img)
    {
        if (img(t.sprite) is Bitmap b)
        {
            var r = t.srcW > 0 && t.srcH > 0 ? new Rectangle(t.srcX, t.srcY, t.srcW, t.srcH) : new Rectangle(0, 0, b.Width, b.Height);
            int rr = 0, gg = 0, bb = 0, n = 0;
            for (int y = r.Top; y < r.Bottom; y += Math.Max(1, r.Height / 6))
                for (int x = r.Left; x < r.Right; x += Math.Max(1, r.Width / 6))
                {
                    if (x >= b.Width || y >= b.Height) continue;
                    var c = b.GetPixel(x, y);
                    if (c.A < 64) continue;
                    rr += c.R; gg += c.G; bb += c.B; n++;
                }
            if (n > 0) return Color.FromArgb(rr / n, gg / n, bb / n);
        }
        return Kit.ParseHex(t.color) ?? Color.Gray;
    }

    public void SetCamera(float x, float y) { _camX = x; _camY = y; Invalidate(); }

    private RectangleF MapRect()
    {
        if (_stage == null) return RectangleF.Empty;
        float sw = _stage.MapW * 32f, sh = _stage.MapH * 32f;
        float k = Math.Min((Width - 2f) / sw, (Height - 2f) / sh);
        return new RectangleF((Width - sw * k) / 2f, (Height - sh * k) / 2f, sw * k, sh * k);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(UiTheme.PanelBack);
        var r = MapRect();
        if (r.IsEmpty) return;
        using (var sky = new SolidBrush(BackColor)) g.FillRectangle(sky, r);
        if (_cache != null) { g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; g.DrawImage(_cache, r); g.PixelOffsetMode = PixelOffsetMode.Default; }
        float k = r.Width / (_stage!.MapW * 32f);
        var cam = new RectangleF(r.X + _camX * k, r.Y + _camY * k, 640 * k, Math.Min(480, _stage.MapH * 32f) * k);
        using (var fill = new SolidBrush(Color.FromArgb(50, 255, 200, 0))) g.FillRectangle(fill, cam);
        using (var p = new Pen(Color.FromArgb(255, 230, 150, 0), 2)) g.DrawRectangle(p, cam.X, cam.Y, cam.Width, cam.Height);
    }

    private void Request(Point p)
    {
        var r = MapRect();
        if (r.IsEmpty || _stage == null) return;
        float k = r.Width / (_stage.MapW * 32f);
        // 押した所が、カメラの範囲のまん中になるように
        CameraRequested?.Invoke((p.X - r.X) / k - 320, (p.Y - r.Y) / k - 240);
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) Request(e.Location); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button == MouseButtons.Left) Request(e.Location); }
    protected override void Dispose(bool disposing) { if (disposing) _cache?.Dispose(); base.Dispose(disposing); }
}

// ───────────────────────────────────────────────
// BgLayerListView - レイヤーの一覧（上ほど手前）。目のマーク・サムネイル・名前・速さ。ドラッグで並べ替え。
// ───────────────────────────────────────────────
public sealed class BgLayerListView : Control
{
    private List<BackgroundLayer> _items = new();
    private BackgroundLayer? _sel;
    private Func<string, Image?> _img = _ => null;
    public HashSet<BackgroundLayer> Hidden { get; set; } = new();
    private int _dragFrom = -1, _dropAt = -1; private Point _down;

    public event Action<BackgroundLayer>? Picked;
    public event Action<BackgroundLayer>? VisibilityToggled;
    public event Action<List<BackgroundLayer>>? Reordered;
    public event Action<Keys>? KeyCommand;

    public BgLayerListView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = UiTheme.CardBack;
        TabStop = true;
    }

    public void SetLayers(List<BackgroundLayer> frontFirst, BackgroundLayer? sel, Func<string, Image?> img) { _items = frontFirst; _sel = sel; _img = img; Invalidate(); }
    public void SetSelected(BackgroundLayer l) { _sel = l; Invalidate(); }

    private int RowH => UiTheme.S(this, 52);
    private Rectangle RowRect(int i) => new(0, UiTheme.S(this, 4) + i * RowH, Width, RowH);
    private Rectangle EyeRect(Rectangle r) => new(r.X + 6, r.Y + (r.Height - 24) / 2, 24, 24);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_items.Count == 0) { TextRenderer.DrawText(g, "レイヤーがありません", UiTheme.Base, new Rectangle(10, 16, Width - 20, 30), UiTheme.TextMuted); return; }
        for (int i = 0; i < _items.Count; i++)
        {
            var l = _items[i]; var r = RowRect(i);
            bool sel = l == _sel, hid = Hidden.Contains(l);
            if (sel) using (var b = new SolidBrush(UiTheme.CardSelectedBack)) g.FillRectangle(b, r);
            // 目のマーク（隠しているときは、薄い線で消す）
            var er = EyeRect(r);
            TextRenderer.DrawText(g, "👁", UiTheme.Base, er, hid ? Color.FromArgb(190, 194, 200) : UiTheme.TextMain, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (hid) using (var p = new Pen(Color.FromArgb(200, 120, 126, 136), 2)) g.DrawLine(p, er.X + 3, er.Bottom - 4, er.Right - 3, er.Y + 4);
            // サムネイル
            var tr = new Rectangle(er.Right + 6, r.Y + 6, UiTheme.S(this, 56), r.Height - 12);
            var col = Kit.ParseHex(l.color);
            if (col is Color c) using (var b = new SolidBrush(c)) g.FillRectangle(b, tr);
            else using (var b = new HatchBrush(HatchStyle.LargeCheckerBoard, Color.FromArgb(225, 228, 232), Color.White)) g.FillRectangle(b, tr);
            if (_img(l.sprite) is Image img)
            {
                float k = Math.Min((float)tr.Width / img.Width, (float)tr.Height / img.Height);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(img, tr.X + (tr.Width - img.Width * k) / 2, tr.Y + (tr.Height - img.Height * k) / 2, img.Width * k, img.Height * k);
            }
            using (var bp = new Pen(UiTheme.CardBorder)) g.DrawRectangle(bp, tr);
            int x = tr.Right + 8;
            string name = string.IsNullOrEmpty(l.sprite) ? (col != null ? $"単色 {l.color}" : "（空のレイヤー）") : Path.GetFileNameWithoutExtension(l.sprite);
            TextRenderer.DrawText(g, name, UiTheme.Bold, new Rectangle(x, r.Y + 8, r.Right - x - 6, 18), hid ? UiTheme.TextMuted : UiTheme.TextMain, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, $"速さ ×{l.scrollRate:0.##}　{(l.loop ? "ループ" : "1枚")}", UiTheme.Small, new Rectangle(x, r.Y + 28, r.Right - x - 6, 16), UiTheme.TextMuted, TextFormatFlags.EndEllipsis);
            using (var sep = new Pen(Color.FromArgb(236, 238, 241))) g.DrawLine(sep, r.X + 6, r.Bottom - 1, r.Right - 6, r.Bottom - 1);
        }
        if (_dropAt >= 0)
        {
            int y = UiTheme.S(this, 4) + _dropAt * RowH;
            using var p = new Pen(Color.FromArgb(220, 214, 69, 65), 3);
            g.DrawLine(p, 4, y, Width - 4, y);
        }
    }

    private int IndexAt(Point p) { for (int i = 0; i < _items.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int i = IndexAt(e.Location);
        if (i < 0 || e.Button != MouseButtons.Left) return;
        if (EyeRect(RowRect(i)).Contains(e.Location)) { VisibilityToggled?.Invoke(_items[i]); return; }
        _dragFrom = i; _down = e.Location;
        _sel = _items[i]; Invalidate();
        Picked?.Invoke(_items[i]);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom < 0 || Math.Abs(e.Y - _down.Y) < 6) return;
        int at = Math.Clamp((e.Y - UiTheme.S(this, 4) + RowH / 2) / RowH, 0, _items.Count);
        if (at != _dropAt) { _dropAt = at; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragFrom >= 0 && _dropAt >= 0 && _dropAt != _dragFrom && _dropAt != _dragFrom + 1)
        {
            var list = _items.ToList();
            var l = list[_dragFrom];
            list.RemoveAt(_dragFrom);
            list.Insert(_dropAt > _dragFrom ? _dropAt - 1 : _dropAt, l);
            Reordered?.Invoke(list);
        }
        _dragFrom = -1; _dropAt = -1; Invalidate();
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int i = _items.IndexOf(_sel!);
        if (e.KeyCode == Keys.Up && i > 0) Picked?.Invoke(_items[i - 1]);
        else if (e.KeyCode == Keys.Down && i >= 0 && i + 1 < _items.Count) Picked?.Invoke(_items[i + 1]);
        else KeyCommand?.Invoke(e.KeyData);
    }
}
