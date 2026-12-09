using Unity.Netcode;
using UnityEngine;

/*
 * 悪人がいる所の赤い光。スポーン位置に赤いライトを1つ置く
 * スポーン位置(CS_VillainSpawnPoint)に付け、そこに悪人グループがいる間だけ光る
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・スポーン位置の地面から _lightHeight の高さに、VillainSpawnLight(Point)を1つ置く
 *   → 色・明るさ・届く距離は、プレハブのLightで変える(全部のスポーン位置に反映される)
 * ・ライトは初めて光る時に作り、消す時は明るさを0にして切る(作り直さない)
 * ・グループの有無はサーバーにしか無いので、サーバー(CS_VillainSpawner)がSetActiveでNetworkVariableに書き込み、
 *   全クライアントが光らせる・消す(CS_VillainAreaSmokeと同じ流れ)
 */
// ========================================

public class CS_VillainAlleyLight : NetworkBehaviour
{
    [SerializeField]
    [Tooltip("スポーン位置に置くライトのプレハブ")]
    private Light _lightPrefab;

    [SerializeField, Min(0f)]
    [Tooltip("ライトを置く高さ(地面から。m)")]
    private float _lightHeight = 2.5f;

    [SerializeField, Min(0.01f)]
    [Tooltip("光がつく・消えるのにかける時間(秒)")]
    private float _fadeTime = 1.5f;

    // 書き込みはサーバーのみ(NetworkVariableのデフォルト)
    private readonly NetworkVariable<bool> _isActive = new NetworkVariable<bool>();

    private Light _light;
    private float _intensity;   // ライトの元の明るさ
    private float _level;       // 今の明るさの割合(0〜1)

    public override void OnNetworkSpawn()
    {
        _isActive.OnValueChanged += HandleActiveChanged;

        // 途中参加したクライアントも、今の状態で表示する
        Apply();
    }

    public override void OnNetworkDespawn()
    {
        _isActive.OnValueChanged -= HandleActiveChanged;
    }

    private void Update()
    {
        if (_light == null) return;

        float target = _isActive.Value ? 1f : 0f;
        if (Mathf.Approximately(_level, target)) return;

        _level = Mathf.MoveTowards(_level, target, Time.deltaTime / _fadeTime);
        ApplyLevel();
    }

    // 光らせる・消す(サーバー、またはオフライン)
    public void SetActive(bool isActive)
    {
        if (IsSpawned && !IsServer) return;

        _isActive.Value = isActive;

        // オフラインではOnValueChangedが呼ばれないので、ここで直接反映する
        if (!IsSpawned) Apply();
    }

    private void HandleActiveChanged(bool previous, bool current) => Apply();

    // 初めて光る時に、ライトを作る(明るさはUpdateで変える)
    private void Apply()
    {
        if (!_isActive.Value || _light != null || _lightPrefab == null) return;

        _light = Instantiate(_lightPrefab, GetGroundPosition() + Vector3.up * _lightHeight, Quaternion.identity, transform);
        _intensity = _light.intensity;
        ApplyLevel();
    }

    private void ApplyLevel()
    {
        _light.intensity = _intensity * _level;
        _light.enabled = _level > 0f;
    }

    // 悪人のいる地面。スポーン位置は地面から浮いていることがあるので、実行役の高さに合わせる
    private Vector3 GetGroundPosition()
    {
        Vector3 position = transform.position;
        if (TryGetComponent(out CS_VillainPatrolRoute route) && route.hasPattern && route.pattern.executors.Count > 0)
        {
            position.y = route.GetExecutorPosition(0).y;
        }
        return CS_VillainPatrolRoute.SnapToNavMesh(position);
    }
}
