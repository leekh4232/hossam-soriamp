# 작업 지시서: Windows판 다음 버전

0.3.0을 릴리스하며(2026-12-14) 남겨 둔 Windows판 문제임. 코드는 어느 컴퓨터에서나 고칠 수 있고, 빌드·시험은 Windows에서 함. 줄 번호는 `6e8f181` 기준이고 경로는 `windows/src/App/` 아래임

## 고칠 것

코드로만 확인했고 Windows에서 실행해 보지는 않았음

### 1. 오류 파일 기록

- `Program.cs:50`이 화면 스레드 예외를 `Debug.WriteLine`에만 넘겨 배포판에는 아무것도 남지 않음. `AppDomain.UnhandledException` 처리도 없음
- 두 예외를 `%APPDATA%\SoriAmp` 아래 파일에 남김. 아래 「원인 모를 꺼짐」을 가리는 데 필요하므로 먼저 함
- 확인: 시험 빌드에서 일부러 예외를 내어 기록이 남는지 봄

### 2. 받는 중 종료

- `Program.cs:106`의 `Shutdown`이 받기를 멈추지 않아 yt-dlp·ffmpeg, 임시 폴더, 반쪽 파일이 남을 수 있음
- 맥판 `Downloads.stopForQuit`처럼 받기를 멈추고 정리를 최대 5초 기다림
- 확인: 받는 중과 mp3 변환 중에 트레이 메뉴의 `종료`를 눌러 남은 프로세스와 `%TEMP%\soriamp_*` 폴더를 봄

### 3. MCP로 바꾼 저장 폴더

- `Remote/ControlServer.cs:319`에서 `start: false`일 때 `D.Notify()` 없이 돌아가 열려 있는 받기 창에 새 폴더가 안 보임
- 돌아가기 전에 `D.Notify()`를 부름
- 확인: 받기 창을 연 채 MCP `download`를 `start: false`와 `outdir`로 불러 창의 저장 폴더를 봄

### 4. 재생목록 전체 넣기

맥에서 코드만 고쳤고(2026-12-23) Windows에서 컴파일도 하지 않았음. 확인 전에는 릴리스하지 않음

- 고친 파일: `Download/Downloads.cs`, `Download/Engine.cs`, `Remote/ControlServer.cs`, `Remote/McpServer.cs`, `UI/DownloadWindow.cs`, `PlayerController.cs`, `Audio/MediaResolver.cs`, `../Core/YouTube.cs`, `../Core/DownloadText.cs`, `../../tests/CoreTests.cs`
- 바뀐 동작: `watch?v=…&list=…`의 기본 선택이 재생목록 전체로 바뀜(받기 창의 묻는 창, MCP `whole_playlist`). 비공개·삭제된 영상은 빼고 수를 알림 띠에 보임. 재생목록 창의 "선택한 유튜브 곡 받기"는 묻지 않고 그 곡만 넣음. 플레이어의 주소 열기와 MCP `open`도 `watch?v=…&list=…`를 재생목록 전체로 넣고 그 영상부터 재생함. 자동 믹스(`list=RD…`, `UL…`)는 50곡까지(`DownloadText.MixLimit`), 개인 목록(`LL`, `WL`)은 영상만 넣음
- 컴파일이 의심스러운 곳: `Downloads.cs`의 `fetchSlots.WaitAsync().ContinueWith(…, TaskScheduler.Default)`, `Engine.Fetch`·`MediaResolver.YouTubeEntries`·`YouTube.ParseFlatPlaylist`의 세 값 튜플
- 확인: 받기 창에 영상 65개가 넘는 공개 재생목록의 `watch?v=…&list=…` 주소를 넣고 [예]를 눌러, 모든 항목이 정보를 다 가져오는지와 알림 띠의 수를 봄(받기는 하지 않음). 같은 주소를 주소 열기에 "지금 목록을 바꾸고 바로 재생"으로 넣어 전체가 들어가고 그 영상부터 재생되는지 봄. 믹스 주소(`watch?v=…&list=RD…`)도 두 곳에 넣어 50곡에서 끊기고 "믹스 50곡까지"가 나오는지 봄

### 5. 유튜브 곡 사이 기다림

맥에서 코드만 고쳤고(2026-12-23) Windows에서 컴파일도 하지 않았음. 확인 전에는 릴리스하지 않음

