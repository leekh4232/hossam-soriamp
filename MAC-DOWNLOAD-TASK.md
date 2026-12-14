# Mac판 유튜브 받기·MCP 서버 작업 지시서

Windows판에 넣은 "유튜브 받기" 창과 MCP 서버(`SoriAmp mcp`)를 Mac판(`mac/`)에 옮겨 둔 코드를 Mac에서 빌드·확인하는 작업임. 코드는 Windows 컴퓨터에서 작성했고 한 번도 컴파일하지 않았음. Mac 컴퓨터에서 이 저장소를 받아 이 문서대로 수행함

## 작업 순서

### 1. 준비

- `git pull`로 최신 `main`을 받음
- `uname -s`가 `Darwin`인지 확인함
- `mac/` 아래 파일만 고침. `windows/`는 읽기만 함(CLAUDE.md 규칙)
- `MAC-TRAY-TASK.md`(메뉴 막대 아이콘)도 남아 있으면 같은 세션에서 먼저 끝냄. 이 작업의 메뉴 막대 메뉴 항목이 그 위에 얹힘
- 기준 구현: Windows판 `windows/src/App/Download/`, `windows/src/App/Remote/`, `windows/src/App/UI/DownloadWindow.cs`, `windows/src/App/UI/Tube/`, `windows/src/Core/DownloadText.cs`

### 2. 빌드와 테스트

- `cd mac && Scripts/test.sh`로 테스트함. 새 테스트 6개(`DownloadTextTests`의 `받기_…`)의 기대값은 Windows판 테스트와 같음
- `Scripts/build-app.sh`로 `build/SoriAmp.app`을 만듦
- 컴파일 오류는 아래 「컴파일이 의심스러운 부분」부터 봄. 동작은 Windows판과 같게 맞춤

### 3. 확인

- `build/SoriAmp.app`을 실행해 「직접 확인할 항목」을 모두 해 봄
- `ffmpeg`가 없으면 `brew install ffmpeg`로 먼저 설치함

### 4. 마무리

- 맨 위 `README.md`의 `### 유튜브 받기` 절에서 "지금은 Windows판에 들어 있고 macOS판은 준비 중입니다." 줄을 지움
- 같은 파일 `### AI 에이전트로 조작(MCP)` 절은 Windows 기준으로 쓰여 있음(`SoriAmp.exe mcp`, "Windows 사용자만", 등록 방법 링크). Mac판도 쓸 수 있게 고칠지 사용자에게 물어봄
- 이 지시서(`MAC-DOWNLOAD-TASK.md`)를 지우는 것까지 한 커밋에 담음
- 커밋 메시지 예: `Mac판: 유튜브 받기 창과 MCP 서버`
- 릴리스(태그 push)는 사용자에게 물은 뒤 함

## 작성한 파일

### 새 파일

- `mac/Sources/SoriAmpCore/DownloadText.swift`: 제목 정리, 파일 이름, 챕터 읽기·쓰기, 곡 정보·태그, 주소 나누기, 오류 문구(Windows `DownloadText.cs`)
- `mac/Sources/SoriAmp/Download/Engine.swift`: yt-dlp·ffmpeg 실행, 받기·변환·분할·병합, 커버, 중지(프로세스 트리 강제 종료)
- `mac/Sources/SoriAmp/Download/Job.swift`: 항목(`DownloadItem`), 저장 설정, 앨범 묶기(`AlbumBuilder`), 작업 실행(`JobRunner`), 에이전트 정리(`AgentCleanup`)
- `mac/Sources/SoriAmp/Download/Downloads.swift`: 받기 목록·설정·기록을 받기 창과 MCP가 함께 씀
- `mac/Sources/SoriAmp/UI/TubeKit.swift`: 받기 창 부품(색, 단추, 선택 묶음, 글 칸, 드롭다운, 체크, 카드, 알림 띠, 탭)
- `mac/Sources/SoriAmp/UI/DownloadWindow.swift`: 받기 창(SwiftUI, `NSHostingController`)
- `mac/Sources/SoriAmp/Remote/ControlServer.swift`: 앱 안의 제어 소켓과 도구 동작
- `mac/Sources/SoriAmp/Remote/McpServer.swift`: `SoriAmp mcp` stdio MCP 서버

### 고친 파일

