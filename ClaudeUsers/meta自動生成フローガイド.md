# Unity .meta 自動生成フロー

デザイナーが Unity を開かずに素材を追加できるよう、GitHub Actions で `.meta` を自動生成する。
デザイナーの操作は **`designer_develop` で「素材配置 → commit → push」だけ**。

## ブランチ

| ブランチ | 用途 |
|---|---|
| `designer_develop` | デザイナーが作業するブランチ。`.meta`(GUID)の正はここ |
| `designer_output` | `designer_develop` の実体と `.meta` を反映した倉庫ブランチ(フルプロジェクト) |
| `develop` | 本流。管理者が `designer_output` から PR でマージする |

## 全体フロー

```
[デザイナー] Assets/Designer 以下に出力 → designer_develop へ commit & push
   ↓
[Send Designer Assets to Output]  .github/workflows/designer-sync-output.yml
   1. designer_output にだけある .meta を designer_develop へ取り込む
   2. .meta が無いファイルがあるか確認 → 無ければ Unity を起動しない
      あれば LFS を取得し Unity batchmode(game-ci/unity-builder)でインポート
   3. 新しく増えた .meta だけを designer_develop に commit & push(拒否されたら取り込み直して最大5回試す)
   4. 前回送った後に追加・変更・削除された実体ファイルと .meta を、1回の push でまとめて designer_output へ送る
      (新しい .meta を作った時は、先に develop を取り込む)
   5. Discord に「作業完了」を通知
   ※ 途中で失敗したら designer_output へは何も送らない。次の実行でまとめて送る
   ↓
[管理者] designer_output → develop へ PR & マージ
```

### ポイント

- `.meta`(GUID)の正は `designer_develop`。`.meta` を作る場所を1か所にして、`designer_develop` と `designer_output` で同じファイルの GUID が食い違わないようにしている。
- デザイナーが Unity で作った `.meta` は commit してよい。`designer_output` に別の GUID があれば `designer_develop` のもので上書きされる(同期ログに警告が出る)。
- bot が `designer_develop` に `chore: auto-generate .meta files for Assets/Designer` を commit する。push が拒否されたら先に pull してから push し直す。
- bot が `.meta` を作る前に、`designer_output` にだけある `.meta` を `designer_develop` へ取り込む。同じファイルに別の GUID の `.meta` が作られるのを防ぐため。
- 実体ファイルと `.meta` は、必ずそろった状態で `designer_output` へ届く。別々に送ると、間に `designer_output` をマージした人の Unity が別の GUID の `.meta` を作り、後で競合するため。
- どこまで送ったかは `refs/designer-sync/last` に記録する(ブランチ一覧には出ない)。実行が失敗したり、待機中に新しい実行へ置き換わったりしても、次の実行が続きから送る。
- 新しい `.meta` を作った時は、`designer_output` へ送る前に `develop` を取り込む。競合したら、何も送らずにワークフローが失敗して止まる(自動では解決しない)。管理者が `designer_output` に `develop` を手動でマージして競合を解決し、`designer_output` へ push してから、失敗した実行を Re-run する。手動マージのコミット(`Merge ...`)の push では「作業完了」通知は飛ばない。
- `GITHUB_TOKEN` による push は他のワークフローを起動しない仕様のため、bot の push で無限ループは起きない。`[skip ci]` は付けていない(付けると develop への PR で CI がスキップされるため)。
- `Generate Designer Meta Files`(`designer-generate-meta.yml`)は、管理者が `designer_output` へ直接 push した時と、手動実行した時だけ動く保険。
- `designer_output` へ push するワークフローは `concurrency: designer-output` で直列化している(デザイナーの push とは直列化されないため、bot の push は拒否されたら取り込み直す)。
- bot のコミットメッセージは `chore:` prefix(develop の commit-lint を通すため)。
- Unity が再シリアライズした `.meta` 以外のファイルはコミットしない。
- Unity 起動用のメソッドは `Assets/Editor/CI/DesignerMetaGenerator.cs`。

