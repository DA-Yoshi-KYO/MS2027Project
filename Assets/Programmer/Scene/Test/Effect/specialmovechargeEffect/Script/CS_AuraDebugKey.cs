using UnityEngine;
using UnityEngine.InputSystem;

/*
 * デバッグ用: Enter キーで CS_Aura の再生・停止を切り替える
 *
 * 制作者：吉本竜
 */

// ========================================
/*
 * メモ
 * ・CS_Aura と同じオブジェクトに付ける(Aura が空なら、同じオブジェクトの CS_Aura を使う)
 * ・Enter(テンキーの Enter も)を押すたびに、停止中なら Play()、再生中なら Stop()
 * ・Play 中だけ動く(編集中は何もしない)
 */
// ========================================

public class CS_AuraDebugKey : MonoBehaviour
{
    [SerializeField] private CS_Aura _aura;   // 切り替える CS_Aura(空なら同じオブジェクトの物)

    private void Awake()
    {
        if (_aura == null) _aura = GetComponent<CS_Aura>();
    }

    private void Update()
    {
        if (_aura == null) return;
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (!keyboard.enterKey.wasPressedThisFrame && !keyboard.numpadEnterKey.wasPressedThisFrame) return;

        if (_aura.isPlaying) _aura.Stop();
        else _aura.Play();
    }
}