- `mac/Sources/SoriAmpCore/ID3.swift`: `setFrames(_:to:)`(앨범·트랙 태그 덮어쓰기), `frameText(_:in:)` 추가
- `mac/Tests/SoriAmpCoreTests/CoreTests.swift`: `DownloadTextTests` 6개 추가
- `mac/Sources/SoriAmp/main.swift`: `mcp` 인자면 창 없이 MCP 서버로만 돎, 시작할 때 제어 소켓을 열고 끝낼 때 받기 중지·소켓 삭제
- `mac/Sources/SoriAmp/UI/Menus.swift`: 파일 메뉴 "유튜브 받기 (mp3·mp4)…"(`⌘D`), 메뉴 막대 아이콘 메뉴 "유튜브 받기…"
- `mac/Sources/SoriAmp/UI/PlaylistView.swift`: 재생목록 MISC 메뉴 "선택한 유튜브 곡 받기"
- `mac/README.md`: 단축키 `⌘D`, `### 유튜브 받기`, `### AI 에이전트 연결`, 구조 설명

## Mac판에서 다르게 한 부분

- 제어 통로: Windows의 이름 있는 파이프 대신 유닉스 소켓 `~/Library/Application Support/SoriAmp/control.sock`(권한 0600). 연결 하나에 요청 한 줄, 응답 한 줄
- 앱이 꺼져 있으면 MCP 서버가 `/usr/bin/open <SoriAmp.app>`으로 켜고 최대 20초 기다림. `.app` 밖에서 돌면(`swift run`) 실행 파일을 직접 띄움
- 기본 저장 폴더 `~/Downloads`
- 로그인 정보 브라우저 목록에 Safari를 더함(`--cookies-from-browser safari`). MCP `cookies_browser`에도 `safari`를 더함
- 에이전트 정리: `run.command` 스크립트를 임시 폴더에 쓰고 `open -a Terminal`로 엶. 에이전트 실행 파일은 PATH와 `~/.local/bin`, `/opt/homebrew/bin`, `/usr/local/bin`, `~/.npm-global/bin`, `~/.claude/local`, `~/.volta/bin`, `~/.bun/bin`, `~/.nvm/versions/node/*/bin`에서 찾음
- 받는 동안 잠자기 막기: `ProcessInfo.beginActivity`
- 더 좋은 mp3가 있을 때 지우는 파일은 휴지통으로(`FileManager.trashItem`)
- 테마: 창의 `appearance`를 바꿔 고정(시스템 설정 따름·밝게·어둡게). 바꿀 때 창을 다시 열지 않음
- 재생목록 질문 창 단추: [이 영상만](기본) [재생목록 전체] [넣지 않음]

## 직접 확인할 항목

### 모양

창은 Windows판과 같은 색·크기·둥근 모서리로 그려야 함. 기준값은 아래와 같음

- 밝은 테마: 창 바탕 `#f3f4f6`, 카드 `#ffffff`(테두리 `#e3e5e9`, 둥근 모서리 14), 글 칸·보조 바탕 `#f1f2f5`, 글자 `#16181b`, 보조 글자 `#5f6672`, 흐린 글자 `#9aa1ab`, 강조 빨강 `#e5383b`(마우스 올리면 `#cc2d30`), 고른 행 `#fbe9e9`
- 어두운 테마: 창 바탕 `#0e1012`, 카드 `#16181b`(테두리 `#2a2e34`), 보조 바탕 `#1e2125`, 글자 `#e9ebee`, 보조 글자 `#a0a6ae`, 흐린 글자 `#6c727a`, 강조 빨강 `#ef4444`, 고른 행 `#2a1c1d`
- 배치: 위에서부터 머리줄(빨간 둥근 사각형 표식 34pt, "유튜브 받기" 19pt 굵게, 설명 한 줄, 오른쪽에 "필수 도구 준비됨"·"yt-dlp <버전>" 칩과 [도구 ▾]), 알림 띠, 주소 카드(큰 글 칸, mp3/mp4 선택, 빨간 [목록에 추가]), 가운데 목록 카드(왼쪽 약 63%)와 설정 카드(오른쪽 37%, 최소 400pt, 탭 "항목 설정·저장·기록", 고른 탭은 빨간 밑줄), 맨 아래 진행 카드(상태 글, 둥근 진행 막대, [저장 폴더 열기] [받기 시작 (N)])
- 단추: 빨간 단추는 둥근 모서리 9, 흰 글자. 테두리 단추는 보조 바탕 + 테두리. 글 칸은 눌러 쓰는 동안 테두리가 빨강
- 목록 표: 머리줄 36pt(제목·길이·형식·챕터·상태), 행 54pt, 제목 두 줄(굵은 제목 + 채널 이름 11pt), 상태 앞 점 색(완료 초록 ●, 실패 빨강 ●, 중지 주황 ●, 대기 ○), 받는 중이면 상태 칸에 글과 % 그리고 얇은 빨간 진행 막대
- 빈 목록: 가운데 "⇣", "받을 영상이 아직 없습니다", 안내 두 줄
- [도구 ▾] → 테마 세 가지를 바꿔 보며 두 테마 모두 글자가 바탕에 묻히지 않는지, 제목 표시줄도 함께 바뀌는지 봄

