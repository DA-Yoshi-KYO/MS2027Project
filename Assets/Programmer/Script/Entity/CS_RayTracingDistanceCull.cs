using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

/*
 * カメラから遠いキャラのスキンメッシュを、レイトレ(反射・GI)の対象から外して軽くするクラス
 * キャラのプレハブのルートに付ける(悪人・警察・ドローンなど)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・スキンメッシュはレイトレの対象に入っていると、毎フレーム形を作り直すので重い
 *   (キャラが多い時は、これだけで1フレーム数十msかかる)
 * ・遠いキャラは反射にほとんど映らないので、外しても見た目はほぼ変わらない
 * ・起動時に子のスキンメッシュを1回だけ集め、_checkInterval秒ごとにカメラとの距離を見る
 *   _radius以内ならプレハブに設定されていたモードに戻し、外ならOffにする(境目をまたいだ時だけ切り替える)
 * ・キャラごとに最初の待ち時間をずらして、同じフレームに処理が集中しないようにする
 * ・無効になる時は、元のモードに戻しておく
 * ・見た目の処理なので通信はしない(それぞれの画面のカメラで決める)
 */
// ========================================

public class CS_RayTracingDistanceCull : MonoBehaviour
{
    [Header("レイトレに入れる距離(m)")]
    [SerializeField][Min(0f)] private float _radius = 15f;              // カメラからこの距離以内のキャラだけ、レイトレに入れる

    [Header("距離を見る間隔(秒)")]
    [SerializeField][Min(0.05f)] private float _checkInterval = 0.5f;   // 何秒ごとに距離を見るか

    private readonly List<SkinnedMeshRenderer> _renderers = new List<SkinnedMeshRenderer>();
    private readonly List<RayTracingMode> _originalModes = new List<RayTracingMode>();
    private Camera _camera;
    private float _timer;
    private bool _isInside = true;  // 今、レイトレに入れているか(最初はプレハブの設定のまま)

    private void Awake()
    {
        // 子のスキンメッシュと、プレハブに設定されていたモードを1回だけ集める
        GetComponentsInChildren(true, _renderers);
        foreach (SkinnedMeshRenderer meshRenderer in _renderers) _originalModes.Add(meshRenderer.rayTracingMode);
    }

    private void OnEnable()
    {
        // 最初の待ち時間をずらす(同じフレームに出てきたキャラが、同時に距離を見ないように)
        _timer = Random.Range(0f, _checkInterval);
    }

    private void OnDisable()
    {
        SetInside(true);
    }

    private void Update()
    {
        _timer -= Time.unscaledDeltaTime;
        if (_timer > 0f) return;

        _timer += _checkInterval;
        if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
        if (_camera == null) return;

        float sqrDistance = (transform.position - _camera.transform.position).sqrMagnitude;
        SetInside(sqrDistance <= _radius * _radius);
    }

    /// <summary>
    /// レイトレに入れるか外すかを切り替えるメソッド(今と同じなら何もしない)
    /// </summary>
    private void SetInside(bool inside)
    {
        if (_isInside == inside) return;

        _isInside = inside;
        for (int i = 0; i < _renderers.Count; i++)
        {
            if (_renderers[i] == null) continue;

            _renderers[i].rayTracingMode = inside ? _originalModes[i] : RayTracingMode.Off;
        }
    }
}
