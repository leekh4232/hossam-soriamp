using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Core;

namespace SoriAmp
{
    /// Last.fm에 들은 곡을 기록(scrobble)
    /// API 키와 비밀값은 사용자가 last.fm/api/account/create에서 직접 만들어 넣음
    /// 비밀값과 로그인 키는 Windows 자격 증명 관리자에 두고, 보내지 못한 기록은 모아 두었다가 다음에 함께 보냄
    static class LastFM
    {
        const string Endpoint = "https://ws.audioscrobbler.com/2.0/";

        public static string ApiKey => Settings.GetString("lastfm.apiKey") ?? "";
        public static string Secret => Credential.Get("lastfm.secret") ?? "";
        static string SessionKey => Credential.Get("lastfm.session");

        public static string UserName => Settings.GetString("lastfm.user");

        public static bool Enabled
        {
            get => Settings.GetBool("lastfm.enabled", true);
            set => Settings.Set("lastfm.enabled", value);
        }

        public static bool IsConnected => SessionKey != null && ApiKey.Length > 0 && Secret.Length > 0;
        static bool Active => Enabled && IsConnected;

        sealed class Failure : Exception
        {
            public readonly int Code;
            public Failure(int code, string message) : base(message) { Code = code; }
        }

        // MARK: 연결

        /// 브라우저에서 SoriAmp를 허용받은 뒤 로그인 키를 받아 저장함. 끝나면 오류 글(성공이면 null)
        public static void Connect(string key, string secret, IWin32Window owner, Action<string> done)
        {
            // 연결이 끝난 뒤에만 저장함: 도중에 취소하거나 실패해도 앞서 넣어 둔 값이 바뀌지 않음
            key = key.Trim();
            secret = secret.Trim();
            Call(new Dictionary<string, string> { ["method"] = "auth.getToken" }, false, key, secret, (json, err, _) =>
            {
                if (!(json?.TryGetValue("token", out object tok) == true && tok is string token))
                {
                    done(err ?? "토큰을 받을 수 없음");
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo($"https://www.last.fm/api/auth/?api_key={Uri.EscapeDataString(key)}&token={Uri.EscapeDataString(token)}")
                    { UseShellExecute = true });
                }
                catch { }
                var answer = MessageBox.Show(owner, "Last.fm 페이지의 \"Yes, allow access\"를 누르면 됩니다.",
                    "브라우저에서 SoriAmp를 허용한 뒤 확인을 누르세요", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
                if (answer != DialogResult.OK) { done("취소함"); return; }
                Call(new Dictionary<string, string> { ["method"] = "auth.getSession", ["token"] = token }, false, key, secret, (j2, e2, __) =>
                {
                    if (!(j2?.TryGetValue("session", out object so) == true && so is Dictionary<string, object> s &&
                          s.TryGetValue("key", out object ko) && ko is string k))
                    {
                        done(e2 ?? "허용을 확인할 수 없음");
                        return;
                    }
                    if (!Credential.Set("lastfm.secret", secret) || !Credential.Set("lastfm.session", k))
                    {
                        done("로그인 정보를 Windows 자격 증명에 저장할 수 없음");
                        return;
                    }
                    Settings.Set("lastfm.apiKey", key);
                    Settings.Set("lastfm.user", s.TryGetValue("name", out object n) ? n as string : null);
                    done(null);
                    Flush();
                });
            });
        }

        public static void Disconnect()
        {
            Credential.Set("lastfm.session", null);
            Settings.Remove("lastfm.user");
        }

        // MARK: 기록

        public static void NowPlaying(string artist, string title, string album, double? duration)
        {
            if (!Active) return;
            var p = new Dictionary<string, string> { ["method"] = "track.updateNowPlaying", ["artist"] = artist, ["track"] = title };
            if (!string.IsNullOrEmpty(album)) p["album"] = album;
            if (duration is double d && d > 0) p["duration"] = ((int)d).ToString();
            Call(p, true, (_, __, ___) => { });
        }

        public static void Scrobble(string artist, string title, string album, double? duration, DateTime startedUtc)
        {
            if (!Active) return;
            var item = new Dictionary<string, string>
            {
                ["artist"] = artist,
                ["track"] = title,
                ["timestamp"] = new DateTimeOffset(startedUtc).ToUnixTimeSeconds().ToString(),
            };
            if (!string.IsNullOrEmpty(album)) item["album"] = album;
            if (duration is double d && d > 0) item["duration"] = ((int)d).ToString();
            var queue = Pending;
            queue.Add(item);
            Pending = queue.Skip(Math.Max(0, queue.Count - 500)).ToList();
            Flush();
        }

        /// 아직 보내지 못한 기록
        static List<Dictionary<string, string>> Pending
        {
            get
            {
                if (!(Settings.Get("lastfm.queue") is IEnumerable list) || list is string) return new List<Dictionary<string, string>>();
                return list.OfType<IDictionary<string, object>>()
                    .Select(d => d.ToDictionary(kv => kv.Key, kv => kv.Value?.ToString() ?? "")).ToList();
            }
            set => Settings.Set("lastfm.queue", value.Select(d => d.ToDictionary(kv => kv.Key, kv => (object)kv.Value)).ToArray());
        }

