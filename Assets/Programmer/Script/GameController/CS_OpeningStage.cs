using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/*
 * ソロのオープニングで使う、シーンに置いた物をまとめるクラス(OpeningStageの一番上に付ける)
 * 止まって入力を待つ位置・オープニング用のSAポイント・オープニング用の悪人などを持ち、CS_PlayerOpeningが読む
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・シーンに1つだけ置く(instanceで公開する)。無ければオープニングは今までどおりのムービー1本になる(CS_PlayerIntroCamera)
 * ・_playOpeningがオフなら、オープニングの映像は何も流さない(ムービー1本も流さない)。螺旋のカメラ(スタート時の演出)だけ流れる
 * ・_openingOnlyObjectsはオープニングの間だけ出す(SAポイント・監視カメラなど)。ゲームが始まったら隠す(普段のゲームに残さない)
 *   マルチではオープニングを流さないので、ずっと隠れたまま
 * ・オープニング用の悪人(_villain)は、奇襲を待つ間だけ出す(映像の中の悪人はムービー側の複製が映る)
 * ・監視カメラ・悪人は見た目だけの物を置く(見つかる判定・AIは付けない。固定演出なので失敗させないため)
 * ・止まって待つ間のカメラ(_saWaitCamera・_ambushWaitCamera)は、置いたTransformの位置・向きをそのまま使う(空ならいつものカメラ)
 * ・置き場所はシーンビューで見て直せるよう、名前と線を描く(OnDrawGizmos)。インスペクターのボタンは CSED_OpeningStageEditor
 * ・子の並び(番号はオープニングの流れの順番)
 *   1_Movie1 / 2_SAWait(WaitPoint・WaitCamera・HidePoint・GuideMovie・SearchLights) / 3_Movie2 / 4_AmbushWait(WaitPoint・WaitCamera・Villain)
 * ・SAを待つ前のカメラ演出(_saGuideMovie。2_SAWait/GuideMovie)は、ムービーと同じく普段は止めておく。最後のカメラの位置は、SA待ちのカメラ(WaitCamera)に合わせておく(切り替わりで絵が飛ばないように)
 *   5_AmbushMovie / 6_Movie3 / Common(SecurityCameras・LetterboxCanvas・ScreenCutCanvas)
 *   場面の親を動かすと、その場面の物をまとめて動かせる
 * ・映像③の最後は、鎌の軌跡で画面を切って普段のゲームの画面へつなぐ(切る時間と線は_cutTime・_cutLineStart・_cutLineEnd。表示はCommon/ScreenCutCanvas)
 * ・映像(1・3・5・6)は、ムービーのプレハブ(PF_Opening〜。CS_TimelineMovie)をプレハブのまま子に置く。普段は止めておき(非アクティブ)、CS_PlayerOpeningが流す時だけ出す
 *   本素材に替える時は、書き出し(CSED_TimelineMovieExporter)でPF_を上書きすれば、子の中身も替わる
 *   子の中のカメラなどをField.prefabの中で直接動かすと、Field.prefab側の上書きになる(PF_は変わらない。本素材に替えた後も残るので注意)
 */
// ========================================

public class CS_OpeningStage : MonoBehaviour
{
    [Header("再生")]
    [SerializeField] private bool _playOpening = false;   // オープニングを流すか(オフなら映像は何も流さない。螺旋のカメラだけ流れる)

    [Header("SA")]
    [SerializeField] private Transform _saWaitPoint;      // SAの入力を待つ位置と向き(映像①の終わりにプレイヤーがいる所。足元)
    [SerializeField] private CS_SAPoint _saPoint;         // 入力で飛ぶSAポイント
    [SerializeField] private Transform _saWaitCamera;     // SAの入力を待つ間のカメラの位置・向き(空ならいつものカメラ)
    [SerializeField] private CS_TimelineMovie _saGuideMovie;   // SAを待つ前に流す、行く手(サーチライト)とSAポイントを見せるカメラ演出(空なら飛ばす)

    [Header("奇襲")]
    [SerializeField] private Transform _ambushWaitPoint;  // 奇襲の入力を待つ位置と向き(映像②の終わりにプレイヤーがいる所。足元)
    [SerializeField] private GameObject _villain;         // 奇襲するオープニング用の悪人(見た目だけ。奇襲を待つ間だけ出す)
    [SerializeField] private Transform _villainMarker;    // ロックオンの目印を出す位置(空なら悪人の位置)
    [SerializeField] private Transform _ambushWaitCamera; // 奇襲の入力を待つ間のカメラの位置・向き(空ならいつものカメラ)

    [Header("映像(子に置いたムービー。空ならその映像は飛ばす)")]
    [SerializeField] private CS_TimelineMovie _movie1;       // ① 映像①
    [SerializeField] private CS_TimelineMovie _movie2;       // ③ 映像②
    [SerializeField] private CS_TimelineMovie _ambushMovie;  // ⑤ 奇襲
    [SerializeField] private CS_TimelineMovie _movie3;       // ⑥ 映像③

    [Header("画面を切る(映像③の最後。鎌の軌跡に合わせる)")]
    [SerializeField][Min(0f)] private float _cutTime = 3f;                        // 映像③のこの秒数の絵で画面を切る(映像③の長さより長いと、切らずに終わる)
    [SerializeField] private Vector2 _cutLineStart = new Vector2(0f, 0.3f);       // 切る線の始め(画面の左下が(0,0)、右上が(1,1))。線はここから終わりの方へ走る
    [SerializeField] private Vector2 _cutLineEnd = new Vector2(1f, 0.7f);         // 切る線の終わり

