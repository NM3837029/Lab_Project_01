using System.Drawing.Drawing2D;

namespace Lab_Editor;

// ======================================================
// アセット管理ウィンドウの各ページが、素材パネルと話すための約束
//
// 素材パネルで素材をダブルクリック／ページへドラッグすると、いま表示しているページの UseAsset が呼ばれる。
// ページは「いま選んでいる物」に、その素材を使う（タイルの画像にする、背景の画像にする、音のファイルにする…）。
// DescribeUse は「ダブルクリックすると何が起きるか」を一文で返す（素材パネルの上に出す）。使えないなら null。
// Reveal は、「使われている場所」から移ってきたときに、その物を選んで見せる。
// ======================================================
public interface IAssetHubPage
{
    string? DescribeUse(AssetFile f);
    bool UseAsset(AssetFile f);
    void Reveal(string key);
}

// ======================================================
// AssetDrop - 素材パネル（またはエクスプローラー）からのドラッグを、ページの部品で受け取るための共通処理
//
// 素材パネルからのドラッグは、素材の相対パスを独自の形式（Format）で運ぶ。
// エクスプローラーからのファイルのドラッグは、先に素材フォルダへ取り込んでから同じように渡す。
// ======================================================
public static class AssetDrop
{
    public const string Format = "Lab_Editor.AssetRel";

