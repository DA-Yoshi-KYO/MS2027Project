using UnityEngine;
using UnityEngine.InputSystem;

/*
 * SoundTestシーンで、ゲームの中で起こしにくいSEを、キーで鳴らして確かめるためのクラス
 * (ケアパッケージ・イベント発生の告知・キルログ・時間の告知)
 *
 * 制作者：　中出峻輔
 */

// ========================================
/*
 * メモ
 * ・テストシーン専用。本番のシーンには置かない
 * ・F1〜F4キーで、それぞれのSEをCS_SoundManagerから鳴らす(設定はSEのデータベースのものを使う)
 *   F1: ケアパッケージ(EventCarePackage)… 3Dの音なので、プレイヤーの少し前で鳴らす
 *   F2: イベント発生の告知(EventAnnouncement)
 *   F3: キルログ(EventKillLog)
 *   F4: 時間の告知(EventTimeAnnouncement)
 * ・CS_NotificationControllerがシーンにあれば、告知・キルログはその通知を出す(SEも通知と一緒に鳴る)
 *   無ければ、SEだけを鳴らす
 * ・画面の左上に、キーの一覧を出す
 */
// ========================================

public class CS_SoundTestKeys : MonoBehaviour
{
    [SerializeField]
    [Tooltip("ケアパッケージの音を鳴らす位置の、プレイヤー(カメラ)からの前方向の距離(m)")]
    private float _carePackageDistance = 5f;

    [SerializeField]
    [Tooltip("画面にキーの一覧を出すか")]
    private bool _showHelp = true;

    private CS_NotificationController _notification;

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || CS_SoundManager.instance == null) return;

        if (keyboard.f1Key.wasPressedThisFrame) PlayCarePackage();
        if (keyboard.f2Key.wasPressedThisFrame) PlayEventAnnouncement();
        if (keyboard.f3Key.wasPressedThisFrame) PlayKillLog();
        if (keyboard.f4Key.wasPressedThisFrame) PlayTimeAnnouncement();
    }

    private void PlayCarePackage()
    {
        Transform view = Camera.main != null ? Camera.main.transform : transform;
        Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up).normalized;
        CS_SoundManager.instance.PlaySe(CSE_SeId.EventCarePackage, view.position + forward * _carePackageDistance);
    }

    private void PlayEventAnnouncement()
    {
        if (TryGetNotification(out CS_NotificationController notification)) notification.ShowEvent("イベントが発生しました！(テスト)");
        else CS_SoundManager.instance.PlaySe(CSE_SeId.EventAnnouncement);
    }

    private void PlayKillLog()
    {
        if (TryGetNotification(out CS_NotificationController notification)) notification.ShowKill("Player2");
        else CS_SoundManager.instance.PlaySe(CSE_SeId.EventKillLog);
    }

    private void PlayTimeAnnouncement()
    {
        if (TryGetNotification(out CS_NotificationController notification)) notification.ShowTimeAlert("残り1分！(テスト)");
        else CS_SoundManager.instance.PlaySe(CSE_SeId.EventTimeAnnouncement);
    }

    // シーンの通知を探す(見つからなければfalse)
    private bool TryGetNotification(out CS_NotificationController notification)
    {
        if (_notification == null) _notification = FindFirstObjectByType<CS_NotificationController>();
        notification = _notification;
        return notification != null;
    }

    private void OnGUI()
    {
        if (!_showHelp) return;

        GUI.Label(new Rect(10f, 10f, 400f, 90f),
            "サウンドテスト\nF1: ケアパッケージ\nF2: イベント発生の告知\nF3: キルログ\nF4: 時間の告知");
    }
}
