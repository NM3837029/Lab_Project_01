using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Lab_Editor;

// ======================================================
// AssetLibrary - プロジェクトの「素材ファイル」（img / se / sound の中身）の索引
//
// 【なぜ作ったか】（docs/asset_hub_redesign.md の F1・F2）
// 以前は素材ファイルそのものを見る場所が無く、各ページがそれぞれファイルダイアログで画像や音を選び、
// しかもコピーのしかたが画面ごとにばらばらだった（同じ名前なら黙って上書きする画面もあった）。
// どの絵がどこで使われているか、使われていない絵はどれか、同じ中身の絵が2つないか、も分からなかった。
// この索引は、アセット管理ウィンドウの下の「素材」パネルと各ページが共通で使う。
//
// 【使われている場所の調べ方】
// 1. assets フォルダの JSON（ステージを含む）を全部たどり、文字列の値が素材ファイルの相対パスと一致したら「使われている」とする。
//    敵・ギミック・アイテム・タイル・アニメ・音・背景・ゴール・ゲーム設定の画像…と、項目名を個別に覚えなくても漏れなく拾える。
// 2. ゲーム本体（DrawPixel.cpp と .h）のソースに直接書かれている "img/～" なども「ゲーム本体が直接読む」として数える。
//    これをしないと、プレイヤーの絵・ゴールの絵などが「どこからも使われていない」と誤って出てしまう。
// ======================================================
public enum AssetFileKind { Image, Sound, Other }

// 素材ファイル1つぶんの情報
public sealed class AssetFile
{
    public string Rel = "";          // プロジェクトルートからの相対パス（区切りは "/"。JSON に書かれる形と同じ）
    public string Full = "";         // 絶対パス
    public string Folder = "";       // 入っているフォルダ（相対、例 "img"、"se"）
    public string Name = "";         // ファイル名
    public AssetFileKind Kind;
    public long Bytes;               // ファイルの大きさ
    public DateTime Modified;        // 最後に書き換えた日時
    public List<AssetUse> Uses = new();   // 使われている場所
    public string? DupKey;           // 同じ中身のファイルがあるときの印（中身のハッシュ）。無ければ null

    private Size? _px; private bool _pxRead;
    private double? _sec; private bool _secRead;

