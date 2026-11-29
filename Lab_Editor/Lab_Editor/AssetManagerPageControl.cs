// Newtonsoft.Json（Json.NET）を使用する。挙動パラメータ(EnemyDef/GimmickDef/ItemDef)を
// ディープコピーする際に、JSONへ一度シリアライズしてから逆シリアライズする手法(DuplicateXxxRow系)で利用している。
using Newtonsoft.Json;

namespace Lab_Editor;

/// <summary>
/// アセット管理 - 敵・ギミック・アイテムの総合編集ページ（構造改修フェーズ5でForm→UserControlへ抽出）
/// ・画像プレビュー付き
/// ・ファイルダイアログでスプライト選択（imgフォルダへ自動コピー）
/// ・敵の巡回範囲・HP・サイズ等フル編集
/// ・type_enumごとのパラメータ説明
/// ・ギミック・アイテムもフル編集
/// </summary>
public partial class AssetManagerPageControl : UserControl
{
    // このクラスはWinFormsの「UserControl」（Formそのものではなく、他のFormに埋め込んで使う部品）として作られている。
    // UserControlにはFormが持っているDialogResultプロパティやClose()メソッドが存在しないため、
    // 「保存された/キャンセルされた」という結果をこのクラスの外へ伝える手段としてイベントを使う。
    // ホスト側（AssetManagerFormという薄いラッパーFormか、WorkbenchShellFormという新しいシェル画面）が
    // これらのイベントを購読(subscribe)しておき、Savedが発火したらForm.Close()を呼んだり、
    // shell.GoBack()を呼んで元の画面に戻ったりする、という形で変換して使う。
    public event EventHandler? Saved;
    public event EventHandler? Cancelled;
    // ホスト側が「保存ボタン」「閉じる(キャンセル)ボタン」の見た目や配置を扱えるように、
    // このコントロール内部で生成したボタンそのものを外部へ公開しているプロパティ。
    public Button PrimaryActionButton => btnSave;
    public Button SecondaryActionButton => btnClose;

    // ===== アセット管理ウィンドウ（AssetHubForm）に組み込んで使うとき =====
    // 保存しても閉じず、「キャンセル」は「変更を捨てる」（最後に保存した状態に戻す）になる。
    public bool Hosted { get; private set; }
    // 保存していない変更があるか（ページを移る・ウィンドウを閉じるときの確認に使う）
    public bool HasUnsavedChanges => _dirty;
    public void EmbedForHost()
    {
        Hosted = true;
        btnSave.Text = "保存";
        btnClose.Text = "変更を捨てる";
    }
    // 外から保存を頼む。確認ダイアログで「いいえ」を選ぶなどして保存しなかったら false。
    public bool SaveFromHost()
    {
        BtnSave_Click(null, EventArgs.Empty);
        return !_dirty;
    }

    // ここから下は「ドリルダウン編集」、つまりこのページの中だけでは完結せず、
    // 別の詳細編集画面（当たり判定エディタ、サイズ調整、挙動スクリプトエディタ等）を
    // 開いてもらう必要がある操作をイベントとして外部（ホスト）に依頼するためのもの。
    // ホスト側（薄いラッパーFormの場合、またはWorkbenchShellForm経由でForm1が配線している場合）が
    // これらを購読し、「モーダルFormとしてポップアップで開く」か「シェルの中でページ遷移する」かを
    // 自分の都合で決める。このクラス自身は「編集をお願いして、結果を待って受け取る」以上のことは
    // 一切ホストに要求しない（＝どちらの開き方をするかをこのクラスは知らなくてよい）。
    public event HitboxEditRequestHandler? HitboxEditRequested;
    public event SizeEditRequestHandler? SizeEditRequested;
    public event BehaviorScriptEditRequestHandler? BehaviorScriptEditRequested;
    public event PartsEditRequestHandler? PartsEditRequested;
    public event EnemyTuneRequestHandler? EnemyTuneRequested;
    public event CommonEventEditRequestHandler? CommonEventEditRequested;

    // assets.json等が置かれているアセットフォルダへのパス（コンストラクタで渡され、以後変更しない）
    private readonly string assetsPath;
    // プロジェクトのルートフォルダへのパス。スプライト画像を「imgフォルダ」へコピーする際の基準になる
    private readonly string projectRoot;
    // 編集対象のアセット定義データ本体（敵・ギミック・アイテム・コモンイベントのリストをまとめて持つ）
    private AssetDefinitions assets;

    // 機能追加: UI改善（友人からのフィードバックを受けて対応）— 以前は敵/ギミック/アイテムを
    // タブで切り替える構成だったが、タブを廃止し、1つの縦積み（縦にスクロールする）ビュー＋
    // 上部のタグボタン（複数選択可能なチェックボタン）で表示/非表示を絞り込む構成に変更した。
    // 各セクション自体（中身のグリッドやリスト）は既存のものをそのまま流用しており、
    // データの読み書きロジック（保存/読み込み処理）は一切変更していない。
    // sectionEnemy等は「見出し＋中身のグリッド」をひとまとめにしたパネルで、タグボタンでVisibleを切り替える対象。
    // 敵・ギミック・アイテムそれぞれの一覧を表示する表形式コントロール(DataGridView)
    private DataGridView dgvEnemies = null!, dgvGimmicks = null!, dgvItems = null!;
    // コモンイベント（複数のトリガーから呼び出せる共通処理）の一覧を表示するリストボックス
    // コモンイベート定義の実体を保持するリスト。保存時にassets.CommonEventsへ書き戻す
    private List<CommonEventDef> _commonEvents = new();
    // ID・名前で絞り込むための検索ボックス
    // 選択中の行を複製するボタン（複製先の種別は選択されている行の種類に応じて自動判定する）
    // 右側パネルに表示するスプライト画像のプレビュー用コントロール
    // プレビュー中の画像のファイルパスを表示するラベル
    // 保存ボタンと閉じる(キャンセル)ボタン
    private Button btnSave = null!, btnClose = null!;
    // 選択中の種別(敵/ギミック/アイテム/コモンイベント)のtype_enum一覧・説明文を表示するリッチテキストボックス

    // ==== 機能: 敵/ギミックごとに調整可能な挙動パラメータ (Configurable Behavior Parameters, 通称 M1) ====
    // 敵・ギミックのDataGridViewには「ID・名前・タイプ・HP」等の基本項目しか列として出していないが、
    // それとは別に、選ばれたtype_enumに応じて細かい挙動パラメータ（移動速度係数や射撃間隔など）を
    // 行(DataGridViewRow)ごとに保持しておく必要がある。この辞書がその保持場所にあたる。
    // キーには行の"id"文字列ではなく行オブジェクト(DataGridViewRow)自身を使っている。
    // これは、ユーザーがグリッド上でid欄の文字を書き換えた場合でも、それが原因で
    // 「どのパラメータがどの行のものか」が食い違ってしまう不整合を避けるための工夫である。
    private readonly Dictionary<DataGridViewRow, EnemyDef> _enemyParams = new();
    private readonly Dictionary<DataGridViewRow, GimmickDef> _gimmickParams = new();
    // 機能: 複数パーツからなる複合オブジェクト (Composite Multi-Part Objects, 通称 Parts-M7)
    // — アイテムについても敵/ギミックと同様に、グリッドの列には表示しない付加情報（partsという
    // 子パーツの配列など）を、対応する行に紐づけて保持しておく必要があるため用意した辞書。
    private readonly Dictionary<DataGridViewRow, ItemDef> _itemParams = new();
    // 選択中の敵/ギミックの挙動パラメータ入力欄をまとめて表示するパネル（type_enumごとに中身を動的に作り直す）
    // 右側パネルの見出しラベル。「📋 タイプ説明」または「⚙ 挙動パラメータ」のどちらかの文言に切り替わる
    // 挙動パラメータ欄(NumericUpDown)の値を「プログラム側から」書き換えている最中かどうかを示すフラグ。
    // trueの間はValueChangedイベント内の処理をスキップし、ユーザー未操作なのに値が上書きされる無限ループや
    // 意図しない書き込みを防ぐ（UpdateBehaviorParamsPanel参照）。

