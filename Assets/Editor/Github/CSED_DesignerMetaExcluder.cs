using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using Debug = UnityEngine.Debug;

// 他人がコミットした素材に、手元の Unity が作った .meta を git の無視リスト(.git/info/exclude)に入れるエディタ拡張。
// 目的: meta 生成 bot の .meta が届く前に pull して Unity を開くと、手元で別 GUID の .meta ができ、
//       次の pull が「untracked working tree files would be overwritten」で止まる。
//       無視リストに入れた .meta は変更一覧に出ず、pull 時に bot の .meta で黙って上書きされる。
// .meta の優先順位: 作った本人の .meta > bot の .meta > 他人の素材に手元で作られた .meta(この拡張で無視する)
// ・自分が追加した素材の .meta は無視しない(作った本人の .meta を優先するため)
// ・git に入った .meta には無視リストは効かない(変更は普通に検出される)。届いた分は無視リストから消す
// ・designer_develop ブランチのときだけ動く
// 詳細: ClaudeUsers/meta自動生成フローガイド.md
[InitializeOnLoad]
public class CSED_DesignerMetaExcluder : AssetPostprocessor
{
    private const string TargetBranch = "designer_develop";
    private const string DesignerRoot = "Assets/Designer";
    private const string MetaExtension = ".meta";
    private const string BlockBegin = "# >>> CSED_DesignerMetaExcluder (自動生成。手で編集しない)";
    private const string BlockEnd = "# <<< CSED_DesignerMetaExcluder";
    private const string LogPrefix = "[DesignerMetaExcluder] ";

    private static readonly string _projectRoot = Directory.GetParent(UnityEngine.Application.dataPath).FullName;

    // Unity 起動時・スクリプト再読み込み時に、すでにできている .meta をまとめて調べる
    static CSED_DesignerMetaExcluder()
    {
        EditorApplication.delayCall += () => Run(null);
    }

    // インポートされた Assets/Designer 以下の素材だけを調べる
    private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
    {
        List<string> designerAssets = importedAssets
            .Where(path => path.StartsWith(DesignerRoot + "/", StringComparison.Ordinal))
            .ToList();
        if (designerAssets.Count == 0) return;

        Run(designerAssets);
    }

    // targetAssets が null のときは Assets/Designer 以下の全 .meta を調べる
    private static void Run(List<string> targetAssets)
    {
        try
        {
            if (RunGit("rev-parse --abbrev-ref HEAD").Trim() != TargetBranch) return;

            HashSet<string> trackedPaths = GetTrackedDesignerPaths();
            List<string> candidateMetas = targetAssets == null
                ? FindAllUntrackedMetas(trackedPaths)
                : FindUntrackedMetas(targetAssets, trackedPaths);

            string myEmail = RunGit("config user.email").Trim();
            string myName = RunGit("config user.name").Trim();
            List<string> othersMetas = candidateMetas
                .Where(meta => IsAssetTracked(ToAssetPath(meta), trackedPaths))
                .Where(meta => !IsAddedByMe(ToAssetPath(meta), myEmail, myName))
                .ToList();

            UpdateExcludeFile(othersMetas, trackedPaths);
        }
        catch (Exception e)
        {
            Debug.LogWarning(LogPrefix + "処理中にエラーが発生しました: " + e.Message);
        }
    }

