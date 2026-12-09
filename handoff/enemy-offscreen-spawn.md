---
owner: claude
status: review
branch: main
updated: 2026-12-09
---

# 화면 밖 스폰과 디스폰

적이 화면 안(플레이어 근처)에서 갑자기 나타나던 것을 마인크래프트 방식으로 바꾼다. 화면 밖 고리에서만 스폰하고, 멀어진 필드 적은 사라진다.

원인: `SpawnDirector.spawnDistance`가 12인데 카메라 직교 크기가 13.5(16:9에서 가로 반폭 24)라 스폰 고리 전체가 화면 안이었다.

## Done

- `Assets/Scripts/GamePlay/Enemies/Spawn/SpawnDirector.cs`
  - `ViewRect`(카메라 화면 사각형), `RingPoint`(화면을 `depth`만큼 키운 사각형의 테두리 점), `DistanceOffScreen` 추가.
  - `TickExpeditionField`: 화면 밖 `spawnMargin`~`spawnMargin + spawnBand` 고리에서 스폰. `ExpeditionMap.IsReachable` 검사 추가. 깊이는 같은 시드 스트림에서 한 번 더 뽑는다.
  - 생존 모드 `SpawnEnemy`도 같은 고리를 쓴다. `RestrictToRoom`(5방 탐험) 스폰은 그대로.
  - `roamers` 집합: 고리에서 스폰된 적만 든다. `DespawnRoamers`가 1초마다 `hardDespawnDistance` 밖은 즉시, `softDespawnDistance` 밖은 `softDespawnChance` 확률로 풀에 돌려보낸다. `EnemyKilled`를 부르지 않는다.
  - 디스폰은 `SuspendSpawning` 중에도 돈다.
  - `spawnDistance`는 카메라가 없을 때의 화면 반폭으로만 남았다. 씬 직렬화 값은 건드리지 않았다.
- `Assets/Editor/ExpeditionMechanicChecks.cs`: `RunSpawn` 추가.
- `Docs/Expedition.md`: "필드 적 스폰과 디스폰" 절 추가.

## 돌린 검사

2026-12-09, 이 폴더에서 batch-mode Editor로 하나씩 실행(프로젝트를 연 Editor 없음).

| 검사 | 결과 |
| --- | --- |
| `ExpeditionMechanicChecks.RunSpawn` | 통과 (9 assertions) |
| `ExpeditionMechanicChecks.RunReturn` | 통과 (26) |
| `ExpeditionMechanicChecks.RunIntegrated` | 통과 (19) |
| `ExpeditionMechanicChecks.RunColony` | 통과 (32) |
| `SurvivalRunChecks.RunBatch` | 간헐 실패: 6회 중 3회 통과 (47 checks). 변경 전 `898e2cd`도 10회 중 2회만 통과 |
| `EnemyMovementChecks.RunBatch` | 통과 |
| `AlphaChecks.RunBatch` | 통과 (40 checks) |

`SurvivalRunChecks` 실패는 이 작업 이전부터 있던 검사 자체의 무작위성이다(Blockers 참고).

## Next

- 직접 플레이로 `spawnMargin`, `spawnBand`, 디스폰 거리 조정.
- 둥지 증원은 아직 플레이어에서 2만 떨어지면 화면 안에서도 나온다. 화면 밖으로 제한할지 사용자 결정 필요.

## Blockers

- 이 작업을 막는 것은 없음.
- 별도 정리 필요: `SurvivalRunChecks`가 `898e2cd`에서도 불안정하다.
  - `Treasure must offer and grant a supported attack modifier.` — 보물 후보(카탈로그 아이템 + 공격 변형)에서 무작위 3개를 뽑는데 검사는 그중 공격 변형이 있다고 가정한다(`SurvivalRunChecks.cs:108`).
  - phase 0에서 플레이어 위로 옮긴 적을 0.3초 안에 자동공격이 먼저 죽이면 phase 1이 다른 적을 잡거나, 적이 없으면 `SurvivalRunChecks.cs:74`에서 `NullReferenceException`.
