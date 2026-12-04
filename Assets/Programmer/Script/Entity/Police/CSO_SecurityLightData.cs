/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-10-22 | 初回作成
 * 2026-12-04 | 照らしたプレイヤーを追いかける設定を追加した
 * 2026-12-04 | ライトの大きさに応じた、追跡の速さとモデルの大きさの設定を追加した
 * 2026-12-04 | 大きいライトほど、モデルが高く飛ぶようにした
 * ================================================ */

using UnityEngine;

/// <summary>
/// ストリートライトのデータ(データ表「防犯装置データ」)を管理するScriptableObject
/// ライトの大きさ・照らす高さは、置く場所ごとに変えられるよう、CS_SecurityLightのインスペクタで設定する
/// </summary>
[CreateAssetMenu(menuName = "Police/Security Light Data")]
public class CSO_SecurityLightData : ScriptableObject
{
    [SerializeField, Min(0f)]
    [Tooltip("移動速度(プレイヤーの通常移動速度に対する倍率)")]
    private float _speedMultiplier = 0.3f;
    public float speedMultiplier => _speedMultiplier;

    [SerializeField, Min(0.1f)]
    [Tooltip("プレイヤーが照らされてから、赤と青で点滅する時間(秒)。同じプレイヤーは、この間は照らされ直さない")]
    private float _flashDuration = 2.0f;
    public float flashDuration => _flashDuration;

    [Header("＝＝＝ 追跡 ＝＝＝")]
    [SerializeField, Min(0f)]
    [Tooltip("照らしたプレイヤーを追いかける速さ(そのプレイヤーのダッシュ速度に対する倍率)。小さいライトの速さになる")]
    private float _chaseSpeedMultiplier = 1.0f;

    [SerializeField, Min(0f)]
    [Tooltip("この直径(m)以下のライトは、上の倍率のまま追いかける")]
    private float _smallDiameter = 10.0f;

    [SerializeField, Min(0f)]
    [Tooltip("この直径(m)以上のライトは、一番遅くなる。上の直径との間は、大きいほど遅くなる")]
    private float _largeDiameter = 20.0f;

    [SerializeField, Min(0f)]
    [Tooltip("一番大きいライトの追いかける速さ(小さいライトの速さに対する割合)")]
    private float _largeSpeedRate = 0.6667f;

    [SerializeField, Min(0f)]
    [Tooltip("プレイヤーがメインストリートから外れてから、追跡をやめるまでの時間(秒)")]
    private float _loseDelay = 0.5f;
    public float loseDelay => _loseDelay;

    [SerializeField, Min(0f)]
    [Tooltip("追跡をやめた後、そのプレイヤーを照らさない時間(秒。裏路地へ逃げ込んだ直後に、また見つけないようにする)")]
    private float _ignoreDurationAfterLost = 3.0f;
    public float ignoreDurationAfterLost => _ignoreDurationAfterLost;

    [SerializeField]
    [Tooltip("メインストリートとみなす床の名前(オブジェクト名の先頭が一致すればよい)。ライトを置いた場所の床も、メインストリートとみなす")]
    private string[] _mainStreetNames = { "BG_Road", "BG_Sidewalk", "Highway_Roaf", "Road" };
    public string[] mainStreetNames => _mainStreetNames;

    [Header("＝＝＝ モデル ＝＝＝")]
    [SerializeField, Min(0.1f)]
    [Tooltip("モデルが元の大きさ(直径約68cm)になる、ライトの直径(m)。モデルは、ライトの直径に比例して大きくなる")]
    private float _modelBaseDiameter = 5.0f;
    public float modelBaseDiameter => _modelBaseDiameter;

    [SerializeField, Min(0f)]
    [Tooltip("モデルの下の端の、ライトの位置からの高さ(m)。小さいライトの高さになる")]
    private float _modelBottomHeight = 3.7f;

    [SerializeField, Min(0f)]
    [Tooltip("この直径(m)より大きいライトは、モデルが高く飛ぶ")]
    private float _modelRaiseStartDiameter = 10.0f;

    [SerializeField, Min(0f)]
    [Tooltip("直径が上の値より1m大きいごとに、モデルを高くする量(m)")]
    private float _modelRaisePerMeter = 0.3f;

    /// <summary>
    /// ライトの直径に応じた、モデルの下の端の高さ(ライトの位置から。m)を求めるメソッド
    /// </summary>
    /// <param name="diameter">ライトの直径(m)</param>
    public float GetModelBottomHeight(float diameter)
    {
        return _modelBottomHeight + Mathf.Max(0.0f, diameter - _modelRaiseStartDiameter) * _modelRaisePerMeter;
    }

    /// <summary>
    /// ライトの直径に応じた、追いかける速さの倍率(プレイヤーのダッシュ速度に対する)を求めるメソッド
    /// </summary>
    /// <param name="diameter">ライトの直径(m)</param>
    public float GetChaseSpeedMultiplier(float diameter)
    {
        float t = Mathf.InverseLerp(_smallDiameter, _largeDiameter, diameter);
        return _chaseSpeedMultiplier * Mathf.Lerp(1.0f, _largeSpeedRate, t);
    }
}