    // git に入っている Assets/Designer 以下のファイル一覧(プロジェクトルートからの相対パス)
    private static HashSet<string> GetTrackedDesignerPaths()
    {
        string output = RunGit("-c core.quotepath=false ls-files -z -- " + DesignerRoot);
        return new HashSet<string>(output.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    }

    // Assets/Designer 以下のディスク上の .meta のうち、git に入っていないもの
    private static List<string> FindAllUntrackedMetas(HashSet<string> trackedPaths)
    {
        string designerFullPath = Path.Combine(_projectRoot, DesignerRoot);
        if (!Directory.Exists(designerFullPath)) return new List<string>();

        return Directory.EnumerateFiles(designerFullPath, "*" + MetaExtension, SearchOption.AllDirectories)
            .Select(ToProjectRelativePath)
            .Where(meta => !trackedPaths.Contains(meta))
            .ToList();
    }

    // 指定した素材の .meta のうち、ディスク上にあって git に入っていないもの
    private static List<string> FindUntrackedMetas(List<string> assets, HashSet<string> trackedPaths)
    {
        return assets
            .Select(asset => asset + MetaExtension)
            .Where(meta => File.Exists(Path.Combine(_projectRoot, meta)))
            .Where(meta => !trackedPaths.Contains(meta))
            .ToList();
    }

    // 素材(ファイル、またはフォルダの中身)が git に入っているか
    private static bool IsAssetTracked(string asset, HashSet<string> trackedPaths)
    {
        if (trackedPaths.Contains(asset)) return true;

        string folderPrefix = asset + "/";
        return trackedPaths.Any(path => path.StartsWith(folderPrefix, StringComparison.Ordinal));
    }

    // 素材を最初に追加したコミットの作者が自分か(メールアドレスか名前が一致すれば自分とみなす)
    private static bool IsAddedByMe(string asset, string myEmail, string myName)
    {
        // フォルダの場合は中のファイルの追加コミットも対象になる。最も古い追加コミットの作者を見る
        string output = RunGit("--literal-pathspecs log --diff-filter=A --format=%ae%x09%an -- " + Quote(asset));
        string firstAdd = output.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();

        // 作者が分からないときは、作った本人の .meta を消さないよう「自分」とみなして無視しない
        if (string.IsNullOrEmpty(firstAdd)) return true;

        string[] author = firstAdd.Trim().Split('\t');
        bool sameEmail = myEmail.Length > 0 && string.Equals(author[0], myEmail, StringComparison.OrdinalIgnoreCase);
        bool sameName = myName.Length > 0 && author.Length > 1 && author[1] == myName;
        return sameEmail || sameName;
    }

    // 無視リストの自分のブロックを、追加分を足し、git に入った分・消えた分を除いて書き直す
    private static void UpdateExcludeFile(List<string> addMetas, HashSet<string> trackedPaths)
    {
        string excludePath = Path.Combine(_projectRoot, RunGit("rev-parse --git-path info/exclude").Trim());
        List<string> lines = File.Exists(excludePath) ? File.ReadAllLines(excludePath).ToList() : new List<string>();

        List<string> otherLines;
        List<string> currentEntries = SplitBlock(lines, out otherLines);

        // bot の .meta が届いて git に入ったもの、ファイルが無くなったものは外す
        List<string> keptEntries = currentEntries
            .Where(meta => !trackedPaths.Contains(meta) && File.Exists(Path.Combine(_projectRoot, meta)))
            .ToList();
        List<string> newEntries = addMetas.Where(meta => !keptEntries.Contains(meta)).ToList();
        List<string> entries = keptEntries.Concat(newEntries).ToList();

        if (entries.SequenceEqual(currentEntries)) return;

        List<string> result = new List<string>(otherLines);
        if (entries.Count > 0)
        {
            result.Add(BlockBegin);
            result.AddRange(entries.Select(ToIgnorePattern));
            result.Add(BlockEnd);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(excludePath));
        File.WriteAllText(excludePath, string.Join("\n", result) + "\n", new UTF8Encoding(false));

        if (newEntries.Count > 0)
        {
            Debug.Log(LogPrefix + "他人の素材の .meta を手元で無視しました(bot の .meta が pull で届きます。届くまでこの素材は使わないでください)\n"
                + string.Join("\n", newEntries));
        }
    }

    // 無視リストを、このスクリプトのブロック内のパスと、それ以外の行に分ける
    private static List<string> SplitBlock(List<string> lines, out List<string> otherLines)
    {
        otherLines = new List<string>();
        List<string> entries = new List<string>();
        bool inBlock = false;

        foreach (string line in lines)
        {
            if (line == BlockBegin) { inBlock = true; continue; }
            if (line == BlockEnd) { inBlock = false; continue; }

            if (inBlock) entries.Add(FromIgnorePattern(line));
            else otherLines.Add(line);
        }
        return entries;
    }

    // パスを無視パターンにする(先頭の / でルート固定、特殊文字はエスケープ)
    private static string ToIgnorePattern(string path)
    {
        StringBuilder builder = new StringBuilder("/");
        foreach (char c in path)
        {
            if ("\\*?[]!#".IndexOf(c) >= 0) builder.Append('\\');
            builder.Append(c);
        }
        return builder.ToString();
    }

    // ToIgnorePattern の逆変換
    private static string FromIgnorePattern(string pattern)
    {
        StringBuilder builder = new StringBuilder();
        string body = pattern.StartsWith("/", StringComparison.Ordinal) ? pattern.Substring(1) : pattern;
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] == '\\' && i + 1 < body.Length) i++;
            builder.Append(body[i]);
        }
        return builder.ToString();
    }

    private static string ToAssetPath(string meta)
    {
        return meta.Substring(0, meta.Length - MetaExtension.Length);
    }

    private static string ToProjectRelativePath(string fullPath)
    {
        return fullPath.Substring(_projectRoot.Length + 1).Replace('\\', '/');
    }

    private static string Quote(string arg)
    {
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }

    // プロジェクトルートで git を実行して標準出力を返す
    private static string RunGit(string arguments)
    {
        ProcessStartInfo psi = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = arguments,
            WorkingDirectory = _projectRoot,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };

        using (Process process = Process.Start(psi))
        {
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output;
        }
    }
}
