# CemeteryTransfers

[English instructions](#english)

공동묘지의 빈자리가 정원의 5% 미만으로 떨어지면 가까운 화장터에서 영구차를 보내는 Cities: Skylines II 독립 모드입니다. 게임 1.7.0f1 어셈블리로 빌드하고 배차·저장 호환성 검사를 통과했습니다.

## 게임에서의 동작

- 플레이 중에 자동으로 시작합니다. 화장터의 서비스 구역, 가동 상태, 남은 처리 공간과 가용 차량을 확인합니다.
- 공동묘지 한 곳과 화장터 한 곳에는 각각 한 번에 한 대만 배정합니다. 실제 차량의 적재량 안에서 왕복당 최대 4구를 옮깁니다.
- 여러 묘지가 같은 화장터의 영구차를 기다리면 차례대로 배차합니다. 한 묘지에 차량이 출발하면 그 묘지를 줄 맨 뒤로 보내고, 새로 포화 상태가 된 묘지는 기존 대기열 뒤에 붙입니다. 담당 구역이나 경로 문제로 지금 배차할 수 없는 묘지는 순서를 유지하며, 그동안 다음 묘지에 차량을 보낼 수 있습니다. 도시를 다시 불러오면 저장된 대기 순서를 이어갑니다.
- 영구차가 묘지에 도착해 수거하고 화장터로 돌아오면 안치 수를 옮깁니다. 이후 게임의 화장 처리 속도로 대기 수가 줄어듭니다. 길을 찾지 못하거나 차량이 사라지면 묘지의 안치 수를 보존하고 다른 화장터를 찾습니다.
- 빈자리가 5% 미만인 묘지는 다음 배차 점검부터 이송 대상이 됩니다. 5% 이상을 확보하면 배차를 멈춥니다. 예를 들어 정원 1,000자리인 묘지는 빈자리 49개부터 이송 대상이고, 50개가 되면 멈춥니다. 시설을 증축하면 새 정원을 기준으로 계산합니다.
- 화장터 수용량의 절반 이상을 일반 사망자 수거용으로 남깁니다. 정원 101자리인 화장터에는 일반 수거용으로 최소 51자리를 남기므로, 49자리가 차 있다면 묘지에서 1구까지만 더 받을 수 있습니다. 배차 대기 중인 일반 요청을 우선하고, 차량 정원이 두 대 이상인 화장터에는 일반 수거용 영구차 한 대를 남깁니다.
- 이송에 실패한 묘지·화장터 조합은 게임 시간 3시간 뒤에 다시 시도합니다. 이 대기시간도 도시와 함께 저장되므로, 도시를 다시 불러와도 다른 화장터를 먼저 시도할 수 있습니다.

## 빌드와 검증

Windows에서 Cities: Skylines II 1.7.0f1과 PowerShell 7을 사용합니다. Steam 설치 위치가 다른 경우 두 명령에 `-GamePath`로 게임 폴더를 지정하세요.

```powershell
pwsh -File ./build.ps1
pwsh -File ./verify.ps1
```

검증 스크립트는 묘지의 빈자리 기준, 배차 순서, 기존 저장 형식 네 종류를 검사합니다. 로컬로 설치하려면 게임을 종료하고 빌드 결과 폴더 `dist/CemeteryTransfers`를 `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods` 아래로 복사하세요.

## English

CemeteryTransfers dispatches a hearse from a nearby eligible crematorium when a cemetery has less than 5% space remaining. It runs automatically while your city is playing and has no settings panel. A cemetery with 1,000 spaces becomes eligible at 49 free spaces and stops requesting transfers at 50.

- A hearse carries up to four bodies per trip, within the vehicle's actual capacity. Each cemetery and each crematorium can take part in one transfer at a time.
- Crematoria must be operating, have an available hearse and serve the cemetery's district. The mod leaves at least half of the crematorium's capacity available for ordinary calls. A 101-space facility with 49 occupied spaces can accept one additional transfer, leaving 51 spaces free. A facility with an ordinary dispatch pending receives no transfer assignment. A fleet of two or more keeps one hearse available for ordinary calls.
- Cemeteries take turns. An eligible cemetery moves to the back after a dispatch. A temporarily ineligible one keeps its place while other cemeteries receive service.
- The storage counters change together when the hearse returns to the crematorium. If the vehicle disappears or the route fails, the cemetery retains its bodies. A failed route between the same two facilities can be retried after three in-game hours. The transfer queue, active trips and route retry times are saved with the city.

### Build, test and install

Use Windows, PowerShell 7 and a local Cities: Skylines II installation. The build and tests have been run against game version 1.7.0f1. Run these commands from the repository root. If your installation is outside the default Steam location, pass `-GamePath` with the game directory to both scripts.

```powershell
pwsh -File ./build.ps1
pwsh -File ./verify.ps1
```

The verification script checks the 5% threshold, crematorium intake reserve, dispatch rotation and four save layouts. To install locally, close the game and copy the complete `dist/CemeteryTransfers` folder into `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods`.
