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

## Next

- 돌진형 배치 검사 결과(2026-12-14, main 폴더에서 직접 실행, 모두 종료 코드 0):
  - `EnemyMovementChecks.RunChargeBatch`: 18 assertions 통과. 가만히 서면 6칸 돌진에 체력 100→93, 피하면 피해 없음.
  - `EnemyMovementChecks.RunBatch`: 44 assertions 통과.
  - `EnemyAttackTelegraphChecks.RunBatch`: 32 assertions 통과.
  - `ExpeditionMechanicChecks.RunSpawn`: 9 assertions 통과(페이즈 적 목록이 늘어도 시드 기대값은 깨지지 않았다).
  - `CorruptionExpeditionChecks.RunBatch`: 218 assertions 통과.
- 자폭형, 분열형, 포격형, 오염 살포형.
- 모든 적이 `Slime.prefab` 하나를 쓰고 색·크기만 다르다. 종류별 그림은 사용자가 에셋을 줄 때까지 비워 둔다.
- 다섯 종이 들어온 뒤 페이즈별 등장 비율 조정.

## Blockers

- 없음