    // type_enum(敵のタイプ番号)ごとに表示する挙動パラメータ欄の定義一覧。
    // タプルの中身は (フィールド名: EnemyDefのプロパティ名, ラベル: 画面に表示する日本語名, 小数点以下桁数: NumericUpDownの表示桁数)。
    // 例えば type_enum=0 (巡回)を選ぶと、"moveSpeed"というプロパティを「移動速度係数」というラベルで、
    // 小数点以下2桁のNumericUpDownとして自動的に画面へ並べる、という設定になっている。
    private static readonly Dictionary<int, (string Field, string Label, int Decimals)[]> EnemyParamFields = new()
    {
        [0] = new[] { ("moveSpeed", "移動速度係数", 2) }, // type_enum=0: 巡回(Patrol)
        [1] = new[] { ("actionInterval", "ジャンプ間隔(フレーム)", 0), ("jumpPowerMult", "ジャンプ力係数", 2) }, // type_enum=1: ジャンプ(Jumper)
        [2] = new[] { ("actionInterval", "射撃間隔(フレーム)", 0), ("projectileSpeed", "弾速係数", 2), ("fastForwardAttackMult", "早送り中の攻撃間隔倍率", 2) }, // type_enum=2: 固定砲台(Stationary)
        [3] = new[] { ("triggerRange", "索敵X範囲(px)", 0), ("detectionRangeY", "索敵Y範囲(px)", 0), ("moveSpeed", "巡回速度係数", 2), ("cooldownTime", "射撃後クールダウン(フレーム)", 0), ("projectileSpeed", "弾速係数", 2), ("fastForwardAttackMult", "早送り中の攻撃間隔倍率", 2) }, // type_enum=3: 巡回砲台(Patrol+Shoot)
        [4] = new[] { ("moveSpeed", "移動速度係数", 2) }, // type_enum=4: 歩いてくる(Walker)
        [5] = new[] { ("moveSpeed", "移動速度係数", 2), ("jumpPowerMult", "ジャンプ力係数", 2) }, // type_enum=5: 追っかけてくる(Chaser)
        [6] = new[] { ("triggerRange", "発動距離(px)", 0), ("chargeTime", "溜め時間(フレーム)", 0), ("dashSpeedMult", "突進速度係数", 2), ("dashDuration", "突進継続時間(フレーム)", 0), ("cooldownTime", "クールダウン(フレーム)", 0) }, // type_enum=6: 突進(Dash Charger)
        [7] = new[] { ("triggerRange", "真下判定幅(px)", 0), ("fallDelay", "落下開始遅延(フレーム)", 0), ("cooldownTime", "着地後クールダウン(フレーム)", 0), ("shockwaveRadius", "着地ショックウェイブ半径(px)", 0), ("fastForwardJitter", "早送り中の落下ジッター量(px)", 0), ("diagonalFallSpeed", "方向反転時の斜め落下速度(px/フレーム)", 2), ("riseSpeed", "元の高さへ戻る速度(px/フレーム・0で瞬間復帰)", 2) }, // type_enum=7: 落ちてくる敵(Faller)
        [8] = new[] { ("actionInterval", "射撃間隔(フレーム)", 0), ("spreadAngle", "拡散角度(ラジアン)", 2), ("spreadCount", "弾数", 0), ("projectileSpeed", "弾速係数", 2), ("radialFire", "全方位に撃つ(360度ばらまき)", 0), ("spreadRotationStep", "斉射ごとの回転量(ラジアン)", 2) }, // type_enum=8: 拡散弾(Spread Shooter)
        [9] = new[] { ("actionInterval", "射撃間隔(フレーム)", 0), ("projectileSpeed", "弾速係数", 2) }, // type_enum=9: 照準弾(Aimed Shooter)
        [10] = new[] { ("floatAmplitude", "浮遊振幅(px)", 0), ("floatFrequency", "浮遊周波数", 3), ("moveSpeed", "接近速度係数", 2), ("verticalTrackSpeed", "高度追従速度(px/フレーム・0で高さ固定)", 2) }, // type_enum=10: 浮遊敵(Floater)
        [11] = new[] { ("actionInterval", "テレポート間隔(フレーム)", 0), ("teleportRangeMin", "オフセット最小(px)", 0), ("teleportRangeMax", "オフセット最大(px)", 0) }, // type_enum=11: テレポーター(Teleporter)
        [12] = new[] { ("moveSpeed", "通常時速度係数", 2), ("enragedMoveSpeed", "覚醒後速度係数", 2), ("shrinkFactor", "縮小率", 2) }, // type_enum=12: 分裂もどき(Shrinker)
        [13] = new[] { ("moveSpeed", "移動速度係数", 2), ("shieldOffDuration", "無敵解除継続(フレーム)", 0), ("shieldOnDuration", "無敵継続(フレーム)", 0) }, // type_enum=13: シールド(Shield)
        [15] = new[] { ("moveSpeed", "移動速度係数", 2), ("sizeAmplitude", "スケール振幅", 2), ("sizeFrequency", "スケール周波数", 3), ("minScale", "最小スケール", 2) }, // type_enum=15: 大きさが変わる敵(Size Shifter)
        [16] = new[] { ("moveSpeed", "基準速度係数", 2), ("tempoFrequency", "周波数", 3), ("tempoMin", "speedScale最小", 2), ("tempoMax", "speedScale最大", 2) }, // type_enum=16: 速さ操作敵(Tempo Warper)
        [17] = new[] { ("moveSpeed", "移動速度係数", 2), ("effectRange", "効果範囲(px)", 0), ("brightnessMin", "最小輝度", 2) }, // type_enum=17: 明るさ操作敵(Brightness Phantom)
        [18] = new[] { ("moveSpeed", "移動速度係数", 2), ("effectRange", "効果範囲(px)", 0), ("tintStrength", "色シフト強度", 2) }, // type_enum=18: 色調整敵(Color Shifter)
        [14] = new[] { ("revealBrightness", "姿を現す明るさ(これ未満で現れる)", 2), ("moveSpeed", "近づく速さ係数", 2), ("triggerRange", "近づき始める距離(px)", 0), ("floatAmplitude", "浮く幅(px)", 0), ("floatFrequency", "浮く周波数", 3) }, // type_enum=14: 幽霊(Ghost)
        [19] = new[] { ("effectRange", "寄せ始める距離(px)", 0), ("zoomAmplitude", "寄る強さ(追加の倍率)", 2), ("zoomLockFrames", "寄りきるまで(フレーム)", 0) }, // type_enum=19: ズーム固定敵(Zoom Lock)
        [24] = new[] { ("effectRange", "回す範囲(px)", 0), ("rotateSpeed", "回す速さ(度/秒)", 0), ("rotatePlayer", "プレイヤーを回す", 0), ("rotateEnemies", "ほかの敵を回す", 0), ("rotateGimmicks", "ギミックを回す", 0), ("rotateItems", "アイテムを回す", 0) }, // type_enum=24: 回転させる敵(Rotator)
        [25] = new[] { ("triggerRange", "投げ始める距離(px)", 0), ("actionInterval", "投げる間隔(フレーム)", 0), ("chargeTime", "予兆(フレーム)", 0), ("effectRange", "範囲の半径(px)", 0), ("zoneFrames", "範囲が残る時間(フレーム)", 0), ("sizeFactor", "拡大の倍率", 2) }, // type_enum=25: 範囲サイズ変更の敵(Size Thrower)
        [26] = new[] { ("bubbleHeight", "跳ぶ高さ(px)", 0), ("bubbleRest", "底で待つ時間(フレーム)", 0), ("bubbleHang", "頂点で止まる時間(フレーム)", 0), ("moveSpeed", "往復の速さ係数", 2), ("bubbleFlipFall", "落ちている間、絵を上下さかさまにする", 0) }, // type_enum=26: バブル(Bubble)
        // type_enum=21: 飛びかかり(Pouncer)。項目名は突進(Dash Charger)と共通のものを流用しているが、
        // dashSpeedMult は「突進速度」ではなく「飛びかかりの水平初速」、dashDuration は滞空時間の上限を意味する。
        [22] = new[] { ("bounceSpeed", "飛ぶ速さ(px/フレーム)", 2), ("bounceRandomness", "跳ね返り角の乱れ(度)", 0), ("segmentGap", "胴体の節の間隔(px)", 0) }, // type_enum=22: 跳ね回る節足敵(Bouncing Worm)
        [21] = new[] { ("moveSpeed", "走行速度係数", 2), ("triggerRange", "飛びかかり発動距離(px)", 0), ("chargeTime", "溜め時間(フレーム)", 0), ("jumpPowerMult", "飛びかかりジャンプ力係数", 2), ("dashSpeedMult", "飛びかかり水平速度係数", 2), ("dashDuration", "滞空時間の上限(フレーム)", 0), ("cooldownTime", "着地後の硬直(フレーム)", 0), ("consumePartOnAttack", "命中するたび胴体を1節消費する", 0) },
    };
    // 敵のtype_enumに関係なく、どのタイプでも共通で出す挙動パラメータ欄。
    // 上のEnemyParamFieldsに定義があるタイプの末尾へ追加で並べる
    // （定義が無いタイプ＝調整項目そのものが無いタイプは、従来どおりタイプ説明文の表示を優先する）。
    private static readonly (string Field, string Label, int Decimals)[] CommonEnemyParamFields =
    {
        ("ignorePause", "一時停止を無視して動き続ける", 0),
        ("activeOffscreen", "画面の外でも動く（ふつうは映っている間だけ動く）", 0),
        ("artFacesLeft", "絵が左向きに描かれている（右を向くとき反転して描く）", 0),
        ("bodyIgnoresTilt", "回転しても本体の絵は傾けない（回るのはパーツだけ）", 0),
    };
    // アセットごとに「この編集操作を禁止する」ための共通欄。
    // ステージ単位の編集ツール設定とは別の軸で、こちらは「このオブジェクトに対して」の可否を決める。
    // 敵・ギミック・アイテムで同じ並びにしてあるので、1つの配列を3種類とも使い回す。
    private static readonly (string Field, string Label, int Decimals)[] EditLockParamFields =
    {
        ("noScale",  "拡大縮小を禁止", 0),
        ("noRotate", "回転を禁止", 0),
        ("noMove",   "移動を禁止", 0),
        ("moveMode", "移動の向き（ドラッグ）", 0),
        ("noFlip",   "向き反転を禁止", 0),
        ("noPause",  "一時停止を禁止", 0),
        ("noRewind", "巻き戻しを禁止", 0),
        ("noSpeed",  "速度変更を禁止", 0),
    };
    // type_enum(ギミックのタイプ番号)ごとに表示する挙動パラメータ欄の定義一覧。中身の意味はEnemyParamFieldsと同じ形式。
    // ここに定義が無いtype_enum（＝配列の添字にキーが存在しない番号）は、そのギミックに調整可能なパラメータが
    // 無いことを意味し、その場合はUpdateBehaviorParamsPanel側でパラメータ欄を出さずに従来の説明文だけを表示する。
    private static readonly Dictionary<int, (string Field, string Label, int Decimals)[]> GimmickParamFields = new()
    {
        [0] = new[] { ("warpOffsetPx", "ワープ後オフセット(px)", 1) }, // type_enum=0: ポータル(Cut Portal)
        [1] = new[] { ("rotationSpeed", "回転速度(rad/フレーム)", 3) }, // type_enum=1: 回転橋・自動(Rotating Bridge)
        // type_enum=3: 破壊ブロック(Breakable Block)。「誰が・どの大きさなら壊せるか」をここで決める。
        // 全てOFFにすれば壊れない壁として、breakBySlamだけONにすればドッスン専用のブロックとして使える。
        [3] = new[] { ("breakBySlam", "ドッスンの落下衝撃で壊れる", 0), ("breakByRam", "敵の体当たりで壊れる", 0), ("breakByBullet", "弾で壊れる", 0), ("breakByPlayer", "クリックで壊れる", 0), ("breakByTip", "45度以上傾けると自重で崩れる", 0), ("breakMinScale", "壊すのに必要な相手の大きさ(0=不問)", 2) },
        [4] = new[] { ("sinkSpeed", "降下速度(px/フレーム)", 2), ("maxDepthOffset", "最大沈み込み(px)", 0) }, // type_enum=4: 落下リフト(Falling Lift)
        [5] = new[] { ("pushOutDistance", "押し出し距離係数", 2) }, // type_enum=5: 反射鏡(Reflect Mirror)
        [6] = new[] { ("triggerWidthThreshold", "起動に必要な横幅(px)", 0) }, // type_enum=6: 重量スイッチ(Weight Switch)
        [11] = new[] { ("standDelayFrames", "乗ってから落下まで(フレーム)", 0), ("standTolerancePx", "乗り判定の許容誤差(px)", 0), ("respawnDelayFrames", "復活までの時間(フレーム)", 0) }, // type_enum=11: ちくわブロック(Chikuwa Block)
        [12] = new[] { ("radius", "効果範囲の半径(px)", 0) }, // type_enum=12: 時間フィールド(Time Field)
        [14] = new[] { ("travelDistance", "可動距離(px)", 0), ("oscillationSpeed", "往復の速さ", 3) }, // type_enum=14: 動く足場(Moving Platform)
        [17] = new[] { ("travelDistance", "可動距離(px)", 0), ("stepIncrement", "1回あたりの移動割合", 2) }, // type_enum=17: コマ送りリフト(Framestep Lift)
        [18] = new[] { ("brightLevel", "明転時の輝度", 2), ("darkLevel", "暗転時の輝度", 2) }, // type_enum=18: 明暗ゾーン(Brightness Zone)
        // type_enum=19: 色調ゾーン(Color Zone)。色の乗算(R/G/B)に加えて、彩度・色相・コントラストも重ねられる
        [19] = new[] { ("tintR", "色調R", 2), ("tintG", "色調G", 2), ("tintB", "色調B", 2),
                       ("zoneSat", "彩度の倍率 (1=そのまま 0=白黒)", 2), ("zoneHue", "色相の回転(度)", 0), ("zoneContrast", "コントラスト (-1〜1)", 2) },
        [20] = new[] { ("zoomLevel", "ズーム倍率", 2) }, // type_enum=20: ズームレンズ(Zoom Lens)
        [21] = new[] { ("zoomLevel", "ズーム倍率", 2), ("brightLevel", "明るさ倍率", 2) }, // type_enum=21: スローフィールド(Slowmo Field)
        // type_enum=26/27: 補正スイッチ・補正ロック足場。「どの値が・どの範囲のとき」成立するかは、
        // 数字の欄ではなく共通の条件エディタ（GradeConditionEditor）で決める（BuildBehaviorSections の「出る条件」）。
        // 以前は 見る値・下限(-999=未指定)・上限(999=未指定) の3つの数字欄で、値ごとの単位や範囲を知らないと決められなかった。
        [26] = Array.Empty<(string, string, int)>(),
        [27] = Array.Empty<(string, string, int)>(),
    };

