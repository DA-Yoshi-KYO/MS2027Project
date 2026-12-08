using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 画面演出トラック(CS_CinematicEffectTrack)の効果を、ムービーのカメラに実際にかけるクラス
 * トラックが流れる時に、割り当て先のカメラへ自動で付く(手で付けなくてよい)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・揺れ・寄りは、Timelineがカメラを動かした後(LateUpdate)に、その位置・向き・画角へ上乗せする
 *   前のフレームに上乗せした値のままなら(Timelineが動かしていないカメラなら)、上乗せ前の値に戻してからかけ直す(ずれがたまらないように)
 * ・画面効果は、Profileごとに全体にかかるVolumeを子に作り、重みで出し入れする(使い終わったら重み0)
 *   Volumeはムービーのカメラの子なので、ムービーを消すと一緒に消える
 * ・Timelineの画面でプレビューした時も効く。その時に作った物(これ自身・Volume)はシーンに保存しない(HideFlags.DontSave)。プレビューをやめると効果を外す
 */
// ========================================

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public class CS_CinematicCameraEffect : MonoBehaviour
{
    private const float _volumePriority = 100f;     // ほかのVolumeより優先する

    private Camera _camera;
    private readonly Dictionary<VolumeProfile, Volume> _volumes = new Dictionary<VolumeProfile, Volume>();

    // 揺れ・寄り(Timelineから毎回もらう)
    private float _shakePosition;
    private float _shakeRotation;
    private float _shakeFrequency;
    private float _zoom = 1f;
    private float _noiseSeed;

    // 上乗せ前の値と、上乗せした値(上乗せした値のままなら、上乗せ前の値に戻してからかけ直す)
    private bool _isApplied;
    private Vector3 _basePosition;
    private Quaternion _baseRotation;
    private float _baseFieldOfView;
    private Vector3 _appliedPosition;
    private Quaternion _appliedRotation;
    private float _appliedFieldOfView;

    private bool hasCameraEffect => _shakePosition > 0f || _shakeRotation > 0f || !Mathf.Approximately(_zoom, 1f);

    // カメラに付いている物を返す。無ければ付ける
    public static CS_CinematicCameraEffect GetOrAdd(Camera targetCamera)
    {
        CS_CinematicCameraEffect effect = targetCamera.GetComponent<CS_CinematicCameraEffect>();
        if (effect != null) return effect;

        effect = targetCamera.gameObject.AddComponent<CS_CinematicCameraEffect>();
        if (!Application.isPlaying) effect.hideFlags = HideFlags.DontSave;
        return effect;
    }

    private void Awake()
    {
        _camera = GetComponent<Camera>();
        _noiseSeed = Random.Range(0f, 100f);
    }

    private void OnDisable()
    {
        Restore();
    }

    private void OnDestroy()
    {
        foreach (Volume volume in _volumes.Values)
        {
            if (volume != null) DestroyObject(volume.gameObject);
        }
        _volumes.Clear();
    }

    // 今の時間にかける効果を受け取る(Timelineが評価するたびに呼ばれる)
    public void SetState(CS_CinematicEffectState state)
    {
        _shakePosition = state.shakePosition;
        _shakeRotation = state.shakeRotation;
        _shakeFrequency = state.shakeFrequency;
        _zoom = state.zoom;

        foreach (KeyValuePair<VolumeProfile, Volume> pair in _volumes)
        {
            if (pair.Value != null && !state.volumeWeights.ContainsKey(pair.Key)) pair.Value.weight = 0f;
        }
        foreach (KeyValuePair<VolumeProfile, float> pair in state.volumeWeights)
        {
            GetVolume(pair.Key).weight = pair.Value;
        }

        // プレビューではLateUpdateが毎フレーム呼ばれないことがあるので、ここでもかける
        if (!Application.isPlaying) Apply();
    }

    // 効果を全部外す(ムービーが終わった・プレビューをやめた時)
    public void ClearState()
    {
        _shakePosition = 0f;
        _shakeRotation = 0f;
        _zoom = 1f;
        foreach (Volume volume in _volumes.Values)
        {
            if (volume != null) volume.weight = 0f;
        }
        Restore();
    }

    private void LateUpdate()
    {
        Apply();
    }

    // 揺れ・寄りを、今のカメラの位置・向き・画角へ上乗せする
    private void Apply()
    {
        if (_camera == null) _camera = GetComponent<Camera>();
        Transform target = transform;

        // Timelineが動かした後なら、それを上乗せ前の値にする
        if (!_isApplied || target.localPosition != _appliedPosition) _basePosition = target.localPosition;
        if (!_isApplied || target.localRotation != _appliedRotation) _baseRotation = target.localRotation;
        if (!_isApplied || !Mathf.Approximately(_camera.fieldOfView, _appliedFieldOfView)) _baseFieldOfView = _camera.fieldOfView;

        if (!hasCameraEffect)
        {
            Restore();
            return;
        }

        float time = Time.realtimeSinceStartup * _shakeFrequency;
        Vector3 positionNoise = new Vector3(Noise(time, 0f), Noise(time, 10f), 0f) * _shakePosition;
        Vector3 rotationNoise = new Vector3(Noise(time, 20f), Noise(time, 30f), Noise(time, 40f) * 0.5f) * _shakeRotation;

        target.localPosition = _basePosition + _baseRotation * positionNoise;
        target.localRotation = _baseRotation * Quaternion.Euler(rotationNoise);
        _camera.fieldOfView = Mathf.Clamp(_baseFieldOfView * _zoom, 1f, 179f);

        _appliedPosition = target.localPosition;
        _appliedRotation = target.localRotation;
        _appliedFieldOfView = _camera.fieldOfView;
        _isApplied = true;
    }

    // 上乗せした分を外して、上乗せ前の値に戻す
    private void Restore()
    {
        if (!_isApplied) return;

        _isApplied = false;
        if (_camera == null) _camera = GetComponent<Camera>();
        Transform target = transform;
        if (target.localPosition == _appliedPosition) target.localPosition = _basePosition;
        if (target.localRotation == _appliedRotation) target.localRotation = _baseRotation;
        if (_camera != null && Mathf.Approximately(_camera.fieldOfView, _appliedFieldOfView)) _camera.fieldOfView = _baseFieldOfView;
    }

    // -1〜1のなめらかなノイズ
    private float Noise(float time, float offset)
    {
        return Mathf.PerlinNoise(time, _noiseSeed + offset) * 2f - 1f;
    }

    // Profileごとの全体にかかるVolume(無ければ子に作る)
    private Volume GetVolume(VolumeProfile profile)
    {
        if (_volumes.TryGetValue(profile, out Volume volume) && volume != null) return volume;

        GameObject child = new GameObject($"CinematicVolume_{profile.name}");
        if (!Application.isPlaying) child.hideFlags = HideFlags.DontSave;
        child.transform.SetParent(transform, false);

        volume = child.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = _volumePriority;
        volume.sharedProfile = profile;
        volume.weight = 0f;
        _volumes[profile] = volume;
        return volume;
    }

    private static void DestroyObject(Object target)
    {
        if (Application.isPlaying) Destroy(target);
        else DestroyImmediate(target);
    }
}
