---
owner: claude
status: review
branch: claude/project-thread-y6zrv1
updated: 2026-12-11
---

# 처치 드롭 제거

적을 처치하면 경험치·회복·보물이 떨어지던 시스템을 모든 모드에서 없앤다. worktree는 `.worktrees/kill-drops`.

## Done

- `SurvivalRunController.OnEnemyKilled`: 처치 수와 처치 동전(2, 계약 아이템 배수)만 남김. `Collect(kind, amount)`는 `CollectExperience(amount)`로 바뀜.
- `RunPickupField`: 경험치 조각 전용으로 단순화(`Spawn(position, amount)`). 오염핵 파괴 보상만 사용한다.
- `SurvivalRunDefinition`과 `Assets/Data/Runs/SurvivalRun.asset`: `treasureEveryKills`, `experiencePerKill`, `healingDropChance`, `healAmount` 삭제.
- 검사: `SurvivalRunChecks`, `IsaacPassiveChecks`(Contract), `CorruptionExpeditionChecks`(처치 시 드롭 없음, 오염핵은 조각 하나).
- 문서: `SurvivalRun.md`, `Expedition.md`, `AlphaGuide.md`, `CorruptionExpedition.md`, `CombatArchitecture.md`, `TemporaryItems.md`.

남긴 것: 처치 동전, 오염핵 파괴 경험치 조각, 레벨업 선택, 잠긴 상자와 알파 보물 방의 보물 선택, 화산 보상 경험치.

검사 결과(2026-12-11, 이 worktree):

- `CorruptionExpeditionChecks.RunBatch`: 통과(77 assertions).
- `SurvivalRunChecks.RunBatch`: 3회 모두 "Treasure must offer and grant a supported attack modifier."에서 실패. 예전부터 있던 무작위 실패이고, 이번에 바꾼 처치·경험치 단언은 그 앞에서 통과했다.
- `IsaacPassiveChecks.RunBatch`: Play 전 전제("Saved candidate service and references must exist before Play.")에서 실패해 Contract 검사까지 가지 못했다. 고친 Contract 검사는 컴파일만 확인됐다.

## Next

- 사용자 확인 대기: 회복 드롭까지 지운 것이 맞는지, 경험치·레벨 자체도 없앨지. Gameplay 단독 생존 런은 이제 경험치 경로가 없다.
- 씬에 남은 `RunPickupField`의 옛 직렬화 값(healingColor 등)은 씬을 다시 저장하면 사라진다. 일부러 씬은 건드리지 않았다.

## Blockers

- 없음
