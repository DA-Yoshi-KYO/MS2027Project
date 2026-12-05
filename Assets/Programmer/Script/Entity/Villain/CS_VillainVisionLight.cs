using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/*
 * 悪人の正面の視界(扇形)を、地面に当たる懐中電灯の光のように表示するクラス(悪人のプレハブに付ける。見た目だけ)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・警察の視界の表示(CS_PoliceVisionLight)の、地面の光だけを表示する時と同じ見た目にする(マテリアルも同じMT_PoliceVisionLight)
 *   左右の濃さは同じで、左右の端と先端だけがにじんで消える。壁に当たる所で光が止まる
 * ・視界の広さは CS_VillainCombat が決めて全員に同期している値(sightAngle / sightRange)を使う
 *   犯罪中・巡回中に見張っている間だけ表示する(臨戦態勢中・帰還中・止められている間・倒れた後は sightRange が0になり、表示しない)
 * ・向きは体の正面(見回している時は、体ごと向きが変わる)
 * ・自分(ローカルプレイヤー)から showDistance より遠い悪人は表示しない(遠い端ほど薄くする)
 * ・光のオブジェクトは悪人の子にしない(スキャンの強調表示など、悪人の見た目をまとめて扱う処理に、光を巻き込まないため)
 */
// ========================================

[RequireComponent(typeof(CS_VillainCombat))]
public class CS_VillainVisionLight : MonoBehaviour
{
    private const float _rebuildInterval = 0.1f;   // 光の形(壁に当たる距離)を調べ直す間隔(秒)。位置と向きは毎フレーム合わせる
    private const float _rebuildTurnAngle = 3f;    // 向きがこの角度(度)変わったら、間隔を待たずに作り直す(壁で止まる位置が遅れないように)
    private const float _degreesPerRay = 4f;       // 光を調べる向きの間隔(度)
    private const int _minSegments = 8;
    private const int _maxSegments = 70;
    private const int _lengthSteps = 10;           // 目から先端まで区切る数
    private const float _groundSearchDistance = 3f;   // 地面を探す距離(体の中心から下へ。m)
    private const float _groundOffset = 0.06f;     // 地面に重ならないよう浮かせる高さ(m)
    private const float _wallOffset = 0.05f;       // 壁にめり込まないよう手前にする距離(m)
    private const float _fadeStartRate = 0.75f;    // 距離で薄くし始める位置(表示する距離に対する割合)

    [SerializeField]
    [Tooltip("光のマテリアル(MT_PoliceVisionLight)。未設定なら表示しない")]
    private Material _material;

    [SerializeField, Min(1f)]
    [Tooltip("自分のプレイヤーからこの距離(m)以内の悪人の視界を表示する(端に近いほど薄くする)")]
    private float _showDistance = 40f;

    [SerializeField]
    private Color _color = new Color(0.75f, 0.3f, 1f);

    [SerializeField, Range(0f, 1f)]
    [Tooltip("地面の、光が当たっている所の濃さ")]
    private float _alpha = 0.45f;

    [SerializeField, Range(0.02f, 1f)]
    [Tooltip("左右の端のぼけ具合。端から、この割合の幅をかけて薄くする(大きいほど、ぼける)")]
    private float _edgeSoftness = 0.18f;

    [SerializeField, Range(0.02f, 1f)]
    [Tooltip("先端のぼけ具合。先端から、この割合の長さをかけて消す(大きいほど、ぼける)")]
    private float _tipSoftness = 0.12f;

    private CS_VillainCombat _combat;
    private GameObject _lightObject;
    private MeshRenderer _renderer;
    private Mesh _mesh;

    private readonly List<Vector3> _vertices = new List<Vector3>();
    private readonly List<Color> _colors = new List<Color>();
    private readonly List<Vector2> _softWeights = new List<Vector2>();   // 見る角度で薄くする強さ(地面の光なので0)
    private readonly List<int> _triangles = new List<int>();

    private float _rebuildTimer;
    private bool _isBuilt;
    private float _builtFade;
    private float _builtRange;
    private float _builtYaw;

    private void Awake()
    {
        _combat = GetComponent<CS_VillainCombat>();
    }

    private void LateUpdate()
    {
        float range = _combat.sightRange;
        float fade = GetDistanceFade();
        if (_material == null || range <= 0f || fade <= 0f)
        {
            SetVisible(false);
            return;
        }

        EnsureLightObject();
        SetVisible(true);

        Vector3 forward = new Vector3(transform.forward.x, 0f, transform.forward.z);
        Quaternion yaw = forward.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
        _lightObject.transform.SetPositionAndRotation(transform.position + Vector3.up * _combat.eyeHeight, yaw);

        // 形は間隔をあけて作り直す(広さ・薄さ・向きが大きく変わった時は、すぐ作り直す)
        _rebuildTimer -= Time.deltaTime;
        bool isTurned = Mathf.Abs(Mathf.DeltaAngle(yaw.eulerAngles.y, _builtYaw)) >= _rebuildTurnAngle;
        if (_isBuilt && _rebuildTimer > 0f && !isTurned && Mathf.Approximately(range, _builtRange) && Mathf.Abs(fade - _builtFade) < 0.1f) return;

        _rebuildTimer = _rebuildInterval;
        _isBuilt = true;
        _builtFade = fade;
        _builtRange = range;
        _builtYaw = yaw.eulerAngles.y;
        Rebuild(_combat.sightAngle, range, fade);
    }

    private void OnDisable()
    {
        SetVisible(false);
    }

    private void OnDestroy()
    {
        if (_lightObject != null) Destroy(_lightObject);
        if (_mesh != null) Destroy(_mesh);
    }

