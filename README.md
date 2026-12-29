# 로블록스 램 제한 (Roblox RAM Limiter)

로블록스 창마다 실제로 쓰는 램을 원하는 크기로 제한하는 작은 윈도우 프로그램이에요. 로블록스를 여러 개 켜둘 때 램이 꽉 차는 걸 줄여줘요.

*A small Windows app that caps the physical RAM each Roblox window uses. The interface is in Korean.*

## 다운로드

1. [최신 버전](../../releases/latest)에서 `RobloxRamLimiter.zip`을 받으세요.
2. 압축을 풀고 `RobloxRamLimiter.exe`를 실행하세요. 설치는 필요 없어요.

64비트 Windows 10/11에서 쓸 수 있어요. 코드 서명이 없는 개인 제작 프로그램이라 실행할 때 윈도우 경고가 뜰 수 있어요. 걱정되면 소스를 보고 직접 빌드해서 쓰세요.

## 기능

- 체크한 로블록스 창에만 램 제한 적용 / 풀기
- 창마다 다른 GB 설정
- 새로 켠 로블록스에 1분 뒤 자동 적용
- 목록을 더블클릭하면 그 로블록스 창 열기
- 최대 프레임 저장 (로블록스를 모두 끈 상태에서)
- 트레이로 숨기기, 컴퓨터 켤 때 자동 실행

## 쓰는 법

1. 로블록스를 켜고 앱을 여세요.
2. 창 1개당 최대 램을 정하고 **적용**을 누르세요.
3. 자동 적용을 쓰려면 앱을 최소화해서 켜두세요. `X`를 누르면 앱이 꺼져요.

모든 창을 체크하고 적용한 값이 새로 켠 창에 자동으로 걸려요. 앱을 꺼도 이미 걸린 제한은 그 로블록스 창을 끌 때까지 남아요.

## 알아둘 점

- 게임이 필요로 하는 메모리 자체가 줄지는 않아요. 제한을 넘는 부분은 윈도우가 압축하거나 디스크로 옮겨요. 너무 낮게 잡으면 끊기거나 튕길 수 있으니 그때는 값을 올리세요.
- 프레임 20과 30은 로블록스 메뉴에 없는 값이라 무시될 수 있어요.
- 로블록스를 여러 개 켜주는 기능은 없어요.
- Roblox Corporation과 관계없는 비공식 프로그램이에요. 로블록스가 지원하는 방식이 아니므로 제재 위험이 없다고 보장할 수 없어요. 사용에 따른 책임은 본인에게 있어요.

## 바꾸는 것

- 로블록스 프로세스의 작업 집합(working set) 최대 크기: 윈도우 API `SetProcessWorkingSetSizeEx` 사용
- **프레임 저장**을 누를 때만 `%LOCALAPPDATA%\Roblox\GlobalBasicSettings_13.xml`의 `FramerateCap` 값 (처음 저장할 때 `.bak`으로 백업)
- 앱 설정: 레지스트리 `HKCU\Software\RobloxRam`
- 자동 실행을 켰을 때만 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`의 `RobloxRam`

인터넷에 연결하거나 정보를 보내지 않아요.

## 지우기

앱에서 **컴퓨터 켤 때 자동 실행** 체크를 끄고, 앱을 종료한 뒤 파일을 지우면 돼요.

## 직접 빌드하기

윈도우에 들어 있는 C# 컴파일러를 쓰기 때문에 따로 설치할 게 없어요.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

`dist` 폴더에 exe와 zip이 만들어져요.