        static bool flushing;
        /// 거절된 묶음에서 문제의 기록을 찾으려고 하나씩 보낼 남은 개수
        static int oneByOne;

        /// 모아 둔 기록을 50개씩 보냄
        static void Flush()
        {
            if (!Active || flushing) return;
            var batch = Pending.Take(oneByOne > 0 ? 1 : 50).ToList();
            if (batch.Count == 0) return;
            flushing = true;
            var p = new Dictionary<string, string> { ["method"] = "track.scrobble" };
            for (int i = 0; i < batch.Count; i++)
                foreach (var kv in batch[i]) p[$"{kv.Key}[{i}]"] = kv.Value;
            Call(p, true, (json, err, code) =>
            {
                flushing = false;
                var refusal = Core.Scrobble.RefusalOf(code);
                if (json != null) Sent(batch);
                else if (refusal == Core.Scrobble.Refusal.Reconnect)
                {
                    // 로그인 키가 만료됐거나 API 키가 막힘. 기록은 남겨 두고 다시 연결하게 함
                    Disconnect();
                    PlayerController.Shared.ShowFlash("Last.fm 연결이 끊어짐. 환경설정에서 다시 연결하세요", 5);
                }
                else if (refusal == Core.Scrobble.Refusal.Drop)
                {
                    if (batch.Count == 1) Sent(batch);
                    else
                    {
                        // 하나가 잘못되면 묶음 전체가 거절되므로 하나씩 보내 그 기록만 버림
                        oneByOne = batch.Count;
                        Flush();
                    }
                }
                // 네트워크 문제는 다음 기록 때 다시 보냄
            });
        }

        static void Sent(List<Dictionary<string, string>> batch)
        {
            Pending = Core.Scrobble.Remove(batch, Pending);
            oneByOne = Math.Max(0, oneByOne - batch.Count);
            Flush();
        }

        // MARK: 요청

        static void Call(Dictionary<string, string> parameters, bool post, Action<Dictionary<string, object>, string, int> done) =>
            Call(parameters, post, ApiKey, Secret, done);

        /// 결과는 화면 스레드에서 (성공 JSON, 오류 글, 오류 번호)로 돌려줌
        static void Call(Dictionary<string, string> parameters, bool post, string key, string secret, Action<Dictionary<string, object>, string, int> done)
        {
            var p = new Dictionary<string, string>(parameters) { ["api_key"] = key };
            if (post && SessionKey is string sk) p["sk"] = sk;
            p["api_sig"] = Core.Scrobble.Signature(p, secret);
            p["format"] = "json";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Dictionary<string, object> json = null;
                string error = null;
                int code = -1;
                try
                {
                    byte[] data = post
                        ? Net.Request(Endpoint, "POST", Encoding.UTF8.GetBytes(Core.Scrobble.FormBody(p)), 20)
                        : Net.Request(Endpoint + "?" + Core.Scrobble.FormBody(new SortedDictionary<string, string>(p, StringComparer.Ordinal)), null, null, 20);
                    var obj = Settings.Json().DeserializeObject(Encoding.UTF8.GetString(data)) as Dictionary<string, object>;
                    if (obj == null) error = "Last.fm 응답을 읽을 수 없음";
                    else if (obj.TryGetValue("error", out object e))
                    {
                        code = (int)Settings.ToDouble(e, -1);
                        error = obj.TryGetValue("message", out object m) && m is string ms ? ms : "Last.fm 오류 " + code;
                    }
                    else json = obj;
                }
                catch (Exception e) { error = e.Message; }
                UIThread.Post(() => done(json, error, code));
            });
        }
    }

    /// Windows 자격 증명 관리자(일반 자격 증명)에 앱 비밀값을 둠
    static class Credential
    {
        const string Prefix = "SoriAmp:";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public int Flags;
            public int Type;
            public string TargetName;
            public string Comment;
            public long LastWritten;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist;
            public int AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        const int CredTypeGeneric = 1;
        const int CredPersistLocalMachine = 2;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL credential, int flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredDelete(string target, int type, int flags);

        [DllImport("advapi32.dll")]
        static extern void CredFree(IntPtr buffer);

        public static string Get(string account)
        {
            if (!CredRead(Prefix + account, CredTypeGeneric, 0, out IntPtr p)) return null;
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(p);
                if (c.CredentialBlobSize == 0) return null;
                var bytes = new byte[c.CredentialBlobSize];
                Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length);
                return Encoding.UTF8.GetString(bytes);
            }
            finally { CredFree(p); }
        }

        /// 비어 있으면 지움. 넣거나 지우지 못하면 false
        public static bool Set(string account, string value)
        {
            const int NotFound = 1168;
            bool deleted = CredDelete(Prefix + account, CredTypeGeneric, 0) || Marshal.GetLastWin32Error() == NotFound;
            if (string.IsNullOrEmpty(value)) return deleted;
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            IntPtr blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var c = new CREDENTIAL
                {
                    Type = CredTypeGeneric,
                    TargetName = Prefix + account,
                    CredentialBlobSize = bytes.Length,
                    CredentialBlob = blob,
                    Persist = CredPersistLocalMachine,
                    UserName = "SoriAmp",
                };
                return CredWrite(ref c, 0);
            }
            finally { Marshal.FreeHGlobal(blob); }
        }
    }
}