    // 敵のtype_enum(タイプ番号)ごとの説明一覧。
    // desc: グリッドのコンボボックスやカード選択画面の見出しに使う短い表示名（"番号 = 名前 (英語名)"の形式）
    // detail: カード選択画面(TypeCardPickerForm)や右側の説明パネル(rtbTypeHint)に表示する、動作を平易な言葉で説明した文章
    // 【重要】この配列の「並び順」は type の値と必ず一致させること（添字 == type）。
    // 保存(ReadEnemies)とタイプ選択(GetSelectedTypeEnum)が、コンボボックスの選択位置(添字)をそのまま
    // type_enum として扱っているため、並びがずれると保存した瞬間に別のタイプへ化ける。
    // 以前は末尾が 22 → 21 の順だったため、エディタで保存するたびに type 21（飛びかかり）と
    // type 22（跳ね回る節足敵）の敵が入れ替わっていた（いもむし系の2体が互いの挙動になっていた）。
    private static readonly (int type, string desc, string detail)[] EnemyTypes =
    {
        (0, "0 = 巡回 (Patrol)", "決まった範囲を左右に行ったり来たりします。範囲は、置いた敵ごとに決められます。"),
        (1, "1 = ジャンプ (Jumper)", "その場で定期的にジャンプします。重力が適用されます。"),
        (2, "2 = 固定砲台 (Stationary)", "プレイヤーに向いて定期的に弾を撃ちます。移動しません。"),
        (3, "3 = 巡回砲台 (Patrol+Shoot)", "近づいたプレイヤーを攻撃し、それ以外は巡回します。"),
        (4, "4 = 歩いてくる (Walker)", "常にプレイヤー方向へ地上を歩きます。崖のふちで自動的に止まります。"),
        (5, "5 = 追っかけてくる (Chaser)", "「歩いてくる」より速く追いかけ、壁に当たると自動でジャンプします。"),
        (6, "6 = 突進 (Dash Charger)", "射程内に入ると溜めてから高速直進で突進し、その後クールダウンします。"),
        (7, "7 = 落ちてくる敵 (Faller)", "上空で待機し、プレイヤーが真下を通過すると落下してきます。"),
        (8, "8 = 拡散弾 (Spread Shooter)", "固定位置から3方向に弾を拡散射撃します。"),
        (9, "9 = 照準弾 (Aimed Shooter)", "発射時のプレイヤー位置へ正確に狙い撃ちます。"),
        (10, "10 = 浮遊敵 (Floater)", "重力を受けず、サインカーブで上下に浮遊しながらゆっくり接近します。"),
        (11, "11 = テレポーター (Teleporter)", "一定間隔でプレイヤー付近へ瞬間移動します。"),
        (12, "12 = 分裂もどき (Shrinker)", "致死ダメージを受けると一度だけ縮小・高速化して復活します（2回目で死亡）。"),
        (13, "13 = シールド (Shield)", "一定間隔で無敵状態（金色に発光）になり、弾によるダメージを無効化します。"),
        (14, "14 = 幽霊 (Ghost)", "画面が明るいあいだは姿を消し（触れてもダメージを受けず、弾も当たらない）、暗いあいだだけ現れます。現れているときは、浮いたままプレイヤーへ近づき、地形もギミックもすり抜けます。現れている間だけ弾が当たります。消えている間はその場で止まります。"),
        (15, "15 = 大きさが変わる敵 (Size Shifter)", "大きさが周期的に変わり、当たり判定の大きさも一緒に変わります。"),
        (16, "16 = 速さ操作敵 (Tempo Warper)", "動く速さが周期的に大きく変わり、近づいてくる速さが読みにくくなります。"),
        (17, "17 = 明るさ操作敵 (Brightness Phantom)", "射程内で画面を暗転させます（新画面エフェクト機能と連携）。"),
        (18, "18 = 色調整敵 (Color Shifter)", "射程内で画面の色調を変化させます（新画面エフェクト機能と連携）。"),
        (19, "19 = ズーム撹乱敵 (Zoom Disruptor)", "射程内で画面ズームを周期的に揺さぶります（新画面エフェクト機能と連携）。"),
        (20, "20 = カスタムスクリプト (Custom Script)", "「挙動スクリプトを編集」ボタンから、ブロックを組み立てて動きを自作します。"),
        (21, "21 = 飛びかかり (Pouncer)", "普段は高速で地上を追いかけ、射程に入ると溜めてから放物線を描いて飛びかかります。着地後の硬直が反撃の窓になります。パーツを持たせて「命中するたび胴体を1節消費する」を有効にすると、攻撃するほど短くなり、使い切ると力尽きる相手になります。"),
        (22, "22 = 跳ね回る節足敵 (Bouncing Worm)", "重力を受けず、向いている方向へまっすぐ飛び続けます。壁・床・天井に当たるとランダムな角度で跳ね返るので、同じ軌道を繰り返しません。パーツに胴体を並べておくと、頭が通った跡を一定間隔で辿って連なります。回転ツールで向きを変えると、そのまま進む方向が変わります。"),
        (23, "23 = 多彩行動 (Multi Action)", "待機・歩く・ジャンプ・突進・弾・瞬間移動・暗転・色変化・ズームの中から、好きな行動を好きな数だけ並べて、順番・ランダム・重み付きで切り替えながら繰り返します。「敵の動きを調整」で行動のリストを作ります。各行動の予兆・行動中・休みに合わせて、パーツを動かすこともできます。"),
        (24, "24 = 回転させる (Rotator)", "近くにいるプレイヤー・ほかの敵・ギミック・アイテムを、ゆっくり回し続けます。回した角度は残り、編集の「回転」か巻き戻しで直せます。「回転を禁止」された物は回しません。"),
        (25, "25 = 範囲サイズ変更 (Size Thrower)", "プレイヤーが近づくと、警告音のあと十字の矢印を投げます。着地した場所に円形の範囲ができ、中の物の大きさを、投げるたびに交互に拡大・縮小します（変わった大きさは残ります）。"),
        (26, "26 = バブル (Bubble)", "マリオの溶岩の火の玉のように、一定の高さまで跳び上がり、落ちて、また跳び上がるのを繰り返します。跳び上がったときの頂点が、最初に置いた位置です（底は、そこから「跳ぶ高さ」だけ下）。地形はすり抜けます。拡大で高さが伸び、回転で斜めに跳び、向き反転で下向きに跳びます。"),
    };
    // 機能追加: UI改善（提案書のCUT-2/AM-1という項目に対応）— 敵タイプ(EnemyTypes)には元々あった
    // 「専門用語を使わない平易な説明文(detail)」を、ギミック/アイテムのタイプにも同じように用意した。
    // これにより、type_enumという数字の羅列だけを見ても分からなかった実際の挙動が、
    // 誰が見てもひと目で分かるようになる。
    private static readonly (int type, string desc, string detail)[] GimmickTypes =
    {
        (0, "0 = ポータル", "置いたときの「パラメータ」が同じポータルを2つ置くと対になり、片方に触れるともう片方の位置へワープします。"),
        (1, "1 = 回転橋(自動)", "常に一定速度で回転し続ける橋です。橋が水平に近い向きの間だけプレイヤーが乗れます。"),
        (2, "2 = 回転橋(手動)", "初期状態は縦向き(通行不可)。プレイヤーがRキー+ドラッグで回転させ、水平にすると渡れるようになります。"),
        (3, "3 = 破壊ブロック", "壊すとその場所を通行できるようになるブロックです。誰が壊せるか（ドッスンの落下衝撃/敵の体当たり/弾/クリック/45度以上傾けた自重崩壊）と、壊すのに必要な相手の大きさを、下の「このタイプの調整項目」で決められます。「ドッスンの落下衝撃で壊れる」だけにすれば、ドッスンを狙わせることが唯一の答えになるブロックが作れます。"),
        (4, "4 = 落下リフト", "プレイヤーが乗ると少しずつ沈み込んでいく足場です。"),
        (5, "5 = 反射鏡", "触れた弾やプレイヤーを跳ね返します。"),
        (6, "6 = 重量スイッチ", "「パラメータ」が同じスケールボックスが「起動に必要な横幅」以上に広がると起動し、「パラメータ」が同じゲート扉を開きます。"),
        (7, "7 = スケールボックス", "Sキー+ドラッグで横幅を伸縮できる箱です。重量スイッチを起動するために使います。"),
        (8, "8 = ゲート扉", "対応する重量スイッチが起動している間だけ通れる扉です。「パラメータ」が空なら、最初に見つかったスイッチと連動します。"),
        (9, "9 = 棘床", "触れるとダメージを受ける固定の棘です。"),
        (10, "10 = スケール地面", "Sキー+ドラッグで大きさを変えられる足場です。"),
        (11, "11 = ちくわブロック", "乗ってから「乗ってから落下まで」の時間が経つと崩れ落ち、「復活までの時間」のあと元へ戻ります。Rキーの巻き戻しでも戻せます。"),
        (12, "12 = 時間フィールド", "範囲内の時間の流れを操作する装置です（一時停止/反・一時停止の演出に使用）。"),
        (13, "13 = 食らいギミック", "触れると即座にダメージを与える障害物です。"),
        (14, "14 = 動く足場 (Moving Platform)", "置いた位置を中心に、「可動距離」だけ上下に往復する足場です。"),
        (15, "15 = 岩 (Pushable Rock)", "プレイヤーが横から押して動かせる岩です。"),
        (16, "16 = 早送りゲート (Fastforward Gate)", "触れている間、ゲーム内時間の進みを早めます（Fキーの効果と同種の演出）。"),
        (17, "17 = コマ送りリフト (Framestep Lift)", "Spaceキーで一時停止した状態から→キーを押すたびに1段ずつ移動するリフトです。"),
        (18, "18 = 明暗ゾーン (Brightness Zone)", "範囲内に入っている間、画面の明るさを変える演出ゾーンです。"),
        (19, "19 = 色調ゾーン (Color Zone)", "範囲内に入っている間、画面の色合いを変える演出ゾーンです。"),
        (20, "20 = ズームレンズ (Zoom Lens)", "範囲内に入っている間、カメラをズームさせる演出ゾーンです。"),
        (21, "21 = スローフィールド (Slowmo Field)", "範囲内に入っている間、スローモーション+暗転効果をかけるゾーンです。"),
        (22, "22 = 色ロック足場 (Color Lock Platform)", "「パラメータ」で指定した色（Tキーの色フィルタ）とプレイヤーのいまの色が一致している間だけ、乗れる足場になります。"),
        (23, "23 = 明暗ロック足場 (Brightness Lock Platform)", "「パラメータ」で指定した明暗（Xキー）とプレイヤーのいまの状態が一致している間だけ、乗れる足場になります。"),
        (24, "24 = カスタムスクリプト (Custom Script)", "「挙動スクリプトを編集」ボタンから、ブロックを組み立てて動きを自作します。"),
        (25, "25 = チェックポイント (Checkpoint)", "プレイヤーが触れるとその地点が復帰地点として記録されます。ゲームオーバーや落下死からのリトライは、記録済みならステージ開始位置ではなくこの地点から再開します。1ステージに複数置くと直近で触れたものが有効になります。"),
        (26, "26 = 補正スイッチ (Grade Switch)", "カラー補正パネルの値（明るさ・コントラスト・彩度・色相・色温度・色フィルタ）が、指定した範囲に入っている間だけ「押された」状態になるスイッチです。「パラメータ」が同じゲート扉を、重量スイッチと同じ仕組みで開けます。「暗いと開く扉」「白黒にすると開く扉」「赤フィルタで開く扉」などが作れます。"),
        (27, "27 = 補正ロック足場 (Grade Lock Platform)", "カラー補正パネルの値が、指定した範囲に入っている間だけ実体化する足場です（色ロック・明暗ロックを、コントラスト・彩度・色相・色温度にも広げたもの）。「見る値」に、拡大中（Zキー）・縮小中（Vキー）も選べます。足場の上には条件が文字で出ます。"),
        (28, "28 = 逆行ゲート (Rewind Gate)", "いずれかの物が巻き戻し中（Rキー、または右クリックメニューの物ごとの巻き戻し）のあいだだけ、通れる壁です。早送りゲートの巻き戻し版。物ごとの巻き戻しを入れておくと、プレイヤーは時間を戻らずに通れます。向き反転すると「巻き戻し中だけ閉じる」壁になります。"),
        (29, "29 = 一方通行の壁 (One-way Wall)", "絵の矢印の向きには通れて、逆向きには通れない壁です。プレイヤーと、すり抜けの能力を持たない全ての敵（幽霊以外）に効きます。角度の編集（Ctrl+ホイール）で向きを回せます（見た目は自由に回り、通れる向きは、いちばん近い上下左右の4方向に丸められます）。上向きにすると「下から通り抜けられて、上に乗れる床」、下向きにすると「上から通り抜けられて、下からは頭をぶつける天井」になります。向き反転の編集で、通れる向きが逆になります。絵は右向きの矢印として描いてください。"),
    };
    // アイテムのtype_enum(タイプ番号)ごとの説明一覧。敵・ギミックと同じ (番号, 表示名, 詳細説明) の形式
    private static readonly (int type, string desc, string detail)[] ItemTypes =
    {
        (0, "0 = なし", "特に効果を持たない、装飾・プレースホルダー用のアイテムです。"),
        (1, "1 = コイン", "取得するとスコア/所持コイン数が増えます。"),
        (2, "2 = 回復アイテム", "取得するとプレイヤーのHPを回復します。"),
    };

    // コンストラクタ。
    // assetsPath : アセット定義(assets.json等)が置かれているフォルダへのパス
    // assets     : 既に読み込み済みの敵・ギミック・アイテム・コモンイベント定義データ
    public AssetManagerPageControl(string assetsPath, AssetDefinitions assets)
    {
        this.assetsPath = assetsPath;
        // プロジェクトルートは、渡されたassetsPathの「1つ上のフォルダ」として求める
        // （スプライト画像をコピーする先のimgフォルダ等が、ここを基準に決まるため）。
        this.projectRoot = Path.GetDirectoryName(assetsPath)!;
        this.assets = assets;
        // コモンイベント一覧は、渡されたassetsをそのまま参照するのではなく、
        // 個々の要素・アクションリストを丸ごと複製(ディープコピーに近い形)して_commonEventsへ持っておく。
        // これにより、このページ上で編集している最中の内容が保存操作を行うまでassets本体には影響しない。
        _commonEvents = assets.CommonEvents
            .Select(ce => new CommonEventDef { id = ce.id, name = ce.name, actions = new List<EventActionEntry>(ce.actions) })
            .ToList();
        // 画面上の各コントロール(グリッド・ボタン・プレビュー等)を組み立てる
        InitUI();
        // assetsの内容を各グリッド/リストへ流し込んで表示する
        LoadData();
        RebuildCards();
        _dirty = false;
    }

    // stagesフォルダに存在するステージJSONファイル名の一覧を返す。
    // （呼び出し元でステージ選択UI等に使われることを想定している）
    public List<string> GetStageFileNames()
    {
        string stagesPath = Path.Combine(assetsPath, "stages");
        // stagesフォルダ自体が存在しない場合は、エラーにせず空のリストを返す
        if (!Directory.Exists(stagesPath)) return new List<string>();
        return Directory.GetFiles(stagesPath, "*.json")
            .Select(Path.GetFileName)
            // "_test_play.json"はテストプレイ専用の一時ファイルなので、通常のステージ一覧からは除外する
            .Where(n => n != null && n != "_test_play.json")
            .Select(n => n!)
            .ToList();
    }

    // 画面（InitUI）は AssetManagerPageControl.Ui.cs に移した。

    // 敵一覧を表示するDataGridViewを新規に組み立てて返す。
    // 列構成: アイコン/ID/名前/タイプ(type_enum)/HP/幅/高さ/(非表示の当たり判定情報)/画像パス/各種操作ボタン
    private DataGridView CreateEnemyGrid()
    {
        // 機能追加: UI改善 — Dock=Fillは、AutoSize設定のFlowLayoutPanel(BuildSection呼び出し元)の
        // 直接の子コントロールには設定しない方がよい。親がAutoSizeで「子のサイズから親のサイズを逆算する」
        // のに対し、子がDock=Fillだと「親のサイズから自分のサイズを逆算しよう」とするため、
        // お互いに依存し合ってサイズ計算が循環してしまい、結果としてグリッドが極端に狭く
        // 潰れて表示される不具合の原因になっていた。
        // そのため、ここではグリッド自体には固定サイズを持たせず（BuildSection側でWidth/Heightを
        // 明示的に指定した固定サイズのPanelに入れることで）安全な構成にしている。
        var dgv = new DataGridView
        {
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = new Font("Meiryo UI", 9),
            RowHeadersWidth = 25
        };

        // グリッドの列を一括で定義する。
        // icon/id/name/type_enum/hp/width/heightは画面に表示される列。
        // hitboxOffsetX～scaleまでの4~5列はVisible=falseの「非表示列」で、当たり判定やスケール値を
        // 内部的にセルの値として保持しておくためだけに使う（Hitbox/Sizeボタンから編集される）。
        // spriteは画像パスの表示（編集不可、ボタン経由でのみ変更）。
        // 末尾のbtnHitbox/btnSize/btnSprite/btnDelは、押すと処理が走るボタン列。
        dgv.Columns.AddRange(new DataGridViewColumn[]
        {
            new DataGridViewTextBoxColumn { Name="icon",     HeaderText="",         FillWeight=30, ReadOnly=true },
            new DataGridViewTextBoxColumn { Name="id",       HeaderText="ID",       FillWeight=80 },
            new DataGridViewTextBoxColumn { Name="name",     HeaderText="名前",     FillWeight=100 },
            new DataGridViewComboBoxColumn
            {
                Name="type_enum", HeaderText="タイプ", FillWeight=100,
                DataSource = EnemyTypes.Select(t => t.desc).ToArray(),
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton
            },
            new DataGridViewTextBoxColumn { Name="hp",     HeaderText="HP",        FillWeight=40 },
            new DataGridViewTextBoxColumn { Name="width",  HeaderText="幅px",       FillWeight=40 },
            new DataGridViewTextBoxColumn { Name="height", HeaderText="高さpx",     FillWeight=40 },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetX", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetY", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxWidth", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxHeight", Visible=false },
            new DataGridViewTextBoxColumn { Name="scale", Visible=false },
            new DataGridViewTextBoxColumn { Name="sprite", HeaderText="画像パス",   FillWeight=160, ReadOnly=true },
            new DataGridViewButtonColumn  { Name="btnHitbox", HeaderText="Hitbox", Text="🎯", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="この行の当たり判定(Hitbox)を編集します" },
            new DataGridViewButtonColumn  { Name="btnSize",   HeaderText="Size",   Text="📏", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="画像の表示サイズ(拡大率)を調整します" },
            new DataGridViewButtonColumn  { Name="btnSprite", HeaderText="📁選択",  Text="📁", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="スプライト画像ファイルを選択します" },
            new DataGridViewButtonColumn  { Name="btnDel",    HeaderText="🗑削除",   Text="🗑", UseColumnTextForButtonValue=true, FillWeight=30, ToolTipText="この行を削除します" },
        });

        // 各種イベントの配線。
        // CellContentClick: ボタン列(btnHitbox等)がクリックされた時にHandleGridButtonへ処理を委譲する
        dgv.CellContentClick += (s, e) => HandleGridButton(dgv, e);
        // SelectionChanged: 行の選択が変わったら、他グリッドの選択解除・プレビュー更新・
        // 挙動パラメータパネル更新・タイプ説明欄更新をまとめて行う
        // CurrentCellDirtyStateChanged: コンボボックス等、値が変わった瞬間にCommitEditしないと
        // CellValueChangedが即座には発火しない列があるため、変更中フラグが立ったら即コミットする
        dgv.CurrentCellDirtyStateChanged += (s, e) => { if (dgv.IsCurrentCellDirty) dgv.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        // CellValueChanged: type_enum列の値が変わったら、挙動パラメータパネルとアイコン表示を更新する
        return dgv;
    }

