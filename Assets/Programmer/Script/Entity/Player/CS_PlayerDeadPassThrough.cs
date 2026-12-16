using UnityEngine;

/*
 * 死亡している間、プレイヤーの体を、ほかのキャラクター(悪人・警察・プレイヤー)とぶつからないようにするクラス
 * 死亡中に押されて、壁や物の間に挟まって動けなくなる(スタックする)のを防ぐ
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・死亡中(CS_PlayerHealth.isDead)の間だけ、体の当たり判定(Collider.excludeLayers)に_passThroughLayersを足し、その層の物とぶつからないようにする
 *   復活したら元に戻す
 * ・当たり判定そのものは消さない(地面とはぶつかったまま)。空中で死んだ時に地面をすり抜けて落ちないように、
 *   ぶつからないのは_passThroughLayers(既定はキャラクターの層 Entity)だけにする
 * ・RigidbodyではなくColliderの除外を使う(奇襲の飛び込み中はCS_PlayerAmbushがRigidbody.excludeLayersを変えて戻すため、取り合わないように)
 * ・死亡の状態は全員に同期されるので、各クライアントで毎フレーム見て切り替える(通信はしない)
 */
// ========================================

[RequireComponent(typeof(CS_PlayerHealth))]
public class CS_PlayerDeadPassThrough : MonoBehaviour
{
    [SerializeField] private LayerMask _passThroughLayers = 1 << 31;   // 死亡中にぶつからない層(既定はキャラクターの層 Entity)

    private CS_PlayerHealth _health;
    private Collider _body;
    private LayerMask _defaultExcludeLayers;   // 死亡する前のCollider.excludeLayers(復活した時に戻す)
    private bool _isPassingThrough;            // 今、ぶつからないようにしているか

    private void Awake()
    {
        _health = GetComponent<CS_PlayerHealth>();
        _body = GetComponent<Collider>();
    }

    private void OnDisable()
    {
        SetPassThrough(false);
    }

    private void FixedUpdate()
    {
        SetPassThrough(_health.isDead);
    }

    // 死亡中だけ、_passThroughLayersの物とぶつからないようにする
    private void SetPassThrough(bool isPassingThrough)
    {
        if (_body == null || isPassingThrough == _isPassingThrough) return;

        _isPassingThrough = isPassingThrough;
        if (isPassingThrough)
        {
            _defaultExcludeLayers = _body.excludeLayers;
            _body.excludeLayers = _defaultExcludeLayers | _passThroughLayers;
        }
        else
        {
            _body.excludeLayers = _defaultExcludeLayers;
        }
    }
}
