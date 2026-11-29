namespace Lab_Editor;

// Form1のUIレイアウトを定義するpartialクラス（Windows Forms デザイナ形式の宣言部分）。
// 本ファイルはVisual Studioのデザイナで自動生成される想定のファイルだが、実際には手書きで
// コントロール生成・イベント購読・レイアウト設定をすべて記述している（絶対座標配置＋Dock/SplitContainer混在）。
partial class Form1
{
    // WinFormsのコンポーネントをまとめて管理するコンテナ（Disposeで一括破棄するために使う）。
    private System.ComponentModel.IContainer components = null;
    // フォーム破棄時、componentsに登録された全コンポーネント（Timerなど）をまとめて解放する。
    protected override void Dispose(bool disposing) { if (disposing && components != null) components.Dispose(); base.Dispose(disposing); }

    // ===== メニュー・ツールバー =====
    private System.Windows.Forms.MenuStrip menuStrip1 = null!;  // 画面上部のメニューバー（ファイル/編集/アセット管理/プレイ/ヘルプ）
    private System.Windows.Forms.ToolStrip toolStrip1 = null!;  // メニュー直下のツールバー（レイヤー切替・ツール切替・プレイボタン）

    // ===== コントロール宣言 =====
    private MapCanvas mapCanvas = null!;                        // マップを描画・編集するメインキャンバス
    private System.Windows.Forms.HScrollBar hScrollMap = null!;  // マップキャンバスの水平スクロールバー
    private System.Windows.Forms.VScrollBar vScrollMap = null!;  // マップキャンバスの垂直スクロールバー

    // Feature: UI改善（構造改修フェーズ2）— 絶対座標配置だと最大化/リサイズ時に
    // レイアウトが崩れる（PropertyGridがtabRightの裏に隠れる等）ため、
    // SplitContainer/TableLayoutPanelによるDockベースの構成に置き換える。
    // 外側: 左パネル | それ以外。中: 中央キャンバス | 右パネル。右: タイル/配置タブ | プロパティグリッド。
    private System.Windows.Forms.SplitContainer splitOuter = null!;          // 最も外側の分割：左パネル | それ以外全体
    private System.Windows.Forms.SplitContainer splitCenterRight = null!;    // 中央分割：キャンバスエリア | 右パネル
    private System.Windows.Forms.SplitContainer splitRightVertical = null!;  // 右パネル内の分割：タブ群 | プロパティグリッド
    private System.Windows.Forms.TableLayoutPanel tlpCanvas = null!;         // キャンバス＋スクロールバーを2x2で配置するテーブル
    private System.Windows.Forms.Panel pnlInfoBar = null!;                   // キャンバス上部の情報バー（ステージ名・レイヤー情報）
    private System.Windows.Forms.Panel pnlStatusBar = null!;                 // 画面最下部の全幅ステータスバー

    // 左パネル (TabControlで整理)
    private System.Windows.Forms.TabControl tabLeft = null!;    // 左側のタブコントロール本体
    private System.Windows.Forms.TabPage tabStages = null!;     // 「ステージ」タブ（ステージ一覧・作成・削除）
    private System.Windows.Forms.TabPage tabMapProps = null!;   // 「マップ設定」タブ（サイズ・プレイヤー設定・編集コスト設定）

    private System.Windows.Forms.ListBox lstStages = null!;                         // ステージ一覧リスト
    private System.Windows.Forms.TextBox txtNewStage = null!;                       // 新規ステージ名の入力欄
    private System.Windows.Forms.Button btnCreateStage = null!, btnDeleteStage = null!;  // ステージの新規作成／削除ボタン
    private System.Windows.Forms.Button btnRenameStage = null!;                     // 選んでいるステージの名前（ファイル名）を変えるボタン
    private System.Windows.Forms.Button btnImportCsv = null!;                       // CSVからステージをインポートするボタン

    private System.Windows.Forms.NumericUpDown numStartX = null!, numStartY = null!;  // プレイヤー開始座標のX/Y入力欄
    private System.Windows.Forms.CheckBox chkDoubleJump = null!, chkDash = null!, chkFireball = null!, chkFly = null!;  // プレイヤーの初期アクション許可設定（2段ジャンプ/ダッシュ/火の玉/飛行）
    private System.Windows.Forms.NumericUpDown numJumpPower = null!, numSpeed = null!;  // ジャンプ力・移動速度の数値入力欄
    private System.Windows.Forms.NumericUpDown numMapW = null!, numMapH = null!;        // マップの幅・高さ（タイル数）入力欄

    // 編集ツール許可設定・編集コスト経済設定
    private System.Windows.Forms.CheckBox chkEditRewind = null!, chkEditPause = null!, chkEditFastForward = null!, chkEditScreenFx = null!, chkEditObjectEdit = null!, chkEditCut = null!;
    // 「個別オブジェクト編集」の中で使える操作を、1つずつ許可／禁止するチェックボックス（並びは ObjectEditOps と同じ）。
    // 移動・大きさ・回転・反転・一時停止・巻き戻し・速さ・レイヤー・見た目・リセットの10個。
    private System.Windows.Forms.CheckBox[] chkObjOps = null!;  // 各編集ツール（巻き戻し/一時停止/早送り/画面エフェクト/個別オブジェクト編集）をゲーム中に使用可能にするかの許可チェックボックス群
    private System.Windows.Forms.NumericUpDown numEditMaxCost = null!, numEditRegen = null!, numEditDrainRewind = null!, numEditDrainPause = null!, numEditDrainFF = null!, numEditDrainScreenFx = null!;  // 編集コストゲージの最大値・自然回復量・各ツール使用時の消費量（秒あたり）
    private System.Windows.Forms.NumericUpDown numEditFlatColorCycle = null!, numEditFlatMenuToggle = null!, numEditFlatSpeedChange = null!, numEditFlatDirectionFlip = null!, numEditFlatResetAll = null!, numEditFlatCutCreate = null!, numEditCutPerTile = null!;  // 単発アクション（色フィルタ切替・メニュートグル等）ごとの固定消費コスト
    private System.Windows.Forms.Button btnResize = null!;  // マップサイズ変更を確定するボタン

    // ツールバー用ボタン等
    private System.Windows.Forms.ToolStripButton tsbLayer1 = null!;  // レイヤー1（遠景＝装飾後景）切替ボタン
    private System.Windows.Forms.ToolStripButton tsbLayer2 = null!;  // レイヤー2（メインタイル）切替ボタン
    private System.Windows.Forms.ToolStripButton tsbLayer3 = null!;  // レイヤー3（近景＝装飾前景）切替ボタン
    private System.Windows.Forms.ToolStripButton tsbLayer4 = null!; // イベントモード（敵/ギミック/アイテム/トリガー等）切替ボタン
    private System.Windows.Forms.ToolStripSeparator toolStripSeparator1 = null!;  // レイヤー切替ボタン群とツール切替ボタン群の間の区切り線
    private System.Windows.Forms.ToolStripButton tsbPen = null!;     // ペン（配置）ツール切替ボタン
    private System.Windows.Forms.ToolStripButton tsbEraser = null!;  // 消しゴムツール切替ボタン
    private System.Windows.Forms.ToolStripButton tsbSelect = null!;  // 選択ツール切替ボタン
    private System.Windows.Forms.ToolStripButton tsbFill = null!;    // フィル（バケツ塗り）ツール切替ボタン
    private System.Windows.Forms.ToolStripButton tsbFillSel = null!; // 「選択範囲を塗りつぶす」実行ボタン（切り替えではなく、押すと1回実行）
    private System.Windows.Forms.ToolStripSeparator toolStripSeparator2 = null!;  // ツール切替ボタン群とプレイ系ボタンの間の区切り線
    private System.Windows.Forms.ToolStripButton tsbPlay = null!;          // 通常テストプレイ開始ボタン
    private System.Windows.Forms.ToolStripButton tsbTestPlayHere = null!;  // 「ここから」テストプレイ開始ボタン（クリック位置指定モード）

