/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

/* ================================================
 * 
 * ================================================
 * 制作者：元浪梨緒
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * 2026-12-04 | 移動を LateUpdate に変更、Animator 制御を削除、診断を追加
 * 2026-12-13 | 秋野翔太: 走りのアニメーションの速さを、読み込みの進み具合(進む速さ)に合わせる
 *              ・読み込みが止まっている間も、ゆっくり走り続ける(止めない)
 *              ・時間の倍率(timeScale)に関係なく再生する
 * ================================================ */

using UnityEngine;

/// <summary>
/// ローディング画面の、走る(歩く)3Dモデルの動きを担当するView
/// ・ゲージの進み具合(0〜1)に合わせて、モデルを「スタート位置 → ゴール位置」へ動かす
/// ・位置と向きは LateUpdate で反映する(Animator に上書きされないように)
/// ・アニメーションは、モデル側の Animator で再生する
///     再生の速さだけを、モデルが進む速さ(= 読み込みの進み具合の変わり方)に合わせて変える
///     読み込みが進まない間も、_minAnimSpeed の速さで走り続ける
/// ・「いつ進めるか」は判断しない(Presenter の仕事)
/// ・Presenter の _runnerView に割り当てる
/// </summary>
public sealed class CS_UILoadingRunnerView :
    CS_BaseView<CS_UILoadingPresenter>
{
    // =========================================================
    // Inspector
    // =========================================================

    [Header("動かすモデル")]
    [Tooltip("シーン上のモデルの Transform。空なら、この部品が付いているオブジェクトを動かす")]
    [SerializeField]
    private Transform _runner;

    [Header("移動の始点と終点(モデルの子にしない)")]
    [Tooltip("進み具合 0 の位置(画面の左)")]
    [SerializeField]
    private Transform _startPoint;

    [Tooltip("進み具合 1 の位置(画面の右)")]
    [SerializeField]
    private Transform _endPoint;

    [Header("向き")]
    [Tooltip("ON: 進む向き(始点 → 終点)にモデルを向ける")]
    [SerializeField]
    private bool _faceMovingDirection = true;

    [Tooltip("向きの補正(度)。モデルが横を向く時は 90 か -90")]
    [SerializeField]
    private float _facingYawOffset;

    [Header("走りのアニメーション")]
    [Tooltip("走りを再生する Animator。空なら、モデルの子から探す")]
    [SerializeField]
    private Animator _animator;

    [Tooltip("この速さ(1秒に進む割合)で進んでいる時に、アニメーションを等倍で再生する")]
    [Min(0.01f)]
    [SerializeField]
    private float _progressPerSecondAtNormalSpeed = 0.4f;

    [Tooltip("アニメーションの一番遅い速さ。読み込みが進まない間も、この速さで走り続ける")]
    [Min(0f)]
    [SerializeField]
    private float _minAnimSpeed = 0.7f;

    [Tooltip("アニメーションの一番速い速さ")]
    [Min(0.1f)]
    [SerializeField]
    private float _maxAnimSpeed = 1.8f;

    [Tooltip("速さの変わりやすさ。大きいほど、すぐに変わる")]
    [Min(0.1f)]
    [SerializeField]
    private float _animSpeedResponse = 6f;

    [Header("エディタでの確認用")]
    [Tooltip("「⋮」の「プレビューを反映」で、この進み具合の位置にモデルを置く")]
    [Range(0f, 1f)]
    [SerializeField]
    private float _previewProgress = 0.5f;

    // =========================================================
    // 内部フィールド
    // =========================================================

    // 再生開始時の始点と終点(後から親子関係などで動いても影響を受けないように保存する)
    private Vector3 _startPosition;
    private Vector3 _endPosition;

    private float _progress;
    private bool _isReady;
    private bool _hasReceivedProgress;
    private int _waitFrames;

    // 前のフレームの進み具合と、今のアニメーションの速さ
    private float _lastProgress;
    private float _animSpeed = 1f;

    // =========================================================
    // 初期化
    // =========================================================

    private void Awake()
    {
        if (_runner == null)
        {
            _runner = transform;
        }

        if (_startPoint == null ||
            _endPoint == null)
        {
            Debug.LogError(
                $"{nameof(CS_UILoadingRunnerView)}: " +
                "Start Point と End Point を設定してください。モデルは動きません。",
                this
            );
            return;
        }

        if (!_runner.gameObject.scene.IsValid())
        {
            Debug.LogError(
                $"{nameof(CS_UILoadingRunnerView)}: " +
                "Runner にプレハブ(アセット)が設定されています。Hierarchy 上のモデルを設定してください。",
                this
            );
            return;
        }

        if (_startPoint.IsChildOf(_runner) ||
            _endPoint.IsChildOf(_runner))
        {
            Debug.LogWarning(
                $"{nameof(CS_UILoadingRunnerView)}: " +
                "Start Point / End Point がモデルの子になっています。モデルの外に出してください。",
                this
            );
        }

        _startPosition = _startPoint.position;
        _endPosition = _endPoint.position;

        if ((_endPosition - _startPosition).sqrMagnitude < 0.0001f)
        {
            Debug.LogWarning(
                $"{nameof(CS_UILoadingRunnerView)}: " +
                "Start Point と End Point が同じ位置です。モデルは動きません。",
                this
            );
        }

        _isReady = true;

        SetUpAnimator();

        Apply(_startPosition, _endPosition, 0f);
    }

    // 読み込み中も走り続けるように、Animator の設定を整える
    private void SetUpAnimator()
    {
        if (_animator == null)
        {
            _animator = _runner.GetComponentInChildren<Animator>();
        }

        if (_animator == null)
        {
            return;
        }

        // 時間の倍率に関係なく再生する
        _animator.updateMode = AnimatorUpdateMode.UnscaledTime;

        // 画面の外に出ても、止めない
        _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // 位置はこの部品が決めるので、アニメーションでは動かさない
        _animator.applyRootMotion = false;

        _animSpeed = _minAnimSpeed;
        _animator.speed = _animSpeed;
    }

    // =========================================================
    // CS_BaseView
    // =========================================================

    public override void SetPresenter(
        CS_UILoadingPresenter presenter)
    {
        base.SetPresenter(presenter);
    }

    // =========================================================
    // 描画
    // =========================================================

    /// <summary>ゲージの進み具合(0〜1)を受け取る。位置への反映は LateUpdate で行う</summary>
    public void SetProgress(float progress)
    {
        _progress = Mathf.Clamp01(progress);
        _hasReceivedProgress = true;
    }

    private void LateUpdate()
    {
        if (!_isReady)
        {
            return;
        }

        // 値が一度も届かない場合は、設定漏れを知らせる(1回だけ)
        if (!_hasReceivedProgress &&
            _waitFrames <= 10)
        {
            if (_waitFrames == 10)
            {
                Debug.LogWarning(
                    $"{nameof(CS_UILoadingRunnerView)}: " +
                    "進み具合が届いていません。Presenter の Runner View と、Controller の Presenter を確認してください。",
                    this
                );
            }

            _waitFrames++;
        }

        // Animator の更新後に、毎フレーム上書きする
        Apply(_startPosition, _endPosition, _progress);

        UpdateAnimSpeed();
    }

    // モデルが進む速さに合わせて、走りのアニメーションの速さを変える
    private void UpdateAnimSpeed()
    {
        float deltaTime = Time.unscaledDeltaTime;
        float moved = Mathf.Max(0f, _progress - _lastProgress);
        _lastProgress = _progress;

        if (_animator == null || deltaTime <= 0f)
        {
            return;
        }

        float progressPerSecond = moved / deltaTime;
        float targetSpeed = Mathf.Clamp(
            progressPerSecond / _progressPerSecondAtNormalSpeed,
            _minAnimSpeed,
            Mathf.Max(_minAnimSpeed, _maxAnimSpeed)
        );

        // 急に変わらないように、なめらかに近づける(止まった後の長いフレームでも跳ばないように、上限をつける)
        float rate = 1f - Mathf.Exp(-_animSpeedResponse * Mathf.Min(deltaTime, 0.1f));
        _animSpeed = Mathf.Lerp(_animSpeed, targetSpeed, rate);
        _animator.speed = _animSpeed;
    }

    private void Apply(Vector3 start, Vector3 end, float rate)
    {
        Transform runner = _runner != null ? _runner : transform;

        runner.position = Vector3.Lerp(start, end, rate);

        Vector3 direction = end - start;

        if (_faceMovingDirection &&
            direction.sqrMagnitude >= 0.0001f)
        {
            runner.rotation =
                Quaternion.LookRotation(direction.normalized, Vector3.up) *
                Quaternion.Euler(0f, _facingYawOffset, 0f);
        }
    }

    // =========================================================
    // エディタでの確認
    // =========================================================

#if UNITY_EDITOR
    [ContextMenu("プレビューを反映")]
    private void ApplyPreview()
    {
        if (_startPoint == null ||
            _endPoint == null)
        {
            return;
        }

        Transform runner = _runner != null ? _runner : transform;

        UnityEditor.Undo.RecordObject(runner, "Preview Loading Runner");
        Apply(_startPoint.position, _endPoint.position, _previewProgress);
        UnityEditor.EditorUtility.SetDirty(runner);
    }

    private void OnDrawGizmos()
    {
        if (_startPoint == null ||
            _endPoint == null)
        {
            return;
        }

        Gizmos.color = Color.yellow;
        Gizmos.DrawLine(_startPoint.position, _endPoint.position);
        Gizmos.DrawWireSphere(_startPoint.position, 0.15f);

        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(_endPoint.position, 0.15f);
    }
#endif
}