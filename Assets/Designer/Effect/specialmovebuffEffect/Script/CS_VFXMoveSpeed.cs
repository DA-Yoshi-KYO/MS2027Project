using UnityEngine;
using UnityEngine.VFX;

/*
 * キャラクターの移動の速さを、VFX Graph の Exposed プロパティ(Float)に渡す
 * 動いている時だけ粒を早く消す(残像を短くする)ために使う
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・Visual Effect と同じオブジェクトに付ける
 * ・Target(空なら一番上の親)の1秒あたりの移動量を測り、Max Speed で割って 0〜1 にして渡す
 *   0 = 止まっている / 1 = Max Speed 以上で動いている
 * ・急に切り替わらないように、Smooth Time 秒かけてなめらかに変える
 * ・VFX Graph 側には、Property Name と同じ名前の Float を Blackboard に作り、Exposed にしておく
 *   (例: Lifetime を Lerp(止まっている時の寿命, 動いている時の寿命, MoveSpeed) にする)
 */
// ========================================

[RequireComponent(typeof(VisualEffect))]
public class CS_VFXMoveSpeed : MonoBehaviour
{
    [Header("対象")]
    [Tooltip("速さを測るキャラ。空なら一番上の親(キャラ本体)")]
    [SerializeField] private Transform _target;                         // 速さを測るキャラクター(空なら一番上の親)

    [Header("速さ")]
    [Tooltip("この速さ(1秒に何m)で走っている時を「全力=1」とする。歩きでも短くしたいなら小さく")]
    [SerializeField][Min(0.01f)] private float _maxSpeed = 4f;          // この速さ(m/秒)以上で 1 になる
    [Tooltip("止まる/走り出す時に値が切り替わるまでの時間(秒)。0だとパッと切り替わる")]
    [SerializeField][Min(0f)] private float _smoothTime = 0.15f;        // 値をなめらかに変える時間(秒)

    [Header("VFX")]
    [Tooltip("VFX Graph の Blackboard に作った Float の名前。完全に同じ名前にする")]
    [SerializeField] private string _propertyName = "MoveSpeed";        // VFX Graph の Exposed Float の名前

    private VisualEffect _vfx;
    private int _propertyId;
    private Vector3 _lastPosition;
    private float _value;
    private float _velocity;

    // 今渡している値(0〜1)
    public float value => _value;

    private void Awake()
    {
        _vfx = GetComponent<VisualEffect>();
        _propertyId = Shader.PropertyToID(_propertyName);
    }

    private void OnEnable()
    {
        _lastPosition = Target().position;
        _value = 0f;
        _velocity = 0f;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        Vector3 position = Target().position;
        float speed = (position - _lastPosition).magnitude / dt;
        _lastPosition = position;

        float target = Mathf.Clamp01(speed / _maxSpeed);
        _value = Mathf.SmoothDamp(_value, target, ref _velocity, _smoothTime);

        if (_vfx.HasFloat(_propertyId)) _vfx.SetFloat(_propertyId, _value);
    }

    private Transform Target()
    {
        return _target != null ? _target : transform.root;
    }
}