    private System.Windows.Forms.Label lblCurrentStage = null!, lblStatus = null!, lblLayerInfo = null!;
    // ステータスバー右側の小さな表示：マウスの下の位置（列・行・座標）と拡大率／ゲーム本体が見つかったか。
    private System.Windows.Forms.Label lblCursor = null!, lblGameExe = null!;  // 編集中ステージ名／ステータスバー文言／現在レイヤー情報を表示するラベル群

    // 右パネル（絵つきカードで作り直したもの。以前は TabControl＋ListBox＋色つきボタンだった）
    private RightDockTabs tabRight = null!;                       // 右側の上部タブ（タイル／配置対象／イベントリスト）
    private TilePalettePanel tilePanel = null!;                    // 「タイル」タブ（タイルの絵のカード一覧）
    private PlacementPalettePanel placePanel = null!;              // 「配置対象」タブ（敵/ギミック/アイテムの絵のカード一覧）
    private PlacedEventsPanel eventsPanel = null!;                 // 「イベントリスト」タブ（置いた物の一覧。クリックでマップへ飛ぶ）
    // 以前のコード（tabRight.SelectedTab = tabTilePalette など）をそのまま使えるよう、タブ名の別名を残してある。
    private System.Windows.Forms.Control tabTilePalette = null!, tabEventPalette = null!, tabEventList = null!;
    // 一覧に出す小さな絵の作成・保管係（アセットを読み直すたびに Clear する）。
    private AssetThumbs thumbs = null!;

    // プロパティ
    private System.Windows.Forms.PropertyGrid propertyGrid = null!;  // 選択中オブジェクトのプロパティを編集するグリッド
    private System.Windows.Forms.Label lblInspector = null!;         // プロパティ表の上の見出し（いま何を選んでいるか）

