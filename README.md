# Odyssey Remote (삼성 오디세이 G50D 아이폰 무선 리모컨) 📱🖥️

> 아이폰을 리모컨 삼아 삼성 오디세이 G5 G50D 모니터의 **외부입력 전환(PC ↔ 닌텐도 스위치)**과 **화면 밝기**, 그리고 **PC의 소리·미디어·전원·화면 모드**를 무선으로 제어하는 프로젝트입니다.

---

## ✨ 주요 기능

**모니터 (DDC/CI)**
- 외부입력 전환: 💻 PC (DisplayPort `0x0F`) / 🎮 닌텐도 스위치 (HDMI `0x05`)
- 밝기 슬라이더 (0~50, 끌어서 조절 / 위·아래 탭으로 ±5)와 프리셋 (표준 35 / 최대 50)
- 야간 모드: 한 번 누르면 가장 어둡게(PC는 백라이트 0 + 대비 0, 스위치는 백라이트 2 + 대비 0), 다시 누르면 직전 값으로 복원
  - 스위치 화면에서는 백라이트를 일반 밝기 명령으로 2 이상 올릴 수 없습니다. 그래서 야간 모드를 끌 때 **MCCS 0x04(밝기/대비 공장 초기값 복원)** 로 백라이트를 50으로 되돌린 뒤 대비를 원래 값으로 맞춥니다(실기 확인). 야간 값은 `server.js`의 `NIGHT_LEVELS`에서 바꿀 수 있습니다.
- 입력 전환 시험: 스위치로 넘겼다가 5초 뒤 자동으로 PC 복귀

**PC (Windows)**
- 볼륨 슬라이더 (0~100)와 음소거
- 소리 출력 장치 전환 (스피커 ↔ 헤드폰 등, 연결된 장치만 표시, Steam 가상 장치는 사용 중일 때만 표시)
- 미디어 키: 이전 곡 / 재생·일시정지 / 다음 곡
- 전원 메뉴: 화면 잠금, 절전, 1분 뒤 종료, 종료 취소 (절전·종료는 두 번 눌러야 실행)

**한 번에 하기** (누르면 PC 소리를 어디로 낼지 고르는 창이 뜸)
- 🎮 게임 모드: 스위치 화면으로 전환 + 출력 장치 선택 / PC 소리 끄기 / 그대로
- 💻 PC로 복귀: PC 화면으로 전환 + 소리 켬 + 출력 장치 선택 / 그대로

**화면**
- iOS 제어 센터 스타일, 지금 보고 있는 입력에 따라 배경색이 바뀜 (PC 파랑 / 스위치 코랄)
- 화면 높이에 맞춰 크기가 조절돼 스크롤 없이 한 화면에 표시
- Safari [홈 화면에 추가] 시 주소창 없는 앱처럼 동작
- 6자리 PIN 인증 (처음 한 번 입력하면 기기에 저장)

---

## 🏗️ 시스템 구조

```
[iPhone (Safari / PWA / 단축어)]
              │
       홈 Wi-Fi 로컬 네트워크
              │
              ▼
[Windows PC (Node.js REST API Server :3000, PIN 인증)]
              │
      ┌───────┴────────────────────────┐
      ▼                                ▼
MonitorControl.exe                PcControl.exe
 DDC/CI (dxva2.dll)                Core Audio · 미디어 키 · 잠금/절전 · SetDisplayConfig
      │                           (+ shutdown.exe)
      ▼
[Samsung Odyssey G50D (S27DG500)]
  ├─ 밝기 (VCP 0x10) : 0 ~ 50
  └─ 입력 (VCP 0x60) : DP(15) ↔ HDMI(5)
```

---

## 🚀 빠른 시작

### 1. 실행 요구 사항
- Windows 10 / 11
- Node.js (v18 이상 권장)
- PC와 모니터 간 DDC/CI 지원 케이블 연결 (DP / HDMI)
- PC와 아이폰이 동일한 Wi-Fi 공유기에 연결

### 2. 서버 실행
프로젝트 루트의 `start-remote.bat`을 더블 클릭하여 실행합니다.

```cmd
start-remote.bat
```

콘솔에 표시되는 **아이폰 접속 주소**(`http://192.168.0.x:3000`)와 **PIN**(6자리)을 확인합니다.

- PIN은 처음 실행할 때 무작위로 만들어져 `server/.remote-pin`에 저장됩니다 (git에는 올라가지 않음).
- PIN을 바꾸려면 이 파일을 지우고 서버를 다시 켜거나, 환경 변수 `REMOTE_PIN`으로 지정합니다.
- PIN을 5번 틀리면 30초 동안 모든 요청을 막습니다.

### 3. 아이폰 접속 및 앱처럼 등록
1. 아이폰 Safari에서 위 주소(`http://[PC_IP]:3000`)로 접속하고 PIN을 입력합니다.
2. Safari 하단 **공유 버튼 [↑]** 터치 → **[홈 화면에 추가]** 터치
3. 홈 화면에 생성된 '오디세이 리모컨' 아이콘으로 앱처럼 사용합니다.