## 初期設定(管理者が1回だけ)

### 1. ブランチ作成

このワークフローが入った `develop` から作成する(ワークフローファイルは各ブランチ上に存在している必要がある)。

```bash
git fetch origin
git push origin origin/develop:refs/heads/designer_develop
git push origin origin/develop:refs/heads/designer_output
```

### 2. Unity ライセンスを Secrets に登録

Unity Personal は `.alf` を使った手動アクティベーション(license.unity3d.com/manual)が廃止されているため、
**ローカルで Unity Hub にログイン済みの PC の `.ulf` を使う**(game-ci の現行手順)。

1. Unity Hub で Personal ライセンスを有効化しておく
2. ライセンスファイルを開く
   - Windows: `C:\ProgramData\Unity\Unity_lic.ulf`
   - Mac: `/Library/Application Support/Unity/Unity_lic.ulf`
3. GitHub の **Settings → Secrets and variables → Actions** に登録

| Secret | 値 |
|---|---|
| `UNITY_LICENSE` | `Unity_lic.ulf` の中身全体 |
| `UNITY_EMAIL` | Unity アカウントのメールアドレス |
| `UNITY_PASSWORD` | Unity アカウントのパスワード |

### 3. Actions の書き込み権限

**Settings → Actions → General → Workflow permissions** が read-only の場合でも、ワークフロー側で `contents: write` を指定しているので通常は不要。
`designer_output` にブランチ保護を掛ける場合は GitHub Actions の push を許可すること。

### 4. 動作確認

`designer_develop` にテスト用の素材を push し、Actions タブで `Send Designer Assets to Output` が成功し、
`designer_output` に素材と `.meta` が入ることを確認する。

## 注意・制約

- 初回は Library が無いためフルインポートになり時間がかかる(HDRP のため数十分かかる可能性あり)。2回目以降は Library キャッシュが効く。
- `.meta` 生成時は LFS 実体をダウンロードするため、GitHub LFS の帯域を消費する(.meta 不足が無い場合はダウンロードしない)。
- game-ci の Docker イメージは `ProjectSettings/ProjectVersion.txt`(現在 6000.3.23f1)から自動選択される。該当バージョンのイメージが無い場合は `unityVersion` を明示する必要がある。
- `.meta` の同期は `designer_develop` が正。bot の push と同時にデザイナーが同じファイルを Unity で開いて push した場合は、`designer_develop` の GUID が `designer_output` を上書きする(参照は壊れない)。
- `.meta` を作る必要がある時は、`designer_output` に届くまで数分〜10分ほどかかる。「作業完了」の通知が届いたら、実体と `.meta` がそろっている。
- 同期は前回送った後の差分(追加・変更・削除)だけを反映するので、develop 側にだけあるファイルは消えない。`designer_develop` で消したファイルだけが `designer_output` からも消える。
- 手動実行(workflow_dispatch)の同期は追加・更新だけを反映し、削除はしない。実行するブランチには `designer_develop` を選ぶ。

## Discord 通知

| タイミング | 送信元 | 通知 |
|---|---|---|
| `designer_develop` への `Artist/`(作業データ)の push | `discord-notify-push.yml` | デザイナー進捗チャンネルに「📝 作業進捗」+ コミット一覧 |
| 実体と `.meta` を `designer_output` へ送った時 | `designer-sync-output.yml` | デザイナー進捗チャンネルに「✅ 作業完了」+ 元の `designer_develop` のコミット一覧 + 担当者へのメンション |

- 「作業完了」のコミット一覧には、今回送った `designer_develop` のコミットを出す(bot のコミットは出さない。20件を超えた分は件数だけ)。手動実行の時は送らない。
- 同期で差分が無かった場合(同じ内容の上書き等)は「作業完了」は送らない。
- メンション先はワークフロー内の `MENTION_USER_ID` で変更できる。
