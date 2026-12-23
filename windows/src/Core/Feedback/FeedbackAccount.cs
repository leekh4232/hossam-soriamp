using System;
using System.Collections.Generic;
using System.Text;

namespace SoriAmp.Core
{
    // 운영체제의 자격 증명 저장소에 둔 글 하나. 쓸 수 없으면 null이나 false
    public interface IFeedbackStore
    {
        string Load();
        bool Save(string value);
        // 원래 없었어도 true
        bool Delete();
    }

    public enum FeedbackSignedIn
    {
        No,
        Yes,
        // 저장소를 쓸 수 없어 앱을 끄면 로그아웃됨
        UntilExit,
    }

    // 이 앱의 GitHub 로그인. 토큰은 FeedbackSender 밖으로 나가지 않음
    sealed class FeedbackAccount
    {
        sealed class Tokens
        {
            public string Access, Refresh;
            // 만료 시각(유닉스 초). 없으면 만료되지 않음
            public double? AccessUntil, RefreshUntil;

            // 토큰이 없는 답(오류)이면 null
            public static Tokens FromAnswer(IDictionary<string, object> answer)
            {
                string access = FeedbackJson.Text(answer, "access_token");
                return access == null ? null : new Tokens
                {
                    Access = access,
                    AccessUntil = Now + FeedbackJson.Number(answer, "expires_in"),
                    Refresh = FeedbackJson.Text(answer, "refresh_token"),
                    RefreshUntil = Now + FeedbackJson.Number(answer, "refresh_token_expires_in"),
                };
            }

            public static Tokens FromStore(string text)
            {
                var d = FeedbackJson.Parse(text);
                string access = FeedbackJson.Text(d, "access");
                return access == null ? null : new Tokens
                {
                    Access = access,
                    AccessUntil = FeedbackJson.Number(d, "accessUntil"),
                    Refresh = FeedbackJson.Text(d, "refresh"),
                    RefreshUntil = FeedbackJson.Number(d, "refreshUntil"),
                };
            }

            public string ToStore() => Encoding.UTF8.GetString(FeedbackJson.Bytes(new Dictionary<string, object>
            {
                ["access"] = Access, ["accessUntil"] = AccessUntil, ["refresh"] = Refresh, ["refreshUntil"] = RefreshUntil,
            }));

            static double Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            public static bool Alive(double? until, double early = 0) => until == null || Now + early < until.Value;
        }

        // 만료되기 5분 전부터 갱신함
        const double RefreshEarly = 300;

        readonly IFeedbackStore store;
        // 갱신이 겹치면 한쪽의 새 토큰이 무효가 되므로 갱신하는 동안에도 쥠
        readonly object sync = new object();
        // 저장소에 넣지 못한 토큰. 앱이 켜져 있는 동안만 기억함
        Tokens memory;

        public FeedbackAccount(IFeedbackStore store) { this.store = store; }

        public FeedbackSignedIn SignedIn()
        {
            lock (sync) return memory != null ? FeedbackSignedIn.UntilExit : store.Load() != null ? FeedbackSignedIn.Yes : FeedbackSignedIn.No;
        }

        // 쓸 수 있는 토큰. 만료됐으면 갱신함. 로그인해야 하면 null
        public string Token(FeedbackGitHub github)
        {
            lock (sync)
            {
                var tokens = memory ?? Tokens.FromStore(store.Load());
                if (tokens == null) return null;
                if (Tokens.Alive(tokens.AccessUntil, RefreshEarly)) return tokens.Access;
                Tokens fresh = null;
                if (tokens.Refresh != null && Tokens.Alive(tokens.RefreshUntil))
                    // 연결 실패는 여기서 던져져 옛 토큰이 남음
                    fresh = Tokens.FromAnswer(github.Token(new Dictionary<string, string>
                    {
                        ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.Refresh,
                    }));
                Keep(fresh);
                return fresh?.Access;
            }
        }

        // 기기 로그인. 코드와 페이지를 onCode로 넘기고 사용자가 브라우저에서 마칠 때까지 기다림
        public string SignIn(FeedbackGitHub github, FeedbackJob job, Action<string, string> onCode)
        {
            var start = github.DeviceCode();
            job.Check();
            string device = FeedbackJson.Text(start, "device_code"), code = FeedbackJson.Text(start, "user_code"),
                url = FeedbackJson.Text(start, "verification_uri");
            if (device == null || code == null || !FeedbackGitHub.IsGitHub(url))
                throw FeedbackGitHub.LoginFailure(FeedbackJson.Text(start, "error"));
            var until = DateTime.UtcNow.AddSeconds(FeedbackJson.Number(start, "expires_in") ?? 900);
            int interval = (int)(FeedbackJson.Number(start, "interval") ?? 5);
            onCode(code, url);
            while (true)
            {
                job.Wait(interval);
                if (DateTime.UtcNow >= until) throw FeedbackGitHub.LoginFailure("expired_token");
                IDictionary<string, object> answer = null;
                try
                {
                    answer = github.Token(new Dictionary<string, string>
                    {
                        ["device_code"] = device, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                    });
                }
                catch (FeedbackException e) when (e.Kind == FeedbackError.Unreachable) { }
                // 취소한 뒤에 도착한 토큰은 보관하지 않음
                job.Check();
                if (answer == null)
                {
                    // 잠깐 끊긴 것일 수 있어 코드가 만료될 때까지 천천히 다시 물음
                    interval += 5;
                    continue;
                }
                var tokens = Tokens.FromAnswer(answer);
                if (tokens != null)
                {
                    lock (sync) Keep(tokens);
                    return tokens.Access;
                }
                string error = FeedbackJson.Text(answer, "error");
                if (error == "slow_down") interval = Math.Max(interval + 5, (int)(FeedbackJson.Number(answer, "interval") ?? 0));
                else if (error != "authorization_pending") throw FeedbackGitHub.LoginFailure(error);
            }
        }

        public bool SignOut()
        {
            lock (sync)
            {
                memory = null;
                return store.Delete();
            }
        }

        // 서버가 받지 않는 토큰을 버림
        public void Expire()
        {
            lock (sync) Keep(null);
        }

        // 새 토큰으로 바로 바꿔 둠. null이면 버림. 잠금을 쥔 채 부름
        void Keep(Tokens tokens)
        {
            memory = null;
            if (tokens != null)
            {
                if (store.Save(tokens.ToStore())) return;
                memory = tokens;
            }
            // 무효가 된 옛 토큰을 남기지 않음
            store.Delete();
        }
    }
}