    // 画像の縦横の大きさ（読めなければ null）。必要になったときに1回だけ読む。
    public Size? PixelSize
    {
        get
        {
            if (_pxRead) return _px;
            _pxRead = true;
            if (Kind != AssetFileKind.Image) return null;
            try
            {
                // 絵全体をデコードせず、ヘッダーだけで大きさを知る（validateImageData:false）
                using var fs = new FileStream(Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var img = Image.FromStream(fs, false, false);
                _px = img.Size;
            }
            catch { _px = null; }
            return _px;
        }
    }

    // 音の長さ（秒、WAV のみ）。
    public double? Seconds
    {
        get
        {
            if (_secRead) return _sec;
            _secRead = true;
            _sec = Kind == AssetFileKind.Sound ? Kit.WavSeconds(Full) : null;
            return _sec;
        }
    }

    // 一覧の「大きさ」欄に出す文字（画像なら 32×32、音なら 1.2秒）
    public string MetricText => Kind switch
    {
        AssetFileKind.Image => PixelSize is Size s ? $"{s.Width}×{s.Height}" : "読めない画像",
        AssetFileKind.Sound => Seconds is double d ? $"{d:0.0#}秒" : Path.GetExtension(Name).TrimStart('.').ToUpperInvariant(),
        _ => "",
    };
}

// 「どこで使われているか」1件ぶん。Page と Key は、関係するページへ移って、その物を選ぶために使う。
public sealed class AssetUse
{
    public string Text = "";     // 人が読む説明（例：タイル「土タイル１」の画像）
    public string Page = "";     // 移る先のページ（AssetHubPages の定数）。移れないものは空
    public string Key = "";      // そのページで選ぶ物の目印（タイルなら ID、音なら音ID…）
}

// ページの名前（素材パネルや「使われている場所」から、関係するページへ移るときに使う）
public static class AssetHubPages
{
    public const string Objects = "objects";
    public const string Tiles = "tiles";
    public const string Animation = "anim";
    public const string Sound = "sound";
    public const string Background = "bg";
}

public sealed class AssetLibrary
{
    // 素材を置くフォルダ。この中だけを素材として扱う（ほかのフォルダは見ない）。
    public static readonly string[] RootFolders = { "img", "se", "sound" };
    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };
    private static readonly HashSet<string> SoundExt = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".ogg", ".mp3" };

    public string ProjectRoot { get; }
    public List<AssetFile> Files { get; } = new();
    // 相対パス → ファイル（大文字小文字を区別しない。Windows のファイル名と同じ扱い）
    public Dictionary<string, AssetFile> ByRel { get; } = new(StringComparer.OrdinalIgnoreCase);
    // JSON に書かれているのに、ファイルが見つからない参照（相対パス, 書かれている場所）
    public List<(string rel, string where)> Missing { get; } = new();
    // 素材フォルダの中のサブフォルダ（相対パス）。左のフォルダ一覧に出す
    public List<string> Folders { get; } = new();

    private AssetLibrary(string projectRoot) { ProjectRoot = projectRoot; }

    public static AssetFileKind KindOf(string path)
    {
        string ext = Path.GetExtension(path);
        return ImageExt.Contains(ext) ? AssetFileKind.Image : SoundExt.Contains(ext) ? AssetFileKind.Sound : AssetFileKind.Other;
    }

    // パスの書き方をそろえる（"\" を "/" に、先頭の "./" を外す）。
    public static string Normalize(string rel)
    {
        rel = rel.Replace('\\', '/').Trim();
        while (rel.StartsWith("./")) rel = rel[2..];
        return rel;
    }

    // 素材フォルダを調べ直して、索引を作る。
    public static AssetLibrary Scan(string projectRoot)
    {
        var lib = new AssetLibrary(projectRoot);
        foreach (var root in RootFolders)
        {
            string dir = Path.Combine(projectRoot, root);
            if (!Directory.Exists(dir)) continue;
            lib.Folders.Add(root);
            foreach (var sub in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                lib.Folders.Add(Normalize(Path.GetRelativePath(projectRoot, sub)));
            foreach (var path in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var kind = KindOf(path);
                if (kind == AssetFileKind.Other) continue; // desktop.ini などは素材ではない
                var fi = new FileInfo(path);
                string rel = Normalize(Path.GetRelativePath(projectRoot, path));
                var f = new AssetFile
                {
                    Rel = rel, Full = path, Name = fi.Name, Kind = kind, Bytes = fi.Length, Modified = fi.LastWriteTime,
                    Folder = Normalize(Path.GetDirectoryName(rel) ?? root),
                };
                lib.Files.Add(f);
                lib.ByRel[rel] = f;
            }
        }
        lib.Files.Sort((a, b) => string.Compare(a.Rel, b.Rel, StringComparison.OrdinalIgnoreCase));
        lib.IndexJsonUses();
        lib.IndexSourceUses();
        lib.FindDuplicates();
        return lib;
    }

    // ── 1. assets の JSON をたどって「使われている場所」を集める ──
    private void IndexJsonUses()
    {
        string assets = Path.Combine(ProjectRoot, "assets");
        if (!Directory.Exists(assets)) return;
        foreach (var path in Directory.EnumerateFiles(assets, "*.json", SearchOption.AllDirectories))
        {
            JToken root;
            try { root = JToken.Parse(File.ReadAllText(path)); } catch { continue; }
            string relJson = Normalize(Path.GetRelativePath(assets, path));
            Walk(root, relJson, root);
        }
    }

    // JSON の木をたどり、素材パスらしい文字列の値を見つけたら記録する。
    private void Walk(JToken t, string file, JToken root)
    {
        switch (t)
        {
            case JObject o: foreach (var p in o.Properties()) Walk(p.Value, file, root); break;
            case JArray a: foreach (var c in a) Walk(c, file, root); break;
            case JValue v when v.Type == JTokenType.String:
                string s = (string?)v.Value ?? "";
                if (s.Length < 5 || s.IndexOf('/') < 0 && s.IndexOf('\\') < 0) return;
                string rel = Normalize(s);
                if (!RootFolders.Any(r => rel.StartsWith(r + "/", StringComparison.OrdinalIgnoreCase))) return;
                var use = Describe(file, v);
                if (ByRel.TryGetValue(rel, out var f)) f.Uses.Add(use);
                else Missing.Add((rel, use.Text));
                break;
        }
    }

    // JSON の中の位置から、人が読める説明と、移る先のページを作る。
    private static AssetUse Describe(string file, JToken v)
    {
        // その値を含む「一覧の1件」（name や id を持つ、いちばん近い上の要素）
        JObject? owner = v.Ancestors().OfType<JObject>().FirstOrDefault(o => o["id"] != null || o["name"] != null || o["assetId"] != null);
        // さらに上の、敵・ギミックそのもの（パーツの絵なら、パーツではなく持ち主の敵の名前を出したい）
        JObject? top = v.Ancestors().OfType<JObject>().LastOrDefault(o => o.Parent is JArray && o.Parent.Parent == null);
        string Label(JObject? o) => o == null ? "" : (string?)o["name"] is { Length: > 0 } n ? n : (string?)o["id"] ?? (string?)o["assetId"] ?? "";
        string key = (v.Parent as JProperty)?.Name ?? "";
        string topLabel = Label(top ?? owner);
        string topId = (string?)(top ?? owner)?["id"] ?? (string?)(top ?? owner)?["assetId"] ?? "";
        string part = owner != null && top != null && owner != top ? $"のパーツ「{Label(owner)}」" : "";

        switch (file.ToLowerInvariant())
        {
            case "enemies.json": return new AssetUse { Text = $"敵「{topLabel}」{part}の絵", Page = AssetHubPages.Objects, Key = topId };
            case "gimmicks.json": return new AssetUse { Text = $"ギミック「{topLabel}」{part}の絵", Page = AssetHubPages.Objects, Key = topId };
            case "items.json": return new AssetUse { Text = $"アイテム「{topLabel}」{part}の絵", Page = AssetHubPages.Objects, Key = topId };
            case "tiles.json": return new AssetUse { Text = $"タイル「{topLabel}」の画像", Page = AssetHubPages.Tiles, Key = topId };
            case "animations.json":
                return new AssetUse { Text = $"{(topId == AnimationHubPage.PlayerId ? "プレイヤー" : topId)} の動き「{Label(owner)}」", Page = AssetHubPages.Animation, Key = topId };
            case "bgm.json": return new AssetUse { Text = $"BGM「{topLabel}」", Page = AssetHubPages.Sound, Key = topId };
            case "se.json": return new AssetUse { Text = $"効果音「{topLabel}」", Page = AssetHubPages.Sound, Key = topId };
            case "ui_se.json": return new AssetUse { Text = $"UI音「{topLabel}」", Page = AssetHubPages.Sound, Key = topId };
            case "game_config.json": return new AssetUse { Text = $"ゲーム設定（{key}）" };
        }
        if (file.StartsWith("stages/", StringComparison.OrdinalIgnoreCase))
        {
            string stage = Path.GetFileNameWithoutExtension(file);
            bool bg = v.Ancestors().OfType<JProperty>().Any(p => p.Name == "backgrounds");
            return bg ? new AssetUse { Text = $"ステージ「{stage}」の背景", Page = AssetHubPages.Background, Key = file }
                      : new AssetUse { Text = $"ステージ「{stage}」（{key}）" };
        }
        return new AssetUse { Text = $"{file}（{key}）" };
    }

    // ── 2. ゲーム本体のソースに直接書かれたパス ──
    private static readonly Regex LiteralRe = new(@"""((?:img|se|sound)/[^""\r\n]+)""", RegexOptions.Compiled);
    private void IndexSourceUses()
    {
        var sources = new List<string>();
        try
        {
            sources.AddRange(Directory.EnumerateFiles(ProjectRoot, "*.cpp", SearchOption.TopDirectoryOnly));
            sources.AddRange(Directory.EnumerateFiles(ProjectRoot, "*.h", SearchOption.TopDirectoryOnly));
        }
        catch { return; } // 配布フォルダなど、ソースが無い所では数えない
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var src in sources)
        {
            string text;
            try { text = File.ReadAllText(src); } catch { continue; }
            foreach (Match m in LiteralRe.Matches(text))
            {
                string rel = Normalize(m.Groups[1].Value);
                if (!seen.Add(rel)) continue;
                if (ByRel.TryGetValue(rel, out var f))
                    f.Uses.Add(new AssetUse { Text = $"ゲーム本体が直接読む（{Path.GetFileName(src)}）" });
            }
        }
    }

    // ── 3. 同じ中身のファイル ──
    // 大きさが同じものどうしだけ中身のハッシュを比べる（BGM など大きなファイルを全部読まずに済む）。
    private void FindDuplicates()
    {
        foreach (var g in Files.GroupBy(f => (f.Kind, f.Bytes)).Where(g => g.Count() > 1))
        {
            var byHash = new Dictionary<string, List<AssetFile>>();
            foreach (var f in g)
            {
                string h;
                try { using var s = File.OpenRead(f.Full); h = Convert.ToHexString(MD5.HashData(s)); } catch { continue; }
                if (!byHash.TryGetValue(h, out var list)) byHash[h] = list = new();
                list.Add(f);
            }
            foreach (var (h, list) in byHash) if (list.Count > 1) foreach (var f in list) f.DupKey = h;
        }
    }

    // 同じ中身を持つほかのファイル
    public IEnumerable<AssetFile> DuplicatesOf(AssetFile f) =>
        f.DupKey == null ? Enumerable.Empty<AssetFile>() : Files.Where(x => x != f && x.DupKey == f.DupKey);

    // ── 取り込み ──
    // 外部のファイルを、プロジェクトの素材フォルダへコピーし、相対パスを返す。
    // destFolder を省くと、画像は img、音は se へ入れる。
    // 同じ名前のファイルがあり、中身も同じなら、コピーせずにそれを使う。中身が違えば「_2」などを付けて別名で置く（上書きしない）。
    public static string Import(string projectRoot, string sourceFile, string? destFolder = null)
    {
        var kind = KindOf(sourceFile);
        destFolder = Normalize(destFolder ?? (kind == AssetFileKind.Sound ? "se" : "img"));
        string destDir = Path.Combine(projectRoot, destFolder.Replace('/', '\\'));
        Directory.CreateDirectory(destDir);

        // もともとプロジェクトの素材フォルダの中にあるファイルなら、コピーせずにその場所を使う。
        string rootFull = Path.GetFullPath(projectRoot).TrimEnd('\\') + "\\";
        string srcFull = Path.GetFullPath(sourceFile);
        if (srcFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            string relIn = Normalize(Path.GetRelativePath(projectRoot, srcFull));
            if (RootFolders.Any(r => relIn.StartsWith(r + "/", StringComparison.OrdinalIgnoreCase))) return relIn;
        }

        string name = Path.GetFileName(sourceFile);
        string stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        string dest = Path.Combine(destDir, name);
        int n = 2;
        while (File.Exists(dest) && !SameContent(sourceFile, dest))
            dest = Path.Combine(destDir, $"{stem}_{n++}{ext}");
        if (!File.Exists(dest)) File.Copy(sourceFile, dest);
        return Normalize(Path.GetRelativePath(projectRoot, dest));
    }

    private static bool SameContent(string a, string b)
    {
        try
        {
            if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
            using var sa = File.OpenRead(a); using var sb = File.OpenRead(b);
            return MD5.HashData(sa).AsSpan().SequenceEqual(MD5.HashData(sb));
        }
        catch { return false; }
    }
}

