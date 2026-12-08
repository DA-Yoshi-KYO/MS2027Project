using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

/*
 * 必殺技のゲージが溜まっている間と、必殺技の効果が続いている間に、キャラクターの見た目のプレハブに入っているエフェクトを出すクラス
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・Issue #695。素材は見た目のプレハブ(ギロならGrpMesh_Giro.prefab)に入っている物を使う(吉本竜さんのPR #678・#686)
 *   ゲージが溜まっている間: 見た目の一番上のCS_Aura(Play()で出す・Stop()で消す)。一番上に無ければ、子の最初の1つ
 *                          (子にも同じ設定のCS_Auraが付いていることがあるが、二重に光らないよう1つだけ使う)
 *   効果が続いている間  : 見た目の子のVisualEffect(とVFXRenderer)のうち、プレハブで無効にしてある物を有効にする。終わったら無効に戻す
 *                          (最初から有効なVisualEffectは、効果と関係ない物として触らない)
 * ・ゲージが溜まっているか(CS_PlayerSpecialGauge.isFull)・効果が続いているか(CS_PlayerCharacter.isEffectActive)は、
 *   どちらも全員に同期されているので、各クライアントが自分で見て出す(通信なし)。なので他の人のプレイヤーにも見える
 * ・ゲージは必殺技を使った時に減るので、使えばオーラは消える
 * ・キャラクターの見た目が差し替わった時(CS_PlayerCharacterVisual.onModelChanged)は、新しい見た目から集め直す
 *   エフェクトが入っていない見た目のキャラクターでは何もしない
 */
// ========================================

[RequireComponent(typeof(CS_PlayerSpecialGauge))]
public class CS_PlayerSpecialVisualEffect : MonoBehaviour
{
    private CS_PlayerSpecialGauge _gauge;
    private CS_PlayerCharacter _character;
    private CS_PlayerCharacterVisual _characterVisual;

    private CS_Aura _aura;                                                       // ゲージが溜まっている間に出すオーラ
    private readonly List<VisualEffect> _effectVfx = new List<VisualEffect>();   // 効果が続いている間に出すVisualEffect
    private readonly List<VFXRenderer> _effectRenderers = new List<VFXRenderer>();
    private bool _isAuraShown;
    private bool _isEffectShown;

    private void Awake()
    {
        _gauge = GetComponent<CS_PlayerSpecialGauge>();
        _character = GetComponent<CS_PlayerCharacter>();
        _characterVisual = GetComponent<CS_PlayerCharacterVisual>();
    }

    private void OnEnable()
    {
        if (_characterVisual != null) _characterVisual.onModelChanged += HandleModelChanged;
    }

    private void OnDisable()
    {
        if (_characterVisual != null) _characterVisual.onModelChanged -= HandleModelChanged;
        ShowAura(false);
        ShowEffect(false);
    }

    private void Start()
    {
        Animator animator = _characterVisual != null ? _characterVisual.currentAnimator : GetComponentInChildren<Animator>(true);
        Collect(animator != null ? animator.transform : transform);
    }

    private void LateUpdate()
    {
        ShowAura(_gauge.isFull);
        ShowEffect(_character != null && _character.isEffectActive);
    }

    private void HandleModelChanged(Animator animator)
    {
        // 前の見た目のエフェクトを止めてから、新しい見た目で集め直す(次のLateUpdateで今の状態に合わせて出し直す)
        ShowAura(false);
        ShowEffect(false);
        Collect(animator != null ? animator.transform : transform);
    }

    // 見た目から、オーラと効果中のVisualEffectを集める
    private void Collect(Transform modelRoot)
    {
        _aura = modelRoot.GetComponent<CS_Aura>();
        if (_aura == null) _aura = modelRoot.GetComponentInChildren<CS_Aura>(true);

        _effectVfx.Clear();
        _effectRenderers.Clear();
        foreach (VisualEffect vfx in modelRoot.GetComponentsInChildren<VisualEffect>(true))
        {
            if (vfx.enabled) continue;   // 最初から有効な物は、効果中のエフェクトではない

            _effectVfx.Add(vfx);
            VFXRenderer vfxRenderer = vfx.GetComponent<VFXRenderer>();
            if (vfxRenderer != null) _effectRenderers.Add(vfxRenderer);
        }

        _isAuraShown = false;
        _isEffectShown = false;
    }

    private void ShowAura(bool show)
    {
        if (show == _isAuraShown) return;
        _isAuraShown = show;
        if (_aura == null) return;

        if (show) _aura.Play();
        else _aura.Stop();
    }

    private void ShowEffect(bool show)
    {
        if (show == _isEffectShown) return;
        _isEffectShown = show;

        foreach (VFXRenderer vfxRenderer in _effectRenderers)
        {
            if (vfxRenderer != null) vfxRenderer.enabled = show;
        }
        foreach (VisualEffect vfx in _effectVfx)
        {
            if (vfx == null) continue;

            vfx.enabled = show;
            if (show) vfx.Reinit();   // 出すたびに、最初から再生する
        }
    }
}
