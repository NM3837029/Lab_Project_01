using Newtonsoft.Json;

namespace Lab_Editor;

// メイン画面（Form1）の「道具としての使いやすさ」をまとめたファイル。
//
// 2026-11-29 の UI 見直し（docs/lab_editor_ui_audit.md）で足したものを、ここに集めてある：
//   ・ツールと層の切り替えキー（B / E / V / G、1〜4）… Tiled などのマップエディタと同じ割り当て
//   ・拡大・縮小のキー（Ctrl+0 / Ctrl+- / Ctrl++）と、Space+ドラッグのパンで Space がボタンへ行かないようにする処理
//   ・ステータスバーの座標・拡大率表示、Alt+クリックのスポイト
//   ・ステージ一覧の Enter / F2 / Delete / ダブルクリック / 右クリックメニュー
//   ・ウィンドウの大きさ・仕切りの位置・最後に開いたステージを覚えて、次に起動したときに戻す
// 画面の部品そのものは Form1.Designer.cs、データの読み書きは Form1.cs にある。
public partial class Form1
{
    // ===== 初期化 =====
    // コンストラクタの最後で1回だけ呼ぶ。部品（Designer で作ったもの）にイベントをつなぐ。
    private void InitUxConveniences()
    {
        // キャンバス自身がスクロール・拡大したら、スクロールバーと座標表示を合わせ直す。
        mapCanvas.ViewChanged += (_, _) => { SyncScrollBarsFromCanvas(); UpdateCursorLabel(); };
        mapCanvas.CursorMoved += (_, c) => { _lastCursor = c; UpdateCursorLabel(); };
        mapCanvas.TilePickedFromMap += (_, id) =>
        {
            // スポイトで拾ったタイルを、パレットで選んだのと同じ扱いにする（ペンへ切り替わる）。
            tilePanel.SelectTile(id);
            TilePanel_TilePicked(id);
            var name = assets.Tiles.FirstOrDefault(t => t.id == id)?.name;
            ShowStatus($"タイルを拾いました：{(string.IsNullOrEmpty(name) ? "ID " + id : name)}");
        };
        // Alt+クリックのあとに Alt を離すと、Windows はメニューバーへフォーカスを移してしまう。それを1回だけ止める。
        Application.AddMessageFilter(new AltMenuSuppressor());

        // ステージ一覧：中身はファイル名（"Color.json"）のまま持ち、見た目だけ拡張子を外して「Color」と出す。
        // （ほかの処理は Items の文字列をファイル名として使っているので、中身は変えない）
        lstStages.FormattingEnabled = true;
        lstStages.Format += (_, e) => { if (e.ListItem is string f) e.Value = Path.GetFileNameWithoutExtension(f); };
        // ダブルクリックで名前を変える（エクスプローラーの F2 と同じ感覚）。
        lstStages.DoubleClick += (s, e) => { if (lstStages.SelectedItem != null) btnRenameStage_Click(s, e); };
        // 右クリックした行を選んでから、その行のメニューを出す。
        var stageMenu = new ContextMenuStrip();
        stageMenu.Items.Add(new ToolStripMenuItem("テストプレイ", null, btnPlay_Click) { ShortcutKeyDisplayString = "F5" });
        stageMenu.Items.Add(new ToolStripSeparator());
        stageMenu.Items.Add(new ToolStripMenuItem("名前を変更...", null, btnRenameStage_Click) { ShortcutKeyDisplayString = "F2" });
        stageMenu.Items.Add(new ToolStripMenuItem("削除...", null, btnDeleteStage_Click) { ShortcutKeyDisplayString = "Delete" });
        stageMenu.Items.Add(new ToolStripSeparator());
        stageMenu.Items.Add(new ToolStripMenuItem("フォルダを開く", null, (_, _) =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", stagesPath); } catch { }
        }));
        lstStages.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right) return;
            int i = lstStages.IndexFromPoint(e.Location);
            if (i >= 0 && i != lstStages.SelectedIndex) lstStages.SelectedIndex = i;
        };
        lstStages.ContextMenuStrip = stageMenu;
        // 新しいステージ名の欄で Enter を押したら、そのまま作る（以前は「新規」ボタンを押す必要があった）。
        txtNewStage.KeyDown += (s, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            btnCreateStage_Click(s, e);
        };

        // 前回の大きさ・仕切りの位置を戻す（Designer の Shown で既定値を入れたあとに上書きする）。
        ApplySavedWindowBounds();
        Shown += (_, _) => ApplySavedSplitters();
        FormClosing += (_, _) => SaveUiSettings();
    }

    // ===== キー操作 =====
    // フォーム全体のショートカット。子の部品（一覧・ボタン）より先にここが呼ばれる。
    // 文字や数値を入力している最中（テキスト欄・数値欄・プロパティ表）は、入力のためのキーなので何もしない。
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // ステージ一覧にフォーカスがあるときの F2（名前を変更）・Delete（削除）。
        // フォーム全体の Delete（マップで選んだ物を消す）より先に処理して、取り違えないようにする。
        if (lstStages.Focused && lstStages.SelectedItem != null)
        {
            if (keyData == Keys.F2) { btnRenameStage_Click(lstStages, EventArgs.Empty); return true; }
            if (keyData == Keys.Delete) { btnDeleteStage_Click(lstStages, EventArgs.Empty); return true; }
        }

        if (!IsTypingInInput())
        {
            switch (keyData)
            {
                // ツール（Tiled・画像ソフトと同じ1文字キー）
                case Keys.B: tsbPen.PerformClick(); return true;
                case Keys.E: tsbEraser.PerformClick(); return true;
                case Keys.V: tsbSelect.PerformClick(); return true;
                case Keys.G: tsbFill.PerformClick(); return true;
                // 層（左から 1=遠景・2=地形・3=近景・4=配置物）
                case Keys.D1: case Keys.NumPad1: tsbLayer1.PerformClick(); return true;
                case Keys.D2: case Keys.NumPad2: tsbLayer2.PerformClick(); return true;
                case Keys.D3: case Keys.NumPad3: tsbLayer3.PerformClick(); return true;
                case Keys.D4: case Keys.NumPad4: tsbLayer4.PerformClick(); return true;
                // 拡大・縮小（キャンバスの中央を基準に）
                case Keys.Control | Keys.D0: case Keys.Control | Keys.NumPad0: mapCanvas.ResetZoom(); return true;
                case Keys.Control | Keys.Oemplus: case Keys.Control | Keys.Add:
                case Keys.Control | Keys.Shift | Keys.Oemplus:   // 日本語キーボードの「+」は Shift+; の位置
                    mapCanvas.ZoomBy(+1, new Point(mapCanvas.Width / 2, mapCanvas.Height / 2)); return true;
                case Keys.Control | Keys.OemMinus: case Keys.Control | Keys.Subtract:
                    mapCanvas.ZoomBy(-1, new Point(mapCanvas.Width / 2, mapCanvas.Height / 2)); return true;
                // Space：マウスがキャンバスの上にあるときは「つかんで動かす」用。
                // フォーカスのあるボタンが Space で押されてしまわないよう、ここで受け止める。
                case Keys.Space:
                    if (mapCanvas.ClientRectangle.Contains(mapCanvas.PointToClient(Cursor.Position))) return true;
                    break;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ===== スクロール・座標表示 =====
    // キャンバスが自分で動いたあと（ホイール・パン・拡大）に、スクロールバーの範囲とつまみを合わせる。
    private void SyncScrollBarsFromCanvas()
    {
        UpdateScrollBars();
        hScrollMap.Value = Math.Clamp(mapCanvas.ScrollX, hScrollMap.Minimum, Math.Max(hScrollMap.Minimum, hScrollMap.Maximum - hScrollMap.LargeChange + 1));
        vScrollMap.Value = Math.Clamp(mapCanvas.ScrollY, vScrollMap.Minimum, Math.Max(vScrollMap.Minimum, vScrollMap.Maximum - vScrollMap.LargeChange + 1));
    }

    // 直前に知らされたマウスの位置（キャンバスの外なら col = -1）。
    private (int col, int row, float wx, float wy, bool inside) _lastCursor = (-1, -1, 0, 0, false);

    // ステータスバー右側の「マス（列, 行）・座標・拡大率」を書き直す。
    // 座標はゲーム内の px（開始位置 X・Y と同じ単位）なので、数値で位置を入れるときにそのまま使える。
    private void UpdateCursorLabel()
    {
        string zoom = $"拡大 {mapCanvas.ZoomPercent}%";
        var c = _lastCursor;
        lblCursor.Text = c.col < 0 || !c.inside
            ? zoom
            : $"マス ({c.col}, {c.row})　座標 ({c.wx:0}, {c.wy:0})　{zoom}";
    }

    // ステータスバー左側に知らせを出す。warn=true なら注意の色にする。
    // 以前は文頭に ✅ ⚠ ℹ を付けていたが、色だけで十分に区別できるので付けない。
    private void ShowStatus(string text, bool warn = false)
    {
        lblStatus.ForeColor = warn ? Color.FromArgb(176, 64, 32) : Color.FromArgb(70, 76, 84);
        lblStatus.Text = text;
    }

    // ステージの開始位置（マップ上でドラッグ・右クリックで変えたもの）を、左パネルの「開始位置 X・Y」の数値へ映す。
    // 数値を変えたときの保存処理（PlayerSetting_Changed）が走らないよう、読み込み中の目印を立ててから書き換える。
    private void SyncStartFieldsFromStage()
    {
        if (currentStage == null) return;
        bool was = _loading;
        _loading = true;
        try
        {
            numStartX.Value = Math.Clamp((decimal)currentStage.PlayerStartX, numStartX.Minimum, numStartX.Maximum);
            numStartY.Value = Math.Clamp((decimal)currentStage.PlayerStartY, numStartY.Minimum, numStartY.Maximum);
        }
        finally { _loading = was; }
    }

    // ===== 前回の状態を覚える =====
    // 保存先は、ユーザーごとのフォルダ（%LOCALAPPDATA%\Lab_Editor\ui_settings.json）。
    // リポジトリの中に置くと、チームの人どうしでウィンドウの大きさが上書きし合うため、外に置く。
    private sealed class UiSettings
    {
        public int X, Y, W, H;            // 通常表示のときのウィンドウ位置・大きさ
        public bool Maximized;            // 最大化していたか
        public int SplitLeft, SplitRight, SplitRightVertical; // 左パネルの幅・右パネルの幅・右パネル上下の仕切り
        public string LastStage = "";     // 最後に開いていたステージのファイル名
    }

    private static string UiSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lab_Editor", "ui_settings.json");

    private UiSettings? _savedUi;

    private UiSettings? LoadUiSettings()
    {
        try
        {
            if (!File.Exists(UiSettingsPath)) return null;
            return JsonConvert.DeserializeObject<UiSettings>(File.ReadAllText(UiSettingsPath));
        }
        catch { return null; } // 壊れていたら既定の配置で起動する（設定は次に閉じたときに作り直される）
    }

    // ウィンドウの位置・大きさを戻す。画面の配置が変わって見えない場所になる場合は戻さない。
    private void ApplySavedWindowBounds()
    {
        _savedUi = LoadUiSettings();
        var u = _savedUi;
        if (u == null || u.W < MinimumSize.Width || u.H < MinimumSize.Height) return;
        var r = new Rectangle(u.X, u.Y, u.W, u.H);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r))) return;
        StartPosition = FormStartPosition.Manual;
        Bounds = r;
        if (u.Maximized) WindowState = FormWindowState.Maximized;
    }

    // 仕切りの位置を戻す。ウィンドウに収まらない値は使わない（SplitterDistance は範囲外だと例外になる）。
    private void ApplySavedSplitters()
    {
        var u = _savedUi;
        if (u == null) return;
        static void Set(SplitContainer sc, int v)
        {
            int size = sc.Orientation == Orientation.Vertical ? sc.Width : sc.Height;
            if (v > sc.Panel1MinSize && v < size - sc.Panel2MinSize - sc.SplitterWidth)
                try { sc.SplitterDistance = v; } catch { }
        }
        if (u.SplitLeft > 0) Set(splitOuter, u.SplitLeft);
        // 右パネルは「右からの幅」で覚えているので、いまの幅から位置を計算し直す。
        if (u.SplitRight > 0) Set(splitCenterRight, splitCenterRight.Width - u.SplitRight);
        if (u.SplitRightVertical > 0) Set(splitRightVertical, u.SplitRightVertical);
    }

    // 閉じるときに、いまの状態を書き出す。失敗してもエディタの終了は止めない。
    private void SaveUiSettings()
    {
        try
        {
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var u = new UiSettings
            {
                X = b.X, Y = b.Y, W = b.Width, H = b.Height,
                Maximized = WindowState == FormWindowState.Maximized,
                SplitLeft = splitOuter.SplitterDistance,
                SplitRight = splitCenterRight.Width - splitCenterRight.SplitterDistance,
                SplitRightVertical = splitRightVertical.SplitterDistance,
                LastStage = currentStageFile,
            };
            Directory.CreateDirectory(Path.GetDirectoryName(UiSettingsPath)!);
            File.WriteAllText(UiSettingsPath, JsonConvert.SerializeObject(u, Formatting.Indented));
        }
        catch { }
    }

    // 起動時、最後に開いていたステージを選び直す（無くなっていたら、一覧の先頭のまま）。
    private void RestoreLastStage()
    {
        var name = _savedUi?.LastStage;
        if (string.IsNullOrEmpty(name) || name == currentStageFile) return;
        for (int i = 0; i < lstStages.Items.Count; i++)
            if (lstStages.Items[i].ToString() == name) { lstStages.SelectedIndex = i; return; }
    }

    // Alt+クリック（スポイト）のあとの Alt キーの「離した」知らせを1回だけ捨てて、メニューバーが開くのを防ぐ。
    private sealed class AltMenuSuppressor : IMessageFilter
    {
        private const int WM_SYSKEYUP = 0x0105, VK_MENU = 0x12;
        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == WM_SYSKEYUP && (int)m.WParam == VK_MENU && MapCanvas.SuppressNextAltMenu)
            {
                MapCanvas.SuppressNextAltMenu = false;
                return true;
            }
            return false;
        }
    }
}