    // ギミック一覧を表示するDataGridViewを新規に組み立てて返す。基本構成はCreateEnemyGridと同様だが、
    // HP/幅/高さ/スケール列を持たない（ギミックはこれらのパラメータを使わないため）。
    private DataGridView CreateGimmickGrid()
    {
        var dgv = new DataGridView
        {
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = new Font("Meiryo UI", 9),
            RowHeadersWidth = 25
        };

        dgv.Columns.AddRange(new DataGridViewColumn[]
        {
            new DataGridViewTextBoxColumn { Name="icon",     HeaderText="",        FillWeight=30, ReadOnly=true },
            new DataGridViewTextBoxColumn { Name="id",       HeaderText="ID",      FillWeight=80 },
            new DataGridViewTextBoxColumn { Name="name",     HeaderText="名前",    FillWeight=120 },
            new DataGridViewComboBoxColumn
            {
                Name="type_enum", HeaderText="タイプ", FillWeight=120,
                DataSource = GimmickTypes.Select(t => t.desc).ToArray(),
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton
            },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetX", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetY", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxWidth", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxHeight", Visible=false },
            new DataGridViewTextBoxColumn { Name="sprite", HeaderText="画像パス", FillWeight=200, ReadOnly=true },
            new DataGridViewButtonColumn  { Name="btnHitbox", HeaderText="Hitbox", Text="🎯", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="この行の当たり判定(Hitbox)を編集します" },
            // ギミックには倍率(scale)が無く、当たり判定の大きさがそのまま表示サイズを兼ねている。
            // それでも「大きさを決めたい」需要は敵と変わらないので、同じ📏ボタンから
            // プリセットや px 指定で決められるようにする（結果は当たり判定へ書き戻される）。
            new DataGridViewButtonColumn  { Name="btnSize",   HeaderText="Size",   Text="📏", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="ゲーム内での大きさを決めます" },
            new DataGridViewButtonColumn  { Name="btnSprite", HeaderText="📁選択", Text="📁", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="スプライト画像ファイルを選択します" },
            new DataGridViewButtonColumn  { Name="btnDel",    HeaderText="🗑削除",  Text="🗑", UseColumnTextForButtonValue=true, FillWeight=30, ToolTipText="この行を削除します" },
        });

        // イベント配線はCreateEnemyGridとほぼ同様。DataErrorだけ追加で拾っており、
        // コンボボックスセルで想定外の値が入った際に詳細ログを残す(HandleDataError参照)。
        dgv.CellContentClick += (s, e) => HandleGridButton(dgv, e);
        dgv.CurrentCellDirtyStateChanged += (s, e) => { if (dgv.IsCurrentCellDirty) dgv.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        dgv.DataError += (s, e) => HandleDataError(dgv, e);
        return dgv;
    }