    [Header("オープニングの間だけ出す物")]
    [SerializeField] private GameObject[] _openingOnlyObjects;   // SAポイント・監視カメラなど

    private static CS_OpeningStage s_instance;

    public static CS_OpeningStage instance => s_instance;   // シーンに置いたもの(無ければnull)
    public bool playOpening => _playOpening;
    public Transform saWaitPoint => _saWaitPoint;
    public CS_SAPoint saPoint => _saPoint;
    public Transform ambushWaitPoint => _ambushWaitPoint;
    public Transform saWaitCamera => _saWaitCamera;
    public CS_TimelineMovie saGuideMovie => _saGuideMovie;
    public Transform ambushWaitCamera => _ambushWaitCamera;
    public GameObject villain => _villain;
    public GameObject[] openingOnlyObjects => _openingOnlyObjects;
    public CS_TimelineMovie movie1 => _movie1;
    public CS_TimelineMovie movie2 => _movie2;
    public CS_TimelineMovie ambushMovie => _ambushMovie;
    public CS_TimelineMovie movie3 => _movie3;
    public float cutTime => _cutTime;
    public Vector2 cutLineStart => _cutLineStart;
    public Vector2 cutLineEnd => _cutLineEnd;
    public Transform villainMarker => _villainMarker != null ? _villainMarker : (_villain != null ? _villain.transform : null);
    public bool isReady => _saWaitPoint != null && _saPoint != null && _ambushWaitPoint != null && _villain != null;   // オープニングに要る物がそろっているか

    private void Awake()
    {
        if (s_instance != null && s_instance != this) Debug.LogWarning("[CS_OpeningStage] シーンに2つ以上あります", this);
        s_instance = this;

        // 普段は隠しておく(オープニングを流す時だけ出す)
        SetOpeningObjectsActive(false);
        SetVillainVisible(false);
        foreach (CS_TimelineMovie movie in new[] { _movie1, _saGuideMovie, _movie2, _ambushMovie, _movie3 })
        {
            if (movie != null) movie.gameObject.SetActive(false);
        }
    }

    private void OnDestroy()
    {
        if (s_instance == this) s_instance = null;
    }

    // オープニングを始める(オープニング用の物を出す)
    public void Begin()
    {
        SetOpeningObjectsActive(true);
        SetVillainVisible(false);
    }

    // オープニングを終える(オープニング用の物を隠す)
    public void End()
    {
        SetOpeningObjectsActive(false);
        SetVillainVisible(false);
    }

    // オープニング用の悪人を出す・隠す
    public void SetVillainVisible(bool visible)
    {
        if (_villain != null) _villain.SetActive(visible);
    }

#if UNITY_EDITOR
    // シーンビューに、置いた物の名前と、待つ位置から狙う先への線を描く(選んでいなくても見える)
    private void OnDrawGizmos()
    {
        DrawPoint(_saWaitPoint, "② SA待ち 立つ所", Color.cyan);
        DrawPoint(_saPoint != null ? _saPoint.transform : null, "② SA待ち 飛ぶ先", Color.cyan);
        DrawLine(_saWaitPoint, _saPoint != null ? _saPoint.transform : null, Color.cyan);
        DrawCamera(_saWaitCamera, "② SA待ち カメラ", Color.cyan);

        DrawPoint(_ambushWaitPoint, "④ 奇襲待ち 立つ所", Color.red);
        DrawPoint(_villain != null ? _villain.transform : null, "④ 奇襲待ち 悪人", Color.red);
        DrawLine(_ambushWaitPoint, _villain != null ? _villain.transform : null, Color.red);
        DrawCamera(_ambushWaitCamera, "④ 奇襲待ち カメラ", Color.red);
    }

    private static void DrawPoint(Transform target, string label, Color color)
    {
        if (target == null) return;

        Gizmos.color = color;
        Gizmos.DrawWireSphere(target.position + Vector3.up * 0.9f, 0.5f);
        Gizmos.DrawLine(target.position, target.position + Vector3.up * 2f);
        Gizmos.DrawLine(target.position + Vector3.up * 0.1f, target.position + Vector3.up * 0.1f + target.forward * 1.5f);   // 向き
        Handles.color = color;
        Handles.Label(target.position + Vector3.up * 2.4f, label);
    }

    private static void DrawLine(Transform from, Transform to, Color color)
    {
        if (from == null || to == null) return;

        Gizmos.color = color;
        Gizmos.DrawLine(from.position + Vector3.up * 0.9f, to.position + Vector3.up * 0.9f);
    }

    private static void DrawCamera(Transform target, string label, Color color)
    {
        if (target == null) return;

        Gizmos.color = color;
        Gizmos.matrix = Matrix4x4.TRS(target.position, target.rotation, Vector3.one);
        Gizmos.DrawFrustum(Vector3.zero, 40f, 2f, 0.1f, 16f / 9f);
        Gizmos.matrix = Matrix4x4.identity;
        Handles.Label(target.position + Vector3.up * 0.5f, label);
    }
#endif

    private void SetOpeningObjectsActive(bool active)
    {
        if (_openingOnlyObjects == null) return;

        foreach (GameObject target in _openingOnlyObjects)
        {
            if (target != null) target.SetActive(active);
        }
    }
}
