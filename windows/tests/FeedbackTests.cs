using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using SoriAmp.Core;

namespace SoriAmp.Tests
{
    // 불편한 점 보내기. Mac 판 FeedbackTests.swift와 같은 내용이며 실제 GitHub과 자격 증명 관리자에는 닿지 않음
    static partial class CoreTests
    {
        // 가짜 서버가 할 답. Status가 0이면 요청을 받고 답하지 않은 채 끊음
        sealed class Reply
        {
            public int Status;
            public string Body = "{}", Header = "";
        }

        static Reply Json(int status, string body = "{}", string header = "") => new Reply { Status = status, Body = body, Header = header };
        static Reply Dropped() => new Reply();

        // 이 컴퓨터에 띄운 가짜 GitHub. 답을 차례대로 하나씩 하고, 답이 떨어지면 닫혀 연결되지 않음
        sealed class FakeServer
        {
            public readonly string Url;
            readonly List<(string Head, string Body)> seen = new List<(string Head, string Body)>();

            public List<(string Head, string Body)> Calls
            {
                get { lock (seen) return seen.ToList(); }
            }

            public FakeServer(Reply[] replies)
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
                if (replies.Length == 0)
                {
                    listener.Stop();
                    return;
                }
                new Thread(() =>
                {
                    foreach (var reply in replies)
                    {
                        using (var client = listener.AcceptTcpClient())
                        using (var stream = client.GetStream())
                        {
                            var call = Receive(stream);
                            lock (seen) seen.Add(call);
                            if (reply.Status == 0) continue;
                            byte[] body = Encoding.UTF8.GetBytes(reply.Body);
                            byte[] head = Encoding.ASCII.GetBytes(
                                $"HTTP/1.1 {reply.Status} X\r\nContent-Length: {body.Length}\r\nConnection: close\r\n{reply.Header}\r\n");
                            byte[] answer = head.Concat(body).ToArray();
                            stream.Write(answer, 0, answer.Length);
                        }
                    }
                    listener.Stop();
                }) { IsBackground = true }.Start();
            }

            static (string Head, string Body) Receive(Stream stream)
            {
                var raw = new List<byte>();
                while (raw.Count < 4 || raw[raw.Count - 4] != '\r' || raw[raw.Count - 3] != '\n' || raw[raw.Count - 2] != '\r' || raw[raw.Count - 1] != '\n')
                {
                    int b = stream.ReadByte();
                    if (b < 0) break;
                    raw.Add((byte)b);
                }
                string head = Encoding.ASCII.GetString(raw.ToArray());
                string length = head.Split('\n').FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
                var body = new byte[length == null ? 0 : int.Parse(length.Substring(15).Trim())];
                for (int at = 0; at < body.Length;)
                {
                    int n = stream.Read(body, at, body.Length - at);
                    if (n <= 0) break;
                    at += n;
                }
                return (head, Encoding.UTF8.GetString(body));
            }
        }

        // 자격 증명 관리자 대신 쓰는 저장소
        sealed class MemoryStore : IFeedbackStore
        {
            public string Value;
            public bool Broken;

            // 만료까지 left초 남은 로그인을 보관함
            public static MemoryStore SignedIn(int left)
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                return new MemoryStore
                {
                    Value = $"{{\"access\":\"ghu_old\",\"accessUntil\":{now + left},\"refresh\":\"ghr_old\",\"refreshUntil\":{now + 86400}}}",
                };
            }

            public string Load() => Broken ? null : Value;

            public bool Save(string value)
            {
                if (!Broken) Value = value;
                return !Broken;
            }