- 고친 파일: `PlayerController.cs`, `Audio/AudioEngine.cs`, `Audio/StreamDecoder.cs`, `Audio/MediaResolver.cs`, `Audio/PlayTiming.cs`(새 파일), `UI/PlaylistView.cs`, `../Core/Playlist.cs`, `../Core/PlaylistFile.cs`, `../../tests/CoreTests.cs`
- 바뀐 동작: 목록의 유튜브 곡 주소를 뒤에서 하나씩 얻음(고르려는 곡 → 다음 곡 → 지금 곡의 앞뒤 50곡, 15초 간격, 세 번 잇달아 실패하면 30분 쉼). 다음 곡만 ffmpeg를 미리 띄워 앞부분 약 6초를 풀어 둠. 주소는 `expire` 10분 전까지 기억하고, 열리지 않으면 한 번만 새로 얻음. 셔플의 다음 순서도 미리 정함. 다시 켠 뒤 제목에 가수가 두 번 붙던 것을 고침
- 컴파일이 의심스러운 곳: `MediaResolver`의 `Monitor.Wait`, `Playlist.PrepareFollowingOrder`의 `Guid`와 `Guid?` 비교, `PlayerController.NeedsAddress`의 `out DateTime failed`, `PlaylistView.OnMouseMove`의 `is Row row`, 새 파일이 빌드에 들어가는지
- 확인: 유튜브 곡이 셋 넘는 목록에서 `다음`, 저절로 넘어가기, 직접 고르기를 한 번씩 해 보고 `%APPDATA%\SoriAmp\play-timing.log`의 단계별 시간을 봄. 곡을 여러 번 바꾼 뒤 ffmpeg가 둘을 넘지 않는지, 앱을 끈 뒤 남지 않는지 작업 관리자에서 봄

### 6. 유튜브 챕터를 곡으로 나누기

맥에서 코드만 고쳤고(2026-12-23) Windows에서 컴파일도 하지 않았음. 확인 전에는 릴리스하지 않음

- 고친 파일: `PlayerController.cs`, `Audio/AudioEngine.cs`, `Audio/StreamDecoder.cs`, `Audio/MediaResolver.cs`, `Remote/McpServer.cs`, `../Core/Playlist.cs`, `../Core/PlaylistFile.cs`, `../Core/YouTube.cs`, `../../tests/CoreTests.cs`
- 바뀐 동작: 주소 열기와 MCP `open`에 챕터가 둘 이상인 영상 하나를 넣으면 챕터마다 한 곡(`Track.Start`·`End`)으로 들어감. 위치·길이·탐색은 챕터 기준임. 같은 영상의 바로 다음 챕터로는 연결을 끊지 않고 이어 가고, 그 밖에는 그 시각부터 새로 엶. m3u8에는 `#EXTVLCOPT:start-time`·`stop-time`과 `#EXTART`, pls에는 `Start`·`End`로 저장함
- 컴파일이 의심스러운 곳: `AudioEngine.Fill`의 `(chapterLeft -= n) == 0`, `PlaylistFile.ParsePLS`에서 새 변수 `s`·`e`·`start`·`end`의 이름 겹침, `YouTube.ChapterTracks`의 `double?` 비교와 뺄셈, `PlayerController.QueueNextChapter`의 `is int i` 조건식
- 확인: 챕터가 있는 영상을 넣고 첫 곡 끝 근처로 옮겨, 소리가 끊기지 않고 다음 곡으로 넘어가며 위치와 길이가 새 곡 기준인지 봄. 셔플로 넘길 때 그 챕터의 처음부터 나오는지, 앱을 다시 켠 뒤에도 구간이 남는지 봄

### 7. 불편한 점 보내기

맥에서 코드를 썼고(2026-12-23) Windows에서 0.5.0 빌드와 자동 시험 66개가 통과함. 창 모양과 실제 로그인·이슈 등록은 확인하지 않음

