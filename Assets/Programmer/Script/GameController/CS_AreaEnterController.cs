using System;
using UnityEngine;

/*
 * ソロで、今攻略中のエリアの入口(タワー屋上の縁の壁)だけを開けるクラス
 * 仕様はConfluence「ゲームループ」(エリアの攻略順・エリアクリア後はタワー上に戻される)。Issue #591
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・置き方: Field_Solo1 の AreaWalls に1つだけ置き、エリアと入口(AreaWall○○ > Enter)の組をInspectorで入れる
 * ・入口は、閉じている時だけ有効にする(板と当たり判定がまとめて出たり消えたりする)
 * ・今のエリア(CS_SoloAreaProgression.currentArea)の入口だけ開け、他は閉じる
 * ・自分のプレイヤーがタワーへ運ばれている間(CS_PlayerTowerCarry.isCarrying)は、全部閉じる
 *   運ぶ間は当たり判定を無視して動くので、閉じていても運べる
 * ・全エリアが決着した後は、全部閉じる
 * ・タワーの屋上には壁を置かないので、屋上は自由に移動できる
 */
// ========================================

public class CS_AreaEnterController : MonoBehaviour
{
    // エリアと、その入口の組
    [Serializable]
    private class Entry
    {
        [SerializeField] private CS_CrimeArea _area;
        [SerializeField] private GameObject _enter;

        public CS_CrimeArea area => _area;
        public GameObject enter => _enter;
    }

    [SerializeField]
    [Tooltip("エリアと、その入口(閉じている時に有効になるオブジェクト)")]
    private Entry[] _entries = new Entry[0];

    private CS_Player _player;                 // 覚えておいた自分のプレイヤー
    private CS_PlayerTowerCarry _carry;        // 自分のプレイヤーの運搬

    private void Update()
    {
        CS_SoloAreaProgression progression = CS_SoloAreaProgression.instance;
        if (progression == null) return;

        CS_CrimeArea openArea = IsCarrying() ? null : progression.currentArea;
        foreach (Entry entry in _entries)
        {
            SetClosed(entry.enter, openArea == null || entry.area != openArea);
        }
    }

    // 自分のプレイヤーがタワーへ運ばれている間か
    private bool IsCarrying()
    {
        // プレイヤーは後から出てくるので、変わった時だけ運搬のコンポーネントを取り直す
        if (_player != CS_Player.localPlayer)
        {
            _player = CS_Player.localPlayer;
            _carry = _player != null ? _player.GetComponent<CS_PlayerTowerCarry>() : null;
        }
        return _carry != null && _carry.isCarrying;
    }

    private static void SetClosed(GameObject enter, bool isClosed)
    {
        if (enter != null && enter.activeSelf != isClosed) enter.SetActive(isClosed);
    }
}
