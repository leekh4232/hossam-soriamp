# 말랑말랑 SoriAmp Windows판

Windows 10·11에서 돌아가는 말랑말랑 SoriAmp입니다. macOS판과 기능이 같고, 기능 소개는 [저장소의 README](../README.md)에 있습니다.

실행 파일은 500KB 남짓입니다. Windows에 기본으로 들어 있는 .NET Framework 4.8을 쓰기 때문에 런타임을 따로 설치하거나 함께 넣지 않습니다.

## 설치

### Scoop으로 설치

윈도우에서 권장하는 방법임. [Scoop](https://scoop.sh/)이 없으면 PowerShell을 관리자 권한이 아닌 보통 창으로 열어 먼저 설치함. 첫 줄은 내 계정에서 설치 스크립트를 실행할 수 있게 하는 설정이며, 물으면 `Y`를 입력함

```powershell
Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope CurrentUser
Invoke-RestMethod -Uri https://get.scoop.sh | Invoke-Expression
```

이어서 앱 목록을 추가하고 앱을 설치함. 목록을 받을 때 Git이 필요하며, 이미 있으면 첫 줄은 건너뜀. 설치한 앱은 시작 메뉴의 「Scoop Apps」에서 엶

```powershell
scoop install git
scoop bucket add hossam https://github.com/leekh4232/scoop-bucket
scoop install hossam/mallang-soriamp
```

직접 받은 앱을 쓰고 있었다면 앱을 끝내고 Scoop으로 설치한 뒤 이전 파일을 지움. 설정은 그대로 이어짐. AI(MCP) 등록은 새 앱에서 다시 함

### 업데이트와 삭제

- 윈도우에서 앱 끝내기: 창을 닫아도 트레이에 남으므로 트레이 아이콘을 오른쪽 클릭해 「종료」 선택. 켜져 있으면 Scoop의 업데이트와 삭제가 멈춤
- 윈도우 업데이트: 앱을 완전히 끝낸 뒤 `scoop update`, `scoop update mallang-soriamp` 실행. 앱 안의 자동 업데이트도 가능
- 윈도우 삭제: `scoop uninstall mallang-soriamp`

지우기 전에 AI(MCP) 등록을 끄고 앱을 끝냄. 설정은 지워지지 않음

### 직접 내려받기

1. [릴리스 페이지](https://github.com/leekh4232/mallang-soriamp/releases/latest)에서 `mallang-soriamp-Windows-<버전>.zip`을 받아 풉니다.
2. 풀린 `말랑말랑 SoriAmp` 폴더를 원하는 곳(예: `C:\Users\<이름>\Apps\말랑말랑 SoriAmp`)에 둡니다. `mallang-soriamp.exe`와 `Fonts` 폴더는 같은 폴더에 있어야 합니다.
3. `mallang-soriamp.exe`를 실행합니다. 처음 열 때 SmartScreen이 "Windows의 PC 보호" 창을 띄우면 "추가 정보" → "실행"을 누릅니다.

SoriAmp는 코드 서명 인증서를 쓰지 않아서 처음 한 번 이 과정이 필요합니다.

설치 프로그램이 없는 포터블 판이라 폴더째 옮기거나 지우면 됩니다. 새 버전이 나오면 SoriAmp가 묻고, 허락하면 그 폴더의 파일을 새 버전으로 바꾼 뒤 다시 켭니다. 자동 업데이트가 제대로 되려면 `C:\Program Files`처럼 쓰기 권한이 없는 폴더는 피해 주십시오.

폴더의 `Hossam SoriAmp.exe`와 `SoriAmp.exe`는 0.5.6까지의 자동 업데이트와 바로 가기, MCP 등록이 찾는 파일입니다. 켜면 `mallang-soriamp.exe`를 대신 켭니다.

### 필요한 도구

유튜브와 라디오, ogg·opus 같은 형식을 재생하려면 ffmpeg가 있어야 합니다. 명령 프롬프트나 PowerShell에서 아래 명령으로 설치합니다.

```powershell
winget install Gyan.FFmpeg
```

- 설치한 뒤에는 SoriAmp를 다시 켭니다.
- 유튜브 받기도 ffmpeg로 mp3를 만들고 태그를 씁니다.
- yt-dlp와 deno는 SoriAmp가 처음 켤 때 `%APPDATA%\mallang-soriamp\bin`에 알아서 받습니다.

## 사용법

### 단축키

메뉴 막대가 없어서 모든 메뉴는 창을 오른쪽 클릭해 엽니다. 단축키는 어느 SoriAmp 창에서나 통합니다.

| 키 | 동작 |
| --- | --- |
| `Z` `X` `C` `V` `B` | 이전 곡, 재생, 일시정지, 정지, 다음 곡 |
| `Shift+Z` `Shift+B` | 이전 앨범, 다음 앨범 |
| `Space` | 재생과 일시정지 |
| `←` `→` | 5초 뒤로, 앞으로 |
| `↑` `↓` | 볼륨 올리기, 내리기 |
| `S` `R` | 셔플, 반복 |
| `J` | 곡 찾아 이동 |
| `L` 또는 `Ctrl+O` | 파일 열기 |
| `Ctrl+Shift+O` | 폴더 열기 |
| `Ctrl+L` | 파일 추가 |
| `Ctrl+U` | 주소 열기(유튜브·라디오) |
| `Ctrl+D` | 유튜브 받기 |
| `Ctrl+Shift+R` | 라디오 찾기 |
| `Ctrl+S` | 재생목록 저장 |
| `Ctrl+I` | 파일 정보 |
| `Ctrl+Alt+E` `Ctrl+Alt+P` | 이퀄라이저 창, 재생목록 창 |
| `Ctrl+Alt+L` | 가사 창 |
| `Ctrl+=` `Ctrl+-` `Ctrl+0` | 크게, 작게, 기본 크기 |
| `Ctrl+W` | 메인 창 접기 |
| `Ctrl+A` | 항상 위에 (재생목록 창에서는 전체 선택) |
| `Ctrl+,` | 환경설정 |

### 트레이

메인 창의 닫기 버튼이나 `Alt+F4`를 누르면 창만 숨기고 알림 영역(트레이)에 남아 재생을 이어 갑니다. 앱을 끝내려면 메뉴의 `종료`를 누릅니다.

- 트레이 아이콘을 누르면 숨긴 창이 다시 열립니다. 숨기기 전에 보이던 이퀄라이저·재생목록 창도 함께 열립니다.
- 트레이 아이콘을 오른쪽 클릭하면 지금 곡 제목, 재생·일시정지·정지·이전·다음 곡과 앨범, 셔플·반복, 취침 타이머, 출력 장치, 파일·폴더·주소 열기, 가사, AI 연결, 환경설정, 불편한 점 보내기, 창 열기·숨기기, 종료 메뉴가 나옵니다.
- 아이콘에 마우스를 올리면 지금 곡 제목이 보입니다.

### 지금 재생 중

키보드의 재생·이전·다음 키와 Windows의 미디어 조작 창(볼륨을 바꿀 때 뜨는 창, 빠른 설정)에서 SoriAmp를 조작합니다. 곡 제목, 가수, 앨범 아트, 재생 위치가 함께 나옵니다.

### 독점 모드

환경설정 › 음질에서 독점 모드를 켜면 Windows 오디오 엔진(믹서·리샘플러)을 거치지 않고 장치로 바로 내보냅니다.

- Windows 소리 설정 → 장치 속성 → 고급에서 "앱이 이 장치를 단독으로 제어하도록 허용"이 켜져 있어야 합니다.
- 장치가 곡의 형식을 받지 못하면 SoriAmp가 이유를 보여 주고 공유 모드로 재생합니다.

### Last.fm 연결

Last.fm은 앱마다 API 키를 따로 받아야 해서 직접 만든 키를 넣어야 합니다.

1. 환경설정의 Last.fm 탭에서 "API 키 만들기 페이지 열기"를 누르고 Last.fm에 로그인해 API 계정을 만듭니다. 이름과 설명만 적으면 되고 주소 칸은 비워 둬도 됩니다.
2. 받은 API 키와 Shared secret을 넣고 "연결"을 누릅니다.
3. 브라우저에 뜬 Last.fm 페이지에서 허용한 뒤 SoriAmp의 확인 창에서 확인을 누릅니다.

비밀값과 로그인 정보는 Windows 자격 증명 관리자에 `SoriAmp:`로 시작하는 이름으로 저장합니다.

### 사용법 보기

메인 창의 오른쪽 클릭 메뉴에서 "도움말 → 사용법"을 누르면 기본 브라우저에 [사용법 매뉴얼](https://hossam.kr/apps/mallang-soriamp/manual.html)이 열립니다.

### 불편한 점 보내기

메인 창의 오른쪽 클릭 메뉴나 트레이 메뉴에서 "불편한 점 보내기"를 누릅니다.

1. 제목과 내용을 적고 [전송]을 누릅니다. 이 앱의 GitHub 저장소에 공개 이슈로 등록되므로 비밀번호나 개인 정보는 적지 않습니다.
2. 로그인하지 않았으면 브라우저에 GitHub 페이지가 열립니다. 창에 보이는 코드를 넣고 허용하면 이어서 보냅니다.
3. 등록되면 이슈 번호와 링크가 나옵니다.

- 쓰던 글은 `%APPDATA%\mallang-soriamp\feedback-draft.json`에 두고 등록되면 지웁니다.
- 로그인 정보는 Windows 자격 증명 관리자에 `SoriAmp:feedback.github`라는 이름으로 저장합니다. 저장하지 못하면 앱이 켜져 있는 동안만 기억합니다.
- [로그아웃]은 이 컴퓨터의 로그인 정보만 지웁니다. 앱에 준 허용까지 거두려면 [GitHub 설정](https://github.com/settings/apps/authorizations)에서 해제합니다.

### 다른 방법으로 열기

- 탐색기에서 파일이나 폴더를 창에 끌어다 놓을 수 있습니다. 메인 창에 놓으면 목록을 새로 바꾸고 바로 재생하며, 재생목록 창에 놓으면 놓은 자리에 들어갑니다.
- 브라우저의 유튜브 주소를 창에 끌어다 놓아도 됩니다.
- 음악 파일을 오른쪽 클릭해 "연결 프로그램"에서 SoriAmp를 고를 수 있습니다. 기본 앱은 바꾸지 않으며 환경설정 › 화면에서 등록을 끌 수 있습니다.
- 명령 프롬프트에서는 `mallang-soriamp.exe <파일, 폴더 또는 주소>`로 바로 재생할 수 있습니다. SoriAmp가 이미 켜져 있으면 그 창에서 재생합니다.

### 유튜브 받기

메인 창의 내려받기 버튼(꺼내기 버튼 오른쪽)이나 `Ctrl+D`, 메뉴의 "유튜브 받기"로 엽니다. 메인 창을 한 줄로 접어도 버튼이 있습니다. 창의 색은 Windows 앱 모드(밝게·어둡게)를 따르며 창 오른쪽 위 [도구] 메뉴에서 고정할 수 있습니다.

1. 위 칸에 주소를 붙여 넣고 Enter를 누르거나 브라우저 주소를 창에 끌어다 놓습니다.
2. 목록에서 항목을 고르면 오른쪽 "항목 설정"에서 형식, 화질, 저장 이름, 챕터 처리를 바꿉니다. 여러 항목을 고르면 함께 바뀝니다.
3. "저장" 탭에서 저장 방식(각각·병합·앨범)과 폴더를 정합니다.
4. [받기 시작]을 누릅니다. 받는 동안 창을 닫아도 트레이의 SoriAmp가 이어서 받습니다.

- 방송 중인 라이브는 받을 수 없으며 방송이 끝난 뒤에 받습니다. 재생목록에 섞인 라이브는 빼고 그 수를 알려 줍니다.
- 기존 앨범에 넣지 못하면 앨범은 그대로 두고 새로 받은 곡을 저장 폴더에 남깁니다.
- 로봇 확인이나 연령 제한으로 막히는 영상은 "로그인 정보"에서 유튜브에 로그인한 브라우저를 고르면 받을 수 있습니다.
- 챕터별 mp3에 뒤쪽 반복 구간이 큰 파일로 섞여 나오는 영상이 있습니다. "받은 뒤 에이전트로 자동 정리"를 켜면 설치된 Claude Code·Codex·Gemini CLI가 앨범 폴더에서 그 파일을 지우고 번호를 다시 매깁니다.

### AI 에이전트 연결

SoriAmp는 MCP 서버를 함께 담고 있습니다. Claude Code나 Codex에 한 번 등록하면 말로 부탁해 SoriAmp를 조작할 수 있습니다.

#### 버튼으로 등록

1. 메인 창의 AI 연결 버튼(내려받기 버튼 오른쪽의 플러그 모양)을 누릅니다. 메인 창을 한 줄로 접어도 버튼이 있고, 오른쪽 클릭 메뉴와 트레이 메뉴에서도 "AI 연결 (MCP 등록)"으로 열 수 있습니다.
2. 이 컴퓨터에 설치된 Claude Code와 Codex의 등록 상태가 나오면 [등록]을 누릅니다. 모든 프로젝트에서 쓸 수 있게 등록합니다.
3. 새 AI 대화를 엽니다. 이미 열려 있던 대화에는 적용되지 않습니다.

- "다른 위치로 등록됨"이 나오면 [바꾸기]를 눌러 지금 켠 SoriAmp로 바꿉니다. 등록을 없애려면 [해제]를 누릅니다.
- SoriAmp를 다른 폴더로 옮겼으면 옮긴 곳에서 켜서 [바꾸기]를 누릅니다.
- 0.5.6까지의 앱으로 등록해 둔 Claude Code와 Codex는 업데이트한 앱을 처음 켤 때 `mallang-soriamp`로 이어서 등록합니다. 설정 폴더를 따로 정해(`CLAUDE_CONFIG_DIR`, `CODEX_HOME`) 쓰는 AI 프로그램은 아래 명령으로 등록합니다.
- 압축 파일 안에서 바로 켜면 임시 폴더에서 돌아 등록할 수 없습니다. 압축을 푼 폴더에서 켭니다.
- 등록하지 못하면 이유와 직접 실행할 명령이 나오고, [명령 복사]로 복사할 수 있습니다.

#### 명령으로 등록

Claude Code에서는 아래처럼 한 번 등록합니다. 경로는 SoriAmp를 둔 곳으로 바꿉니다.

```powershell
claude mcp add mallang-soriamp -s user -- "C:\Users\<이름>\Apps\말랑말랑 SoriAmp\mallang-soriamp.exe" mcp
```

Codex에서는 아래처럼 등록합니다.

```powershell
codex mcp add mallang-soriamp -- "C:\Users\<이름>\Apps\말랑말랑 SoriAmp\mallang-soriamp.exe" mcp
```

다른 에이전트도 같은 명령(`mallang-soriamp.exe mcp`)을 stdio MCP 서버로 등록하면 됩니다.

#### 도구

- 도구는 `status`, `playback`, `seek`, `set`, `open`, `playlist`, `play_index`, `show`, `download`, `download_start`, `download_status`, `download_stop`, `download_clear`입니다.
- `download`는 부를 때마다 저장 방식을 정합니다. 정하지 않으면 각각 저장하고, 폴더를 정하지 않으면 받기 창에서 고른 폴더에 저장합니다.
- `download`에 재생목록 안의 영상 주소(`watch?v=…&list=…`)를 넘기면 재생목록 전체를 받습니다. 그 영상만 받으려면 `whole_playlist`를 `false`로 넘깁니다.
- 에이전트가 받기를 시작하면 받기 창이 열려 진행을 함께 볼 수 있습니다.

### 설정 위치

설정, 마지막 재생목록, 내려받은 도구는 `%APPDATA%\mallang-soriamp`에 있습니다. 0.5.6까지의 자료는 `%APPDATA%\SoriAmp`에 있으며, 처음 켤 때 복사해 오고 옛 폴더는 그대로 둡니다. 두 폴더를 모두 지우면 처음 상태로 돌아갑니다.

## 개발

### 빌드

Visual Studio 없이 Build Tools의 C# 컴파일러만으로 빌드합니다. NuGet 패키지는 쓰지 않습니다.

```powershell
winget install Microsoft.VisualStudio.2022.BuildTools   # 처음 한 번, "MSBuild 도구"를 함께 설치
powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1                  # 테스트 후 build\말랑말랑 SoriAmp 만들기
powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1 -Version 0.2.0 -Zip   # 배포용 zip과 체크섬까지
```

- 결과는 `windows\build\말랑말랑 SoriAmp\mallang-soriamp.exe`, 앞선 판이 찾는 `Hossam SoriAmp.exe`와 `SoriAmp.exe`, `Fonts` 폴더입니다.
- `-SkipTests`를 주면 테스트를 건너뜁니다.
- 앱 아이콘은 빌드할 때 `Scripts\make-icon.cs`가 코드로 그립니다.

### 구조

- `src/Core`: 재생목록, 파일 형식, EQ 프리셋, ID3 태그, 테마처럼 화면과 무관한 부분입니다. macOS판 `SoriAmpCore`를 옮긴 것이며 `tests` 폴더가 이 부분을 시험합니다.
- `src/Core/Feedback`: 불편한 점 보내기의 GitHub 로그인과 이슈 등록입니다. 창은 `src/App/UI/FeedbackPanel.cs`입니다.
- `src/App/Audio`: WASAPI 출력, Media Foundation 디코더, ffmpeg 스트림, yt-dlp 연동입니다.
- `src/App/UI`: 화면입니다. 모든 요소를 코드로 그리고, Pretendard 글꼴은 GDI로 그립니다.
- `src/App`: 재생 제어, 설정, Last.fm, 지금 재생 중(SMTC), 자동 업데이트, 프로그램 시작입니다.
- `src/App/Download`: 유튜브 받기 엔진(yt-dlp로 받기, ffmpeg로 변환·분할·병합, 앨범 태그)입니다. 이름 정리와 챕터 읽기는 `src/Core/DownloadText.cs`에 있습니다.
- `src/App/UI/Tube`: 유튜브 받기 창의 부품(카드, 단추, 목록 표)입니다. 밝은·어두운 테마를 따로 정해 두었습니다.
- `src/App/Remote`: MCP 서버(`mallang-soriamp.exe mcp`)와 앱 안의 제어 통로(이름 있는 파이프)입니다.
