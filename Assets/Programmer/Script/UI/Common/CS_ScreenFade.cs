using UnityEngine;
using UnityEngine.UI;

/*
 * 画面全体を黒くフェードさせる(暗転・暗転解除)クラス
 * シーンに置かなくてよい。最初に使った時に、一番手前に黒い画面(Canvas + Image)を自分で作る
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・使い方: CS_ScreenFade.FadeOut(秒) で黒くし、CS_ScreenFade.FadeIn(秒) で戻す。今の濃さは CS_ScreenFade.alpha(0〜1)
 *   途中で反対の向きを呼んだ時は、今の濃さからそのまま向きを変える(いきなり黒・透明にはしない)
 * ・時間は実際の時間(Time.unscaledDeltaTime)で進める(ゲームの時間の速さが変わっても同じ速さで暗転する)
 * ・黒い画面は、他のUI(HUD・AIガイドの会話など)より手前に出す(_sortingOrder)。透明な間は画面を出さない(描画しない)
 *   クリック・タッチは受け取らない(raycastTargetをオフ)
 * ・シーンを読み直すと黒い画面も消える(シーンの物として作る)。次に使った時にまた作る
 * ・今はソロでタワーへ戻る時(CS_PlayerTowerCarry)だけが使う
 */
// ========================================

public class CS_ScreenFade : MonoBehaviour
{
    private const int _sortingOrder = 1000;     // 他のUIより手前に出す(AIガイドの会話は50)

    private static CS_ScreenFade _instance;

    private Canvas _canvas;
    private Image _image;
    private float _alpha;           // 今の濃さ(0: 透明 〜 1: 真っ黒)
    private float _target;          // 向かう濃さ
    private float _speed;           // 1秒あたりに変わる濃さ

    // 今の濃さ(0: 透明 〜 1: 真っ黒)。黒い画面がまだ無ければ0
    public static float alpha => _instance != null ? _instance._alpha : 0f;
    public static bool isBlack => alpha >= 1f;      // 真っ黒になりきったか
    public static bool isClear => alpha <= 0f;      // 透明になりきったか

    // duration秒かけて黒くする(0なら、すぐ黒くする)
    public static void FadeOut(float duration)
    {
        GetOrCreate().StartFade(1f, duration);
    }

    // duration秒かけて透明に戻す(0なら、すぐ戻す)
    public static void FadeIn(float duration)
    {
        if (_instance == null) return;   // 一度も黒くしていなければ、何もしない
        _instance.StartFade(0f, duration);
    }

    private static CS_ScreenFade GetOrCreate()
    {
        if (_instance != null) return _instance;

        GameObject root = new GameObject("ScreenFade");
        _instance = root.AddComponent<CS_ScreenFade>();
        _instance.Build();
        return _instance;
    }

    // Domain Reloadオフ対策(再生のたびに空にする)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        _instance = null;
    }

    // 一番手前に、画面全体を覆う黒い画像を作る
    private void Build()
    {
        _canvas = gameObject.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = _sortingOrder;

        GameObject imageObject = new GameObject("Black", typeof(RectTransform));
        imageObject.transform.SetParent(transform, false);
        RectTransform rect = (RectTransform)imageObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        _image = imageObject.AddComponent<Image>();
        _image.raycastTarget = false;
        Apply();
    }

    private void StartFade(float target, float duration)
    {
        _target = target;
        _speed = duration > 0f ? 1f / duration : float.MaxValue;
        if (duration <= 0f) _alpha = target;
        Apply();
    }

    private void Update()
    {
        if (Mathf.Approximately(_alpha, _target)) return;

        _alpha = Mathf.MoveTowards(_alpha, _target, _speed * Time.unscaledDeltaTime);
        Apply();
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    // 濃さを画面へ反映する(透明な間はCanvasごと描かない)
    private void Apply()
    {
        _image.color = new Color(0f, 0f, 0f, _alpha);
        _canvas.enabled = _alpha > 0f;
    }
}
