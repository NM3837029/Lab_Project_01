using System.Diagnostics;
using Newtonsoft.Json.Linq;

namespace Lab_Editor;

// ステージエディタのメインウィンドウ（Form1）。
// このクラスが、ステージ一覧・マップキャンバス・パレット（タイル/敵/ギミック/アイテム）・
// プロパティグリッド・各種ツールバーなど、エディタ画面全体の制御をまとめて受け持っている。
// 実際のUIレイアウト（ボタンやテキストボックスの配置）は Form1.Designer.cs 側で組み立てており、
// このファイルではそれらのコントロールに対するイベント処理（クリック時の挙動など）とデータの読み書きを担当する。
public partial class Form1 : Form
{
    // プロジェクトのルートフォルダ（ゲーム本体のフォルダ）への絶対パス。
    private readonly string projectRoot;
    // "assets" フォルダ（タイル・敵・ギミック・アイテムなどの定義ファイル置き場）への絶対パス。
    private readonly string assetsPath;
    // "assets/stages" フォルダ（各ステージのJSONファイル置き場）への絶対パス。
    private readonly string stagesPath;
    // テストプレイ・通常プレイで起動するゲーム本体（exe）への絶対パス。
    private readonly string exePath;
    // Feature 4: 「ここからプレイ」機能用の一時ステージJSONファイルのパス。
    // 本来のステージファイルを上書きせず、この専用ファイルに開始位置だけ差し替えた内容を書き出して起動する。
    private readonly string testPlayJsonPath;

    // 現在読み込んでいるアセット定義（タイル/敵/ギミック/アイテム/BGM/SEなど）一式。
    private AssetDefinitions assets = new();
    // 現在編集中のステージデータ本体。まだステージが選択されていない場合は null。
    private StageData? currentStage;
    // 現在編集中のステージのファイル名（拡張子込み、フォルダパスは含まない）。
    private string currentStageFile = "";
    // ステージ読み込み処理の最中だけ true にするフラグ。
    // 読み込み中にUIの値（NumericUpDownやCheckBoxなど）を設定すると、その変更イベントが発火して
    // 「読み込んだ直後にまた保存してしまう」といった不要な処理が走ってしまうため、それを防ぐために使う。
    private bool _loading = false;
    // 元に戻す(Undo)・やり直し(Redo)のための編集履歴を管理するクラスのインスタンス。
    private HistoryManager historyMgr = new HistoryManager();

    // 現在押されているキーの集合。矢印キー同時押しでゲーム起動するショートカット判定などに使う。
    private HashSet<Keys> pressedKeys = new();


    // コンストラクタ。各種パスを組み立て、UIコンポーネントを初期化する。
    public Form1()
    {
        // ゲームプロジェクトのルートパスを取得し、そこからassets関連の各パスを組み立てる。
        projectRoot = AppPaths.ProjectRoot;
        assetsPath = Path.Combine(projectRoot, "assets");
        stagesPath = Path.Combine(assetsPath, "stages");
        exePath = ResolveGameExe(projectRoot);
        // Feature 4: テストプレイ専用の一時JSONファイルのパスをあらかじめ決めておく。
        testPlayJsonPath = Path.Combine(stagesPath, "_test_play.json");
        // Designerで定義されたUIコントロール一式を生成・配置する（Form1.Designer.cs の処理を呼び出す）。
        InitializeComponent();
        // マップキャンバスにアセットフォルダのパスを教えておく（スプライト読み込み等に使用）。
        mapCanvas.AssetsPath = assetsPath;
        // フォーム自身がキー入力を最初に受け取れるようにする（子コントロールにフォーカスがあってもショートカットを拾うため）。
        KeyPreview = true;
        // プロパティ表で値を変えたら、保存と「元に戻す」への登録をする（以前は、次にキャンバスを操作するまで保存されなかった）。
        propertyGrid.PropertyValueChanged += PropertyGrid_PropertyValueChanged;
        // ショートカット・ステータスバーの座標・前回の状態の復元など（Form1.Ux.cs）。
        InitUxConveniences();
    }

    // キーが押された瞬間に呼ばれる処理。矢印キー全部同時押しでのゲーム起動や、Undo/Redoのショートカットを判定する。
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // 押されたキーを記録しておく。
        pressedKeys.Add(e.KeyCode);
        // 上下左右キーがすべて同時に押されている状態を検出したら、隠しショートカットとしてゲームを起動する。
        if (pressedKeys.Contains(Keys.Up) && pressedKeys.Contains(Keys.Down) &&
            pressedKeys.Contains(Keys.Left) && pressedKeys.Contains(Keys.Right))
        { pressedKeys.Clear(); LaunchGame(); }

        // Ctrl+Z で元に戻す、Ctrl+Y でやり直し。
        if (e.Control && e.KeyCode == Keys.Z) Undo();
        if (e.Control && e.KeyCode == Keys.Y) Redo();

