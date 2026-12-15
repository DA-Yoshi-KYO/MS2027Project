/* ================================================
 *
 * ================================================
 * 制作者：吉田京志郎
 * ------------------------------------------------
 * 2026-12-13 | 初回作成(仮の見た目)
 * ================================================ */

using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 画面を2つに切る表示(ScreenCut)の View。
///
/// 1. 絵を切れていない形で画面いっぱいに出し、切る線を始めから終わりへ走らせる(_lineDuration 秒)
/// 2. 線を消しながら、絵を線の両側へずらして画面の外へ出す(_slideDuration 秒。だんだん速く)
/// 3. 出ていったらPresenterへ知らせる
///
/// ・時間はゲームの時間の速さの影響を受けない。切り替わりの重いフレームで飛ばないよう、1フレームに進める時間に上限を付ける
/// </summary>
public class CS_UIScreenCutView :
    CS_BaseView<CS_UIScreenCutPresenter>
{
    private const float _maxFrameStep = 0.1f;   // 1フレームで進める時間の上限(秒)。小さくすると、処理が重い時にスローになる

    [Header("部品")]
    [Tooltip("切る線の左側(線の進む向きに見て)の絵")]
    [SerializeField] private CS_UIScreenCutPiece _leftPiece;

    [Tooltip("切る線の右側(線の進む向きに見て)の絵")]
    [SerializeField] private CS_UIScreenCutPiece _rightPiece;

    [Tooltip("切る線(左端の真ん中を軸にしたImage)")]
    [SerializeField] private Image _line;

    [Header("動き")]
    [Tooltip("切る線が画面の端から端まで走る秒数")]
    [Min(0.01f)]
    [SerializeField] private float _lineDuration = 0.1f;

    [Tooltip("切れた絵が画面の外へ出ていく秒数")]
    [Min(0.01f)]
    [SerializeField] private float _slideDuration = 0.45f;

    [Tooltip("離れながら、線に沿ってもずれる量(離れる量を1とした割合)")]
    [Min(0f)]
    [SerializeField] private float _alongRate = 0.35f;

    [Tooltip("線の太さ(基準の解像度でのピクセル)")]
    [Min(1f)]
    [SerializeField] private float _lineWidth = 10f;

    private bool _isPlaying;
    private float _elapsed;
    private Vector2 _direction;     // 線の進む向き
    private Vector2 _normal;        // 線の左側を向く向き
    private float _leftDistance;    // 左の絵が画面の外へ出るまでに離れる長さ
    private float _rightDistance;
    private float _lineLength;      // 画面の中を通る線の長さ

    /// <summary>
    /// 絵を線で切る。線の位置は画面の左下を(0,0)、右上を(1,1)とした位置
    /// </summary>
    public void Play(Texture picture, Vector2 lineStart, Vector2 lineEnd)
    {
        Vector2 size = ((RectTransform)transform).rect.size;
        Vector2 point = Vector2.Scale(lineStart - Vector2.one * 0.5f, size);    // 画面の真ん中を(0,0)とした位置
        _direction = Vector2.Scale(lineEnd - lineStart, size).normalized;
        if (_direction == Vector2.zero) _direction = Vector2.right;
        _normal = new Vector2(-_direction.y, _direction.x);

        _leftPiece.SetPicture(picture, point, _normal);
        _rightPiece.SetPicture(picture, point, -_normal);
        _leftDistance = GetFarthestDistance(size, point, _normal);
        _rightDistance = GetFarthestDistance(size, point, -_normal);
        PlaceLine(size, point);

        _elapsed = 0f;
        _isPlaying = true;
        SetPartsActive(true);
        Apply();
    }

    /// <summary>
    /// すぐ消す
    /// </summary>
    public void Hide()
    {
        _isPlaying = false;
        SetPartsActive(false);
        _leftPiece.ClearPicture();
        _rightPiece.ClearPicture();
    }

    private void Update()
    {
        if (!_isPlaying) return;

        _elapsed += Mathf.Min(Time.unscaledDeltaTime, _maxFrameStep);
        if (_elapsed >= _lineDuration + _slideDuration)
        {
            Hide();
            _presenter.NotifyFinished();
            return;
        }
        Apply();
    }

    // 今の時間の、線の長さと絵の位置にする
    private void Apply()
    {
        float lineRate = Mathf.Clamp01(_elapsed / _lineDuration);
        float slideRate = Mathf.Clamp01((_elapsed - _lineDuration) / _slideDuration);

        // 線は始めから終わりへ伸び、絵が離れ始めたら細くなって消える
        _line.rectTransform.sizeDelta = new Vector2(_lineLength * lineRate, _lineWidth * Mathf.Clamp01(1f - slideRate * 3f));

        float move = slideRate * slideRate * slideRate;   // だんだん速く
        _leftPiece.rectTransform.anchoredPosition = (_normal + _direction * _alongRate) * (_leftDistance * move);
        _rightPiece.rectTransform.anchoredPosition = -(_normal + _direction * _alongRate) * (_rightDistance * move);
    }

    // 線を、画面の端に入ってくる所へ置く
    private void PlaceLine(Vector2 size, Vector2 point)
    {
        float enter = float.NegativeInfinity;
        float exit = float.PositiveInfinity;
        for (int axis = 0; axis < 2; axis++)
        {
            if (Mathf.Abs(_direction[axis]) < 0.0001f) continue;

            float a = (-size[axis] * 0.5f - point[axis]) / _direction[axis];
            float b = (size[axis] * 0.5f - point[axis]) / _direction[axis];
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            exit = Mathf.Min(exit, Mathf.Max(a, b));
        }

        _lineLength = Mathf.Max(0f, exit - enter);
        _line.rectTransform.anchoredPosition = point + _direction * enter;
        _line.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(_direction.y, _direction.x) * Mathf.Rad2Deg);
    }

    // 線から、normalの側で一番遠い画面の角までの長さ
    private static float GetFarthestDistance(Vector2 size, Vector2 point, Vector2 normal)
    {
        Vector2 corner = new Vector2(Mathf.Sign(normal.x) * size.x, Mathf.Sign(normal.y) * size.y) * 0.5f;
        return Mathf.Max(0f, Vector2.Dot(corner - point, normal));
    }

    private void SetPartsActive(bool active)
    {
        _leftPiece.gameObject.SetActive(active);
        _rightPiece.gameObject.SetActive(active);
        _line.gameObject.SetActive(active);
    }
}
