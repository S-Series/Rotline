---
owner: claude
status: review
branch: claude/project-thread-m96jk3
updated: 2026-12-12
---

# 시작 지점을 떠날 이유와 템포

플레이 피드백(2026-12-12): "시작 지점에서 나갈 필요를 못 느낀다", "게임 속도가 루즈하다". 사용자가 2시간 동안 판단대로 밀라고 맡겼고, 바꾼 지점마다 커밋을 나누라고 했다. 설계는 `Docs/CorruptionExpedition.md`(맨 위 "2026-12-12 변경" 표에 끄는 법까지 정리). 전부 임시값이다.

## Done

커밋은 `main`(6464bb3) 위에 순서대로 쌓여 있다. 값은 대부분 씬의 `Survival Run` / `CorruptionExpedition` 인스펙터에 있고, 씬에 저장되지 않은 새 필드는 코드 기본값을 쓴다.

| 커밋 | 내용 | 끄는 법 |
| --- | --- | --- |
| Raise field enemy density | 필드 스폰 2.2배 시작, 분당 +0.1, 상한 6 | `baseSpawnRate` 1, `spawnRatePerMinute` 0 |
| Spawn corruption cores sooner | 첫 핵 40초, 이후 50초(페이즈마다 -5초, 하한 40. 마지막 값은 "Keep the core interval" 커밋) | 씬 값 |
| Open a basic reward choice | 핵 파괴 시 `levelRewards` 3택 | `rewardChoice` |
| Put the sanctuary under siege | 살아 있는 핵 하나당 성역 반경 초당 -0.02, 파괴 시 +2, 범위 2~12. `CorruptionField.ResizeSanctuary` | `sanctuary` 참조 비우기 |
| Pay a coin for every 40 cells | 정화 40칸(단위 칸)마다 동전 1, 핵 파괴의 일괄 정화는 제외 | `purifiedCellsPerCoin` 0 |
| Strengthen the purified land buff | 피해 +25%, 이동 +15% | `PlayerCorruptionStatus` 값 |
| Give ... its own run settings | `CorruptionExpeditionRunSettings.asset`: 3분 페이즈 5개, 최대 적 128, 새 적 `Swarmer`·`Brute`(데이터 에셋) | `ExpeditionRun.settings`를 예전 에셋으로 |
| Pay no kill coins ... in the sanctuary | 플레이어가 성역 안이면 처치 동전 없음. `SurvivalRunController.KillCoinsWithheld` | `sanctuaryKillCoins` 켜기 |
| Add surges | 45초마다 한쪽에서 적 무리(8 + 분당 1, 상한 30). `SpawnDirector.SpawnExpeditionPack` | `surgeInterval` 0 |
| Scale core health with the phase | 핵 체력 × 페이즈 체력 배율 | 코드 |
| Announce new and destroyed cores | 목표 줄 알림 5초 | `coreNoticeSeconds` 0 |
| Point an arrow home | 성역이 화면 밖이면 초록 화살표 | HUD `homeArrowColor` 알파 0 |
| Pay one coin per kill | 처치 동전 2 → 1(이 모드만). `SurvivalRunController.KillCoins` | `killCoins` 2 |
| Add an autopilot pacing sample | `Assets/Editor/CorruptionExpeditionBot.cs` | 에디터 전용 |
| Heal 15% ... when a core is destroyed | 핵 파괴 시 최대 체력 15% 회복 | `healPercent` 0 |
| Speed up enemies by 30-45% | 설정 에셋의 페이즈별 `movement` 1.3~1.45 | 에셋 값 1 |
| Make every third destroyed core open a treasure choice | 3번째 핵마다 보물 3택, 목표 줄에 "보물까지 N" | `treasureEvery` 0 |
| Soften the density ramp and thin out shooters | 밀도 2.5→2.2, 분당 0.15→0.1, 무리 분당 1.5→1, 페이즈 스폰 배율 1~1.4, 사수는 페이즈 2~3에서 8칸 중 1칸 | 인스펙터와 에셋 값 |
| Save a picture / Shorten the objective line | 봇이 150초 화면을 저장, 목표 줄을 한 줄로 줄임 | - |
| Keep the core interval at 40 seconds or more | 핵 주기 50초, 페이즈마다 -5초, 하한 40 | 씬 값 |
| Add a ten-minute autopilot run | `CorruptionExpeditionBot.RunLong`: 체력 30% 아래면 채우고 10분을 본다 | 에디터 전용 |
| Flatten the density ramp | 밀도 2배 시작, 분당 +0.05, 상한 4 (지금 값) | `baseSpawnRate` 1, `spawnRatePerMinute` 0 |
| Lower late phase spawn rates and brute health | 페이즈 스폰 1/1.1/1.15/1.2/1.25, 페이즈 5 체력 1.6, 덩치 체력 45 | 에셋 값 |

