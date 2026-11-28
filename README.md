# FF14 Smart Todo — ACT 플러그인

파이널판타지14용 ACT(Advanced Combat Tracker) 플러그인입니다.
게임 위에 할일 목록 오버레이를 띄우고, 현재 필드에 돌발임무 / 희망 잃은 소녀가 나타나면 알려 줍니다.

## 기능
- **할일 관리**: 일일(매일 00:00) / 주간(화요일 17:00) 자동 초기화, 체크 표시
- **커스텀 그룹 / 이벤트**: 기간(D-Day, 만료 표시), 상시 그룹, 일일·주간·목표 할일, 수치 카운터, 웹 링크 버튼
- **게임 위 오버레이**: 클릭해도 게임 포커스를 뺏지 않음, 투명도·크기·글자 크기 조절, 아이콘으로 접기, 자동 접기, 게임 창이 비활성이면 자동 숨김
- **돌발임무 알림**: 현재 지역에 새 돌발임무가 생기면 알림음 / TTS, 오버레이에 돌발 이름과 진행도 표시
- **희망 잃은 소녀 알림**: 돌발 추가 보상 몬스터 출현 시 별도 알림 (볼륨 따로 설정)
- **백업 / 복원**, 기존 HTML 오버레이(v1.x) 데이터 가져오기
- **자동 업데이트**: ACT 시작 시 새 버전 확인 → 동의하면 설치

## 설치
1. [Releases](https://github.com/Asteryel/ACT-FFTodo/releases) 에서 최신 `FFTodo.dll` 을 받습니다.
2. ACT 폴더의 `Plugins\FFTodo\` 폴더에 넣습니다. (폴더 이름은 자유)
3. ACT → `Plugins` 탭 → `Plugin Listing` → `Browse...` 로 `FFTodo.dll` 선택 → `Add/Enable Plugin`
4. `FF Todo` 탭에서 할일을 편집합니다. (한글 입력 가능)

이후 업데이트는 ACT 를 켤 때 자동으로 물어봅니다. (`FF Todo` 탭 → `업데이트` 에서 수동 확인/끄기 가능)

### 요구 사항
- ACT + FFXIV_ACT_Plugin
- 돌발임무 알림: **OverlayPlugin (ngld) 0.19 이상**이 켜져 있어야 합니다. (할일 기능은 OverlayPlugin 없이도 동작)
- 게임은 '테두리 없는 창 모드'로 실행해야 오버레이가 보입니다.

## 업데이트 안전장치
- 이 저장소의 Releases 에서만 받습니다. (다른 주소의 파일은 무시)
- 릴리스에 함께 올린 `FFTodo.dll.sha256` 과 해시가 일치해야 하고, 파일이 `FFTodo` 어셈블리이며 버전이 릴리스 태그와 같아야 설치합니다.
- 항상 사용자에게 물어본 뒤 설치하며, 실패하면 기존 파일을 그대로 둡니다.

## 데이터 위치
`%APPDATA%\Advanced Combat Tracker\Config\FFTodo.config.json` (업데이트해도 유지됩니다)

## 돌발임무 감지 방식
OverlayPlugin 이 ACT 로그에 기록하는 `258 (FateDirector)` 라인을 읽습니다.
`Add` = 새 돌발 → 알림, `Update` = 진행도, `Remove` = 종료, `01 (ChangeZone)` = 지역 이동.
희망 잃은 소녀는 FFXIV_ACT_Plugin 의 `03 (AddCombatant)` 라인에서 BNpcName `6737`/`6738` 로 감지합니다.

## 개발
```powershell
copy local.props.example local.props   # ACT 설치 경로 지정
dotnet build -c Release
```
릴리스: `FFTodo.csproj` 의 `<Version>` 을 올리고 커밋한 뒤 `.\release.ps1 -Notes "변경 내용"`

## 사용한 외부 자료
- 돌발임무 이름: [ffxiv-datamining-ko](https://github.com/Ra-Workspace/ffxiv-datamining-ko) 의 `Fate.csv` (한국 클라이언트 데이터)를 `res/fates_ko.tsv` 로 변환.
  FINAL FANTASY XIV 게임 데이터의 저작권은 SQUARE ENIX 에 있습니다.
- 아이콘: [Microsoft Fluent Emoji](https://github.com/microsoft/fluentui-emoji) (MIT License, `res/emoji/LICENSE-fluentui-emoji.txt`)

이 플러그인은 SQUARE ENIX 와 관련이 없는 비공식 도구입니다.