### 목록과 항목 설정

- 영상 주소 하나, 여러 줄 주소, 브라우저 주소 끌어다 놓기, 목록에서 `⌘V`가 모두 목록에 들어감
- 영상+재생목록 주소(`watch?v=…&list=PL…`) → 질문 창이 뜨고 세 단추가 각각 맞게 동작함. 자동 믹스(`list=RD…`)는 묻지 않고 영상만 들어감
- 재생목록 주소 → "재생목록에서 N개 항목을 찾았습니다" 기록과 함께 안의 영상으로 펼쳐짐
- 행 누르기·`⌘`누르기·`⇧`누르기로 고르기, 체크 칸 누르기, `Delete`로 빼기, 오른쪽 클릭 메뉴 6개 항목
- 항목을 고르면 오른쪽 "항목 설정"이 채워지고, 형식을 mp4로 바꾸면 화질·코덱 줄이 나타나고 커버 줄이 사라짐
- 챕터 목록 칸을 고치면 "저장될 이름 미리보기"와 챕터 안내 문구가 바로 바뀜. 틀린 줄을 넣으면 빨간 오류 문구가 나옴

### 받기

- 챕터 있는 영상을 mp3 "챕터별 파일로 분할"로 받음 → 폴더 안에 `01 - …mp3`부터 번호순 파일, 각 파일이 320kbps, 제목·가수·앨범·트랙 번호 태그와 썸네일 커버가 들어감(Finder 정보 가져오기나 `ffprobe`로 확인)
- 같은 영상을 mp3 "한 파일에 챕터 표시"로 받음 → 한 파일에 챕터가 들어감
- mp4 화질 1080p·코덱 "호환 우선"으로 받음 → `ffprobe`에서 1080p, H.264·AAC
- 두 항목을 "하나로 병합"으로 받음 → 한 파일, 항목마다 챕터
- 세 항목을 "한 앨범으로 묶기" 새 앨범으로 받음 → 폴더 하나에 01~03, 앨범 태그 같음, 트랙 태그 `1/3` 형식
- 그 앨범 폴더를 "기존 앨범에 추가"로 고르고 "1번 곡 뒤"에 한 곡 더 받음 → 모든 곡의 파일 번호와 트랙 태그가 1~4로 다시 매겨짐
- 받는 중 [중지] → 몇 초 안에 `ps aux | grep yt-dlp`에 남은 프로세스가 없고, 상태가 "중지됨", 만들다 만 파일이 남지 않음
- 받기가 끝나면 결과 알림 띠가 뜨고, 창이 뒤에 있으면 Dock 아이콘이 한 번 튐
- "다 받으면 SoriAmp 재생목록 끝에 추가"를 켜면 받은 파일이 재생목록에 들어감
- 재생목록에서 유튜브 곡을 고르고 MISC → "선택한 유튜브 곡 받기" → 받기 창이 그 주소로 열림. 메뉴 글자가 잘리지 않는지도 봄(MISC 메뉴 폭 78)
- 저장 폴더를 쓸 수 없는 곳(`/`)으로 바꾸고 받기 → "저장 폴더에 쓸 수 없습니다" 안내
- Claude Code가 깔려 있으면 챕터 분할 앨범을 받은 뒤 알림 띠 [에이전트로 정리] → 터미널 창이 앨범 폴더에서 열리고 claude가 프롬프트를 받아 시작함

### MCP

