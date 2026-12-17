/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-11-16 | 初回作成
 * 2026-12-04 | 防犯カメラを置けるようにした
 * 2026-12-06 | 防犯カメラの視線の動き(範囲を塗りつぶす・ルート)を選べるようにした
 * 2026-12-09 | 「調整」の道具を足した
 * 2026-12-11 | 広告ドローンの種類に、広告ドローンを足した(秋野翔太)
 * 2026-12-14 | 道具の整理(ハイドポイントだけ・信号機を削除。動くSAポイントは広告ドローンだけにした)
 * 2026-12-14 | 悪人の置き先を、今の区域分け(CrimeAreaLayout の下の、区域ごとの親)に合わせた。出現点の高さの初期値を6.4mにした
 * 2026-12-16 | ホログラム広告の配置を追加
 * 2026-12-17 | 「調整」の対象に、ホログラム広告を足した
 * ================================================ */

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 配置ツールの、今選んでいる道具と、設定(置く物の大きさ・グラップルの値・警察の人数など)を持つクラス
/// 設定は、このPCのエディタ(EditorPrefs)に保存する
/// </summary>
public static class CSED_PlacementState
{
    /// <summary>
    /// 道具の種類
    /// </summary>
    public enum Tool
    {
        None,           // 何も置かない(Sceneビューは、ふつうの操作)
        SaObject,       // SAオブジェクト(柱 + 頭の箱)とハイドポイントを、セットで置く
        Grapple,        // グラップル(的)を置く
        Moving,         // パスに沿って動く広告ドローンを置く(クリックで制御点を足す)
        Villain,        // 悪人の出現点を置く(巡回パターンは、巡回エディタで足す)
        Police,         // 警察のグループを置く(クリックで巡回ポイントを足す)
        Drone,          // 巡回ドローンを置く(クリックで巡回ポイントを足す)
        Laser,          // 防犯レーザーを置く(始点と終点の2クリック)
        Light,          // セキュリティーライトを置く(クリックするたびに、経路の点を足す)
        Camera,         // 防犯カメラを置く(壁をクリック。続けて床をクリックすると、視線のルートの点を足す)
        Hologram,       // ホログラム広告を置く(床・屋上・壁をクリック)
        EditRoute,      // 置いてある警察・ドローンの巡回ポイントと、ホログラム広告を直す
        Delete,         // 置いた物を消す
    }

    private const string _prefix = "CSED_Placement_";

    public static Tool tool = Tool.None;

    // ---- SAObject・ハイドポイント ----
    public static bool autoPoleHeight
    {
        get => EditorPrefs.GetBool(_prefix + "AutoPole", true);
        set => EditorPrefs.SetBool(_prefix + "AutoPole", value);
    }

