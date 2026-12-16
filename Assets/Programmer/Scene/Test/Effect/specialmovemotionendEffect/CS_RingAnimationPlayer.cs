/* ================================================
 * リングエフェクトのアニメーション再生
 * ================================================
 * 制作者：吉本竜
 * ------------------------------------------------
 * 2026-12-13 | 初回作成
 * ================================================ */

using UnityEngine;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Enterキーでリングエフェクトを再生する
/// </summary>
public class CS_RingAnimationPlayer : MonoBehaviour
{
    private Animator animator;

    private void Start()
    {
        animator = GetComponent<Animator>();
        animator.speed = 0f;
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

        if (enter)
        {
            animator.speed = 1f;
            animator.Play("Base Layer.Take 001", 0, 0f);
        }
    }
}