    // ドラッグされている物を、素材ファイルとして取り出す（取り込みが要るエクスプローラーのファイルは、取り込みはしない）。
    public static string? PeekRel(IDataObject? data)
    {
        if (data == null) return null;
        if (data.GetDataPresent(Format)) return data.GetData(Format) as string;
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) return files[0];
        return null;
    }

    // target に素材を落とせるようにする。
    //   canAccept : その種類の素材を受け取れるか（画像だけ、など）
    //   accept    : 受け取ったときの処理（AssetFile は索引の中の1件）
    //   resolve   : 相対パスから索引の1件を探す処理と、取り込み（ハブが渡す）
    public static void Attach(Control target, Func<AssetFileKind, bool> canAccept, Action<string> acceptRel)
    {
        target.AllowDrop = true;
        target.DragEnter += (s, e) => e.Effect = Ok(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        target.DragOver += (s, e) => e.Effect = Ok(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        target.DragDrop += (s, e) =>
        {
            if (e.Data == null || !Ok(e.Data)) return;
            if (e.Data.GetDataPresent(Format)) { acceptRel((string)e.Data.GetData(Format)!); return; }
            // エクスプローラーから：素材フォルダへ取り込んでから渡す
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                foreach (var f in files.Where(x => canAccept(AssetLibrary.KindOf(x))).Take(1))
                {
                    try { acceptRel(AssetLibrary.Import(AppPaths.ProjectRoot, f)); }
                    catch (Exception ex) { MessageBox.Show("取り込めませんでした：\n" + ex.Message, "素材の取り込み", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                }
        };
        bool Ok(IDataObject? d) => PeekRel(d) is string p && canAccept(AssetLibrary.KindOf(p));
    }
}

// ======================================================
// AssetBrowserPanel - アセット管理ウィンドウの下に、どのページでも出ている「素材」パネル
//
// 【以前の問題】（docs/asset_hub_redesign.md の F1・F2）
// 素材ファイル（画像・効果音・BGM）を見る場所が無く、ページごとにファイルダイアログで選んでいた。
// どれが使われていないか、同じ中身が重複していないか、ファイルが見つからない参照はどこか、も分からなかった。
// 【この作り】（Unity の Project ウィンドウ・Godot の FileSystem にあたる）
//   ┌ 素材 ▾  [探す______] [種類] [並び] [□使っていないものだけ] [□同じ中身] [▦/≣]  [取り込む…]   ダブルクリックで：○○ ┐
//   │ フォルダ │ 素材の並び（サムネイル／一覧）                                          │ 選んだ素材の見本・情報・使われている場所 │
// ・素材をページへドラッグ、またはダブルクリック（Enter）で、いまのページで使う
// ・音はスペースキーで試聴／停止
// ・外部ファイルの取り込みは、ここ1か所（ボタン、またはエクスプローラーからこのパネルへドラッグ）
// ======================================================
public sealed class AssetBrowserPanel : UserControl
{
    private readonly string _projectRoot;
    private AssetLibrary _lib;
    // ページに素材を使ってもらう窓口（ハブが渡す。いまのページが受け取れなければ null を返す）
    private readonly Func<IAssetHubPage?> _page;
    // 「使われている場所」をクリックしたとき、関係するページへ移る（ハブが行う）
    public event Action<AssetUse>? NavigateRequested;
    // 取り込み・ごみ箱で中身が変わったとき（ハブが索引を作り直して、ページにも知らせる）
    public event Action? LibraryChanged;
    // たたむ／広げるの切り替え（ハブが高さを変える）
    public event Action<bool>? CollapsedChanged;

    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, HideSelection = false, FullRowSelect = true, ShowLines = false, Font = UiTheme.Base };
    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, MultiSelect = true, HideSelection = false, FullRowSelect = true,
        View = View.LargeIcon, Font = UiTheme.Small,
    };
    private readonly ImageList _largeIcons = new() { ImageSize = new Size(64, 64), ColorDepth = ColorDepth.Depth32Bit };
    private readonly ImageList _smallIcons = new() { ImageSize = new Size(20, 20), ColorDepth = ColorDepth.Depth32Bit };
    private readonly TextBox _search = new() { Width = 170, PlaceholderText = "名前で探す", BorderStyle = BorderStyle.FixedSingle };
    private readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 84 };
    private readonly ComboBox _sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 118 };
    private readonly CheckBox _onlyUnused = MakeToggle("使っていないもの", "どこからも使われていない素材だけを出します（消してよいかの目安）");
    private readonly CheckBox _onlyDup = MakeToggle("同じ中身", "中身がまったく同じファイルが、ほかにもある素材だけを出します");
    private readonly CheckBox _detailsView = MakeToggle("一覧で表示", "サムネイル表示と、名前・大きさ・使われている数の一覧表示を切り替えます");
    private readonly Label _useHint = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = UiTheme.TextMuted, Font = UiTheme.Small, AutoEllipsis = true };
    private readonly Button _collapse;
    private readonly Panel _body = new() { Dock = DockStyle.Fill };

    // 右の情報欄
    private readonly ImageViewport _imgView = new() { Dock = DockStyle.Top, Height = 120, Placeholder = "" };
    private readonly WaveformView _wave = new() { Dock = DockStyle.Top, Height = 64, Visible = false, Compact = true };
    private readonly Label _infoName = new() { Dock = DockStyle.Top, Height = 22, Font = UiTheme.Bold, AutoEllipsis = true, Padding = new Padding(2, 4, 0, 0) };
    private readonly Label _infoMeta = new() { Dock = DockStyle.Top, Height = 18, Font = UiTheme.Small, ForeColor = UiTheme.TextMuted, Padding = new Padding(2, 0, 0, 0) };
    private readonly FlowLayoutPanel _infoUses = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(0, 4, 0, 0) };
    private readonly FlowLayoutPanel _infoActs = new() { Dock = DockStyle.Bottom, Height = 34, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
    private Button _btnUse = null!;

    private string _folder = "";        // 左で選んでいるフォルダ（空＝すべて）
    private bool _collapsed;
    public bool Collapsed => _collapsed;
    // たたんだときの高さ（見出しの帯だけ）
    public int HeaderHeight => UiTheme.S(this, 34);

    public AssetLibrary Library => _lib;

    public AssetBrowserPanel(string projectRoot, AssetLibrary lib, Func<IAssetHubPage?> page)
    {
        _projectRoot = projectRoot;
        _lib = lib;
        _page = page;
        Font = UiTheme.Base;
        BackColor = UiTheme.CardBack;

        // ── 見出しの帯 ──
        var head = new Panel { Dock = DockStyle.Top, Height = HeaderHeight, BackColor = UiTheme.PanelBack, Padding = new Padding(6, 4, 10, 4) };
        var headLine = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = UiTheme.CardBorder };
        _collapse = Kit.Btn("▾ 素材", ToggleCollapse);
        _collapse.Font = UiTheme.Bold; _collapse.FlatAppearance.BorderSize = 0; _collapse.BackColor = UiTheme.PanelBack;
        var tip = new ToolTip();
        tip.SetToolTip(_collapse, "素材パネルをたたむ／広げる（Ctrl+B）");
        var tools = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = UiTheme.PanelBack };
        _search.Margin = new Padding(8, 2, 6, 0);
        _kind.Items.AddRange(new object[] { "すべて", "画像", "音" }); _kind.SelectedIndex = 0; _kind.Margin = new Padding(0, 1, 6, 0);
        _sort.Items.AddRange(new object[] { "名前の順", "新しい順", "大きい順", "使われている数" }); _sort.SelectedIndex = 0; _sort.Margin = new Padding(0, 1, 6, 0);
        tip.SetToolTip(_kind, "画像だけ・音だけに絞る");
        tip.SetToolTip(_sort, "並び替え");
        var btnImport = Kit.Btn("取り込む…", ImportDialog);
        btnImport.Margin = new Padding(8, 0, 0, 0);
        tip.SetToolTip(btnImport, "外部の画像・音のファイルを、プロジェクトの素材フォルダへコピーします。\nエクスプローラーからこのパネルへドラッグしても取り込めます");
        tools.Controls.AddRange(new Control[] { _collapse, _search, _kind, _sort, _onlyUnused, _onlyDup, _detailsView, btnImport });
        foreach (var c in new Control[] { _onlyUnused, _onlyDup, _detailsView }) tip.SetToolTip(c, (string)c.Tag!);
        head.Controls.Add(_useHint);
        head.Controls.Add(tools);
        head.DoubleClick += (s, e) => ToggleCollapse();

        // ── 本体：フォルダ｜並び｜情報 ──
        var left = new Panel { Dock = DockStyle.Left, Width = UiTheme.S(this, 150), BackColor = UiTheme.PanelBack, Padding = new Padding(0, 4, 0, 0) };
        _tree.BackColor = UiTheme.PanelBack;
        left.Controls.Add(_tree);
        var leftLine = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = UiTheme.CardBorder };

        var right = new Panel { Dock = DockStyle.Right, Width = UiTheme.S(this, 270), Padding = new Padding(8, 6, 8, 4), BackColor = UiTheme.CardBack };
        var rightLine = new Panel { Dock = DockStyle.Right, Width = 1, BackColor = UiTheme.CardBorder };
        _btnUse = Kit.Btn("このページで使う", UseSelected, primary: true);
        var btnShow = Kit.Btn("場所を開く", () => { if (Selected is AssetFile f) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{f.Full}\""); });
        var btnTrash = Kit.Btn("ごみ箱へ", TrashSelected, danger: true);
        tip.SetToolTip(btnShow, "エクスプローラーでこのファイルを表示します");
        tip.SetToolTip(btnTrash, "どこからも使われていない素材を、ごみ箱へ移します（Delete）。使われている素材は消せません");
        _infoActs.Controls.AddRange(new Control[] { _btnUse, btnShow, btnTrash });
        // Dock の決まり：Fill を先に、あとから足したものが外側。上に積むものは、下に来るものから先に足す。
        right.Controls.Add(_infoUses);
        right.Controls.Add(_infoActs);
        right.Controls.Add(_infoMeta);
        right.Controls.Add(_infoName);
        right.Controls.Add(_wave);
        right.Controls.Add(_imgView);

        _list.LargeImageList = _largeIcons;
        _list.SmallImageList = _smallIcons;
        _list.Columns.Add("名前", 220);
        _list.Columns.Add("大きさ", 80);
        _list.Columns.Add("フォルダ", 90);
        _list.Columns.Add("使われている", 90, HorizontalAlignment.Right);
        _list.Columns.Add("更新日", 110);

        _body.Controls.Add(_list);
        _body.Controls.Add(rightLine);
        _body.Controls.Add(right);
        _body.Controls.Add(leftLine);
        _body.Controls.Add(left);

        Controls.Add(_body);
        Controls.Add(head);
        Controls.Add(headLine);

        // ── 動き ──
        _search.TextChanged += (s, e) => RefreshList();
        _kind.SelectedIndexChanged += (s, e) => RefreshList();
        _sort.SelectedIndexChanged += (s, e) => RefreshList();
        _onlyUnused.CheckedChanged += (s, e) => RefreshList();
        _onlyDup.CheckedChanged += (s, e) => RefreshList();
        _detailsView.CheckedChanged += (s, e) => { _list.View = _detailsView.Checked ? View.Details : View.LargeIcon; };
        _tree.AfterSelect += (s, e) => { _folder = e.Node?.Tag as string ?? ""; RefreshList(); };
        _list.SelectedIndexChanged += (s, e) => ShowInfo();
        _list.ItemActivate += (s, e) => UseSelected();
        _list.ItemDrag += (s, e) =>
        {
            if (Selected is not AssetFile f) return;
            var data = new DataObject();
            data.SetData(AssetDrop.Format, f.Rel);
            _list.DoDragDrop(data, DragDropEffects.Copy);
        };
        _list.KeyDown += ListKeyDown;
        _list.ColumnClick += (s, e) => { _sort.SelectedIndex = e.Column switch { 3 => 3, 4 => 1, 1 => 2, _ => 0 }; };
        // エクスプローラーからのドラッグ＝取り込み
        _list.AllowDrop = true;
        _list.DragEnter += (s, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _list.DragDrop += (s, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) ImportFiles(files); };
        AudioPreview.StateChanged += OnAudioState;

        BuildTree();
        RefreshList();
    }

    // 試聴の状態が変わったら、見出しの「Space：試聴／止める」を合わせる
    private void OnAudioState() { if (!IsDisposed && IsHandleCreated) BeginInvoke(UpdateHint); }

    private static CheckBox MakeToggle(string text, string tip)
    {
        // 押すと沈むボタン型のスイッチ（ツールバーの絞り込みボタン）
        var c = new CheckBox
        {
            Text = text, Appearance = Appearance.Button, AutoSize = true, FlatStyle = FlatStyle.Flat, Tag = tip,
            Margin = new Padding(0, 0, 4, 0), Padding = new Padding(4, 1, 4, 1), Font = UiTheme.Small, BackColor = UiTheme.CardBack,
        };
        c.FlatAppearance.BorderColor = UiTheme.CardBorder;
        c.FlatAppearance.CheckedBackColor = UiTheme.CardSelectedBack;
        return c;
    }

    // ── たたむ／広げる ──
    public void ToggleCollapse() => SetCollapsed(!_collapsed);
    public void SetCollapsed(bool c)
    {
        _collapsed = c;
        _collapse.Text = c ? "▸ 素材" : "▾ 素材";
        _body.Visible = !c;
        CollapsedChanged?.Invoke(c);
    }

    // ── 索引の差し替え（保存・取り込みのあと、ハブが作り直したものを渡す）──
    public void SetLibrary(AssetLibrary lib)
    {
        string? keep = Selected?.Rel;
        _lib = lib;
        BuildTree();
        RefreshList(keep);
    }

    private void BuildTree()
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        var all = new TreeNode($"すべて（{_lib.Files.Count}）") { Tag = "" };
        _tree.Nodes.Add(all);
        var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in _lib.Folders)
        {
            int n = _lib.Files.Count(f => f.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase) || f.Folder.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));
            var node = new TreeNode($"{Path.GetFileName(folder)}（{n}）") { Tag = folder };
            string? parent = folder.Contains('/') ? folder[..folder.LastIndexOf('/')] : null;
            if (parent != null && nodes.TryGetValue(parent, out var p)) p.Nodes.Add(node); else _tree.Nodes.Add(node);
            nodes[folder] = node;
        }
        TreeNode? sel = _folder.Length == 0 ? all : nodes.GetValueOrDefault(_folder);
        _tree.SelectedNode = sel ?? all;
        _tree.EndUpdate();
    }

    // 絞り込み・並び替えをして、並びを作り直す。keepRel を渡すと、その素材を選んだままにする。
    public void RefreshList(string? keepRel = null)
    {
        keepRel ??= Selected?.Rel;
        string q = _search.Text.Trim();
        IEnumerable<AssetFile> files = _lib.Files;
        if (_folder.Length > 0) files = files.Where(f => f.Folder.Equals(_folder, StringComparison.OrdinalIgnoreCase) || f.Folder.StartsWith(_folder + "/", StringComparison.OrdinalIgnoreCase));
        if (_kind.SelectedIndex == 1) files = files.Where(f => f.Kind == AssetFileKind.Image);
        if (_kind.SelectedIndex == 2) files = files.Where(f => f.Kind == AssetFileKind.Sound);
        if (q.Length > 0) files = files.Where(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (_onlyUnused.Checked) files = files.Where(f => f.Uses.Count == 0);
        if (_onlyDup.Checked) files = files.Where(f => f.DupKey != null);
        files = _sort.SelectedIndex switch
        {
            1 => files.OrderByDescending(f => f.Modified),
            2 => files.OrderByDescending(f => f.Bytes),
            3 => files.OrderByDescending(f => f.Uses.Count).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
            _ => _onlyDup.Checked ? files.OrderBy(f => f.DupKey).ThenBy(f => f.Name) : files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase),
        };

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var f in files)
        {
            string key = IconKey(f);
            var it = new ListViewItem(f.Name, key) { Tag = f, ToolTipText = f.Rel };
            it.SubItems.Add(f.MetricText);
            it.SubItems.Add(f.Folder);
            it.SubItems.Add(f.Uses.Count == 0 ? "なし" : f.Uses.Count.ToString());
            it.SubItems.Add(f.Modified.ToString("yyyy/MM/dd HH:mm"));
            // 使われていない素材は文字を薄く、同じ中身があるものは注意の色にして、一目で分かるようにする
            if (f.Uses.Count == 0) it.ForeColor = UiTheme.TextMuted;
            if (f.DupKey != null) it.BackColor = UiTheme.NoticeBack;
            _list.Items.Add(it);
            if (keepRel != null && f.Rel.Equals(keepRel, StringComparison.OrdinalIgnoreCase)) { it.Selected = true; it.Focused = true; }
        }
        _list.EndUpdate();
        _list.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.EnsureVisible();
        ShowInfo();
    }

    // ── サムネイル ──
    // 画像は縮小した絵、音は小さな波形（音の波形は読むのに時間がかかるので、あとから描く）。
    private string IconKey(AssetFile f)
    {
        string key = f.Rel + "|" + f.Modified.Ticks;
        if (_largeIcons.Images.ContainsKey(key)) return key;
        Bitmap big, small;
        if (f.Kind == AssetFileKind.Image)
        {
            using var src = Kit.LoadBitmap(f.Full);
            big = Checker(Kit.Thumb(src, 64), 64);
            small = Kit.Thumb(src, 20);
        }
        else
        {
            big = SoundIcon(f, null, 64);
            small = SoundIcon(f, null, 20);
            // 波形はあとから（ウィンドウが固まらないよう、別のスレッドで読む）
            // 読み終わったら、画面の部品を作ったスレッド（UI スレッド）へ戻して差し替える。
            // パネルがまだ画面に出ていない（窓の番号が無い）うちに読み終わることがあるので、
            // 部品の BeginInvoke ではなく、スレッドの「同期の窓口」（SynchronizationContext）を使う。
            var full = f.Full;
            var ui = SynchronizationContext.Current;
            Task.Run(() => AudioPreview.Peaks(full, 64)).ContinueWith(t =>
            {
                if (t.Result == null || ui == null) return;
                ui.Post(_ =>
                {
                    if (IsDisposed || !_largeIcons.Images.ContainsKey(key)) return;
                    int i = _largeIcons.Images.IndexOfKey(key);
                    _largeIcons.Images[i] = SoundIcon(f, t.Result, 64);
                    _smallIcons.Images[i] = SoundIcon(f, t.Result, 20);
                    _list.Invalidate();
                }, null);
            });
        }
        _largeIcons.Images.Add(key, big);
        _smallIcons.Images.Add(key, small);
        return key;
    }

    // サムネイルの下に市松模様を敷く（透明な部分が分かるように）
    private static Bitmap Checker(Bitmap thumb, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        using var a = new SolidBrush(Color.FromArgb(236, 238, 241));
        using var b = new SolidBrush(Color.White);
        for (int y = 0; y < size; y += 8) for (int x = 0; x < size; x += 8) g.FillRectangle(((x + y) / 8 % 2 == 0) ? a : b, x, y, 8, 8);
        g.DrawImage(thumb, 0, 0);
        thumb.Dispose();
        return bmp;
    }

    // 音のアイコン：フォルダで色を変えた地に、波形（読めていれば）
    private static Bitmap SoundIcon(AssetFile f, float[]? peaks, int size)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color tint = f.Folder.StartsWith("sound", StringComparison.OrdinalIgnoreCase) ? UiTheme.KindTrigger : UiTheme.KindGimmick;
        using (var bg = new SolidBrush(Color.FromArgb(24, tint))) g.FillRectangle(bg, 1, 1, size - 2, size - 2);
        using var pen = new Pen(tint);
        float mid = size / 2f;
        if (peaks != null)
        {
            int n = peaks.Length / 2;
            // 小さな音のファイルでも形が分かるよう、いちばん大きな所を枠いっぱいにする
            float max = peaks.Length == 0 ? 1 : Math.Max(0.0001f, peaks.Max(Math.Abs));
            for (int x = 3; x < size - 3; x++)
            {
                int i = (x - 3) * n / (size - 6);
                g.DrawLine(pen, x, mid - peaks[i * 2 + 1] / max * (mid - 4), x, mid - peaks[i * 2] / max * (mid - 4) + 1);
            }
        }
        else g.DrawLine(pen, 3, mid, size - 3, mid);
        return bmp;
    }

    // ── 右の情報欄 ──
    private AssetFile? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as AssetFile : null;
    private List<AssetFile> SelectedAll => _list.SelectedItems.Cast<ListViewItem>().Select(i => (AssetFile)i.Tag!).ToList();

    private void ShowInfo()
    {
        var f = Selected;
        _infoUses.SuspendLayout();
        foreach (Control c in _infoUses.Controls.Cast<Control>().ToList()) { _infoUses.Controls.Remove(c); c.Dispose(); }
        var oldImg = _imgView.Image;
        _imgView.Image = null; oldImg?.Dispose();
        if (f == null)
        {
            int sel = _list.SelectedItems.Count;
            _infoName.Text = sel > 1 ? $"{sel} 個を選んでいます" : "素材を選ぶと、ここに詳しく出ます";
            _infoMeta.Text = sel > 1 ? "Delete で、使っていないものをまとめてごみ箱へ" : "";
            _imgView.Visible = false; _wave.Visible = false; _wave.File = null;
            _infoUses.ResumeLayout();
            UpdateHint();
            return;
        }
        _infoName.Text = f.Name;
        _infoMeta.Text = $"{f.MetricText}　{f.Bytes / 1024.0:0.#} KB　{f.Folder}";
        bool img = f.Kind == AssetFileKind.Image;
        _imgView.Visible = img;
        _wave.Visible = !img;
        if (img) _imgView.Image = Kit.LoadBitmap(f.Full);
        else _wave.File = f.Full;

        AddUseLine(f.Uses.Count == 0 ? "どこからも使われていません" : $"使われている場所（{f.Uses.Count}）", bold: true);
        foreach (var u in f.Uses.Take(30))
        {
            if (u.Page.Length > 0)
            {
                var link = new LinkLabel { Text = u.Text, AutoSize = true, Font = UiTheme.Small, Margin = new Padding(6, 1, 0, 1), LinkColor = UiTheme.Accent };
                var use = u;
                link.LinkClicked += (s, e) => NavigateRequested?.Invoke(use);
                _infoUses.Controls.Add(link);
            }
            else AddUseLine(u.Text);
        }
        if (f.Uses.Count > 30) AddUseLine($"…ほか {f.Uses.Count - 30} 件");
        var dups = _lib.DuplicatesOf(f).ToList();
        if (dups.Count > 0)
        {
            AddUseLine("同じ中身のファイル", bold: true, warn: true);
            foreach (var d in dups) AddUseLine(d.Rel, warn: true);
        }
        _infoUses.ResumeLayout();
        UpdateHint();
    }

    private void AddUseLine(string text, bool bold = false, bool warn = false) =>
        _infoUses.Controls.Add(new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(UiTheme.S(this, 250), 0), Font = bold ? UiTheme.Bold : UiTheme.Small,
            ForeColor = warn ? UiTheme.NoticeFore : bold ? UiTheme.TextMain : UiTheme.TextMuted, Margin = new Padding(bold ? 0 : 6, bold ? 4 : 1, 0, 1),
        });

    // 見出しの右に「ダブルクリックで：○○」を出し、「このページで使う」ボタンを押せるかを合わせる。
    public void UpdateHint()
    {
        var f = Selected;
        string? what = f == null ? null : _page()?.DescribeUse(f);
        string play = f?.Kind == AssetFileKind.Sound ? (AudioPreview.IsPlaying(f.Full) ? "Space：止める　" : "Space：試聴　") : "";
        _useHint.Text = f == null ? "素材をページへドラッグするか、ダブルクリックで使えます"
            : play + (what != null ? $"ダブルクリック・ドラッグで：{what}" : "このページでは使えない素材です");
        _btnUse.Enabled = what != null;
    }

    // ── 操作 ──
    private void UseSelected()
    {
        if (Selected is not AssetFile f) return;
        var page = _page();
        if (page == null || page.DescribeUse(f) == null)
        {
            // 使えない素材でも、音ならダブルクリックで試聴できるようにする（何も起きないより自然）
            if (f.Kind == AssetFileKind.Sound) TogglePlay(f);
            return;
        }
        page.UseAsset(f);
    }

    private static void TogglePlay(AssetFile f)
    {
        if (AudioPreview.IsPlaying(f.Full)) AudioPreview.Stop();
        else if (!AudioPreview.Play(f.Full))
            MessageBox.Show("試聴できるのは WAV ファイルだけです。", "試聴", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && Selected is AssetFile f && f.Kind == AssetFileKind.Sound) { TogglePlay(f); e.Handled = e.SuppressKeyPress = true; }
        else if (e.KeyCode == Keys.Delete) { TrashSelected(); e.Handled = true; }
        else if (e.KeyCode == Keys.A && e.Control) { foreach (ListViewItem it in _list.Items) it.Selected = true; e.Handled = true; }
    }

    private void ImportDialog()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "素材を取り込む", Multiselect = true,
            Filter = "画像と音|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.wav;*.ogg;*.mp3|画像|*.png;*.jpg;*.jpeg;*.bmp;*.gif|音|*.wav;*.ogg;*.mp3",
        };
        if (ofd.ShowDialog(this) == DialogResult.OK) ImportFiles(ofd.FileNames);
    }

    // 取り込み先：左で選んでいるフォルダがその種類に合えばそこ、合わなければ画像は img・音は se。
    private void ImportFiles(string[] files)
    {
        string? last = null;
        var errors = new List<string>();
        foreach (var path in files)
        {
            var kind = AssetLibrary.KindOf(path);
            if (kind == AssetFileKind.Other) { errors.Add($"{Path.GetFileName(path)}：画像・音のファイルではありません"); continue; }
            string? dest = null;
            if (_folder.Length > 0)
            {
                bool imgFolder = _folder.StartsWith("img", StringComparison.OrdinalIgnoreCase);
                if ((kind == AssetFileKind.Image) == imgFolder) dest = _folder;
            }
            try { last = AssetLibrary.Import(_projectRoot, path, dest); }
            catch (Exception ex) { errors.Add($"{Path.GetFileName(path)}：{ex.Message}"); }
        }
        LibraryChanged?.Invoke();
        if (last != null) { _search.Text = ""; RefreshList(last); }
        if (errors.Count > 0) MessageBox.Show("取り込めなかったファイルがあります：\n\n" + string.Join("\n", errors), "素材の取り込み", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // 選んだ素材をごみ箱へ。使われている素材は消さない（ステージの絵が消える事故を防ぐ）。
    private void TrashSelected()
    {
        var sel = SelectedAll;
        if (sel.Count == 0) return;
        var used = sel.Where(f => f.Uses.Count > 0).ToList();
        var free = sel.Except(used).ToList();
        if (free.Count == 0)
        {
            MessageBox.Show("選んだ素材はどれも使われているので、ごみ箱へ移せません。\n使っている場所を先に別の素材へ替えてください。", "ごみ箱へ", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string msg = $"{free.Count} 個の素材をごみ箱へ移しますか？\n\n" + string.Join("\n", free.Take(12).Select(f => "・" + f.Rel)) + (free.Count > 12 ? $"\n…ほか {free.Count - 12} 個" : "")
            + (used.Count > 0 ? $"\n\n（使われている {used.Count} 個は移しません）" : "") + "\n\nごみ箱から元に戻せます。";
        if (MessageBox.Show(msg, "ごみ箱へ", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        AudioPreview.Stop();
        foreach (var f in free)
        {
            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f.Full, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); }
            catch (Exception ex) { MessageBox.Show($"{f.Name} を移せませんでした：{ex.Message}", "ごみ箱へ", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
        LibraryChanged?.Invoke();
    }

    // 外から、ある素材を選んで見せる（ページの「素材パネルで表示」から）
    public void RevealFile(string rel)
    {
        if (_collapsed) SetCollapsed(false);
        _search.Text = ""; _onlyUnused.Checked = false; _onlyDup.Checked = false; _kind.SelectedIndex = 0;
        _folder = ""; BuildTree();
        RefreshList(AssetLibrary.Normalize(rel));
        _list.Focus();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            AudioPreview.StateChanged -= OnAudioState;
            _imgView.Image?.Dispose();
            _largeIcons.Dispose(); _smallIcons.Dispose();
        }
        base.Dispose(disposing);
    }
}
