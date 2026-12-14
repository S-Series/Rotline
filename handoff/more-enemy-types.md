---
owner: claude        # claude | codex | gemini | human
status: review       # todo | in-progress | blocked | review | done
branch: main
updated: 2026-12-14
---

# 적 종류 추가 (돌진·자폭·분열·포격·오염 살포)

원정에 추적(Chaser)·홉(Hopper)·사격(Shooter)뿐이라 행동 패턴이 다른 적 다섯 종을 더한다. 사용자가 2026-12-14에 다섯 종 전부를 골랐다. 한 종씩 만들고 종마다 커밋한다.

## Done

- 돌진형 Charger
  - `Assets/Scripts/GamePlay/Enemies/Def/Movement/ChargeMovementDefinition.cs`(신규): 접근 → 조준(끝에 방향 고정) → 일직선 돌진 → 휴식.
  - `Assets/Scripts/GamePlay/Enemies/Movement/IEnemyDash.cs`(신규): 돌진 상태를 액터와 텔레그래프에 알린다.
  - `EnemyActor`: `Dash`. 돌진 중에는 근접 준비 동작 없이 닿는 즉시 피해.
  - `EnemySteering.HasClearLine`: 목표까지 직선이 몸 폭만큼 열렸는지.
  - `EnemyAttackTelegraphs`: 돌진 조준선을 사격 조준선과 같은 견본으로 그린다(`AimLine`). 씬 변경 없음.
  - 데이터: `Assets/Data/Enemies/Movement/MoveCharge_Default.asset`, `Assets/Data/Alpha/Charger.asset`. `ExpeditionRunSettings.asset` 세 페이즈 끝에 Charger 하나씩 추가(밸런스는 다섯 종이 다 들어온 뒤 다시 잡는다).
  - `EnemyMovementChecks.RunChargeBatch` 추가, `Docs/EnemySteering.md`에 Charge movement 절 추가.
  - 배치 검사(2026-12-14, main 폴더에서 직접 실행, 모두 종료 코드 0): `EnemyMovementChecks.RunChargeBatch` 18, `EnemyMovementChecks.RunBatch` 44, `EnemyAttackTelegraphChecks.RunBatch` 32, `ExpeditionMechanicChecks.RunSpawn` 9, `CorruptionExpeditionChecks.RunBatch` 218 assertions.
- 자폭형 Bomber
  - `EnemyDefinition`: Self-destruct 헤더(`explosionRadius`, `fuseSeconds`), `Explodes`.
  - `EnemyActor`: 자폭형은 근접 준비 동작을 도화선으로 쓴다(`Initialize`에서 `FuseSeconds`로 설정, `SetMeleeWindUp`은 무시). 타격 반경이 폭발 반경이고, 터지면 `Exploded`(중심, 반경)를 알리고 `SelfDestructed`를 세운 뒤 죽는다.
  - `SpawnDirector.OnEnemyDied`: 스스로 터진 적은 `EnemyKilled`를 부르지 않는다(오염 씨앗은 그대로).
  - `EnemyAttackTelegraphs`: 터진 적은 바로 풀로 돌아가므로 폭발 섬광을 `blasts` 목록으로 따로 그린다. 기존 타격 섬광과 `StrikeFlash`를 같이 쓴다. 씬 변경 없음.
  - 데이터: `Assets/Data/Alpha/Bomber.asset`, `ExpeditionRunSettings.asset` 세 페이즈 끝에 Bomber 하나씩.
  - `EnemyAttackTelegraphChecks`에 Bomber 시나리오, `Docs/Enemies.md`(적 목록) 신규.
  - 배치 검사(2026-12-14, main 폴더, 모두 종료 코드 0): `EnemyAttackTelegraphChecks.RunBatch` 47, `EnemyMovementChecks.RunBatch` 44, `ExpeditionMechanicChecks.RunSpawn` 9, `CorruptionExpeditionChecks.RunBatch` 218 assertions.
- 분열형 Splitter / Splitling
  - `EnemyDefinition`: Split on death 헤더(`splitInto`, `splitCount`).
  - `EnemyActor`: `SpawnHealthMultiplier`, `SpawnContactMultiplier`(internal, 새끼가 물려받는 스폰 배율).
  - `SpawnDirector.OnEnemyDied` → `Split`: 처치된 적의 정의에 `SplitInto`가 있으면 죽은 자리 양옆에 새끼를 낸다(막힌 쪽은 죽은 자리). 배율·페이즈·둥지·떠돌이 여부를 물려받고 `maximumEnemies`를 넘지 않는다. 자폭, 디스폰, `ClearEnemies`는 분열하지 않는다. 새끼를 먼저 내고 `EnemyKilled`를 부른다(처치 리스너가 필드를 비우면 새끼도 같이 치워지게).
  - 데이터: `Assets/Data/Alpha/Splitter.asset`, `Splitling.asset`. `ExpeditionRunSettings.asset` 세 페이즈 끝에 Splitter 하나씩.
  - `EnemyMovementChecks.RunSplitBatch` 추가(`RunBatch`에도 포함), `Docs/Enemies.md`에 덧붙임.
  - 배치 검사(2026-12-14, main 폴더, 모두 종료 코드 0): `EnemyMovementChecks.RunBatch` 51, `ExpeditionMechanicChecks.RunSpawn` 9, `CorruptionExpeditionChecks.RunBatch` 218, `EnemyAttackTelegraphChecks.RunBatch` 47 assertions.
