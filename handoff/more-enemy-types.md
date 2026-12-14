---
owner: claude        # claude | codex | gemini | human
status: in-progress  # todo | in-progress | blocked | review | done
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

## Next

- 분열형, 포격형, 오염 살포형. 새 종류는 `Docs/Enemies.md` 표에 덧붙인다.
- 모든 적이 `Slime.prefab` 하나를 쓰고 색·크기만 다르다. 종류별 그림은 사용자가 에셋을 줄 때까지 비워 둔다.
- 다섯 종이 들어온 뒤 페이즈별 등장 비율 조정.

## Blockers

- 없음
