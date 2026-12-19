/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-16 | 初回作成
 * 2026-12-16 | 表示モード(固定・順番に流す)と、切り替わり方を追加
 * 2026-12-17 | 再生していない時も、配置ツールから動きを進められるようにした
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ホログラムの広告板の画像を切り替えるクラス
/// マテリアル(MT_Symbol)とシェーダーは変えずに、このRendererだけの値(MaterialPropertyBlock)で、画像・濃さ・画像の範囲を変える
/// 板は、今の画像(Current)と次の画像(Next)の2組(それぞれ表と裏)。切り替わる間だけ、Nextを出す
/// </summary>
[ExecuteAlways]
public class CS_HologramSymbol : MonoBehaviour
{
    private const float _boardSize = 5.0f;   // 板の一辺の長さ(m。根のScaleが1の時)

    private static readonly int _mainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int _mainTexStId = Shader.PropertyToID("_MainTex_ST");
    private static readonly int _alphaId = Shader.PropertyToID("_Alpha");

    [Header("板")]
    [SerializeField] private Transform _currentPanel;
    [SerializeField] private Transform _nextPanel;
    [SerializeField] private Renderer[] _currentRenderers = new Renderer[0];
    [SerializeField] private Renderer[] _nextRenderers = new Renderer[0];

    [Header("画像")]
    [SerializeField]
    [Tooltip("切り替える画像(Symbol01から順)")]
    private Texture2D[] _symbols = new Texture2D[0];

    [SerializeField]
    [Tooltip("順番に流す時に使う画像の番号(1 = Symbol01)。空なら全部")]
    private int[] _selectedNumbers = new int[0];

    [Header("表示")]
    [SerializeField]
    private CSE_HologramDisplayMode _displayMode = CSE_HologramDisplayMode.Fixed;

    [SerializeField, Min(1)]
    [Tooltip("固定の時に表示する画像の番号(1 = Symbol01)")]
    private int _symbolNumber = 1;

    [SerializeField]
    private CSE_HologramOrder _order = CSE_HologramOrder.Ascending;

    [SerializeField, Min(0.0f)]
    [Tooltip("順番に流す時に、次の画像へ切り替える間隔(秒)。0なら切り替えない")]
    private float _switchInterval = 3.0f;

    [SerializeField]
    private CSE_HologramTransition _transition = CSE_HologramTransition.Fade;

    [SerializeField, Min(0.0f)]
    [Tooltip("切り替わりにかける時間(秒)")]
    private float _transitionTime = 0.5f;

    private readonly List<int> _playList = new List<int>();   // 流す順に並べた画像の番号
    private MaterialPropertyBlock _propertyBlock;
    private int _playIndex;
    private int _shownNumber;
    private int _nextNumber;
    private float _timer;

    public int symbolNumber => _symbolNumber;
    public int symbolCount => _symbols.Length;
    public IReadOnlyList<Texture2D> symbols => _symbols;

    /// <summary>
    /// 表示する画像を、固定で切り替えるメソッド。範囲の外の番号は、端の画像にする
    /// </summary>
    /// <param name="number">画像の番号(1から)</param>
    public void SetSymbol(int number)
    {
        _symbolNumber = Mathf.Clamp(number, 1, Mathf.Max(1, _symbols.Length));
        _displayMode = CSE_HologramDisplayMode.Fixed;
        Restart();
    }

    private void OnEnable()
    {
        Restart();
    }

    private void OnValidate()
    {
        Restart();
    }

    private void Update()
    {
        if (Application.isPlaying) Advance(Time.deltaTime);
    }

    /// <summary>
    /// 順番に流す時の表示を、指定した時間だけ進めるメソッド(再生中はUpdate、再生していない時は配置ツールのプレビューが呼ぶ)
    /// </summary>
    public void Advance(float deltaTime)
    {
        if (_displayMode != CSE_HologramDisplayMode.Sequence) return;
        if (_switchInterval <= 0.0f || _playList.Count < 2) return;

        _timer += deltaTime;
        float duration = _transition == CSE_HologramTransition.None ? 0.0f : Mathf.Min(_transitionTime, _switchInterval);
        float start = _switchInterval - duration;
        if (_timer >= _switchInterval)
        {
            _timer = 0.0f;
            _playIndex = (_playIndex + 1) % _playList.Count;
            Show(_playList[_playIndex]);
        }
        else if (duration > 0.0f && _timer >= start)
        {
            Blend(_playList[(_playIndex + 1) % _playList.Count], (_timer - start) / duration);
        }
    }

    /// <summary>
    /// 流す順番を作り直して、最初の画像を出すメソッド
    /// </summary>
    public void Restart()
    {
        _playList.Clear();
        if (_selectedNumbers.Length == 0)
        {
            for (int i = 1; i <= _symbols.Length; i++) _playList.Add(i);
        }
        else
        {
            foreach (int number in _selectedNumbers)
            {
                if (number >= 1 && number <= _symbols.Length) _playList.Add(number);
            }
        }
        _playList.Sort();
        if (_order == CSE_HologramOrder.Descending) _playList.Reverse();

        _playIndex = 0;
        _timer = 0.0f;
        bool sequence = _displayMode == CSE_HologramDisplayMode.Sequence && _playList.Count > 0;
        Show(sequence ? _playList[0] : _symbolNumber);
    }

