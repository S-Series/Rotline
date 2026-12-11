---
owner: claude
status: review
branch: claude/project-thread-y6zrv1
updated: 2026-12-11
---

# 처치 드롭과 경험치·레벨 제거

적 처치 드롭(경험치·회복·보물)과 경험치·레벨 시스템을 모든 모드에서 없앴다. 사용자 결정(2026-12-11): 회복 드롭도 제거, 레벨 시스템은 아예 제거. worktree는 `.worktrees/kill-drops`.

## Done

- `SurvivalRunController`: 처치는 처치 수와 처치 동전(2, 계약 아이템 배수)만 올린다. 경험치, 레벨업 보상, 드롭 수집 코드는 삭제.
- `PlayerExperience`, `RunPickupField` 스크립트 삭제. 씬 4개(`CorruptionExpedition`, `Gameplay`, `OvalExpedition`, `ItemTest`)의 YAML에서 해당 컴포넌트와 HUD의 `Experience Bar`, `experienceFill` 바인딩을 직접 지웠다.
- `SurvivalRunHUD`: 레벨·경험치 표시 삭제.
- `CorruptionExpedition`: 오염핵 파괴 보상에서 경험치 삭제(동전 15는 유지).
- `ExpeditionVolcanoReward`(OvalExpedition 전용): 경험치 3 대신 동전 10을 준다. 임시값이며 사용자 확인 전이다.
- `SurvivalRunDefinition`과 `SurvivalRun.asset`: 처치 드롭 수치 4개 삭제.
- 에디터 도구(`BatchCheckGuard`, `RunUIRepair`, `RunUISceneAuthoring`, `AlphaSceneAuthoring`, `SurvivalRunSetup`, `AlphaPacingProbe`)와 검사, 문서 갱신.

남긴 것: 보상 선택 화면(`QueueReward`), 잠긴 상자와 알파 보물 방의 보물 선택, 상점, 처치 동전. `QueueReward(false)`와 `levelRewards`는 이름만 "레벨"이고 기본 보상 후보 풀로 계속 쓰인다.

검사 결과(2026-12-11, 이 worktree):

- 통과: `CorruptionExpeditionChecks.RunBatch`(77), `ExpeditionMechanicChecks.RunVolcano`(19), `ExpeditionMechanicChecks.RunIntegrated`(19), `AlphaChecks.RunBatch`(40).
- `SurvivalRunChecks.RunBatch`: "Treasure must offer and grant a supported attack modifier."에서 실패. 예전부터 있던 무작위 보물 후보 실패이고, 바꾼 단언은 그 앞에서 통과했다.
- `IsaacPassiveChecks.RunBatch`: 드롭 제거 커밋 시점에 Play 전 전제("Saved candidate service and references must exist before Play.")에서 실패. 고친 Contract 검사는 컴파일만 확인됐다.

## Next

- 쓰이지 않게 된 것 정리(사용자 결정 필요): `ExperienceGainRate` 능력치와 `Item_Experience50`(학습 노트, 보상·상점 후보에 그대로 나옴), `PickupRange` 능력치와 프로필의 `magnet` 강화. 아이템 데이터는 상점 등급 작업(`claude/project-thread-4m3q7b`)과 겹쳐서 건드리지 않았다.
- HUD의 `Resource Bar`는 경험치 바가 있던 자리 아래에 그대로 있다. 배치는 Editor에서 조정.
- Gameplay 단독 생존 런은 보상 선택을 여는 경로가 없다.

## Blockers

- 없음