> 카카오톡 등 앱 안의 브라우저에서는 홈 화면 추가가 안 되므로 **Safari로 열어** 주세요.

### API를 직접 호출할 때 (단축어 등)
모든 `/api/*` 요청에 `X-Remote-Pin: <PIN>` 헤더가 필요합니다.

| 요청 | 본문 (JSON) |
|---|---|
| `GET /api/status` | – |
| `POST /api/input` | `{"target":"pc"}` 또는 `{"target":"nintendo"}` |
| `POST /api/scene` | `{"name":"game"\|"pc","audio":"keep"\|"mute"\|"device","deviceId":"..."}` (`mute`는 game만) |
| `POST /api/audio` | `{"deviceId":"..."}` (id는 `/api/status`의 `pc.devices`에서) |
| `POST /api/brightness` | `{"action":"up"}` / `{"action":"down"}` / `{"value":35}` (스위치 화면에서는 대비로 적용) |
| `POST /api/night` | `{"on":true}` / `{"on":false}` |
| `POST /api/volume` | `{"action":"up"\|"down"\|"mute"\|"unmute"\|"toggle-mute"}` / `{"value":40}` |
| `POST /api/media` | `{"action":"play-pause"\|"next"\|"prev"}` |
| `POST /api/power` | `{"action":"lock"\|"sleep"\|"shutdown"\|"cancel-shutdown"}` |

---

## 🛠️ CLI 단독 사용법 (`bin/MonitorControl.exe`)

```cmd
# 모니터 상태 확인 (JSON)
MonitorControl.exe status

# 현재 밝기 조회 / 설정
MonitorControl.exe get-brightness
MonitorControl.exe set-brightness 40
MonitorControl.exe brightness-up 5
MonitorControl.exe brightness-down 5

# 입력 소스 조회 / 변경
MonitorControl.exe get-input
MonitorControl.exe set-input 15   # PC (DP)
MonitorControl.exe set-input 5    # 닌텐도 스위치 (HDMI)
```

> ⚠️ **스위치(HDMI) 화면에서의 밝기:** G50D는 HDMI 입력일 때 DDC/CI 밝기 명령을 **0~2로 잘라 버립니다** (30, 50을 보내도 2가 됨, 실기 확인). 그래서 서버는 스위치 화면일 때 밝기 요청을 **대비(VCP 0x12, 최소 5)** 로 바꿔 화면을 어둡게 합니다. 스위치 화면의 실제 백라이트 밝기는 모니터 메뉴(조이스틱)에서 최대로 맞춰 두세요.
>
> ⚠️ **G50D 입력 코드 주의:** 모니터는 표준 MCCS 코드 `0x11`/`0x12`(HDMI1/2)를 지원한다고 보고하지만, 실제로는 이 값을 **무시**합니다. 삼성 자체 코드인 `0x05`/`0x06`을 써야 전환됩니다. 이 프로젝트에서는 `0x05`에 닌텐도 스위치가 연결돼 있는 것을 실기로 확인했습니다. 확인할 때 모니터 OSD의 외부입력 자동 전환은 **꺼 둔** 상태였습니다.

### PC 제어 CLI (`bin/PcControl.exe`)

```cmd
PcControl.exe status                 # 볼륨, 음소거, 출력 장치 목록
PcControl.exe audio-set <device id>  # 기본 출력 장치 바꾸기
PcControl.exe volume                 # {"volume":58,"muted":false}
PcControl.exe volume-up 2
PcControl.exe mute toggle
PcControl.exe media play-pause
PcControl.exe lock
PcControl.exe display extend         # internal | clone | extend
```

### CLI 빌드
`src/*.cs`를 수정했다면 Windows에 기본 포함된 .NET Framework 컴파일러로 다시 빌드합니다 (PowerShell).

```powershell
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize /out:bin\MonitorControl.exe src\MonitorControl.cs
& $csc /nologo /optimize /out:bin\PcControl.exe src\PcControl.cs
```

> 모니터 제어 대상은 **Windows 주 모니터**입니다. 주 모니터가 DDC/CI를 지원하지 않으면, DDC/CI 모니터가 하나뿐일 때만 그 모니터를 사용하고 그 외에는 에러를 반환합니다.

## 🔒 보안 참고
- 모든 API는 PIN이 있어야 동작합니다. 다만 통신은 HTTP(암호화 없음)이므로 **신뢰할 수 있는 홈 Wi-Fi에서만** 실행하세요.
- 키보드 미디어 키와 잠금은 로그인한 사용자 세션에서 서버가 실행 중일 때만 동작합니다. 절전에 들어가면 PC가 깨어날 때까지 리모컨도 응답하지 않습니다.

---

## 📄 라이선스
MIT License