- 새 파일: `../Core/Feedback/Feedback.cs`, `FeedbackAccount.cs`, `FeedbackGitHub.cs`, `UI/FeedbackPanel.cs`, `../../tests/FeedbackTests.cs`
- 고친 파일: `LastFM.cs`(`Credential.Set`이 성공 여부를 돌려줌), `UI/Menus.cs`, `../../tests/CoreTests.cs`(`partial`과 시험 목록), `../../Scripts/build.ps1`(`tests` 폴더의 `.cs`를 모두 컴파일)
- 바뀐 동작: 메인 창 오른쪽 클릭 메뉴와 트레이 메뉴의 `환경설정…` 아래에 `불편한 점 보내기…`가 생김. 제목과 내용을 `leekh4232/hossam-soriamp`의 공개 이슈로 등록함. 토큰은 자격 증명 관리자의 `SoriAmp:feedback.github`, 쓰던 글은 `%APPDATA%\SoriAmp\feedback-draft.json`에 둠
- 컴파일이 의심스러운 곳: `FeedbackPanel`의 `(string, string)[]`과 `MaybeRegistered`를 잇는 `Concat`, `CheckAccount`·`SignOut`의 `Background(sender.SignedIn, …)` 형식 추론, `AgainForm`의 `DialogResult = result`, `FeedbackJob.Wait`의 `is TimeSpan left`, `FeedbackGitHub.Refusal`의 `case int _ when limited`
- 자동 시험: `보내기_`로 시작하는 10개. 이 컴퓨터에 띄운 가짜 서버와 메모리 저장소만 쓰고 GitHub과 자격 증명 관리자에는 닿지 않음
- 확인: 창을 열어 글이 잘리지 않고 로그인 칸이 나오고 들어갈 때 창 높이가 맞는지, 창을 닫았다 열어도 쓴 글이 남는지, `Esc`로 닫히는지 봄. 실제 로그인과 이슈 등록은 공개 이슈가 남으므로 먼저 주인에게 확인받음

### 8. 도움말 메뉴

맥에서 코드만 고쳤고(2026-12-26) Windows에서 앱을 켜서 확인하지 않았음. 0.5.1에 들어갔고 0.5.2에서 매뉴얼 주소만 바꿈

- 고친 파일: `UI/Menus.cs`(`MainMenu`)
- 바뀐 동작: 메인 창의 ☰·오른쪽 클릭 메뉴에서 `불편한 점 보내기…` 아래에 `도움말 → 사용법`이 생김. 누르면 기본 브라우저로 `https://hossam.kr/apps/hossam-soriamp/manual.html`을 엶
- 컴파일이 의심스러운 곳: `Sub`에 넘기는 `new[] { Item(…) }`이 `IEnumerable<ToolStripItem>`으로 바뀌는지
- 확인: 메뉴가 보이는지, 누르면 그 주소가 열리는지, 다른 메뉴와 단축키가 그대로인지 봄

### 9. 0.5.3에서 고친 결함

맥에서 코드를 고쳤고(2026-12-26) 맥의 .NET SDK로 앱 전체 컴파일과 새 자동 시험 4개를 확인함. Windows에서 앱을 켜서 확인하지 않았음

- 새 파일: `../Core/GitHubRefusal.cs`
- 고친 파일: `UI/SkinForm.cs`, `UI/WindowManager.cs`, `Net.cs`, `AppUpdater.cs`, `../Core/Snap.cs`, `../../tests/CoreTests.cs`
- 글자 단축키: 한글 입력 상태에서는 글자 키가 `VK_PROCESSKEY`로 와서 듣지 않을 것으로 보고, 글자를 넣는 칸이 없는 세 창(`SkinForm`)에서 입력기를 떼어 냄(`ImmAssociateContext`)
- 업데이트 확인: GitHub이 거절할 때(403) 보내는 JSON을 정상 응답으로 읽어 「최신 버전입니다」라고 잘못 알리던 것을 고침. 조회 한도를 넘었으면 그 까닭과 다시 할 수 있는 시각을 알림
- 창 겹침: 숨긴 창도 붙어 있던 창과 함께 옮기고, 켤 때 자리가 화면 밖인 창은 다른 창과 겹치지 않는 옆자리에 놓음
- Windows판에 없는 결함: 일시정지 때 시간이 0으로 보임, 열기·저장 창의 영어, 받기 창 드롭다운의 위치. 코드로만 판단했으므로 아래 순서에서 함께 봄

## Windows에서 볼 순서

0.5.3 배포판으로 아래 순서대로 봄. 1~7의 나머지 확인은 그다음에 함

