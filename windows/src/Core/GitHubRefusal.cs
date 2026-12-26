using System;
using System.Globalization;

namespace SoriAmp.Core
{
    // GitHub이 조회나 내려받기를 거절한 까닭을 사용자에게 보여 줄 글로 바꿈
    public static class GitHubRefusal
    {
        // header는 응답 머리글을 이름으로 찾아 줌(없으면 null)
        public static string Text(int status, DateTimeOffset now, Func<string, string> header)
        {
            if (status == 403 || status == 429)
            {
                if (header("X-RateLimit-Remaining") != "0")
                    return $"GitHub이 요청을 잠시 막았습니다(서버 응답 {status}). 조금 뒤에 다시 확인해 주세요.";
                string when = "한 시간쯤 뒤에";
                if (long.TryParse(header("X-RateLimit-Reset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long reset)
                    && reset > now.ToUnixTimeSeconds())
                {
                    // 분 아래를 버리면 풀리기 직전 시각이 되므로 1분을 더함
                    var at = DateTimeOffset.FromUnixTimeSeconds(reset + 60).ToOffset(now.Offset);
                    when = at.ToString("tt h:mm", CultureInfo.GetCultureInfo("ko-KR")) + " 이후에";
                }
                return $"GitHub의 시간당 조회 한도를 넘었습니다(서버 응답 {status}). 같은 인터넷을 쓰는 다른 앱의 조회도 함께 셉니다. {when} 다시 확인해 주세요.";
            }
            if (status >= 500) return $"GitHub 서버에 문제가 있습니다(서버 응답 {status}). 조금 뒤에 다시 확인해 주세요.";
            return "서버 응답 " + status;
        }
    }
}
