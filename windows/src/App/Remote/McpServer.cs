using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using SoriAmp.Core;

namespace SoriAmp.Remote
{
    /// `SoriAmp.exe mcp`: AI 에이전트(Claude Code·Codex 등)가 띄우는 stdio MCP 서버
    /// 도구를 부르면 실행 중인 SoriAmp에 제어 파이프로 넘기고, 앱이 꺼져 있으면 켠 뒤 넘김
    /// 표준 출력에는 JSON-RPC 메시지만 씀(한 줄에 하나)
    static class McpServer
    {
        const string Instructions =
            "SoriAmp 음악 플레이어를 조작하고 유튜브 영상·재생목록을 mp3·mp4로 받는다.\n" +
            "- 지금 상태는 status, 재생 조작은 playback·seek·set, 곡 넣기는 open, 목록은 playlist·play_index\n" +
            "- 받기는 download 하나로 목록에 넣고 정보를 가져와 바로 시작한다. 진행은 download_status로 본다. 받기는 오래 걸릴 수 있으니 몇십 초 간격으로 확인한다\n" +
            "- 받기 창이 열려 사용자도 진행을 볼 수 있다. 저장 폴더를 정하지 않으면 사용자가 받기 창에서 정한 폴더(기본: 내려받기 폴더)에 저장한다\n" +
            "- 본인이 올린 영상이거나 내려받기가 허용된 영상만 받는다";

