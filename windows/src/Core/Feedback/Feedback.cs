using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace SoriAmp.Core
{
    // 「불편한 점 보내기」: GitHub에 로그인해 이 앱의 저장소에 이슈를 등록함
    // Hossam 앱의 공통 규격(hossam-repo-sync의 docs/feedback-spec.md)을 따름
    // Mac판 mac/Sources/SoriAmpCore/Feedback과 문구·순서가 같아야 함

    public enum FeedbackError
    {
        // 등록되지 않은 것이 확실함
        Failed,
        // 로그인 서버에 닿지 못했거나 서버가 잠시 답하지 못함. 등록되지 않은 것이 확실함
        Unreachable,
        // 토큰이 더는 통하지 않음(HTTP 401)
        Unauthorized,
        // 보냈지만 등록됐는지 모름. 저절로 다시 보내면 안 됨
        Unknown,
        Canceled,
    }

    public sealed class FeedbackException : Exception
    {
        public readonly FeedbackError Kind;

        public FeedbackException(FeedbackError kind, string message) : base(message) { Kind = kind; }

        public static FeedbackException Failed(string message) => new FeedbackException(FeedbackError.Failed, message);
        public static FeedbackException Unauthorized() =>
            new FeedbackException(FeedbackError.Unauthorized, "GitHub이 로그인을 받지 않았습니다. 로그아웃한 뒤 다시 보내세요.");
        public static FeedbackException Unknown() =>
            new FeedbackException(FeedbackError.Unknown, "GitHub의 응답을 받지 못해 등록됐는지 알 수 없습니다.");
        public static FeedbackException Canceled() => new FeedbackException(FeedbackError.Canceled, "취소했습니다.");
    }

    public sealed class FeedbackIssue
    {
        public readonly long Number;
        public readonly string Url;
        public FeedbackIssue(long number, string url) { Number = number; Url = url; }
    }

    // 쓰던 글
    public struct FeedbackDraft
    {
        public const int TitleLimit = 256;

        public string Title, Body;
        // 보냈지만 등록됐는지 모르는 글
        public bool Uncertain;

        public FeedbackDraft(string title, string body, bool uncertain) { Title = title; Body = body; Uncertain = uncertain; }
        public override string ToString() => $"{Title} / {Body} / {Uncertain}";
    }

    // 보내기 한 번의 취소와 전송. 둘이 겹쳐도 잠금 하나로 판단해 하나만 일어남
    public sealed class FeedbackJob
    {
        enum State { Open, Posting, Canceled }

        readonly object sync = new object();
        State state = State.Open;
        // 시험에서만 씀: 기다리는 대신 몇 초인지 넘김
        internal Action<int> OnWait;

        // 이미 보내기 시작했으면 false
        public bool Cancel()
        {
            lock (sync)
            {
                if (state == State.Posting) return false;
                state = State.Canceled;
                Monitor.PulseAll(sync);
                return true;
            }
        }

        internal void Check()
        {
            lock (sync) if (state == State.Canceled) throw FeedbackException.Canceled();
        }

        internal void StartPost()
        {
            lock (sync)
            {
                Check();
                state = State.Posting;
            }
        }

        // 등록되지 않은 것이 확실해 다시 취소할 수 있게 함
        internal void EndPost()
        {
            lock (sync) state = State.Open;
        }

        internal void Wait(int seconds)
        {
            if (OnWait != null) OnWait(seconds);
            else
            {
                var until = DateTime.UtcNow.AddSeconds(seconds);
                lock (sync)
                    while (state != State.Canceled && until - DateTime.UtcNow is TimeSpan left && left > TimeSpan.Zero)
                        Monitor.Wait(sync, left);
            }
            Check();
        }
    }

    // 쓰던 글을 지키고 이슈로 등록함. 앱에 하나만 두고 창이 닫혀도 남김
    public sealed class FeedbackSender
    {
        // 함께 보내는 정보
        public readonly string About;
        readonly string file;
        readonly FeedbackGitHub github;
        readonly FeedbackAccount account;
        readonly object sync = new object();
        FeedbackDraft current;

        public FeedbackSender(string file, string about, IFeedbackStore store) : this(file, about, store, new FeedbackGitHub()) { }

        internal FeedbackSender(string file, string about, IFeedbackStore store, FeedbackGitHub github)
        {
            this.file = file;
            About = about;
            this.github = github;
            account = new FeedbackAccount(store);
            current = Read(file);
        }

        // 자격 증명 저장소를 읽으므로 화면 스레드에서 부르지 않음
        public FeedbackSignedIn SignedIn() => account.SignedIn();
        // 이 컴퓨터의 로그인 정보를 지움. 저장소에서 지우지 못하면 false
        public bool SignOut() => account.SignOut();

        public FeedbackDraft Draft
        {
            get { lock (sync) return current; }
        }

        // 쓰던 글을 남김. 「결과를 모름」 표시는 그대로 둠
        public void Write(string title, string body)
        {
            lock (sync) Save(new FeedbackDraft(title, body, current.Uncertain));
        }

        // 글과 「결과를 모름」 표시를 지움
        public void Clear()
        {
            lock (sync) Save(new FeedbackDraft("", "", false));
        }

        void Mark(bool uncertain)
        {
            lock (sync) Save(new FeedbackDraft(current.Title, current.Body, uncertain));
        }

        static FeedbackDraft Read(string file)
        {
            string text = null;
            try { text = File.ReadAllText(file, Encoding.UTF8); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            var d = FeedbackJson.Parse(text);
            return new FeedbackDraft(FeedbackJson.Text(d, "title") ?? "", FeedbackJson.Text(d, "body") ?? "",
                d.TryGetValue("uncertain", out object u) && u is bool b && b);
        }

        // 저장하지 못해도 글은 창에 남아 있으므로 막지 않음
        void Save(FeedbackDraft draft)
        {
            current = draft;
            try
            {
                if (draft.Title.Length == 0 && draft.Body.Length == 0) File.Delete(file);
                else Util.WriteAtomic(file, FeedbackJson.Bytes(new Dictionary<string, object>
                {
                    ["title"] = draft.Title, ["body"] = draft.Body, ["uncertain"] = draft.Uncertain,
                }));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        // 로그인이 필요하면 이어서 하고, 쓰던 글을 이슈로 등록함. 오래 걸리므로 화면 스레드에서 부르지 않음
        // onCode는 브라우저에서 넣을 코드와 그 페이지를, onPosting은 등록 요청을 보내기 시작한 것을 알림
        // 실패는 모두 FeedbackException으로 던짐
        public FeedbackIssue Send(FeedbackJob job, Action<string, string> onCode, Action onPosting)
        {
            var draft = Draft;
            job.Check();
            string token = account.Token(github);
            bool signedInNow = false;
            while (true)
            {
                if (token == null)
                {
                    token = account.SignIn(github, job, onCode);
                    signedInNow = true;
                }
                job.StartPost();
                // 응답 전에 앱이 꺼져도 다음에 켤 때 알 수 있게 먼저 적어 둠
                Mark(true);
                onPosting();
                try
                {
                    var issue = github.CreateIssue(token, draft.Title.Trim(), IssueBody(draft.Body, About));
                    Clear();
                    return issue;
                }
                catch (FeedbackException e) when (e.Kind != FeedbackError.Unknown)
                {
                    // 등록되지 않은 것이 확실하므로 보내기 전 표시로 되돌림
                    Mark(draft.Uncertain);
                    if (e.Kind != FeedbackError.Unauthorized || signedInNow) throw;
                }
                account.Expire();
                token = null;
                job.EndPost();
            }
        }

        // 화면에 보여 준 정보 말고는 아무것도 붙이지 않음
        static string IssueBody(string body, string about)
        {
            string text = body.Trim();
            return (text.Length == 0 ? "" : text + "\n\n") + "---\n\n" + about;
        }
    }

    static class FeedbackJson
    {
        // 읽을 수 없으면 빈 사전
        public static IDictionary<string, object> Parse(string text)
        {
            try
            {
                if (new JavaScriptSerializer().DeserializeObject(text ?? "") is IDictionary<string, object> d) return d;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new Dictionary<string, object>();
        }

        public static byte[] Bytes(object value) => Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value));

        // 없거나 비어 있으면 null
        public static string Text(IDictionary<string, object> d, string key) =>
            d.TryGetValue(key, out object v) && v is string s && s.Length > 0 ? s : null;

        public static double? Number(IDictionary<string, object> d, string key) =>
            d.TryGetValue(key, out object v) ? Util.AsDouble(v) : null;
    }
}
