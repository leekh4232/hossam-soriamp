import Foundation

/// `SoriAmp mcp`: AI 에이전트(Claude Code·Codex 등)가 띄우는 stdio MCP 서버
/// 도구를 부르면 실행 중인 SoriAmp에 제어 소켓으로 넘기고, 앱이 꺼져 있으면 켠 뒤 넘김
/// 표준 출력에는 JSON-RPC 메시지만 씀(한 줄에 하나)
enum McpServer {
    private static let instructions = """
    SoriAmp 음악 플레이어를 조작하고 유튜브 영상·재생목록을 mp3·mp4로 받는다.
    - 지금 상태는 status, 재생 조작은 playback·seek·set, 곡 넣기는 open, 목록은 playlist·play_index
    - 받기는 download 하나로 목록에 넣고 정보를 가져와 바로 시작한다. 진행은 download_status로 본다. 받기는 오래 걸릴 수 있으니 몇십 초 간격으로 확인한다
    - 받기 창이 열려 사용자도 진행을 볼 수 있다. 저장 폴더를 정하지 않으면 사용자가 받기 창에서 정한 폴더(기본: 내려받기 폴더)에 저장한다
    - 본인이 올린 영상이거나 내려받기가 허용된 영상만 받는다
    """

    private static func prop(_ type: String, _ description: String?) -> [String: Any] {
        var p: [String: Any] = ["type": type]
        if let description { p["description"] = description }
        return p
    }

    private static func choice(_ description: String, _ values: String...) -> [String: Any] {
        ["type": "string", "enum": values, "description": description]
    }

    private static func array(_ itemType: String, _ description: String) -> [String: Any] {
        ["type": "array", "items": prop(itemType, nil), "description": description]
    }

    private static func tool(_ name: String, _ description: String, _ props: [String: Any], _ required: String...) -> [String: Any] {
        var schema: [String: Any] = ["type": "object", "properties": props]
        if !required.isEmpty { schema["required"] = required }
        return ["name": name, "description": description, "inputSchema": schema]
    }

