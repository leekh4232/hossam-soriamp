using System.Drawing;
using System.Windows.Forms;

namespace SoriAmp.UI
{
    /// 알림 영역(트레이) 아이콘. 메인 창을 닫아도 여기 남아 재생을 이어 감
    static class TrayIcon
    {
        static NotifyIcon icon;

        public static void Setup()
        {
            icon = new NotifyIcon
            {
                Icon = Program.AppIcon ?? SystemIcons.Application,
                Text = "Hossam SoriAmp",
                ContextMenuStrip = Menus.TrayMenu(),
                Visible = true,
            };
            // 왼쪽 클릭: 숨긴 창을 다시 열고 앞으로 가져옴
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) WindowManager.Shared.BringAllToFront(); };
            PlayerController.Shared.Changed += UpdateText;
            UpdateText();
        }

        static void UpdateText()
        {
            if (icon == null) return;
            var c = PlayerController.Shared;
            string text = c.CurrentTrack is Core.Track t ? (c.IsPlaying ? "▶ " : "") + t.DisplayTitle : "Hossam SoriAmp";
            // .NET Framework의 NotifyIcon.Text는 63자를 넘으면 예외를 냄
            if (text.Length > 63) text = Core.Util.Cut(text, 62) + "…";
            if (icon.Text != text) icon.Text = text;
        }

        /// 처음 트레이로 숨길 때 한 번만, 앱이 아직 켜져 있다고 알림
        public static void ShowHintOnce()
        {
            if (icon == null || Settings.GetBool("trayHintShown")) return;
            Settings.Set("trayHintShown", true);
            icon.ShowBalloonTip(4000, "Hossam SoriAmp는 트레이에서 계속 실행 중",
                "아이콘을 누르면 창이 다시 열립니다. 끝내려면 아이콘을 오른쪽 클릭해 [종료]를 누르세요.", ToolTipIcon.Info);
        }

        /// 끝낼 때 지움. 그대로 두면 프로세스가 끝난 뒤에도 마우스를 올릴 때까지 아이콘이 남음
        public static void Remove()
        {
            if (icon == null) return;
            icon.Visible = false;
            icon.Dispose();
            icon = null;
        }
    }
}
