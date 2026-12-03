using System.Drawing;
using System.Windows.Forms;

namespace Lab_Editor;

// ======================================================
// AnimationHubPage - アセット管理ウィンドウの「アニメーション」ページ
//
// 【以前の問題】
//   ・メニュー →「アセットを選ぶ」小窓 → アニメーションエディタ、と2段階で、1体ぶん保存するとエディタごと閉じた。
//     何体も作るときは、そのたびにメニューから選び直す必要があった。
//   ・選べるのが「敵・ギミック・アイテム」だったが、ゲーム本体（DrawPixel.cpp）がアニメーションを読むのは
//     プレイヤーと敵だけで、ギミック・アイテムに作っても何も起きなかった。逆にプレイヤーは選べず、
//     「対象のアセットID」の欄に "player" と手で打たないと作れなかった。
//   ・ゲームは動き（クリップ）を切り替えない（AnimationController の Play を呼ぶ所が無い）ので、
//     名前の順で最初の1つだけが流れる。エディタにはその説明が無く、「歩く」「攻撃」を作っても使われなかった。
// 【いまの作り】
//   左＝プレイヤーと敵の一覧（動きがあるかを添えて表示）、右＝選んだものの編集（AnimationEditorForm を組み込む）。
//   一覧で選び直すだけで次の編集に移れる。保存していない変更があれば、移る前に確かめる。
// ======================================================
public sealed class AnimationHubPage : UserControl, IAssetHubPage
{
    // ゲーム本体がプレイヤーのアニメーションを探すときの名前（DrawPixel.cpp の LoadForAsset("player", ...)）
    public const string PlayerId = "player";

    private readonly string _projectRoot;
    private readonly Func<AssetDefinitions> _assets;      // いまのアセット定義（保存のたびに読み直されるので、毎回たずねる）
    private readonly AssetThumbs _thumbs;
    private readonly Action<AnimationSet> _apply;         // 保存した内容を、アセット定義へ書き込んでファイルへ保存する（Form1 が行う）
    private readonly CardListView _list = new() { Dock = DockStyle.Fill, LayoutMode = CardLayout.Rows };
    private readonly Panel _editorHost = new() { Dock = DockStyle.Fill, BackColor = UiTheme.CardBack };
    private AnimationEditorForm? _editor;
    private string? _curId;
    private bool _reselecting;

