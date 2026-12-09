using System.Collections.Generic;
using UnityEngine;

/*
 * ムービー(オープニングの映像①②③・奇襲・鎌)の中身を、差し替えと値の調整だけで作るための設定
 * ムービーのプレハブ(PlayableDirectorの付いた物)に付け、インスペクタの「Timelineに反映」でTimelineを作り直す
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・ゲーム中は何もしない(設定を持つだけ)。Timelineを作るのはCSED_OpeningMovieSetupEditor
 * ・登場するキャラ(_actors): 名前とモデルのプレハブ。反映すると Actors/名前(動かす親)/Model(モデル) を作る
 *   モデルを差し替えて反映すると、Modelが入れ替わり、モーションのつなぎ先も直る
 * ・動き(_moves): キャラが、いつ・何秒で・どの目印からどの目印へ・どのモーションで動くか
 *   終わりの目印が空なら、始めの目印に止まったままモーションだけ流す。同じキャラに何行でも並べてよい
 * ・カット(_cuts): いつ・何秒、どのカメラの目印から映すか。終わりの目印を入れると、その間を動く。揺れ・画角も決められる
 * ・目印は、ムービーの中の空のオブジェクト(Marks・Camerasの下)。シーンビューでドラッグして直す
 * ・反映で作り直すのは、名前が「[自動]」で始まるトラックだけ。手で足したトラック(画面演出など)は残す
 */
// ========================================

public class CS_OpeningMovieSetup : MonoBehaviour
{
    [System.Serializable]
    public class Actor
    {
        [Tooltip("キャラの名前(動きの行で、この名前を選ぶ)")]
        public string name = "Player";

        [Tooltip("モデルのプレハブ(差し替えて反映すると入れ替わる)")]
        public GameObject modelPrefab;
    }

    [System.Serializable]
    public class Move
    {
        [Tooltip("動くキャラの名前(登場するキャラの名前と同じにする)")]
        public string actorName = "Player";

        [Tooltip("始まる時間(秒)")]
        [Min(0f)] public float start;

        [Tooltip("長さ(秒)。短いほど速く動く")]
        [Min(0.01f)] public float duration = 1f;

        [Tooltip("始めの目印")]
        public Transform from;

        [Tooltip("終わりの目印(空なら始めの目印に止まったまま)")]
        public Transform to;

        [Tooltip("流すモーション(空ならモーションは流さない)")]
        public AnimationClip animation;

        [Tooltip("進み方(横: 始め0〜終わり1、縦: 始めの目印0〜終わりの目印1)")]
        public AnimationCurve curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    }

    [System.Serializable]
    public class Cut
    {
        [Tooltip("カットの名前(Timelineに表示するだけ)")]
        public string label = "Cut";

        [Tooltip("始まる時間(秒)")]
        [Min(0f)] public float start;

        [Tooltip("長さ(秒)")]
        [Min(0.01f)] public float duration = 1f;

        [Tooltip("カメラの目印")]
        public Transform cameraMark;

        [Tooltip("カメラの終わりの目印(入れると、その間を動く。空なら止めたまま)")]
        public Transform cameraMarkEnd;

        [Tooltip("画角(度)")]
        [Range(5f, 120f)] public float fieldOfView = 40f;

        [Tooltip("揺れの強さ(0なら揺らさない。1で手持ちくらい)")]
        [Min(0f)] public float shake;
    }

    [Tooltip("ムービーを映すカメラ")]
    [SerializeField] private Camera _movieCamera;

    [Tooltip("登場するキャラ")]
    [SerializeField] private List<Actor> _actors = new List<Actor>();

    [Tooltip("キャラの動き")]
    [SerializeField] private List<Move> _moves = new List<Move>();

    [Tooltip("カット(カメラ)")]
    [SerializeField] private List<Cut> _cuts = new List<Cut>();

    public Camera movieCamera => _movieCamera;
    public IReadOnlyList<Actor> actors => _actors;
    public IReadOnlyList<Move> moves => _moves;
    public IReadOnlyList<Cut> cuts => _cuts;
}