// ======================================================
// StageIndex - 全ステージを読み、「どのタイルが何マス」「どの敵が何体」置かれているかを数える
//
// タイルを消す前に「何マス使われているか」、敵・ギミック・アイテムの一覧で「どこにも置かれていない」を
// 出すために使う。アセット管理ウィンドウを開いている間は、作り直すまで同じ結果を使う（ステージは
// このウィンドウの中では背景しか書き換えないので、数は変わらない）。
// ======================================================
public sealed class StageIndex
{
    public sealed class Count
    {
        public int Total;
        public Dictionary<string, int> PerStage = new(StringComparer.OrdinalIgnoreCase);
        public void Add(string stage, int n = 1) { Total += n; PerStage[stage] = PerStage.GetValueOrDefault(stage) + n; }
        // 「土の森 12・洞窟 3 …」のような短い内訳
        public string Summary(int max = 4) =>
            string.Join("・", PerStage.OrderByDescending(p => p.Value).Take(max).Select(p => $"{p.Key} {p.Value}")) + (PerStage.Count > max ? $" ほか{PerStage.Count - max}" : "");
    }

    public Dictionary<int, Count> Tiles { get; } = new();
    public Dictionary<string, Count> Objects { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> StageNames { get; } = new();

    public Count TileCount(int id) => Tiles.TryGetValue(id, out var c) ? c : new Count();
    public Count ObjectCount(string id) => Objects.TryGetValue(id, out var c) ? c : new Count();

    public static StageIndex Build(string assetsPath)
    {
        var ix = new StageIndex();
        string dir = Path.Combine(assetsPath, "stages");
        if (!Directory.Exists(dir)) return ix;
        foreach (var path in Directory.EnumerateFiles(dir, "*.json").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.StartsWith("_")) continue; // _test_play.json などの作業用ファイルは数えない
            StageData st;
            try { st = StageData.LoadFromFile(path); } catch { continue; }
            ix.StageNames.Add(name);
            void CountLayer(int[,]? m)
            {
                if (m == null) return;
                for (int y = 0; y < m.GetLength(0); y++)
                    for (int x = 0; x < m.GetLength(1); x++)
                    {
                        int id = m[y, x];
                        if (id == 0) continue;
                        if (!ix.Tiles.TryGetValue(id, out var c)) ix.Tiles[id] = c = new Count();
                        c.Add(name);
                    }
            }
            CountLayer(st.Map); CountLayer(st.DecoLayerBack); CountLayer(st.DecoLayerFront);
            void CountObj(string id)
            {
                if (string.IsNullOrEmpty(id)) return;
                if (!ix.Objects.TryGetValue(id, out var c)) ix.Objects[id] = c = new Count();
                c.Add(name);
            }
            foreach (var e in st.Enemies) CountObj(e.Id);
            foreach (var g in st.Gimmicks) CountObj(g.Id);
            foreach (var i in st.Items) CountObj(i.Id);
        }
        return ix;
    }
}
