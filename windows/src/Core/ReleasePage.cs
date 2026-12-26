using System;

namespace SoriAmp.Core
{
    // GitHub의 /releases/latest가 넘겨준 끝 주소에서 최신 릴리스를 읽음
    // api.github.com은 인터넷 주소마다 시간당 60번뿐이라 버전 확인과 내려받기에는 쓰지 않음
    public sealed class ReleasePage
    {
        const string Tagged = "/releases/tag/";

        // 릴리스를 보여 주는 웹 주소와 그 태그
        public readonly string Address, Tag;

        ReleasePage(string address, string tag)
        {
            Address = address;
            Tag = tag;
        }

        // 읽을 수 없는 주소면 false. 릴리스가 하나도 없으면 true이고 page는 null
        public static bool TryRead(string address, out ReleasePage page)
        {
            page = null;
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || uri.Scheme != "https" || uri.Host != "github.com") return false;
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/releases", StringComparison.Ordinal)) return true;
            int at = path.IndexOf(Tagged, StringComparison.Ordinal);
            if (at < 0) return false;
            page = new ReleasePage("https://github.com" + path, Uri.UnescapeDataString(path.Substring(at + Tagged.Length)));
            return true;
        }

        // 이 릴리스에 올린 파일을 받는 주소
        public string Asset(string file) => Address.Replace(Tagged, "/releases/download/") + "/" + file;
    }
}