        static readonly object[] Tools =
        {
            Tool("status", "재생 상태(opening·playing·paused·stopped, 곡·위치·볼륨·셔플·반복)와 받기 진행 요약을 본다", new Dictionary<string, object>()),
            Tool("playback", "재생 조작", new Dictionary<string, object>
            {
                ["action"] = Enum("할 일", "play", "pause", "toggle", "stop", "next", "previous", "next_album", "previous_album"),
            }, "action"),
            Tool("seek", "지금 곡의 위치를 옮긴다. seconds(절대 위치) 또는 delta(앞뒤로 몇 초) 중 하나", new Dictionary<string, object>
            {
                ["seconds"] = Prop("number", "옮길 위치(초)"),
                ["delta"] = Prop("number", "지금 위치에서 더하거나 뺄 초. 예: -10"),
            }),
            Tool("set", "볼륨·셔플·반복·이퀄라이저를 바꾼다. 준 값만 바뀐다", new Dictionary<string, object>
            {
                ["volume"] = Prop("number", "0~100"),
                ["shuffle"] = Prop("boolean", "셔플"),
                ["repeat"] = Prop("boolean", "목록 반복"),
                ["eq"] = Prop("boolean", "이퀄라이저 켜기"),
            }),
            Tool("open", "음악 파일·폴더·재생목록 파일·유튜브 주소·인터넷 라디오 주소를 재생목록에 넣는다", new Dictionary<string, object>
            {
                ["items"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = Prop("string", null), ["description"] = "절대 경로나 http(s) 주소 목록. 유튜브 재생목록 주소와 재생목록 안의 영상 주소(watch?v=…&list=…)는 재생목록 전체를 넣는다. 영상 하나만 넣으려면 list를 뺀 주소를 쓴다. 자동 믹스(RD·UL)는 50곡까지만 넣고, 개인 목록(LL·WL)이 붙은 영상 주소는 영상만 넣는다. 영상 하나를 넣을 때 챕터가 둘 이상이면 챕터마다 한 곡으로 나누어 넣는다" },
                ["replace"] = Prop("boolean", "true면 지금 목록을 바꾸고 첫 곡부터 재생(재생목록 안의 영상 주소면 그 영상부터). 기본 false(뒤에 붙임)"),
            }, "items"),
            Tool("playlist", "재생목록의 곡을 본다", new Dictionary<string, object>
            {
                ["offset"] = Prop("integer", "시작 위치(0부터). 기본 0"),
                ["limit"] = Prop("integer", "최대 개수. 기본 50, 최대 500"),
            }),
            Tool("play_index", "재생목록의 index번째(0부터) 곡을 재생한다", new Dictionary<string, object>
            {
                ["index"] = Prop("integer", "곡 위치(0부터)"),
            }, "index"),
            Tool("show", "SoriAmp 창을 앞으로 띄운다", new Dictionary<string, object>
            {
                ["window"] = Enum("띄울 창. 기본 main", "main", "downloads"),
            }),
            Tool("download", "유튜브 영상·재생목록을 받기 목록에 넣고, 정보를 가져온 뒤 받기를 시작한다. 받는 중이면 넣기만 한다", new Dictionary<string, object>
            {
                ["urls"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = Prop("string", null), ["description"] = "유튜브 영상·재생목록 주소" },
                ["format"] = Enum("mp3(320kbps 음원, 기본) 또는 mp4(영상)", "mp3", "mp4"),
                ["quality"] = Enum("mp4 화질. 기본 최고", "최고", "2160p", "1440p", "1080p", "720p", "480p"),
                ["codec"] = Enum("mp4 코덱. best(AV1·VP9 포함, 기본) 또는 compatible(H.264·AAC)", "best", "compatible"),
                ["chapters"] = Enum("유튜브 챕터 처리. 기본: mp3는 split(챕터별 파일), mp4는 embed(한 파일에 표시). 챕터가 없으면 무시", "off", "embed", "split"),
                ["accurate_split"] = Prop("boolean", "mp4 챕터 분할을 다시 인코딩해 정확히 자름(느림)"),
                ["cover"] = Prop("boolean", "mp3에 썸네일 커버 넣기. 기본 true"),
                ["name"] = Prop("string", "저장 이름(항목이 하나일 때만). 비우면 영상 제목"),
                ["chapter_text"] = Prop("string", "유튜브 챕터 대신 쓸 챕터 목록(항목이 하나일 때만). 한 줄에 'MM:SS 가수 - 곡명' 또는 'H:MM:SS 제목'"),
                ["save"] = Enum("저장 방식(부를 때마다 정함, 빼면 each). each(각각), merge(한 파일로 병합), album(한 앨범 폴더로 묶기, mp3만)", "each", "merge", "album"),
                ["merge_name"] = Prop("string", "병합 파일 이름"),
                ["album_name"] = Prop("string", "앨범 이름"),
                ["album_dir"] = Prop("string", "기존 앨범 폴더에 넣을 때 그 폴더의 절대 경로(save=album)"),
                ["album_position"] = Prop("integer", "기존 앨범의 몇 번째 곡 뒤에 넣을지(0이면 맨 앞, 빼면 맨 뒤)"),
                ["outdir"] = Prop("string", "저장 폴더 절대 경로. 빼면 받기 창의 설정"),
                ["jobs"] = Prop("integer", "동시에 받을 개수 1~8. 기본 3"),
                ["whole_playlist"] = Prop("boolean", "영상+재생목록 주소(watch?v=…&list=…)일 때 재생목록 전체를 받음. 기본 true. 영상 하나만 받으려면 false. 자동 믹스(RD·UL)는 50곡까지만 받고, 개인 목록(LL·WL)은 항상 영상만"),
                ["cookies_browser"] = Enum("로봇 확인·연령 제한 영상용 로그인 정보를 읽을 브라우저", "none", "chrome", "edge", "firefox", "brave", "whale"),
                ["start"] = Prop("boolean", "false면 목록에 넣기만 함. 기본 true"),
                ["wait_seconds"] = Prop("integer", "정보를 가져올 때까지 기다릴 최대 초. 기본 180"),
            }, "urls"),
            Tool("download_start", "받기 목록에 있는 항목을 받기 시작한다(ids를 빼면 체크된 항목 전부)", new Dictionary<string, object>
            {
                ["ids"] = new Dictionary<string, object> { ["type"] = "array", ["items"] = Prop("integer", null), ["description"] = "download_status의 항목 id" },
            }),
            Tool("download_status", "받기 목록·진행률·마지막 결과(저장한 파일, 실패 이유)를 본다", new Dictionary<string, object>()),
            Tool("download_stop", "받는 중인 작업을 멈춘다. 만들다 만 파일은 지운다", new Dictionary<string, object>()),
            Tool("download_clear", "받기 목록을 비운다(받는 중인 항목은 남김)", new Dictionary<string, object>
            {
                ["done_only"] = Prop("boolean", "true면 완료한 항목만 지움"),
            }),
        };

        static Dictionary<string, object> Prop(string type, string description)
        {
            var p = new Dictionary<string, object> { ["type"] = type };
            if (description != null) p["description"] = description;
            return p;
        }

        static Dictionary<string, object> Enum(string description, params string[] values) =>
            new Dictionary<string, object> { ["type"] = "string", ["enum"] = values, ["description"] = description };

        static Dictionary<string, object> Tool(string name, string description, Dictionary<string, object> props, params string[] required)
        {
            var schema = new Dictionary<string, object> { ["type"] = "object", ["properties"] = props };
            if (required.Length > 0) schema["required"] = required;
            return new Dictionary<string, object> { ["name"] = name, ["description"] = description, ["inputSchema"] = schema };
        }

