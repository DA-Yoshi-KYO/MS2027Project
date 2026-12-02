using UnityEngine;

/*
 * ソロの終了条件の判定(全エリアの犯罪を止める)
 *
 * 制作者：　吉田京志郎
 */

// ========================================
/*
 * メモ
 * ・置き方: Field_Solo1 の中(CS_SoloAreaProgressionの隣)に1つだけ置く。マルチでは無効なので何もしない
 * ・終了条件
 *   全エリアが決着(CS_SoloAreaProgression。悪人を全員倒す か 制限時間が切れる)したら終了
 *   ゲーム全体の時間切れ(CS_TimerControllerから受ける) → 終了
 * ・終わり方(CSE_SoloEndReason)
 *   全エリアを守れた → AllCleared
 *   一部だけ守れた(残りは時間切れ) → TimeUp
 *   1つも守れなかった → CrimeCompleted(失敗)
 *   ゲーム全体の時間切れ → TimeUp
 * ・終了する時に、エリアごとの結果(守れたか・かかった秒数)、終わり方、守れたエリア数、食い止めた率をCS_ResultDataStoreへ保存する(リザルトが使う)
 *   時間切れはタイマーが結果の保存とリザルトへの遷移をするので、ここでは保存だけ行う
 *   それ以外はCS_TimerController.FinishNowで、今すぐ結果を保存してリザルトへ遷移する
 * ・食い止めた率 = 倒した悪人の合計 ÷ 出した悪人の合計(CS_SoloAreaProgression.totalDefeatedRate)
 * ・犯罪完遂ゲージはソロでは使わない(エリアごとの制限時間に置き換えた)
 */
// ========================================

public class CS_SoloGameJudge : MonoBehaviour
{
    private CS_SoloAreaProgression _progression;
    private CS_TimerController _timer;
    private bool _isEnded;

    private void Start()
    {
        _progression = CS_SoloAreaProgression.instance;
        if (_progression == null)
        {
            Debug.LogWarning("CS_SoloGameJudge: CS_SoloAreaProgression が見つからないため、判定しません", this);
            return;
        }

        _timer = FindAnyObjectByType<CS_TimerController>();
        _progression.onAllAreasResolved += HandleAllAreasResolved;
        if (_timer != null) _timer.onTimeUp += HandleTimeUp;
    }

    private void OnDestroy()
    {
        if (_progression != null) _progression.onAllAreasResolved -= HandleAllAreasResolved;
        if (_timer != null) _timer.onTimeUp -= HandleTimeUp;
    }

    // 全エリアが決着した時
    private void HandleAllAreasResolved()
    {
        End(GetResolvedReason(), true);
    }

    // 全エリアが決着した時の終わり方(守れたエリアの数で決める)
    private CSE_SoloEndReason GetResolvedReason()
    {
        if (_progression.clearedCount == 0) return CSE_SoloEndReason.CrimeCompleted;
        if (_progression.clearedCount < _progression.areaCount) return CSE_SoloEndReason.TimeUp;
        return CSE_SoloEndReason.AllCleared;
    }

    private void HandleTimeUp()
    {
        End(CSE_SoloEndReason.TimeUp, false);
    }

    // 結果を保存する。finishNow: 今すぐリザルトへ進めるか(時間切れはタイマーが進めるのでfalse)
    private void End(CSE_SoloEndReason reason, bool finishNow)
    {
        if (_isEnded) return;
        _isEnded = true;

        CS_ResultDataStore.SaveSoloResult(new CS_SoloAreaResult(
            reason,
            _progression.clearedCount,
            _progression.areaCount,
            _progression.totalDefeatedRate,
            CollectAreaTimes()));
        if (finishNow && _timer != null) _timer.FinishNow();
    }

    // エリアごとの結果(守れたか・かかった秒数・制限時間)を、攻略順に集める
    private CS_SoloAreaTime[] CollectAreaTimes()
    {
        CS_SoloAreaTime[] times = new CS_SoloAreaTime[_progression.areaCount];
        for (int i = 0; i < times.Length; i++)
        {
            times[i] = new CS_SoloAreaTime(_progression.IsAreaProtected(i), _progression.GetAreaSeconds(i), _progression.GetTimeLimit(i));
        }
        return times;
    }
}
