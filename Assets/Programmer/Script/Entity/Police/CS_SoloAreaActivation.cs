/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-11 | 初回作成
 * ================================================ */

/// <summary>
/// ソロで、置いた場所が今のエリアでない防犯装置(防犯カメラ・ストリートライト)を、ゲームオブジェクトごと消すクラス(警察のグループ・巡回ドローンと同じ考え方)
/// エリアが変わるたびに、出す・消すを切り替える。消えている間は、見つける判定・動き・光の表示も止まる
/// ソロでない(エリアの進行が無い)時は、常に出す
/// </summary>
public sealed class CS_SoloAreaActivation
{
    private readonly UnityEngine.GameObject _target;
    private readonly UnityEngine.Vector3 _position;

    /// <summary>
    /// エリアの切り替わりを受け取り始め、今のエリアに合わせて出す・消すメソッド(装置のStartで作る)
    /// </summary>
    /// <param name="target">出す・消すゲームオブジェクト</param>
    /// <param name="position">エリアを決める位置(動く装置は、置いた場所)</param>
    public CS_SoloAreaActivation(UnityEngine.GameObject target, UnityEngine.Vector3 position)
    {
        _target = target;
        _position = position;
        if (CS_SoloAreaProgression.instance != null) CS_SoloAreaProgression.instance.onAreaChanged += HandleAreaChanged;
        Apply();
    }

    /// <summary>
    /// エリアの切り替わりを受け取るのをやめるメソッド(装置のOnDestroyで呼ぶ)
    /// </summary>
    public void Release()
    {
        if (CS_SoloAreaProgression.instance != null) CS_SoloAreaProgression.instance.onAreaChanged -= HandleAreaChanged;
    }

    private void HandleAreaChanged(CS_CrimeArea area)
    {
        Apply();
    }

    private void Apply()
    {
        if (_target == null) return;

        bool isActive = CS_SoloAreaProgression.IsActiveAt(_position);
        if (_target.activeSelf != isActive) _target.SetActive(isActive);
    }
}
