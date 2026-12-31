using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace SoriAmp.Core
{
    // GitHub과 주고받는 부분. 토큰과 device_code는 오류 글에 넣지 않음
    public sealed class FeedbackGitHub
    {
        // 모든 Hossam 앱이 함께 쓰는 GitHub App의 Client ID. 공개해도 되는 값임
        const string ClientId = "Iv23li9tblDqvQfLGF2q";
        const string Repo = "leekh4232/mallang-soriamp";
        public const string IssuesPage = "https://github.com/" + Repo + "/issues";
        // GitHub 쪽 허용을 해제하는 곳
        public const string RevokePage = "https://github.com/settings/apps/authorizations";

        const int TimeoutMs = 30000;

        // 시험에서만 가짜 서버로 바꿈
        internal string LoginBase = "https://github.com";
        internal string ApiBase = "https://api.github.com";

        static FeedbackGitHub()
        {
            // .NET Framework 기본값이 낮은 Windows가 있어 GitHub이 요구하는 TLS 1.2를 켬
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        internal static bool IsGitHub(string url) => url != null && url.StartsWith("https://github.com/", StringComparison.Ordinal);

        // MARK: 로그인

        internal IDictionary<string, object> DeviceCode() => Login("/login/device/code", new Dictionary<string, string>());

        internal IDictionary<string, object> Token(Dictionary<string, string> fields) => Login("/login/oauth/access_token", fields);

        // 로그인 실패는 HTTP 200에 error로도 오므로 답을 그대로 돌려줌
        IDictionary<string, object> Login(string path, Dictionary<string, string> fields)
        {
            fields["client_id"] = ClientId;
            Answer answer;
            try
            {
                answer = Post(LoginBase + path, Encoding.ASCII.GetBytes(Scrobble.FormBody(fields)),
                    "application/x-www-form-urlencoded", "application/json", new Dictionary<string, string>());
            }
            catch (LostException)
            {
                throw new FeedbackException(FeedbackError.Unreachable, "GitHub에 연결하지 못했습니다. 인터넷 연결을 확인한 뒤 다시 보내세요.");
            }
            if (answer.Status == 429 || answer.Status >= 500)
                throw new FeedbackException(FeedbackError.Unreachable, $"GitHub 로그인이 잠시 되지 않습니다 (HTTP {answer.Status}). 조금 뒤에 다시 보내세요.");
            if (answer.Status != 200 && FeedbackJson.Text(answer.Json, "error") == null)
                throw FeedbackException.Failed($"GitHub 로그인을 시작하지 못했습니다 (HTTP {answer.Status}).");
            return answer.Json;
        }

        // 로그인이 거절된 까닭
        internal static FeedbackException LoginFailure(string error)
        {
            switch (error)
            {
                case "expired_token": return FeedbackException.Failed("로그인 코드의 시간이 지났습니다. 다시 보내면 새 코드를 받습니다.");
                case "access_denied": return FeedbackException.Failed("GitHub에서 로그인을 취소했습니다. 다시 보내면 새 코드를 받습니다.");
                case "device_flow_disabled": return FeedbackException.Failed("이 앱의 GitHub 로그인이 꺼져 있습니다. 앱을 만든 사람이 설정을 고쳐야 합니다.");
                case "incorrect_client_credentials": return FeedbackException.Failed("이 앱의 GitHub 로그인 설정이 맞지 않습니다. 앱을 만든 사람이 고쳐야 합니다.");
                case null: return FeedbackException.Failed("GitHub 로그인에 실패했습니다.");
                default: return FeedbackException.Failed($"GitHub 로그인에 실패했습니다 ({error}).");
            }
        }

        // MARK: 이슈 등록

        internal FeedbackIssue CreateIssue(string token, string title, string body)
        {
            Answer answer;
            try
            {
                answer = Post($"{ApiBase}/repos/{Repo}/issues", FeedbackJson.Bytes(new Dictionary<string, string> { ["title"] = title, ["body"] = body }),
                    "application/json", "application/vnd.github+json",
                    new Dictionary<string, string> { ["X-GitHub-Api-Version"] = "2026-03-10", ["Authorization"] = "Bearer " + token });
            }
            catch (LostException e)
            {
                if (e.Sent) throw FeedbackException.Unknown();
                throw FeedbackException.Failed("GitHub에 연결하지 못해 보내지 못했습니다. 인터넷 연결을 확인한 뒤 다시 보내세요.");
            }
            if (answer.Status >= 200 && answer.Status < 300)
            {
                string url = FeedbackJson.Text(answer.Json, "html_url");
                if (FeedbackJson.Number(answer.Json, "number") is double number && IsGitHub(url)) return new FeedbackIssue((long)number, url);
                throw FeedbackException.Unknown();
            }
            if (answer.Status == 401) throw FeedbackException.Unauthorized();
            // 등록한 뒤에 응답만 실패했을 수 있음
            if (answer.Status >= 500) throw FeedbackException.Unknown();
            throw FeedbackException.Failed(Refusal(answer));
        }

        static string Refusal(Answer answer)
        {
            bool limited = answer.Status == 429
                || answer.Status == 403 && (answer.Headers["Retry-After"] != null || answer.Headers["X-RateLimit-Remaining"] == "0");
            string reason;
            switch (answer.Status)
            {
                case int _ when limited: reason = "짧은 시간에 요청이 많아 GitHub이 잠시 막았습니다. 조금 뒤에 다시 보내세요"; break;
                case 403: reason = "이 계정으로는 이슈를 등록할 수 없다고 GitHub이 답했습니다. 앱의 권한이나 저장소·계정의 제한 때문일 수 있습니다"; break;
                case 404: reason = "저장소를 찾지 못했거나, 이 로그인으로는 그 저장소에 이슈를 등록할 수 없습니다. 앱의 권한이나 저장소 설정 때문일 수 있습니다"; break;
                case 410: reason = "이 저장소는 지금 이슈를 받지 않습니다"; break;
                case 422: reason = "GitHub이 제목이나 내용을 받지 않았습니다"; break;
                default: reason = "GitHub이 요청을 받지 않았습니다"; break;
            }
            string message = FeedbackJson.Text(answer.Json, "message") ?? "";
            if (message.Length > 300) message = message.Substring(0, 300);
            return $"{reason} (HTTP {answer.Status})." + (message.Length == 0 ? "" : "\nGitHub의 답: " + message);
        }

        // MARK: 요청

        sealed class Answer
        {
            public int Status;
            public WebHeaderCollection Headers;
            public IDictionary<string, object> Json;
        }

        // 답을 받지 못함
        sealed class LostException : Exception
        {
            // 요청이 나갔을 수 있는지
            public readonly bool Sent;
            public LostException(bool sent) { Sent = sent; }
        }

        static Answer Post(string url, byte[] body, string contentType, string accept, Dictionary<string, string> headers)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.UserAgent = "SoriAmp/1.0";
            req.ContentType = contentType;
            req.Accept = accept;
            foreach (var h in headers) req.Headers[h.Key] = h.Value;
            req.ContentLength = body.Length;
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            // 다른 주소로 넘어가면 토큰이 든 헤더까지 가므로 리디렉션을 따라가지 않음
            req.AllowAutoRedirect = false;
            // HttpWebRequest는 다시 쓰던 연결이 끊기면 요청을 스스로 다시 보냄. 두 번 등록되지 않게
            // 요청마다 새 연결을 쓰고, 다시 보낼 본문도 남기지 않음
            req.KeepAlive = false;
            req.ConnectionGroupName = Guid.NewGuid().ToString("N");
            req.AllowWriteStreamBuffering = false;
            req.ServicePoint.Expect100Continue = false;

            Stream stream;
            try { stream = req.GetRequestStream(); }
            catch (Exception) { throw new LostException(false); }  // 본문이 나가기 전임
            HttpWebResponse response;
            try
            {
                using (stream) stream.Write(body, 0, body.Length);
                response = (HttpWebResponse)req.GetResponse();
            }
            catch (WebException e) when (e.Response is HttpWebResponse r) { response = r; }
            catch (WebException e)
            {
                throw new LostException(e.Status != WebExceptionStatus.ConnectFailure && e.Status != WebExceptionStatus.NameResolutionFailure
                    && e.Status != WebExceptionStatus.ProxyNameResolutionFailure && e.Status != WebExceptionStatus.TrustFailure
                    && e.Status != WebExceptionStatus.SecureChannelFailure);
            }
            catch (Exception) { throw new LostException(true); }
            using (response)
            {
                int status = (int)response.StatusCode;
                string text = "";
                try
                {
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) text = reader.ReadToEnd();
                }
                catch (Exception)
                {
                    // 실패는 본문이 끊겨도 상태 코드만으로 까닭을 알 수 있음
                    if (status < 400) throw new LostException(true);
                }
                return new Answer { Status = status, Headers = response.Headers, Json = FeedbackJson.Parse(text) };
            }
        }
    }
}
