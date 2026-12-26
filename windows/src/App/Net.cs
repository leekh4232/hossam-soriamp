using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using SoriAmp.Core;

namespace SoriAmp
{
    sealed class AppException : Exception
    {
        /// 서버가 거절했으면 그 응답 번호. 아니면 0
        public readonly int Status;
        public AppException(string message, int status = 0) : base(message) { Status = status; }
    }

    /// 인터넷 요청. 모두 백그라운드 스레드에서 부름
    static class Net
    {
        public const string UserAgent = "SoriAmp/1.0";

        static Net()
        {
            // .NET Framework 기본값이 낮은 Windows가 있어 GitHub·Last.fm이 요구하는 TLS 1.2를 켬
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public static byte[] Download(string url, int timeoutSeconds = 300) => Request(url, null, null, timeoutSeconds);

        /// 저장소의 최신 릴리스. 올린 릴리스가 없으면 null
        public static ReleasePage LatestRelease(string repo)
        {
            var req = (HttpWebRequest)WebRequest.Create($"https://github.com/{repo}/releases/latest");
            req.Method = "HEAD";
            req.UserAgent = UserAgent;
            req.Timeout = 60000;
            try
            {
                using (var resp = req.GetResponse())
                    return ReleasePage.TryRead(resp.ResponseUri.AbsoluteUri, out var page) ? page : throw new AppException("최신 버전을 알아낼 수 없음");
            }
            catch (WebException e)
            {
                throw e.Response is HttpWebResponse r ? Refused(r) : new AppException(e.Message);
            }
        }

        /// 릴리스에 올린 파일. 그 파일이 없으면 null
        public static byte[] ReleaseFile(ReleasePage page, string name)
        {
            try { return Request(page.Asset(name), null, null, 300, github: true); }
            catch (AppException e) when (e.Status == 404) { return null; }
        }

        static AppException Refused(HttpWebResponse r) =>
            new AppException(GitHubRefusal.Text((int)r.StatusCode, DateTimeOffset.Now, name => r.Headers[name]), (int)r.StatusCode);

        public static byte[] Request(string url, string method, byte[] body, int timeoutSeconds, string contentType = null, bool github = false)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Timeout = timeoutSeconds * 1000;
            req.ReadWriteTimeout = timeoutSeconds * 1000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (method != null) req.Method = method;
            if (body != null)
            {
                req.ContentType = contentType ?? "application/x-www-form-urlencoded";
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            }
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
            catch (WebException e) when (e.Response is HttpWebResponse r)
            {
                // GitHub도 거절할 때 JSON을 보내므로 본문을 정상 응답으로 읽지 않게 먼저 가려냄
                if (github) throw Refused(r);
                // Last.fm은 오류도 본문(JSON)에 담아 4xx로 보내므로 본문을 돌려줌
                if (r.ContentType != null && r.ContentType.Contains("json"))
                {
                    using (var s = r.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        return ms.ToArray();
                    }
                }
                throw new AppException("서버 응답 " + (int)r.StatusCode);
            }
            catch (WebException e)
            {
                throw new AppException(e.Message);
            }
        }

        /// GitHub 릴리스 정보
        public static Dictionary<string, object> Json(string url)
        {
            var obj = Settings.Json().DeserializeObject(Encoding.UTF8.GetString(Request(url, null, null, 20, github: true))) as Dictionary<string, object>;
            if (obj == null) throw new AppException("릴리스 정보를 읽을 수 없음");
            return obj;
        }

        public static string Sha256(byte[] data)
        {
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (byte b in sha.ComputeHash(data)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