    // アイテム一覧を表示するDataGridViewを新規に組み立てて返す。
    // 敵/ギミック向けの挙動パラメータパネル(pnlBehaviorParams)は使わず、grant_ability(付与能力)列を持つ点が特徴。
    private DataGridView CreateItemGrid()
    {
        var dgv = new DataGridView
        {
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = new Font("Meiryo UI", 9),
            RowHeadersWidth = 25
        };

        dgv.Columns.AddRange(new DataGridViewColumn[]
        {
            new DataGridViewTextBoxColumn { Name="icon",         HeaderText="",          FillWeight=30, ReadOnly=true },
            new DataGridViewTextBoxColumn { Name="id",           HeaderText="ID",        FillWeight=80 },
            new DataGridViewTextBoxColumn { Name="name",         HeaderText="名前",      FillWeight=100 },
            new DataGridViewComboBoxColumn
            {
                Name="type_enum", HeaderText="タイプ", FillWeight=100,
                DataSource = ItemTypes.Select(t => t.desc).ToArray(),
                DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton
            },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetX", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxOffsetY", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxWidth", Visible=false },
            new DataGridViewTextBoxColumn { Name="hitboxHeight", Visible=false },
            new DataGridViewTextBoxColumn { Name="sprite",        HeaderText="画像パス",  FillWeight=180, ReadOnly=true },
            new DataGridViewTextBoxColumn { Name="grant_ability", HeaderText="付与能力",  FillWeight=100 },
            new DataGridViewButtonColumn  { Name="btnHitbox", HeaderText="Hitbox", Text="🎯", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="この行の当たり判定(Hitbox)を編集します" },
            // アイテムもギミックと同じく当たり判定＝表示サイズ。📏から決められるようにする。
            new DataGridViewButtonColumn  { Name="btnSize",   HeaderText="Size",   Text="📏", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="ゲーム内での大きさを決めます" },
            new DataGridViewButtonColumn  { Name="btnSprite", HeaderText="📁選択", Text="📁", UseColumnTextForButtonValue=true, FillWeight=35, ToolTipText="スプライト画像ファイルを選択します" },
            new DataGridViewButtonColumn  { Name="btnDel",    HeaderText="🗑削除",  Text="🗑", UseColumnTextForButtonValue=true, FillWeight=30, ToolTipText="この行を削除します" },
        });

        // アイテムのSelectionChangedでは、敵/ギミックと違いUpdateBehaviorParamsPanelを呼ばない
        // （アイテムには挙動パラメータの概念が無いため）。
        dgv.CellContentClick += (s, e) => HandleGridButton(dgv, e);
        // アイテムにも編集禁止フラグの欄を出すため、敵・ギミックと同じくパラメータパネルを更新する。
        // 以前はここを呼んでいなかったので、ItemDef に禁止フラグがあっても画面に出る場所が無かった。
        dgv.CurrentCellDirtyStateChanged += (s, e) => { if (dgv.IsCurrentCellDirty) dgv.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        dgv.DataError += (s, e) => HandleDataError(dgv, e);
        return dgv;
    }

    // ===== 行操作 =====
    // 敵/ギミック/アイテムいずれかのグリッドで、末尾のボタン列(btnSprite/btnHitbox/btnSize/btnDel)が
    // クリックされたときにまとめて呼ばれる共通ハンドラ。CellContentClickイベントから渡されるe.ColumnIndex
    // の列名を見て、どのボタンが押されたかをif/elseで振り分ける。3つのグリッドすべてで同じメソッドを
    // 使い回しているため、dgv引数で「今操作されたのはどのグリッドか」を受け取っている。
    private void HandleGridButton(DataGridView dgv, DataGridViewCellEventArgs e)
    {
        // 列ヘッダー行や行が存在しない位置がクリックされた場合はe.RowIndexが負になるため、その場合は何もしない
        if (e.RowIndex < 0) return;
        string colName = dgv.Columns[e.ColumnIndex].Name;

        if (colName == "btnSprite")
        {
            // スプライト画像選択ボタン。標準のファイル選択ダイアログでpng/jpg/bmp（またはすべてのファイル）を選ばせる
            using var ofd = new OpenFileDialog { Filter = "画像ファイル|*.png;*.jpg;*.bmp|すべて|*.*", Title = "スプライト画像を選択" };
            if (ofd.ShowDialog() != DialogResult.OK) return;

            // imgフォルダへコピー（同名で内容の異なるファイルは連番を付けて別名保存する。Parts-M7）
            string relPath = ImageImportHelper.CopyIntoImgFolder(projectRoot, ofd.FileName);
            // グリッドのsprite列にはプロジェクトルートからの相対パスを保存する（絶対パスをそのまま保存すると
            // 開発環境ごとにフォルダ構成が変わったときにパスが壊れてしまうため）
            dgv.Rows[e.RowIndex].Cells["sprite"].Value = relPath;
            // 選んだ直後にそのままプレビューへ反映し、選び間違いにすぐ気付けるようにする
            _thumbs.Forget(relPath);
            OnRowChanged(dgv, dgv.Rows[e.RowIndex]);
        }
        else if (colName == "btnHitbox")
        {
            // 当たり判定編集ボタン。この行の現在のスプライトパスと当たり判定4値(オフセットX/Y・幅・高さ)を
            // 読み取り、HitboxEditRequestedイベントとしてホスト側へ「編集を依頼」する。
            // このクラス自身は当たり判定エディタのUIを持たず、ホスト側が開いた編集画面の結果を
            // コールバック(第6引数のラムダ式)経由で受け取って、対応するセルへ書き戻すだけの役割に徹している。
            string spritePath = dgv.Rows[e.RowIndex].Cells["sprite"].Value?.ToString() ?? "";
            string fullPath = string.IsNullOrEmpty(spritePath) ? "" : Path.Combine(projectRoot, spritePath);
            int ox = IntCell(dgv.Rows[e.RowIndex], "hitboxOffsetX", 0);
            int oy = IntCell(dgv.Rows[e.RowIndex], "hitboxOffsetY", 0);
            int w = IntCell(dgv.Rows[e.RowIndex], "hitboxWidth", 32);
            int h = IntCell(dgv.Rows[e.RowIndex], "hitboxHeight", 32);

            HitboxEditRequested?.Invoke(fullPath, ox, oy, w, h, (rox, roy, rw, rh) =>
            {
                // ホスト側の当たり判定エディタで「OK」された結果がここに返ってくる。
                // 非表示列(hitboxOffsetX等)へそのまま書き戻すことで、保存時にReadEnemies等から拾われる。
                dgv.Rows[e.RowIndex].Cells["hitboxOffsetX"].Value = rox;
                dgv.Rows[e.RowIndex].Cells["hitboxOffsetY"].Value = roy;
                dgv.Rows[e.RowIndex].Cells["hitboxWidth"].Value = rw;
                dgv.Rows[e.RowIndex].Cells["hitboxHeight"].Value = rh;
                OnRowChanged(dgv, dgv.Rows[e.RowIndex]);
            });
        }
        else if (colName == "btnSize")
        {
            // 「大きさ」ボタン。敵・ギミック・アイテムの3グリッド共通。
            string spritePath = dgv.Rows[e.RowIndex].Cells["sprite"].Value?.ToString() ?? "";
            if (string.IsNullOrEmpty(spritePath)) { MessageBox.Show("先に画像を選択してください。", "大きさの設定", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            string fullPath = Path.Combine(projectRoot, spritePath);
            var row = dgv.Rows[e.RowIndex];

            // 倍率(scale)と論理サイズ(width/height)を持つのは敵だけ。
            // ギミックとアイテムは当たり判定の大きさがそのまま表示サイズなので、
            // 論理サイズの代わりに当たり判定を渡し、倍率は使わないモードで開く。
            bool hasScale = dgv.Columns.Contains("scale");
            float curScale = hasScale ? FloatCell(row, "scale", 1.0f) : 1.0f;
            int hbW = IntCell(row, "hitboxWidth", 32);
            int hbH = IntCell(row, "hitboxHeight", 32);
            int logW = dgv.Columns.Contains("width") ? IntCell(row, "width", hbW) : hbW;
            int logH = dgv.Columns.Contains("height") ? IntCell(row, "height", hbH) : hbH;

            // HitboxEditRequestedと同様、実際のUIはホスト側に委ね、結果だけ各列へ反映する。
            // 当たり判定も一緒に返ってくるので、見た目だけ変わって判定が置き去りになることがない。
            SizeEditRequested?.Invoke(fullPath, curScale, logW, logH, hbW, hbH, hasScale,
                (rScale, rHbW, rHbH) =>
                {
                    if (hasScale) row.Cells["scale"].Value = rScale;
                    row.Cells["hitboxWidth"].Value = rHbW;
                    row.Cells["hitboxHeight"].Value = rHbH;
                    OnRowChanged(dgv, row);
                });
        }
        else if (colName == "btnDel")
        {
            // 削除ボタン。誤操作防止のため、必ず確認ダイアログを挟んでからでないと削除しない
            if (MessageBox.Show("この行を削除しますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                dgv.Rows.RemoveAt(e.RowIndex);
        }
    }

    // 「＋新しく作る」などから呼ばれる、新しい行の追加の共通処理。
    // values は列の並び順どおりに渡された初期値の配列（GetDefaultEnemyRow 等が組み立てる）。
    // 追加した行をそのまま選び、右の詳細フォームに出すので、続けて名前や画像を入れられる。
    private void AddRow(DataGridView dgv, object[] values)
    {
        dgv.Rows.Add(values);
        _dirty = true;
        SelectRow(dgv, dgv.Rows[dgv.Rows.Count - 1]);
    }

    // DataGridViewComboBoxColumn(type_enum列)に、コンボボックスの選択肢一覧に存在しない値が
    // 設定されてしまった場合などに発生するDataErrorイベントのハンドラ。
    // 本来は起きてはならない状況（バグ調査対象）なので、握りつぶさずに詳細情報をログファイルへ書き出した上で
    // あえて例外を再送出(throw)し、開発中に気付けるようにしている。
    private void HandleDataError(DataGridView dgv, DataGridViewDataErrorEventArgs e)
    {
        string colName = dgv.Columns[e.ColumnIndex].Name;
        object val = dgv.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
        string items = "";
        int dsCount = 0;
        if (dgv.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn cb)
        {
            var ds = cb.DataSource as string[];
            if (ds != null) {
                items = string.Join(", ", ds);
                dsCount = ds.Length;
            }
        }
        string msg = $@"[DataGridViewComboBoxCell Error]
Form: {this.Name}
DataGridView: {dgv.Name}
Row: {e.RowIndex}
Col: {e.ColumnIndex}
Column.Name: {colName}
Column.HeaderText: {dgv.Columns[e.ColumnIndex].HeaderText}
Cell.Value: '{val}'
Cell.FormattedValue: '{dgv.Rows[e.RowIndex].Cells[e.ColumnIndex].FormattedValue}'
Cell.ValueType: {dgv.Rows[e.RowIndex].Cells[e.ColumnIndex].ValueType}
ComboBox.Items: [{items}]
ComboBox.DataSourceCount: {dsCount}
ValueMember: {(dgv.Columns[e.ColumnIndex] as DataGridViewComboBoxColumn)?.ValueMember}
DisplayMember: {(dgv.Columns[e.ColumnIndex] as DataGridViewComboBoxColumn)?.DisplayMember}
Exception.Message: {e.Exception.Message}
Exception.StackTrace: {e.Exception.StackTrace}";

        System.IO.File.AppendAllText(Path.Combine(AppPaths.LogsDir, "error_detail.log"), msg + "\n\n");
        throw new Exception(msg, e.Exception);
    }

    // dgv内の既存id("prefix"+数字)と衝突しない最小の連番idを生成する。
    // 例えば既にenemy_1・enemy_2が存在すればenemy_3を返す、という単純な採番方式。
    // 大文字小文字の違いだけのID重複も衝突とみなすため、HashSetの比較にはOrdinalIgnoreCaseを使っている。
    private static string MakeUniqueSequentialId(DataGridView dgv, string prefix)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in dgv.Rows)
            if (!row.IsNewRow) existing.Add(row.Cells["id"].Value?.ToString() ?? "");

        int n = 1;
        string candidate;
        do { candidate = $"{prefix}{n}"; n++; } while (existing.Contains(candidate));
        return candidate;
    }

    // 「＋敵追加」ボタンから呼ばれる、新規敵行の初期値一式を組み立てる。
    // 戻り値の配列は、CreateEnemyGridで定義した列の並び順(icon/id/name/type_enum/hp/width/height/...)と
    // 対応させる必要がある点に注意（順序を変えると意図しない列に値が入ってしまう）。
    // タイプは既定でEnemyTypes[0](type_enum=0: 巡回)を選んだ状態で追加される。
    private object[] GetDefaultEnemyRow()
    {
        string newId = MakeUniqueSequentialId(dgvEnemies, "enemy_");
        return new object[] { AssetIcons.ForEnemy(EnemyTypes[0].type), newId, "新敵", EnemyTypes[0].desc, 3, 32, 32, "", "画像選択", "削除" };
    }

    // 「＋ギミック追加」ボタンから呼ばれる、新規ギミック行の初期値一式。考え方はGetDefaultEnemyRowと同じ
    private object[] GetDefaultGimmickRow()
    {
        string newId = MakeUniqueSequentialId(dgvGimmicks, "gimmick_");
        return new object[] { AssetIcons.ForGimmick(GimmickTypes[0].type), newId, "新しいギミック", GimmickTypes[0].desc, "", "📁", "🗑" };
    }

    // 「＋アイテム追加」ボタンから呼ばれる、新規アイテム行の初期値一式。考え方はGetDefaultEnemyRowと同じ
    private object[] GetDefaultItemRow()
    {
        string newId = MakeUniqueSequentialId(dgvItems, "item_");
        return new object[] { AssetIcons.ForItem(ItemTypes[0].type), newId, "新しいアイテム", ItemTypes[0].desc, "", "", "📁", "🗑" };
    }

    // プレビューは詳細フォーム（AssetManagerPageControl.Ui.cs）が出す。

    // ==== 機能: 敵/ギミックごとに調整可能な挙動パラメータ (Configurable Behavior Parameters, 通称 M1) ====

    // _enemyParams辞書から、この行に対応するEnemyDefを取り出す。まだ紐づいていない行（例えば
    // 「＋敵追加」で追加した直後の新規行）の場合は、この場で空のEnemyDefを新規作成して辞書へ登録してから返す。
    // これにより呼び出し側は「まだ存在するか」を気にせず常に非nullのEnemyDefを受け取れる。
    private EnemyDef GetOrCreateEnemyParams(DataGridViewRow row)
    {
        if (!_enemyParams.TryGetValue(row, out var def)) { def = new EnemyDef(); _enemyParams[row] = def; }
        return def;
    }

    // GetOrCreateEnemyParamsのギミック版。考え方は完全に同じ
    private GimmickDef GetOrCreateGimmickParams(DataGridViewRow row)
    {
        if (!_gimmickParams.TryGetValue(row, out var def)) { def = new GimmickDef(); _gimmickParams[row] = def; }
        return def;
    }

    // 機能: 複数パーツからなる複合オブジェクト (Composite Multi-Part Objects, 通称 Parts-M7)
    // GetOrCreateEnemyParamsのアイテム版。考え方は完全に同じ
    private ItemDef GetOrCreateItemParams(DataGridViewRow row)
    {
        if (!_itemParams.TryGetValue(row, out var def)) { def = new ItemDef(); _itemParams[row] = def; }
        return def;
    }

    // 機能追加: UI改善 — タブ廃止に伴い、「現在操作対象とみなす種別」をタブのインデックスではなく
    // 「どのグリッド/リストに選択中の行があるか」から判定する（同時に選択できるのは1つのみになるよう
    // 各グリッドのSelectionChangedで他を解除する。ClearOtherSelections参照）。
    private enum AssetKind { None = -1, Enemy = 0, Gimmick = 1, Item = 2, CommonEvent = 3 }

    // いま選んでいる物の種別を返す（何も選んでいなければ None）。
    // 以前は4つの表・リストのどれに選択行があるかで判定していたが、いまは一覧のカードで選ぶので、選択状態を自分で持っている。
    private AssetKind GetActiveKind()
    {
        if (_curCe != null) return AssetKind.CommonEvent;
        if (_curDgv == null || _curRow == null) return AssetKind.None;
        return KindOf(_curDgv);
    }

    // 選択中の行のtype_enumを、そのグリッドのコンボボックス列から読み取る（ReadEnemies/ReadGimmicksと同じ判定方式）
    private static int GetSelectedTypeEnum(DataGridViewRow row)
    {
        if (row.Cells["type_enum"] is DataGridViewComboBoxCell combo)
        {
            var vals = (string[]?)combo.DataSource;
            if (vals != null)
            {
                int idx = Array.IndexOf(vals, combo.Value?.ToString() ?? "");
                if (idx >= 0) return idx;
            }
        }
        return 0;
    }

    // 機能追加: UI改善 — グリッドのicon列を、行のtype_enum(選択中の値)に応じたAssetIconsの絵文字で更新する。
    // type_enumコンボボックスの値が変わるたび(CellValueChanged)に呼ばれ、ユーザーがタイプを切り替えたら
    // 一覧の見た目（先頭の絵文字アイコン）も即座に連動して変わるようにしている。
    // isEnemy/isGimmickの2つのbool引数で「アイテム」も含めた3種別のどれかを判別している
    // （isEnemy=false かつ isGimmick=false ならアイテム、という消去法の判定方式）。
    private void RefreshIconCell(DataGridView dgv, int rowIndex, bool isEnemy, bool isGimmick)
    {
        if (rowIndex < 0 || rowIndex >= dgv.Rows.Count) return;
        int typeEnum = GetSelectedTypeEnum(dgv.Rows[rowIndex]);
        string icon = isEnemy ? AssetIcons.ForEnemy(typeEnum) : isGimmick ? AssetIcons.ForGimmick(typeEnum) : AssetIcons.ForItem(typeEnum);
        dgv.Rows[rowIndex].Cells["icon"].Value = icon;
    }

    // 機能: ブロック(パズル)組み立て式の挙動スクリプティング (Puzzle-like Behavior Scripting, 通称 M6)
    // 現在選択中のタブ・行がtype_enum=20(敵)/24(ギミック)＝カスタムスクリプトであれば
    // ブロックエディタを開き、OKで閉じたらそのEnemyDef/GimmickDef.scriptへ書き戻す。
    // これらの定数は、EnemyTypes/GimmickTypes配列における「カスタムスクリプト」の項目のtype番号と
    // 一致させる必要がある（配列側の定義を変更した場合はここも合わせて変更しないと判定がずれる）。
    private const int CustomScriptEnemyType = 20;
    private const int CustomScriptGimmickType = 24;

    // いまの編集内容を、確認ダイアログなしでアセットフォルダへ書き出す（「敵の動きを調整」の「ゲームで試す」用）。
    // 通常の保存(BtnSave_Click)と違って、警告の確認もメッセージも出さず、画面も閉じない。失敗したら理由を返す。
    public bool SaveAssetsQuietly(out string error)
    {
        error = "";
        try
        {
            assets.Enemies = ReadEnemies();
            assets.Gimmicks = ReadGimmicks();
            assets.Items = ReadItems();
            assets.CommonEvents = _commonEvents;
            assets.SaveToFolder(assetsPath);
            return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    // 「🎛 敵の動きを調整」。選んでいる敵の挙動パラメータを、専用の画面で調整する。
    private void BtnEnemyTune_Click()
    {
        if (SelRow(dgvEnemies) == null)
        {
            MessageBox.Show("調整したい敵の行を選んでから押してください。", "敵の動きを調整", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var row = SelRow(dgvEnemies)!;
        var def = GetOrCreateEnemyParams(row);
        int typeEnum = GetSelectedTypeEnum(row);
        EnemyTuneRequested?.Invoke($"敵: {row.Cells["id"].Value}", row.Cells["id"].Value?.ToString() ?? "", def, typeEnum, () =>
        {
            // 右の数値欄にも、調整した値を反映する
            UpdateBehaviorParamsPanel(dgvEnemies, AssetKind.Enemy);
        });
    }

    private void BtnBehaviorScript_Click()
    {
        var kind = GetActiveKind();
        if (kind == AssetKind.Enemy)
        {
            var row = SelRow(dgvEnemies)!;
            if (GetSelectedTypeEnum(row) != CustomScriptEnemyType)
            {
                MessageBox.Show("挙動スクリプトは、タイプが「20 = カスタムスクリプト」の敵にのみ設定できます。\nタイプ列で切り替えてからお試しください。", "対象外", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var def = GetOrCreateEnemyParams(row);
            BehaviorScriptEditRequested?.Invoke($"敵: {row.Cells["id"].Value}", def.script, script => def.script = script);
        }
        else if (kind == AssetKind.Gimmick)
        {
            var row = SelRow(dgvGimmicks)!;
            if (GetSelectedTypeEnum(row) != CustomScriptGimmickType)
            {
                MessageBox.Show("挙動スクリプトは、タイプが「24 = カスタムスクリプト」のギミックにのみ設定できます。\nタイプ列で切り替えてからお試しください。", "対象外", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var def = GetOrCreateGimmickParams(row);
            BehaviorScriptEditRequested?.Invoke($"ギミック: {row.Cells["id"].Value}", def.script, script => def.script = script);
        }
        else
        {
            MessageBox.Show("挙動スクリプトは「敵」または「ギミック」を選択してからお使いください。", "対象外", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    // 機能: 複数パーツからなる複合オブジェクト (Composite Multi-Part Objects, 通称 Parts-M7)
    // 敵/ギミック/アイテムいずれのタブでも、タイプ(type_enum)に関係なく使える
    // （パーツは親のタイプとは独立して機能するため、挙動スクリプトのようなタイプ制限は設けない）
    // 「✨ 敵をテンプレートから作る」。複数のパーツで動く敵の「型」（多節体・砲身・目・舌・翼・尻尾・はさみ…）を選び、
    // 画像と数値を決めると、その型が勧める設定（タイプ・HP・大きさ・体節の間隔など）と、パーツ・スクリプト一式の入った
    // 新しい敵が1体、敵の一覧に追加される。追加したあとも、通常の敵と同じように、各項目・パーツを自由に直せる。
    //
    // 以前は、複数パーツの敵を作るには「敵を追加 → タイプを選ぶ → パーツ編集でパーツを1つずつ作り、スクリプトも自分で組む」
    // しかなく、既存の敵（いもむし・砲台・ベロなど）の動きを別の絵で使い回すには、JSONを開いて式を写すしかなかった。
    private void BtnNewEnemyFromTemplate_Click()
    {
        using var dlg = new PartTemplatePickerForm(projectRoot, "", 32f, 32f, 0, createEnemyMode: true);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedTemplate == null || dlg.Suggestion == null) return;
        CreateEnemyFromTemplate(dlg.SelectedTemplate, dlg.Suggestion, dlg.ResultParts, dlg.BodySpritePath);
        ReselectCurrent();
    }

    // 型の結果から、敵の行を1つ作って一覧へ加える（ダイアログを使わずに呼べるよう、処理を分けてある）。
    // 戻り値は追加した行。
    private DataGridViewRow CreateEnemyFromTemplate(PartTemplate tpl, EnemySuggestion sg, List<PartDef> parts, string bodySprite)
    {
        AddRow(dgvEnemies, GetDefaultEnemyRow());
        var row = dgvEnemies.Rows[dgvEnemies.Rows.Count - 1];
        // 「どのタイプにも合う」型(TypeEnum=-1)は、既定のタイプのまま。ユーザーがあとで選ぶ。
        if (sg.TypeEnum >= 0)
        {
            var t = EnemyTypes.FirstOrDefault(x => x.type == sg.TypeEnum);
            if (t.desc != null) row.Cells["type_enum"].Value = t.desc;
        }
        row.Cells["name"].Value = string.IsNullOrEmpty(sg.BaseName) ? "新敵" : sg.BaseName + "（" + tpl.Name.Split(' ').Last() + "）";
        row.Cells["hp"].Value = sg.Hp;
        row.Cells["width"].Value = sg.Width;
        row.Cells["height"].Value = sg.Height;
        // 当たり判定は、本体の大きさと同じにしておく（パーツの位置は、この判定の左上を原点に決めているため）
        row.Cells["hitboxOffsetX"].Value = 0;
        row.Cells["hitboxOffsetY"].Value = 0;
        row.Cells["hitboxWidth"].Value = sg.Width;
        row.Cells["hitboxHeight"].Value = sg.Height;
        row.Cells["scale"].Value = 1f;
        row.Cells["sprite"].Value = bodySprite;
        var def = GetOrCreateEnemyParams(row);
        def.parts = parts.Select(p => p).ToList();
        def.bodyIgnoresTilt = sg.BodyIgnoresTilt;
        def.segmentGap = sg.SegmentGap;
        def.consumePartOnAttack = sg.ConsumePartOnAttack;
        if (sg.EnemyScript != null) def.script = (Newtonsoft.Json.Linq.JArray)sg.EnemyScript.DeepClone();
        return row;
    }

    // 「🎨 色・明るさの敵プリセット」。色を寄せる敵・画面を暗くする敵・行動を切り替える敵などを、
    // タイプ・範囲・色・打ち消せる条件・行動リスト・飾りのパーツまで設定済みの状態で1体追加する。
    private void BtnNewEnemyFromPreset_Click()
    {
        var infos = EnemyPresets.All.Cast<PresetInfo>().ToList();
        using var dlg = new PresetPickerForm("🎨 色・明るさの敵プリセットから作る",
            "色や明るさに関わる敵の完成形です。選ぶと、タイプ・数値・飾りのパーツが入った敵が1体追加されます。追加したあとも、各項目や「🎛 敵の動きを調整」で自由に直せます。",
            infos, "本体の画像（あとから変えられます）", "", projectRoot);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedIndex < 0) return;
        CreateEnemyFromPreset(EnemyPresets.All[dlg.SelectedIndex], dlg.SpritePath);
    }

    // プリセットから敵の行を1つ作る（ダイアログを使わずに呼べるよう、処理を分けてある）。戻り値は追加した行。
    private DataGridViewRow CreateEnemyFromPreset(EnemyPreset p, string bodySprite)
    {
        AddRow(dgvEnemies, GetDefaultEnemyRow());
        var row = dgvEnemies.Rows[dgvEnemies.Rows.Count - 1];
        var t = EnemyTypes.FirstOrDefault(x => x.type == p.TypeEnum);
        if (t.desc != null) row.Cells["type_enum"].Value = t.desc;
        row.Cells["name"].Value = p.BaseName;
        row.Cells["hp"].Value = p.Hp;
        row.Cells["width"].Value = p.Width;
        row.Cells["height"].Value = p.Height;
        row.Cells["hitboxOffsetX"].Value = 0;
        row.Cells["hitboxOffsetY"].Value = 0;
        row.Cells["hitboxWidth"].Value = p.Width;
        row.Cells["hitboxHeight"].Value = p.Height;
        row.Cells["scale"].Value = 1f;
        row.Cells["sprite"].Value = bodySprite;
        var def = GetOrCreateEnemyParams(row);
        p.Apply(def);
        // 飾りのパーツ（色・明るさの型を、プリセットが指定した数値で作る）
        if (!string.IsNullOrEmpty(p.TemplateId))
        {
            var tpl = PartTemplates.All.FirstOrDefault(x => x.Id == p.TemplateId);
            if (tpl != null)
            {
                string partSprite = tpl.UsesBodySprite ? bodySprite
                    : (!string.IsNullOrEmpty(tpl.DefaultSprite) && File.Exists(Path.Combine(projectRoot, tpl.DefaultSprite.Replace('/', Path.DirectorySeparatorChar))) ? tpl.DefaultSprite : bodySprite);
                var v = tpl.NewValues(p.Width, p.Height, partSprite);
                foreach (var kv in p.TemplateParams) v.V[kv.Key] = kv.Value;
                def.parts = tpl.Build(v);
            }
        }
        // 行の値と定義の値をそろえて、右側のパラメータ欄も作り直す
        UpdateBehaviorParamsPanel(dgvEnemies, AssetKind.Enemy);
        RefreshIconCell(dgvEnemies, row.Index, isEnemy: true, isGimmick: false);
        return row;
    }

    // 「🎨 色・明るさのギミックプリセット」。補正スイッチ＋ゲート扉のセット、補正ロック足場、色調ゾーンなどを、
    // 見る値・範囲まで設定済みの状態で追加する（セットのものは、複数の行がまとめて追加される）。
    private void BtnNewGimmickFromPreset_Click()
    {
        var infos = GimmickPresets.All.Cast<PresetInfo>().ToList();
        using var dlg = new PresetPickerForm("🎨 色・明るさのギミックプリセットから作る",
            "カラー補正パネルの値（明るさ・コントラスト・彩度・色相・色温度・色フィルタ）で動くギミックの完成形です。選ぶと、ギミックの行が1〜2個追加されます。",
            infos, "ゲート扉の画像（スイッチ・足場・ゾーンは画像なしで描かれます）", GimmickPresets.FindGateSprite(projectRoot), projectRoot);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedIndex < 0) return;
        CreateGimmicksFromPreset(GimmickPresets.All[dlg.SelectedIndex], dlg.SpritePath);
    }

    // プリセットから、ギミックの行を（セットなら複数）作る。戻り値は追加した行（作った順）。
    private List<DataGridViewRow> CreateGimmicksFromPreset(GimmickPreset p, string gateSprite)
    {
        var made = new List<DataGridViewRow>();
        foreach (var spec in p.Rows)
        {
            AddRow(dgvGimmicks, GetDefaultGimmickRow());
            var row = dgvGimmicks.Rows[dgvGimmicks.Rows.Count - 1];
            row.Cells["id"].Value = MakeUniqueSequentialId(dgvGimmicks, spec.IdPrefix);
            row.Cells["name"].Value = spec.Name;
            var t = GimmickTypes.FirstOrDefault(x => x.type == spec.Type);
            if (t.desc != null) row.Cells["type_enum"].Value = t.desc;
            row.Cells["hitboxOffsetX"].Value = 0;
            row.Cells["hitboxOffsetY"].Value = 0;
            row.Cells["hitboxWidth"].Value = spec.Width;
            row.Cells["hitboxHeight"].Value = spec.Height;
            row.Cells["sprite"].Value = spec.UsesUserSprite ? gateSprite : "";
            var def = GetOrCreateGimmickParams(row);
            spec.Apply(def);
            RefreshIconCell(dgvGimmicks, row.Index, isEnemy: false, isGimmick: true);
            made.Add(row);
        }
        if (made.Count > 0)
        {
            SelectRow(dgvGimmicks, made[0]);
        }
        return made;
    }

    // 型の一覧（番号, "N = 名前 (English)", 説明）から、画面に出す短い名前（「名前」だけ）を取り出す
    private static string ShortTypeName((int type, string desc, string detail)[] list, int type)
    {
        foreach (var (t, desc, _) in list)
        {
            if (t != type) continue;
            string s = desc;
            int eq = s.IndexOf('=');
            if (eq >= 0) s = s[(eq + 1)..].Trim();
            int paren = s.IndexOf('(');
            if (paren > 0) s = s[..paren].Trim();
            return s;
        }
        return "";
    }

    private void BtnPartsEditor_Click()
    {
        var kind = GetActiveKind();
        if (kind == AssetKind.Enemy)
        {
            var row = SelRow(dgvEnemies)!;
            var def = GetOrCreateEnemyParams(row);
            string sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            int et = GetSelectedTypeEnum(row);
            var eowner = new PartOwnerInfo { Kind = "enemy", TypeEnum = et, TypeName = ShortTypeName(EnemyTypes, et),
                NoScale = def.noScale, NoRotate = def.noRotate, NoFlip = def.noFlip, NoPause = def.noPause, NoRewind = def.noRewind };
            int hw = IntCell(row, "hitboxWidth", 0), hh = IntCell(row, "hitboxHeight", 0);
            // 敵の本体の絵は「絵を収める箱」(幅・高さ) に縦横比を保って収めて描く
            OpenPartsEditor($"敵: {row.Cells["id"].Value}", def.parts, def.body, b => def.body = b, p => def.parts = p,
                sprite, hw, hh, IntCell(row, "width", hw), IntCell(row, "height", hh), false, eowner);
        }
        else if (kind == AssetKind.Gimmick)
        {
            var row = SelRow(dgvGimmicks)!;
            var def = GetOrCreateGimmickParams(row);
            string sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            int gt = GetSelectedTypeEnum(row);
            var gowner = new PartOwnerInfo { Kind = "gimmick", TypeEnum = gt, TypeName = ShortTypeName(GimmickTypes, gt),
                NoScale = def.noScale, NoRotate = def.noRotate, NoFlip = def.noFlip, NoPause = def.noPause, NoRewind = def.noRewind };
            int hw = IntCell(row, "hitboxWidth", 0), hh = IntCell(row, "hitboxHeight", 0);
            // ギミックの本体の絵は、置いた大きさいっぱいに縦横別倍率で伸ばして描く
            OpenPartsEditor($"ギミック: {row.Cells["id"].Value}", def.parts, def.body, b => def.body = b, p => def.parts = p,
                sprite, hw, hh, hw, hh, true, gowner);
        }
        else if (kind == AssetKind.Item)
        {
            var row = SelRow(dgvItems)!;
            var def = GetOrCreateItemParams(row);
            string sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            int hw = IntCell(row, "hitboxWidth", 0), hh = IntCell(row, "hitboxHeight", 0);
            OpenPartsEditor($"アイテム: {row.Cells["id"].Value}", def.parts, def.body, b => def.body = b, p => def.parts = p,
                sprite, hw, hh, hw, hh, true, new PartOwnerInfo { Kind = "item", TypeEnum = GetSelectedTypeEnum(row) });
        }
        else
        {
            MessageBox.Show("パーツ編集は「敵」「ギミック」「アイテム」のいずれかを選択してからお使いください。", "対象外", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    // パーツ編集を開く。一覧の先頭に「★本体」（「画像を選ぶ」の絵）の行を足して渡し、
    // 閉じたら本体の行と、ほかのパーツに分けて持ち主へ戻す（BodyPart.cs 参照）。
    // 画像がまだ選ばれていないときは本体の行を出さない（動かす絵が無いため）。
    private void OpenPartsEditor(string label, List<PartDef> storedParts, PartDef? storedBody, Action<PartDef?> setBody, Action<List<PartDef>> setParts,
                                 string sprite, int hitW, int hitH, float boxW, float boxH, bool stretch, PartOwnerInfo owner)
    {
        bool offer = !string.IsNullOrWhiteSpace(sprite);
        float hw = hitW > 0 ? hitW : (boxW > 0 ? boxW : 32f), hh = hitH > 0 ? hitH : (boxH > 0 ? boxH : 32f);
        if (boxW <= 0) boxW = hw;
        if (boxH <= 0) boxH = hh;
        var list = new List<PartDef>();
        if (offer) list.Add(BodyPart.ToEditRow(storedBody, sprite, hw, hh, boxW, boxH, stretch));
        list.AddRange(storedParts);
        PartsEditRequested?.Invoke(label, list, sprite, hitW, hitH, owner, edited =>
        {
            var (body, rest) = BodyPart.Split(edited, hw, hh, boxW, boxH);
            setParts(rest);
            if (offer) setBody(body);
        });
    }

    // 機能追加: UI改善（提案書 CUT-2/AM-1という項目に対応）— コンボボックスの数字入り文字列から選ぶのではなく、
    // アイコン・名前・平易な言葉での説明が並んだカード一覧をクリックしてタイプを選べるようにする。
    // 選択結果は既存のtype_enumコンボボックス列(desc文字列で管理)へそのまま書き戻すため、
    // ステージ側の読み込み/保存ロジックには一切手を入れていない。
    private void BtnTypeCardPicker_Click()
    {
        var kind = GetActiveKind();
        DataGridView? dgv = kind switch { AssetKind.Enemy => dgvEnemies, AssetKind.Gimmick => dgvGimmicks, AssetKind.Item => dgvItems, _ => null };
        if (dgv == null || SelRow(dgv) == null)
        {
            MessageBox.Show("タイプ選択は「敵」「ギミック」「アイテム」のいずれかの行を選択してからお使いください。", "対象外", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var row = SelRow(dgv)!;
        // type_enum列がコンボボックス列でなければ(想定外の状況)、以降の処理を安全にあきらめる
        if (row.Cells["type_enum"] is not DataGridViewComboBoxCell combo) return;

        // 選択中の種別に応じたタイプ一覧(EnemyTypes/GimmickTypes/ItemTypes)を、カード表示用のicon付きの
        // タプルへ変換する。アイコンはAssetIcons側の対応するFor◯◯メソッドから取得している。
        var options = kind switch
        {
            AssetKind.Enemy => EnemyTypes.Select(t => (t.type, desc: ShortTypeName(EnemyTypes, t.type), t.detail, icon: AssetIcons.ForEnemy(t.type))).ToList(), // 表示は短い日本語名だけ
            AssetKind.Gimmick => GimmickTypes.Select(t => (t.type, desc: ShortTypeName(GimmickTypes, t.type), t.detail, icon: AssetIcons.ForGimmick(t.type))).ToList(),
            _ => ItemTypes.Select(t => (t.type, desc: ShortTypeName(ItemTypes, t.type), t.detail, icon: AssetIcons.ForItem(t.type))).ToList(),
        };
        int current = GetSelectedTypeEnum(row);
        // カード選択ダイアログをモーダルで開く。キャンセルされた場合やSelectedTypeが未設定(-1)のままの場合は何もしない
        using var picker = new TypeCardPickerForm(options, current);
        if (picker.ShowDialog() != DialogResult.OK || picker.SelectedType < 0) return;

        // 選ばれたtype番号を、既存のコンボボックス列が使っているdesc文字列(表示名)に変換して書き戻す。
        // こうすることで、カードから選んでもコンボボックスから選んでも内部的には全く同じ形式のデータになり、
        // 保存処理(ReadEnemies等)側の実装を変更する必要がない。
        var vals = (string[]?)combo.DataSource;
        if (vals == null || picker.SelectedType >= vals.Length) return;
        combo.Value = vals[picker.SelectedType];
        // タイプが変わったので、挙動パラメータパネルとアイコン表示も手動で更新しておく
        // （コンボボックスの値をコード側からセットした場合、CellValueChangedが発火しないことがあるための保険）
        UpdateBehaviorParamsPanel(dgv, kind);
        RefreshIconCell(dgv, row.Index, isEnemy: kind == AssetKind.Enemy, isGimmick: kind == AssetKind.Gimmick);
    }

    // タイプごとの調整項目の画面は、AssetManagerPageControl.Ui.cs の BuildBehaviorSections が組み立てる。

    // ===== データ読み込み =====
    // コンストラクタから一度だけ呼ばれる。assets(コンストラクタで渡された既存の定義データ)の内容を
    // 敵/ギミック/アイテムそれぞれのDataGridViewへ1行ずつ流し込んで、グリッドの表示を初期化する。
    // コモンイベント側は既にコンストラクタで_commonEventsへ複製済みのため、ここでは扱わない
    // （表示自体はInitUI内のRefreshCommonEventsList呼び出しで行われる）。
    private void LoadData()
    {
        dgvEnemies.Rows.Clear();
        _enemyParams.Clear();
        foreach (var e in assets.Enemies)
        {
            // 保存済みJSON側のtype_enumが、現在のEnemyTypes定義に存在しない番号になっている場合
            // （例えば古いバージョンで定義されていたタイプ番号を削除した後にファイルを読み込んだ場合など）に
            // 備えたフォールバック処理。コンボボックスのDataSourceに存在しない値を設定すると
            // DataError（HandleDataError参照）が発生してしまうため、警告ログを残した上でtype_enum=0に丸める。
            string typeLabel = EnemyTypes.FirstOrDefault(t => t.type == e.type_enum).desc;
            if (string.IsNullOrEmpty(typeLabel) || !EnemyTypes.Any(t => t.desc == typeLabel))
            {
                System.IO.File.AppendAllText(Path.Combine(AppPaths.LogsDir, "warning_log.txt"), $"[WARNING] AssetManagerForm: Enemy ID '{e.id}' has invalid type_enum '{e.type_enum}'. Auto-converted to default.\n");
                typeLabel = EnemyTypes[0].desc;
            }
            dgvEnemies.Rows.Add(AssetIcons.ForEnemy(e.type_enum), e.id, e.name, typeLabel, e.hp, e.width, e.height, e.hitboxOffsetX, e.hitboxOffsetY, e.hitboxWidth, e.hitboxHeight, e.scale, e.sprite, "🎯", "📏", "📁", "🗑");
            // 機能: 敵/ギミックごとに調整可能な挙動パラメータ (M1) — 行オブジェクトに紐づけて挙動パラメータ本体を保持する。
            // ここでは新しくEnemyDefを作り直すのではなく、assetsから読み込んだeそのものを紐づけている点に注意
            // （こうしないと、JSONに保存されていた挙動パラメータ・SE設定・スクリプト等の情報が失われてしまう）
            _enemyParams[dgvEnemies.Rows[dgvEnemies.Rows.Count - 1]] = e;
        }

        dgvGimmicks.Rows.Clear();
        _gimmickParams.Clear();
        foreach (var g in assets.Gimmicks)
        {
            // 敵と同様、type_enumが現在の定義に存在しない場合のフォールバック（詳細は敵側のコメント参照）
            string typeLabel = GimmickTypes.FirstOrDefault(t => t.type == g.type_enum).desc;
            if (string.IsNullOrEmpty(typeLabel) || !GimmickTypes.Any(t => t.desc == typeLabel))
            {
                System.IO.File.AppendAllText(Path.Combine(AppPaths.LogsDir, "warning_log.txt"), $"[WARNING] AssetManagerForm: Gimmick ID '{g.id}' has invalid type_enum '{g.type_enum}'. Auto-converted to default.\n");
                typeLabel = GimmickTypes[0].desc;
            }
            dgvGimmicks.Rows.Add(AssetIcons.ForGimmick(g.type_enum), g.id, g.name, typeLabel, g.hitboxOffsetX, g.hitboxOffsetY, g.hitboxWidth, g.hitboxHeight, g.sprite, "🎯", "📁", "🗑");
            _gimmickParams[dgvGimmicks.Rows[dgvGimmicks.Rows.Count - 1]] = g;
        }

        dgvItems.Rows.Clear();
        _itemParams.Clear();
        foreach (var i in assets.Items)
        {
            // 敵・ギミックと同様のフォールバック処理（詳細は敵側のコメント参照）
            string typeLabel = ItemTypes.FirstOrDefault(t => t.type == i.type_enum).desc;
            if (string.IsNullOrEmpty(typeLabel) || !ItemTypes.Any(t => t.desc == typeLabel))
            {
                System.IO.File.AppendAllText(Path.Combine(AppPaths.LogsDir, "warning_log.txt"), $"[WARNING] AssetManagerForm: Item ID '{i.id}' has invalid type_enum '{i.type_enum}'. Auto-converted to default.\n");
                typeLabel = ItemTypes[0].desc;
            }
            dgvItems.Rows.Add(AssetIcons.ForItem(i.type_enum), i.id, i.name, typeLabel, i.hitboxOffsetX, i.hitboxOffsetY, i.hitboxWidth, i.hitboxHeight, i.sprite, i.grant_ability, "🎯", "📁", "🗑");
            // 機能: 複数パーツからなる複合オブジェクト (Parts-M7) — 行オブジェクトに紐づけて非グリッド項目(parts等)を保持する
            _itemParams[dgvItems.Rows[dgvItems.Rows.Count - 1]] = i;
        }
    }

    // 機能追加: UI改善（提案書のCUT-3という項目に対応）— ID重複や画像未設定のまま保存すると、ステージ側からの参照が
    // 意図せず別の定義を指してしまったり、ゲーム内で表示されないままになったりして気づきにくい。
    // そこで保存の直前にこのメソッドで軽い自己診断を行い、問題があれば警告文の一覧を返す
    // （呼び出し元のBtnSave_Clickでは、警告が1件でもあればユーザーに続行するかどうかを確認する）。
    // 戻り値の警告文は「保存を止める」ものではなく、あくまで注意喚起であることに留意（保存自体は続行できる）。
    private static List<string> ValidateAssets(List<EnemyDef> enemies, List<GimmickDef> gimmicks, List<ItemDef> items, List<CommonEventDef> commonEvents)
    {
        var warnings = new List<string>();

        // 同じ種別のリスト内でidが重複している項目をまとめて検出するローカル関数。
        // idSelでリスト要素からid文字列を取り出す方法を渡すことで、敵/ギミック/アイテム/コモンイベントの
        // 4種類すべてに対して同じロジックを使い回している。
        void CheckDup<T>(List<T> list, Func<T, string> idSel, string kind)
        {
            var dups = list.GroupBy(idSel).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dups.Count > 0)
                warnings.Add($"{kind}のIDが重複しています: {string.Join(", ", dups)}（後に定義した方だけが有効になります）。");
        }
        CheckDup(enemies, e => e.id, "敵");
        CheckDup(gimmicks, g => g.id, "ギミック");
        CheckDup(items, i => i.id, "アイテム");
        CheckDup(commonEvents, c => c.id, "コモンイベント");

        // 画像パスが空のまま保存しようとしている敵を検出する（ギミック/アイテムは画像が無くても
        // 致命的ではないケースがあるため、ここでは敵のみをチェック対象にしている）
        var noSpriteEnemies = enemies.Where(e => string.IsNullOrWhiteSpace(e.sprite)).Select(e => e.id).ToList();
        if (noSpriteEnemies.Count > 0)
            warnings.Add($"画像が未設定の敵があります (ID: {string.Join(", ", noSpriteEnemies)})。ゲーム内で表示されません。");

        return warnings;
    }

    // ===== 保存 =====
    // 「保存して閉じる」ボタンのクリックハンドラ。グリッドの内容をEnemyDef/GimmickDef/ItemDefの
    // リストへ変換し、ValidateAssetsで軽く自己診断してから、実際にassets.SaveToFolderでJSONへ書き出す。
    private void BtnSave_Click(object? sender, EventArgs e)
    {
        var enemies = ReadEnemies();
        var gimmicks = ReadGimmicks();
        var items = ReadItems();

        // 保存前バリデーション。ID重複や画像未設定などの警告があれば、内容を一覧表示した上で
        // 「それでも保存するか」をユーザーに確認する。警告はあくまで注意喚起であり保存を強制的に止めはしない。
        var warnings = ValidateAssets(enemies, gimmicks, items, _commonEvents);
        if (warnings.Count > 0)
        {
            // 警告が大量にある場合にメッセージボックスが際限なく縦長にならないよう、先頭8件だけ表示し
            // それ以上は「…他◯件」という形でまとめる
            string msg = "保存前に確認してください:\n\n" +
                string.Join("\n", warnings.Take(8)) +
                (warnings.Count > 8 ? $"\n…他{warnings.Count - 8}件" : "") +
                "\n\nこのまま保存しますか？";
            if (MessageBox.Show(msg, "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        }

        // 読み取ったリストをassets本体へ反映し、assetsPathフォルダへJSONとして書き出す
        assets.Enemies = enemies;
        assets.Gimmicks = gimmicks;
        assets.Items = items;
        assets.CommonEvents = _commonEvents;
        assets.SaveToFolder(assetsPath);
        // 以前はここで「保存しました！（ゲームを再ビルドすると反映されます）」のダイアログを毎回出していた。
        // OK を押すまで手が止まるうえ、ゲームは起動のたびに assets を読み直すので再ビルドは要らず、案内として誤っていた。
        // 保存できたことは、呼び出し側（アセット管理ウィンドウ）が下の帯に表示する。
        // このUserControlはFormのClose()を持たないため、保存完了をホスト側に伝えるためのイベントを発火する
        // （クラス冒頭のコメント参照。ホスト側がこれを購読してForm.Close()やGoBack()を呼ぶ）
        _dirty = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    // 敵グリッド(dgvEnemies)の全行を読み取り、EnemyDefのリストへ変換する。BtnSave_Clickから呼ばれる。
    private List<EnemyDef> ReadEnemies()
    {
        var list = new List<EnemyDef>();
        foreach (DataGridViewRow row in dgvEnemies.Rows)
        {
            // DataGridViewは末尾に「新規行を入力するための空行」を自動的に持つため、それは読み飛ばす
            if (row.IsNewRow) continue;
            string? id = row.Cells["id"].Value?.ToString();
            // idが空の行（データが実質的に未入力の行）は保存対象から除外する
            if (string.IsNullOrWhiteSpace(id)) continue;

            // type_enum: コンボボックスの選択インデックスから取得。
            // 以下の2段階の処理になっているのは、
            // (1)まずdesc文字列に含まれる番号や単語からのゆるい文字列一致で候補を探し、
            // (2)その後、実際のDataGridViewComboBoxCellとしての選択値インデックス取得を試みて、
            //    見つかればそちらの結果で上書きする、というフォールバック構成になっているため。
            // 通常時は(2)が必ず成功して(1)の結果を上書きするが、何らかの理由でセルがコンボボックスとして
            // 認識できない状況（例外的なケース）でも(1)の緩い一致により大きく外れた値にはなりにくいよう
            // 保険をかけている。
            int typeIdx = 0;
            string typeStr = row.Cells["type_enum"].Value?.ToString() ?? "";
            for (int i = 0; i < EnemyTypes.Length; i++)
                if (EnemyTypes[i].desc.Split('=')[1].Trim().Split(' ')[0] == typeStr ||
                    typeStr == i.ToString() || EnemyTypes[i].desc.Contains(typeStr)) { typeIdx = i; break; }
            // ComboBoxのインデックスで取得試み（こちらが取得できれば上の緩い一致より優先して採用する）
            if (row.Cells["type_enum"] is DataGridViewComboBoxCell combo)
            {
                var vals = (string[]?)combo.DataSource;
                if (vals != null)
                {
                    int foundIdx = Array.IndexOf(vals, combo.Value?.ToString() ?? "");
                    if (foundIdx >= 0) typeIdx = foundIdx;
                }
            }

            // 機能: 敵/ギミックごとに調整可能な挙動パラメータ (M1) — 行に紐づく保持済みEnemyDef（挙動パラメータ・SE等を保持）を
            // 土台にし、グリッドで編集可能な基本フィールドだけをそこへ反映する（新規に作り直すと挙動パラメータが失われるため）
            var def = GetOrCreateEnemyParams(row);
            def.id = id;
            def.name = row.Cells["name"].Value?.ToString() ?? "";
            def.type_enum = typeIdx;
            def.hp = IntCell(row, "hp", 3);
            def.width = IntCell(row, "width", 32);
            def.height = IntCell(row, "height", 32);
            def.hitboxOffsetX = IntCell(row, "hitboxOffsetX", 0);
            def.hitboxOffsetY = IntCell(row, "hitboxOffsetY", 0);
            def.hitboxWidth = IntCell(row, "hitboxWidth", 32);
            def.hitboxHeight = IntCell(row, "hitboxHeight", 32);
            def.scale = FloatCell(row, "scale", 1.0f);
            def.sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            list.Add(def);
        }
        return list;
    }

    // ギミックグリッド(dgvGimmicks)の全行を読み取り、GimmickDefのリストへ変換する。
    // 敵側と異なり、type_enumはComboBoxセルからのインデックス取得のみ（緩い文字列一致のフォールバックは無い）。
    private List<GimmickDef> ReadGimmicks()
    {
        var list = new List<GimmickDef>();
        foreach (DataGridViewRow row in dgvGimmicks.Rows)
        {
            if (row.IsNewRow) continue;
            string? id = row.Cells["id"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(id)) continue;

            int typeIdx = 0;
            if (row.Cells["type_enum"] is DataGridViewComboBoxCell combo)
            {
                var vals = (string[]?)combo.DataSource;
                if (vals != null)
                {
                    int foundIdx = Array.IndexOf(vals, combo.Value?.ToString() ?? "");
                    if (foundIdx >= 0) typeIdx = foundIdx;
                }
            }

            // 機能: 敵/ギミックごとに調整可能な挙動パラメータ (M1) — 行に紐づく保持済みGimmickDef（挙動パラメータ・SE等を保持）を
            // 土台にし、グリッドで編集可能な基本フィールドだけをそこへ反映する
            var def = GetOrCreateGimmickParams(row);
            def.id = id;
            def.name = row.Cells["name"].Value?.ToString() ?? "";
            def.type_enum = typeIdx;
            def.hitboxOffsetX = IntCell(row, "hitboxOffsetX", 0);
            def.hitboxOffsetY = IntCell(row, "hitboxOffsetY", 0);
            def.hitboxWidth = IntCell(row, "hitboxWidth", 32);
            def.hitboxHeight = IntCell(row, "hitboxHeight", 32);
            def.sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            list.Add(def);
        }
        return list;
    }

    // アイテムグリッド(dgvItems)の全行を読み取り、ItemDefのリストへ変換する。考え方はReadGimmicksとほぼ同じだが、
    // grant_ability(付与能力)列も併せて読み取る点がアイテム固有。
    private List<ItemDef> ReadItems()
    {
        var list = new List<ItemDef>();
        foreach (DataGridViewRow row in dgvItems.Rows)
        {
            if (row.IsNewRow) continue;
            string? id = row.Cells["id"].Value?.ToString();
            if (string.IsNullOrWhiteSpace(id)) continue;

            int typeIdx = 0;
            if (row.Cells["type_enum"] is DataGridViewComboBoxCell combo)
            {
                var vals = (string[]?)combo.DataSource;
                if (vals != null)
                {
                    int foundIdx = Array.IndexOf(vals, combo.Value?.ToString() ?? "");
                    if (foundIdx >= 0) typeIdx = foundIdx;
                }
            }

            // 機能: 複数パーツからなる複合オブジェクト (Parts-M7) — 行に紐づく保持済みItemDef（parts等）を
            // 土台にし、グリッドで編集可能な基本フィールドだけをそこへ反映する（新規に作り直すとpartsが失われるため）
            var def = GetOrCreateItemParams(row);
            def.id = id;
            def.name = row.Cells["name"].Value?.ToString() ?? "";
            def.type_enum = typeIdx;
            def.hitboxOffsetX = IntCell(row, "hitboxOffsetX", 0);
            def.hitboxOffsetY = IntCell(row, "hitboxOffsetY", 0);
            def.hitboxWidth = IntCell(row, "hitboxWidth", 32);
            def.hitboxHeight = IntCell(row, "hitboxHeight", 32);
            def.sprite = row.Cells["sprite"].Value?.ToString() ?? "";
            def.grant_ability = row.Cells["grant_ability"].Value?.ToString() ?? "";
            list.Add(def);
        }
        return list;
    }

    // 指定した列のセル値を安全にintへ変換する。数値として解釈できない場合(空文字・不正な文字列等)はdefを返す
    private static int IntCell(DataGridViewRow row, string col, int def = 0)
        => int.TryParse(row.Cells[col].Value?.ToString(), out var v) ? v : def;

    // IntCellのfloat版。scale等の小数値を持つ列の読み取りに使う
    private static float FloatCell(DataGridViewRow row, string col, float def = 0f)
        => float.TryParse(row.Cells[col].Value?.ToString(), out var v) ? v : def;

    // ===== コモンイベント =====
    // 一覧への表示は、ほかの物と同じカード一覧（RebuildCards）が行う。
    private void RefreshCommonEventsList() => RebuildCards();

    // 「＋ 新しく作る → コモンイベント」から呼ばれる。衝突しない連番のIDで空のコモンイベントを作り、
    // 編集画面（ホスト側）を開いてもらう。OKされたときだけ一覧へ加える。
    private void AddCommonEvent()
    {
        int n = _commonEvents.Count + 1;
        string newId = $"common_event_{n}";
        while (_commonEvents.Any(c => c.id == newId)) { n++; newId = $"common_event_{n}"; }

        var newEvent = new CommonEventDef { id = newId, name = "新しいコモンイベント" };
        CommonEventEditRequested?.Invoke(newEvent, result =>
        {
            _commonEvents.Add(result);
            _dirty = true;
            _curDgv = null; _curRow = null;
            RebuildCards();
            SelectTarget(AssetKind.CommonEvent, null, null, result);
        });
    }

    // 選んでいるコモンイベントの内容（アクション）を、編集画面で直す。
    private void EditSelectedCommonEvent()
    {
        if (_curCe == null) { MessageBox.Show("編集するコモンイベントを選んでください。"); return; }
        int idx = _commonEvents.IndexOf(_curCe);
        if (idx < 0) return;
        CommonEventEditRequested?.Invoke(_commonEvents[idx], result =>
        {
            _commonEvents[idx] = result;
            _dirty = true;
            RebuildCards();
            SelectTarget(AssetKind.CommonEvent, null, null, result);
        });
    }

    // 選んでいるコモンイベントを、確認してから消す。
    private void DeleteSelectedCommonEvent()
    {
        if (_curCe == null) return;
        if (MessageBox.Show($"コモンイベント「{_curCe.id}」を削除しますか？", "確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        _commonEvents.Remove(_curCe);
        _curCe = null;
        _dirty = true;
        RebuildCards();
        ShowDetailEmpty();
    }

    // ===== 選択行の複製 (MZ風: 似た定義を素早く量産) =====
    // ツールバーの「⧉ 選択行を複製」ボタンから呼ばれる共通の入り口。GetActiveKindで「今どの種別が
    // 選択されているか」を判定し、それぞれの種別専用の複製処理へ振り分ける。
    private void BtnDuplicate_Click(object? sender, EventArgs e)
    {
        switch (GetActiveKind())
        {
            case AssetKind.Enemy: DuplicateEnemyRow(); break;
            case AssetKind.Gimmick: DuplicateGimmickRow(); break;
            case AssetKind.Item: DuplicateItemRow(); break;
            case AssetKind.CommonEvent: DuplicateCommonEvent(); break;
            default: MessageBox.Show("複製する行を選択してください。", "未選択", MessageBoxButtons.OK, MessageBoxIcon.Information); break;
        }
    }

    // 複製元のbaseIdを元に、"baseId_copy"→衝突していれば"baseId_copy2"→"baseId_copy3"…という具合に
    // 衝突しない複製先idを決める。MakeUniqueSequentialId（新規追加用の連番採番）とは用途が異なるための別実装。
    private static string MakeUniqueId(DataGridView dgv, string baseId)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataGridViewRow row in dgv.Rows)
            if (!row.IsNewRow) existing.Add(row.Cells["id"].Value?.ToString() ?? "");

        string candidate = baseId + "_copy";
        int n = 2;
        while (existing.Contains(candidate)) { candidate = $"{baseId}_copy{n}"; n++; }
        return candidate;
    }

    // 敵グリッドで選択中の行を複製する。表示列の値をそのままコピーした新しい行をグリッドへ追加した上で、
    // _enemyParamsに保持している非表示の挙動パラメータ本体もJSONシリアライズ/デシリアライズを介して
    // ディープコピーする（単純に代入するだけだと新旧の行が同じEnemyDefインスタンスを共有してしまい、
    // 片方を編集するともう片方も変わってしまうため）。
    private void DuplicateEnemyRow()
    {
        if (SelRow(dgvEnemies) == null) { MessageBox.Show("複製する行を選択してください。"); return; }
        var r = SelRow(dgvEnemies)!;
        string newId = MakeUniqueId(dgvEnemies, r.Cells["id"].Value?.ToString() ?? "enemy");
        AddRow(dgvEnemies, new object[]
        {
            r.Cells["icon"].Value ?? "👾",
            newId, (r.Cells["name"].Value?.ToString() ?? "") + "のコピー", r.Cells["type_enum"].Value ?? EnemyTypes[0].desc,
            r.Cells["hp"].Value ?? 3, r.Cells["width"].Value ?? 32, r.Cells["height"].Value ?? 32,
            r.Cells["hitboxOffsetX"].Value ?? 0, r.Cells["hitboxOffsetY"].Value ?? 0,
            r.Cells["hitboxWidth"].Value ?? 32, r.Cells["hitboxHeight"].Value ?? 32,
            r.Cells["scale"].Value ?? 1.0f,
            r.Cells["sprite"].Value ?? "", "🎯", "📏", "📁", "🗑"
        });
        // 機能: 敵/ギミックごとに調整可能な挙動パラメータ (M1) — 挙動パラメータもディープコピーして複製する。
        // JSON経由での往復変換（クラス冒頭のコメント参照）を使うことで、参照を共有しない独立したコピーを作れる。
        var srcDef = GetOrCreateEnemyParams(r);
        _enemyParams[dgvEnemies.Rows[dgvEnemies.Rows.Count - 1]] = JsonConvert.DeserializeObject<EnemyDef>(JsonConvert.SerializeObject(srcDef))!;
        ReselectCurrent();
    }

    // ギミックグリッドで選択中の行を複製する。考え方はDuplicateEnemyRowと同じ
    private void DuplicateGimmickRow()
    {
        if (SelRow(dgvGimmicks) == null) { MessageBox.Show("複製する行を選択してください。"); return; }
        var r = SelRow(dgvGimmicks)!;
        string newId = MakeUniqueId(dgvGimmicks, r.Cells["id"].Value?.ToString() ?? "gimmick");
        AddRow(dgvGimmicks, new object[]
        {
            r.Cells["icon"].Value ?? "🔧",
            newId, (r.Cells["name"].Value?.ToString() ?? "") + "のコピー", r.Cells["type_enum"].Value ?? GimmickTypes[0].desc,
            r.Cells["hitboxOffsetX"].Value ?? 0, r.Cells["hitboxOffsetY"].Value ?? 0,
            r.Cells["hitboxWidth"].Value ?? 32, r.Cells["hitboxHeight"].Value ?? 32,
            r.Cells["sprite"].Value ?? "", "🎯", "📁", "🗑"
        });
        // 機能: 敵/ギミックごとに調整可能な挙動パラメータ (M1) — 挙動パラメータもディープコピーして複製する
        var srcDef = GetOrCreateGimmickParams(r);
        _gimmickParams[dgvGimmicks.Rows[dgvGimmicks.Rows.Count - 1]] = JsonConvert.DeserializeObject<GimmickDef>(JsonConvert.SerializeObject(srcDef))!;
        ReselectCurrent();
    }

    // アイテムグリッドで選択中の行を複製する。考え方はDuplicateEnemyRowと同じ
    private void DuplicateItemRow()
    {
        if (SelRow(dgvItems) == null) { MessageBox.Show("複製する行を選択してください。"); return; }
        var r = SelRow(dgvItems)!;
        string newId = MakeUniqueId(dgvItems, r.Cells["id"].Value?.ToString() ?? "item");
        AddRow(dgvItems, new object[]
        {
            r.Cells["icon"].Value ?? "💎",
            newId, (r.Cells["name"].Value?.ToString() ?? "") + "のコピー", r.Cells["type_enum"].Value ?? ItemTypes[0].desc,
            r.Cells["hitboxOffsetX"].Value ?? 0, r.Cells["hitboxOffsetY"].Value ?? 0,
            r.Cells["hitboxWidth"].Value ?? 32, r.Cells["hitboxHeight"].Value ?? 32,
            r.Cells["sprite"].Value ?? "", r.Cells["grant_ability"].Value ?? "", "🎯", "📁", "🗑"
        });
        // 機能: 複数パーツからなる複合オブジェクト (Parts-M7) — parts等の非グリッド項目も複製する
        var srcDef = GetOrCreateItemParams(r);
        _itemParams[dgvItems.Rows[dgvItems.Rows.Count - 1]] = JsonConvert.DeserializeObject<ItemDef>(JsonConvert.SerializeObject(srcDef))!;
        ReselectCurrent();
    }

    // コモンイベントリストで選択中の項目を複製する。グリッド系と違いDataGridViewRowを使わないため、
    // JSONシリアライズではなくactionsリストの要素を1件ずつ新しいEventActionEntryへコピーする方式にしている。
    private void DuplicateCommonEvent()
    {
        if (_curCe == null) { MessageBox.Show("複製するコモンイベントを選択してください。"); return; }
        var src = _curCe;
        var existing = new HashSet<string>(_commonEvents.Select(c => c.id), StringComparer.OrdinalIgnoreCase);
        string newId = src.id + "_copy";
        int n = 2;
        while (existing.Contains(newId)) { newId = $"{src.id}_copy{n}"; n++; }

        _commonEvents.Add(new CommonEventDef
        {
            id = newId,
            name = src.name + "のコピー",
            actions = src.actions.Select(a => new EventActionEntry { action = a.action, param1 = a.param1, param2 = a.param2, delay = a.delay }).ToList()
        });
        _curCe = _commonEvents[^1];
        _dirty = true;
        RebuildCards();
        SelectTarget(AssetKind.CommonEvent, null, null, _curCe);
    }
}

// ======================================================
// TypeCardPickerForm - type_enumを数字入りの文字列から選ぶのではなく、アイコン・名前・平易な説明が
// 並んだ「カード」を一覧表示し、クリックするだけでタイプを選べるようにするための単純なモーダルダイアログ。
// 機能追加: UI改善（提案書のCUT-2/AM-1という項目に対応）
// BtnTypeCardPicker_Click（AssetManagerPageControl側）から呼び出され、選ばれた結果はSelectedTypeプロパティ
// 経由で呼び出し元へ伝わる（DialogResult.OKかどうかも合わせて確認される想定）。
// ======================================================
public class TypeCardPickerForm : Form
{
    // ユーザーがクリックして選んだtype番号。何も選ばれていない(キャンセルされた等)場合は-1のまま
    public int SelectedType { get; private set; } = -1;

    // options: カードとして並べるタイプの一覧 (type番号, 表示名, 詳細説明, 絵文字アイコン) のタプル配列
    // currentType: 現在選択されている（呼び出し元で選ばれていた）type番号。該当するカードをハイライト表示するために使う
    public TypeCardPickerForm(List<(int type, string desc, string detail, string icon)> options, int currentType)
    {
        Text = "🔍 タイプをカードから選ぶ";
        Size = new Size(560, 640);
        MinimumSize = new Size(420, 360);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Meiryo UI", 9);

        // 画面上部の操作案内ラベル
        var lblHint = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            Padding = new Padding(8, 6, 8, 0),
            Text = "カードをクリックすると、そのタイプを選んで閉じます。",
            Font = new Font(Font.FontFamily, 8f),
            ForeColor = Color.DarkSlateGray,
        };

        // カードを縦に並べるスクロール可能なリストパネル
        var pnlList = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(8),
        };

        // optionsの1件ずつを「見出し(アイコン+タイプ名)＋詳細説明」を縦に積んだ1枚のカード(Panel)として組み立てる
        foreach (var opt in options)
        {
            // 現在選択中のtype番号と一致するカードは背景色を薄い黄色にして目立たせ、「（現在選択中）」の文言も添える
            bool isCurrent = opt.type == currentType;
            var card = new Panel
            {
                Width = 500,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = isCurrent ? Color.FromArgb(255, 248, 220) : Color.White,
                Margin = new Padding(2, 2, 2, 6),
                Padding = new Padding(8),
                Cursor = Cursors.Hand,
            };
            var inner = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            var lblHead = new Label
            {
                AutoSize = true,
                Text = $"{opt.icon}  {opt.desc}" + (isCurrent ? "　（現在選択中）" : ""),
                Font = new Font(Font, FontStyle.Bold),
            };
            var lblDetail = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(470, 0),
                Text = opt.detail,
                ForeColor = Color.DimGray,
                Font = new Font(Font.FontFamily, 8f),
                Margin = new Padding(0, 4, 0, 0),
            };
            inner.Controls.Add(lblHead);
            inner.Controls.Add(lblDetail);
            card.Controls.Add(inner);

            // このカードがクリックされたときにSelectedTypeへ結果を設定し、DialogResult.OKでダイアログを閉じる
            // ローカル関数。foreachのイテレーション変数(opt.type)をラムダ式内でそのまま使うと、ループが進むたびに
            // 参照先が変わって全カードが最後の値を指してしまう問題があるため、capturedTypeへ一度コピーしてから使う。
            int capturedType = opt.type;
            void Choose()
            {
                SelectedType = capturedType;
                DialogResult = DialogResult.OK;
                Close();
            }
            card.Click += (s, e) => Choose();
            // カード自体だけでなく、その中の見出しラベル・詳細ラベル等の子孫コントロール上をクリックしても
            // 同じように選択が反応するよう、再帰的に取得した全子孫コントロールにもClickハンドラを配線する
            // （そうしないと、ラベルの文字の上をクリックしたときだけ反応しない、という体験になってしまう）。
            foreach (var c in AllDescendants(card)) c.Click += (s, e) => Choose();
            // カーソルも同様に、カード全体のどこにマウスを乗せても「クリックできる」ことが分かる手の形にする
            foreach (var c in AllDescendants(card)) c.Cursor = Cursors.Hand;

            pnlList.Controls.Add(card);
        }

        // 下部の「キャンセル」ボタン。押すとDialogResult.Cancelでダイアログが閉じ、SelectedTypeは-1のままになる
        var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 46 };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        var btnCancel = new Button { Text = "キャンセル", DialogResult = DialogResult.Cancel, AutoSize = true, Padding = new Padding(10, 5, 10, 5) };
        flow.Controls.Add(btnCancel);
        pnlBottom.Controls.Add(flow);
        // CancelButtonに設定しておくことで、Escキーを押した場合もキャンセル扱いで閉じるようになる
        CancelButton = btnCancel;

        Controls.Add(pnlList);
        Controls.Add(pnlBottom);
        Controls.Add(lblHint);
    }

    // rootの配下にある全てのコントロールを、階層の深さに関わらず再帰的に列挙するヘルパー。
    // カード(Panel)の中にFlowLayoutPanel、その中にLabelが2つ、という入れ子構造の全てへ
    // 同じイベントハンドラやカーソル設定を一括で配線するために使っている。
    private static IEnumerable<Control> AllDescendants(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in AllDescendants(c)) yield return d;
        }
    }
}