        public static int Run()
        {
            var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var json = Settings.Json();
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (line.Trim().Length == 0) continue;
                Dictionary<string, object> msg;
                try { msg = json.DeserializeObject(line) as Dictionary<string, object>; }
                catch
                {
                    output.WriteLine(json.Serialize(new Dictionary<string, object>
                    {
                        ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = new Dictionary<string, object> { ["code"] = -32700, ["message"] = "Parse error" },
                    }));
                    continue;
                }
                if (msg == null) continue;
                msg.TryGetValue("id", out object id);
                string method = msg.TryGetValue("method", out object m) ? m as string : null;
                var prms = msg.TryGetValue("params", out object p) ? p as Dictionary<string, object> : null;
                if (id == null) continue;  // 알림에는 답하지 않음
                object result = null;
                Dictionary<string, object> error = null;
                switch (method)
                {
                    case "initialize":
                        result = new Dictionary<string, object>
                        {
                            ["protocolVersion"] = prms != null && prms.TryGetValue("protocolVersion", out object pv) ? pv : "2025-06-18",
                            ["capabilities"] = new Dictionary<string, object> { ["tools"] = new Dictionary<string, object>() },
                            ["serverInfo"] = new Dictionary<string, object> { ["name"] = McpSetup.Server, ["title"] = "말랑말랑 SoriAmp", ["version"] = AppUpdater.CurrentVersion },
                            ["instructions"] = Instructions,
                        };
                        break;
                    case "ping":
                        result = new Dictionary<string, object>();
                        break;
                    case "tools/list":
                        result = new Dictionary<string, object> { ["tools"] = Tools };
                        break;
                    case "tools/call":
                        result = Call(prms);
                        break;
                    default:
                        error = new Dictionary<string, object> { ["code"] = -32601, ["message"] = "Method not found: " + method };
                        break;
                }
                var reply = new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id };
                if (error != null) reply["error"] = error; else reply["result"] = result;
                output.WriteLine(json.Serialize(reply));
            }
            return 0;
        }

        static Dictionary<string, object> Call(Dictionary<string, object> prms)
        {
            string name = prms != null && prms.TryGetValue("name", out object n) ? n as string : null;
            var args = prms != null && prms.TryGetValue("arguments", out object a) ? a as Dictionary<string, object> : null;
            string text;
            bool isError = false;
            try
            {
                if (!Tools.OfType<Dictionary<string, object>>().Any(t => (string)t["name"] == name)) throw new AppException("알 수 없는 도구: " + name);
                var reply = Send(name, args ?? new Dictionary<string, object>());
                if (reply.TryGetValue("ok", out object ok) && ok is bool b && b)
                {
                    var r = reply.TryGetValue("result", out object v) ? v : null;
                    text = r is string s ? s : Settings.Json().Serialize(r);
                }
                else
                {
                    isError = true;
                    text = reply.TryGetValue("error", out object e) ? Convert.ToString(e) : "실패";
                }
            }
            catch (Exception e)
            {
                isError = true;
                text = e.Message;
            }
            return new Dictionary<string, object>
            {
                ["content"] = new object[] { new Dictionary<string, object> { ["type"] = "text", ["text"] = text } },
                ["isError"] = isError,
            };
        }

        /// 실행 중인 SoriAmp에 요청을 보내고 답을 받음. 앱이 꺼져 있으면 켜고 최대 20초 기다림
        static Dictionary<string, object> Send(string tool, Dictionary<string, object> args)
        {
            var request = Settings.Json().Serialize(new Dictionary<string, object> { ["tool"] = tool, ["args"] = args });
            NamedPipeClientStream pipe = Connect(500);
            if (pipe == null)
            {
                // 셸로 켬: 이 프로세스의 표준 입출력 핸들이 앱에 물려 남지 않게(에이전트가 연결 종료를 알아채게)
                Process.Start(new ProcessStartInfo(Application.ExecutablePath) { UseShellExecute = true });
                var until = DateTime.Now.AddSeconds(20);
                while (pipe == null && DateTime.Now < until) pipe = Connect(1000);
                if (pipe == null) throw new AppException("SoriAmp를 켜지 못했음");
            }
            using (pipe)
            {
                var bytes = new UTF8Encoding(false).GetBytes(request + "\n");
                pipe.Write(bytes, 0, bytes.Length);
                pipe.Flush();
                string line = new StreamReader(pipe, new UTF8Encoding(false)).ReadLine();
                return Settings.Json().DeserializeObject(line ?? "") as Dictionary<string, object> ?? throw new AppException("SoriAmp가 답하지 않음");
            }
        }

        static NamedPipeClientStream Connect(int timeoutMs)
        {
            var pipe = new NamedPipeClientStream(".", ControlServer.PipeName, PipeDirection.InOut);
            try
            {
                pipe.Connect(timeoutMs);
                return pipe;
            }
            catch
            {
                pipe.Dispose();
                Thread.Sleep(Math.Min(timeoutMs, 300));
                return null;
            }
        }
    }
}
