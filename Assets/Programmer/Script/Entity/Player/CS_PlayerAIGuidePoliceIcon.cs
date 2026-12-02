using UnityEngine;

/*
 * 近くに警察陣営がいる時に、AIガイド(フクロウ)の頭上に警察のアイコンを出すクラス
 * 仕様はConfluence「ナビフクロウ(AIガイド)」の「至近距離に警察がいるとき」。Issue #650
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・自分のプレイヤー(isLocalPlayer)の画面にだけ出す(AIガイドの体も自分の画面にだけいるため)。通信はしない
 * ・出す条件: プレイヤーから_range(m。既定10m)以内に、警察(CS_PoliceBrain)がいる時
 *   _includeDronesがオンなら、巡回ドローン(CS_SecurityDrone)も含める(Issueの「警察陣営」に合わせ、既定オン)
 *   場に出ていない(非表示の)警察・ドローンは数えない。一覧はCS_NpcWorld(一定間隔でまとめて取り直している)を使う
 *   見えているか(スキャン済みか)は見ない(すぐ近くの危険を知らせるため)
 * ・アイコンはミニマップの警察アイコンと同じもの(_iconPrefab = PoliceMiniMap.prefab)を、ワールド空間のCanvasに置いて出す
 *   大きさは_iconWorldSize(m。プレハブの100pxをこの大きさにする)。AIガイドの体の_iconOffset(m)上に置き、いつもカメラの方を向ける
 * ・頭上のアイコンの優先度: 警察のアイコンが一番。悪人への道案内中の「！」マーク(まだ無い)を作る時は、
 *   isShowingがtrueの間は「！」を出さないようにする(仕様「悪人へのナビ中も頭上にアイコンを出しますが、警察の方が優先度高」)
 * ・AIガイドの体(CS_PlayerAIGuideBody)を出していない時は、何も出さない
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
[RequireComponent(typeof(CS_PlayerAIGuideBody))]
public class CS_PlayerAIGuidePoliceIcon : MonoBehaviour
{
    [Header("出す条件")]
    [SerializeField][Min(0f)] private float _range = 10f;                  // プレイヤーからこの距離(m)以内に警察がいたら出す
    [SerializeField] private bool _includeDrones = true;                   // 巡回ドローンも警察陣営として数えるか

    [Header("アイコン")]
    [SerializeField] private GameObject _iconPrefab;                       // ミニマップの警察アイコン(PoliceMiniMap.prefab。空なら出さない)
    [SerializeField][Min(0.01f)] private float _iconWorldSize = 0.35f;    // アイコンの大きさ(m。プレハブの100pxをこの大きさにする)
    [SerializeField] private Vector3 _iconOffset = new Vector3(0f, 0.55f, 0f);   // AIガイドの体からの位置(m。頭上)

    private const float _prefabPixelSize = 100f;   // PoliceMiniMap.prefabの大きさ(px)

    private CS_Player _player;
    private CS_PlayerAIGuideBody _body;
    private Transform _icon;

    public bool isShowing => _icon != null && _icon.gameObject.activeSelf;   // 警察のアイコンを出しているか(他の頭上のアイコンはこの間は出さない)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _body = GetComponent<CS_PlayerAIGuideBody>();
    }

    private void OnDestroy()
    {
        if (_icon != null) Destroy(_icon.gameObject);
    }

    private void LateUpdate()
    {
        bool shouldShow = _iconPrefab != null && _player.isLocalPlayer && IsPoliceNearby() && _body.TryGetBodyPosition(out _);
        if (!shouldShow)
        {
            if (_icon != null) _icon.gameObject.SetActive(false);
            return;
        }

        if (_icon == null) CreateIcon();
        if (!_icon.gameObject.activeSelf) _icon.gameObject.SetActive(true);

        _body.TryGetBodyPosition(out Vector3 bodyPosition);
        Camera camera = _player.playerCamera;
        Quaternion facing = camera != null ? camera.transform.rotation : Quaternion.identity;
        _icon.SetPositionAndRotation(bodyPosition + _iconOffset, facing);
    }

    // プレイヤーから_range以内に、場に出ている警察(と巡回ドローン)がいるか
    private bool IsPoliceNearby()
    {
        float sqrRange = _range * _range;
        Vector3 origin = transform.position;

        foreach (CS_PoliceBrain police in CS_NpcWorld.police)
        {
            if (police != null && police.gameObject.activeInHierarchy && (police.transform.position - origin).sqrMagnitude <= sqrRange) return true;
        }

        if (!_includeDrones) return false;
        foreach (CS_SecurityDrone drone in CS_NpcWorld.securityDrones)
        {
            if (drone != null && drone.gameObject.activeInHierarchy && (drone.transform.position - origin).sqrMagnitude <= sqrRange) return true;
        }
        return false;
    }

    // ワールド空間のCanvasを作り、ミニマップの警察アイコンを中に置く
    private void CreateIcon()
    {
        GameObject root = new GameObject("AIGuidePoliceIcon", typeof(RectTransform), typeof(Canvas));
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform rect = root.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(_prefabPixelSize, _prefabPixelSize);
        root.transform.localScale = Vector3.one * (_iconWorldSize / _prefabPixelSize);

        GameObject icon = Instantiate(_iconPrefab, root.transform, false);
        RectTransform iconRect = icon.transform as RectTransform;
        if (iconRect != null) iconRect.anchoredPosition = Vector2.zero;

        _icon = root.transform;
    }
}