    public static float manualPoleHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "ManualPole", 8.0f);
        set => EditorPrefs.SetFloat(_prefix + "ManualPole", value);
    }

    public static bool keepLight
    {
        get => EditorPrefs.GetBool(_prefix + "KeepLight", false);
        set => EditorPrefs.SetBool(_prefix + "KeepLight", value);
    }

    // 足元の範囲の箱(SAReachBox)を、置いた根元より何m下まで伸ばすか(低い所から飛び立てるようにする)
    public static float reachDown
    {
        get => EditorPrefs.GetFloat(_prefix + "ReachDown", 0.5f);
        set => EditorPrefs.SetFloat(_prefix + "ReachDown", value);
    }

    // ---- グラップル ----
    public static float pullSpeed
    {
        get => EditorPrefs.GetFloat(_prefix + "PullSpeed", 35.0f);
        set => EditorPrefs.SetFloat(_prefix + "PullSpeed", value);
    }

    public static float releaseDistanceRate
    {
        get => EditorPrefs.GetFloat(_prefix + "ReleaseRate", 0.95f);
        set => EditorPrefs.SetFloat(_prefix + "ReleaseRate", value);
    }

    public static float releaseDrag
    {
        get => EditorPrefs.GetFloat(_prefix + "ReleaseDrag", 0.5f);
        set => EditorPrefs.SetFloat(_prefix + "ReleaseDrag", value);
    }

    // グラップルを、カメラの手前側から飛べる向き(的の手前がカメラ側)に置くか
    public static bool grappleFaceCamera
    {
        get => EditorPrefs.GetBool(_prefix + "GrappleFaceCamera", true);
        set => EditorPrefs.SetBool(_prefix + "GrappleFaceCamera", value);
    }

    // ---- 広告ドローン ----

    public static CSE_PathFollowMode movingMode
    {
        get => (CSE_PathFollowMode)EditorPrefs.GetInt(_prefix + "MovingMode", (int)CSE_PathFollowMode.PingPong);
        set => EditorPrefs.SetInt(_prefix + "MovingMode", (int)value);
    }

    public static float movingSpeed
    {
        get => EditorPrefs.GetFloat(_prefix + "MovingSpeed", 4.0f);
        set => EditorPrefs.SetFloat(_prefix + "MovingSpeed", value);
    }

    public static float movingWait
    {
        get => EditorPrefs.GetFloat(_prefix + "MovingWait", 0.0f);
        set => EditorPrefs.SetFloat(_prefix + "MovingWait", value);
    }

    // 制御点を、クリックした面から何m上に置くか
    public static float movingHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "MovingHeight", 0.0f);
        set => EditorPrefs.SetFloat(_prefix + "MovingHeight", value);
    }

    // ---- 悪人 ----

    // 悪人の出現点を、地面から何m浮かせて置くか(犯罪完遂ゲージを見えるようにするため。巡回パターンの点は、そこから地面へ下りた位置に作る)
    public static float villainHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "VillainSpawnHeight", 6.4f);
        set => EditorPrefs.SetFloat(_prefix + "VillainSpawnHeight", value);
    }

    // 悪人の出現点を置く犯罪完遂エリアを、位置の区域から自動で決めるか(falseなら villainArea)
    public static bool villainAreaAuto
    {
        get => EditorPrefs.GetBool(_prefix + "VillainAreaAuto", true);
        set => EditorPrefs.SetBool(_prefix + "VillainAreaAuto", value);
    }

    public static int villainArea
    {
        get => EditorPrefs.GetInt(_prefix + "VillainArea", 1);
        set => EditorPrefs.SetInt(_prefix + "VillainArea", Mathf.Clamp(value, 1, 3));
    }

    // 悪人の道具を選んでいる間、悪人の分布(足りている所・過疎の所)を、Sceneビューに色で出すか
    public static bool villainOverlay
    {
        get => EditorPrefs.GetBool(_prefix + "VillainOverlay", true);
        set => EditorPrefs.SetBool(_prefix + "VillainOverlay", value);
    }

    // 悪人が足りている(色が緑)とみなす、悪人からの距離(m)。この距離の1.6倍より遠い所は、赤(過疎)
    public static float villainCoverRadius
    {
        get => EditorPrefs.GetFloat(_prefix + "VillainCoverRadius", 60.0f);
        set => EditorPrefs.SetFloat(_prefix + "VillainCoverRadius", Mathf.Clamp(value, 10.0f, 300.0f));
    }

    // 警察のグループ・巡回ドローンの、分布の表示(悪人と同じ)
    public static bool policeOverlay
    {
        get => EditorPrefs.GetBool(_prefix + "PoliceOverlay", true);
        set => EditorPrefs.SetBool(_prefix + "PoliceOverlay", value);
    }

    public static float policeCoverRadius
    {
        get => EditorPrefs.GetFloat(_prefix + "PoliceCoverRadius", 50.0f);
        set => EditorPrefs.SetFloat(_prefix + "PoliceCoverRadius", Mathf.Clamp(value, 10.0f, 300.0f));
    }

    public static bool droneOverlay
    {
        get => EditorPrefs.GetBool(_prefix + "DroneOverlay", true);
        set => EditorPrefs.SetBool(_prefix + "DroneOverlay", value);
    }

    public static float droneCoverRadius
    {
        get => EditorPrefs.GetFloat(_prefix + "DroneCoverRadius", 50.0f);
        set => EditorPrefs.SetFloat(_prefix + "DroneCoverRadius", Mathf.Clamp(value, 10.0f, 300.0f));
    }

    /// <summary>
    /// 種類ごとの、分布の表示のオン・オフと、足りている半径(m)
    /// </summary>
    public static bool GetOverlayEnabled(CSED_PlacementOverlay.Kind kind)
    {
        return kind == CSED_PlacementOverlay.Kind.Villain ? villainOverlay : (kind == CSED_PlacementOverlay.Kind.Police ? policeOverlay : droneOverlay);
    }

    public static void SetOverlayEnabled(CSED_PlacementOverlay.Kind kind, bool value)
    {
        if (kind == CSED_PlacementOverlay.Kind.Villain) villainOverlay = value;
        else if (kind == CSED_PlacementOverlay.Kind.Police) policeOverlay = value;
        else droneOverlay = value;
    }

    public static float GetCoverRadius(CSED_PlacementOverlay.Kind kind)
    {
        return kind == CSED_PlacementOverlay.Kind.Villain ? villainCoverRadius : (kind == CSED_PlacementOverlay.Kind.Police ? policeCoverRadius : droneCoverRadius);
    }

    public static void SetCoverRadius(CSED_PlacementOverlay.Kind kind, float value)
    {
        if (kind == CSED_PlacementOverlay.Kind.Villain) villainCoverRadius = value;
        else if (kind == CSED_PlacementOverlay.Kind.Police) policeCoverRadius = value;
        else droneCoverRadius = value;
    }

    // 悪人の影響範囲を、巡回グループのルート(巡回パターンのルートの線・往復の線)からの距離で測るか(falseなら、出現点からの半径)
    public static bool villainUseRoutes
    {
        get => EditorPrefs.GetBool(_prefix + "VillainUseRoutes", true);
        set => EditorPrefs.SetBool(_prefix + "VillainUseRoutes", value);
    }

    // 区画の境界線と、区画ごとの個数を、Sceneビューに出すか
    public static bool villainOverlayBorders
    {
        get => EditorPrefs.GetBool(_prefix + "VillainOverlayBorders", true);
        set => EditorPrefs.SetBool(_prefix + "VillainOverlayBorders", value);
    }

    // ---- 警察 ----

    // 警察のグループの人数(1〜3)
    public static int policeMembers
    {
        get => EditorPrefs.GetInt(_prefix + "PoliceMembers", 2);
        set => EditorPrefs.SetInt(_prefix + "PoliceMembers", Mathf.Clamp(value, 1, 3));
    }

    // 警察の巡回ポイントを、クリックした点の近くの、歩ける場所(NavMesh)へ合わせるか
    public static bool policeSnapNavMesh
    {
        get => EditorPrefs.GetBool(_prefix + "PoliceSnap", true);
        set => EditorPrefs.SetBool(_prefix + "PoliceSnap", value);
    }

    // ---- ドローン ----

    // ドローンの巡回ポイントを、クリックした面から何m上に置くか
    public static float droneHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "DroneHeight", 4.0f);
        set => EditorPrefs.SetFloat(_prefix + "DroneHeight", value);
    }

    // ---- レーザー・ライト ----

    // レーザーの長さを、通路の幅から自動で決めるか(falseなら laserBeamLength)
    public static bool laserBeamAuto
    {
        get => EditorPrefs.GetBool(_prefix + "LaserAuto", true);
        set => EditorPrefs.SetBool(_prefix + "LaserAuto", value);
    }

    // レーザーの棒の太さ(m。断面は正方形)
    public static float laserThickness
    {
        get => EditorPrefs.GetFloat(_prefix + "LaserThickness", 0.3f);
        set => EditorPrefs.SetFloat(_prefix + "LaserThickness", value);
    }

    public static float laserBeamLength
    {
        get => EditorPrefs.GetFloat(_prefix + "LaserLength", 6.0f);
        set => EditorPrefs.SetFloat(_prefix + "LaserLength", value);
    }

    // ライトの円の直径を、道幅から自動で決めるか(falseなら lightDiameter)
    public static bool lightDiameterAuto
    {
        get => EditorPrefs.GetBool(_prefix + "LightAuto", true);
        set => EditorPrefs.SetBool(_prefix + "LightAuto", value);
    }

    // ライトを、経路の最後から最初へ戻って周回させるか(falseなら、端で折り返して往復する)
    public static bool lightLoop
    {
        get => EditorPrefs.GetBool(_prefix + "LightLoop", false);
        set => EditorPrefs.SetBool(_prefix + "LightLoop", value);
    }

    public static float lightDiameter
    {
        get => EditorPrefs.GetFloat(_prefix + "LightDiameter", 12.0f);
        set => EditorPrefs.SetFloat(_prefix + "LightDiameter", value);
    }

    // ---- 防犯カメラ ----

    // 視線の動き方(範囲を塗りつぶす / ルート)
    public static CS_SecurityCamera.GazeMode cameraMode
    {
        get => (CS_SecurityCamera.GazeMode)EditorPrefs.GetInt(_prefix + "CameraMode", (int)CS_SecurityCamera.GazeMode.Area);
        set => EditorPrefs.SetInt(_prefix + "CameraMode", (int)value);
    }

    // カメラを、床から決まった高さに取り付けるか(falseなら、クリックした点の高さ)
    public static bool cameraHeightAuto
    {
        get => EditorPrefs.GetBool(_prefix + "CameraHeightAuto", true);
        set => EditorPrefs.SetBool(_prefix + "CameraHeightAuto", value);
    }

    public static float cameraHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraHeight", 5.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraHeight", value);
    }

    public static float cameraDiameter
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraDiameter", 7.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraDiameter", value);
    }

    public static float cameraGazeSpeed
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraGazeSpeed", 3.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraGazeSpeed", value);
    }

    // ルートの点を置かない時の、視線が左右に往復する中心の、壁からの距離(m)と、往復する距離(m)
    public static float cameraGazeForward
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraGazeForward", 8.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraGazeForward", value);
    }

    public static float cameraMoveDistance
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraMoveDistance", 8.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraMoveDistance", value);
    }

    // 視線を動かせる範囲の、水平の距離(m)と、正面を中心にした角度(度)
    public static float cameraRangeRadius
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraRangeRadius", 18.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraRangeRadius", value);
    }

    public static float cameraRangeAngle
    {
        get => EditorPrefs.GetFloat(_prefix + "CameraRangeAngle", 160.0f);
        set => EditorPrefs.SetFloat(_prefix + "CameraRangeAngle", value);
    }

    // 視線のルートを、最後から最初へ戻って周回させるか(falseなら、端で折り返して往復する)
    public static bool cameraLoop
    {
        get => EditorPrefs.GetBool(_prefix + "CameraLoop", false);
        set => EditorPrefs.SetBool(_prefix + "CameraLoop", value);
    }

    // ---- ホログラム広告 ----
    public static float hologramSize
    {
        get => EditorPrefs.GetFloat(_prefix + "HologramSize", 5.0f);
        set => EditorPrefs.SetFloat(_prefix + "HologramSize", value);
    }

    public static float hologramBottomHeight
    {
        get => EditorPrefs.GetFloat(_prefix + "HologramBottom", 2.0f);
        set => EditorPrefs.SetFloat(_prefix + "HologramBottom", value);
    }

    public static float hologramInterval
    {
        get => EditorPrefs.GetFloat(_prefix + "HologramInterval", 3.0f);
        set => EditorPrefs.SetFloat(_prefix + "HologramInterval", value);
    }

    public static float hologramTransitionTime
    {
        get => EditorPrefs.GetFloat(_prefix + "HologramTransitionTime", 0.5f);
        set => EditorPrefs.SetFloat(_prefix + "HologramTransitionTime", value);
    }

    public static CSE_HologramDisplayMode hologramMode
    {
        get => (CSE_HologramDisplayMode)EditorPrefs.GetInt(_prefix + "HologramMode", (int)CSE_HologramDisplayMode.Fixed);
        set => EditorPrefs.SetInt(_prefix + "HologramMode", (int)value);
    }

    public static CSE_HologramOrder hologramOrder
    {
        get => (CSE_HologramOrder)EditorPrefs.GetInt(_prefix + "HologramOrder", (int)CSE_HologramOrder.Ascending);
        set => EditorPrefs.SetInt(_prefix + "HologramOrder", (int)value);
    }

    public static CSE_HologramTransition hologramTransition
    {
        get => (CSE_HologramTransition)EditorPrefs.GetInt(_prefix + "HologramTransition", (int)CSE_HologramTransition.Fade);
        set => EditorPrefs.SetInt(_prefix + "HologramTransition", (int)value);
    }

    // 使わない画像の番号を覚える(画像が増えた時は、増えた物も使う)
    public static bool IsHologramUsed(int number)
    {
        return !EditorPrefs.GetBool(_prefix + "HologramOff" + number, false);
    }

    public static void SetHologramUsed(int number, bool used)
    {
        EditorPrefs.SetBool(_prefix + "HologramOff" + number, !used);
    }

    /// <summary>
    /// 使う画像の番号(1から)を、若い順に返すメソッド
    /// </summary>
    public static System.Collections.Generic.List<int> GetHologramNumbers(int count)
    {
        System.Collections.Generic.List<int> numbers = new System.Collections.Generic.List<int>();
        for (int number = 1; number <= count; number++)
        {
            if (IsHologramUsed(number)) numbers.Add(number);
        }
        return numbers;
    }

    // ---- 置く先の親(シーンの一番上から、/ で区切ったパス。無ければ、置く時に作る) ----

    // 置く先の親を決める種類(道具ごとに、別の親を設定できる)
    public enum GroupKind
    {
        SaObject,       // SAObject
        HidePoint,      // ハイドポイント
        Action,         // 信号機・グラップル・広告ドローン
        VillainDowntown,        // 悪人(生活区域)
        VillainEnergy,          // 悪人(エネルギー区域)
        VillainInfrastructure,  // 悪人(インフラ区域)
        Police,         // 警察のグループ
        Drone,          // 巡回ドローン
        Laser,          // 防犯レーザー
        Light,          // セキュリティーライト
        Camera,         // 防犯カメラ
        Hologram,       // ホログラム広告
    }

    private const string _fieldPath = "Field/Field_Solo1/";

    /// <summary>
    /// 種類ごとの、標準の親のパスを返すメソッド
    /// </summary>
    public static string GetDefaultParentPath(GroupKind kind)
    {
        switch (kind)
        {
            case GroupKind.SaObject: return _fieldPath + "SAObjects";
            case GroupKind.HidePoint: return _fieldPath + "HidePoints";
            case GroupKind.Action: return _fieldPath + "ActionObjects";
            case GroupKind.VillainDowntown: return _fieldPath + "Villain/CrimeAreaLayout/CrimeArea_生活区域";
            case GroupKind.VillainEnergy: return _fieldPath + "Villain/CrimeAreaLayout/CrimeArea_エネルギー区域";
            case GroupKind.VillainInfrastructure: return _fieldPath + "Villain/CrimeAreaLayout/CrimeArea_インフラ区域";
            case GroupKind.Police: return _fieldPath + "Police";
            case GroupKind.Drone: return _fieldPath + "SecurityDrones";
            case GroupKind.Laser: return _fieldPath + "SecurityLasers";
            case GroupKind.Light: return _fieldPath + "SecurityLights";
            case GroupKind.Hologram: return _fieldPath + "Holograms";
            default: return _fieldPath + "SecurityCameras";
        }
    }

    /// <summary>
    /// 悪人を置く区域(1=生活 / 2=エネルギー / 3=インフラ)から、置く先の親の種類を返すメソッド
    /// </summary>
    public static GroupKind GetVillainKind(int area)
    {
        return (GroupKind)((int)GroupKind.VillainDowntown + Mathf.Clamp(area, 1, 3) - 1);
    }

    /// <summary>
    /// パスを整えるメソッド(各名前の前後の空白と、空の名前を取り除いて、/ でつなぐ)
    /// </summary>
    public static string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;

        System.Collections.Generic.List<string> parts = new System.Collections.Generic.List<string>();
        foreach (string part in path.Replace('\\', '/').Split('/'))
        {
            string trimmed = part.Trim();
            if (trimmed.Length > 0) parts.Add(trimmed);
        }
        return string.Join("/", parts);
    }

    /// <summary>
    /// 種類ごとの、置く先の親のパスを取得・設定するメソッド(空にすると、標準に戻る)
    /// </summary>
    public static string GetParentPath(GroupKind kind)
    {
        string path = NormalizePath(EditorPrefs.GetString(_prefix + "Parent" + kind, string.Empty));
        return path.Length > 0 ? path : GetDefaultParentPath(kind);
    }

    public static void SetParentPath(GroupKind kind, string path)
    {
        string normalized = NormalizePath(path);
        if (normalized.Length == 0 || normalized == GetDefaultParentPath(kind)) EditorPrefs.DeleteKey(_prefix + "Parent" + kind);
        else EditorPrefs.SetString(_prefix + "Parent" + kind, normalized);
    }

    // ---- 作業中の物 ----

    // 今、制御点を足している(まだ確定していない)広告ドローン
    public static CS_PathFollower activeFollower;

    // 今、巡回ポイントを足している(まだ確定していない)警察のグループ・巡回ドローン
    public static CS_PoliceSquad activeSquad;
    public static CS_SecurityDroneSpawner activeDrone;

    // 今、経路の点を足している(まだ確定していない)セキュリティーライト
    public static CS_SecurityLight activeLight;

    // 今、視線のルートの点を足している(まだ確定していない)防犯カメラ
    public static CS_SecurityCamera activeCamera;

    // 置いた直後の、レーザーの棒を回す軸
    public enum LaserAxis
    {
        Vertical,   // 縦軸: 棒を、水平に回す(標準)
        Travel,     // 往復する向きの軸: 棒を、立てたり斜めにしたりする
    }

    public static LaserAxis laserAxis
    {
        get => (LaserAxis)EditorPrefs.GetInt(_prefix + "LaserAxis", 0);
        set => EditorPrefs.SetInt(_prefix + "LaserAxis", (int)value);
    }

    // 置いた直後で、棒の向きを決めている(まだ確定していない)防犯レーザーと、その動く向き(ワールド。水平)
    public static GameObject activeLaser;
    public static Vector3 laserTravel;

    // 2クリックで置く物(レーザー)の、1回目にクリックした点
    public static bool hasPendingStart;
    public static Vector3 pendingStart;

    /// <summary>
    /// 作業中の物(確定していない巡回ポイント・1回目のクリック)を、すべて外すメソッド
    /// </summary>
    public static void ClearWorking()
    {
        activeFollower = null;
        activeSquad = null;
        activeDrone = null;
        activeLight = null;
        activeCamera = null;
        activeLaser = null;
        hasPendingStart = false;
    }

    /// <summary>
    /// 作業中(巡回ポイントを足している・2クリック目を待っている)かを返すメソッド
    /// </summary>
    public static bool isWorking => activeFollower != null || activeSquad != null || activeDrone != null || activeLight != null || activeCamera != null || activeLaser != null || hasPendingStart;


    // ---- 置いた物の一覧(プレハブへ反映するために覚えておく。スクリプトを再読み込みすると、空になる) ----

    private static readonly List<GameObject> _created = new List<GameObject>();

    public static void RememberCreated(GameObject created)
    {
        _created.Add(created);
    }

    public static List<GameObject> GetCreated()
    {
        _created.RemoveAll(created => created == null);
        return new List<GameObject>(_created);
    }

    public static void ClearCreated()
    {
        _created.Clear();
        _edited.Clear();
    }

    // 「調整」で直した物(巡回ルートと、ホログラム広告)。プレハブへ反映するために覚えておく
    private static readonly List<Transform> _edited = new List<Transform>();

    public static void RememberEdited(Transform route)
    {
        if (route != null && !_edited.Contains(route)) _edited.Add(route);
    }

    public static List<Transform> GetEdited()
    {
        _edited.RemoveAll(route => route == null);
        return new List<Transform>(_edited);
    }
}