    // 自分のプレイヤー(いなければカメラ)からの距離で決める濃さ(0なら表示しない)
    private float GetDistanceFade()
    {
        Transform viewer = null;
        // foreachは呼ぶたびにメモリを確保するので、forで回す(悪人の数だけ毎フレーム呼ばれるため)
        for (int i = 0; i < CS_Player.activePlayers.Count; i++)
        {
            CS_Player player = CS_Player.activePlayers[i];
            if (player == null || !player.isLocalPlayer) continue;

            viewer = player.transform;
            break;
        }
        if (viewer == null && Camera.main != null) viewer = Camera.main.transform;
        if (viewer == null) return 0f;

        float distance = Vector3.Distance(viewer.position, transform.position);
        return Mathf.Clamp01((_showDistance - distance) / (_showDistance * (1f - _fadeStartRate)));
    }

    private void SetVisible(bool visible)
    {
        if (_renderer != null && _renderer.enabled != visible) _renderer.enabled = visible;
        if (!visible) _isBuilt = false;   // 次に表示する時は、すぐ作り直す
    }

    // 光のオブジェクトを、最初に表示する時に作る
    private void EnsureLightObject()
    {
        if (_lightObject != null) return;

        _lightObject = new GameObject($"VillainVisionLight ({name})");
        // 悪人と同じシーンに置く(シーンを切り替えた時に、残らないようにする)
        if (gameObject.scene.IsValid()) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_lightObject, gameObject.scene);

        _mesh = new Mesh { name = "VillainVisionLight" };
        _mesh.MarkDynamic();
        _lightObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
        _renderer = _lightObject.AddComponent<MeshRenderer>();
        _renderer.sharedMaterial = _material;
        _renderer.shadowCastingMode = ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
    }

    // 光の形を作り直す(座標は、目の位置が原点で、悪人の正面が+Z)
    // 向きごとに光が届く距離(壁に当たればそこまで)を調べ、地面に扇形を塗る
    private void Rebuild(float angle, float range, float fade)
    {
        _vertices.Clear();
        _colors.Clear();
        _softWeights.Clear();
        _triangles.Clear();

        Vector3 eye = _lightObject.transform.position;
        Quaternion yaw = _lightObject.transform.rotation;
        float floorY = FindGroundHeight(eye) + _groundOffset - eye.y;

        int segments = Mathf.Clamp(Mathf.CeilToInt(angle / _degreesPerRay), _minSegments, _maxSegments);
        for (int i = 0; i <= segments; i++)
        {
            float degrees = -angle * 0.5f + angle * i / segments;
            Vector3 direction = Quaternion.Euler(0f, degrees, 0f) * Vector3.forward;
            float length = MeasureLength(eye, yaw * direction, range, out bool isHit);
            float across = angle > 0f ? Mathf.Abs(degrees) / (angle * 0.5f) : 0f;
            float sideFade = 1f - Smooth(1f - _edgeSoftness, 1f, across);

            for (int k = 0; k <= _lengthSteps; k++)
            {
                float rate = (float)k / _lengthSteps;
                Vector3 point = direction * (length * rate);
                point.y = floorY;

                // 手元もすぐ明るくし(手元が安全に見えないように)、遠くへ行くほど少し薄くする
                float shape = Smooth(0f, 0.08f, rate) * Mathf.Lerp(1f, 0.65f, rate) * TipFade(rate, isHit);
                Color color = _color;
                color.a = _alpha * shape * sideFade * fade;
                _vertices.Add(point);
                _colors.Add(color);
                _softWeights.Add(Vector2.zero);
            }
        }

        // 列(向き)と行(距離)に並べた頂点を、三角形でつなぐ
        int rows = _lengthSteps + 1;
        for (int c = 0; c < segments; c++)
        {
            for (int r = 0; r < rows - 1; r++)
            {
                int a = c * rows + r;
                int b = a + rows;
                _triangles.Add(a);
                _triangles.Add(a + 1);
                _triangles.Add(b + 1);
                _triangles.Add(a);
                _triangles.Add(b + 1);
                _triangles.Add(b);
            }
        }

        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetColors(_colors);
        _mesh.SetUVs(0, _softWeights);
        _mesh.SetTriangles(_triangles, 0);
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
    }

    // 先端へ向かって消していく割合。壁に当たっている時は、壁まで光が届くので、消しきらない
    private float TipFade(float rate, bool isHit)
    {
        float tip = 1f - Smooth(1f - _tipSoftness, 1f, rate);
        return isHit ? Mathf.Max(tip, 0.45f) : tip;
    }

    // valueがfromからtoへ進むのに合わせて、0から1へ、なめらかに変わる値
    private static float Smooth(float from, float to, float value)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, value));
    }

    // その向きに、光が届く距離(壁などに当たれば、そこまで)。判定(CS_PoliceLineOfSight)と同じく、Entity以外のレイヤーで遮る
    private static float MeasureLength(Vector3 eye, Vector3 direction, float distance, out bool isHit)
    {
        isHit = Physics.Raycast(eye, direction, out RaycastHit hit, distance, CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore);
        return isHit ? Mathf.Max(0f, hit.distance - _wallOffset) : distance;
    }

    // 足元の地面の高さ(見つからなければ、目の高さから2m下とする)
    private float FindGroundHeight(Vector3 eye)
    {
        return Physics.Raycast(transform.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, _groundSearchDistance,
            CS_PoliceLayers.obstacleLayers, QueryTriggerInteraction.Ignore)
            ? hit.point.y : eye.y - 2f;
    }
}