        // Delete：選んでいる物をまとめて削除（物が無ければ、タイルの選択範囲を空にする）。Esc：選択をすべて外す。
        // 文字や数値を入力しているとき（プロパティ表・数値欄・テキスト欄など）は、その入力のためのキーなので使わない。
        if (!IsTypingInInput())
        {
            if (e.KeyCode == Keys.Delete && !e.Control)
            {
                if (mapCanvas.DeleteSelection()) { e.Handled = true; e.SuppressKeyPress = true; }
            }
            else if (e.KeyCode == Keys.Escape)
            {
                // 「ここからテストプレイ」の場所待ちの最中なら、それをやめて元のツールへ戻す。
                if (mapCanvas.CurrentMode == MapCanvas.EditMode.TestPlay)
                {
                    TsbTool_Click(tsbPen.Checked ? tsbPen : tsbEraser.Checked ? tsbEraser : tsbSelect.Checked ? tsbSelect : tsbFill.Checked ? tsbFill : tsbPen, EventArgs.Empty);
                    ShowStatus("テストプレイの場所選びをやめました。");
                }
                mapCanvas.ClearAllSelection();
            }
        }
    }

    // 文字・数値を入力している途中か（Delete・Esc をキャンバスの操作として使ってよいかの判定）。
    // フォーカスのあるコントロールが、プロパティ表（の中の入力欄）・テキスト欄・数値欄・選択欄なら true。
    private bool IsTypingInInput()
    {
        Control? c = ActiveControl;
        while (c is ContainerControl cc && cc.ActiveControl != null && cc.ActiveControl != c) c = cc.ActiveControl;
        for (Control? p = c; p != null; p = p.Parent)
        {
            if (p is PropertyGrid || p is TextBoxBase || p is NumericUpDown || p is ComboBox) return true;
        }
        return false;
    }
    // キーが離された瞬間に呼ばれる処理。押下中キーの記録から取り除くだけ。
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); pressedKeys.Remove(e.KeyCode); }

    // ===== 初期化 =====
    // フォームが画面に表示される直前に呼ばれる初期化処理。
    // 必要なフォルダの作成、アセット/ステージ一覧の読み込み、初回起動時のガイド表示などをここで行う。
    private void Form1_Load(object? sender, EventArgs e)
    {
        // ステージ保存フォルダがまだ無ければ作成する。
        if (!Directory.Exists(stagesPath)) Directory.CreateDirectory(stagesPath);
        // Feature 3: sound フォルダ（BGM/SEファイルの置き場）を事前に作成しておく。
        // 無い状態でサウンド管理を開くとエラーになる可能性があるため、起動時に必ず用意する。
        Directory.CreateDirectory(Path.Combine(projectRoot, "sound"));
        // assetsフォルダからタイル/敵/ギミック/アイテムなどの定義一式を読み込む。
        assets = AssetDefinitions.LoadFromFolder(assetsPath);
        // 読み込んだアセットをもとに右側パレット（タイル/敵/ギミック/アイテムの一覧）を再構築する。
        RefreshPalette();
        // ステージフォルダの中身を左側のステージ一覧に反映する。
        RefreshStageList();
        // ステージが1つも存在しない場合（初回起動など）は、サンプルとして"stage_01"を自動生成する。
        if (Directory.GetFiles(stagesPath, "*.json").Length == 0) CreateNewStage("stage_01");
        // ゲーム本体(exe)が見つかるかどうかをステータスバーに表示する。
        UpdateStatus();
        // 前回最後に開いていたステージへ戻す（Form1.Ux.cs）。
        RestoreLastStage();
        UpdateCursorLabel();
        // 初回起動時のみ、使い方ガイドを自動的に表示する。
        ShowFirstRunGuideIfNeeded();
    }

    // Feature: UI改善（提案書 MW-1）— 初めて開いたときだけ使い方ガイドを自動表示する。
    // 一度表示したらマーカーファイルを作り、以後は「ヘルプ」メニューから任意で開く形に切り替える。
    private void ShowFirstRunGuideIfNeeded()
    {
        // ガイドを表示済みかどうかを記録するための目印ファイルのパス。
        string marker = Path.Combine(AppPaths.LogsDir, "first_run_guide_shown.flag");
        // 目印ファイルが既に存在する＝表示済みなら、何もせず終了する。
        if (File.Exists(marker)) return;
        // 目印ファイルを作成する（失敗しても致命的ではないので例外は握りつぶす）。
        try { File.WriteAllText(marker, DateTime.Now.ToString("o")); } catch { }
        // 使い方ガイドのダイアログをモーダル表示する。
        new HelpForm().ShowDialog(this);
    }

    // ===== ステージリスト =====
    // stagesフォルダの中身を走査して、左側のステージ一覧リストボックスを最新の状態に更新する。
    private void RefreshStageList()
    {
        lstStages.Items.Clear();
        if (Directory.Exists(stagesPath))
            foreach (var f in Directory.GetFiles(stagesPath, "*.json"))
            {
                var name = Path.GetFileName(f);
                // Feature 4: テストプレイ専用の一時JSON("_test_play.json")は、
                // 実際に編集対象となるステージではないため一覧には表示しない。
                if (name != "_test_play.json")
                    lstStages.Items.Add(name);
            }
        // まだ何も選択されていない状態でリストに項目があれば、先頭を自動選択して即座に編集できるようにする。
        if (lstStages.Items.Count > 0 && lstStages.SelectedIndex < 0)
            lstStages.SelectedIndex = 0;
    }

    // ステージ一覧の選択項目が変わったときに呼ばれる。選択されたファイル名を記録し、その内容を読み込む。
    private void lstStages_SelectedIndexChanged(object? sender, EventArgs e)
    {
        if (lstStages.SelectedItem == null) return;
        currentStageFile = lstStages.SelectedItem.ToString() ?? "";
        LoadCurrentStage();
    }

    // 現在選択されているステージファイルをディスクから読み込み、UI上の各項目（マップ・プレイヤー設定・
    // 編集ツール設定・編集コスト設定など）すべてに反映させる処理。
    private void LoadCurrentStage()
    {
        if (string.IsNullOrEmpty(currentStageFile)) return;
        // 読み込み中フラグを立てる。これにより、この後NumericUpDownやCheckBoxの値を設定しても
        // PlayerSetting_Changed などの変更イベントハンドラ内で「読み込んだ内容を即座に上書き保存する」
        // という無駄な処理が走らないようにする。
        _loading = true;
        try
        {
            // JSONファイルからステージデータ本体を読み込む。
            currentStage = StageData.LoadFromFile(Path.Combine(stagesPath, currentStageFile));
            // Undo/Redo履歴をクリアし、読み込んだ直後の状態を履歴の最初の1件として積む。
            historyMgr.Clear();
            historyMgr.Push(currentStage);

            // マップキャンバスに新しいステージとアセットを渡し、タイルの色情報を再構築してから再描画する。
            mapCanvas.Stage = currentStage;
            mapCanvas.Assets = assets;
            mapCanvas.RefreshTileColors();
            // スクロール位置をステージの左上へリセットする。
            mapCanvas.ScrollX = 0;
            mapCanvas.ScrollY = 0;
            hScrollMap.Value = 0;
            vScrollMap.Value = 0;
            UpdateScrollBars();
            mapCanvas.Invalidate();

            // プレイヤーの開始座標をUIに反映する（マップ範囲外の値が入っていた場合に備えてクランプする）。
            numStartX.Value = Math.Clamp((decimal)currentStage.PlayerStartX, 0, 9999);
            numStartY.Value = Math.Clamp((decimal)currentStage.PlayerStartY, 0, 9999);
            // プレイヤーが使えるアクション（2段ジャンプ・ダッシュ・火の玉・飛行）のチェック状態を反映する。
            chkDoubleJump.Checked = currentStage.Capabilities.canDoubleJump;
            chkDash.Checked = currentStage.Capabilities.canDash;
            chkFireball.Checked = currentStage.Capabilities.canShootFireball;
            chkFly.Checked = currentStage.Capabilities.canFly;
            // ジャンプ力・移動速度の数値を反映する（想定される範囲内にクランプしてから設定）。
            numJumpPower.Value = Math.Clamp(currentStage.Capabilities.baseJumpPower, -30, 0);
            numSpeed.Value = (decimal)Math.Clamp(currentStage.Capabilities.baseSpeed, 0.5f, 20f);

            // 編集ツール（巻き戻し/一時停止/早送り/画面エフェクト/オブジェクト編集）の許可設定を反映する。
            chkEditRewind.Checked = currentStage.EditTools.rewindEnabled;
            chkEditPause.Checked = currentStage.EditTools.pauseEnabled;
            chkEditFastForward.Checked = currentStage.EditTools.fastForwardEnabled;
            chkEditScreenFx.Checked = currentStage.EditTools.screenEffectEnabled;
            chkEditObjectEdit.Checked = currentStage.EditTools.objectEditEnabled;
            chkEditCut.Checked = currentStage.EditTools.cutEnabled;
            // 「個別オブジェクト編集」の中で使える操作（並びは Designer の chkObjOps と同じ）
            {
                var o = currentStage.ObjectOps;
                bool[] v = { o.move, o.scale, o.rotate, o.flip, o.pause, o.rewind, o.speed, o.layer, o.look, o.reset };
                for (int i = 0; i < chkObjOps.Length; i++)
                {
                    chkObjOps[i].Checked = v[i];
                    chkObjOps[i].Enabled = chkEditObjectEdit.Checked; // 親が禁止なら灰色
                }
            }

            // 編集コスト（ゲージの最大値・自然回復・各操作ごとの消費量）の数値を反映する。
            numEditMaxCost.Value = (decimal)Math.Clamp(currentStage.EditCost.maxCost, 0, 999);
            numEditRegen.Value = (decimal)Math.Clamp(currentStage.EditCost.regenPerSec, 0, 999);
            numEditDrainRewind.Value = (decimal)Math.Clamp(currentStage.EditCost.drainRewindPerSec, 0, 999);
            numEditDrainPause.Value = (decimal)Math.Clamp(currentStage.EditCost.drainPausePerSec, 0, 999);
            numEditDrainFF.Value = (decimal)Math.Clamp(currentStage.EditCost.drainFastForwardPerSec, 0, 999);
            numEditDrainScreenFx.Value = (decimal)Math.Clamp(currentStage.EditCost.drainScreenEffectPerSec, 0, 999);
            numEditFlatColorCycle.Value = (decimal)Math.Clamp(currentStage.EditCost.flatColorCycle, 0, 999);
            numEditFlatMenuToggle.Value = (decimal)Math.Clamp(currentStage.EditCost.flatMenuToggle, 0, 999);
            numEditFlatSpeedChange.Value = (decimal)Math.Clamp(currentStage.EditCost.flatSpeedChange, 0, 999);
            numEditFlatDirectionFlip.Value = (decimal)Math.Clamp(currentStage.EditCost.flatDirectionFlip, 0, 999);
            numEditFlatResetAll.Value = (decimal)Math.Clamp(currentStage.EditCost.flatResetAll, 0, 999);
            numEditFlatCutCreate.Value = (decimal)Math.Clamp(currentStage.EditCost.flatCutCreate, 0, 999);
            numEditCutPerTile.Value = (decimal)Math.Clamp(currentStage.EditCost.cutCostPerTile, 0, 999);

            // マップサイズ（幅・高さ）の数値を反映する。
            numMapW.Value = currentStage.MapW;
            numMapH.Value = currentStage.MapH;

            // 配置済みイベント一覧（右パネルの「イベント」）と、画面上部の情報バー（ステージ名・サイズ・配置数）を最新の内容に更新する。
            RefreshPlacedEvents();
        }
        // 読み込み処理が終わったら（例外が出た場合も含めて）必ず読み込み中フラグを下ろす。
        finally { _loading = false; }
    }

    // ===== スクロールバー =====
    // マップのサイズとキャンバスの表示領域サイズから、スクロールバーの可動範囲（Maximum）を計算し直す処理。
    private void UpdateScrollBars()
    {
        if (currentStage == null) return;
        // マップ全体のピクセルサイズからキャンバスの表示サイズを引いた分だけスクロールできればよい。
        // 端に少し余裕(+50)を持たせて、マップの右端・下端がキャンバスちょうどに来ても窮屈にならないようにしている。
        int maxX = Math.Max(0, currentStage.MapW * mapCanvas.TileSize - mapCanvas.Width + 50);
        int maxY = Math.Max(0, currentStage.MapH * mapCanvas.TileSize - mapCanvas.Height + 50);
        hScrollMap.Maximum = maxX + hScrollMap.LargeChange;
        vScrollMap.Maximum = maxY + vScrollMap.LargeChange;
        // マップサイズが縮小された場合など、現在のスクロール位置が新しい可動範囲を超えていたら丸め込む。
        hScrollMap.Value = Math.Min(hScrollMap.Value, maxX);
        vScrollMap.Value = Math.Min(vScrollMap.Value, maxY);
    }

    // 水平スクロールバーが操作されたら、キャンバスのスクロール位置に反映して再描画する。
    private void hScrollMap_Scroll(object? sender, ScrollEventArgs e)
    { mapCanvas.ScrollX = e.NewValue; mapCanvas.Invalidate(); }

    // 垂直スクロールバーが操作されたら、キャンバスのスクロール位置に反映して再描画する。
    private void vScrollMap_Scroll(object? sender, ScrollEventArgs e)
    { mapCanvas.ScrollY = e.NewValue; mapCanvas.Invalidate(); }

    // ===== パレット（タイル・敵・ギミック・アイテム）=====
    // アセット定義（assets）の内容をもとに、右側パネルの3つの一覧（タイル／配置対象／イベント）を作り直す処理。
    // アセット管理画面で追加/変更/削除が行われた後にも呼ばれる。
    // 絵を差し替えた直後でも古い絵が残らないよう、サムネイルの記憶はここで必ず捨てる。
    private void RefreshPalette()
    {
        thumbs.Clear();
        tilePanel.Bind(assets, thumbs, mapCanvas.SelectedTileId);
        placePanel.Bind(assets, thumbs);
        eventsPanel.Bind(assets, thumbs);
    }

    // タイルのカードが選ばれたときの処理。選ばれたタイルを「現在選択中のタイル」に設定する。
    private void TilePanel_TilePicked(int id)
    {
        // 現在アクティブなレイヤーモードを保持しつつタイル選択。
        // 遠景/近景レイヤー編集中にタイルを選んでも、その専用レイヤーへの配置モードを維持し、
        // それ以外（メインレイヤー編集中など）の場合のみ通常のTileモードに切り替える。
        // フィルのとき、およびタイルの選択範囲があるときの「選択」ツールは、ツールを切り替えない
        // （範囲を作ってからタイルを選び、「選択範囲を塗る」を押す使い方を、パレットを触っただけで壊さないため）。
        bool keepTool = mapCanvas.CurrentMode == MapCanvas.EditMode.Fill
                     || (mapCanvas.CurrentMode == MapCanvas.EditMode.Select && mapCanvas.HasTileSelection);
        if (!keepTool &&
            mapCanvas.CurrentMode != MapCanvas.EditMode.DecoLayerBack &&
            mapCanvas.CurrentMode != MapCanvas.EditMode.DecoLayerFront)
            mapCanvas.CurrentMode = MapCanvas.EditMode.Tile;
        mapCanvas.SelectedTileId = id;
        // パレットからタイルを選んだので、ツールバー側の表示も必ず「ペン」に同期させる（下記コメント参照）。
        if (!keepTool) SyncToolButtonsToPen();
        UpdateLayerInfo();
    }

    // Feature: UI改善（友人フィードバック対応）— 行・列数を数値指定して矩形範囲を一括でタイル埋めする。
    // 1マスずつクリックして塗るのが手間だという友人からのフィードバックを受けて追加した機能。
    private void BtnBulkFill_Click(object? sender, EventArgs e)
    {
        if (currentStage == null) { MessageBox.Show("先にステージを選択してください。"); return; }

        // 現在編集中のレイヤー（遠景/メイン/近景）に応じて、書き込み先の2次元配列を選ぶ。
        int[,] targetLayer = mapCanvas.CurrentMode switch
        {
            MapCanvas.EditMode.DecoLayerBack => currentStage.DecoLayerBack,
            MapCanvas.EditMode.DecoLayerFront => currentStage.DecoLayerFront,
            _ => currentStage.Map
        };

        // 開始行/開始列・行数/列数を入力させる専用ダイアログを表示する。キャンセルされたら何もしない。
        using var form = new BulkTileFillForm(currentStage.MapW, currentStage.MapH);
        if (form.ShowDialog() != DialogResult.OK) return;

        // 指定された矩形範囲がマップサイズをはみ出さないように、終了位置をマップの端でクランプする。
        int rEnd = Math.Min(currentStage.MapH, form.StartRow + form.RowCount);
        int cEnd = Math.Min(currentStage.MapW, form.StartCol + form.ColCount);
        // 範囲内のすべてのマスに、現在選択中のタイルIDを敷き詰める。
        for (int r = form.StartRow; r < rEnd; r++)
            for (int c = form.StartCol; c < cEnd; c++)
                targetLayer[r, c] = mapCanvas.SelectedTileId;

        mapCanvas.Invalidate();
        SaveCurrentStage();
    }

    // 「配置対象」のカードが選ばれたときの処理。選ばれた敵・ギミック・アイテムを「マップに配置するアセット」にする。
    // 敵・ギミック・アイテムは同時に1種類しか配置できない（パネル側が1つしか選ばせない）。
    private void PlacePanel_AssetPicked(AssetKind kind, string id)
    {
        mapCanvas.CurrentMode = kind switch
        {
            AssetKind.Enemy => MapCanvas.EditMode.Enemy,
            AssetKind.Gimmick => MapCanvas.EditMode.Gimmick,
            _ => MapCanvas.EditMode.Item,
        };
        mapCanvas.SelectedAssetId = id;
        SyncToolButtonsToPen();
        UpdateLayerInfo();
    }

    // 「配置対象」で選択を解除したときの処理。置くモードを抜けて、選択モードへ戻す。
    private void PlacePanel_PickCleared()
    {
        mapCanvas.SelectedAssetId = null;
        if (mapCanvas.CurrentMode is MapCanvas.EditMode.Enemy or MapCanvas.EditMode.Gimmick or MapCanvas.EditMode.Item)
            mapCanvas.CurrentMode = MapCanvas.EditMode.Select;
        tsbPen.Checked = false; tsbEraser.Checked = false; tsbFill.Checked = false;
        tsbSelect.Checked = true;
        UpdateLayerInfo();
    }

    // ===== Undo / Redo =====
    // 直前の編集操作を取り消し、履歴上の1つ前の状態にステージを戻す。
    private void Undo()
    {
        if (historyMgr.CanUndo)
        {
            currentStage = historyMgr.Undo();
            mapCanvas.Stage = currentStage;
            mapCanvas.Invalidate();
            SyncStartFieldsFromStage(); // 戻した状態の開始位置を、左パネルの数値にも映す
            // 取り消した後の状態をファイルにも保存し、イベント一覧の表示も最新化する。
            SaveCurrentStage();
            RefreshPlacedEvents();
        }
    }

    // Undoで取り消した操作をもう一度やり直し、履歴上の1つ先の状態にステージを進める。
    private void Redo()
    {
        if (historyMgr.CanRedo)
        {
            currentStage = historyMgr.Redo();
            mapCanvas.Stage = currentStage;
            mapCanvas.Invalidate();
            SyncStartFieldsFromStage(); // 戻した状態の開始位置を、左パネルの数値にも映す
            SaveCurrentStage();
            RefreshPlacedEvents();
        }
    }

    // ===== ツールバー・レイヤー =====
    // レイヤー切り替えボタン（Layer1〜4）がクリックされたときの処理。
    // クリックされたボタンだけをチェック状態にし、対応する編集モードとパレットタブに切り替える。
    private void TsbLayer_Click(object? sender, EventArgs e)
    {
        // 4つのレイヤーボタンは排他的に1つだけチェックされる（ラジオボタンのような挙動）。
        tsbLayer1.Checked = sender == tsbLayer1;
        tsbLayer2.Checked = sender == tsbLayer2;
        tsbLayer3.Checked = sender == tsbLayer3;
        tsbLayer4.Checked = sender == tsbLayer4;

        // フィル・範囲選択（タイルの塗りつぶし）が効く層。Layer 4（イベント）のときはメイン層
        mapCanvas.FillLayer = tsbLayer1.Checked ? MapCanvas.TileLayer.Back
                            : tsbLayer3.Checked ? MapCanvas.TileLayer.Front
                            : MapCanvas.TileLayer.Main;
        // 消しゴム・選択・フィルを使っている間は、層を切り替えてもそのツールのままにする
        // （以前は層ボタンを押すと編集モードだけがペンに戻り、ツールバーの表示と食い違っていた）。
        bool toolActive = !tsbPen.Checked;

        // 選ばれたレイヤーに応じてキャンバスの編集モードを切り替え、右側パレットも対応するタブへ切り替える。
        if (tsbLayer1.Checked) { if (!toolActive) mapCanvas.CurrentMode = MapCanvas.EditMode.DecoLayerBack; tabRight.SelectedTab = tabTilePalette; }
        else if (tsbLayer2.Checked) { if (!toolActive) mapCanvas.CurrentMode = MapCanvas.EditMode.Tile; tabRight.SelectedTab = tabTilePalette; }
        else if (tsbLayer3.Checked) { if (!toolActive) mapCanvas.CurrentMode = MapCanvas.EditMode.DecoLayerFront; tabRight.SelectedTab = tabTilePalette; }
        else if (tsbLayer4.Checked)
        {
            // イベントモード時はイベント配置パレットを表示し、
            // ラジオボタン/敵・ギミック・アイテムの選択状態から実際のサブモードを決定し直す。
            tabRight.SelectedTab = tabEventPalette;
            if (!toolActive) UpdateEventModeSubTool();
        }
        UpdateLayerInfo();
        mapCanvas.Invalidate();
    }

    // ツールバーのペン/消しゴム/選択ボタンがクリックされたときの処理。
    private void TsbTool_Click(object? sender, EventArgs e)
    {
        // 4つのツールボタンも排他的に1つだけチェックされる。
        tsbPen.Checked = sender == tsbPen;
        tsbEraser.Checked = sender == tsbEraser;
        tsbSelect.Checked = sender == tsbSelect;
        tsbFill.Checked = sender == tsbFill;

        if (tsbEraser.Checked) mapCanvas.CurrentMode = MapCanvas.EditMode.Eraser;
        else if (tsbSelect.Checked) mapCanvas.CurrentMode = MapCanvas.EditMode.Select;
        else if (tsbFill.Checked) mapCanvas.CurrentMode = MapCanvas.EditMode.Fill;
        else if (tsbPen.Checked)
        {
            // ペンに戻す際、現在チェックされているレイヤーボタンを再度クリックしたのと同じ処理を呼び出し、
            // そのレイヤーに応じた編集モード（タイル/遠景/近景/イベント）に戻す。
            TsbLayer_Click(tsbLayer1.Checked ? tsbLayer1 : (tsbLayer2.Checked ? tsbLayer2 : (tsbLayer3.Checked ? tsbLayer3 : tsbLayer4)), EventArgs.Empty);
        }
        UpdateLayerInfo();
    }

    // Bugfix: タイル/敵/ギミック/アイテムをパレットから選ぶと mapCanvas.CurrentMode が
    // 配置モードへ強制的に切り替わる（TilePanel_TilePicked・PlacePanel_AssetPicked）が、
    // ツールバーの 消しゴム/選択 ボタンはチェックされたまま残っていた。そのため「消しゴムを選んだのに
    // パレットを触った後クリックすると消えずに置かれる（＝消しゴムが効かないように見える）」という
    // 状態不整合が発生していた。パレット選択時は必ずペンツールへ表示上も同期させる。
    private void SyncToolButtonsToPen()
    {
        tsbPen.Checked = true;
        tsbEraser.Checked = false;
        tsbSelect.Checked = false;
        tsbFill.Checked = false;
    }

    // 「選択範囲を塗る」ボタン。「選択」ツールのドラッグで作った範囲を、いま選んでいるタイルで塗りつぶす。
    private void TsbFillSel_Click(object? sender, EventArgs e)
    {
        if (!mapCanvas.FillTileSelection())
            ShowStatus("先に「選択」ツール（V）で、何も無い所からドラッグして範囲を作ってください。", warn: true);
    }

    // イベントパレット内のラジオボタン（トリガー/開始位置/ゴール）の選択状態が変わったときの処理。
    // 現在Layer4（イベントレイヤー）が選択されている場合のみ、実際の編集モードに反映する。


    // イベントレイヤー(Layer4)内で、具体的にどの種類のイベントを配置するモードにするかを、
    // ラジオボタンおよび敵/ギミック/アイテムリストの選択状態から総合的に判定して設定する。
    private void UpdateEventModeSubTool()
    {
        // 優先順位: 敵選択中 → ギミック選択中 → アイテム選択中。
        // どれにも該当しなければ「選択モード」をデフォルトとする。
        // （トリガー・開始位置・ゴールは、ステージ上の右クリック／右ドラッグで作るので、左クリックのモードには無い）
        if (placePanel.Current is { } cur)
        {
            mapCanvas.SelectedAssetId = cur.id;
            mapCanvas.CurrentMode = cur.kind switch
            {
                AssetKind.Enemy => MapCanvas.EditMode.Enemy,
                AssetKind.Gimmick => MapCanvas.EditMode.Gimmick,
                _ => MapCanvas.EditMode.Item,
            };
        }
        else mapCanvas.CurrentMode = MapCanvas.EditMode.Select; // デフォルト
        UpdateLayerInfo();
    }

    // ===== 配置済みイベントリスト (Layer 4) =====
    // 現在のステージの置いた物（スタート/ゴール/トリガー/敵/ギミック/アイテム）を、右パネルの「イベント」タブへ映し直す。
    // 以前は読み込み・元に戻す・やり直しのときしか呼ばれず、物を置いたり消したりしても一覧が古いままだった。
    // いまは、編集が1回終わるたび・プロパティ表で値を変えるたび・トリガーを編集するたびに呼ぶ。
    private void RefreshPlacedEvents()
    {
        eventsPanel.SetStage(currentStage);
        // マップで選んでいる物は、作り直したあとも一覧で強調したままにする。
        eventsPanel.SetSelection(mapCanvas.SelectedObjects);
        UpdateStageSummary();
    }

    // 画面上部の情報バー（ステージ名・大きさ・置いた数）を更新する。
    private void UpdateStageSummary()
    {
        if (currentStage == null) return;
        // 拡張子（.json）は出さない。数は「・」で区切って、ふつうの文として読めるようにする。
        string name = Path.GetFileNameWithoutExtension(currentStageFile);
        lblCurrentStage.Text = $"{name}　　{currentStage.MapW}×{currentStage.MapH} マス　　敵 {currentStage.Enemies.Count}・ギミック {currentStage.Gimmicks.Count}・アイテム {currentStage.Items.Count}・トリガー {currentStage.Triggers.Count}";
        // ウィンドウのタイトルにも、いま開いているステージ名を出す（タスクバーで見分けられるように）。
        Text = $"{name} — Lab Editor";
    }

    // イベントリストの項目が1回クリックされたとき。マップをその物へ飛ばして選択する
    // (MZの「リスト選択で該当イベントの編集画面に直接ジャンプ」に相当)。
    // target : 配置物そのもの。スタート／ゴールは "START" / "GOAL" の文字列。
    private void EventsPanel_ItemPicked(object target)
    {
        if (currentStage == null) return;
        switch (target)
        {
            case "START":
                // スタート位置には実オブジェクトが無いので target は null のまま座標だけ渡す。
                SelectAndScrollTo(null, currentStage.PlayerStartX, currentStage.PlayerStartY);
                break;
            case "GOAL":
                if (currentStage.GoalX >= 0) SelectAndScrollTo(null, currentStage.GoalX, currentStage.GoalY);
                break;
            case EventTrigger t: SelectAndScrollTo(t, t.x, t.y); break;
            case PlacedEnemy en: SelectAndScrollTo(en, en.X, en.Y); break;
            case PlacedGimmick g: SelectAndScrollTo(g, g.X, g.Y); break;
            case PlacedItem it: SelectAndScrollTo(it, it.X, it.Y); break;
        }
        UpdateInspectorTitle();
    }

    // イベントリストの項目がダブルクリック（Enter）されたとき。トリガーだけは、編集画面も開く。
    private void EventsPanel_ItemActivated(object target)
    {
        EventsPanel_ItemPicked(target);
        if (target is EventTrigger t) OpenTriggerEditor(t);
    }

    // イベントリストからの削除。マップ側の「選んだ物を削除」と同じ処理を通すので、保存・元に戻す履歴・一覧の更新まで一度に行われる。
    private void EventsPanel_DeleteRequested(object target)
    {
        if (target is string) return;     // スタート・ゴールは消せない
        mapCanvas.SelectedObject = target;
        mapCanvas.DeleteSelection();
    }

    // キャンバス上の指定オブジェクトへスクロールして選択状態にする。
    // target : プロパティグリッドとキャンバスの選択状態に反映するオブジェクト（スタート/ゴールの場合はnull）。
    // worldX/worldY : ゲーム内座標系での目標位置。
    private void SelectAndScrollTo(object? target, float worldX, float worldY)
    {
        if (currentStage == null) return;
        // ゲーム内座標系（GAME_TILE単位）からエディタの描画座標系（TILE_SIZE単位）へ変換するための倍率。
        float scale = (float)mapCanvas.TileSize / MapCanvas.GAME_TILE;
        int px = (int)(worldX * scale);
        int py = (int)(worldY * scale);

        // 対象がキャンバスのちょうど中央に来るようなスクロール位置を計算し、マップ範囲外に出ないようクランプする。
        int maxX = Math.Max(0, currentStage.MapW * mapCanvas.TileSize - mapCanvas.Width + 50);
        int maxY = Math.Max(0, currentStage.MapH * mapCanvas.TileSize - mapCanvas.Height + 50);
        int scrollX = Math.Clamp(px - mapCanvas.Width / 2, 0, maxX);
        int scrollY = Math.Clamp(py - mapCanvas.Height / 2, 0, maxY);

        // キャンバスの選択オブジェクトとスクロール位置を更新し、スクロールバーのつまみ位置も揃える。
        mapCanvas.SelectedObject = target;
        mapCanvas.ScrollX = scrollX;
        mapCanvas.ScrollY = scrollY;
        UpdateScrollBars();
        hScrollMap.Value = Math.Min(scrollX, hScrollMap.Maximum);
        vScrollMap.Value = Math.Min(scrollY, vScrollMap.Maximum);
        // プロパティグリッドにも同じオブジェクトを表示し、その場でプロパティを編集できるようにする。
        propertyGrid.SelectedObject = target;
        mapCanvas.Invalidate();
    }

    // フィル・範囲塗りつぶしの対象の層の名前（情報ラベル用）
    private string FillLayerLabel() => mapCanvas.FillLayer switch
    {
        MapCanvas.TileLayer.Back => "遠景",
        MapCanvas.TileLayer.Front => "近景",
        _ => "地形",
    };

    // 現在の編集モードに応じて、画面上部のレイヤー情報ラベル（lblLayerInfo）の文言を切り替える。
    private void UpdateLayerInfo()
    {
        lblLayerInfo.Text = mapCanvas.CurrentMode switch
        {
            MapCanvas.EditMode.DecoLayerBack => "遠景 ・ ペン",
            MapCanvas.EditMode.Tile => "地形 ・ ペン",
            MapCanvas.EditMode.DecoLayerFront => "近景 ・ ペン",
            MapCanvas.EditMode.Trigger => "トリガー ・ ドラッグで範囲",
            MapCanvas.EditMode.PlayerStart => "開始位置を置く",
            MapCanvas.EditMode.Goal => "ゴールを置く",
            MapCanvas.EditMode.Enemy => "配置物 ・ 敵を置く",
            MapCanvas.EditMode.Gimmick => "配置物 ・ ギミックを置く",
            MapCanvas.EditMode.Item => "配置物 ・ アイテムを置く",
            MapCanvas.EditMode.TestPlay => "クリックした場所からテストプレイ（Esc でやめる）",
            MapCanvas.EditMode.Fill => FillLayerLabel() + " ・ 塗りつぶし",
            MapCanvas.EditMode.Select => FillLayerLabel() + " ・ 選択",
            _ => "消しゴム"
        };
    }

    // ===== プロパティ =====
    // キャンバス上でオブジェクトが選択されたときに呼ばれる。プロパティグリッドに選択中オブジェクトを表示する。
    // 複数選択のとき、IDを変えられないようにするために、選んだ時点のIDを覚えておく（プロパティ表で全員が同じIDになるのを防ぐ）
    private readonly Dictionary<object, string> _multiIds = new();

    private void mapCanvas_ObjectSelected(object? sender, EventArgs e)
    {
        var sel = mapCanvas.SelectedObjects;
        _multiIds.Clear();
        // マップで選んだ物を、右パネルのイベントリストでも強調し、プロパティ表の見出しも合わせる。
        eventsPanel.SetSelection(sel);
        UpdateInspectorTitle();
        if (sel.Count == 0)
        {
            propertyGrid.SelectedObject = null;
        }
        else if (sel.Count == 1)
        {
            // トリガーは座標や種別以外に多くの設定項目を持ち、専用の編集ダイアログがある。
            // 以前は選んだだけでダイアログが開いたが、範囲選択などの邪魔になるため、右クリックメニュー「トリガーを編集...」
            // （またはイベント一覧のダブルクリック）から開くようにした。
            propertyGrid.SelectedObject = sel[0];
        }
        else
        {
            // 複数選択：同じ種類だけを選んでいるときは、プロパティ表で値をまとめて編集できる。
            // 種類が混ざっているときは、共通でない項目が出せないので何も出さない（右クリックの同時編集メニューを使う）。
            var t0 = sel[0].GetType();
            if (sel.All(o => o.GetType() == t0))
            {
                foreach (var o in sel) _multiIds[o] = GetPlacedId(o);
                propertyGrid.SelectedObjects = sel.ToArray();
            }
            else
            {
                propertyGrid.SelectedObject = null;
            }
            ShowStatus($"{sel.Count}個を選択中　ドラッグで移動・Delete で削除・右クリックでまとめて編集");
        }
    }

    // プロパティ表の上の見出しを、いま選んでいる物に合わせる（「👾 ドッスン（敵）」のように、名前と種類を出す）。
    private void UpdateInspectorTitle()
    {
        var sel = mapCanvas.SelectedObjects;
        if (sel.Count == 0) { lblInspector.Text = "プロパティ — 何も選んでいません"; return; }
        if (sel.Count > 1) { lblInspector.Text = $"プロパティ — {sel.Count}個を選択中"; return; }
        lblInspector.Text = sel[0] switch
        {
            PlacedEnemy e => $"👾 {assets.Enemies.FirstOrDefault(d => d.id == e.Id)?.name ?? e.Id}（敵）",
            PlacedGimmick g => $"🔧 {assets.Gimmicks.FirstOrDefault(d => d.id == g.Id)?.name ?? g.Id}（ギミック）",
            PlacedItem i => $"💎 {assets.Items.FirstOrDefault(d => d.id == i.Id)?.name ?? i.Id}（アイテム）",
            EventTrigger t => $"⚡ {t.id}（トリガー）",
            _ => "プロパティ",
        };
    }

    // 配置物のID（敵・ギミック・アイテム）。それ以外は空
    private static string GetPlacedId(object o) => o switch
    {
        PlacedEnemy e => e.Id, PlacedGimmick g => g.Id, PlacedItem i => i.Id, _ => "",
    };
    private static void SetPlacedId(object o, string id)
    {
        switch (o)
        {
            case PlacedEnemy e: e.Id = id; break;
            case PlacedGimmick g: g.Id = id; break;
            case PlacedItem i: i.Id = id; break;
        }
    }

    // プロパティ表で値が変わったとき。保存と「元に戻す」への登録をする。
    // 複数選択中に ID を変えようとしたら、全員が同じ種類になってしまうので、元に戻す。
    private void PropertyGrid_PropertyValueChanged(object? s, PropertyValueChangedEventArgs e)
    {
        if (mapCanvas.SelectedObjects.Count > 1 && e.ChangedItem?.PropertyDescriptor?.Name == "Id")
        {
            foreach (var o in mapCanvas.SelectedObjects)
                if (_multiIds.TryGetValue(o, out var id)) SetPlacedId(o, id);
            propertyGrid.Refresh();
            ShowStatus("複数を選んでいる間は、IDを変えられません。", warn: true);
            return;
        }
        mapCanvas.Invalidate();
        if (currentStage != null)
        {
            // マップ上で開始位置を動かした（ドラッグ・右クリック）ときは、左パネルの数値も合わせてから保存する。
            // 保存は左パネルの数値を正として書き出すので、合わせないと動かした位置が元に戻ってしまっていた。
            SyncStartFieldsFromStage();
            SaveCurrentStage();
            historyMgr.Push(currentStage);
        }
        // ID・座標が変わると一覧の表示も変わる。
        RefreshPlacedEvents();
        UpdateInspectorTitle();
    }

    // StageModified はドラッグ中のタイル1マスごとに何度も発火するため、
    // ここでは即時保存せずキャンバスの再描画のみ行う（保存はストローク完了時の EditCompleted にまとめる）。
    // つまり、このイベントハンドラは意図的に「何もしない」実装になっている（過剰な保存でパフォーマンスが落ちるのを防ぐため）。
    private void mapCanvas_StageModified(object? sender, EventArgs e) { }

    // 1回分の編集操作（例: ドラッグでのタイル塗り一連の動作）が完了したときに呼ばれる。
    // ここでファイルへの保存とUndo履歴への追加をまとめて行う。
    private void mapCanvas_EditCompleted(object? sender, EventArgs e)
    {
        if (currentStage != null)
        {
            // マップ上で開始位置を動かした（ドラッグ・右クリック）ときは、左パネルの数値も合わせてから保存する。
            // 保存は左パネルの数値を正として書き出すので、合わせないと動かした位置が元に戻ってしまっていた。
            SyncStartFieldsFromStage();
            SaveCurrentStage();
            historyMgr.Push(currentStage);
        }
        // 置く・消す・動かすなどで配置物が変わったので、右パネルのイベントリストも最新にする。
        RefreshPlacedEvents();
        UpdateInspectorTitle();
    }

    // Feature 4: ここからプレイ （マップクリックでテストプレイ開始位置確定）。
    // 「テストプレイ」モード中にマップ上をクリックすると、そのクリック位置を開始位置とした
    // 一時ステージを作成し、実際にそこからゲームを起動して動作確認できるようにする機能。
    private void mapCanvas_TestPlayClicked(object? sender, (float wx, float wy) pos)
    {
        if (currentStage == null) return;
        // テストプレイモードを解除して通常モードへ戻す（クリック1回で自動的にLayer2/ペンモードに復帰させる）。
        tsbLayer2.Checked = true;
        TsbLayer_Click(tsbLayer2, EventArgs.Empty);

        // 一時JSONを生成して起動。
        try
        {
            SaveCurrentStage(); // まず現在の編集内容を通常のステージファイルとして保存しておく。
            // 本来のステージファイルとは別に、開始位置だけクリックした座標に差し替えた一時ファイルを書き出す。
            currentStage.SaveAsTestPlay(testPlayJsonPath, pos.wx, pos.wy);
            LaunchGameWithFile("_test_play.json");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"テストプレイの準備に失敗しました:\n{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Feature 5: トリガー矩形が確定された時（キャンバス上でドラッグしてトリガーの範囲を描き終えたタイミング）。
    private void mapCanvas_TriggerPlaced(object? sender, EventTrigger trigger)
    {
        // 新規トリガーとしてイベントエディタを開く。
        OpenTriggerEditor(trigger, isNew: true);
    }

    // トリガー編集画面などで「ジャンプ先ステージ」を選ばせるための、テスト用一時ファイルを除いたステージ名一覧を返す。
    private List<string> GetStageFileNames()
    {
        if (!Directory.Exists(stagesPath)) return new List<string>();
        return Directory.GetFiles(stagesPath, "*.json")
            .Select(Path.GetFileName)
            .Where(n => n != null && n != "_test_play.json")
            .Select(n => n!)
            .ToList();
    }

    // トリガー（イベント）の編集ダイアログを開く。
    // trigger : 編集対象のトリガー（新規作成時は仮のデータが渡ってくる）。
    // isNew   : 新規作成中なら true、既存トリガーの編集なら false。
    private void OpenTriggerEditor(EventTrigger trigger, bool isNew = false)
    {
        var form = new EventEditorForm(trigger, assets, GetStageFileNames());
        if (form.ShowDialog() == DialogResult.OK)
        {
            if (isNew && currentStage != null)
            {
                // 新規作成の場合は、編集結果をそのままトリガー一覧に追加する。
                currentStage.Triggers.Add(form.ResultTrigger);
            }
            else if (!isNew && currentStage != null)
            {
                // 既存トリガーを更新。同じidを持つ要素を探して置き換える。
                var idx = currentStage.Triggers.FindIndex(t => t.id == trigger.id);
                if (idx >= 0) currentStage.Triggers[idx] = form.ResultTrigger;
            }
            SaveCurrentStage();
            mapCanvas.Invalidate();
            RefreshPlacedEvents();
        }
        else if (!isNew)
        {
            // キャンセル時 — 既存トリガーの編集をキャンセルした場合は、削除するかどうかを確認する。
            // （新規作成をキャンセルした場合は、そもそもまだ何も追加されていないのでこの確認は不要＝isNewの時は素通り）
            if (MessageBox.Show("このトリガーを削除しますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                currentStage?.Triggers.RemoveAll(t => t.id == trigger.id);
                SaveCurrentStage();
                mapCanvas.Invalidate();
                RefreshPlacedEvents();
            }
        }
    }

    // ===== プレイヤー設定変更 =====
    // プレイヤー開始座標・アクション許可・ジャンプ力・速度など、左パネルの各種設定値が変更されたときに呼ばれる。
    // ステージ読み込み中（_loading中）に発生した変更イベントは無視し、それ以外は変更のたびに即座に保存する。
    private void PlayerSetting_Changed(object? sender, EventArgs e)
    {
        if (_loading || currentStage == null) return;
        SaveCurrentStage();
        mapCanvas.Invalidate(); // 開始位置の数値を変えたら、マップの P の印もすぐ動かす
    }

    // ===== 保存 =====
    // 現在UIに表示されている各種設定値をすべて currentStage に書き戻し、ステージファイルとして保存する。
    private void SaveCurrentStage()
    {
        if (currentStage == null || string.IsNullOrEmpty(currentStageFile)) return;

        // プレイヤーの開始座標をUIの数値からステージデータへ書き戻す。
        currentStage.PlayerStartX = (float)numStartX.Value;
        currentStage.PlayerStartY = (float)numStartY.Value;
        // プレイヤーが使えるアクション（2段ジャンプ・ダッシュ・火の玉・飛行）のチェック状態を書き戻す。
        currentStage.Capabilities.canDoubleJump = chkDoubleJump.Checked;
        currentStage.Capabilities.canDash = chkDash.Checked;
        currentStage.Capabilities.canShootFireball = chkFireball.Checked;
        currentStage.Capabilities.canFly = chkFly.Checked;
        // ジャンプ力・移動速度の数値を書き戻す。
        currentStage.Capabilities.baseJumpPower = (int)numJumpPower.Value;
        currentStage.Capabilities.baseSpeed = (float)numSpeed.Value;

        // 編集ツール（巻き戻し/一時停止/早送り/画面エフェクト/オブジェクト編集）の許可設定を書き戻す。
        currentStage.EditTools.rewindEnabled = chkEditRewind.Checked;
        currentStage.EditTools.pauseEnabled = chkEditPause.Checked;
        currentStage.EditTools.fastForwardEnabled = chkEditFastForward.Checked;
        currentStage.EditTools.screenEffectEnabled = chkEditScreenFx.Checked;
        currentStage.EditTools.objectEditEnabled = chkEditObjectEdit.Checked;
        currentStage.EditTools.cutEnabled = chkEditCut.Checked;
        // 「個別オブジェクト編集」の中で使える操作を書き戻す（並びは Designer の chkObjOps と同じ）
        currentStage.ObjectOps = new ObjectEditOps
        {
            move = chkObjOps[0].Checked, scale = chkObjOps[1].Checked, rotate = chkObjOps[2].Checked,
            flip = chkObjOps[3].Checked, pause = chkObjOps[4].Checked, rewind = chkObjOps[5].Checked,
            speed = chkObjOps[6].Checked, layer = chkObjOps[7].Checked, look = chkObjOps[8].Checked,
            reset = chkObjOps[9].Checked,
        };

        // 編集コストゲージの最大値・自然回復量・各操作の消費量（秒あたり／1回あたり）を書き戻す。
        currentStage.EditCost.maxCost = (float)numEditMaxCost.Value;
        currentStage.EditCost.regenPerSec = (float)numEditRegen.Value;
        currentStage.EditCost.drainRewindPerSec = (float)numEditDrainRewind.Value;
        currentStage.EditCost.drainPausePerSec = (float)numEditDrainPause.Value;
        currentStage.EditCost.drainFastForwardPerSec = (float)numEditDrainFF.Value;
        currentStage.EditCost.drainScreenEffectPerSec = (float)numEditDrainScreenFx.Value;
        currentStage.EditCost.flatColorCycle = (float)numEditFlatColorCycle.Value;
        currentStage.EditCost.flatMenuToggle = (float)numEditFlatMenuToggle.Value;
        currentStage.EditCost.flatSpeedChange = (float)numEditFlatSpeedChange.Value;
        currentStage.EditCost.flatDirectionFlip = (float)numEditFlatDirectionFlip.Value;
        currentStage.EditCost.flatResetAll = (float)numEditFlatResetAll.Value;
        currentStage.EditCost.flatCutCreate = (float)numEditFlatCutCreate.Value;
        currentStage.EditCost.cutCostPerTile = (float)numEditCutPerTile.Value;

        // ここまでの内容をすべてJSONファイルとして書き出す。
        currentStage.SaveToFile(Path.Combine(stagesPath, currentStageFile));
    }

    // 「保存」ボタンが押されたときの処理。保存を実行し、完了メッセージを表示する。
    private void btnSave_Click(object? sender, EventArgs e)
    {
        SaveCurrentStage();
        // 以前は「保存しました！」のダイアログが毎回出て、OK を押すまで手が止まった。
        // ステージは編集のたびに自動で保存されているので、知らせはステータスバーに出すだけにする。
        ShowStatus($"保存しました（{DateTime.Now:HH:mm:ss}）");
    }

    // ===== ステージサイズ変更 =====
    // 「リサイズ」ボタンが押されたときの処理。マップの幅・高さを変更する（縮小時は範囲外データが失われる）。
    private void btnResize_Click(object? sender, EventArgs e)
    {
        if (currentStage == null) return;
        int newW = (int)numMapW.Value;
        int newH = (int)numMapH.Value;
        // サイズが変わっていなければ何もしない。
        if (newW == currentStage.MapW && newH == currentStage.MapH) return;

        // データが失われる可能性があるため、実行前に必ず確認ダイアログを出す。
        var res = MessageBox.Show(
            $"ステージサイズを {currentStage.MapW}×{currentStage.MapH} → {newW}×{newH} に変更します。\n範囲外のデータは失われます。続けますか？",
            "サイズ変更確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (res != DialogResult.Yes) return;

        // 実際にマップサイズを変更し、スクロールバー・キャンバス・情報表示・保存をすべて更新する。
        currentStage.ResizeMap(newW, newH);
        UpdateScrollBars();
        mapCanvas.Invalidate();
        UpdateStageSummary();
        SaveCurrentStage();
    }

    // ===== 新規・削除 =====
    // 「＋新規」ボタンが押されたときの処理。テキストボックスに入力された名前で新しいステージを作成する。
    private void btnCreateStage_Click(object? sender, EventArgs e)
    {
        string name = txtNewStage.Text.Trim();
        if (string.IsNullOrEmpty(name)) { MessageBox.Show("名前を入力してください"); return; }
        CreateNewStage(name);
        txtNewStage.Text = "";
    }

    // 指定された名前で新しいステージ（空のStageData）を作成し、保存してから一覧・選択状態を更新する。
    private void CreateNewStage(string name)
    {
        // 拡張子が付いていなければ自動的に ".json" を補う。
        if (!name.EndsWith(".json")) name += ".json";
        currentStageFile = name;
        // デフォルト値だけを持つ空のステージデータを新規作成する。
        currentStage = new StageData();
        SaveCurrentStage();
        RefreshStageList();
        // 作成したステージが一覧の中で選択された状態になるようにインデックスを探して選択する。
        for (int i = 0; i < lstStages.Items.Count; i++)
            if (lstStages.Items[i].ToString() == name) { lstStages.SelectedIndex = i; break; }
    }

    // 「🗑削除」ボタンが押されたときの処理。確認の上で現在選択中のステージファイルを削除する。
    // 「✎ 名前を変える」ボタン。選んでいるステージのファイル名を変える。
    //
    // ステージのファイル名は、ほかの場所からも名前で参照されている。名前だけ変えるとそれらが切れて、
    // 「タイトルのステージ選択に出ない」「ステージ移動（GoToStage）で行けない」となるので、一緒に書き換える：
    //   ・ゲーム設定（game_config.json）のステージ一覧
    //   ・すべてのステージのトリガーの「GoToStage」（行き先のステージファイル）
    //   ・コモンイベント（common_events.json）の「GoToStage」
    // 遊んだ人のセーブデータ（クリア記録）は各自のPCにあるので書き換えられない。名前を変えたステージは「未クリア」に戻る。
    private void btnRenameStage_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(currentStageFile) || currentStage == null)
        { MessageBox.Show("名前を変えるステージを、一覧で選んでください。", "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }

        string oldFile = currentStageFile;
        string? input = AskStageName(Path.GetFileNameWithoutExtension(oldFile));
        if (input == null) return; // キャンセル
        string newName = input.Trim();
        if (newName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) newName = newName[..^5];
        if (newName.Length == 0) { MessageBox.Show("名前を入力してください。", "名前を変える"); return; }
        if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        { MessageBox.Show("ファイル名に使えない文字が入っています（\\ / : * ? \" < > | など）。", "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        string newFile = newName + ".json";
        if (newFile == "_test_play.json" || newFile == "_enemy_tune.json")
        { MessageBox.Show("その名前は、エディタが一時的に使うので選べません。", "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (newFile == oldFile) return;
        string oldPath = Path.Combine(stagesPath, oldFile), newPath = Path.Combine(stagesPath, newFile);
        // 大文字・小文字だけを変える場合は、Windows では同じファイルとみなされるので「すでにある」とは言わない
        if (File.Exists(newPath) && !string.Equals(oldFile, newFile, StringComparison.OrdinalIgnoreCase))
        { MessageBox.Show($"「{newFile}」は、もうあります。別の名前にしてください。", "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

        // いまの編集内容を保存してから、ファイルの名前を変える
        SaveCurrentStage();
        try
        {
            if (string.Equals(oldFile, newFile, StringComparison.OrdinalIgnoreCase))
            {
                // 大文字・小文字だけの変更は、いったん別名を経由しないと反映されない
                string tmp = oldPath + ".renaming";
                File.Move(oldPath, tmp);
                File.Move(tmp, newPath);
            }
            else File.Move(oldPath, newPath);
        }
        catch (Exception ex) { MessageBox.Show("名前を変えられませんでした：" + Environment.NewLine + ex.Message, "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

        var notes = RenameStageReferences(oldFile, newFile);

        currentStageFile = newFile;
        RefreshStageList();
        for (int i = 0; i < lstStages.Items.Count; i++)
            if (lstStages.Items[i].ToString() == newFile) { lstStages.SelectedIndex = i; break; }

        string msg = $"「{oldFile}」を「{newFile}」に変えました。";
        string nl = Environment.NewLine;
        if (notes.Count > 0) msg += nl + nl + "あわせて書き換えた所：" + nl + "・" + string.Join(nl + "・", notes);
        msg += nl + nl + "※ 遊んだ人のクリア記録は、名前を変えたステージでは「未クリア」に戻ります。";
        MessageBox.Show(msg, "名前を変える", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ステージのファイル名を変えたとき、ほかから名前で参照している所を書き換える。書き換えた所の説明を返す。
    private List<string> RenameStageReferences(string oldFile, string newFile)
    {
        var notes = new List<string>();
        // 1) ゲーム設定のステージ一覧（タイトル画面・ステージ選択に出る並び）
        try
        {
            var cfgPath = GameConfig.PathFor(assetsPath);
            if (File.Exists(cfgPath))
            {
                var cfg = GameConfig.Load(assetsPath);
                int n = 0;
                foreach (var st in cfg.stages) if (st.file == oldFile) { st.file = newFile; n++; }
                if (n > 0) { cfg.Save(assetsPath); notes.Add("ゲーム設定のステージ一覧"); }
            }
        }
        catch (Exception ex) { notes.Add("ゲーム設定は書き換えられませんでした（" + ex.Message + "）"); }

        // 「GoToStage」の行き先を書き換える。actions 配列を持つ物（トリガー・コモンイベント）の中を見る。
        // 書き換えた数を返す。
        static int FixActions(JToken? actions, string oldF, string newF)
        {
            int n = 0;
            if (actions is not JArray arr) return 0;
            foreach (var a in arr)
            {
                if (a is JObject ao && (string?)ao["action"] == "GoToStage" && (string?)ao["param1"] == oldF)
                { ao["param1"] = newF; n++; }
            }
            return n;
        }

        // 2) すべてのステージのトリガー
        foreach (var f in Directory.GetFiles(stagesPath, "*.json"))
        {
            try
            {
                var j = JObject.Parse(File.ReadAllText(f));
                int n = 0;
                if (j["triggers"] is JArray tr) foreach (var t in tr) n += FixActions(t["actions"], oldFile, newFile);
                if (n > 0)
                {
                    File.WriteAllText(f, j.ToString(Newtonsoft.Json.Formatting.Indented));
                    notes.Add($"{Path.GetFileName(f)} のステージ移動（{n}か所）");
                }
            }
            catch { /* 読めないファイルは飛ばす（ステージ以外のJSONが混ざっていても止めない） */ }
        }

        // 3) コモンイベント
        try
        {
            string cePath = Path.Combine(assetsPath, "common_events.json");
            if (File.Exists(cePath))
            {
                var arr = JArray.Parse(File.ReadAllText(cePath));
                int n = 0;
                foreach (var ce in arr) n += FixActions(ce["actions"], oldFile, newFile);
                if (n > 0) { File.WriteAllText(cePath, arr.ToString(Newtonsoft.Json.Formatting.Indented)); notes.Add($"コモンイベントのステージ移動（{n}か所）"); }
            }
        }
        catch { }
        return notes;
    }

    // 新しいステージ名を聞く小さな画面。キャンセルなら null。
    private string? AskStageName(string current)
    {
        using var f = new Form
        {
            Text = "ステージの名前を変える", FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(360, 118), ShowInTaskbar = false, Font = Font,
        };
        var lbl = new Label { Text = "新しい名前（.json は付けなくてよい）", Location = new Point(12, 12), AutoSize = true };
        var txt = new TextBox { Text = current, Location = new Point(12, 36), Width = 336 };
        var ok = new Button { Text = "変える", DialogResult = DialogResult.OK, Location = new Point(176, 76), Size = new Size(84, 28) };
        var cancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, Location = new Point(264, 76), Size = new Size(84, 28) };
        f.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.Shown += (s, e) => { txt.Focus(); txt.SelectAll(); };
        return f.ShowDialog(this) == DialogResult.OK ? txt.Text : null;
    }

    private void btnDeleteStage_Click(object? sender, EventArgs e)
    {
        if (string.IsNullOrEmpty(currentStageFile)) return;
        if (MessageBox.Show($"ステージ「{Path.GetFileNameWithoutExtension(currentStageFile)}」をごみ箱へ移します。よろしいですか？\n（ごみ箱から元に戻せます）", "ステージの削除",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
        {
            string path = Path.Combine(stagesPath, currentStageFile);
            // 以前は File.Delete で完全に消していた。押し間違えても取り戻せるよう、ごみ箱へ移す。
            if (File.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            // 削除後は編集中のステージが無い状態に戻し、一覧を更新する。
            currentStageFile = ""; currentStage = null;
            RefreshStageList();
        }
    }

    // ===== プレイテスト =====
    // 「▶プレイ」ボタン（ツールバー・メニュー共通）が押されたときの処理。現在のステージでゲームを起動する。
    private void btnPlay_Click(object? sender, EventArgs e) => LaunchGame();

    // 起動するゲーム本体(exe)を決める。
    //
    // 従来は x64\Debug\ 決め打ちだった。配布用に Release をビルドしても
    // エディタからは Debug しか起動できず、「直したはずの挙動が確認できない」ことになる。
    // 両方あるときは「後からビルドされた方」を選ぶ。配布ビルド直後は Release、
    // 普段の開発中は Debug が自然に選ばれる。
    // どちらも無ければ、Git に入れてあるビルド済みの prebuilt\Lab_Project_01.exe を使う。
    //
    // x64\ はビルドするたびに中身が変わるので .gitignore で Git から外してある。
    // そのため Git から取ってきただけの人（Visual Studio でビルドしていない人）の手元には
    // x64\ が無く、「ゲーム実行ファイルが見つかりません」になっていた。
    // ビルド済みの exe を prebuilt\ に入れて Git で配り、手元にビルドが無いときはそれを使う。
    // 自分でビルドしている人は、これまでどおり自分のビルドが優先される
    // （prebuilt\ は Git から取ってきた時刻が更新日時になるので、日時で比べると自分のビルドに勝ってしまう。
    //   そのため日時では比べず「手元のビルドが無いときだけ」使う）。
    // どれも無ければ Debug のパスを返し、既存の「見つかりません」メッセージに任せる。
    private static string ResolveGameExe(string root)
    {
        string dbg = Path.Combine(root, "x64", "Debug", "Lab_Project_01.exe");
        string rel = Path.Combine(root, "x64", "Release", "Lab_Project_01.exe");
        string pre = Path.Combine(root, "prebuilt", "Lab_Project_01.exe");
        bool hasDbg = File.Exists(dbg), hasRel = File.Exists(rel);
        if (hasDbg && hasRel)
            return File.GetLastWriteTime(rel) > File.GetLastWriteTime(dbg) ? rel : dbg;
        if (hasRel) return rel;
        if (!hasDbg && File.Exists(pre)) return pre;
        return dbg;
    }

    // 現在編集中のステージを保存してから、そのステージファイルでゲームを起動する。
    private void LaunchGame()
    {
        SaveCurrentStage();
        LaunchGameWithFile(currentStageFile);
    }

    // 指定したステージファイル名を引数としてゲーム本体(exe)を起動する共通処理。
    // 起動前にexeの存在・ステージファイル名の指定有無をチェックし、問題があればエラーメッセージを表示する。
    // 「敵の動きを調整」の「ゲームで試す」。調整中の敵を1体だけ置いた小さなステージを作って、ゲームを起動する。
    // 調整した値をゲームが読めるよう、先にアセット定義を保存する（確認してから）。
    private void TestPlayEnemy(AssetManagerPageControl rootPage, string enemyId)
    {
        if (string.IsNullOrEmpty(enemyId)) return;
        if (MessageBox.Show("ゲームで試すには、いまの内容でアセット定義を保存する必要があります。\n保存して、この敵を1体だけ置いたテスト用ステージで起動しますか？",
                            "ゲームで試す", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        if (!rootPage.SaveAssetsQuietly(out string err))
        { MessageBox.Show("保存できませんでした:\n" + err, "ゲームで試す", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

        // 地面は、衝突するタイルのうち最初のものを使う（プロジェクトごとにタイル番号が違うため）
        int floorTile = assets.Tiles.FirstOrDefault(t => t.collidable && !t.deadly)?.id ?? 1;
        var rows = new JArray();
        for (int r = 0; r < 15; r++) rows.Add(new JArray(Enumerable.Repeat(r >= 13 ? floorTile : 0, 40)));
        JArray Blank() { var a = new JArray(); for (int r = 0; r < 15; r++) a.Add(new JArray(Enumerable.Repeat(0, 40))); return a; }
        var stage = new JObject
        {
            ["map_w"] = 40, ["map_h"] = 15,
            ["player_start"] = new JObject { ["x"] = 64.0, ["y"] = 352.0 },
            ["player_capabilities"] = new JObject { ["canDoubleJump"] = false, ["canDash"] = true, ["canShootFireball"] = true, ["canFly"] = false, ["baseJumpPower"] = -13, ["baseSpeed"] = 4.0 },
            ["allowed_edit_tools"] = new JObject { ["rewindEnabled"] = true, ["pauseEnabled"] = true, ["fastForwardEnabled"] = true, ["screenEffectEnabled"] = true, ["objectEditEnabled"] = true, ["cutEnabled"] = true },
            ["map"] = rows, ["deco_back"] = Blank(), ["deco_front"] = Blank(),
            ["backgrounds"] = new JArray(), ["triggers"] = new JArray(),
            ["enemies"] = new JArray { new JObject { ["id"] = enemyId, ["x"] = 420.0, ["y"] = 352.0, ["scale"] = 1.0 } },
            ["gimmicks"] = new JArray(), ["items"] = new JArray(), ["platforms"] = new JArray(),
            ["test_mode"] = true,
        };
        string path = Path.Combine(stagesPath, "_enemy_tune.json");
        File.WriteAllText(path, stage.ToString(Newtonsoft.Json.Formatting.Indented));
        LaunchGameWithFile("_enemy_tune.json");
    }

    private void LaunchGameWithFile(string stageFileName)
    {
        if (!File.Exists(exePath))
        { MessageBox.Show($"ゲーム実行ファイルが見つかりません:\n{exePath}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        if (string.IsNullOrEmpty(stageFileName))
        { MessageBox.Show("ステージを選択してください。", "選択エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        // ゲーム本体をプロジェクトルートを作業ディレクトリとして起動し、ステージファイル名をコマンドライン引数として渡す。
        try { Process.Start(new ProcessStartInfo { FileName = exePath, WorkingDirectory = projectRoot, Arguments = stageFileName }); }
        catch (Exception ex) { MessageBox.Show($"起動失敗:\n{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // タイトル画面から起動する（ステージ名を引数に渡さない）。
    //
    // ゲーム側は「引数が付いているか」で Lab_Editor からのテストプレイかどうかを判断し、
    // 引数付きならタイトルを飛ばして直接そのステージへ行く。
    // つまりこの入口が無いと、エディタからタイトル画面とステージセレクトを
    // 一度も確認できないことになる。
    private void btnPlayFromTitle_Click(object? sender, EventArgs e)
    {
        if (!File.Exists(exePath))
        { MessageBox.Show($"ゲーム実行ファイルが見つかりません:\n{exePath}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        try { Process.Start(new ProcessStartInfo { FileName = exePath, WorkingDirectory = projectRoot }); }
        catch (Exception ex) { MessageBox.Show($"起動失敗:\n{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // 「ファイル」→「配布用パッケージを作る」。遊ぶ人に渡すzipを作る画面を開く。
    //
    // 開く前に編集中のステージを保存しておく。
    // 配布物には assets\stages\ の中身がそのまま入るので、保存していない編集は
    // 黙って配布物から漏れる。あとから「直したはずなのに直っていない」と気付くより、
    // ここで確実に書き出しておくほうがよい。
    private void btnDeployPackage_Click(object? sender, EventArgs e)
    {
        if (currentStage != null && !string.IsNullOrEmpty(currentStageFile)) SaveCurrentStage();
        using var form = new DeployForm(projectRoot);
        form.ShowDialog(this);
    }

    // ゲーム全体の設定（タイトル画面・ステージ一覧・テーマ色など）を編集する画面を開く。
    private void btnGameConfig_Click(object? sender, EventArgs e)
    {
        var cfg = GameConfig.Load(assetsPath);
        using var form = new GameConfigForm(projectRoot, assetsPath, stagesPath, assets, cfg);
        form.ShowDialog(this);
    }

    // Feature 4: ここからプレイ。
    // Feature: UI改善（友人フィードバック対応）— 確認モーダルポップアップはうざいとの指摘のため削除。
    // 案内は既存のlblLayerInfo（UpdateLayerInfo内で「📍 クリックでテストプレイ開始位置を指定」を表示）に一本化する。
    // このボタンを押すと即座にゲームが始まるわけではなく、まず「テストプレイ開始位置を指定するモード」に入る。
    // 実際の起動は、続けてキャンバス上をクリックした瞬間（mapCanvas_TestPlayClicked）に行われる。
    private void btnTestPlay_Click(object? sender, EventArgs e)
    {
        if (currentStage == null) { MessageBox.Show("ステージを選択してください。"); return; }
        mapCanvas.CurrentMode = MapCanvas.EditMode.TestPlay;
        UpdateLayerInfo();
        ShowStatus("マップで、テストプレイを始めたい場所をクリックしてください（Esc でやめる）。");
    }

    // Feature 1: 背景設定。背景レイヤー（多重スクロール背景など）を設定する専用画面を開く。
    private void btnBgSettings_Click(object? sender, EventArgs e)
    {
        if (currentStage == null) { MessageBox.Show("ステージを選択してください。"); return; }
        var form = new BackgroundSettingsForm(projectRoot, currentStage.Backgrounds);
        if (form.ShowDialog() == DialogResult.OK)
        {
            // OKで閉じられた場合のみ、編集結果をステージに反映して保存する。
            currentStage.Backgrounds = form.ResultLayers;
            SaveCurrentStage();
        }
    }

    // Feature 3: サウンド管理。BGM/SE/UI効果音のカタログ（一覧）を編集する画面を開く。
    private void btnSoundMgr_Click(object? sender, EventArgs e)
    {
        var form = new SoundManagerForm(projectRoot, assets.Bgm, assets.Se, assets.UiSe,
            assets.Enemies, assets.Gimmicks, assets.Items, assets.CommonEvents);
        if (form.ShowDialog() == DialogResult.OK)
        {
            // 編集後のBGM/SE/UI効果音一覧をアセット定義へ反映し、assetsフォルダに保存する。
            assets.Bgm = form.ResultBgm;
            assets.Se = form.ResultSe;
            assets.UiSe = form.ResultUiSe;
            assets.SaveToFolder(assetsPath);
        }
    }

    // Feature: サウンド・アセット管理の刷新 — カタログのBGM/SE IDを敵/ギミック/アイテム/現在のステージへ割り当てる。
    // 「サウンド管理」ではBGM/SEそのものを登録するだけだったが、こちらは「どの敵がどのSEを鳴らすか」
    // といった実際の割り当て作業を行うための専用画面を開く。
    private void btnSoundAssign_Click(object? sender, EventArgs e)
    {
        // 現在ステージが開かれていればそのファイル名とBGM設定を渡し、画面側でステージへのBGM割り当ても行えるようにする。
        string? stageName = currentStage != null && !string.IsNullOrEmpty(currentStageFile) ? currentStageFile : null;
        string stageBgmId = currentStage?.BgmId ?? "";
        // プレイヤー操作音・編集ツール音・UI音は game_config.json 側の設定なので、こちらも渡す
        var gameCfg = GameConfig.Load(assetsPath);
        var form = new SoundAssignmentForm(assets.Enemies, assets.Gimmicks, assets.Items,
            assets.Se, assets.UiSe, assets.Bgm, stageName, stageBgmId, gameCfg);
        if (form.ShowDialog() == DialogResult.OK)
        {
            form.ResultGameConfig.Save(assetsPath);
            // 敵・ギミック・アイテムそれぞれに割り当てられたサウンドIDの変更をアセット定義に反映して保存する。
            assets.Enemies = form.ResultEnemies;
            assets.Gimmicks = form.ResultGimmicks;
            assets.Items = form.ResultItems;
            assets.SaveToFolder(assetsPath);

            // ステージのBGM割り当てが変更されていれば、そちらも保存する。
            if (form.ResultStageBgmId != null && currentStage != null)
            {
                currentStage.BgmId = form.ResultStageBgmId;
                SaveCurrentStage();
            }
        }
    }

    // Feature 2: アニメーションエディタ。敵/ギミック/アイテムのアニメーション（コマ送り設定）を編集する。
    private void btnAnimEditor_Click(object? sender, EventArgs e)
    {
        // 編集対象になるアセットが1つも登録されていなければ、その旨を伝えて終了する。
        if (assets.Enemies.Count + assets.Gimmicks.Count + assets.Items.Count == 0)
        { MessageBox.Show("アセットが登録されていません。先にアセット管理でアセットを追加してください。"); return; }

        // アニメーションを付けるアセットを、絵つきのカードから選ばせる（以前はIDの文字だけのリストだった）。
        string? selectedId = null;
        using (var picker = new AssetPickerForm("アニメーションを編集するアセットを選ぶ", "アニメーションを付けたい敵・ギミック・アイテムを選んでください。", assets))
        {
            if (picker.ShowDialog(this) == DialogResult.OK) selectedId = picker.SelectedId;
        }

        // 何も選ばれずに閉じられた場合は処理を打ち切る。
        if (string.IsNullOrEmpty(selectedId)) return;

        // 選ばれたアセットに既存のアニメーション設定があればそれを、無ければ空の新規設定を編集対象とする。
        var existing = assets.Animations.FirstOrDefault(a => a.assetId == selectedId) ?? new AnimationSet { assetId = selectedId };
        var form = new AnimationEditorForm(projectRoot, existing);
        if (form.ShowDialog() == DialogResult.OK)
        {
            // 既存のアニメーション設定があれば置き換え、無ければ新規追加する。
            var idx = assets.Animations.FindIndex(a => a.assetId == selectedId);
            if (idx >= 0) assets.Animations[idx] = form.ResultSet;
            else assets.Animations.Add(form.ResultSet);
            assets.SaveToFolder(assetsPath);
        }
    }

    // ===== アセット管理 =====
    // UI改善（構造改修フェーズ5e）— 唯一の挙動変更コミット。以前はここから
    // AssetManagerForm→PartsEditorForm→BehaviorScriptEditorForm/HitboxEditorForm と
    // 最大3重にShowDialog()が積み重なっていた（ダイアログの上にダイアログが開き、さらにその上に…という
    // ネスト構造で、閉じる操作も「戻る」ではなく「ウィンドウを閉じる」を何度も繰り返す必要があり分かりにくかった）。
    // ここではWorkbenchShellFormを1つだけ開き、
    // アセット管理・パーツ編集・挙動スクリプト/当たり判定/サイズ/コモンイベント編集を
    // すべて同じウィンドウ内のページ遷移（パンくず＋戻るボタン）に置き換える。
    // 各PageControlの「編集を頼む」イベント自体はフェーズ5b～5dで既に用意済みで、
    // AssetManagerForm/PartsEditorForm（薄いラッパー）は引き続きShowDialog()で
    // 応じているため、このメソッドが「shell.NavigateToで応じる」別の応じ方を
    // 提供するだけで済む（＝既存のイベント購読の仕組みはそのままに、応答の仕方だけをこの関数内で差し替えている）。
    private void btnAssetManager_Click(object? sender, EventArgs e)
    {
        // すべてのページ遷移の入れ物となる、1つだけのシェル（外枠）ウィンドウ。
        var shell = new WorkbenchShellForm();

        // 「当たり判定編集」への遷移要求を処理するローカル関数。
        // 保存されたら結果をコールバック(onSaved)に渡してシェルを1つ前のページへ戻し、
        // キャンセルされた場合も同様に前のページへ戻る。
        void HandleHitboxRequest(string fullPath, int ox, int oy, int w, int h, Action<int, int, int, int> onSaved)
        {
            var page = new HitboxEditorPageControl(fullPath, ox, oy, w, h);
            page.Saved += (s, ev) => { onSaved(page.HitboxOffsetX, page.HitboxOffsetY, page.HitboxWidth, page.HitboxHeight); shell.GoBack(); };
            page.Cancelled += (s, ev) => shell.GoBack();
            shell.NavigateTo(page, "当たり判定編集", page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // 「サイズ編集」への遷移要求を処理するローカル関数。考え方はHandleHitboxRequestと同じ。
        void HandleSizeRequest(string fullPath, float curScale, int lw, int lh, int hw, int hh, bool hasScale, Action<float, int, int> onSaved)
        {
            var page = new SizeEditorPageControl(fullPath, curScale, lw, lh, hw, hh, hasScale);
            page.Saved += (s, ev) => { onSaved(page.ResultScale, page.ResultHitboxWidth, page.ResultHitboxHeight); shell.GoBack(); };
            page.Cancelled += (s, ev) => shell.GoBack();
            shell.NavigateTo(page, "大きさの設定", page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // 「挙動スクリプト編集」への遷移要求を処理するローカル関数。考え方は上と同じ。
        void HandleBehaviorScriptRequest(string label, JArray initialScript, Action<JArray> onSaved)
        {
            var page = new BehaviorScriptEditorPageControl(label, initialScript);
            page.Saved += (s, script) => { onSaved(script); shell.GoBack(); };
            page.Cancelled += (s, ev) => shell.GoBack();
            shell.NavigateTo(page, label, page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // 「パーツ編集」への遷移要求を処理するローカル関数。
        void HandlePartsEditRequest(string label, List<PartDef> initialParts, string baseSpritePath, float baseLogicalW, float baseLogicalH, PartOwnerInfo owner, Action<List<PartDef>> onSaved)
        {
            var page = new PartsEditorPageControl(label, initialParts, projectRoot, baseSpritePath, baseLogicalW, baseLogicalH, owner);
            page.Saved += (s, parts) => { onSaved(parts); shell.GoBack(); };
            page.Cancelled += (s, ev) => shell.GoBack();
            // パーツ編集の中からさらに当たり判定/挙動スクリプトを開く場合も、同じシェル内でページ遷移する
            // （ここが以前の3重ネストのうち最も深い階層。ここもGoBack一発で親のパーツ編集に戻れる）。
            page.HitboxEditRequested += HandleHitboxRequest;
            page.BehaviorScriptEditRequested += HandleBehaviorScriptRequest;
            shell.NavigateTo(page, label, page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // 「コモンイベント編集」への遷移要求を処理するローカル関数。
        // ステージ名一覧の取得だけルート画面(rootPage)経由で行う必要があるため、rootPageを引数として受け取っている。
        void HandleCommonEventRequest(AssetManagerPageControl rootPage, CommonEventDef ev, Action<CommonEventDef> onSaved)
        {
            var page = new CommonEventEditorPageControl(ev, assets, rootPage.GetStageFileNames());
            page.Saved += (s, result) => { onSaved(result); shell.GoBack(); };
            page.Cancelled += (s, ev2) => shell.GoBack();
            shell.NavigateTo(page, "コモンイベント編集", page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // 「敵の動きを調整」への遷移要求を処理するローカル関数。考え方は上と同じ。
        AssetManagerPageControl? tuneRoot = null; // 「ゲームで試す」でアセットを保存するために、ルートページを覚えておく
        void HandleEnemyTuneRequest(string label, string enemyId, EnemyDef def, int typeEnum, Action onApplied)
        {
            var page = new EnemyTunerPageControl(label, def, typeEnum);
            page.TestPlayRequested += (s, ev) => TestPlayEnemy(tuneRoot!, enemyId);
            page.Saved += (s, ev) => { onApplied(); shell.GoBack(); };
            page.Cancelled += (s, ev) => shell.GoBack();
            shell.NavigateTo(page, "敵の動きを調整", page.PrimaryActionButton, page.SecondaryActionButton);
        }

        // ルート（最初に表示される）ページ = アセット管理画面本体。
        var rootPage = new AssetManagerPageControl(assetsPath, assets);
        tuneRoot = rootPage;
        // ルートページで保存/キャンセルされたら、シェル全体をその結果でダイアログとして閉じる。
        rootPage.Saved += (s, ev) => { shell.DialogResult = DialogResult.OK; shell.Close(); };
        rootPage.Cancelled += (s, ev) => { shell.DialogResult = DialogResult.Cancel; shell.Close(); };
        // ルートページから発生しうる各種「編集を頼む」イベントに、上で定義したローカル関数をそれぞれ結び付ける。
        rootPage.HitboxEditRequested += HandleHitboxRequest;
        rootPage.SizeEditRequested += HandleSizeRequest;
        rootPage.BehaviorScriptEditRequested += HandleBehaviorScriptRequest;
        rootPage.PartsEditRequested += HandlePartsEditRequest;
        rootPage.EnemyTuneRequested += HandleEnemyTuneRequest;
        rootPage.CommonEventEditRequested += (ev, onSaved) => HandleCommonEventRequest(rootPage, ev, onSaved);

        // シェルの最初のページとしてルートページを表示する。
        shell.NavigateTo(rootPage, "アセット管理", null, rootPage.SecondaryActionButton);   // Enterキーで保存されてしまわないよう、決定ボタンは割り当てない

        // シェル全体をモーダル表示し、OKで閉じられた（＝どこかのページで保存された）場合のみ
        // アセット定義を読み直してパレット・マップキャンバスの表示を最新化する。
        if (shell.ShowDialog(this) == DialogResult.OK)
        { assets = AssetDefinitions.LoadFromFolder(assetsPath); RefreshPalette(); if (currentStage != null) { mapCanvas.Assets = assets; mapCanvas.RefreshTileColors(); } }
    }

    // ===== タイルエディタ =====
    // タイル（地形パーツ）の定義を編集する専用画面を開く。保存されたらアセットとパレット・キャンバス表示を更新する。
    private void btnTileEditor_Click(object? sender, EventArgs e)
    {
        // アセット定義も渡す。タイル定義エディタから「壊せるブロック（ギミック）」の
        // 破壊条件へ辿り着けるようにするため（ユーザーはまずタイルとして探しに来るため）。
        var form = new TileEditorForm(assetsPath, assets.Tiles, assets);
        if (form.ShowDialog() == DialogResult.OK)
        { assets = AssetDefinitions.LoadFromFolder(assetsPath); RefreshPalette(); if (currentStage != null) { mapCanvas.Assets = assets; mapCanvas.RefreshTileColors(); } }
    }

    // ===== CSV インポート =====
    // CSVファイルを選ばせて読み込み、その内容から新しいステージ(JSON)を生成する処理。
    // 表計算ソフトでマップを組み立ててから取り込みたい場合などに使う機能。
    private void btnImportCsv_Click(object? sender, EventArgs e)
    {
        using var ofd = new OpenFileDialog { Filter = "CSVファイル|*.csv|すべて|*.*", Title = "CSVからステージを生成" };
        if (ofd.ShowDialog() != DialogResult.OK) return;
        try
        {
            // CSVを解析してステージデータを組み立てる。
            var data = StageData.LoadFromCsv(ofd.FileName);
            // 生成するステージのファイル名は、CSVファイル名から拡張子を除いたものに ".json" を付けたものにする。
            string baseName = Path.GetFileNameWithoutExtension(ofd.FileName) + ".json";
            string savePath = Path.Combine(stagesPath, baseName);
            data.SaveToFile(savePath);

            // 生成完了メッセージを出し、ステージ一覧を更新した上で、今作ったステージを自動的に選択状態にする。
            MessageBox.Show($"CSVからステージ「{baseName}」を生成しました！\nサイズ: {data.MapW}×{data.MapH}", "生成完了", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshStageList();
            for (int i = 0; i < lstStages.Items.Count; i++)
                if (lstStages.Items[i].ToString() == baseName) { lstStages.SelectedIndex = i; break; }
        }
        catch (Exception ex)
        { MessageBox.Show($"CSVの読み込みに失敗しました:\n{ex.Message}", "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // 画面下部のステータスバーに、ゲーム本体(exe)がビルド済みかどうかを表示する。
    // 見つかれば緑色で「検出済み」、見つからなければ赤色で警告を表示し、プレイ関連の操作が失敗する原因を事前に伝える。
    private void UpdateStatus()
    {
        if (File.Exists(exePath))
        {
            // Debug と Release のどちらを起動するかは自動で選ばれるので、
            // どちらが選ばれたのかを見せておかないと「なぜかRelease版が起動する」という混乱を生む。
            string kind = exePath.Contains(@"\Release\") ? "Release" : "Debug";
            // 右端に小さく出すだけにする（以前は左側の知らせ欄を、緑や赤の大きな文字で常に占めていた）。
            lblGameExe.Text = $"ゲーム：{kind} {File.GetLastWriteTime(exePath):MM/dd HH:mm}";
            lblGameExe.ForeColor = Color.FromArgb(110, 118, 128);
        }
        else
        {
            // 見つからないときだけ、注意の色にする。テストプレイを押したときにも、別途案内が出る。
            lblGameExe.Text = "ゲーム本体が未ビルド";
            lblGameExe.ForeColor = Color.FromArgb(176, 64, 32);
        }
    }
}
