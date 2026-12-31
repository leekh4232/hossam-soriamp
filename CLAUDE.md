# SoriAmp 작업 지침

SoriAmp는 macOS판(`mac/`)과 Windows판(`windows/`)으로 나뉜 Winamp 스타일 음악 플레이어임. 두 판은 기능이 같지만 코드는 따로임

## 운영체제별 작업 범위

### 원칙

- 코드는 운영체제와 상관없이 어느 컴퓨터에서나 두 판(`mac/`, `windows/`)을 모두 작성하고 고칠 수 있음
- 테스트·빌드·실행 확인과 배포(릴리스)는 그 판의 운영체제에서만 함
  - Windows판은 Windows에서, macOS판은 macOS에서 확인함
- 다른 운영체제 판의 코드를 고쳤으면 확인하지 못한 상태임을 사용자에게 알리고, 그 판에서 할 확인 항목을 저장소 맨 위에 작업 지시서(`MAC-…-TASK.md` 같은 이름)로 남김
  - 지시서에는 고친 파일, 빌드·테스트 명령, 직접 확인할 항목, 컴파일이 의심스러운 부분을 적음
  - 그 판에서 확인을 마치면 지시서를 지우는 것까지 한 커밋에 담음

### 작업 전 확인

- 작업을 시작하기 전에 지금 운영체제를 확인함(`uname -s`가 `Darwin`이면 macOS, `MINGW`·`MSYS`로 시작하면 Windows)
- 지금 운영체제에서 확인할 수 없는 판을 고친 변경은 그 판의 확인이 끝나기 전에 릴리스하지 않음

### 함께 쓰는 부분

- `Resources/Fonts/`, 맨 위 `README.md`, `.github/workflows/release.yml`은 두 판이 함께 씀
- 다른 판의 빌드에 영향을 주는 수정(예: 릴리스 워크플로의 그 판 작업, 글꼴 파일 이름)은 그 판에서 확인이 필요하다고 사용자에게 알림

## 판별 빌드·테스트

### macOS판

- `cd mac && Scripts/test.sh`로 테스트함
- `Scripts/build-app.sh [버전]`으로 `build/말랑말랑 SoriAmp.app`을 만듦

### Windows판

- `powershell -ExecutionPolicy Bypass -File windows\Scripts\build.ps1`로 테스트와 빌드를 함께 함
- 결과는 `windows\build\말랑말랑 SoriAmp\mallang-soriamp.exe`임
- 경로의 `[코딩]`처럼 대괄호가 든 경로는 PowerShell에서 `-LiteralPath`로 다룸

## 수정사항 문서 반영

> 앱 수정사항은 README.md와 앱 소개 웹 페이지까지만 반영함. HossamApps 카드와 블로그 글은 고치지 않고 총괄 팀장 하린에게 넘김(2026-12-18 주인 결정)

고칠 두 곳과 하린에게 넘길 한 곳은 아래와 같음

- README.md: 저장소 맨 위의 `README.md`
- 앱 소개 웹 페이지: https://hossam.kr/apps/mallang-soriamp/ , 원본은 [hossam-main](https://github.com/leekh4232/hossam-main) 저장소의 `apps/mallang-soriamp/` 폴더(2026-12-26에 이 저장소의 `docs/`에서 옮김)
- 블로그의 HossamApps 페이지: https://blog.hossam.kr/apps/ , 원본은 [hossam-main](https://github.com/leekh4232/hossam-main) 저장소의 `apps.json`에 있는 「말랑말랑 SoriAmp」 카드와 카드 그림 `assets/apps/soriamp.jpg` (고치지 않고 똘똘이에게 넘김)
