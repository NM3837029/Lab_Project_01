namespace Lab_Editor;

// Feature: UI改善（友人フィードバック対応）— 「行・列」の数を数値指定して矩形範囲を一括でタイル埋めする機能。
// 開始行・開始列・行数・列数を入力し、OKを押すと選択中のタイルIDでその範囲を塗りつぶす。
public class BulkTileFillForm : Form
{
    // OK押下確定後、呼び出し元が読み取る結果（矩形範囲の開始位置とサイズ）
    public int StartRow { get; private set; }
    public int StartCol { get; private set; }
    public int RowCount { get; private set; }
    public int ColCount { get; private set; }

    // 開始行・開始列・行数・列数を入力するための数値入力欄
    private NumericUpDown nudStartRow = null!, nudStartCol = null!, nudRowCount = null!, nudColCount = null!;

    // コンストラクタ。
    // mapW : マップ全体の横方向のタイル数（列数の入力上限に使う）
    // mapH : マップ全体の縦方向のタイル数（行数の入力上限に使う）
    public BulkTileFillForm(int mapW, int mapH)
    {
        Text = "数値指定で一括配置";
        StartPosition = FormStartPosition.CenterParent;
        Font = UiTheme.Base;
        // 中身の大きさに合わせてウィンドウの大きさを決める。
        // 以前は 320×260 の固定サイズで、文字の大きさによっては下の「配置」「キャンセル」が切れて押せなかった。
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;

        // 全体を縦に積む表：説明 → 入力欄の表 → ボタン。
        var root = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(14, 12, 14, 10), Location = new Point(0, 0) };

        // 操作の説明（短く1文。数え方はステータスバーの「マス (列, 行)」と同じ、左上が 0）
        var lblHint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(300, 0),
            Text = "いまパレットで選んでいるタイルで、四角い範囲を塗ります。位置は左上を 0 として数えます（ステータスバーの「マス」と同じ）。",
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 0, 0, 8),
        };

        // ラベルと入力欄を2列で並べるためのテーブルレイアウト
        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0) };

        // 各入力欄の範囲：開始行/開始列はマップの端まで、行数/列数は1〜マップ全体の大きさまでを許容する。
        // 既定値の行数/列数は、マップが小さい場合でも範囲外にならないよう5とマップサイズの小さい方を採用する。
        nudStartRow = new NumericUpDown { Minimum = 0, Maximum = Math.Max(0, mapH - 1), Value = 0, Width = 90 };
        nudStartCol = new NumericUpDown { Minimum = 0, Maximum = Math.Max(0, mapW - 1), Value = 0, Width = 90 };
        nudRowCount = new NumericUpDown { Minimum = 1, Maximum = mapH, Value = Math.Min(5, mapH), Width = 90 };
        nudColCount = new NumericUpDown { Minimum = 1, Maximum = mapW, Value = Math.Min(5, mapW), Width = 90 };

        // ラベル＋入力欄の1行分をテーブルに追加するローカル関数（重複コードをまとめたもの）
        void AddRow(string label, Control ctrl)
        {
            var lbl = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 4) };
            ctrl.Margin = new Padding(0, 3, 0, 3);
            table.Controls.Add(lbl);
            table.Controls.Add(ctrl);
        }
        // 英語の併記（Row/Col）はやめ、列＝横の位置・行＝縦の位置の順で並べる（マップの見方と同じ）。
        AddRow("左端の列", nudStartCol);
        AddRow("上端の行", nudStartRow);
        AddRow("横のマス数", nudColCount);
        AddRow("縦のマス数", nudRowCount);

        // 下に「塗る」「キャンセル」を右寄せで置く（ほかの画面と同じ並び：キャンセルが左、決定が右）
        var flowRight = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false, Margin = new Padding(0, 12, 0, 0) };
        var btnCancel = new Button { Text = "キャンセル", AutoSize = true, Padding = new Padding(10, 3, 10, 3) };
        // キャンセル時はDialogResultをCancelにしてフォームを閉じるだけ（入力値は反映しない）
        btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
        var btnOk = new Button { Text = "塗る", AutoSize = true, Padding = new Padding(14, 3, 14, 3), Margin = new Padding(8, 3, 0, 3) };
        UiTheme.StylePrimaryButton(btnOk);
        btnOk.Click += BtnOk_Click;
        flowRight.Controls.Add(btnCancel);
        flowRight.Controls.Add(btnOk);

        root.Controls.Add(lblHint);
        root.Controls.Add(table);
        root.Controls.Add(flowRight);
        Controls.Add(root);
        // Enter/Escキーでもそれぞれ配置/キャンセルできるようにする
        AcceptButton = btnOk;
        CancelButton = btnCancel;
    }

    // 「配置」ボタン押下時の処理。各入力欄の値を結果プロパティへ確定し、DialogResult.OKでフォームを閉じる。
    private void BtnOk_Click(object? sender, EventArgs e)
    {
        StartRow = (int)nudStartRow.Value;
        StartCol = (int)nudStartCol.Value;
        RowCount = (int)nudRowCount.Value;
        ColCount = (int)nudColCount.Value;
        DialogResult = DialogResult.OK;
        Close();
    }
}
