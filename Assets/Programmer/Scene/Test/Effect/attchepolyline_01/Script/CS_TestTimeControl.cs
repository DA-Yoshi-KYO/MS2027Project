using UnityEngine;
using UnityEngine.InputSystem;

/*
 * エフェクト確認用の時間操作(スロー・止める・コマ送り)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・カメラやキャラクター(例: GrpMesh_Giro)など、どこに付けてもよい
 *   いくつ付いていても(キャラクターが何人いても)、最初に有効になった1つだけが動く
 * ・スローのキー(T) : スローの ON / OFF。倍率は「スローの倍率」(再生中に変えてもすぐ効く)
 * ・止めるキー(P) : 時間を止める ON / OFF。止めている間は「1コマ進めるキー」を押した時だけ進む
 * ・1コマ進めるキー(.) : 1回押すと「1コマの長さ」だけ進む。押しっぱなしにすると、少しして連続で進む
 *   「コマ送りのフレームレート」をモーションのフレームレートに合わせると、1回押すごとにモーションが1フレーム進む
 * ・Time.timeScale を変えるだけなので、Time.deltaTime / Time.time で動く物はすべて遅く(止まる)なる
 * ・「エディターでだけ動かす」が ON なら、ビルドしたゲームでは何もしない(キャラクターのプレハブに付けたままでも安全)
 * ・無効にした時・シーンを抜けた時は時間の速さを元(1)に戻す
 * ・時間の速さを書き換えるのは、スロー・止めるを使っている間と、やめた瞬間(1に戻す)だけ
 *   (使っていない間も毎フレーム1を書き込むと、奇襲のスロー・ムービー中の停止など、ゲームの演出が時間を変えても打ち消してしまうため)
 */
// ========================================

public class CS_TestTimeControl : MonoBehaviour
{
    [SerializeField, CS_Label("スローの倍率", 0.01f, 1.0f), Tooltip("スロー中の時間の速さ。再生中に変えてもすぐ効く")]
    private float _slowScale = 0.2f;
    [SerializeField, CS_Label("スローのキー")]
    private Key _slowKey = Key.T;
    [SerializeField, CS_Label("止めるキー"), Tooltip("時間を止める ON / OFF。止めている間は「1コマ進めるキー」で進める")]
    private Key _pauseKey = Key.P;
    [SerializeField, CS_Label("1コマ進めるキー"), Tooltip("止めている時に押すと、1コマだけ進む")]
    private Key _stepKey = Key.Period;
    [SerializeField, CS_Label("コマ送りのフレームレート"), Tooltip("1コマの長さ = 1 / この値(秒)。モーションのフレームレートに合わせると、1回で1フレーム進む")]
    private float _stepFrameRate = 30.0f;
    [SerializeField, CS_Label("押しっぱなしで連続するまで(秒)")]
    private float _repeatDelay = 0.35f;
    [SerializeField, CS_Label("エディターでだけ動かす")]
    private bool _editorOnly = true;
    [SerializeField, CS_Label("状態を画面に出す")]
    private bool _showGui = false;

    private static CS_TestTimeControl s_owner;   // 実際に動かしている1つ

    private bool _slow;
    private bool _paused;
    private float _stepHoldTime;   // 1コマ進めるキーを押している時間(実時間)
    private int _stepCount;
    private bool _isControlling;   // 時間の速さを書き換えているか(スロー・止めるを使っている間)

    private void OnEnable()
    {
        if (_editorOnly && !Application.isEditor) return;
        if (s_owner == null) s_owner = this;
    }

    private void OnDisable()
    {
        if (s_owner != this) return;
        s_owner = null;
        if (!_isControlling) return;   // 使っていなければ、ゲームの演出が変えた時間の速さをそのままにする

        _isControlling = false;
        Time.timeScale = 1.0f;
        Time.captureDeltaTime = 0.0f;
    }

    private void Update()
    {
        if (_editorOnly && !Application.isEditor) return;
        if (s_owner == null) s_owner = this;
        if (s_owner != this) return;

        Keyboard kb = Keyboard.current;
        bool step = false;
        if (kb != null)
        {
            if (kb[_slowKey].wasPressedThisFrame) _slow = !_slow;
            if (kb[_pauseKey].wasPressedThisFrame) _paused = !_paused;

            if (_paused && kb[_stepKey].isPressed)
            {
                // 押した瞬間に1コマ。押しっぱなしなら少し待ってから毎フレーム1コマ
                step = kb[_stepKey].wasPressedThisFrame || _stepHoldTime >= _repeatDelay;
                _stepHoldTime += Time.unscaledDeltaTime;
            }
            else
            {
                _stepHoldTime = 0.0f;
            }
        }

        // スロー・止めるを使っていない間は、時間の速さを書き換えない(やめた瞬間だけ1に戻す)
        if (!_slow && !_paused)
        {
            if (_isControlling)
            {
                _isControlling = false;
                Time.timeScale = 1.0f;
                Time.captureDeltaTime = 0.0f;
            }
            _stepCount = 0;
            return;
        }
        _isControlling = true;

        // Time.deltaTime はフレームの最初に決まるので、ここで入れた値は次のフレームから効く
        if (_paused && step)
        {
            Time.timeScale = 1.0f;
            Time.captureDeltaTime = 1.0f / Mathf.Max(1.0f, _stepFrameRate);   // 次のフレームだけ、ちょうど1コマ分進む
            _stepCount++;
        }
        else if (_paused)
        {
            Time.timeScale = 0.0f;
            Time.captureDeltaTime = 0.0f;
        }
        else
        {
            Time.timeScale = _slow ? _slowScale : 1.0f;
            Time.captureDeltaTime = 0.0f;
            _stepCount = 0;
        }
    }

    private void OnGUI()
    {
        if (!_showGui || s_owner != this) return;
        string state = _paused ? $"止めている  {_stepKey}: 1コマ進める (進めた数 {_stepCount})" : (_slow ? $"スロー x{_slowScale:F2}" : "通常");
        GUI.Label(new Rect(10, 95, 1200, 22), $"[時間] {state}   ({_slowKey}: スロー  {_pauseKey}: 止める)");
    }
}
