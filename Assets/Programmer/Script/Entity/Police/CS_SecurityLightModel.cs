/* ================================================
 *
 * ================================================
 * 制作者：宇留野陸斗
 * ------------------------------------------------
 * 2026-12-04 | 初回作成
 * ================================================ */

using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ストリートライトのモデル(宙に浮くライトドローン)の見た目を動かすクラス
/// ・普段は青で笑顔。照らした時は赤と青に点滅し、点滅中と追跡中は警戒の顔になる
/// ・プロペラを回し、進む向き(追跡中は追う相手の方)を向く
/// </summary>
public class CS_SecurityLightModel : MonoBehaviour
{
    [Header("＝＝＝ 参照 ＝＝＝")]
    [SerializeField]
    private CS_SecurityLight _light = null;

    [SerializeField]
    [Tooltip("赤と青の切り替わりを合わせる、点滅のクラス(床の円盤についているもの)")]
    private CS_SecurityBlink _blink = null;

    [SerializeField]
    private GameObject _normalFace = null;

    [SerializeField]
    private GameObject _alertFace = null;

    [SerializeField]
    private Transform _propeller = null;

    [Header("＝＝＝ 色 ＝＝＝")]
    [SerializeField]
    [Tooltip("青の時のマテリアル(赤の時のマテリアルと、同じ順に並べる)")]
    private Material[] _normalMaterials = new Material[0];

    [SerializeField]
    [Tooltip("赤の時のマテリアル")]
    private Material[] _alertMaterials = new Material[0];

    [Header("＝＝＝ 動き ＝＝＝")]
    [SerializeField]
    [Tooltip("プロペラが回る速さ(度/秒)")]
    private float _propellerSpeed = 1440.0f;

    [SerializeField, Min(0f)]
    [Tooltip("向きを変える速さ(度/秒)")]
    private float _turnSpeed = 360.0f;

    // 色を入れ替える場所(見た目と、そのマテリアルの番号)と、色の番号
    private readonly List<(Renderer renderer, int slot, int color)> _colorSlots = new List<(Renderer, int, int)>();

    private Renderer _propellerRenderer = null;
    private Vector3 _previousPosition = Vector3.zero;
    private bool _isShowingRed = false;

    private void Awake()
    {
        CollectColorSlots();
        if (_propeller != null) _propellerRenderer = _propeller.GetComponentInChildren<Renderer>(true);
        SetFace(false);
        _previousPosition = transform.position;
    }

    private void LateUpdate()
    {
        bool isRed = _blink != null && _blink.isShowingAlert;
        if (isRed != _isShowingRed) SetColor(isRed);

        SetFace((_blink != null && _blink.isFlashing) || (_light != null && _light.isChasing));
        // プロペラは、画面に映っている時だけ回す
        if (_propeller != null && (_propellerRenderer == null || _propellerRenderer.isVisible)) _propeller.Rotate(Vector3.up, _propellerSpeed * Time.deltaTime, Space.World);
        Turn();
    }

    // 青のマテリアルを使っている場所を覚える
    private void CollectColorSlots()
    {
        foreach (Renderer target in GetComponentsInChildren<Renderer>(true))
        {
            Material[] materials = target.sharedMaterials;
            for (int slot = 0; slot < materials.Length; slot++)
            {
                int color = System.Array.IndexOf(_normalMaterials, materials[slot]);
                if (color >= 0 && color < _alertMaterials.Length) _colorSlots.Add((target, slot, color));
            }
        }
    }

    private void SetColor(bool isRed)
    {
        _isShowingRed = isRed;
        foreach ((Renderer target, int slot, int color) in _colorSlots)
        {
            Material[] materials = target.sharedMaterials;
            materials[slot] = isRed ? _alertMaterials[color] : _normalMaterials[color];
            target.sharedMaterials = materials;
        }
    }

    private void SetFace(bool isAlert)
    {
        if (_normalFace != null && _normalFace.activeSelf == isAlert) _normalFace.SetActive(!isAlert);
        if (_alertFace != null && _alertFace.activeSelf != isAlert) _alertFace.SetActive(isAlert);
    }

    // 動いた向きへ、少しずつ向きを変える(止まっている時は、そのまま)
    private void Turn()
    {
        Vector3 movement = transform.position - _previousPosition;
        _previousPosition = transform.position;
        movement.y = 0.0f;
        if (movement.sqrMagnitude < 0.000001f) return;

        Quaternion target = Quaternion.LookRotation(movement);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, _turnSpeed * Time.deltaTime);
    }
}
