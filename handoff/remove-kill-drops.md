---
owner: claude
status: done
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
- `ExpeditionVolcanoReward`(OvalExpedition 전용): 경험치 3 대신 동전 10을 준다. 임시값이다.
- `SurvivalRunDefinition`과 `SurvivalRun.asset`: 처치 드롭 수치 4개 삭제.
- 에디터 도구(`BatchCheckGuard`, `RunUIRepair`, `RunUISceneAuthoring`, `AlphaSceneAuthoring`, `SurvivalRunSetup`, `AlphaPacingProbe`)와 검사, 문서 갱신.

남긴 것: 보상 선택 화면(`QueueReward`), 잠긴 상자와 알파 보물 방의 보물 선택, 상점, 처치 동전. `QueueReward(false)`와 `levelRewards`는 이름만 "레벨"이고 기본 보상 후보 풀로 계속 쓰인다.

추가 정리(사용자 결정 2026-12-11: 화산 보상 동전 10은 일단 유지, 죽은 아이템·능력치 정리):

- `Item_Experience50`(학습 노트) 삭제. `SurvivalRun.asset`의 `levelRewards`는 4개가 됐고, 알파 상점이 쓰는 고정 인덱스는 공속 `[0]`, 공격력 `[1]`로 한 칸씩 당겨졌다(`AlphaRunController`).
- `StatKey.ExperienceGainRate`(8)와 `PickupRange`(19) 삭제. 에셋에 저장된 값이 밀리지 않게 `HealthRegen = 9`, `Luck = 20`을 명시했다. `CharacterStats`·`PlayerStats`와 캐릭터 에셋 3개에서도 필드를 뺐다.
- 프로필의 `magnet` 강화 삭제. `MainMenu.unity`에서 `Upgrade 2` 버튼을 지웠다(버튼 17개). 이미 산 자석 강화의 정수는 돌려주지 않는다.
- 지하의 계약 설명을 "처치 시 얻는 코인이 두 배 또는 0"으로 고쳤다(`authoring-input.json`, 매니페스트, 카탈로그, 아이템 에셋).

검사 결과(2026-12-11, 이 worktree, main 4e2a447 위로 옮긴 뒤):

- 통과: `CorruptionExpeditionChecks.RunBatch`(139), `AlphaChecks.RunBatch`(40), `ItemCatalogChecks.RunBatch`(105), `ItemCompositionChecks.RunBatch`(63). 경험치·레벨 제거 직후에는 `ExpeditionMechanicChecks.RunVolcano`(19), `RunIntegrated`(19)도 통과했다.
- `MenuHierarchyChecks.RunBatch`: 버튼 17개와 강화 구매 단언은 통과했고, 마지막의 "Gameplay tilemaps must remain unchanged."에서 실패한다. main(4e2a447)에서도 똑같이 실패하는 기존 문제다.
- `SurvivalRunChecks.RunBatch`: "Treasure must offer and grant a supported attack modifier."에서 실패. 예전부터 있던 무작위 보물 후보 실패이고, 바꾼 단언은 그 앞에서 통과했다.
- `IsaacPassiveChecks.RunBatch`: Play 전 전제("Saved candidate service and references must exist before Play.")에서 실패해 Contract 검사는 컴파일만 확인됐다.

## Next

- HUD의 `Resource Bar`는 경험치 바가 있던 자리 아래에 그대로 있고, 메인 메뉴 강화 화면은 버튼 두 개만 남았다. 배치는 Editor에서 조정.
- Gameplay 단독 생존 런은 보상 선택을 여는 경로가 없다.
- OvalExpedition 화산 우회 보상(동전 10)은 임시값이다.

## Blockers

- 없음