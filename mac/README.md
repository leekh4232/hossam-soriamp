# 말랑말랑 SoriAmp macOS판

macOS 14 이상, Apple Silicon(M1 이후) 맥에서 돌아가는 말랑말랑 SoriAmp입니다. Intel 맥은 지원하지 않습니다. 기능 소개는 [저장소의 README](../README.md)에 있습니다.

## 설치

### Homebrew로 설치

맥에서 권장하는 방법임. [Homebrew](https://brew.sh/)가 없으면 터미널에서 아래 명령으로 먼저 설치하고, 끝에 나오는 「Next steps」의 명령까지 실행함

```sh
/bin/bash -c "$(curl -fsSL https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh)"
```

이어서 앱을 설치함. 서명이 없는 앱이라 처음 열기 전에 둘째 명령을 한 번 실행함. 이 명령은 macOS의 확인 절차를 건너뛰므로 이 방법으로 받은 앱에만 써야 함

```sh
brew install --cask leekh4232/tap/mallang-soriamp
xattr -dr com.apple.quarantine "/Applications/말랑말랑 SoriAmp.app"
```

직접 받은 앱이 「응용 프로그램」 폴더에 있으면 설치가 멈춤. 앱을 끝내고 휴지통으로 옮긴 뒤 다시 설치함. 설정은 남음

### 업데이트와 삭제

- 맥 업데이트: 앱 안의 자동 업데이트. 직접 확인할 때는 ☰ 단추, 오른쪽 클릭 메뉴, 화면 맨 위 메뉴, 메뉴 막대 아이콘의 「업데이트 확인…」
- 맥 삭제: `brew uninstall --cask mallang-soriamp`

지우기 전에 AI(MCP) 등록을 끄고 앱을 끝냄. 설정은 지워지지 않음

### 직접 내려받기

1. [릴리스 페이지](https://github.com/leekh4232/mallang-soriamp/releases/latest)에서 `mallang-soriamp-<버전>.zip`을 받아 풉니다.
2. `말랑말랑 SoriAmp.app`을 응용 프로그램 폴더로 옮깁니다.
3. 처음 열 때 macOS가 "확인되지 않은 개발자" 경고를 띄웁니다. 시스템 설정 → 개인정보 보호 및 보안에서 "그래도 열기"를 누르면 그다음부터는 바로 열립니다.

SoriAmp는 Apple 개발자 인증서 대신 임시 서명을 쓰기 때문에 처음 한 번 이 과정이 필요합니다. 앱이 스스로 받는 업데이트에는 이 경고가 뜨지 않습니다.

### 필요한 도구

유튜브와 라디오, ogg·opus 같은 형식을 재생하려면 ffmpeg가 있어야 합니다.

```bash
brew install ffmpeg
```

yt-dlp와 deno는 SoriAmp가 처음 켤 때 알아서 받습니다.

## 사용법

### 단축키

글자 단축키는 한글 입력 상태에서도 듣습니다.

| 키 | 동작 |
| --- | --- |
| `Z` `X` `C` `V` `B` | 이전 곡, 재생, 일시정지, 정지, 다음 곡 |
| `⇧Z` `⇧B` | 이전 앨범, 다음 앨범 |
| `Space` | 재생과 일시정지 |
| `←` `→` | 5초 뒤로, 앞으로 |
| `↑` `↓` | 볼륨 올리기, 내리기 |
| `S` `R` | 셔플, 반복 |
| `J` | 곡 찾아 이동 |
| `L` 또는 `⌘O` | 파일 열기 |
| `⌘⇧O` | 폴더 열기 |
| `⌘L` | 파일을 재생목록에 추가 |
| `⌘S` | 재생목록 저장 |
| `⌘U` | 주소 열기(유튜브·라디오) |
| `⌘⇧R` | 라디오 찾기 |
| `⌘D` | 유튜브 받기 |
| `⌘I` | 파일 정보 |
| `⌘⌥E` `⌘⌥P` | 이퀄라이저 창, 재생목록 창 |
| `⌘⌥L` | 가사 창 |
| `⌘=` `⌘-` `⌘0` | 크게, 작게, 기본 크기 |
| `⌃W` `⌃A` | 메인 창 접기, 항상 위에 |
| `⌘,` | 환경설정 |

### 메뉴 막대 아이콘

메인 창의 닫기 버튼을 누르면 창만 숨기고 메뉴 막대에 남아 재생을 이어 갑니다. 숨긴 동안에는 Dock에서도 빠집니다. 앱을 끝내려면 메뉴의 `종료`나 `⌘Q`를 누릅니다.

- 메뉴 막대 아이콘을 누르면 숨긴 창이 다시 열립니다. 숨기기 전에 보이던 이퀄라이저·재생목록 창도 함께 열립니다.
- 아이콘을 오른쪽 클릭하면 지금 곡 제목, 재생·일시정지·정지·이전·다음 곡과 앨범, 셔플·반복, 취침 타이머, 출력 장치, 파일·폴더·주소 열기, 유튜브 받기, 가사, AI 연결, 환경설정, 불편한 점 보내기, 창 열기·숨기기, 종료 메뉴가 나옵니다.
- 아이콘에 마우스를 올리면 지금 곡 제목이 보입니다.

### 지금 재생 중

키보드의 재생·이전·다음 키, AirPods, 제어 센터의 "지금 재생 중"에서 SoriAmp를 조작합니다. 제어 센터에는 곡 제목, 가수, 앨범 아트, 재생 위치가 나옵니다.

### Last.fm 연결

Last.fm은 앱마다 API 키를 따로 받아야 해서 직접 만든 키를 넣어야 합니다.

1. 환경설정의 Last.fm 탭에서 "API 키 만들기 페이지 열기"를 누르고 Last.fm에 로그인해 API 계정을 만듭니다. 이름과 설명만 적으면 되고 주소 칸은 비워 둬도 됩니다.
2. 받은 API 키와 Shared secret을 넣고 "연결"을 누릅니다.
3. 브라우저에 뜬 Last.fm 페이지에서 허용한 뒤 SoriAmp의 확인 창에서 확인을 누릅니다.

비밀값과 로그인 정보는 macOS 키체인에 저장합니다. 앱을 업데이트한 뒤 처음 기록할 때 키체인 접근을 묻는 창이 뜨면 "항상 허용"을 누르면 됩니다.

### 사용법 보기

메뉴 막대의 "도움말 → 사용법"을 누르면 기본 브라우저에 [사용법 매뉴얼](https://hossam.kr/apps/mallang-soriamp/manual.html)이 열립니다.

### 불편한 점 보내기

말랑말랑 SoriAmp 메뉴, 메인 창의 오른쪽 클릭 메뉴, 메뉴 막대 아이콘의 메뉴에서 "불편한 점 보내기"를 누릅니다.

1. 제목과 내용을 적고 [전송]을 누릅니다. 이 앱의 GitHub 저장소에 공개 이슈로 등록되므로 비밀번호나 개인 정보는 적지 않습니다.
2. 로그인하지 않았으면 브라우저에 GitHub 페이지가 열립니다. 창에 보이는 코드를 넣고 허용하면 이어서 보냅니다.
3. 등록되면 이슈 번호와 링크가 나옵니다.

- 쓰던 글은 `~/Library/Application Support/mallang-soriamp/feedback-draft.json`에 두고 등록되면 지웁니다.
- 로그인 정보는 macOS 키체인에 저장합니다. 키체인을 쓸 수 없으면 저장하지 않고 앱이 켜져 있는 동안만 기억합니다.
- [로그아웃]은 이 컴퓨터의 로그인 정보만 지웁니다. 앱에 준 허용까지 거두려면 [GitHub 설정](https://github.com/settings/apps/authorizations)에서 해제합니다.

### 다른 방법으로 열기

- Finder에서 파일이나 폴더를 창에 끌어다 놓을 수 있습니다. 메인 창에 놓으면 목록을 새로 바꾸고 바로 재생하며, 재생목록 창에 놓으면 놓은 자리에 들어갑니다.
- 브라우저의 유튜브 주소를 창에 끌어다 놓아도 됩니다.
- 터미널에서는 `"/Applications/말랑말랑 SoriAmp.app/Contents/MacOS/mallang-soriamp" <파일 또는 주소>`로 바로 재생할 수 있습니다.
- SoriAmp는 한 번에 하나만 켜집니다. 켜진 상태에서 다시 실행하면 켜져 있던 창이 앞으로 나오고, 함께 연 파일은 그 재생목록에 들어갑니다.

### 유튜브 받기

메인 창의 내려받기 버튼(꺼내기 버튼 오른쪽)이나 `⌘D`, 파일 메뉴의 "유튜브 받기"로 엽니다. 메인 창을 한 줄로 접어도 버튼이 있습니다. 메뉴 막대 아이콘의 메뉴와 재생목록 MISC 메뉴의 "선택한 유튜브 곡 받기"로도 열 수 있습니다. 창의 색은 macOS 화면 모드(밝게·어둡게)를 따르며 창 오른쪽 위 [도구] 메뉴에서 고정할 수 있습니다.

1. 위 칸에 주소를 붙여 넣고 Return을 누르거나 브라우저 주소를 창에 끌어다 놓습니다.
2. 목록에서 항목을 고르면 오른쪽 "항목 설정"에서 형식, 화질, 저장 이름, 챕터 처리를 바꿉니다. 여러 항목을 고르면 함께 바뀝니다.
3. "저장" 탭에서 저장 방식(각각·병합·앨범)과 폴더를 정합니다. 처음 저장 폴더는 `~/Downloads`입니다.
4. [받기 시작]을 누릅니다. 받는 동안 창을 닫아도 SoriAmp가 이어서 받습니다.

- 받는 데에는 ffmpeg가 필요합니다. 없으면 창 위쪽 알림 띠가 알려 줍니다.
- 저장 폴더에 제목과 가수가 같고 길이 차이가 2초 이하인 mp3가 이미 있으면 음질이 더 좋은 파일만 남깁니다. 밀려난 파일은 휴지통으로 보내고, 휴지통을 쓸 수 없는 디스크에서는 두 파일을 모두 남깁니다.
- 방송 중인 라이브는 받을 수 없으며 방송이 끝난 뒤에 받습니다. 재생목록에 섞인 라이브는 빼고 그 수를 알려 줍니다.
- 기존 앨범에 넣지 못하면 앨범은 그대로 두고 새로 받은 곡을 저장 폴더에 남깁니다.
- 로봇 확인이나 연령 제한으로 막히는 영상은 "로그인 정보"에서 유튜브에 로그인한 브라우저(Safari·Chrome 등)를 고르면 받을 수 있습니다.
- 챕터별 mp3에 뒤쪽 반복 구간이 큰 파일로 섞여 나오는 영상이 있습니다. "받은 뒤 에이전트로 자동 정리"를 켜면 설치된 Claude Code·Codex·Gemini CLI가 앨범 폴더에서 터미널 창으로 열려 그 파일을 지우고 번호를 다시 매깁니다.

### AI 에이전트 연결

SoriAmp는 MCP 서버를 함께 담고 있습니다. Claude Code나 Codex에 한 번 등록하면 말로 부탁해 SoriAmp를 조작할 수 있습니다.

#### 버튼으로 등록

1. 메인 창의 AI 연결 버튼(내려받기 버튼 오른쪽의 플러그 모양)을 누릅니다. 메인 창을 한 줄로 접어도 버튼이 있고, SoriAmp 메뉴와 메뉴 막대 아이콘의 메뉴에서도 "AI 연결 (MCP 등록)"으로 열 수 있습니다.
2. 이 컴퓨터에 설치된 Claude Code와 Codex의 등록 상태가 나오면 [등록]을 누릅니다. 모든 프로젝트에서 쓸 수 있게 등록합니다.
3. 새 AI 대화를 엽니다. 이미 열려 있던 대화에는 적용되지 않습니다.

- "다른 위치로 등록됨"이 나오면 [바꾸기]를 눌러 지금 켠 SoriAmp로 바꿉니다. 등록을 없애려면 [해제]를 누릅니다.
- SoriAmp를 다른 폴더로 옮겼으면 옮긴 곳에서 켜서 [바꾸기]를 누릅니다.
- 0.5.6까지의 앱으로 등록해 둔 Claude Code와 Codex는 업데이트한 앱을 처음 켤 때 `mallang-soriamp`로 이어서 등록합니다. 설정 폴더를 따로 정해(`CLAUDE_CONFIG_DIR`, `CODEX_HOME`) 쓰는 AI 프로그램은 아래 명령으로 등록합니다.
- 내려받은 자리에서 바로 켜면 macOS가 임시 위치에서 돌리는 일이 있습니다. 이때는 등록할 수 없으니 응용 프로그램 폴더로 옮긴 뒤 다시 켭니다.
- 등록하지 못하면 이유와 직접 실행할 명령이 나오고, [명령 복사]로 복사할 수 있습니다.

#### 명령으로 등록

Claude Code에서는 아래처럼 한 번 등록합니다. 경로는 SoriAmp를 둔 곳으로 바꿉니다.

```bash
claude mcp add mallang-soriamp -s user -- "/Applications/말랑말랑 SoriAmp.app/Contents/MacOS/mallang-soriamp" mcp
```

Codex에서는 아래처럼 등록합니다.

```bash
codex mcp add mallang-soriamp -- "/Applications/말랑말랑 SoriAmp.app/Contents/MacOS/mallang-soriamp" mcp
```

다른 에이전트도 같은 명령(`mallang-soriamp mcp`)을 stdio MCP 서버로 등록하면 됩니다.

#### 도구

- 도구는 `status`, `playback`, `seek`, `set`, `open`, `playlist`, `play_index`, `show`, `download`, `download_start`, `download_status`, `download_stop`, `download_clear`입니다.
- SoriAmp가 꺼져 있으면 MCP 서버가 앱을 켠 뒤 명령을 넘깁니다.
- `download`는 부를 때마다 저장 방식을 정합니다. 정하지 않으면 각각 저장하고, 폴더를 정하지 않으면 받기 창에서 고른 폴더에 저장합니다.
- `download`에 재생목록 안의 영상 주소(`watch?v=…&list=…`)를 넘기면 재생목록 전체를 받습니다. 그 영상만 받으려면 `whole_playlist`를 `false`로 넘깁니다.
- 에이전트가 받기를 시작하면 받기 창이 열려 진행을 함께 볼 수 있습니다.
- 앱과 MCP 서버는 `~/Library/Application Support/mallang-soriamp/control.sock` 소켓으로 이야기합니다. 지금 사용자만 열 수 있습니다.

## 개발

### 빌드

Xcode 없이 Command Line Tools만으로 빌드할 수 있습니다. 아래 명령은 `mac` 폴더에서 실행합니다.

```bash
cd mac
Scripts/build-app.sh          # build/말랑말랑 SoriAmp.app 만들기 (Apple Silicon용)
Scripts/test.sh               # 테스트
swift run SoriAmp             # 개발용으로 바로 실행
```

`Scripts/test.sh`는 Command Line Tools 환경에서 `swift test`가 테스트 매크로를 못 찾는 문제를 피해 갑니다.

### 구조

- `Sources/SoriAmpCore`: 재생목록, 파일 형식, EQ 프리셋, ID3 태그, 테마처럼 화면과 무관한 부분입니다. 테스트는 이 부분과 받기의 파일 정리를 다룹니다.
- `Sources/SoriAmpCore/Feedback`: 불편한 점 보내기의 GitHub 로그인과 이슈 등록입니다. 창은 `Sources/SoriAmp/UI/FeedbackPanel.swift`입니다.
- `Sources/SoriAmp`: AppKit 화면과 AVAudioEngine 재생 엔진입니다.
- `Sources/SoriAmp/Download`: 유튜브 받기 엔진(yt-dlp로 받기, ffmpeg로 변환·분할·병합, 앨범 태그)입니다. 이름 정리와 챕터 읽기는 `Sources/SoriAmpCore/DownloadText.swift`에 있습니다.
- `Sources/SoriAmp/UI/DownloadWindow.swift`, `TubeKit.swift`: 유튜브 받기 창과 그 부품입니다. SwiftUI로 그립니다.
- `Sources/SoriAmp/SingleInstance.swift`: 앱이 하나만 켜지게 하는 잠금입니다. 잠금 파일은 `~/Library/Application Support/mallang-soriamp/app.lock`입니다.
- `Sources/SoriAmpCore/DataFolder.swift`: 자료 폴더의 자리입니다. 0.5.6까지의 `~/Library/Application Support/SoriAmp`에 있던 자료를 처음 켤 때 복사해 오고 옛 폴더는 그대로 둡니다.
- `Sources/SoriAmp/Remote`: MCP 서버(`mallang-soriamp mcp`)와 앱 안의 제어 소켓입니다.
- 글꼴은 저장소 맨 위 `Resources/Fonts`에서 가져와 앱에 넣습니다.
