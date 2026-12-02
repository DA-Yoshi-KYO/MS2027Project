using System;
using System.Collections.Generic;
using UnityEngine;

/*
 * プレイヤーの見た目(モデル・モーション・マテリアル)を、使っているプレイアブルキャラクター(CSO_PlayableCharacter)に合わせるクラス
 * キャラクターが変わった時に、モデルを差し替え、Animator Controllerとマテリアルを付け替える
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・設定はキャラクターごとのデータ(CSO_PlayableCharacter)の「見た目」。プランナーは「Tools → プレイヤー調整」のキャラクターのタブで変える
 * ・Player.prefabに入っているモデル(CS_PlayerVisualのAnimatorが付いたもの)を「元のモデル」とする
 *   キャラクターにモデル(_modelPrefab)があれば、元のモデルと同じ場所(親・位置・向き・大きさ)に作って入れ替え、元のモデルは隠しておく
 *   モデルが無いキャラクターに戻った時は、作ったモデルを消して元のモデルを出す
 * ・モーション: キャラクターのAnimator Controllerを付ける。無ければ元のモデルに設定されていたもの
 * ・マテリアル: キャラクターの差し替え(_materialSwaps)の「元」と同じマテリアルを「差し替え後」にする
 *   元のモデルを使う時は、先に元のマテリアルへ戻してから差し替える(キャラクターを何度変えても混ざらないように)
 * ・差し替えた後、Animator・Rendererを持っている部品(CS_PlayerVisual・CS_PlayerOpticalCamoVisual)へ新しいモデルを渡す
 *   他の部品(奇襲・パリーの演出など)は、使う時にその都度子からAnimatorを探すので、そのままでよい
 * ・キャラクターの番号は全員に同期されている(CS_PlayerCharacter)ので、各マシンが自分で差し替える(通信はしない)
 */
// ========================================

[RequireComponent(typeof(CS_PlayerCharacter))]
public class CS_PlayerCharacterVisual : MonoBehaviour
{
    private CS_PlayerCharacter _character;
    private CS_PlayerVisual _visual;
    private CS_PlayerOpticalCamoVisual _camo;

    private Animator _originalAnimator;                         // Player.prefabに入っているモデルのAnimator
    private RuntimeAnimatorController _originalController;      // そのAnimator Controller
    private readonly Dictionary<Renderer, Material[]> _originalMaterials = new Dictionary<Renderer, Material[]>();

    private GameObject _appliedPrefab;     // 今使っているキャラクターのモデルのプレハブ(元のモデルならnull)
    private GameObject _spawnedModel;      // 作ったモデル(元のモデルを使っている時はnull)
    private Animator _currentAnimator;
    private CSO_PlayableCharacter _appliedCharacter;
    private bool _hasApplied;

    public Animator currentAnimator => _currentAnimator != null ? _currentAnimator : _originalAnimator;   // 今の見た目のAnimator

    public event Action<Animator> onModelChanged;   // モデルを差し替えた時(新しいAnimator)

    private void Awake()
    {
        _character = GetComponent<CS_PlayerCharacter>();
        _visual = GetComponent<CS_PlayerVisual>();
        _camo = GetComponent<CS_PlayerOpticalCamoVisual>();

        _originalAnimator = _visual != null && _visual.animator != null ? _visual.animator : GetComponentInChildren<Animator>(true);
        if (_originalAnimator == null) return;

        _originalController = _originalAnimator.runtimeAnimatorController;
        foreach (Renderer target in _originalAnimator.GetComponentsInChildren<Renderer>(true))
        {
            _originalMaterials[target] = target.sharedMaterials;
        }
    }

    private void OnEnable()
    {
        _character.onCharacterChanged += Apply;
    }

    private void OnDisable()
    {
        _character.onCharacterChanged -= Apply;
    }

    private void Start()
    {
        // まだ差し替えていなければ、今のキャラクターに合わせる(キャラクターが変わった通知が先に来ていれば、それで済んでいる)
        if (!_hasApplied) Apply(_character.currentCharacter);
    }

    // キャラクターの見た目にする
    private void Apply(CSO_PlayableCharacter character)
    {
        if (_originalAnimator == null) return;
        if (_hasApplied && character == _appliedCharacter) return;

        _hasApplied = true;
        _appliedCharacter = character;

        SwapModel(character != null ? character.modelPrefab : null);

        Animator animator = currentAnimator;
        animator.runtimeAnimatorController = character != null && character.animatorController != null ? character.animatorController : _originalController;
        animator.applyRootMotion = false;
        SwapMaterials(animator, character != null ? character.materialSwaps : null);

        if (_visual != null) _visual.SetModel(animator);
        if (_camo != null) _camo.SetModelRoot(animator.transform);
        onModelChanged?.Invoke(animator);
    }

    // モデルを入れ替える(prefabがnullなら元のモデルに戻す)
    private void SwapModel(GameObject prefab)
    {
        if (prefab == _appliedPrefab) return;

        _appliedPrefab = prefab;
        if (_spawnedModel != null) Destroy(_spawnedModel);
        _spawnedModel = null;
        _currentAnimator = null;

        Transform original = _originalAnimator.transform;
        if (prefab == null)
        {
            original.gameObject.SetActive(true);
            return;
        }

        _spawnedModel = Instantiate(prefab, original.parent);
        _spawnedModel.name = original.name;
        _spawnedModel.transform.SetLocalPositionAndRotation(original.localPosition, original.localRotation);
        _spawnedModel.transform.localScale = original.localScale;
        _currentAnimator = _spawnedModel.GetComponentInChildren<Animator>(true);
        if (_currentAnimator == null)
        {
            // Animatorが無いモデルは使えないので、元のモデルのままにする
            Debug.LogWarning($"[CS_PlayerCharacterVisual] {prefab.name} にAnimatorがありません。元のモデルを使います", prefab);
            Destroy(_spawnedModel);
            _spawnedModel = null;
            _appliedPrefab = null;
            original.gameObject.SetActive(true);
            return;
        }

        original.gameObject.SetActive(false);
    }

    // マテリアルを差し替える。元のモデルなら、先に元のマテリアルへ戻す
    private void SwapMaterials(Animator animator, CSO_PlayableCharacter.MaterialSwap[] swaps)
    {
        foreach (Renderer target in animator.GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = _originalMaterials.TryGetValue(target, out Material[] original) ? (Material[])original.Clone() : target.sharedMaterials;
            if (swaps != null)
            {
                for (int i = 0; i < materials.Length; i++)
                {
                    foreach (CSO_PlayableCharacter.MaterialSwap swap in swaps)
                    {
                        if (swap.source != null && swap.replacement != null && materials[i] == swap.source) materials[i] = swap.replacement;
                    }
                }
            }
            target.sharedMaterials = materials;
        }
    }
}
