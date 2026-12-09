---
owner: claude
status: review
branch: main
updated: 2026-12-09
---

# 원정 정산에 조각 수 반영

원정에서 수집한 핵 조각을 정산 보상과 프로필 기록에 반영한다 (`Docs/Expedition.md` 결정 3).

## Done

- `AlphaProfileStore.Settle(runId, won, kills, seconds, cores = 0)`: 조각 하나당 정수 5를 승패와 무관하게 더한다. 처치 보상과 승리 보너스 25는 그대로다. `cores`가 기본값이라 기존 호출부는 바뀌지 않는다.
- `AlphaProfile`에 `bestCores`(최다 조각), `fastestExpeditionWin`(최단 승리 초, 승리 전 0) 추가. 생성자에서 음수를 0으로 보정한다. `version`은 1 그대로이고 마이그레이션 코드는 없다(없는 필드는 0으로 읽힌다).
  - 최단 승리는 "승리했고 조각이 1개 이상"일 때만 갱신한다. 조각을 들고 이길 수 있는 모드가 원정뿐이기 때문이다.
- 중복 정산 방지, 저장 실패 시 보류와 재시도, 첫 결과 우선은 건드리지 않았다. 조각 수도 첫 결과의 값이 유지된다.
- `AlphaRunController.TrySettle`이 `ExpeditionRun.CollectedCount`를 넘긴다(원정이 아니면 0).
- `SurvivalRunHUD`: 원정 결과 화면의 요약 줄 끝에 " · 핵 조각 n/4"를 붙이고, 제목을 원정이면 "귀환 성공" / "원정 실패"로 쓴다(제목은 코드에서 설정된다). 씬과 저장된 UI는 수정하지 않았다.
- `Docs/Expedition.md`, `Docs/AlphaGuide.md`의 정산 설명을 실제 동작으로 고쳤다.

## 돌린 검사 (2026-12-09, batch-mode Editor)

| 검사 | 결과 |
| --- | --- |
| `ExpeditionMechanicChecks.RunSettlement` (새 검사) | 통과 (8 assertions) |
| `AlphaPersistenceChecks.RunBatch` (`CheckExpeditionSettlement` 추가) | 통과 |
| `ExpeditionMechanicChecks.RunShop` | 통과 (12 assertions) |
| `ExpeditionMechanicChecks.RunIntegrated` | 통과 (19 assertions) |

- `RunSettlement`: 실제 씬에서 미로 핵을 부수고 조각을 주운 뒤 죽으면 정수가 처치분 + 5만큼 들어오고 `bestCores`가 1이 되는지 본다.
- `CheckExpeditionSettlement`: 옛 프로필 로드, 실패 시 조각 보상, 중복 정산 무지급, 승리 기록, 더 빠른 승리만 갱신, 조각 없는 판은 기존 보상, 디스크 재로드.
- `AlphaChecks.RunBatch`도 통과했다(40 checks). 결과 제목 변경 뒤에 돌렸다.

## Next

- `feat: 원정 정산에 핵 조각 반영`으로 커밋했다: `Assets/Scripts/Alpha/AlphaProfileStore.cs`, `Assets/Scripts/Alpha/AlphaRunController.cs`, `Assets/Scripts/GamePlay/Progression/SurvivalRunHUD.cs`, `Assets/Editor/AlphaPersistenceChecks.cs`, `Assets/Editor/ExpeditionMechanicChecks.cs`, `Docs/Expedition.md`, `Docs/AlphaGuide.md`, `handoff/expedition-settlement.md`, `handoff/expedition-checks-repair.md`
- 결과 화면을 직접 플레이해서 확인하지 않았다. 요약 줄이 길어져 저장된 텍스트 상자에서 줄이 바뀔 수 있다.
- 원정 기록을 보여 주는 메뉴 UI가 없다. 넣으려면 `MainMenu` 씬에 라벨을 저작해야 한다.
- 2단계 마지막: 귀환 30초 버티기 (`ExpeditionRunSettings.returnSeconds`, `ExpeditionRun.TickReturn`).

## Blockers

- 없음
