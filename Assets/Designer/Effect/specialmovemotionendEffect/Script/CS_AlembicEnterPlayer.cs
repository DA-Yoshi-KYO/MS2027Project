/* ================================================
 * Alembic エフェクトのテスト再生(Enter)
 * ================================================
 * 制作者：吉本竜
 * ------------------------------------------------
 * 2026-12-14 | 初回作成
 * ================================================ */

using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// テスト用: Enterキーで、同じオブジェクトの CS_AlembicEffectPlayer を最初から再生する
/// </summary>
[RequireComponent(typeof(CS_AlembicEffectPlayer))]
public class CS_AlembicEnterPlayer : MonoBehaviour
{
    private CS_AlembicEffectPlayer effect;

    private void Start()
    {
        effect = GetComponent<CS_AlembicEffectPlayer>();
    }

    private void Update()
    {
        bool enter = false;

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
            enter = Keyboard.current.enterKey.wasPressedThisFrame
                 || Keyboard.current.numpadEnterKey.wasPressedThisFrame;
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        enter |= Input.GetKeyDown(KeyCode.Return)
              || Input.GetKeyDown(KeyCode.KeypadEnter);
#endif

        if (enter && effect != null)
            effect.Play();
    }
}
