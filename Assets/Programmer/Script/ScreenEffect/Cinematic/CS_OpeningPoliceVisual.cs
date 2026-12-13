using UnityEngine;

/*
 * ムービーの中の警察(見た目だけのPoliceBot)の見た目を、通常と戦闘で切り替えるクラス
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・本物の警察はCS_PoliceModelVisualが切り替えるが、警察の判断(CS_PoliceBrain)が要るので、ムービー用に見た目だけの物を分けている
 * ・_combatSwitchが出ている(アクティブな)間は戦闘の見た目、隠れている間は通常の見た目にする
 *   Timelineでは、_combatSwitchをActivationトラックで出す・隠すだけで、全員の見た目を同時に切り替えられる
 * ・頭のランプは、戦闘の間だけ赤と青で交互に点く。通常の間は消しておく
 */
// ========================================

public class CS_OpeningPoliceVisual : MonoBehaviour
{
    [Tooltip("出ている間、戦闘の見た目にする物(赤いライトなど)")]
    [SerializeField] private GameObject _combatSwitch;

    [Tooltip("通常の時だけ出す部品")]
    [SerializeField] private Renderer[] _normalRenderers = new Renderer[0];

    [Tooltip("戦闘の時だけ出す部品")]
    [SerializeField] private Renderer[] _combatRenderers = new Renderer[0];

    [Header("頭のランプ")]
    [SerializeField] private Renderer _redLamp;
    [SerializeField] private Renderer _blueLamp;
    [SerializeField] private Material _lampOnMaterial;
    [SerializeField] private Material _lampOffMaterial;
    [SerializeField][Min(0.05f)] private float _blinkInterval = 0.15f;   // 赤と青が入れ替わる間隔(秒)

    private void OnEnable()
    {
        UpdateVisual();
    }

    private void LateUpdate()
    {
        UpdateVisual();
    }

    private void UpdateVisual()
    {
        bool isCombat = _combatSwitch != null && _combatSwitch.activeInHierarchy;
        SetEnabled(_normalRenderers, !isCombat);
        SetEnabled(_combatRenderers, isCombat);

        bool isRedOn = Mathf.FloorToInt(Time.unscaledTime / _blinkInterval) % 2 == 0;
        SetLamp(_redLamp, isCombat && isRedOn);
        SetLamp(_blueLamp, isCombat && !isRedOn);
    }

    private static void SetEnabled(Renderer[] renderers, bool isEnabled)
    {
        foreach (Renderer target in renderers)
        {
            if (target != null) target.enabled = isEnabled;
        }
    }

    private void SetLamp(Renderer lamp, bool isOn)
    {
        if (lamp != null) lamp.sharedMaterial = isOn ? _lampOnMaterial : _lampOffMaterial;
    }
}