    // 切り替わりの途中でない、1枚だけの表示にする
    private void Show(int number)
    {
        _shownNumber = number;
        if (_nextPanel != null) _nextPanel.gameObject.SetActive(false);
        Draw(_currentPanel, _currentRenderers, number, 0.0f, 1.0f, 0.0f, 1.0f, 0.0f, 0.0f, 1.0f);
    }

    // 切り替わりの途中(progress: 0 = 今の画像 / 1 = 次の画像)を表示する
    private void Blend(int next, float progress)
    {
        float p = Mathf.SmoothStep(0.0f, 1.0f, progress);
        bool swapsBoard = _transition == CSE_HologramTransition.Fade || _transition == CSE_HologramTransition.Flip;
        if (swapsBoard)
        {
            // 板は1組のまま。前半で今の画像を隠し、後半で次の画像を出す
            int number = p < 0.5f ? _shownNumber : next;
            float visible = Mathf.Abs(1.0f - p * 2.0f);
            bool flip = _transition == CSE_HologramTransition.Flip;
            float half = flip ? visible * 0.5f : 0.5f;
            Draw(_currentPanel, _currentRenderers, number, 0.5f - half, 0.5f + half, 0.0f, 1.0f, 0.0f, 0.0f, flip ? 1.0f : visible, true);
            return;
        }

        if (_nextPanel == null) return;

        _nextNumber = next;
        _nextPanel.gameObject.SetActive(true);
        switch (_transition)
        {
            case CSE_HologramTransition.SlideSide:
                Draw(_currentPanel, _currentRenderers, _shownNumber, 0.0f, 1.0f - p, 0.0f, 1.0f, p, 0.0f, 1.0f);
                Draw(_nextPanel, _nextRenderers, _nextNumber, 1.0f - p, 1.0f, 0.0f, 1.0f, p - 1.0f, 0.0f, 1.0f);
                break;
            case CSE_HologramTransition.SlideUp:
                Draw(_currentPanel, _currentRenderers, _shownNumber, 0.0f, 1.0f, p, 1.0f, 0.0f, -p, 1.0f);
                Draw(_nextPanel, _nextRenderers, _nextNumber, 0.0f, 1.0f, 0.0f, p, 0.0f, 1.0f - p, 1.0f);
                break;
            default:   // Wipe
                Draw(_currentPanel, _currentRenderers, _shownNumber, p, 1.0f, 0.0f, 1.0f, 0.0f, 0.0f, 1.0f);
                Draw(_nextPanel, _nextRenderers, _nextNumber, 0.0f, p, 0.0f, 1.0f, 0.0f, 0.0f, 1.0f);
                break;
        }
    }

    /// <summary>
    /// 板の一部(u0～u1, v0～v1。全体は0～1)に、画像を出すメソッド
    /// </summary>
    /// <param name="shiftU">画像をずらす量(横)。板の位置uには、画像のu + shiftUが出る</param>
    /// <param name="shiftV">画像をずらす量(縦)</param>
    /// <param name="alpha">マテリアルの不透明度に掛ける値</param>
    /// <param name="wholeImage">範囲に画像全体を縮めて出すか(Flip用)</param>
    private void Draw(Transform panel, Renderer[] renderers, int number, float u0, float u1, float v0, float v1,
        float shiftU, float shiftV, float alpha, bool wholeImage = false)
    {
        if (panel == null || number < 1 || number > _symbols.Length || _symbols[number - 1] == null) return;

        float width = Mathf.Max(0.0001f, u1 - u0);
        float height = Mathf.Max(0.0001f, v1 - v0);
        panel.localScale = new Vector3(width, height, 1.0f);
        panel.localPosition = new Vector3((0.5f - (u0 + u1) * 0.5f) * _boardSize, ((v0 + v1) * 0.5f - 0.5f) * _boardSize, 0.0f);
        Vector4 region = wholeImage ? new Vector4(1.0f, 1.0f, 0.0f, 0.0f) : new Vector4(width, height, u0 + shiftU, v0 + shiftV);

        if (_propertyBlock == null) _propertyBlock = new MaterialPropertyBlock();
        foreach (Renderer target in renderers)
        {
            if (target == null || target.sharedMaterial == null) continue;

            Material material = target.sharedMaterial;
            Vector2 tiling = material.GetTextureScale(_mainTexId);
            Vector2 offset = material.GetTextureOffset(_mainTexId);
            target.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetTexture(_mainTexId, _symbols[number - 1]);
            _propertyBlock.SetVector(_mainTexStId, new Vector4(tiling.x * region.x, tiling.y * region.y, offset.x + tiling.x * region.z, offset.y + tiling.y * region.w));
            _propertyBlock.SetFloat(_alphaId, material.GetFloat(_alphaId) * alpha);
            target.SetPropertyBlock(_propertyBlock);
        }
    }
}