- 포격형 Mortar
  - `AlphaEnemyOffense`: `rangedStyle` 3. 사거리 11 안이면 `shotInterval`마다 플레이어가 선 자리로 `AlphaHostileShots.Lob`. 값은 `Lob*` 상수.
  - `AlphaHostileShots`: `Shell` 목록(`Lob`, `Shells`, `TickShells`, `ShellLanded`). 쏜 적과 무관하게 떨어지고 `Clear`가 같이 지운다. 피해는 `EnemyProjectile`.
  - `EnemyAttackTelegraphs`: 착탄 원은 근접 원(`AreaWarning`으로 묶음), 착탄 섬광은 자폭과 같은 `blasts`. 씬 변경 없음.
  - `EnemyDefinition.rangedStyle` 범위 0~3. 데이터: `Assets/Data/Alpha/Mortar.asset`(페이즈 목록에는 재조정 커밋에서 넣는다).
  - `EnemyAttackTelegraphChecks`에 Mortar 시나리오, `Docs/Enemies.md`에 덧붙임.
  - 배치 검사(2026-12-14, main 폴더, 모두 종료 코드 0): `EnemyAttackTelegraphChecks.RunBatch` 61, `EnemyMovementChecks.RunBatch` 51, `ExpeditionMechanicChecks.RunSpawn` 9, `CorruptionExpeditionChecks.RunBatch` 218 assertions.
- 오염 살포형 Spreader
  - `Assets/Scripts/GamePlay/Enemies/Def/Movement/WanderMovementDefinition.cs`(신규): 임의 지점 배회, 최소 거리 안이면 도주(최대 거리 밖까지).
  - `EnemyDefinition`: Corruption trail 헤더(`trailSeconds`).
  - `CorruptionField.SeedCell`(신규): 한 칸만 오염. `Seed`는 반경 1 덩어리라 0.6초마다 쓰기엔 강해서 따로 뒀다.
  - `SpawnDirector`: `trails` 목록과 `TickTrails`(`Update`와 `TickExpeditionField`에서 호출). `Forget`·`ClearEnemies`에서 정리.
  - 데이터: `Assets/Data/Enemies/Movement/MoveWander_Default.asset`, `Assets/Data/Alpha/Spreader.asset`(페이즈 목록에는 재조정 커밋에서 넣는다).
  - `EnemyMovementChecks.RunWanderBatch` 추가(`RunBatch`에도 포함), `CorruptionExpeditionChecks`에 Trail, `Docs/Enemies.md`에 덧붙임.
  - 배치 검사(2026-12-14, main 폴더, 모두 종료 코드 0): `EnemyMovementChecks.RunBatch` 57, `CorruptionExpeditionChecks.RunBatch` 227, `ExpeditionMechanicChecks.RunSpawn` 9, `EnemyAttackTelegraphChecks.RunBatch` 61 assertions.
- 페이즈 재조정
  - `ExpeditionRunSettings.asset`의 세 페이즈 적 목록을 새 종류에 맞춰 다시 썼다. 표는 `Docs/Enemies.md`. 체력·피해·이동·스폰 배율은 그대로.
  - 배치 검사(2026-12-14, main 폴더, 모두 종료 코드 0): `ExpeditionMechanicChecks.RunSpawn` 9, `ExpeditionMechanicChecks.RunIntegrated` 19, `CorruptionExpeditionChecks.RunBatch` 227, `CorruptionExpeditionChecks.RunSoak` 6 assertions(100초, 적 25, 처치 27). 목록이 바뀌어도 시드 기대값은 깨지지 않아 검사는 고치지 않았다.

## Next

- 사용자 플레이테스트. 볼 것:
  - Bomber: 불 붙는 거리 1.6, 반경 2.4, 도화선 0.9초, 피해 14. 여럿이 겹쳐 터질 때 피해가 과한지.
  - Mortar: 사거리 11, 반경 1.8, 비행 1.2초, 피해 8, 간격 3.5초. 화면 밖(벽 너머)에서 날아오는 포탄이 억울하지 않은지.
  - Spreader: 이동 3.0, 자국 0.6초마다 한 칸. 임의 배회라 화면에 잘 안 들어올 수 있다. 오염이 너무 빨리/느리게 늘면 `Trail Seconds`를 고친다.
  - Splitter: 처치가 3으로 세어진다(보상·경험치 속도). 적 수 상한에서는 새끼가 덜 나온다.
  - Charger: 돌진 6칸, 피해 7.
- 수치는 모두 첫 추정이다. 페이즈 비율(`Docs/Enemies.md` 표)도 같이 조정한다.
- 모든 적이 `Slime.prefab` 하나를 쓰고 색·크기만 다르다. 종류별 그림은 사용자가 에셋을 줄 때까지 비워 둔다.
- Mortar·Bomber의 원은 `EnemyAttackTelegraphs`가 있는 씬에서만 보인다(지금은 CorruptionExpedition). 다른 씬에 이 적들을 넣으려면 그 씬에 텔레그래프를 저작해야 한다.

## Blockers

- 없음
