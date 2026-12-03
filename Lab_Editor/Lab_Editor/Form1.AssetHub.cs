namespace Lab_Editor;

// メイン画面（Form1）から「アセット管理」ウィンドウ（AssetHubForm）を開く処理。
//
// 以前はメニューの6項目（アセット管理・タイルエディタ・アニメーションエディタ・サウンド管理・サウンド割り当て・背景設定）が
// それぞれ別のダイアログを開いていた。いまはどれも同じウィンドウの該当ページを開く（AssetHubForm のコメント参照）。
// 2026-11-29（2回目）：「音の登録」と「音の割り当て」を1つの「音」ページにまとめ、6ページ → 5ページにした
// （docs/asset_hub_redesign.md の S1）。下には、どのページでも使える「素材」パネルがある。
// 各ページの「保存」で何をファイルへ書くかは、以前それぞれのダイアログを閉じたあとにしていた処理と同じ。
public partial class Form1
{
    // ページの並び（左の一覧の上から。Ctrl+1〜5 の番号もこの順）
    private enum HubPage { Assets = 0, Tiles, Animation, Sounds, Background }

    // 最後に開いていたページと、ウィンドウの位置・大きさ（エディタを開いている間は覚えておき、次に開くときに戻す）
    private HubPage _lastHubPage = HubPage.Assets;
    private Rectangle? _lastHubBounds;

    // ツールバーの「アセット管理」：最後に使っていたページから開く
    private void OpenAssetHubLast(object? sender, EventArgs e) => OpenAssetHub(_lastHubPage);

    // 敵・ギミック・アイテムのページの中身（保存のたびに作り直さないので、保存・変更の有無の問い合わせ先として覚える）
    private AssetManagerPageControl? _workbenchRoot;

