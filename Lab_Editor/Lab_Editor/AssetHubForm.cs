using System.Drawing;
using System.Windows.Forms;

namespace Lab_Editor;

// ======================================================
// AssetHubForm - アセット管理の画面を1つにまとめたウィンドウ
//
// 【なぜ作ったか】（2026-11-29、docs/lab_editor_ui_audit.md の E 章）
// 以前は「アセット・ワークベンチ」「タイルエディタ」「アニメーションエディタ」「サウンド管理」
// 「サウンド割り当て」「背景レイヤー設定」がメニューの別々の項目で、どれも別のダイアログだった。
//   ・どれも「保存して閉じる」しか無く、続けて別の画面を触るには、閉じてメニューから開き直す必要があった
//   ・音を登録してから敵に割り当てる、のような「続けてやる作業」のたびに、2つの画面を行き来した
//   ・画面ごとに名前の付け方（ワークベンチ／エディタ／管理／設定）がばらばらだった
// そこで、RPGツクールの「データベース」と同じく、左の一覧でページを切り替える1つのウィンドウにまとめた。
//   ・各ページの「保存」はウィンドウを閉じない（Ctrl+S でも保存できる）
//   ・保存していない変更があるままページを移る／閉じるときだけ、保存するか確かめる
//   ・Ctrl+1〜6 でページを切り替えられる
//
// 【作りの約束】
// 同時に生きているページは1つだけ。ページを離れるときに必ず「保存」か「破棄」をしてから捨て、
// 入るときに最新のデータから作り直す。こうすると、あるページで保存した内容（例：新しく登録した音）が
// ほかのページ（例：音の割り当て）に必ず反映され、2つのページが同じデータを別々に書き換える事故が起きない。
// ======================================================
public sealed class AssetHubForm : Form
{
    // 1ページぶんの定義。中身の作り方・変更の有無の調べ方・保存のしかたを、呼び出し側（Form1）が渡す。
    public sealed class Section
    {
        public string Title = "";                       // 左の一覧に出す名前
        public string Hint = "";                        // 名前の下に小さく出す説明
        public string Key = "";                         // ページの名前（AssetHubPages の定数。「使われている場所」から移るときに使う）
        public Func<Control> Create = null!;            // ページの中身を作る（入るたびに呼ぶ）
        public Func<Control, bool> IsDirty = _ => false; // 保存していない変更があるか
        public Func<Control, bool> Save = _ => true;    // 保存する。保存できなかったら false
        // 素材パネルと話す窓口（ページの中身そのものが IAssetHubPage でないときに、取り出し方を渡す）
        public Func<Control, IAssetHubPage?> AsPage = v => v as IAssetHubPage;
    }