1. 자동 업데이트: 0.5.2를 임시 폴더에 풀어 켜고 「업데이트 확인」으로 0.5.3이 되는지, 끝난 뒤 다시 켜지는지 봄. 설정(`%APPDATA%\SoriAmp`)은 먼저 백업함
2. 도움말 메뉴: ☰와 오른쪽 클릭 메뉴의 `도움말 → 사용법`이 `https://hossam.kr/apps/hossam-soriamp/manual.html`을 여는지 봄
3. 글자 단축키: 한글 입력 상태(작업 표시줄에 「가」)에서 메인·이퀄라이저·재생목록 창의 `Z` `X` `C` `V` `B` `S` `R` `J` `L`, `Shift+Z`, `Shift+B`가 듣는지 봄
4. 글자를 넣는 칸: 「곡으로 이동」, 「라디오 찾기」, 「주소 열기」에서 한글이 그대로 써지고 단축키가 끼어들지 않는지 봄. 세 창에 다녀온 뒤에도 한글 입력이 되는지 봄
5. 창 겹침: 재생목록 창을 숨기고 이퀄라이저 창을 접었다 편 뒤(또는 메인 창을 끌어 옮긴 뒤) 다시 띄워 겹치지 않는지 봄
6. 켤 때의 자리: 세 창을 화면 아래로 끌어 재생목록 창의 제목줄이 화면 밖에 있게 하고 껐다 켜서, 메인 창은 그대로이고 재생목록 창만 겹치지 않는 자리로 오는지 봄
7. 일시정지: 멈춘 동안 시간과 탐색 막대가 그 자리에 있는지 봄(파일과 유튜브·opus 한 번씩)
8. 라디오 찾기 창: kbps 열이 다 보이는지 봄. 화면 배율 100%와 200%에서 봄
9. 받기 창: 드롭다운과 「도구 ▾」 메뉴가 단추 바로 아래에 뜨는지 봄
10. 열기·저장 창: 한국어 Windows에서 한국어로 나오는지 봄
11. 업데이트 확인 실패 안내: 조회 한도를 일부러 넘기지 않음. 우연히 넘겼을 때만 안내 글을 봄

## 원인 모를 꺼짐

- 사실: 유튜브를 받기 시작하고 몇 초 뒤 앱이 꺼짐. 종료 코드 1, 이벤트 로그와 WER 기록 없음, `src.webm.part`가 1024바이트에서 멈춤. 0.3.0 시험 중에 났고 그 전 빌드에서도 났다고 적혀 있음
- 조사: 앱 코드에서 코드 1로 끝나는 곳을 찾지 못함. 맥에서 yt-dlp로 시험하니 첫 진행률이 나오기 전에 앱 쪽이 사라져야 1024바이트가 남음(yt-dlp를 강제로 끝내면 0바이트)
- 추측: 바깥에서 SoriAmp만 강제로 끝낸 경우가 가장 잘 맞음. 무엇이 끝냈는지는 모르고, Windows에서 재현하지 않음
- 할 일: 당시 Windows 시험 기록에서 `taskkill`, `Stop-Process`, 시간 초과를 찾음. 탐색기에서 켠 앱으로 실제 받기를 해 봄(주인이 0.3.0에서는 실제 받기 확인을 하지 않기로 했으므로 먼저 확인받음)

## 그 밖에 확인하지 못한 것

- 0.2.1에서 0.3.0으로의 자동 업데이트(두 판), 인텔 맥과 macOS 14·15에서의 실행
- Windows판에서 관리자 권한으로 켠 앱과 섞일 때, 종료 메뉴로 끝내는 동작
- 앱이 yt-dlp를 새 버전으로 바꾸는 순간에 조회하면 한 번 실패할 수 있음(`Error -3 while decompressing data`). 다시 하면 됨

## 지킬 것

- 빌드·시험: `powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1`
- 같은 시험은 최대 3번까지만 함. 결론이 나지 않으면 멈추고 그대로 보고함
- 시험 전에 주인의 SoriAmp 설정, 재생목록, 파일 연결을 백업하고 끝나면 되돌림
- 주인의 Windows PC(`C:\Users\itwill\HossamApps\SoriAmp`)에는 `a9dade5` 빌드가 0.3.0으로 깔려 있음. 받기 저장 폴더는 `C:\Users\itwill\Downloads`임
- 확인을 마치면 이 파일 삭제를 같은 커밋에 담음