롤백: 최신 커밋부터 거꾸로 `git revert`하면 깨끗하게 된다. 중간 커밋 하나만 되돌리면 `CorruptionExpedition.cs`나 검사 파일에서 줄이 맞닿아 충돌이 날 수 있다(밀도, 핵 주기, 보상 3택, 성역 포위, 정화 동전, 무리 습격). 플레이 중에 끄고 켜는 것은 위 표의 인스펙터 값이 더 빠르다. 성역 포위를 되돌리면 그 위의 "성역 안 처치 동전", "알림", "성역 화살표"도 같이 되돌려야 컴파일된다.

## 검사

2026-12-12, 메인 체크아웃(Editor가 닫혀 있었다)에서 전부 종료 코드 0.

- 마지막 커밋(Lower late phase spawn rates)에서 통과: `CorruptionExpeditionChecks.RunBatch`(229개 항목), `RunSoak`. 그 전 커밋들에서 통과: `RunSpread`, `PocketChestChecks`, `EnemyAttackTelegraphChecks`, `ExpeditionMechanicChecks.RunIntegrated`, `AlphaChecks`.
- `SurvivalRunChecks.RunBatch`는 "Treasure must offer and grant a supported attack modifier."에서 실패한다. 이 작업 전부터 있던 실패다(`handoff/remove-kill-drops.md`).
- `ProjectSettings/TimeManager.asset`은 바뀌지 않았다.

봇 측정(`CorruptionExpeditionBot`, 시드 42, 광전사, 피하지 않고 상점도 안 쓰는 봇이라 하한선으로 읽는다):

| 봇 | 결과 |
| --- | --- |
| RunCamp (성역에 머묾) | 205~216초에 사망. 성역이 180초에 2.6까지 줄고 과오염으로 죽는다 |
| RunCampOld (예전 밀도) | 219초에 사망. 180초까지 체력 100, 성역이 무너진 뒤 죽는다. 처치 110(새 밀도는 약 300) |
| RunRoam (핵으로 감, 정화 안 함) | 185~211초에 사망, 핵 1~2개. 오염도가 거의 계속 150이다 |
| RunRoamWalk (걸으면 정화) | 224~250초에 사망, 핵 1~3개, 성역 8~11 유지, 동전 170~340 |

봇은 150초 시점의 화면을 `Logs/corruption-expedition-bot-<모드>.png`로 남기고, 로그 줄마다 누구에게 맞았는지도 적는다. 180초(페이즈 2)까지는 30초에 3~6밖에 안 맞다가, 사수가 나오면 30초에 66~72를 맞고 죽는다. 봇이 탄을 피하지도 사수를 쫓지도 않아서이므로 "3분 벽"은 대부분 봇의 한계다. 다만 사수가 3분에 나오는 것 자체는 사람에게도 난이도 계단이다.

10분 측정(`RunLong`, 체력을 20번 채워 가며 600초): 밀도를 낮추기 전에는 6~7분에 적이 상한 128마리까지 쌓였다. 낮춘 뒤에는 75~113마리다. 봇은 핵을 10분에 7개밖에 못 부숴 살아 있는 핵이 3~7개로 쌓이고, 성역은 7분쯤 최소 반경 2가 된다. 5분 이후 피해는 대부분 사수(30초에 50~115)다. 사람은 핵을 더 빨리 부수므로 성역 쪽은 플레이로 확인해야 한다.

## Next

- 사람이 플레이해서 볼 것: 성역 줄어드는 속도(`sanctuaryLossPerCore`), 밀도(`baseSpawnRate`), 무리 크기, 동전 수입 대 상점 가격, 새 적 두 종의 수치.
- 봇 결과로 본 추천: 정화 변형을 `WalkOver`로 바꿔 한 판 해 볼 것(`Player` / `PlayerPurificationController.Variant`). 조준 정화만으로는 핵까지 가는 길에 오염도가 금방 찬다(문서 3.2b는 사용자가 정한 수치라 건드리지 않았다).
- 목표 줄이 길어져 두 줄을 넘을 수 있다(알림이 붙을 때). 배치는 씬의 `Corruption HUD`에서 조정.
- 새 적 두 종은 추적자 프리팹과 이동을 그대로 쓴 데이터 에셋이다. 고유 행동은 없다.
- 성역 구조물 그림, 귀환 지점 표시는 여전히 씬 작업으로 남아 있다.
- 6분 이후: 적 수(75~113)와 사수 피해가 사람에게도 과한지. 과하면 `maximumEnemies`(128), 페이즈 3~5의 사수 칸 수, `sanctuaryLossPerCore`를 본다.

## Blockers

- 없음