    static let tools: [[String: Any]] = [
        tool("status", "재생 상태(opening·playing·paused·stopped, 곡·위치·볼륨·셔플·반복)와 받기 진행 요약을 본다", [:]),
        tool("playback", "재생 조작", [
            "action": choice("할 일", "play", "pause", "toggle", "stop", "next", "previous", "next_album", "previous_album"),
        ], "action"),
        tool("seek", "지금 곡의 위치를 옮긴다. seconds(절대 위치) 또는 delta(앞뒤로 몇 초) 중 하나", [
            "seconds": prop("number", "옮길 위치(초)"),
            "delta": prop("number", "지금 위치에서 더하거나 뺄 초. 예: -10"),
        ]),
        tool("set", "볼륨·셔플·반복·이퀄라이저를 바꾼다. 준 값만 바뀐다", [
            "volume": prop("number", "0~100"),
            "shuffle": prop("boolean", "셔플"),
            "repeat": prop("boolean", "목록 반복"),
            "eq": prop("boolean", "이퀄라이저 켜기"),
        ]),
        tool("open", "음악 파일·폴더·재생목록 파일·유튜브 주소·인터넷 라디오 주소를 재생목록에 넣는다", [
            "items": array("string", "절대 경로나 http(s) 주소 목록. 유튜브 재생목록 주소와 재생목록 안의 영상 주소(watch?v=…&list=…)는 재생목록 전체를 넣는다. 영상 하나만 넣으려면 list를 뺀 주소를 쓴다. 자동 믹스(RD·UL)는 50곡까지만 넣고, 개인 목록(LL·WL)이 붙은 영상 주소는 영상만 넣는다. 영상 하나를 넣을 때 챕터가 둘 이상이면 챕터마다 한 곡으로 나누어 넣는다"),
            "replace": prop("boolean", "true면 지금 목록을 바꾸고 첫 곡부터 재생(재생목록 안의 영상 주소면 그 영상부터). 기본 false(뒤에 붙임)"),
        ], "items"),
        tool("playlist", "재생목록의 곡을 본다", [
            "offset": prop("integer", "시작 위치(0부터). 기본 0"),
            "limit": prop("integer", "최대 개수. 기본 50, 최대 500"),
        ]),
        tool("play_index", "재생목록의 index번째(0부터) 곡을 재생한다", [
            "index": prop("integer", "곡 위치(0부터)"),
        ], "index"),
        tool("show", "SoriAmp 창을 앞으로 띄운다", [
            "window": choice("띄울 창. 기본 main", "main", "downloads"),
        ]),
        tool("download", "유튜브 영상·재생목록을 받기 목록에 넣고, 정보를 가져온 뒤 받기를 시작한다. 받는 중이면 넣기만 한다", [
            "urls": array("string", "유튜브 영상·재생목록 주소"),
            "format": choice("mp3(320kbps 음원, 기본) 또는 mp4(영상)", "mp3", "mp4"),
            "quality": choice("mp4 화질. 기본 최고", "최고", "2160p", "1440p", "1080p", "720p", "480p"),
            "codec": choice("mp4 코덱. best(AV1·VP9 포함, 기본) 또는 compatible(H.264·AAC)", "best", "compatible"),
            "chapters": choice("유튜브 챕터 처리. 기본: mp3는 split(챕터별 파일), mp4는 embed(한 파일에 표시). 챕터가 없으면 무시", "off", "embed", "split"),
            "accurate_split": prop("boolean", "mp4 챕터 분할을 다시 인코딩해 정확히 자름(느림)"),
            "cover": prop("boolean", "mp3에 썸네일 커버 넣기. 기본 true"),
            "name": prop("string", "저장 이름(항목이 하나일 때만). 비우면 영상 제목"),
            "chapter_text": prop("string", "유튜브 챕터 대신 쓸 챕터 목록(항목이 하나일 때만). 한 줄에 'MM:SS 가수 - 곡명' 또는 'H:MM:SS 제목'"),
            "save": choice("저장 방식(부를 때마다 정함, 빼면 each). each(각각), merge(한 파일로 병합), album(한 앨범 폴더로 묶기, mp3만)", "each", "merge", "album"),
            "merge_name": prop("string", "병합 파일 이름"),
            "album_name": prop("string", "앨범 이름"),
            "album_dir": prop("string", "기존 앨범 폴더에 넣을 때 그 폴더의 절대 경로(save=album)"),
            "album_position": prop("integer", "기존 앨범의 몇 번째 곡 뒤에 넣을지(0이면 맨 앞, 빼면 맨 뒤)"),
            "outdir": prop("string", "저장 폴더 절대 경로. 빼면 받기 창의 설정"),
            "jobs": prop("integer", "동시에 받을 개수 1~8. 기본 3"),
            "whole_playlist": prop("boolean", "영상+재생목록 주소(watch?v=…&list=…)일 때 재생목록 전체를 받음. 기본 true. 영상 하나만 받으려면 false. 자동 믹스(RD·UL)는 50곡까지만 받고, 개인 목록(LL·WL)은 항상 영상만"),
            "cookies_browser": choice("로봇 확인·연령 제한 영상용 로그인 정보를 읽을 브라우저", "none", "chrome", "safari", "edge", "firefox", "brave", "whale"),
            "start": prop("boolean", "false면 목록에 넣기만 함. 기본 true"),
            "wait_seconds": prop("integer", "정보를 가져올 때까지 기다릴 최대 초. 기본 180"),
        ], "urls"),
        tool("download_start", "받기 목록에 있는 항목을 받기 시작한다(ids를 빼면 체크된 항목 전부)", [
            "ids": array("integer", "download_status의 항목 id"),
        ]),
        tool("download_status", "받기 목록·진행률·마지막 결과(저장한 파일, 실패 이유)를 본다", [:]),
        tool("download_stop", "받는 중인 작업을 멈춘다. 만들다 만 파일은 지운다", [:]),
        tool("download_clear", "받기 목록을 비운다(받는 중인 항목은 남김)", [
            "done_only": prop("boolean", "true면 완료한 항목만 지움"),
        ]),
    ]

    private static func emit(_ obj: [String: Any]) {
        FileHandle.standardOutput.write(Data((Json.text(obj) + "\n").utf8))
    }