    private readonly List<Section> _sections = new();
    private readonly NavRail _rail = new() { Dock = DockStyle.Left };
    private readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack };
    private readonly Label _status = new()
    {
        Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 0, 0),
        BackColor = Color.FromArgb(240, 241, 243), ForeColor = UiTheme.TextMuted,
    };
    private Control? _view;      // いま表示しているページの中身
    private int _current = -1;   // いま表示しているページの番号
    private bool _switching;     // ページを切り替えている最中（一覧の選択イベントの折り返しを無視する）

    // ── 下の素材パネル（どのページでも出ている） ──
    private readonly AssetBrowserPanel _browser;
    private readonly Splitter _browserSplit = new() { Dock = DockStyle.Bottom, Height = 5, BackColor = UiTheme.CardBorder, MinExtra = 260, MinSize = 120 };
    private int _browserHeight;  // 広げているときの高さ（たたんでから広げ直すときに戻す）

    // プロジェクトの素材ファイルの索引（どの絵・音が、どこで使われているか）。保存・取り込みのたびに作り直す。
    public AssetLibrary Library { get; private set; }
    // 全ステージで「どのタイル・どの敵が何個置かれているか」。初めて要るときに作る。
    private StageIndex? _stages;
    private readonly string _assetsPath;
    public StageIndex Stages => _stages ??= StageIndex.Build(_assetsPath);
    // 索引を作り直したとき（ページが「使われている場所」を出し直す合図）
    public event EventHandler? LibraryRescanned;

    // いま表示しているページの番号（閉じたあと、次に開くときに同じページから始めるため）
    public int CurrentIndex => _current;
    // いま表示しているページ（素材パネルと話す窓口）
    public IAssetHubPage? CurrentPage => _current >= 0 && _view != null && !_view.IsDisposed ? _sections[_current].AsPage(_view) : null;

    // どこかのページで保存したとき（Form1 がアセットを読み直す合図）
    public event EventHandler? AnySaved;
    // このウィンドウを開いている間に、1回でも保存したか
    public bool SavedSomething { get; private set; }

    public AssetHubForm(string projectRoot, string assetsPath)
    {
        _assetsPath = assetsPath;
        Text = "アセット管理";
        Font = UiTheme.Base;
        BackColor = UiTheme.PanelBack;
        StartPosition = FormStartPosition.CenterParent;
        // 素材パネルのぶん縦にも広く要るので、画面に収まる範囲で大きめに開く
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        Size = new Size(Math.Min(1600, (int)(wa.Width * 0.95)), Math.Min(1000, (int)(wa.Height * 0.94)));
        MinimumSize = new Size(1080, 680);
        KeyPreview = false;
        _rail.Picked += i => ShowSection(i);

        Library = AssetLibrary.Scan(projectRoot);
        _browser = new AssetBrowserPanel(projectRoot, Library, () => CurrentPage) { Dock = DockStyle.Bottom };
        _browserHeight = UiTheme.S(this, 220);
        _browser.Height = _browserHeight;
        _browser.NavigateRequested += Navigate;
        _browser.LibraryChanged += RescanLibrary;
        _browser.CollapsedChanged += c =>
        {
            if (c) { _browserHeight = Math.Max(_browserHeight, _browser.Height); _browser.Height = _browser.HeaderHeight; }
            else _browser.Height = _browserHeight;
            _browserSplit.Enabled = !c;
        };
        _browserSplit.SplitterMoved += (s, e) => { if (!_browser.Collapsed) _browserHeight = _browser.Height; };

        // 右側（ページ＋素材パネル）。Dock の決まり：Fill を先に、あとから足したものが外側。
        var work = new Panel { Dock = DockStyle.Fill };
        work.Controls.Add(_host);
        work.Controls.Add(_browserSplit);
        work.Controls.Add(_browser);
        Controls.Add(work);
        Controls.Add(_rail);
        Controls.Add(_status);
    }

    // 素材の索引を作り直す（保存・取り込み・ごみ箱のあと）。素材パネルとページに知らせる。
    public void RescanLibrary()
    {
        Library = AssetLibrary.Scan(Path.GetDirectoryName(_assetsPath)!);
        _browser.SetLibrary(Library);
        LibraryRescanned?.Invoke(this, EventArgs.Empty);
    }

    // ステージの数え直し（ステージを書き換えたあと）
    public void InvalidateStages() => _stages = null;

    // 素材パネルで、ある素材を選んで見せる（ページの「素材パネルで表示」から）
    public void RevealAsset(string rel) => _browser.RevealFile(rel);

    // 「使われている場所」から、関係するページへ移り、その物を選ぶ
    public void Navigate(AssetUse u)
    {
        int i = _sections.FindIndex(s => s.Key == u.Page);
        if (i < 0) return;
        ShowSection(i);
        if (_current != i) return; // 保存の確認で「やめる」を選んだ
        // ページの中身ができあがってから選ぶ（埋め込みのページは Show の直後にまだ並べ終わっていない）
        BeginInvoke(() => CurrentPage?.Reveal(u.Key));
    }

    // 素材パネルの「ダブルクリックで：」の文を、ページの状態（選んでいる物）に合わせて出し直す
    public void RefreshBrowserHint() => _browser.UpdateHint();

    // ページを足す（表示する前に、使う順に全部足しておく）。
    public void AddSection(Section s)
    {
        _sections.Add(s);
        _rail.SetItems(_sections.Select(x => (x.Title, x.Hint)).ToList());
    }

    // 下の帯に知らせを出す（保存した時刻など）。
    public void ShowStatus(string text) => _status.Text = text;

    // ページを保存したことを、外（Form1）から知らせてもらう。各ページの「保存」が終わったあとに呼ぶ。
    public void NotifySaved(string what)
    {
        SavedSomething = true;
        _rail.SetDirty(_current, false);
        ShowStatus($"{what}を保存しました（{DateTime.Now:HH:mm:ss}）");
        AnySaved?.Invoke(this, EventArgs.Empty);
        // 保存で「使われている場所」が変わるので、素材の索引を作り直す
        RescanLibrary();
    }

    // いまのページを、最後に保存した状態から作り直す（「変更を捨てる」を選んだとき）。
    public void ReloadCurrent()
    {
        if (_current < 0) return;
        int i = _current;
        DisposeView();
        _current = -1;
        ShowSection(i, skipCheck: true);
        ShowStatus("変更を捨てて、最後に保存した状態に戻しました");
    }

    // 指定したページを表示する。いまのページに保存していない変更があれば、先に確かめる。
    public void ShowSection(int index, bool skipCheck = false)
    {
        if (_switching || index < 0 || index >= _sections.Count) return;
        if (index == _current) { _rail.SetSelected(index); return; }
        if (!skipCheck && !ConfirmLeave()) { _rail.SetSelected(_current); return; }

        _switching = true;
        try
        {
            DisposeView();
            _current = index;
            _rail.SetSelected(index);
            var s = _sections[index];
            Control v;
            try { v = s.Create(); }
            catch (Exception ex)
            {
                // 1つのページの不具合で、ウィンドウ全体が使えなくならないようにする。
                v = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Firebrick, Text = "このページを開けませんでした：\r\n" + ex.Message };
            }
            _view = v;
            v.Dock = DockStyle.Fill;
            _host.Controls.Add(v);
            if (v is Form f) f.Show(); // 枠なしの子ウィンドウ（TopLevel = false）は Show しないと見えない
            Text = $"アセット管理 — {s.Title}";
            _browser.UpdateHint();
        }
        finally { _switching = false; }
    }

    // いまのページを離れてよいか。保存していない変更があれば「保存する／捨てる／やめる」を聞く。
    private bool ConfirmLeave()
    {
        if (_current < 0 || _view == null) return true;
        var s = _sections[_current];
        if (!s.IsDirty(_view)) return true;
        var r = MessageBox.Show($"「{s.Title}」に保存していない変更があります。\n保存しますか？",
            "アセット管理", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return s.Save(_view); // 入力エラーなどで保存できなければ、移らない
        return true; // いいえ＝捨てて移る
    }

    private void DisposeView()
    {
        if (_view == null) return;
        _host.Controls.Remove(_view);
        _view.Dispose();
        _view = null;
    }

    // 保存していない変更の有無を、左の一覧の「●」に映す（ページの中で何か変えたら、すぐ分かるように）。
    private readonly System.Windows.Forms.Timer _dirtyTimer = new() { Interval = 400 };
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _dirtyTimer.Tick += (s, ev) =>
        {
            if (_current >= 0 && _view != null && !_view.IsDisposed)
                _rail.SetDirty(_current, _sections[_current].IsDirty(_view));
        };
        _dirtyTimer.Start();
    }

    // 閉じるときも、保存していない変更があれば確かめる。
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel) return;
        if (!ConfirmLeave()) { e.Cancel = true; return; }
        _dirtyTimer.Stop();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        AudioPreview.Stop();
        DisposeView();
        _dirtyTimer.Dispose();
        base.OnFormClosed(e);
    }

    // ウィンドウ全体のショートカット。
    //   Ctrl+1〜6 … ページを切り替える
    //   Ctrl+B    … 下の素材パネルをたたむ／広げる
    //   Ctrl+S    … いまのページを保存する（ページの側で Ctrl+S を使っていれば、そちらが先に処理する）
    //   Esc       … 閉じる（保存していない変更があれば確かめる）
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if ((keyData & Keys.Modifiers) == Keys.Control)
        {
            int n = (keyData & Keys.KeyCode) - Keys.D1;
            if (n >= 0 && n < _sections.Count && n < 9) { ShowSection(n); return true; }
            if ((keyData & Keys.KeyCode) == Keys.B) { _browser.ToggleCollapse(); return true; }
            if ((keyData & Keys.KeyCode) == Keys.S && _view != null && _current >= 0)
            {
                _sections[_current].Save(_view);
                return true;
            }
        }
        // ただし、敵・ギミック・アイテムのページでパーツ編集などの奥の画面を開いているときは、
        // Esc はその画面の「キャンセル」（1つ前へ戻る）に任せる。
        bool inSubPage = _view is WorkbenchShellForm w && w.Depth > 0;
        if (keyData == Keys.Escape && !inSubPage && !(ActiveControl is ComboBox cb && cb.DroppedDown)) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ── 左の一覧（ページの名前と説明。保存していない変更があるページには「●」） ──
    private sealed class NavRail : Control
    {
        private List<(string title, string hint)> _items = new();
        private readonly HashSet<int> _dirty = new();
        private int _selected = -1, _hover = -1;
        public event Action<int>? Picked;

        public NavRail()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(37, 41, 48);
            Width = UiTheme.S(this, 210);
            TabStop = true;
        }

        public void SetItems(List<(string, string)> items) { _items = items; Invalidate(); }
        public void SetSelected(int i) { _selected = i; Invalidate(); Update(); }
        public void SetDirty(int i, bool dirty)
        {
            if (i < 0) return;
            if (dirty ? _dirty.Add(i) : _dirty.Remove(i)) Invalidate();
        }

        private int ItemH => UiTheme.S(this, 54);
        private int Top0 => UiTheme.S(this, 12);
        private int IndexAt(int y) { int i = (y - Top0) / ItemH; return y >= Top0 && i >= 0 && i < _items.Count ? i : -1; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            using var titleFont = new Font("Meiryo UI", 10f, FontStyle.Bold);
            for (int i = 0; i < _items.Count; i++)
            {
                var r = new Rectangle(0, Top0 + i * ItemH, Width, ItemH);
                if (i == _selected)
                {
                    using var b = new SolidBrush(Color.FromArgb(58, 64, 74)); g.FillRectangle(b, r);
                    using var a = new SolidBrush(UiTheme.Accent); g.FillRectangle(a, 0, r.Y + 6, UiTheme.S(this, 4), r.Height - 12);
                }
                else if (i == _hover)
                {
                    using var b = new SolidBrush(Color.FromArgb(48, 53, 61)); g.FillRectangle(b, r);
                }
                int x = UiTheme.S(this, 16);
                // 番号（Ctrl+番号 で開ける）
                TextRenderer.DrawText(g, (i + 1).ToString(), UiTheme.Small, new Rectangle(x - UiTheme.S(this, 10), r.Y + UiTheme.S(this, 8), UiTheme.S(this, 10), UiTheme.S(this, 18)),
                    Color.FromArgb(120, 128, 140), TextFormatFlags.Left | TextFormatFlags.NoPadding);
                string title = _items[i].title + (_dirty.Contains(i) ? "  ●" : "");
                TextRenderer.DrawText(g, title, titleFont, new Rectangle(x + UiTheme.S(this, 4), r.Y + UiTheme.S(this, 6), Width - x - 8, UiTheme.S(this, 22)),
                    i == _selected ? Color.White : Color.FromArgb(220, 224, 230), TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, _items[i].hint, UiTheme.Small, new Rectangle(x + UiTheme.S(this, 4), r.Y + UiTheme.S(this, 29), Width - x - 8, UiTheme.S(this, 18)),
                    Color.FromArgb(150, 158, 170), TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            // 下に、操作の覚え書き
            TextRenderer.DrawText(g, "Ctrl+1〜" + _items.Count + " で切り替え\nCtrl+S で保存\nCtrl+B で素材パネル", UiTheme.Small,
                new Rectangle(UiTheme.S(this, 14), Height - UiTheme.S(this, 62), Width - 20, UiTheme.S(this, 56)), Color.FromArgb(120, 128, 140), TextFormatFlags.Left | TextFormatFlags.WordBreak);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.Y);
            if (i != _hover) { _hover = i; Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int i = IndexAt(e.Y);
            if (i >= 0 && e.Button == MouseButtons.Left) Picked?.Invoke(i);
        }
        protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Up or Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up && _selected > 0) Picked?.Invoke(_selected - 1);
            else if (e.KeyCode == Keys.Down && _selected < _items.Count - 1) Picked?.Invoke(_selected + 1);
        }
    }
}