            public bool Delete() => Save(null);
        }

        // 가짜 서버와 메모리 저장소에 붙인 보내기
        sealed class FeedbackLab : IDisposable
        {
            public readonly FakeServer Server;
            public readonly MemoryStore Store;
            public readonly FeedbackSender Sender;
            public readonly List<int> Waits = new List<int>();
            readonly string file = Path.Combine(Path.GetTempPath(), "soriamp-feedback-" + Guid.NewGuid().ToString("N") + ".json");

            public FeedbackLab(MemoryStore store, Reply[] replies, bool uncertain = false)
            {
                WebRequest.DefaultWebProxy = null;
                Store = store;
                Server = new FakeServer(replies);
                File.WriteAllText(file, $"{{\"title\":\"제목\",\"body\":\"내용\",\"uncertain\":{(uncertain ? "true" : "false")}}}");
                Sender = new FeedbackSender(file, "앱 1.0 · OS 1", store, new FeedbackGitHub { LoginBase = Server.Url, ApiBase = Server.Url });
            }

            public void Dispose() => File.Delete(file);

            // 앱을 다시 켰을 때 읽을 글
            public FeedbackDraft Saved => new FeedbackSender(file, "", new MemoryStore()).Draft;

            public FeedbackIssue Send(Action<FeedbackJob, string> onCode = null, Action<FeedbackJob> onPosting = null)
            {
                var job = new FeedbackJob { OnWait = Waits.Add };
                return Sender.Send(job, (code, url) => onCode?.Invoke(job, code + " " + url), () => onPosting?.Invoke(job));
            }

            public FeedbackException Fail(Action<FeedbackJob, string> onCode = null)
            {
                try { Send(onCode); }
                catch (FeedbackException e) { return e; }
                throw new Exception("실패해야 하는데 등록됨");
            }
        }

        static FeedbackDraft Written(bool uncertain) => new FeedbackDraft("제목", "내용", uncertain);

        static Reply LoginCode() => Json(200, "{\"device_code\":\"DEV-SECRET\",\"user_code\":\"ABCD-1234\",\"expires_in\":900,\"interval\":5,\"verification_uri\":\"https://github.com/login/device\"}");
        static Reply NewToken() => Json(200, "{\"access_token\":\"ghu_new\",\"expires_in\":28800,\"refresh_token\":\"ghr_new\",\"refresh_token_expires_in\":15897600}");
        static Reply Created() => Json(201, "{\"number\":12,\"html_url\":\"https://github.com/leekh4232/mallang-soriamp/issues/12\"}");
        static Reply LoginError(string name) => Json(200, "{\"error\":\"" + name + "\"}");

        static void 보내기_처음이면_로그인하고_이어서_등록함()
        {
            var slow = Json(200, "{\"error\":\"slow_down\",\"interval\":12}");
            using (var lab = new FeedbackLab(new MemoryStore(), new[] { LoginCode(), LoginError("authorization_pending"), slow, NewToken(), Created() }))
            {
                var seen = new List<string>();
                var issue = lab.Send((_, code) => seen.Add(code), _ => seen.Add("posting"));
                Eq(12L, issue.Number);
                Eq("https://github.com/leekh4232/mallang-soriamp/issues/12", issue.Url);
                Seq(new[] { "ABCD-1234 https://github.com/login/device", "posting" }, seen);
                Seq(new[] { 5, 5, 12 }, lab.Waits);
                Check(lab.Store.Value.Contains("ghr_new"), "새 토큰 보관");
                Eq(FeedbackSignedIn.Yes, lab.Sender.SignedIn());
                Eq(new FeedbackDraft("", "", false), lab.Saved);

                var calls = lab.Server.Calls;
                Eq(5, calls.Count);
                Check(calls[0].Head.StartsWith("POST /login/device/code "), "코드 주소");
                Check(calls[0].Head.Contains("Accept: application/json"), "Accept");
                Check(calls[1].Body.Contains("device_code=DEV-SECRET"), "device_code");
                Check(calls[4].Head.StartsWith("POST /repos/leekh4232/mallang-soriamp/issues "), "이슈 주소");
                Check(calls[4].Head.Contains("Authorization: Bearer ghu_new"), "토큰");
                var body = FeedbackJson.Parse(calls[4].Body);
                Eq(2, body.Count, "보여 준 것만 보냄");
                Eq("제목", FeedbackJson.Text(body, "title"));
                Eq("내용\n\n---\n\n앱 1.0 · OS 1", FeedbackJson.Text(body, "body"));
            }
        }

        static void 보내기_로그인이_거절되면_까닭을_알리고_글을_남김()
        {
            foreach (var (name, text) in new[] { ("expired_token", "시간이 지났습니다"), ("access_denied", "취소했습니다"), ("incorrect_device_code", "(incorrect_device_code)") })
                using (var lab = new FeedbackLab(new MemoryStore(), new[] { LoginCode(), LoginError(name) }))
                {
                    string why = lab.Fail().Message;
                    Check(why.Contains(text), name);
                    Check(!why.Contains("DEV-SECRET"), "device_code 숨김");
                    Eq(Written(false), lab.Saved);
                }
            string Why(Reply reply, Action<FeedbackJob, string> onCode = null)
            {
                using (var lab = new FeedbackLab(new MemoryStore(), new[] { reply })) return lab.Fail(onCode).Message;
            }
            Check(Why(Json(200, "{\"device_code\":\"D\",\"user_code\":\"U\",\"expires_in\":0,\"verification_uri\":\"https://github.com/login/device\"}")).Contains("시간이 지났습니다"), "코드 만료");
            Check(Why(Json(400, "{\"error\":\"device_flow_disabled\"}")).Contains("로그인이 꺼져 있습니다"), "기기 로그인 꺼짐");
            bool opened = false;
            Eq("GitHub 로그인에 실패했습니다.", Why(Json(200, "{\"device_code\":\"D\",\"user_code\":\"U\",\"verification_uri\":\"https://example.com/\"}"), (_, __) => opened = true));
            Check(!opened, "GitHub이 아닌 주소를 열지 않음");
        }

        static void 보내기_로그인_중_잠깐_끊겨도_이어_감()
        {
            using (var lab = new FeedbackLab(new MemoryStore(), new[] { LoginCode(), Dropped(), Json(503), NewToken(), Created() }))
            {
                Eq(12L, lab.Send().Number);
                Seq(new[] { 5, 10, 15 }, lab.Waits);
            }
        }

        static void 보내기_로그인까지만_취소할_수_있음()
        {
            using (var lab = new FeedbackLab(new MemoryStore(), new[] { LoginCode(), NewToken() }))
            {
                Eq(FeedbackError.Canceled, lab.Fail((job, _) => Check(job.Cancel(), "로그인 중 취소")).Kind);
                Eq(1, lab.Server.Calls.Count);
                Eq(FeedbackSignedIn.No, lab.Sender.SignedIn());
                Eq(Written(false), lab.Saved);
            }
            using (var lab = new FeedbackLab(MemoryStore.SignedIn(3600), new[] { Created() }))
                Eq(12L, lab.Send(onPosting: job =>
                {
                    Check(!job.Cancel(), "보내기 시작한 뒤에는 취소 안 됨");
                    Eq(Written(true), lab.Saved, "보내기 전에 적어 둠");
                }).Number);
        }

        static void 보내기_만료된_토큰은_둘_다_바꿈()
        {
            using (var lab = new FeedbackLab(MemoryStore.SignedIn(10), new[] { NewToken(), Created() }))
            {
                Eq(12L, lab.Send().Number);
                string refresh = lab.Server.Calls[0].Body;
                Check(refresh.Contains("grant_type=refresh_token") && refresh.Contains("refresh_token=ghr_old"), "갱신 요청");
                Check(!lab.Store.Value.Contains("_old"), "옛 토큰 버림");
            }
        }

        static void 보내기_갱신을_거절당하면_다시_로그인하고_끊기면_로그인을_남김()
        {
            using (var lab = new FeedbackLab(MemoryStore.SignedIn(10), new[] { Dropped(), LoginError("bad_refresh_token"), LoginCode(), NewToken(), Created() }))
            {
                Eq(FeedbackError.Unreachable, lab.Fail().Kind);
                Check(lab.Store.Value.Contains("ghr_old"), "로그인 남음");
                Eq(12L, lab.Send().Number);
                Check(lab.Store.Value.Contains("ghr_new"), "새 토큰 보관");
            }
        }

        static void 보내기_저장소를_못쓰면_켜져_있는_동안만_기억함()
        {
            using (var lab = new FeedbackLab(new MemoryStore { Broken = true }, new[] { LoginCode(), NewToken(), Created(), Created() }))
            {
                Eq(12L, lab.Send().Number);
                Eq(FeedbackSignedIn.UntilExit, lab.Sender.SignedIn());
                Eq(12L, lab.Send().Number);
                Check(!lab.Sender.SignOut(), "지우지 못함을 알림");
                Eq(FeedbackSignedIn.No, lab.Sender.SignedIn());
            }
        }

        static void 보내기_토큰을_받지_않으면_한번만_다시_로그인함()
        {
            using (var lab = new FeedbackLab(MemoryStore.SignedIn(3600), new[] { Json(401), LoginCode(), NewToken(), Json(401) }))
            {
                Eq(FeedbackError.Unauthorized, lab.Fail().Kind);
                Eq(4, lab.Server.Calls.Count);
                Eq(Written(false), lab.Saved);
            }
        }

        static void 보내기_확실한_실패는_까닭을_알리고_앞선_의심을_지우지_않음()
        {
            var replies = new[]
            {
                (Json(403, "{\"message\":\"Resource not accessible\"}"), "Resource not accessible"),
                (Json(403, header: "Retry-After: 60\r\n"), "조금 뒤에"),
                (Json(403, header: "X-RateLimit-Remaining: 0\r\n"), "조금 뒤에"),
                (Json(429), "조금 뒤에"),
                (Json(404, "{\"message\":\"Not Found\"}"), "Not Found"),
                (Json(410), "이슈를 받지 않습니다"),
                (Json(422, "{\"message\":\"Validation Failed\"}"), "Validation Failed"),
                (Json(307, header: "Location: /elsewhere\r\n"), "HTTP 307"),
            };
            foreach (var (reply, text) in replies)
                using (var lab = new FeedbackLab(MemoryStore.SignedIn(3600), new[] { reply }, uncertain: true))
                {
                    Check(lab.Fail().Message.Contains(text), reply.Status + " " + text);
                    Eq(Written(true), lab.Saved);
                }
            using (var lab = new FeedbackLab(MemoryStore.SignedIn(3600), new Reply[0]))
            {
                Check(lab.Fail().Message.Contains("연결하지 못해"), "연결 전 실패");
                Eq(Written(false), lab.Saved);
            }
        }

        static void 보내기_결과를_모르면_표시하고_다시_보내지_않음()
        {
            foreach (var reply in new[] { Dropped(), Json(502), Json(201) })
                using (var lab = new FeedbackLab(MemoryStore.SignedIn(3600), new[] { reply, Created() }))
                {
                    Eq(FeedbackError.Unknown, lab.Fail().Kind);
                    Eq(1, lab.Server.Calls.Count);
                    Eq(Written(true), lab.Saved);
                }
        }
    }
}
