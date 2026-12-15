using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/*
 * プレイヤーの武器(鎌)が地面にめり込んで見えないよう、めり込んだ部分を地面より手前に描かせるクラス
 * 接地している間、モデルの中で武器のマテリアルが付いているRendererを探し、足元の高さと一緒にカスタムパス(CS_WeaponOverGroundPass)に渡す
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・対象は「Weapon Materials」のマテリアルが付いているRenderer(サブメッシュ)。元のマテリアル・Rendererには触らない
 *   並び順が描き直す順(アウトラインを先、本体を後にする。本体がアウトラインより手前に残るように)
 *   光学迷彩などでマテリアルが差し替わっている間は、対象のマテリアルが見つからないので描き直さない
 * ・地面は「足元(コライダーの一番下)の高さの水平面より下」とみなす。地面より手前にある物(壁・敵・他のキャラなど)に隠れている部分は隠れたまま
 *   空中では足元の下は地面ではないので、接地している間(CS_Player.isGrounded)だけ渡す
 * ・CS_Playerが無い所(タイトル画面のキャラなど)でも使える。その時は常に接地しているとみなす
 *   足元の高さは、コライダーがあればその一番下、無ければこのオブジェクトの高さ
 * ・どのプレイヤーの武器も描き直す(他人のプレイヤーも同じように見えるように)。見た目だけなので通信はしない
 * ・描き直すためのCustomPassVolume(全体適用)は、最初に動き始めたプレイヤーが実行時に1つだけ作り、全員が止まったら消す
 *   シーン・プレハブには何も置かない
 * ・Rendererは毎フレーム探さず、モデルが差し替わった時(CS_PlayerCharacterVisual.onModelChanged)に探し直す
 *   武器かどうかは、毎フレーム今のマテリアルで決める(光学迷彩などでマテリアルが差し替わることがあるため)
 */
// ========================================

public class CS_PlayerWeaponOverGround : MonoBehaviour
{
    // モデルの部品1つ分(Renderer + サブメッシュ)。武器かどうかは毎フレーム、今のマテリアルで決める
    private struct MeshPart
    {
        public Renderer renderer;
        public int subMeshIndex;
    }

    [Header("武器のマテリアル(描き直す順。アウトラインを先、本体を後)")]
    [SerializeField] private Material[] _weaponMaterials;

    [Header("描き直し")]
    [SerializeField] private Shader _overGroundShader;                    // SH_WeaponOverGround
    [SerializeField, Min(0f)] private float _groundMargin = 0.1f;         // 地面とみなす厚み(m)。足元の面よりこれだけ上にある物までは地面とみなす

    private static GameObject s_passVolumeObject;   // カスタムパスを載せるオブジェクト(全プレイヤーで1つ)
    private static int s_activeCount;               // 動いているプレイヤーの数

    private CS_Player _player;
    private CS_PlayerCharacterVisual _characterVisual;
    private Collider _collider;
    private readonly List<MeshPart> _parts = new List<MeshPart>();
    private readonly List<Material> _materialBuffer = new List<Material>();   // サブメッシュのマテリアルを調べる用(使い回す)
    private bool _partsDirty = true;
    private System.Predicate<CS_WeaponOverGroundPass.Target> _isMyTarget;   // 自分が入れた分か(毎フレーム作らないよう使い回す)

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _characterVisual = GetComponent<CS_PlayerCharacterVisual>();
        _collider = GetComponent<Collider>();
        _isMyTarget = target => target.renderer == null || target.renderer.transform.IsChildOf(transform);
    }

    private void OnEnable()
    {
        s_activeCount++;
        _partsDirty = true;
        if (_characterVisual != null) _characterVisual.onModelChanged += OnModelChanged;
    }

    private void OnDisable()
    {
        if (_characterVisual != null) _characterVisual.onModelChanged -= OnModelChanged;
        RemoveMyTargets();

        s_activeCount--;
        if (s_activeCount <= 0)
        {
            s_activeCount = 0;
            CS_WeaponOverGroundPass.targets.Clear();
            if (s_passVolumeObject != null) Destroy(s_passVolumeObject);
            s_passVolumeObject = null;
        }
    }

    private void LateUpdate()
    {
        EnsurePass();
        RemoveMyTargets();

        if (_player != null && !_player.isGrounded) return;   // 空中では足元の下は地面ではない

        if (_partsDirty) FindParts();

        float groundHeight = _collider != null ? _collider.bounds.min.y : transform.position.y;
        foreach (MeshPart part in _parts)
        {
            if (part.renderer == null || !part.renderer.isVisible) continue;

            // 武器のマテリアルが付いている部品だけ(光学迷彩などで差し替わっている間は描き直さない)
            part.renderer.GetSharedMaterials(_materialBuffer);
            if (part.subMeshIndex >= _materialBuffer.Count) continue;
            Material material = _materialBuffer[part.subMeshIndex];
            int order = IndexOfWeaponMaterial(material);
            if (order < 0) continue;

            CS_WeaponOverGroundPass.targets.Add(new CS_WeaponOverGroundPass.Target
            {
                renderer = part.renderer,
                subMeshIndex = part.subMeshIndex,
                material = material,
                groundHeight = groundHeight,
                order = order,
            });
        }
    }

    // カスタムパスを載せたCustomPassVolumeを作る(全プレイヤーで1回だけ)
    private void EnsurePass()
    {
        CS_WeaponOverGroundPass.shader = _overGroundShader;
        CS_WeaponOverGroundPass.groundMargin = _groundMargin;

        if (s_passVolumeObject != null) return;

        s_passVolumeObject = new GameObject("WeaponOverGroundPass");
        CustomPassVolume volume = s_passVolumeObject.AddComponent<CustomPassVolume>();
        volume.isGlobal = true;
        volume.injectionPoint = CustomPassInjectionPoint.AfterOpaqueAndSky;
        volume.AddPassOfType<CS_WeaponOverGroundPass>();
    }

    private void OnModelChanged(Animator animator)
    {
        _partsDirty = true;
    }

    // モデルの部品(MeshRenderer・SkinnedMeshRendererのサブメッシュ)を集める
    private void FindParts()
    {
        _partsDirty = false;
        _parts.Clear();
        if (_weaponMaterials == null || _weaponMaterials.Length == 0) return;

        foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
        {
            if (!(renderer is SkinnedMeshRenderer) && !(renderer is MeshRenderer)) continue;

            renderer.GetSharedMaterials(_materialBuffer);
            for (int i = 0; i < _materialBuffer.Count; i++)
            {
                _parts.Add(new MeshPart { renderer = renderer, subMeshIndex = i });
            }
        }
    }

    private int IndexOfWeaponMaterial(Material material)
    {
        if (material == null) return -1;
        return System.Array.IndexOf(_weaponMaterials, material);
    }

    // 前のフレームに自分が入れた分を消す
    private void RemoveMyTargets()
    {
        CS_WeaponOverGroundPass.targets.RemoveAll(_isMyTarget);
    }
}
