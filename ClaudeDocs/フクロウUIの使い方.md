# フクロウ UI の使い方（`CS_UIPoliceDetectionPresenter` / `CS_UIPoliceDetectionView`）

フクロウ（AIガイド）が道案内で先を飛んでいる間に、フクロウがカメラに写っていなければ、画面中央の見えない楕円の上に「フクロウのアイコン」を出して、フクロウがいる方向を知らせる UI です。
警戒UI（警察の目アイコン）と同じ楕円を使います。警戒UIそのものは「警戒UIの使い方.md」を見てください。

- Issue：#681「フクロウナビが画面の外にいる時に、画面のふちでフクロウの位置を知らせる」
- 仕様の元：Confluence「UI」（フクロウナビが画面外に行った時のUI）
- 実装：元浪さん（PR #697「feat: フクロウUIの追加」）

```
(呼び出し側 ※未実装) ──SetOwlTransform / SetOwlGuiding──▶ Presenter(毎フレーム、写っているか・方向を計算) ──RenderOwl / HideOwl──▶ View(フクロウのアイコン)
```

---

## 仕様（表示ルール）

| 条件 | 表示 |
|---|---|
| 先導中 かつ カメラに写っていない | 楕円上の、フクロウがいる方向にアイコンを出す |
| 先導中でない | 出さない |
| フクロウがカメラに写っている | 出さない |
| フクロウの Transform が未設定 | 出さない |

- 方向は **プレイヤーの向き基準**（正面＝楕円の上、真後ろ＝楕円の下）。高さの差は無視する（水平方向だけで計算）
- 楕円上の位置の計算は、警察の目アイコンと同じ（View の `_ellipseRadiusX` / `_ellipseRadiusY` を共用）
- アイコンは **回転させず、常に正立** のまま出す（警察の△のように外向きには回さない）
- アイコンは常に最大1つ。最初に出す時に `OwlIcon.prefab` から生成し、以後は表示/非表示を切り替えて使い回す
- アイコンはクリック判定を持たない（生成時に子の `Graphic` すべての `raycastTarget` を切る）
- 「カメラに写っている」の判定：フクロウの位置をカメラのビューポート座標に変換し、カメラの前（z > 0）で、x・y が 0〜1（＋余裕 `_owlViewportMargin`）に入っていれば写っている扱い。壁などに隠れているかは見ていない

---

## 仕組み

既存の警戒UIの Presenter / View に、フクロウ用の処理を足しています。Model は使いません（フクロウの状態は Presenter が直接持つ）。

| クラス / アセット | ファイル | フクロウUIでの役割 |
|---|---|---|
| `CS_UIPoliceDetectionPresenter` | `Script/UI/UI_PoliceDetection/CS_UIPoliceDetectionPresenter.cs` | フクロウの Transform と先導状態を持ち、`LateUpdate` で「出すか」と方向（角度）を計算して View へ渡す |
| `CS_UIPoliceDetectionView` | `Script/UI/UI_PoliceDetection/CS_UIPoliceDetectionView.cs` | `RenderOwl(角度)` で楕円上に配置、`HideOwl()` で非表示 |
| `OwlIcon.prefab` | `Prefab/UI/InGame/Police/OwlIcon.prefab` | アイコンの見た目（画像は `Assets/Designer/UI/InGame/Line of Sight_Owl.png`） |
| `UICanvas.prefab` | `Prefab/UI/InGame/UICanvas.prefab` | View の `_owlIconPrefab` に `OwlIcon.prefab` を設定済み |

- フクロウの処理は警察の処理の後（`_view.Render` の後）に毎フレーム行う
- Presenter の `LateUpdate` は、Model・View・プレイヤーの Transform のどれかが無いと何もしない。つまり **警戒UIと同じく `SetPlayerTransform` 済みである必要がある**

### Presenter のメソッド

| メソッド | 説明 |
|---|---|
| `SetOwlTransform(Transform)` | 方向を出す対象のフクロウを設定する |
| `SetOwlGuiding(bool)` | フクロウが先導中かを設定する。先導状態が変わるたびに呼ぶ |
| `SetCamera(Camera)` | 「写っているか」の判定に使うカメラを設定する |
| `SetPlayerTransform(Transform)` | （既存）方向の基準にするプレイヤー。カメラが未設定なら、ここでプレイヤーの子からカメラを探して使う |

判定に使うカメラの決まり方（上から順に）：

1. Inspector の `_camera`、または `SetCamera` で設定したカメラ
2. `SetPlayerTransform` で渡した Transform の子にあるカメラ（非アクティブも含む）
3. `Camera.main`

### Inspector の項目

| コンポーネント | 項目 | 内容 |
|---|---|---|
| Presenter | `_camera` | 写っているか判定するカメラ。空なら上の順で決まる（UICanvas.prefab では空） |
| Presenter | `_owlViewportMargin` | 画面端の判定の余裕（0〜0.5）。正の値にすると、画面の少し外側まで「写っている」扱いになる |
| View | `_owlIconPrefab` | 出すアイコンの Prefab（UICanvas.prefab では `OwlIcon.prefab`） |

---

## 未対応：呼び出し側のつなぎ込み

PR #697 の時点では、`SetOwlTransform` と `SetOwlGuiding` を呼んでいる所がありません。このままでは **アイコンは出ません**。

フクロウ側（秋野さん担当の `CS_PlayerAIGuideBody`）には、次の情報があります。

| プロパティ | 内容 |
|---|---|
| `isLeading` | 道案内の点線に沿って先を飛んでいる間 true |
| `modelTransform` | フクロウの体（モデル）の Transform。体が無い時は null |

これらを Presenter の `SetOwlGuiding` / `SetOwlTransform` に渡す処理が必要です。
また、外から触る窓口は警戒UIでは `CS_PoliceDetectionController` ですが、フクロウ用のメソッドは今は Presenter にしかありません。

---

## 表示の確認

デバッグモードはありません。上のつなぎ込みができた後、悪人がいるシーンで道案内の点線が出ている間（フクロウが先を飛んでいる間）に、カメラをフクロウから外して確認してください。