    static func run() -> Int32 {
        while let line = readLine(strippingNewline: true) {
            if line.trimmingCharacters(in: .whitespaces).isEmpty { continue }
            guard let parsed = Json.parse(line) else {
                emit(["jsonrpc": "2.0", "id": NSNull(), "error": ["code": -32700, "message": "Parse error"] as [String: Any]])
                continue
            }
            guard let msg = parsed as? [String: Any] else { continue }
            // 알림(id 없음)에는 답하지 않음
            guard let id = msg["id"], !(id is NSNull) else { continue }
            let method = msg["method"] as? String
            let params = msg["params"] as? [String: Any]
            var result: Any?
            var error: [String: Any]?
            switch method {
            case "initialize":
                result = [
                    "protocolVersion": params?["protocolVersion"] ?? "2025-06-18",
                    "capabilities": ["tools": [String: Any]()],
                    "serverInfo": ["name": "soriamp", "title": "Hossam SoriAmp", "version": AppUpdater.currentVersion],
                    "instructions": instructions,
                ] as [String: Any]
            case "ping":
                result = [String: Any]()
            case "tools/list":
                result = ["tools": tools]
            case "tools/call":
                result = call(params)
            default:
                error = ["code": -32601, "message": "Method not found: " + (method ?? "")]
            }
            var reply: [String: Any] = ["jsonrpc": "2.0", "id": id]
            if let error { reply["error"] = error } else { reply["result"] = result ?? NSNull() }
            emit(reply)
        }
        return 0
    }

    private static func call(_ params: [String: Any]?) -> [String: Any] {
        let name = params?["name"] as? String
        let args = params?["arguments"] as? [String: Any] ?? [:]
        var text: String
        var isError = false
        do {
            guard tools.contains(where: { $0["name"] as? String == name }) else { throw DownloadError("알 수 없는 도구: " + (name ?? "")) }
            let reply = try send(name ?? "", args)
            if let ok = reply["ok"] as? Bool, ok {
                let r = reply["result"]
                text = (r as? String) ?? Json.text(r ?? NSNull())
            } else {
                isError = true
                text = reply["error"] as? String ?? "실패"
            }
        } catch {
            isError = true
            text = error.localizedDescription
        }
        return ["content": [["type": "text", "text": text]], "isError": isError]
    }

    /// 실행 중인 SoriAmp에 요청을 보내고 답을 받음. 앱이 꺼져 있으면 켜고 최대 20초 기다림
    private static func send(_ tool: String, _ args: [String: Any]) throws -> [String: Any] {
        let request = Json.text(["tool": tool, "args": args])
        let path = ControlServer.socketPath
        var fd = Socket.connect(path)
        if fd == nil {
            launchApp()
            let until = Date().addingTimeInterval(20)
            while fd == nil && Date() < until {
                Thread.sleep(forTimeInterval: 0.5)
                fd = Socket.connect(path)
            }
        }
        guard let c = fd else { throw DownloadError("SoriAmp를 켜지 못했음") }
        defer { close(c) }
        Socket.write(c, request + "\n")
        // 다 보냈음을 알림(앱은 한 줄만 읽으므로 없어도 되지만 확실히 끝을 알림)
        shutdown(c, SHUT_WR)
        guard let line = Socket.readLine(c), let reply = Json.parse(line) as? [String: Any] else {
            throw DownloadError("SoriAmp가 답하지 않음")
        }
        return reply
    }

    /// 이 실행 파일이 든 앱 묶음(.app)을 켬. 묶음이 아니면(swift run) 실행 파일을 직접 띄움
    /// 표준 입출력을 넘기지 않아 에이전트가 연결 종료를 알아챌 수 있게 함
    private static func launchApp() {
        let p = Process()
        let bundle = Bundle.main.bundleURL
        if bundle.pathExtension == "app" {
            p.executableURL = URL(fileURLWithPath: "/usr/bin/open")
            p.arguments = [bundle.path]
        } else {
            p.executableURL = URL(fileURLWithPath: CommandLine.arguments[0]).standardizedFileURL
            p.arguments = []
        }
        p.standardInput = FileHandle.nullDevice
        p.standardOutput = FileHandle.nullDevice
        p.standardError = FileHandle.nullDevice
        try? p.run()
    }
}
