using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Core;

namespace SoriAmp.UI
{
    /// 불편한 점 보내기: 제목과 내용을 받아 이 앱의 GitHub 저장소에 이슈로 등록하는 창
    /// 문구는 Hossam 앱의 공통 규격을 따르며 Mac판과 같아야 함
    sealed class FeedbackPanel : PanelForm
    {
        sealed class CredentialStore : IFeedbackStore
        {
            const string Account = "feedback.github";
            public string Load() => Credential.Get(Account);
            public bool Save(string value) => Credential.Set(Account, value);
            public bool Delete() => Credential.Set(Account, null);
        }

        /// 창이 닫혀도 남아, 자격 증명 관리자를 쓸 수 없을 때의 로그인을 앱이 켜져 있는 동안 기억함
        static readonly FeedbackSender sender = new FeedbackSender(Path.Combine(Settings.Directory, "feedback-draft.json"),
            $"Hossam SoriAmp {AppUpdater.CurrentVersion} · {OsName()}", new CredentialStore());

        const int W = 540;
        static readonly (string Text, string Link)[] MaybeRegistered =
        {
            ("이미 등록됐을 수 있습니다. 다시 보내면 같은 이슈가 두 개 생길 수 있으니 먼저 ", null),
            ("이슈 목록", FeedbackGitHub.IssuesPage), ("을 확인하세요.", null),
        };

        /// 진행 중인 보내기
        FeedbackJob job;
        string loginUrl;

        readonly TextBox titleBox = new TextBox { Width = W - 6, MaxLength = FeedbackDraft.TitleLimit };
        readonly TextBox bodyBox = new TextBox { Width = W - 6, Height = 180, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, MaxLength = 0 };
        readonly TextBox codeBox = new TextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Width = 200, Font = new Font("Consolas", 18f, FontStyle.Bold) };
        readonly FlowLayoutPanel loginBox;
        readonly LinkLabel status = new LinkLabel { AutoSize = true, MaximumSize = new Size(W, 0), UseMnemonic = false, Margin = new Padding(3, 4, 3, 8) };
        readonly Label who = Lbl("", secondary: true);
        readonly Button signOut, close, send;

        public static new void Show() => Present("feedback", () => new FeedbackPanel());

        /// Windows 11도 10.0으로 답하고 빌드 번호로만 가려짐
        static string OsName()
        {
            int build = Environment.OSVersion.Version.Build;
            return $"Windows {(build >= 22000 ? "11" : "10")} (빌드 {build})";
        }

        static Label Note(string text, Color color) => new Label
        {
            Text = text, AutoSize = true, MaximumSize = new Size(W, 0), ForeColor = color, UseMnemonic = false, Margin = new Padding(3, 4, 3, 8),
        };