    // アセット管理ウィンドウを開く。page は最初に表示するページ。
    private void OpenAssetHub(HubPage page)
    {
        using var hub = new AssetHubForm(projectRoot, assetsPath);
        // ページの一覧に出す小さな絵は、ウィンドウを開いている間だけ使う（閉じたら捨てる）
        using var hubThumbs = new AssetThumbs(assetsPath);

        // どこかのページで保存したら、すぐにアセットを読み直す。
        // 次に開くページが、いま保存した内容（新しい音・新しい敵など）を使えるようにするため。
        hub.AnySaved += (s, e) => ReloadAssetsAfterHubSave();

        // 1. 敵・ギミック・アイテム（コモンイベントもここ）
        hub.AddSection(new AssetHubForm.Section
        {
            Title = "敵・ギミック・アイテム", Hint = "見た目・動き・パーツ・コモンイベント", Key = AssetHubPages.Objects,
            Create = () => BuildWorkbench(hub),
            IsDirty = v => (v is WorkbenchShellForm w && w.Depth > 0) || (_workbenchRoot?.HasUnsavedChanges ?? false),
            Save = v =>
            {
                if (v is WorkbenchShellForm w && w.Depth > 0)
                {
                    // パーツ編集などの奥の画面の内容は、その画面の「決定」で初めて元の画面へ渡る。先にそちらを閉じてもらう。
                    MessageBox.Show("パーツ編集などの画面が開いています。\n先にその画面の「決定」か「キャンセル」で戻ってから保存してください。",
                        "アセット管理", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return false;
                }
                return _workbenchRoot?.SaveFromHost() ?? true;
            },
            // パーツ編集などの奥の画面を開いている間は、素材パネルから画像を入れない（どの物に入るかが分かりにくいため）
            AsPage = v => v is WorkbenchShellForm w && w.Depth > 0 ? null : _workbenchRoot,
        });

        // 2. タイル（保存は画面自身が tiles.json へ書く）
        hub.AddSection(new AssetHubForm.Section
        {
            Title = "タイル", Hint = "地形の絵・当たり・壊れ方", Key = AssetHubPages.Tiles,
            Create = () => Hosted(hub, new TileEditorForm(assetsPath, assets.Tiles, assets), "タイル", _ => { }),
            IsDirty = v => v is EditorFormBase f && f.HasUnsavedChanges,
            Save = v => v is not EditorFormBase f || f.SaveFromHost(),
        });

        // 3. アニメーション（プレイヤーと敵。左で選んで右で編集）
        hub.AddSection(new AssetHubForm.Section
        {
            Title = "アニメーション", Hint = "プレイヤー・敵のコマ送り", Key = AssetHubPages.Animation,
            Create = () => new AnimationHubPage(projectRoot, () => assets, hubThumbs, set =>
            {
                // 以前の「アニメーションエディタを閉じたあと」の処理と同じ：同じ対象のものがあれば置き換え、無ければ足す
                // 動きが1つも無いときは、空の設定を残さずに消す（何も作っていないものを保存しても、ファイルが変わらないように）
                int idx = assets.Animations.FindIndex(a => a.assetId == set.assetId);
                if ((set.clips?.Count ?? 0) == 0) { if (idx >= 0) assets.Animations.RemoveAt(idx); }
                else if (idx >= 0) assets.Animations[idx] = set;
                else assets.Animations.Add(set);
                assets.SaveToFolder(assetsPath);
                hub.NotifySaved("アニメーション");
            }),
            IsDirty = v => v is AnimationHubPage a && a.HasUnsavedChanges,
            Save = v => v is not AnimationHubPage a || a.SaveFromHost(),
        });

        // 4. 音（登録と割り当てを1ページで。保存で音の一覧・割り当て先・ゲーム設定・ステージの BGM をまとめて書く）
        hub.AddSection(new AssetHubForm.Section
        {
            Title = "音", Hint = "BGM・効果音の登録と割り当て", Key = AssetHubPages.Sound,
            Create = () =>
            {
                string? stageName = currentStage != null && !string.IsNullOrEmpty(currentStageFile) ? currentStageFile : null;
                var gameCfg = GameConfig.Load(assetsPath);
                var f = new SoundWorkspaceForm(projectRoot, assets.Bgm, assets.Se, assets.UiSe, assets.Enemies, assets.Gimmicks, assets.Items,
                    assets.CommonEvents, assets.Tiles, stageName, currentStage?.BgmId ?? "", gameCfg);
                return Hosted(hub, f, "音", _ =>
                {
                    f.ResultGameConfig.Save(assetsPath);
                    assets.Bgm = f.ResultBgm;
                    assets.Se = f.ResultSe;
                    assets.UiSe = f.ResultUiSe;
                    assets.Enemies = f.ResultEnemies;
                    assets.Gimmicks = f.ResultGimmicks;
                    assets.Items = f.ResultItems;
                    assets.SaveToFolder(assetsPath);
                    // ステージの BGM は、変えたときだけステージを書き直す
                    if (f.ResultStageBgmId != null && currentStage != null)
                    {
                        currentStage.BgmId = f.ResultStageBgmId;
                        SaveCurrentStage();
                    }
                });
            },
            IsDirty = v => v is EditorFormBase f && f.HasUnsavedChanges,
            Save = v => v is not EditorFormBase f || f.SaveFromHost(),
        });

        // 5. 背景（ステージごとの設定。いま開いているステージから始め、ページの中でほかのステージにも切り替えられる）
        string stageLabel = string.IsNullOrEmpty(currentStageFile) ? "" : Path.GetFileNameWithoutExtension(currentStageFile);
        hub.AddSection(new AssetHubForm.Section
        {
            Title = "背景", Hint = stageLabel.Length > 0 ? $"ステージ「{stageLabel}」ほか" : "ステージごとの遠景・近景", Key = AssetHubPages.Background,
            Create = () =>
            {
                var f = new BackgroundSettingsForm(projectRoot, assetsPath, currentStage != null ? currentStageFile : null, currentStage, assets);
                return Hosted(hub, f, "背景", _ =>
                {
                    // いま開いているステージなら、メイン画面の保存の流れで書く（ほかのステージは画面自身が書いている）
                    if (f.EditingCurrentStage && currentStage != null)
                    {
                        currentStage.Backgrounds = f.ResultLayers;
                        SaveCurrentStage();
                    }
                    hub.InvalidateStages();
                });
            },
            IsDirty = v => v is EditorFormBase f && f.HasUnsavedChanges,
            Save = v => v is not EditorFormBase f || f.SaveFromHost(),
        });

        if (_lastHubBounds is Rectangle b && Screen.AllScreens.Any(sc => sc.WorkingArea.IntersectsWith(b)))
        { hub.StartPosition = FormStartPosition.Manual; hub.Bounds = b; }
        hub.ShowSection((int)page);
        hub.ShowDialog(this);
        if (hub.CurrentIndex >= 0) _lastHubPage = (HubPage)hub.CurrentIndex;
        if (hub.WindowState == FormWindowState.Normal) _lastHubBounds = hub.Bounds;
        _workbenchRoot = null;
    }

    // 編集画面（EditorFormBase）を組み込みモードにして、保存・変更を捨てたときの動きをつなぐ。
    // apply : 保存したときに、結果をファイルへ書き出す処理（画面ごとに違う）
    private static EditorFormBase Hosted(AssetHubForm hub, EditorFormBase f, string what, Action<EditorFormBase> apply)
    {
        f.EmbedForHost();
        f.HostSaved += (s, e) => { apply(f); hub.NotifySaved(what); };
        // 自分のイベントの中で自分を捨てないよう、少し後で作り直してもらう
        f.HostDiscarded += (s, e) => hub.BeginInvoke(hub.ReloadCurrent);
        return f;
    }

    // アセット管理ウィンドウのどこかで保存したあと、アセットを読み直してメイン画面（パレット・マップ）にも映す。
    private void ReloadAssetsAfterHubSave()
    {
        assets = AssetDefinitions.LoadFromFolder(assetsPath);
        RefreshPalette();
        if (currentStage != null)
        {
            mapCanvas.Assets = assets;
            mapCanvas.RefreshTileColors();
            mapCanvas.Invalidate();
        }
    }
}