    public AnimationHubPage(string projectRoot, Func<AssetDefinitions> assets, AssetThumbs thumbs, Action<AnimationSet> apply)
    {
        _projectRoot = projectRoot;
        _assets = assets;
        _thumbs = thumbs;
        _apply = apply;
        BackColor = UiTheme.PanelBack;

        // 左：一覧の上に、ゲームでの使われ方を短く書いておく（作ってから「動かない」と困らないように）。
        var note = new Label
        {
            Dock = DockStyle.Top, Height = UiTheme.S(this, 56), Padding = new Padding(10, 8, 10, 0),
            ForeColor = UiTheme.TextMuted, Font = UiTheme.Small, BackColor = UiTheme.PanelBack,
            Text = "ゲームで動くのはプレイヤーと敵です。\r\n動きを複数作ったときは、名前の順で最初の1つが流れます。",
        };
        var left = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.PanelBack };
        left.Controls.Add(_list);
        left.Controls.Add(note);
        _list.ItemClicked += (s, item) => Pick(item.Key);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 6, FixedPanel = FixedPanel.Panel1, BackColor = UiTheme.CardBorder };
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(_editorHost);
        // 作った時点では幅が決まっていないので、幅が決まるたびに、狭すぎれば広げ直す
        split.HandleCreated += (s, e) => SplitLayout.Apply(split, 240, 600, 280);
        split.SizeChanged += (s, e) => { if (split.Panel1.Width < 240) SplitLayout.Apply(split, 240, 600, 280); };
        Controls.Add(split);

        RebuildList();
        Pick(PlayerId);
    }

    // 保存していない変更があるか（アセット管理ウィンドウがページを移る前に確かめる）
    public bool HasUnsavedChanges => _editor?.HasUnsavedChanges ?? false;
    // いま開いているものを保存する。入力エラーなどで保存しなかったら false。
    public bool SaveFromHost() => _editor == null || _editor.SaveFromHost();

    // 一覧を作り直す（保存したあと、「動き 2つ」などの数を合わせるため）。
    private void RebuildList()
    {
        var a = _assets();
        var items = new List<CardItem>();
        Image playerIcon = Kit.Thumb(_thumbs.Raw("img/プレイヤー.png"), 40);
        items.Add(new CardItem { Key = PlayerId, Title = "プレイヤー", Subtitle = Summary(a, PlayerId), Group = "プレイヤー", Icon = playerIcon, Accent = UiTheme.KindSpecial });
        foreach (var e in a.Enemies)
            items.Add(new CardItem
            {
                Key = e.id, Title = string.IsNullOrEmpty(e.name) ? e.id : e.name, Subtitle = Summary(a, e.id),
                Group = "敵", Icon = _thumbs.ForEnemy(e, 40), Accent = UiTheme.KindEnemy, Tip = "ID: " + e.id,
            });
        _list.SetItems(items);
        if (_curId != null) _list.SetSelectedKey(_curId, scrollIntoView: false);
    }

    // 一覧の2行目：動きがいくつあり、ゲームではどれが流れるか。
    private static string Summary(AssetDefinitions a, string id)
    {
        var set = a.Animations.FirstOrDefault(x => x.assetId == id);
        var clips = set?.clips ?? new List<AnimationClip>();
        if (clips.Count == 0) return "動きなし（いつもの絵で表示）";
        string first = AnimationEditorForm.GameClipName(clips) ?? "";
        return clips.Count == 1 ? $"動き 1つ「{first}」" : $"動き {clips.Count}つ（流れるのは「{first}」）";
    }

    // 一覧で選んだものを、右で開く。いま開いているものに保存していない変更があれば、先に確かめる。
    private void Pick(string id)
    {
        if (_reselecting || id == _curId) return;
        if (_editor != null && _editor.HasUnsavedChanges)
        {
            var r = MessageBox.Show("いまの動きに保存していない変更があります。\n保存してから移りますか？", "アニメーション",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel || (r == DialogResult.Yes && !_editor.SaveFromHost()))
            {
                // 移るのをやめたので、一覧の選択を元に戻す
                _reselecting = true; _list.SetSelectedKey(_curId); _reselecting = false;
                return;
            }
        }
        Open(id);
    }

    // 指定したもののアニメーションを、右に開く（すでに開いているものは捨てて作り直す）。
    private void Open(string id)
    {
        _curId = id;
        _list.SetSelectedKey(id, scrollIntoView: false);
        if (_editor != null) { _editorHost.Controls.Remove(_editor); _editor.Dispose(); _editor = null; }

        var a = _assets();
        var existing = a.Animations.FirstOrDefault(x => x.assetId == id) ?? new AnimationSet { assetId = id };
        var ed = new AnimationEditorForm(_projectRoot, existing);
        ed.EmbedForHost();
        string name = id == PlayerId ? "プレイヤー" : (a.Enemies.FirstOrDefault(e => e.id == id)?.name is { Length: > 0 } n ? n : id);
        ed.SetHeading($"{name} の動き");
        ed.HostSaved += (s, e) => { _apply(ed.ResultSet); RebuildList(); };
        ed.HostDiscarded += (s, e) => BeginInvoke(() => Open(id)); // 自分のイベントの中で自分を捨てないよう、少し後で作り直す
        _editor = ed;
        _editorHost.Controls.Add(ed);
        ed.Show();
    }

    // ── 素材パネルとの約束（右の編集画面へ取り次ぐ）──
    public string? DescribeUse(AssetFile f) => _editor?.DescribeUse(f);
    public bool UseAsset(AssetFile f) => _editor?.UseAsset(f) ?? false;
    // 「使われている場所」から来たとき：その持ち主（プレイヤー／敵の ID）を選ぶ
    public void Reveal(string key) { if (!string.IsNullOrEmpty(key)) Pick(key); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _editor?.Dispose();
        base.Dispose(disposing);
    }
}