        static FlowLayoutPanel Stack() => new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0),
        };

        FeedbackPanel() : base("불편한 점 보내기", W + 34, 480)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            titleBox.SetCue("한 줄로 줄인 제목");
            loginBox = Stack();
            loginBox.Visible = false;
            loginBox.Controls.Add(Note("GitHub 로그인이 필요합니다. 브라우저에서 열린 페이지에 이 코드를 입력하고 허용하면 이어서 보냅니다.", SystemColors.ControlText));
            loginBox.Controls.Add(Row(codeBox, Btn("코드 복사", CopyCode), Btn("브라우저 다시 열기", OpenLogin)));
            signOut = Btn("로그아웃", SignOut);
            signOut.Visible = false;
            close = Btn("닫기", CloseOrCancel);
            send = Btn("전송", Send);
            var bottom = Row(who, signOut, close, send);
            bottom.Anchor = AnchorStyles.Right;
            var col = Stack();
            col.Padding = new Padding(14);
            col.Controls.AddRange(new Control[]
            {
                Note("이 앱의 GitHub 저장소에 공개 이슈로 등록됩니다. 제목과 내용, 보낸 GitHub 계정은 누구나 볼 수 있으니 비밀번호나 개인 정보는 적지 마세요.", SystemColors.ControlText),
                Lbl("제목", true), titleBox,
                Row(Lbl("내용", true), Lbl("무엇을 하다가 어떤 점이 불편했는지 적어 주세요.", secondary: true)), bodyBox,
                Note("함께 보내는 정보(이것뿐입니다): " + sender.About, SystemColors.GrayText), loginBox, status, bottom,
            });
            Controls.Add(col);
            CancelButton = close;
            status.LinkClicked += (s, e) => PreferencesWindow.OpenUrl((string)e.Link.LinkData);

            ShowDraft();
            titleBox.TextChanged += (s, e) => Edited();
            bodyBox.TextChanged += (s, e) => Edited();
            Say(sender.Draft.Uncertain
                ? new (string, string)[] { ("지난번에 보낸 글의 결과를 받지 못했습니다. ", null) }.Concat(MaybeRegistered).ToArray()
                : new (string, string)[0]);
            UpdateControls();
            CheckAccount();
        }

        // MARK: 화면 상태

        void ShowDraft()
        {
            var draft = sender.Draft;
            titleBox.Text = draft.Title;
            bodyBox.Text = draft.Body;
        }

        void Say(string text) => Say(new (string, string)[] { (text, null) });

        void Say((string Text, string Link)[] parts)
        {
            status.Links.Clear();
            status.Text = string.Concat(parts.Select(p => p.Text));
            // 글을 바꾸면 전체가 링크로 잡힐 수 있어 다시 비움
            status.Links.Clear();
            int at = 0;
            foreach (var (text, link) in parts)
            {
                if (link != null) status.Links.Add(at, text.Length, link);
                at += text.Length;
            }
            status.Visible = parts.Length > 0;
        }

        void UpdateControls()
        {
            bool busy = job != null;
            titleBox.ReadOnly = busy;
            bodyBox.ReadOnly = busy;
            signOut.Enabled = !busy;
            send.Enabled = !busy && titleBox.Text.Trim().Length > 0;
            close.Text = busy ? "취소" : "닫기";
        }

        void CheckAccount() => Background(sender.SignedIn, state =>
        {
            signOut.Visible = state != FeedbackSignedIn.No;
            who.Text = state == FeedbackSignedIn.No ? "GitHub 로그인 안 됨 (전송할 때 로그인)"
                : state == FeedbackSignedIn.Yes ? "GitHub 로그인됨" : "GitHub 로그인됨 (앱을 끄면 로그아웃)";
        });

        /// 네트워크와 자격 증명 관리자를 쓰는 일은 배경에서 하고, 창이 아직 있으면 결과를 화면에 냄
        void Background<T>(Func<T> work, Action<T> done) => ThreadPool.QueueUserWorkItem(_ =>
        {
            T result = work();
            UIThread.Post(() => { if (!IsDisposed) done(result); });
        });

        /// 앱이 갑자기 꺼져도 남도록 고칠 때마다 저장함
        void Edited()
        {
            if (job != null) return;
            sender.Write(titleBox.Text, bodyBox.Text);
            UpdateControls();
        }

        // MARK: 보내기

        void Send()
        {
            if (job != null || sender.Draft.Uncertain && !ConfirmAgain()) return;
            var mine = job = new FeedbackJob();
            UpdateControls();
            Say("GitHub 로그인을 확인하는 중…");
            // 취소한 뒤에 늦게 온 알림과 결과는 버림
            void Report(Action show) => UIThread.Post(() => { if (!IsDisposed && job == mine) show(); });
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var issue = sender.Send(mine, (code, url) => Report(() => ShowCode(code, url)), () => Report(ShowPosting));
                    Report(() => Sent(issue));
                }
                catch (FeedbackException e) { Report(() => NotSent(e.Kind, e.Message)); }
                // 예상하지 못한 오류 글에는 토큰이 섞일 수 있어 내용을 보이지 않음
                catch (Exception) { Report(() => NotSent(FeedbackError.Failed, "예상하지 못한 오류로 보내지 못했습니다.")); }
            });
        }

        void ShowCode(string code, string url)
        {
            loginBox.Visible = true;
            codeBox.Text = code;
            loginUrl = url;
            Say("브라우저에서 로그인을 마치기를 기다리는 중…");
            OpenLogin();
        }

        void ShowPosting()
        {
            loginBox.Visible = false;
            close.Enabled = false;  // 보내기 시작한 뒤에는 취소할 수 없음
            Say("GitHub에 보내는 중…");
        }

        void Sent(FeedbackIssue issue)
        {
            ShowDraft();
            EndJob();
            Say(new (string, string)[] { ("보냈습니다. ", null), ($"이슈 #{issue.Number} 보기", issue.Url) });
        }

        void NotSent(FeedbackError kind, string message)
        {
            EndJob();
            if (kind == FeedbackError.Unknown) Say(new (string, string)[] { (message + " ", null) }.Concat(MaybeRegistered).ToArray());
            else Say(message + "\n쓴 글은 그대로 있습니다.");
        }

        void EndJob()
        {
            job = null;
            loginBox.Visible = false;
            close.Enabled = true;
            UpdateControls();
            CheckAccount();
        }

        /// 앞서 보낸 글이 등록됐는지 모를 때, 그래도 다시 보낼지 물음
        bool ConfirmAgain()
        {
            using (var ask = new AgainForm())
            {
                switch (ask.ShowDialog(this))
                {
                    case DialogResult.Yes:
                        PreferencesWindow.OpenUrl(FeedbackGitHub.IssuesPage);
                        return false;
                    case DialogResult.Retry:
                        return true;
                    case DialogResult.No:
                        sender.Clear();
                        ShowDraft();
                        UpdateControls();
                        Say(new (string, string)[0]);
                        return false;
                    default:
                        return false;
                }
            }
        }

        /// MessageBox에는 단추를 넷 둘 수 없어 따로 만든 창
        sealed class AgainForm : PanelForm
        {
            public AgainForm() : base("불편한 점 보내기", W + 34, 140)
            {
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                AutoSize = true;
                AutoSizeMode = AutoSizeMode.GrowAndShrink;
                StartPosition = FormStartPosition.CenterParent;
                TopMost = WindowManager.Shared.AlwaysOnTop;
                var col = Stack();
                col.Padding = new Padding(14);
                col.Controls.Add(Lbl("앞서 보낸 글이 이미 등록됐을 수 있습니다.", true));
                col.Controls.Add(Note("다시 보내면 같은 이슈가 두 개 생길 수 있습니다. 이슈 목록에서 먼저 확인하세요.", SystemColors.ControlText));
                var list = Choice("이슈 목록 보기", DialogResult.Yes);
                var cancel = Choice("취소", DialogResult.Cancel);
                col.Controls.Add(Row(list, Choice("다시 보내기", DialogResult.Retry), Choice("등록됐으니 글 지우기", DialogResult.No), cancel));
                Controls.Add(col);
                AcceptButton = list;
                CancelButton = cancel;
            }

            Button Choice(string text, DialogResult result) => Btn(text, () => DialogResult = result);
        }

        // MARK: 로그인

        void OpenLogin() => PreferencesWindow.OpenUrl(loginUrl);

        void CopyCode()
        {
            try { Clipboard.SetText(codeBox.Text); }
            catch (System.Runtime.InteropServices.ExternalException) { return; }
            Say("코드를 복사했습니다. 브라우저에서 로그인을 마치기를 기다리는 중…");
        }

        void SignOut()
        {
            signOut.Enabled = false;
            Background(sender.SignOut, ok =>
            {
                UpdateControls();
                CheckAccount();
                Say(new (string, string)[]
                {
                    (ok ? "이 컴퓨터의 로그인 정보를 지웠습니다. " : "이 컴퓨터의 자격 증명 저장소에서 로그인 정보를 지우지 못했습니다. ", null),
                    ("앱에 준 허용까지 거두려면 ", null), ("GitHub 설정", FeedbackGitHub.RevokePage), ("에서 해제하세요.", null),
                });
            });
        }

        // MARK: 취소와 닫기

        void CloseOrCancel()
        {
            if (job == null) Close();
            else if (job.Cancel())
            {
                EndJob();
                Say("취소했습니다. 쓴 글은 그대로 있습니다.");
            }
        }

        /// 로그인까지는 취소하고 닫음. 등록 요청을 보내기 시작했으면 결과를 받을 때까지 닫지 않음
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (job != null && !job.Cancel() && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Say("이미 GitHub에 보내는 중입니다. 결과를 받은 뒤에 닫을 수 있습니다.");
            }
            base.OnFormClosing(e);
        }
    }
}
