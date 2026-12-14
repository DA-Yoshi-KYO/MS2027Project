/* ================================================
 *
 * ================================================
 * 制作者：秋野翔太
 * ------------------------------------------------
 * 2026-12-13 | 初回作成
 * ================================================ */

using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

/// <summary>
/// ロード画面を、シーンの前後でも出しておくための処理(CS_LoadingController から使う)
/// ・始まる時: 前のシーンの上に、ロード画面を重ねて読み込む(前のシーンは CS_LoadingController が消す)
/// ・終わる時: ロード画面の物をシーンの切り替えで消えないようにして、次のシーンが落ち着くまで、手前に出しておく
/// </summary>
// ========================================
/*
 * メモ
 * ・シーンを切り替えた直後は、Awake・Start・初めての描画などで数フレーム止まる。その間も、黒い画面ではなくロード画面を出す
 *   (止まっている間は、ロード画面も止まって見える。止まる時間そのものは変わらない)
 * ・ロード画面を残す間にすること(次のシーンの動きに混ざらないように)
 *   カメラ: 一番手前に描く(depth)。MainCamera のタグを外す(Camera.main で見つからないように)。AudioListener を止める
 *   Volume: ロード画面専用のレイヤーに移し、ロード画面のカメラはそのレイヤーだけを見る(インゲームの霧・明るさなどを受けない)
 *   ライト: 影を切る(インゲームの街全体の影を描かないように)
 *   キャンバス: CS_UIKeepVisible を付けて、オープニング・ムービーが UI を隠す時に、ロード画面のゲージを隠さないようにする
 * ・インゲームのライトは、残している間のロード画面のモデルにも当たる(少し見え方が変わることがある)
 * ・残している間も、インゲームの処理は普通に進む(オープニングの最初の少しは、ロード画面の裏で進む)
 */
// ========================================
public static class CS_LoadingScreenKeeper
{
    // ロード画面のカメラの描く順番(インゲームのカメラより後に描いて、手前に出す)
    private const float _cameraDepth = 100f;

    // ロード画面の Volume を置くレイヤー(名前の無い、使われていないレイヤー)
    private const int _volumeLayer = 29;

    // 次のシーンが「落ち着いた」とみなす条件
    private const float _stableFrameSeconds = 0.1f;     // この時間以下のフレームを、落ち着いたフレームとする
    private const int _stableFrameCount = 5;            // 落ち着いたフレームが何回続いたら消すか

    /// <summary>
    /// 前のシーンの上に、ロード画面のシーンを重ねて読み込む(暗転はしない)。
    /// 前のシーンを消すのは CS_LoadingController(このシーンを消す時の、アセットの片付けで止まらないように)
    /// </summary>
    public static void LoadLoadingScene(string sceneName)
    {
        SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Additive);
    }

    /// <summary>ロード画面のカメラを、前のシーン・次のシーンのカメラより手前に描くようにする</summary>
    public static void BringCamerasToFront(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
            {
                camera.depth = _cameraDepth;
            }
        }
    }

    /// <summary>
    /// ロード画面の物(シーンの一番上の物すべて)を、シーンの切り替えで消えないようにする。
    /// 戻り値は残した物。次のシーンが落ち着いたら WaitAndDestroy で消す
    /// </summary>
    public static GameObject[] KeepAcrossSwitch(Scene scene)
    {
        GameObject[] roots = scene.GetRootGameObjects();

        foreach (GameObject root in roots)
        {
            PrepareCameras(root);
            PrepareVolumes(root);
            PrepareLights(root);
            PrepareCanvases(root);

            Object.DontDestroyOnLoad(root);
        }

        return roots;
    }

    /// <summary>
    /// 次のシーンの画面の更新が落ち着くまで待ってから(または maxWaitSeconds 秒たったら)、残したロード画面を消す
    /// </summary>
    public static IEnumerator WaitAndDestroy(GameObject[] roots, float maxWaitSeconds)
    {
        float waited = 0f;
        int stableFrames = 0;

        while (stableFrames < _stableFrameCount && waited < maxWaitSeconds)
        {
            yield return null;

            float deltaTime = Time.unscaledDeltaTime;
            stableFrames = deltaTime <= _stableFrameSeconds ? stableFrames + 1 : 0;

            // 1回の長いフレームで、待つ時間を使い切らないようにする
            waited += Mathf.Min(deltaTime, _stableFrameSeconds);
        }

        foreach (GameObject root in roots)
        {
            if (root != null)
            {
                Object.Destroy(root);
            }
        }
    }

    // =========================================================
    // 残す前の準備
    // =========================================================

    private static void PrepareCameras(GameObject root)
    {
        foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
        {
            camera.depth = _cameraDepth;

            if (camera.CompareTag("MainCamera"))
            {
                camera.tag = "Untagged";
            }

            HDAdditionalCameraData cameraData = camera.GetComponent<HDAdditionalCameraData>();

            if (cameraData != null)
            {
                cameraData.volumeLayerMask = 1 << _volumeLayer;
            }
        }

        foreach (AudioListener listener in root.GetComponentsInChildren<AudioListener>(true))
        {
            listener.enabled = false;
        }
    }

    private static void PrepareVolumes(GameObject root)
    {
        foreach (Volume volume in root.GetComponentsInChildren<Volume>(true))
        {
            volume.gameObject.layer = _volumeLayer;
        }
    }

    private static void PrepareLights(GameObject root)
    {
        foreach (Light light in root.GetComponentsInChildren<Light>(true))
        {
            light.shadows = LightShadows.None;
        }
    }

    private static void PrepareCanvases(GameObject root)
    {
        foreach (Canvas canvas in root.GetComponentsInChildren<Canvas>(true))
        {
            if (!canvas.isRootCanvas || canvas.GetComponent<CS_UIKeepVisible>() != null)
            {
                continue;
            }

            // 目印の値は Inspector 用(private)なので、JsonUtility で書き込む
            CS_UIKeepVisible keep = canvas.gameObject.AddComponent<CS_UIKeepVisible>();
            JsonUtility.FromJsonOverwrite("{\"_duringMovie\":true,\"_duringOpeningWait\":true}", keep);
        }
    }
}
