---
owner: claude
status: review
branch: enemy-attack-telegraphs
updated: 2026-12-10
---

# 적 공격 예고 (오염 원정)

적이 때리기 직전에 범위와 조준을 보여 주고 피할 시간을 준다. 설계는 `Docs/CorruptionExpedition.md` 7.2.

## Done

- 원래 동작: 근접은 사거리 안이면 매 물리 틱 바로 피해(플레이어 무적 0.7초가 간격 역할), 사수(`rangedStyle 1`)는 예고 없이 발사, 보스(`rangedStyle 2`)만 0.8초 원형 경고가 있었다.
- `Assets/Scripts/GamePlay/Enemies/EnemyActor.cs`: 선택형 준비 동작(`SetMeleeWindUp`, `WindingUp`, `WindUpProgress`, `StrikeRadius`, `LastStrikeTime`). 걸지 않으면 예전과 같다. 스폰마다 초기화된다.
- `Assets/Scripts/Alpha/AlphaEnemyOffense.cs`: 조준 고정(`AimLockSeconds`, `AimLocked`, `Aim`, `AimedShotIn`). 0이면 예전과 같다.
- `Assets/Scripts/GamePlay/Enemies/EnemyAttackTelegraphs.cs`(신규): `SpawnDirector.EnemySpawned`에서 규칙을 걸고, 씬에 저장된 꺼진 견본을 풀로 복사해 원·번쩍임·조준선을 그린다.
- `Assets/Editor/EnemyAttackTelegraphAuthoring.cs`(신규): `AddBatch`가 `CorruptionExpedition` 씬에 `Enemy Attack Telegraphs`를 한 번만 추가한다(이미 있으면 아무것도 안 함). 임시 그림 `Assets/Expedition/Visual/Telegraph/TelegraphRing.png`, `TelegraphDisc.png`는 없을 때만 굽는다.
- `Assets/Editor/EnemyAttackTelegraphChecks.cs`(신규): 준비 중 무피해, 범위 밖으로 피하기, 쉬는 시간, 안 피하면 피격, 풀 재사용, 닿는 적, 조준선 추적·고정·고정 방향 발사.
- 씬 `Assets/Scenes/CorruptionExpedition.unity`: 루트에 `Enemy Attack Telegraphs` 추가만 했다. 다른 씬은 건드리지 않았다.

## 돌린 검사 (worktree의 batch-mode Editor)

main `0d54d2e`를 합친 뒤에 돌렸다.

| 검사 | 결과 |
| --- | --- |
| `EnemyAttackTelegraphChecks.RunBatch` | 통과 (32 assertions) |
| `CorruptionExpeditionChecks.RunBatch` / `RunSoak` | 통과 |
| `PlayerHealthContractChecks.RunBatch` | 통과 |
| `AlphaHostileShotsChecks.RunBatch` | 통과 |
| `ExpeditionMechanicChecks.RunIntegrated` | 통과 |
| `IsaacPassiveChecks.RunBatch` | 실패: Play 진입 전 준비 단계의 `Saved candidate service and references must exist before Play.` 이번 변경 코드가 실행되기 전이다. main에서 같은지는 확인하지 않았다 |

## Next

- 사용자 플레이 확인: 0.45초 준비가 읽히고 피할 만한지, 원 색이 오염 색과 헷갈리지 않는지.
- 준비 중 적의 몸 색은 바꾸지 않았다(`HitFeedbackView`의 번쩍임과 색을 다투지 않게). 필요하면 몸에 표시를 더한다.
- 근접 피해 빈도가 줄었다(준비 0.45 + 쉼 0.6). 밸런스는 플레이 후 조정.
- 조준선은 벽에서 끊기지 않는다(탄은 벽에 막힌다).
- 아이작의 적 시간 감속(`EnemyTimeFactor`)은 근접 준비 시간에는 적용되지 않는다(사격 타이머에는 원래 적용).

## Blockers

- 없음
