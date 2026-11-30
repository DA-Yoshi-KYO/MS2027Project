using Unity.Netcode;
using UnityEngine;

/*
 * 必殺技を使った瞬間に、キャラクターの必殺技のムービー(Timeline)を流すクラス
 * ムービーはキャラクターごとのデータ(CSO_PlayableCharacter.specialMovie)。プレイヤー調整のウィンドウで設定する
 *
 * 制作者：　秋野翔太
 */

// ========================================
/*
 * メモ
 * ・使った本人の画面だけで流す(自分のプレイヤー(CS_Player.isLocalPlayer)のみ。通信はしない)
 * ・流すタイミング: 必殺技のボタンを押して必殺技が始まった瞬間
 *   攻撃する必殺技はCS_PlayerSpecialAttack.onSpecialStarted、効果だけの必殺技はonEffectOnlyUsed(どちらも本人の手元で出る)
 * ・ソロ(オフライン)では、流している間ゲームの時間を止める(Time.timeScale = 0)。終わったら元に戻す
 *   マルチ(オンライン)では止めない(他の人のゲームが止まってしまうため)。ムービーの間もゲームは進む
 * ・流している途中にもう一度使っても、重ねて流さない
 * ・ムービーの再生はCS_TimelineMovie(ムービーのカメラが手前に描く・UIを隠す・時間の速さの影響を受けない)
 */
// ========================================

[RequireComponent(typeof(CS_Player))]
public class CS_PlayerSpecialMovie : MonoBehaviour
{
    private CS_Player _player;
    private CS_PlayerSpecialAttack _special;
    private CS_PlayerCharacter _character;

    private CS_TimelineMovie _movie;
    private bool _isPausing;
    private float _pausedTimeScale = 1f;

    public bool isPlaying => _movie != null;   // 必殺技のムービーを流している間か

    private void Awake()
    {
        _player = GetComponent<CS_Player>();
        _special = GetComponent<CS_PlayerSpecialAttack>();
        _character = GetComponent<CS_PlayerCharacter>();
    }

    private void OnEnable()
    {
        if (_special == null) return;

        _special.onSpecialStarted += HandleSpecialUsed;
        _special.onEffectOnlyUsed += HandleSpecialUsed;
    }

    private void OnDisable()
    {
        if (_special != null)
        {
            _special.onSpecialStarted -= HandleSpecialUsed;
            _special.onEffectOnlyUsed -= HandleSpecialUsed;
        }
        Stop();
    }

    private void HandleSpecialUsed()
    {
        if (!_player.isLocalPlayer || _movie != null) return;

        GameObject prefab = _character != null && _character.currentCharacter != null ? _character.currentCharacter.specialMovie : null;
        if (prefab == null) return;

        _movie = Instantiate(prefab).GetComponent<CS_TimelineMovie>();
        if (_movie == null)
        {
            Debug.LogWarning("[CS_PlayerSpecialMovie] 必殺技のムービーのプレハブにCS_TimelineMovieがありません", prefab);
            return;
        }

        if (!IsOnline()) PauseGame();
        _movie.Play(Stop);
    }

    // ムービーを消し、止めていたゲームの時間を戻す
    private void Stop()
    {
        if (_movie != null) Destroy(_movie.gameObject);
        _movie = null;
        ResumeGame();
    }

    private void PauseGame()
    {
        if (_isPausing) return;

        _isPausing = true;
        _pausedTimeScale = Time.timeScale;
        Time.timeScale = 0f;
    }

    private void ResumeGame()
    {
        if (!_isPausing) return;

        _isPausing = false;
        Time.timeScale = _pausedTimeScale;
    }

    // NetworkManagerが動いているか(マルチか)
    private static bool IsOnline()
    {
        return NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;
    }
}