- `claude mcp add soriamp -s user -- "$PWD/build/SoriAmp.app/Contents/MacOS/SoriAmp" mcp`로 등록함
- SoriAmp를 끈 상태에서 Claude Code에 "SoriAmp 상태 알려 줘" → 앱이 켜지고 `status` 결과가 옴
- `download`로 짧은 영상 하나를 mp3로 받게 함 → 받기 창이 열리고 진행이 보임. `download_status`로 진행률과 끝난 뒤 `last.saved` 경로 확인
- 긴 영상을 받게 한 뒤 `download_stop` → yt-dlp가 바로 멈춤
- `playback`·`seek`·`set`·`open`·`playlist`·`play_index`·`show`·`download_clear`도 한 번씩 부름
- `ls -l ~/Library/Application\ Support/SoriAmp/control.sock` 권한이 `srw-------`
- 터미널에서 `echo '{"jsonrpc":"2.0","id":1,"method":"tools/list"}' | build/SoriAmp.app/Contents/MacOS/SoriAmp mcp`가 JSON 한 줄만 내놓음(다른 글자가 섞이면 안 됨)

## 컴파일이 의심스러운 부분

- `Download/Engine.swift` `parallel`: `Thread { }` 블록이 `@Sendable`로 검사되면 캡처한 값에 경고·오류가 날 수 있음. 카운터는 `Counter` 클래스로 감쌌음
- `Download/Engine.swift` `run`: `Process` 출력 읽기를 `DispatchQueue.global().async`와 `DispatchGroup`으로 함. 캡처한 `var`를 블록 안에서 고침
- `Download/Engine.swift`, `Job.swift`: 삼항 연산자 앞의 `try` 위치(`try cond ? f() : g()`)
- `Download/Job.swift` `JobRunner.runInner`: `let album: AlbumBuilder?`를 `do`/`catch`와 `else`에서 한 번씩 정함(확정 초기화 검사)
- `Remote/ControlServer.swift` `Socket`: `sockaddr_un`의 `sun_path`에 경로를 복사하는 부분(`withUnsafeMutableBytes(of:)`), `bind`·`connect`에 넘길 때 `withMemoryRebound`
- `Remote/ControlServer.swift` `Commands.onMain`: `DispatchQueue.main.sync(execute:)`에 `throws` 클로저를 넘김(`rethrows`)
- `Remote/ControlServer.swift`, `McpServer.swift`: `[String: Any]` 사전 안의 `NSNull()`·삼항 연산자 값에 붙인 `as Any`. JSON으로 바꿀 때 `JSONSerialization.isValidJSONObject`로 먼저 확인함
- `Remote/McpServer.swift`: 전역 `readLine(strippingNewline:)`과 `Socket.readLine`이 이름이 같음. 엉뚱한 쪽으로 풀리면 `Swift.readLine`으로 적음
- `UI/TubeKit.swift`: `Palette`의 여러 속성을 한 줄에 선언한 멤버별 초기화, `@FocusState`를 둔 뷰는 초기화 함수를 직접 둠
- `UI/DownloadWindow.swift`: `.onDrop(of: [.url, .plainText])`의 `NSItemProvider.loadObject(ofClass: URL.self / String.self)`, `.onPasteCommand(of:)`, `.onDeleteCommand`, `.focusable()`·`.focusEffectDisabled()`, `.onChange(of:) { _, new in }`(macOS 14 형식)
- `UI/DownloadWindow.swift`: SwiftUI `.contextMenu` 안에서 `NSMenuItem`을 `Button`으로 바꾸고 `ActionItem.perform()`이 `NSApp.sendAction`으로 원래 동작을 부름
- `UI/DownloadWindow.swift`: `NSHostingController.sizingOptions = []`. 창이 내용 크기로 줄어들면 이 줄과 `setContentSize`를 봄
- 드롭다운과 [도구 ▾] 메뉴는 `NSMenu.popUp(positioning:at:in: nil)`으로 마우스 자리에 띄움. 메뉴가 엉뚱한 곳에 뜨면 화면 좌표 처리를 봄

## 남겨 둔 일

- 앱을 끝낼 때 받기를 멈추는 프로세스 종료가 비동기라, 받는 중에 `⌘Q`로 끝내면 yt-dlp·ffmpeg가 남을 수 있음. 확인해서 남으면 종료 때만 동기로 죽이게 고침