    // フォーム上の全コントロールを生成し、イベントハンドラの購読・レイアウトの組み立てを行う初期化処理。
    // Visual Studioデザイナが自動生成する典型的な構造だが、本プロジェクトでは手書きで管理している。
    private void InitializeComponent()
    {
        this.SuspendLayout();
        // 共通で使うフォント（通常／太字）をあらかじめ用意しておく。
        var F = new System.Drawing.Font("Meiryo UI", 9);
        var FB = new System.Drawing.Font("Meiryo UI", 9, System.Drawing.FontStyle.Bold);

        // ===== メニューバー =====
        menuStrip1 = new System.Windows.Forms.MenuStrip();
        // 「ファイル」メニュー：保存・配布・終了
        var menuFile = new System.Windows.Forms.ToolStripMenuItem("ファイル(&F)");
        var miSave = new System.Windows.Forms.ToolStripMenuItem("保存(&S)", null, btnSave_Click) { ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S };
        // 配布（デプロイ）の入口。
        // 仕組み自体は前から toolsuild_dist.ps1 にあったが、リポジトリ直下の
        // build_dist.bat をダブルクリックする方法しか無く、エディタからは辿り着けなかった。
        var miDeploy = new System.Windows.Forms.ToolStripMenuItem("配布用パッケージを作る(&D)...", null, btnDeployPackage_Click);
        var miExit = new System.Windows.Forms.ToolStripMenuItem("終了(&X)", null, (_,_) => this.Close());
        menuFile.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
            miSave,
            new System.Windows.Forms.ToolStripSeparator(),
            miDeploy,
            new System.Windows.Forms.ToolStripSeparator(),
            miExit });

        // 「編集」メニュー：元に戻す・やり直し
        var menuEdit = new System.Windows.Forms.ToolStripMenuItem("編集(&E)");
        var miUndo = new System.Windows.Forms.ToolStripMenuItem("元に戻す(&U)", null, (_,_) => Undo()) { ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Z };
        var miRedo = new System.Windows.Forms.ToolStripMenuItem("やり直し(&R)", null, (_,_) => Redo()) { ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Y };
        menuEdit.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { miUndo, miRedo });

        // 「アセット管理」メニュー：どの項目も、同じ「アセット管理」ウィンドウの該当ページを開く（Form1.AssetHub.cs）。
        // 以前は6つの別々のダイアログ（ワークベンチ／タイルエディタ／アニメーションエディタ／サウンド管理／
        // サウンド割り当て／背景設定）で、名前の付け方もばらばらだったので、ウィンドウの左の一覧と同じ名前にそろえた。
        var menuData = new System.Windows.Forms.ToolStripMenuItem("アセット管理(&D)");
        var miAsset = new System.Windows.Forms.ToolStripMenuItem("敵・ギミック・アイテム(&A)", null, btnAssetManager_Click) { ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.D };
        var miTile = new System.Windows.Forms.ToolStripMenuItem("タイル(&T)", null, btnTileEditor_Click);
        var miAnim = new System.Windows.Forms.ToolStripMenuItem("アニメーション(&N)", null, btnAnimEditor_Click);
        var miSound = new System.Windows.Forms.ToolStripMenuItem("音の登録(&S)", null, btnSoundMgr_Click);
        var miSoundAssign = new System.Windows.Forms.ToolStripMenuItem("音の割り当て(&W)", null, btnSoundAssign_Click);
        var miBg = new System.Windows.Forms.ToolStripMenuItem("背景（このステージ）(&B)", null, btnBgSettings_Click);
        menuData.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { miAsset, miTile, miAnim, miSound, miSoundAssign, new System.Windows.Forms.ToolStripSeparator(), miBg });

        // 「プレイ」メニュー：テストプレイ開始（F5ショートカット付き）
        var menuPlay = new System.Windows.Forms.ToolStripMenuItem("プレイ(&P)");
        var miPlay = new System.Windows.Forms.ToolStripMenuItem("テストプレイ", null, btnPlay_Click) { ShortcutKeys = System.Windows.Forms.Keys.F5 };
        // タイトル画面から起動する入口。引数を渡さないとゲーム側がタイトルを出す仕組みなので、
        // これが無いとタイトル/ステージセレクトをエディタから確認できない。
        var miPlayTitle = new System.Windows.Forms.ToolStripMenuItem("タイトル画面から起動", null, btnPlayFromTitle_Click) { ShortcutKeys = System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.F5 };
        menuPlay.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { miPlay, miPlayTitle });

        // 「ゲーム設定」メニュー：タイトル画面の内容・レイアウトとステージ一覧を編集する。
        // タイトルやステージ一覧は「アセット」とは概念が違うので、アセット管理の下ではなく
        // 独立したトップレベルメニューにしてある（見つけやすさのため）。
        var menuGame = new System.Windows.Forms.ToolStripMenuItem("ゲーム設定(&G)");
        var miGameConfig = new System.Windows.Forms.ToolStripMenuItem("タイトル画面・ステージ一覧", null, btnGameConfig_Click);
        menuGame.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { miGameConfig });

        // Feature: UI改善（提案書 MW-2）— 詰まったときに参照できる使い方ガイドをメニューから開けるようにする
        var menuHelp = new System.Windows.Forms.ToolStripMenuItem("ヘルプ(&H)");
        var miHelp = new System.Windows.Forms.ToolStripMenuItem("使い方ガイド", null, (_, _) => new HelpForm().ShowDialog(this));
        menuHelp.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] { miHelp });

        // 組み立てた各メニューをメニューバーへ登録する。
        menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { menuFile, menuEdit, menuData, menuGame, menuPlay, menuHelp });

        // ===== ツールバー =====
        toolStrip1 = new System.Windows.Forms.ToolStrip();

        // レイヤー切替ボタン（4種）。CheckOnClickでトグル式の押下状態を持たせる。Layer2（メイン）を既定でチェック済みにする。
        tsbLayer1 = new System.Windows.Forms.ToolStripButton("遠景") { CheckOnClick = true, ToolTipText = "遠景の層を編集（1）\nプレイヤーより奥に描かれる飾りのタイル", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };
        tsbLayer2 = new System.Windows.Forms.ToolStripButton("地形") { CheckOnClick = true, Checked = true, ToolTipText = "地形の層を編集（2）\n乗れる・ぶつかるタイル", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };
        tsbLayer3 = new System.Windows.Forms.ToolStripButton("近景") { CheckOnClick = true, ToolTipText = "近景の層を編集（3）\nプレイヤーより手前に描かれる飾りのタイル", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };
        tsbLayer4 = new System.Windows.Forms.ToolStripButton("配置物") { CheckOnClick = true, ToolTipText = "敵・ギミック・アイテムを置く（4）\n置いてある物はドラッグで動かす（重ねて置くときは Shift+クリック）\n右クリック／右ドラッグでトリガー・開始位置・ゴール", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };

        // 4つとも同一のクリックハンドラで処理し、押されたボタンに応じて排他的にレイヤーを切り替える。
        tsbLayer1.Click += TsbLayer_Click;
        tsbLayer2.Click += TsbLayer_Click;
        tsbLayer3.Click += TsbLayer_Click;
        tsbLayer4.Click += TsbLayer_Click;

        toolStripSeparator1 = new System.Windows.Forms.ToolStripSeparator();

        // ツール切替ボタン（ペン/消しゴム/選択）。ペンを既定でチェック済みにする。
        tsbPen = new System.Windows.Forms.ToolStripButton("ペン") { CheckOnClick = true, Checked = true, ToolTipText = "ペン（B）\nクリック・ドラッグで置く／右ドラッグで消す\nAlt+クリックでマップのタイルを拾う", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };
        tsbEraser = new System.Windows.Forms.ToolStripButton("消しゴム") { CheckOnClick = true, ToolTipText = "消しゴム（E）", DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text };
        tsbSelect = new System.Windows.Forms.ToolStripButton("選択") { CheckOnClick = true, DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text,
            ToolTipText = "選択（V）\nクリックで1つ選ぶ／Ctrl+クリックで足す・外す／何も無い所からドラッグで範囲選択／選んだ物をドラッグで移動／Delete で削除" };
        tsbFill = new System.Windows.Forms.ToolStripButton("塗りつぶし") { CheckOnClick = true, DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text,
            ToolTipText = "塗りつぶし（G）\nクリックした所とつながった同じタイルを、選んでいるタイルで塗りつぶす（選択範囲があれば、その中だけ）" };
        tsbFillSel = new System.Windows.Forms.ToolStripButton("範囲を塗る") { DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text,
            ToolTipText = "「選択」ツールのドラッグで作った範囲を、選んでいるタイルで塗りつぶす（Delete で空にする／Esc で範囲を解除）" };

        tsbPen.Click += TsbTool_Click;
        tsbEraser.Click += TsbTool_Click;
        tsbSelect.Click += TsbTool_Click;
        tsbFill.Click += TsbTool_Click;
        tsbFillSel.Click += TsbFillSel_Click;

        toolStripSeparator2 = new System.Windows.Forms.ToolStripSeparator();
        // 通常のテストプレイ開始ボタン（プレイヤー開始位置から開始）。
        tsbPlay = new System.Windows.Forms.ToolStripButton("▶ テストプレイ") { DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text, ToolTipText = "開始位置からテストプレイ（F5）" };
        tsbPlay.Click += btnPlay_Click;
        // 「ここから」テストプレイ開始ボタン（マップ上の任意位置をクリックしてそこから開始）。
        tsbTestPlayHere = new System.Windows.Forms.ToolStripButton("ここから…") { DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text, ToolTipText = "マップをクリックした場所からテストプレイ" };
        tsbTestPlayHere.Click += btnTestPlay_Click;

        // ツールバーへ、レイヤー切替→区切り線→ツール切替→区切り線→プレイ系ボタンの順で登録する。
        toolStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
            tsbLayer1, tsbLayer2, tsbLayer3, tsbLayer4,
            toolStripSeparator1,
            tsbPen, tsbEraser, tsbSelect, tsbFill, tsbFillSel,
            toolStripSeparator2,
            tsbPlay, tsbTestPlayHere,
            new System.Windows.Forms.ToolStripSeparator(),
            // アセット管理ウィンドウへの入口（以前はメニューの奥にしか無かった）
            new System.Windows.Forms.ToolStripButton("アセット管理", null, OpenAssetHubLast) { DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text, ToolTipText = "敵・ギミック・アイテム・タイル・アニメーション・音・背景を編集する\n最後に使っていたページから開きます" }
        });

        // ===== 左パネル (TabControl) =====
        tabLeft = new System.Windows.Forms.TabControl { Dock = System.Windows.Forms.DockStyle.Fill, Font = F };
        tabStages = new System.Windows.Forms.TabPage("ステージ");
        tabMapProps = new System.Windows.Forms.TabPage("マップ設定");

        // ステージタブ：ステージ一覧・新規作成・削除・CSVインポートのコントロール群を配置する。
        lstStages = new System.Windows.Forms.ListBox { Location = new System.Drawing.Point(5, 5), Size = new System.Drawing.Size(180, 200) };
        lstStages.SelectedIndexChanged += lstStages_SelectedIndexChanged;
        txtNewStage = new System.Windows.Forms.TextBox { Location = new System.Drawing.Point(5, 210), Size = new System.Drawing.Size(180, 23), PlaceholderText = "新しいステージ名（Enter で作成）" };
        btnCreateStage = new System.Windows.Forms.Button { Text = "新規作成", Location = new System.Drawing.Point(5, 240), Size = new System.Drawing.Size(85, 26) };
        btnCreateStage.Click += btnCreateStage_Click;
        btnDeleteStage = new System.Windows.Forms.Button { Text = "削除", Location = new System.Drawing.Point(100, 240), Size = new System.Drawing.Size(85, 26) };
        btnDeleteStage.Click += btnDeleteStage_Click;
        // 選んでいるステージの名前（ファイル名）を変える。以前は名前を変える方法が無く、作り直すしかなかった。
        btnRenameStage = new System.Windows.Forms.Button { Text = "名前を変更", Location = new System.Drawing.Point(5, 272), Size = new System.Drawing.Size(180, 26) };
        btnRenameStage.Click += btnRenameStage_Click;
        btnImportCsv = new System.Windows.Forms.Button { Text = "CSVインポート", Location = new System.Drawing.Point(5, 306), Size = new System.Drawing.Size(180, 26) };
        btnImportCsv.Click += btnImportCsv_Click;

        // ステージタブの並べ方。一覧は縦いっぱいに伸ばし（以前は高さ200px固定で、下が空いていた）、
        // その下に「新しい名前の入力欄」と操作ボタンを置く。ボタンは文字の長さに合わせた幅にする。
        var stageTable = new System.Windows.Forms.TableLayoutPanel { Dock = System.Windows.Forms.DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new System.Windows.Forms.Padding(4) };
        stageTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
        stageTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        stageTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        stageTable.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
        lstStages.Dock = System.Windows.Forms.DockStyle.Fill;
        lstStages.IntegralHeight = false;
        txtNewStage.Dock = System.Windows.Forms.DockStyle.Fill;
        txtNewStage.Margin = new System.Windows.Forms.Padding(0, 6, 0, 2);
        var stageButtons = new System.Windows.Forms.FlowLayoutPanel { AutoSize = true, Dock = System.Windows.Forms.DockStyle.Fill, Margin = System.Windows.Forms.Padding.Empty };
        foreach (var b in new[] { btnCreateStage, btnRenameStage, btnDeleteStage, btnImportCsv })
        {
            b.AutoSize = true; b.Size = new System.Drawing.Size(0, 0);
            b.Margin = new System.Windows.Forms.Padding(0, 2, 4, 2);
            stageButtons.Controls.Add(b);
        }
        btnImportCsv.Text = "CSVから読み込む...";
        stageTable.Controls.Add(lstStages, 0, 0);
        stageTable.Controls.Add(txtNewStage, 0, 1);
        stageTable.Controls.Add(stageButtons, 0, 2);
        tabStages.Controls.Add(stageTable);

        // マップ設定タブ：マップサイズ変更セクション
        var lblSize = new System.Windows.Forms.Label { Text = "マップの大きさ（マス）", Font = FB, Location = new System.Drawing.Point(5, 5), Size = new System.Drawing.Size(170, 20) };
        var lblW = new System.Windows.Forms.Label { Text = "W:", Location = new System.Drawing.Point(5, 27), Size = new System.Drawing.Size(20, 18) };
        numMapW = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(27, 25), Size = new System.Drawing.Size(55, 23), Minimum = 10, Maximum = 500, Value = 80 };
        var lblH = new System.Windows.Forms.Label { Text = "H:", Location = new System.Drawing.Point(87, 27), Size = new System.Drawing.Size(20, 18) };
        numMapH = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(108, 25), Size = new System.Drawing.Size(45, 23), Minimum = 5, Maximum = 100, Value = 15 };
        btnResize = new System.Windows.Forms.Button { Text = "リサイズ", Location = new System.Drawing.Point(5, 50), Size = new System.Drawing.Size(150, 26) };
        btnResize.Click += btnResize_Click;

        // マップ設定タブ：プレイヤー初期設定セクション（開始座標・アクション許可・ジャンプ力/移動速度）
        var lblPlayer = new System.Windows.Forms.Label { Text = "プレイヤー", Font = FB, Location = new System.Drawing.Point(5, 85), Size = new System.Drawing.Size(170, 20) };
        var lblSX = new System.Windows.Forms.Label { Text = "開始X:", Location = new System.Drawing.Point(5, 110), Size = new System.Drawing.Size(42, 18) };
        numStartX = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(48, 108), Size = new System.Drawing.Size(65, 23), Maximum = 9999, Value = 48 };
        numStartX.ValueChanged += PlayerSetting_Changed;
        var lblSY = new System.Windows.Forms.Label { Text = "Y:", Location = new System.Drawing.Point(118, 110), Size = new System.Drawing.Size(18, 18) };
        numStartY = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(135, 108), Size = new System.Drawing.Size(55, 23), Maximum = 9999, Value = 320 };
        numStartY.ValueChanged += PlayerSetting_Changed;

        // プレイヤーが最初から使えるアクション（2段ジャンプ/ダッシュ/火の玉/飛行）の許可チェックボックス。
        chkDoubleJump = new System.Windows.Forms.CheckBox { Text = "2段ジャンプ", Location = new System.Drawing.Point(5, 140), Size = new System.Drawing.Size(168, 20) };
        chkDoubleJump.CheckedChanged += PlayerSetting_Changed;
        chkDash = new System.Windows.Forms.CheckBox { Text = "ダッシュ", Location = new System.Drawing.Point(5, 165), Size = new System.Drawing.Size(168, 20) };
        chkDash.CheckedChanged += PlayerSetting_Changed;
        chkFireball = new System.Windows.Forms.CheckBox { Text = "火の玉", Location = new System.Drawing.Point(5, 190), Size = new System.Drawing.Size(168, 20) };
        chkFireball.CheckedChanged += PlayerSetting_Changed;
        chkFly = new System.Windows.Forms.CheckBox { Text = "飛行", Location = new System.Drawing.Point(5, 215), Size = new System.Drawing.Size(168, 20) };
        chkFly.CheckedChanged += PlayerSetting_Changed;

        // ジャンプ力・移動速度の数値パラメータ。
        var lblJP = new System.Windows.Forms.Label { Text = "ジャンプ力:", Location = new System.Drawing.Point(5, 245), Size = new System.Drawing.Size(75, 18) };
        numJumpPower = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(85, 243), Size = new System.Drawing.Size(50, 23), Minimum = -30, Maximum = 0, Value = -12 };
        numJumpPower.ValueChanged += PlayerSetting_Changed;
        var lblSp = new System.Windows.Forms.Label { Text = "移動速度:", Location = new System.Drawing.Point(5, 275), Size = new System.Drawing.Size(75, 18) };
        numSpeed = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(85, 273), Size = new System.Drawing.Size(50, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 20, Value = 4 };
        numSpeed.ValueChanged += PlayerSetting_Changed;

        // Feature: 編集コストゲージ — ステージ単位の許可設定・コスト経済設定
        // マップ設定タブ内のコンテンツが縦に長くなるため、タブ自体をスクロール可能にする。
        tabMapProps.AutoScroll = true;

        // 編集ツール許可設定セクション：ゲーム中にどの編集ツールを使用可能にするかのチェックボックス群（すべて既定で許可）。
        var lblEditTools = new System.Windows.Forms.Label { Text = "使える編集ツール", Font = FB, Location = new System.Drawing.Point(5, 310), Size = new System.Drawing.Size(200, 20) };
        chkEditRewind = new System.Windows.Forms.CheckBox { Text = "巻き戻し", Location = new System.Drawing.Point(5, 332), Size = new System.Drawing.Size(180, 20), Checked = true };
        chkEditRewind.CheckedChanged += PlayerSetting_Changed;
        chkEditPause = new System.Windows.Forms.CheckBox { Text = "一時停止", Location = new System.Drawing.Point(5, 354), Size = new System.Drawing.Size(180, 20), Checked = true };
        chkEditPause.CheckedChanged += PlayerSetting_Changed;
        chkEditFastForward = new System.Windows.Forms.CheckBox { Text = "早送り", Location = new System.Drawing.Point(5, 376), Size = new System.Drawing.Size(180, 20), Checked = true };
        chkEditFastForward.CheckedChanged += PlayerSetting_Changed;
        chkEditScreenFx = new System.Windows.Forms.CheckBox { Text = "画面エフェクト", Location = new System.Drawing.Point(5, 398), Size = new System.Drawing.Size(200, 20), Checked = true };
        chkEditScreenFx.CheckedChanged += PlayerSetting_Changed;
        // 項目名は短くし（左パネルの幅に収まるように）、中身（ズーム・明暗・色）は吹き出しで見せる。
        new System.Windows.Forms.ToolTip().SetToolTip(chkEditScreenFx, "ズーム・明暗・色の変更");
        chkEditObjectEdit = new System.Windows.Forms.CheckBox { Text = "個別オブジェクト編集", Location = new System.Drawing.Point(5, 420), Size = new System.Drawing.Size(180, 20), Checked = true };
        chkEditObjectEdit.CheckedChanged += PlayerSetting_Changed;
        // 「個別オブジェクト編集」が禁止なら中身の操作も全部使えないので、そのときは下の10個を灰色にする
        chkEditObjectEdit.CheckedChanged += (s, e) => { foreach (var c in chkObjOps) c.Enabled = chkEditObjectEdit.Checked; };

        // 「個別オブジェクト編集」の中で使える操作（操作ごとの許可）。2列×5段で、少し右へ下げて親子関係を見せる。
        // 外したものは、このステージではどの物（自分・敵・ギミック）にも使えなくなる。
        {
            string[] opNames = { "移動", "大きさ", "回転", "反転", "一時停止", "巻き戻し", "速さ", "レイヤー", "見た目", "リセット" };
            string[] opTips =
            {
                "ドラッグで物（自分・敵・ギミック）を動かす",
                "物の大きさを変える（ホイール・つまみ・インスペクター）",
                "物を回す（ホイール・つまみ・インスペクター）",
                "物の向きを左右に反転する",
                "その物だけ時間を止める",
                "その物だけ時間を巻き戻す",
                "その物だけ速さを変える",
                "物の層（奥・中・手前）を変える。Q/E で自分の層を変えるのも含む",
                "ギミックの見た目（色相・明るさ・透明度・上下反転）を変える",
                "物への編集をすべて元に戻す",
            };
            var tip = new System.Windows.Forms.ToolTip();
            chkObjOps = new System.Windows.Forms.CheckBox[opNames.Length];
            for (int i = 0; i < opNames.Length; i++)
            {
                int col = i % 2, row = i / 2;
                chkObjOps[i] = new System.Windows.Forms.CheckBox
                {
                    Text = opNames[i],
                    // タブの幅が狭い（スクロールバーを除いて約180px）ので、2列目が切れないよう詰めて置く
                    Location = new System.Drawing.Point(18 + col * 82, 442 + row * 22),
                    Size = new System.Drawing.Size(80, 20),
                    Checked = true,
                };
                chkObjOps[i].CheckedChanged += PlayerSetting_Changed;
                tip.SetToolTip(chkObjOps[i], opTips[i]);
            }
        }
        // タイムラインカット（区間を丸ごと飛ばす編集）の許可。個別オブジェクト編集とは独立して切り替えられる。
        chkEditCut = new System.Windows.Forms.CheckBox { Text = "カット(タイムライン)", Location = new System.Drawing.Point(5, 558), Size = new System.Drawing.Size(180, 20), Checked = true };
        chkEditCut.CheckedChanged += PlayerSetting_Changed;

        // 編集コスト設定セクション：編集ツール使用に伴うコストゲージの経済設定（最大値・自然回復・各種消費量）。
        var lblEditCost = new System.Windows.Forms.Label { Text = "編集コスト", Font = FB, Location = new System.Drawing.Point(5, 590), Size = new System.Drawing.Size(200, 20) };

        // コストゲージの最大値。
        var lblEcMax = new System.Windows.Forms.Label { Text = "最大値:", Location = new System.Drawing.Point(5, 614), Size = new System.Drawing.Size(115, 18) };
        numEditMaxCost = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 612), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 1m, Maximum = 999, Value = 100 };
        numEditMaxCost.ValueChanged += PlayerSetting_Changed;

        // 何もしていない時間経過で自然回復する量（1秒あたり）。
        var lblEcRegen = new System.Windows.Forms.Label { Text = "自然回復/秒:", Location = new System.Drawing.Point(5, 638), Size = new System.Drawing.Size(115, 18) };
        numEditRegen = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 636), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 6 };
        numEditRegen.ValueChanged += PlayerSetting_Changed;

        // 継続使用系ツール（巻き戻し/一時停止/早送り/画面エフェクト）の秒あたり消費量。
        var lblEcDrainRewind = new System.Windows.Forms.Label { Text = "巻き戻し消費/秒:", Location = new System.Drawing.Point(5, 662), Size = new System.Drawing.Size(115, 18) };
        numEditDrainRewind = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 660), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 18 };
        numEditDrainRewind.ValueChanged += PlayerSetting_Changed;

        var lblEcDrainPause = new System.Windows.Forms.Label { Text = "一時停止消費/秒:", Location = new System.Drawing.Point(5, 686), Size = new System.Drawing.Size(115, 18) };
        numEditDrainPause = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 684), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 4 };
        numEditDrainPause.ValueChanged += PlayerSetting_Changed;

        var lblEcDrainFF = new System.Windows.Forms.Label { Text = "早送り消費/秒:", Location = new System.Drawing.Point(5, 710), Size = new System.Drawing.Size(115, 18) };
        numEditDrainFF = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 708), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 10 };
        numEditDrainFF.ValueChanged += PlayerSetting_Changed;

        var lblEcDrainScreenFx = new System.Windows.Forms.Label { Text = "画面エフェクト消費/秒:", Location = new System.Drawing.Point(5, 734), Size = new System.Drawing.Size(115, 18) };
        numEditDrainScreenFx = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 732), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 8 };
        numEditDrainScreenFx.ValueChanged += PlayerSetting_Changed;

        // 単発アクション（ボタンを押した瞬間に一度だけ消費する系）の固定消費量。
        var lblEcFlatColorCycle = new System.Windows.Forms.Label { Text = "色フィルタ切替:", Location = new System.Drawing.Point(5, 758), Size = new System.Drawing.Size(115, 18) };
        numEditFlatColorCycle = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 756), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 5 };
        numEditFlatColorCycle.ValueChanged += PlayerSetting_Changed;

        var lblEcFlatMenuToggle = new System.Windows.Forms.Label { Text = "メニュートグル:", Location = new System.Drawing.Point(5, 782), Size = new System.Drawing.Size(115, 18) };
        numEditFlatMenuToggle = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 780), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 8 };
        numEditFlatMenuToggle.ValueChanged += PlayerSetting_Changed;

        var lblEcFlatSpeedChange = new System.Windows.Forms.Label { Text = "速度変更:", Location = new System.Drawing.Point(5, 806), Size = new System.Drawing.Size(115, 18) };
        numEditFlatSpeedChange = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 804), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 6 };
        numEditFlatSpeedChange.ValueChanged += PlayerSetting_Changed;

        var lblEcFlatDirectionFlip = new System.Windows.Forms.Label { Text = "向き反転:", Location = new System.Drawing.Point(5, 830), Size = new System.Drawing.Size(115, 18) };
        numEditFlatDirectionFlip = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 828), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 4 };
        numEditFlatDirectionFlip.ValueChanged += PlayerSetting_Changed;

        var lblEcFlatResetAll = new System.Windows.Forms.Label { Text = "すべてリセット:", Location = new System.Drawing.Point(5, 854), Size = new System.Drawing.Size(115, 18) };
        numEditFlatResetAll = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 852), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 10 };
        numEditFlatResetAll.ValueChanged += PlayerSetting_Changed;

        // タイムラインカットを1本作るたびの固定消費量。区間を丸ごと飛ばせる最も強力な操作なので既定値は高め。
        var lblEcFlatCutCreate = new System.Windows.Forms.Label { Text = "カット作成:", Location = new System.Drawing.Point(5, 878), Size = new System.Drawing.Size(115, 18) };
        numEditFlatCutCreate = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 876), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.5m, Maximum = 999, Value = 20 };
        numEditFlatCutCreate.ValueChanged += PlayerSetting_Changed;

        // カットで飛ばした区間の長さに応じた上乗せぶん（1タイルあたり）。
        // 総コストは「カット作成」＋こちら×タイル数になる。
        var lblEcCutPerTile = new System.Windows.Forms.Label { Text = "カット/1タイル:", Location = new System.Drawing.Point(5, 902), Size = new System.Drawing.Size(115, 18) };
        numEditCutPerTile = new System.Windows.Forms.NumericUpDown { Location = new System.Drawing.Point(120, 900), Size = new System.Drawing.Size(60, 23), DecimalPlaces = 1, Increment = 0.1m, Maximum = 999, Value = 1.2m };
        numEditCutPerTile.ValueChanged += PlayerSetting_Changed;

        // マップ設定タブの並べ方。
        // 以前は全部を絶対座標（Location/Size）で置いていたため、ラベルの幅が足りずに
        // 「巻き戻し」「一時停止」「開始X」などの文字が途中で切れていた。
        // いまは「左＝項目名、右＝入力欄」の2列の表（TableLayoutPanel）に入れ、文字の長さに合わせて幅を決める。
        // 編集コストの細かい数値（12個）は普段触らないので、見出しをクリックしたときだけ開く。
        var mapTable = new System.Windows.Forms.TableLayoutPanel
        {
            // 幅は中身に合わせる（Dock=Top だとタブの幅に縛られ、狭いときに右の入力欄が切れた）。
            // はみ出すときは、タブ（AutoScroll）に横スクロールが出る。
            Location = new System.Drawing.Point(0, 0), AutoSize = true, AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink, ColumnCount = 2,
            Padding = new System.Windows.Forms.Padding(4, 4, 4, 8),
        };
        mapTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));
        mapTable.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.AutoSize));

        // 1行を足す小さな関数たち。どれも AutoSize の行になる（中身を隠せば行も縮む）。
        // 見出し：2列ぶんにまたがる太字。上に少し間をあける。
        void AddHeading(System.Windows.Forms.Control c)
        {
            c.AutoSize = true; c.Font = FB; c.Margin = new System.Windows.Forms.Padding(0, 10, 0, 2);
            mapTable.Controls.Add(c, 0, mapTable.RowCount); mapTable.SetColumnSpan(c, 2); mapTable.RowCount++;
        }
        // 項目名と入力欄の組。
        void AddPair(System.Windows.Forms.Label l, System.Windows.Forms.Control input)
        {
            l.AutoSize = true; l.Anchor = System.Windows.Forms.AnchorStyles.Left; l.Margin = new System.Windows.Forms.Padding(8, 4, 6, 4);
            input.Anchor = System.Windows.Forms.AnchorStyles.Left; input.Width = 70;
            mapTable.Controls.Add(l, 0, mapTable.RowCount); mapTable.Controls.Add(input, 1, mapTable.RowCount); mapTable.RowCount++;
        }
        // 2列ぶんにまたがる1行（チェックボックスや、横に並べた入力欄のまとまり）。
        void AddWide(System.Windows.Forms.Control c, int indent = 8)
        {
            c.Margin = new System.Windows.Forms.Padding(indent, 2, 0, 2);
            if (c is System.Windows.Forms.CheckBox) c.AutoSize = true;
            mapTable.Controls.Add(c, 0, mapTable.RowCount); mapTable.SetColumnSpan(c, 2); mapTable.RowCount++;
        }
        // 横に並べるまとまり（幅・高さ、開始位置の X・Y など）。
        System.Windows.Forms.FlowLayoutPanel Row(params System.Windows.Forms.Control[] cs)
        {
            var f = new System.Windows.Forms.FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = System.Windows.Forms.Padding.Empty };
            foreach (var c in cs)
            {
                if (c is System.Windows.Forms.Label lb) { lb.AutoSize = true; lb.Margin = new System.Windows.Forms.Padding(0, 6, 4, 0); }
                else c.Margin = new System.Windows.Forms.Padding(0, 2, 10, 2);
                f.Controls.Add(c);
            }
            return f;
        }

        lblSize.Text = "マップの大きさ（マス）";
        lblW.Text = "幅"; lblH.Text = "高さ";
        numMapW.Width = 64; numMapH.Width = 56;
        btnResize.Text = "大きさを変える"; btnResize.AutoSize = true; btnResize.Size = new System.Drawing.Size(0, 0);
        AddHeading(lblSize);
        AddWide(Row(lblW, numMapW, lblH, numMapH));
        AddWide(btnResize);

        lblPlayer.Text = "プレイヤー";
        lblSX.Text = "開始位置 X"; lblSY.Text = "開始位置 Y";
        AddHeading(lblPlayer);
        AddPair(lblSX, numStartX);
        AddPair(lblSY, numStartY);
        AddWide(chkDoubleJump); AddWide(chkDash); AddWide(chkFireball); AddWide(chkFly);
        lblJP.Text = "ジャンプ力"; lblSp.Text = "移動速度";
        AddPair(lblJP, numJumpPower);
        AddPair(lblSp, numSpeed);

        lblEditTools.Text = "使える編集ツール";
        AddHeading(lblEditTools);
        AddWide(chkEditRewind); AddWide(chkEditPause); AddWide(chkEditFastForward); AddWide(chkEditScreenFx); AddWide(chkEditObjectEdit);
        // 「個別オブジェクト編集」の中の10操作は、2列で少し右へ下げて親子関係を見せる。
        var opsGrid = new System.Windows.Forms.TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = System.Windows.Forms.Padding.Empty };
        for (int i = 0; i < chkObjOps.Length; i++)
        {
            chkObjOps[i].AutoSize = true;
            chkObjOps[i].Margin = new System.Windows.Forms.Padding(0, 1, 12, 1);
            opsGrid.Controls.Add(chkObjOps[i], i % 2, i / 2);
        }
        AddWide(opsGrid, 20);
        AddWide(chkEditCut);

        // 編集コスト：見出しを押すと開閉する。閉じているときは中身の行が縮んで見えなくなる。
        var costRows = new System.Collections.Generic.List<System.Windows.Forms.Control>();
        var btnCostToggle = new System.Windows.Forms.CheckBox
        {
            Appearance = System.Windows.Forms.Appearance.Button, FlatStyle = System.Windows.Forms.FlatStyle.Flat,
            Text = "▸ 編集コスト（細かい数値）", AutoSize = true, Font = FB,
        };
        btnCostToggle.FlatAppearance.BorderSize = 0;
        btnCostToggle.FlatAppearance.CheckedBackColor = System.Drawing.SystemColors.Control;
        AddHeading(btnCostToggle);
        lblEditCost.Visible = false; // 以前の見出しは、開閉ボタンが兼ねるので使わない
        void AddCost(System.Windows.Forms.Label l, System.Windows.Forms.Control n)
        {
            l.Text = l.Text.TrimEnd(':', '：');
            AddPair(l, n); costRows.Add(l); costRows.Add(n);
        }
        AddCost(lblEcMax, numEditMaxCost); AddCost(lblEcRegen, numEditRegen);
        AddCost(lblEcDrainRewind, numEditDrainRewind); AddCost(lblEcDrainPause, numEditDrainPause);
        AddCost(lblEcDrainFF, numEditDrainFF); AddCost(lblEcDrainScreenFx, numEditDrainScreenFx);
        AddCost(lblEcFlatColorCycle, numEditFlatColorCycle); AddCost(lblEcFlatMenuToggle, numEditFlatMenuToggle);
        AddCost(lblEcFlatSpeedChange, numEditFlatSpeedChange); AddCost(lblEcFlatDirectionFlip, numEditFlatDirectionFlip);
        AddCost(lblEcFlatResetAll, numEditFlatResetAll); AddCost(lblEcFlatCutCreate, numEditFlatCutCreate);
        AddCost(lblEcCutPerTile, numEditCutPerTile);
        // 項目名は短くし、単位（1秒あたり／1回あたり／1マスあたり）を「/秒」「/回」「/マス」で示す。
        lblEcMax.Text = "ゲージの最大";
        lblEcRegen.Text = "回復 /秒";
        lblEcDrainRewind.Text = "巻き戻し /秒";
        lblEcDrainPause.Text = "一時停止 /秒";
        lblEcDrainFF.Text = "早送り /秒";
        lblEcDrainScreenFx.Text = "画面効果 /秒";
        lblEcFlatColorCycle.Text = "色の切替 /回";
        lblEcFlatMenuToggle.Text = "メニュー /回";
        lblEcFlatSpeedChange.Text = "速さ変更 /回";
        lblEcFlatDirectionFlip.Text = "向き反転 /回";
        lblEcFlatResetAll.Text = "全リセット /回";
        lblEcFlatCutCreate.Text = "カット /回";
        lblEcCutPerTile.Text = "カット /マス";
        foreach (var c in costRows) c.Visible = false;
        btnCostToggle.CheckedChanged += (s, e) =>
        {
            mapTable.SuspendLayout();
            foreach (var c in costRows) c.Visible = btnCostToggle.Checked;
            btnCostToggle.Text = (btnCostToggle.Checked ? "▾" : "▸") + " 編集コスト（細かい数値）";
            mapTable.ResumeLayout();
        };

        tabMapProps.Controls.Add(mapTable);

        tabLeft.Controls.Add(tabStages);
        tabLeft.Controls.Add(tabMapProps);

        // ===== 右パネル（絵つきカードの一覧 3 つを、上部のタブで切り替える）=====
        thumbs = new AssetThumbs(System.IO.Path.Combine(AppPaths.ProjectRoot, "assets"));
        tilePanel = new TilePalettePanel();
        placePanel = new PlacementPalettePanel();
        eventsPanel = new PlacedEventsPanel();
        tabTilePalette = tilePanel;
        tabEventPalette = placePanel;
        tabEventList = eventsPanel;

        // 各パネルの操作を、Form1 側の処理へつなぐ。
        tilePanel.TilePicked += TilePanel_TilePicked;
        tilePanel.BulkFillClicked += () => BtnBulkFill_Click(null, EventArgs.Empty);
        placePanel.AssetPicked += PlacePanel_AssetPicked;
        placePanel.PickCleared += PlacePanel_PickCleared;
        eventsPanel.ItemPicked += EventsPanel_ItemPicked;
        eventsPanel.ItemActivated += EventsPanel_ItemActivated;
        eventsPanel.DeleteRequested += EventsPanel_DeleteRequested;

        tabRight = new RightDockTabs { Dock = System.Windows.Forms.DockStyle.Fill, Font = F };
        tabRight.AddPage("タイル", tilePanel);
        tabRight.AddPage("配置物", placePanel);
        tabRight.AddPage("置いた物", eventsPanel);

        // ===== 共通プロパティグリッド =====
        // 選択中オブジェクトのプロパティを編集するグリッド。ヘルプ欄・ツールバーは非表示にしてコンパクトに使う。
        propertyGrid = new System.Windows.Forms.PropertyGrid { Dock = System.Windows.Forms.DockStyle.Fill, HelpVisible = false, ToolbarVisible = false, Font = F };
        // プロパティ表の上の見出し。何を選んでいる最中かを、表のスクロールに関係なく常に見せる。
        lblInspector = new System.Windows.Forms.Label
        {
            Dock = System.Windows.Forms.DockStyle.Top, Height = 30, Font = FB,
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft, Padding = new System.Windows.Forms.Padding(8, 0, 0, 0),
            BackColor = System.Drawing.Color.White, ForeColor = System.Drawing.Color.FromArgb(32, 36, 42),
            Text = "何も選んでいません",
        };

        // ===== 情報ラベル =====
        // 編集中のステージ名と中身の数を出すラベル。幅いっぱいに使い、足りないときは末尾を「…」で省く
        // （以前は幅300px固定で「敵:0 ギミ」のように途中で切れていた）。
        lblCurrentStage = new System.Windows.Forms.Label { Dock = System.Windows.Forms.DockStyle.Fill, Font = FB, Text = "", AutoEllipsis = true,
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft, Padding = new System.Windows.Forms.Padding(6, 0, 0, 0), ForeColor = System.Drawing.Color.FromArgb(32, 36, 42) };
        // いま何を編集しているか（どの層・どのツール）を右端に出すラベル。
        lblLayerInfo = new System.Windows.Forms.Label { Dock = System.Windows.Forms.DockStyle.Right, AutoSize = true, Font = F, Text = "",
            TextAlign = System.Drawing.ContentAlignment.MiddleRight, Padding = new System.Windows.Forms.Padding(0, 5, 8, 0), ForeColor = System.Drawing.Color.FromArgb(90, 98, 108) };
        // 画面最下部の、操作の結果や注意を出すラベル（左寄せ・残りの幅すべて）。
        lblStatus = new System.Windows.Forms.Label { Dock = System.Windows.Forms.DockStyle.Fill, TextAlign = System.Drawing.ContentAlignment.MiddleLeft, Padding = new System.Windows.Forms.Padding(6, 0, 0, 0), AutoEllipsis = true };
        // マウスの下の位置と拡大率（例：「列 12・行 5（x 384, y 160）  100%」）。
        lblCursor = new System.Windows.Forms.Label { Dock = System.Windows.Forms.DockStyle.Right, AutoSize = true, TextAlign = System.Drawing.ContentAlignment.MiddleRight,
            Padding = new System.Windows.Forms.Padding(12, 4, 12, 0), ForeColor = System.Drawing.Color.FromArgb(70, 76, 84) };
        // ゲーム本体（exe）の状態。見つからないときだけ目立たせる（以前は常に赤い大きな文字で、ほかの知らせが読めなかった）。
        lblGameExe = new System.Windows.Forms.Label { Dock = System.Windows.Forms.DockStyle.Right, AutoSize = true, TextAlign = System.Drawing.ContentAlignment.MiddleRight,
            Padding = new System.Windows.Forms.Padding(12, 4, 8, 0), ForeColor = System.Drawing.Color.FromArgb(110, 118, 128) };

        // ステージ名と編集中の層を出す帯をキャンバスの上に固定する。
        pnlInfoBar = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Top, Height = 26 };
        // Dock=Fill を先に、Dock=Right を後に Add する（このコードベースの決まり）。
        pnlInfoBar.Controls.Add(lblCurrentStage);
        pnlInfoBar.Controls.Add(lblLayerInfo);

        // 画面下端の全幅ステータスバー。左＝知らせ、右＝座標・拡大率、いちばん右＝ゲーム本体の状態。
        pnlStatusBar = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Bottom, Height = 24, BorderStyle = System.Windows.Forms.BorderStyle.None, BackColor = System.Drawing.Color.FromArgb(240, 241, 243) };
        pnlStatusBar.Controls.Add(lblStatus);
        pnlStatusBar.Controls.Add(lblCursor);
        pnlStatusBar.Controls.Add(lblGameExe);

        // ===== マップキャンバス =====
        // メインの編集キャンバス。MapCanvas側で発火する各種イベントをここで購読する。
        mapCanvas = new MapCanvas { Dock = System.Windows.Forms.DockStyle.Fill, BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle };
        mapCanvas.ObjectSelected += mapCanvas_ObjectSelected;
        mapCanvas.TriggerEditRequested += (s, t) => OpenTriggerEditor(t);
        mapCanvas.StageModified += mapCanvas_StageModified;
        mapCanvas.EditCompleted += mapCanvas_EditCompleted;
        mapCanvas.TestPlayClicked += mapCanvas_TestPlayClicked;
        mapCanvas.TriggerPlaced += mapCanvas_TriggerPlaced;

        // マップキャンバス用の水平・垂直スクロールバー。範囲・大きな移動量(LargeChange)を初期設定する。
        hScrollMap = new System.Windows.Forms.HScrollBar { Dock = System.Windows.Forms.DockStyle.Fill, Minimum = 0, Maximum = 1800, LargeChange = 200 };
        hScrollMap.Scroll += hScrollMap_Scroll;
        vScrollMap = new System.Windows.Forms.VScrollBar { Dock = System.Windows.Forms.DockStyle.Fill, Minimum = 0, Maximum = 500, LargeChange = 100 };
        vScrollMap.Scroll += vScrollMap_Scroll;

        // キャンバス+スクロールバーを2x2グリッドで配置（右列/下段はスクロールバー分の固定幅）
        tlpCanvas = new System.Windows.Forms.TableLayoutPanel { Dock = System.Windows.Forms.DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        tlpCanvas.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100f));
        tlpCanvas.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Absolute, 18f));
        tlpCanvas.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100f));
        tlpCanvas.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 18f));
        tlpCanvas.Controls.Add(mapCanvas, 0, 0);
        tlpCanvas.Controls.Add(vScrollMap, 1, 0);
        tlpCanvas.Controls.Add(hScrollMap, 0, 1);

        // 中央エリア = 情報バー(上) + キャンバスグリッド(残り全部)
        var pnlCenterArea = new System.Windows.Forms.Panel { Dock = System.Windows.Forms.DockStyle.Fill };
        pnlCenterArea.Controls.Add(tlpCanvas);
        pnlCenterArea.Controls.Add(pnlInfoBar);

        // 右側: タイル/配置タブ(上) | プロパティグリッド(下)
        splitRightVertical = new System.Windows.Forms.SplitContainer { Dock = System.Windows.Forms.DockStyle.Fill, Orientation = System.Windows.Forms.Orientation.Horizontal, SplitterWidth = 6 };
        splitRightVertical.Panel1.Controls.Add(tabRight);
        // Dock=Fill のプロパティ表を先に、Dock=Top の見出しを後に Add する（このコードベースの決まり）。
        splitRightVertical.Panel2.Controls.Add(propertyGrid);
        splitRightVertical.Panel2.Controls.Add(lblInspector);

        // 中央: キャンバスエリア | 右パネル
        splitCenterRight = new System.Windows.Forms.SplitContainer { Dock = System.Windows.Forms.DockStyle.Fill, Orientation = System.Windows.Forms.Orientation.Vertical, SplitterWidth = 6 };
        splitCenterRight.Panel1.Controls.Add(pnlCenterArea);
        splitCenterRight.Panel2.Controls.Add(splitRightVertical);

        // 最外: 左パネル | それ以外
        splitOuter = new System.Windows.Forms.SplitContainer { Dock = System.Windows.Forms.DockStyle.Fill, Orientation = System.Windows.Forms.Orientation.Vertical, SplitterWidth = 6 };
        splitOuter.Panel1.Controls.Add(tabLeft);
        splitOuter.Panel2.Controls.Add(splitCenterRight);

        // SplitterDistanceはコントロールがDockされ実サイズが確定してから設定する
        // （PartsEditorForm等と同じ理由：先に設定すると無視/例外になることがある）
        this.Shown += (s, e) =>
        {
            // フォーム表示後、各SplitContainerの実際の幅・高さを基準に分割位置を計算して設定する。
            // 最小値（Math.Max側）を設けることで、極端に小さいウィンドウでもパネルが潰れきらないようにしている。
            splitOuter.SplitterDistance = System.Math.Max(270, (int)(splitOuter.Width * 0.18)); // 左パネルの表が横スクロールなしで収まる幅
            // 右パネルは、絵つきカードを3列ほど並べられる幅（約320px）を既定にする。以前は230pxで、カードが1〜2列しか入らなかった。
            // プロパティ表は、よく触る項目が見える高さ（約230px）を確保する。どちらも境界線をドラッグして変えられる。
            splitCenterRight.SplitterDistance = System.Math.Max(400, splitCenterRight.Width - 330);
            splitRightVertical.SplitterDistance = System.Math.Max(240, splitRightVertical.Height - 230);
        };

        // Form 設定：初期クライアントサイズ・最小サイズ・コントロールの追加順（Dockの重なり順に影響する）を設定する。
        this.ClientSize = new System.Drawing.Size(1120, 690);
        this.MinimumSize = new System.Drawing.Size(900, 640);
        this.Controls.Add(splitOuter);
        this.Controls.Add(pnlStatusBar);
        this.Controls.Add(toolStrip1);
        this.Controls.Add(menuStrip1);
        // メニューストリップをフォームのメインメニューとして関連付ける（Altキー操作等に必要）。
        this.MainMenuStrip = menuStrip1;
        this.Name = "Form1";
        this.Text = "Lab Editor";
        this.Load += new System.EventHandler(this.Form1_Load);

        this.ResumeLayout(false);
        this.PerformLayout();
    }
}
