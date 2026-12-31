# 작업 지시서: Windows판에서 아직 보지 못한 것

0.5.5에서 앞선 지시서의 숙제 1~9번을 고치고 Windows 11(ARM)에서 확인을 마침. 「볼 수 없었던 것」은 그때 보지 못한 것이며, 볼 수 있는 때가 오면 하나씩 확인하고 지움

## 0.6.0에서 확인할 것

macOS에서 고쳐 컴파일도 하지 못함. 아래를 마치기 전에는 0.6.0을 릴리스하지 않음

### 고친 파일

- 자료 폴더: `windows/src/Core/DataFolder.cs`(새 파일), `windows/src/App/Settings.cs`, `windows/src/App/Program.cs`
- 업데이트와 실행 파일: `windows/src/App/AppUpdater.cs`, `windows/Scripts/build.ps1`
- MCP 등록: `windows/src/Core/McpSetup.cs`, `windows/src/App/Remote/McpRegistry.cs`, `windows/src/App/Remote/McpServer.cs`, `windows/src/App/Audio/Tools.cs`, `windows/src/App/UI/McpPanel.cs`
- 화면 글과 주소: `windows/src/App/UI/`, `windows/src/Core/Feedback/FeedbackGitHub.cs`
- 시험: `windows/tests/`의 `CoreTests.cs`, `FixTests.cs`, `FeedbackTests.cs`

### 빌드와 자동 시험

- 명령: `powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1 -Version 0.6.0 -Zip`
- 새 시험: `MCP_앞선_판의_등록`, `MCP_옛_등록이_있는_Orca_계정만_찾음`, `자료_폴더_옮기기`(임시 폴더만 씀)
- 결과: `windows\build\말랑말랑 SoriAmp`에 실행 파일 3개(`mallang-soriamp.exe`, `Hossam SoriAmp.exe`, `SoriAmp.exe`), `windows\build`에 zip 2개와 `.sha256` 2개

### 컴파일이 의심스러운 부분

- `Settings.cs`: 정적 속성 `Directory`와 `System.IO.Directory`의 이름 겹침, `root` 필드의 초기화 순서
- `McpRegistry.cs`: `OldEntry(agent, exe) ?? now`의 `McpState?` 처리, `ReadText(...) is string text` 조건식
- `build.ps1`: 한글이 든 `Version.cs`의 글자 깨짐. 실행 파일 속성의 이름이 「말랑말랑 SoriAmp」인지 봄

### 직접 확인

시험용 Windows 계정이나 백업한 설정으로 함

- 0.5.6에서 쓰던 `%APPDATA%\SoriAmp`가 `%APPDATA%\mallang-soriamp`로 복사되고 옛 폴더가 그대로 남는지
- 재생목록, 설정, 스킨, 받기 폴더와 목록, 파일 연결(기본 앱으로 골라 둔 것 포함)이 이어지는지
- `Hossam SoriAmp.exe`와 `SoriAmp.exe`를 켜면 `mallang-soriamp.exe`가 켜지고, 0.5.6이 켜져 있으면 함께 켜지지 않는지
- Orca의 계정별 설정(`%APPDATA%\orca`의 `claude-profiles`, `codex-accounts`)도 옛 등록이 있던 계정만 바뀌고, 없던 계정은 그대로인지
- 옛 등록이 있는 Claude Code와 Codex에 `mallang-soriamp`가 등록된 뒤 `soriamp`가 지워지는지. 열려 있던 대화의 옛 등록이 끊기지 않는지
- Scoop이 zip 안의 한글 폴더 `말랑말랑 SoriAmp`를 `extract_dir`로 푸는지

## 볼 수 없었던 것

### 출력 장치를 바꾸는 때

- 재생 중에 USB 스피커나 블루투스 이어폰을 뺐다 다시 꽂기
- 장치의 샘플레이트를 곡에 맞춰 바꾸고, 앱을 끝내면 되돌리기
- 까닭: 시험 컴퓨터에 뺄 수 있는 장치가 없고 Windows 소리 설정을 바꾸게 됨

### 실제 로그인

- Last.fm 로그인과 기록 보내기
- 「불편한 점 보내기」의 GitHub 로그인과 이슈 등록
- 까닭: 공개된 곳에 기록과 글이 남음. 하기 전에 주인에게 확인받음

### 휴지통이 없는 드라이브

- 네트워크·이동식 드라이브에서 같은 이름의 파일이 있는 폴더로 유튜브 받기
- 까닭: 시험 컴퓨터에 그런 드라이브가 없음. 휴지통으로 보낼 수 없으면 원래 파일을 지우지 않고 두 파일을 모두 남기는지 봄

### 그 밖

- 0.5.6에서 트레이 메뉴에 넣은 「업데이트 확인…」. 트레이로 숨긴 채 누르고 다른 창을 보고 있어도 결과 알림이 맨 앞에 나오는지 봄(시험 없이 배포함)
- 관리자 권한으로 켠 앱과 보통 권한으로 켠 앱이 섞일 때
- 앱이 yt-dlp를 새 버전으로 바꾸는 순간에 조회하면 한 번 실패할 수 있음(`Error -3 while decompressing data`). 다시 하면 됨

## 원인 모를 꺼짐

- 사실: 0.3.0 시험 중에 유튜브를 받기 시작하고 몇 초 뒤 앱이 꺼짐. 종료 코드 1, 이벤트 로그와 WER 기록 없음, `src.webm.part`가 1024바이트에서 멈춤
- 추측: 바깥에서 SoriAmp만 강제로 끝낸 경우가 가장 잘 맞음. 0.5.5까지의 확인에서는 다시 나지 않음
- 할 일: 다시 나면 `%APPDATA%\mallang-soriamp\error.log`를 먼저 봄. 0.5.5부터 앱 안의 오류로 꺼지면 이 파일에 남음

## 지킬 것

- 빌드·시험: `powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1`
- 시험 전에 주인의 SoriAmp 설정, 재생목록, 파일 연결을 백업하고 끝나면 되돌림
- 위의 것을 모두 보면 이 파일 삭제를 같은 커밋에 담음
