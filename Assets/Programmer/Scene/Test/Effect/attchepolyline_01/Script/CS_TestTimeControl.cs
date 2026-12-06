using UnityEngine;
using UnityEngine.InputSystem;

/*
 * エフェクト確認用の時間操作(スロー・時間停止)
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・カメラなど、シーンのどこか1つに付ける
 * ・スローのキー(T) : スローの ON / OFF。倍率は「スローの倍率」(再生中に変えてもすぐ効く)
 * ・時間停止のキー(Esc) : 時間停止の ON / OFF
 * ・Time.timeScale を変えるだけなので、Time.deltaTime / Time.time で動く物はすべて遅く(止まる)なる
 * ・無効にした時・シーンを抜けた時は Time.timeScale を 1 に戻す
 */
// ========================================

public class CS_TestTimeControl : MonoBehaviour
{
    [SerializeField, CS_Label("スローの倍率", 0.01f, 1.0f), Tooltip("スロー中の時間の速さ。再生中に変えてもすぐ効く")]
    private float _slowScale = 0.2f;
    [SerializeField, CS_Label("スローのキー")]
    private Key _slowKey = Key.T;
    [SerializeField, CS_Label("時間停止のキー")]
    private Key _pauseKey = Key.Escape;
    [SerializeField, CS_Label("状態を画面に出す")]
    private bool _showGui = true;

    private bool _slow;
    private bool _paused;

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb != null)
        {
            if (kb[_slowKey].wasPressedThisFrame) _slow = !_slow;
            if (kb[_pauseKey].wasPressedThisFrame) _paused = !_paused;
        }
        Time.timeScale = _paused ? 0.0f : (_slow ? _slowScale : 1.0f);
    }

    private void OnDisable()
    {
        Time.timeScale = 1.0f;
    }

    private void OnGUI()
    {
        if (!_showGui) return;
        string state = _paused ? $"停止中({_pauseKey} で再開)" : (_slow ? $"スロー x{_slowScale:F2}" : "通常");
        GUI.Label(new Rect(10, 95, 900, 22), $"[時間] {state}   ({_slowKey}: スロー  {_pauseKey}: 停止)");
    }
}
