/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-29 | 初回作成
 * ================================================ */

using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 警察の見回し(首振り)を管理するクラス。頭の向きに合わせて、視界(見つかる範囲)も動かす
/// ・探索中・待機中に立ち止まると、左を見て止まり、右を見て止まる
/// ・決めた角度を、視界の判定(CS_PoliceVision)・地面の光(CS_PoliceVisionLight)・モデルの頭の3つに使うので、見た目と判定がずれない
///   (アニメーションの頭の向きを読んで判定すると、画面外の警察はアニメーションが更新されず、判定がずれるため、角度はここで決める)
/// ・歩き出したら正面へ戻る。標的を見つけた時は、体が標的へ向く速さで頭を戻す(戻る間も、標的を視界に入れ続ける)
/// 角度はサーバー(またはオフライン)が決め、NetworkVariableで全員へ同期する
/// </summary>
[RequireComponent(typeof(CS_PoliceBrain), typeof(CS_PoliceVision), typeof(NavMeshAgent))]
public class CS_PoliceLookAround : NetworkBehaviour
{
    // 参加している側で、同期された角度へ近づける強さ
    private const float _followSharpness = 20.0f;

    // これより小さい角度は、正面とみなす(度)
    private const float _minYaw = 0.01f;

    // 見回している角度(度。体の正面が0、右が正)。書き込みはサーバーのみ
    private readonly NetworkVariable<float> _syncedYaw = new NetworkVariable<float>();

    private CS_PoliceBrain _brain = null;
    private CS_PoliceVision _vision = null;
    private NavMeshAgent _agent = null;

    private float _yaw = 0.0f;

    // 立ち止まって見回せる状態が続いている時間
    private float _standingTime = 0.0f;

    // アニメーションが決めた頭の向きと、見回しの角度を足して書き込んだ向き
    private Quaternion _animatedHeadRotation = Quaternion.identity;
    private Quaternion _writtenHeadRotation = Quaternion.identity;
    private bool _hasWrittenHead = false;

    [SerializeField]
    [Tooltip("モデルの頭")]
    private Transform _head = null;

    [Header("＝＝＝ 見回し ＝＝＝")]
    [SerializeField, Range(0f, 90f)]
    [Tooltip("左右を見る角度(度)。視界もこの角度だけ動く")]
    private float _angle = 45.0f;

    [SerializeField, Min(0.5f)]
    [Tooltip("左右を1回ずつ見るのにかける時間(秒)。探索の時間(CS_PoliceBrain)より長いと、途中で歩き出す")]
    private float _cycleDuration = 2.8f;

    [SerializeField]
    [Tooltip("1周の中の向き(横: 時間の割合 / 縦: -1で左いっぱい、1で右いっぱい)")]
    private AnimationCurve _cycle = CreateDefaultCycle();

    [SerializeField, Min(0f)]
    [Tooltip("立ち止まってから、見回し始めるまでの時間(秒)")]
    private float _startDelay = 0.2f;

    [SerializeField, Min(0f)]
    [Tooltip("この速さ(m/秒)より遅ければ、立ち止まっているとみなす")]
    private float _standingSpeed = 0.4f;

    [SerializeField, Min(1f)]
    [Tooltip("見回しをやめた時に、正面へ戻る速さ(度/秒)。標的を見つけた時は、体の向きを変える速さで戻る")]
    private float _returnSpeed = 180.0f;

    private void Awake()
    {
        _brain = GetComponent<CS_PoliceBrain>();
        _vision = GetComponent<CS_PoliceVision>();
        _agent = GetComponent<NavMeshAgent>();
    }

    private void Update()
    {
        if (CS_PoliceSquad.IsNetworkClientOnly())
        {
            _yaw = Mathf.Lerp(_yaw, _syncedYaw.Value, 1.0f - Mathf.Exp(-_followSharpness * Time.deltaTime));
        }
        else
        {
            UpdateYaw();

            // 同じ値を入れても同期されないので、毎回入れてよい
            if (IsSpawned && IsServer) _syncedYaw.Value = _yaw;
        }

        _vision.SetLookYaw(_yaw);
    }

    // アニメーションで頭が動いた後に、見回しの角度を足す
    private void LateUpdate()
    {
        if (_head == null) return;

        // アニメーションが更新されなかったフレームは、前に足した角度の上に重ねないよう、元の向きに戻してから足す
        if (_hasWrittenHead && _head.localRotation.Equals(_writtenHeadRotation)) _head.localRotation = _animatedHeadRotation;
        _hasWrittenHead = false;

        if (Mathf.Abs(_yaw) < _minYaw) return;

        _animatedHeadRotation = _head.localRotation;
        _head.rotation = Quaternion.AngleAxis(_yaw, Vector3.up) * _head.rotation;
        _writtenHeadRotation = _head.localRotation;
        _hasWrittenHead = true;
    }

    // 今の警察の状態から、見回しの角度を進める(サーバー、またはオフライン)
    private void UpdateYaw()
    {
        _standingTime = CanLookAround() ? _standingTime + Time.deltaTime : 0.0f;

        float elapsed = _standingTime - _startDelay;
        if (elapsed > 0.0f)
        {
            float target = _cycle.Evaluate(Mathf.Repeat(elapsed / _cycleDuration, 1.0f)) * _angle;
            _yaw = Mathf.MoveTowards(_yaw, target, _returnSpeed * Time.deltaTime);
            return;
        }

        float speed = _brain.state == CSE_PoliceMoveState.Chase ? _agent.angularSpeed : _returnSpeed;
        _yaw = Mathf.MoveTowards(_yaw, 0.0f, speed * Time.deltaTime);
    }

    // 立ち止まって、周りを探せる状態か
    private bool CanLookAround()
    {
        if (!_brain.isActing || _brain.isStunned) return false;
        if (_brain.state != CSE_PoliceMoveState.Search && _brain.state != CSE_PoliceMoveState.Wait) return false;

        return _agent.velocity.sqrMagnitude < _standingSpeed * _standingSpeed;
    }

    // 向きの初期値(左を見て止まり、右を見て止まって、正面へ戻る)
    private static AnimationCurve CreateDefaultCycle()
    {
        return new AnimationCurve(
            new Keyframe(0.0f, 0.0f), new Keyframe(0.2f, -1.0f), new Keyframe(0.42f, -1.0f),
            new Keyframe(0.62f, 1.0f), new Keyframe(0.84f, 1.0f), new Keyframe(1.0f, 0.0f));
    }
}
