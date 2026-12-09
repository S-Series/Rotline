---
owner: claude
status: review
branch: main
updated: 2026-12-09
---

# 원정 검사 실패 조사와 수리

`faf9296`에서 이미 실패하던 원정 검사의 원인을 찾고, 검사만 낡은 경우를 고친다.

## Done

### 화산 운석 검사 (고침, 통과)

- 증상: `ExpeditionMechanicChecks.RunIntegrated`가 `Meteor is pending when the run ends.`, `RunVolcano`가 `Warning is visible before the meteor falls.`로 실패.
- 원인: 검사가 낡았다. 생성형 화산(`VolcanoRuntimeTerrain.HasNestLayout`)에서는 `ExpeditionVolcano.TryGetCurrentRoomPoints`가 플레이어가 서 있는 방의 소켓에서만 운석을 시작한다. 검사는 플레이어가 허브나 미로에 있어도 운석이 시작된다고 가정했다. 씬의 화산은 `generated-volcano` 패턴 하나뿐이라 항상 이 경로를 탄다.
- 수정: `Assets/Editor/ExpeditionMechanicChecks.cs`에 `AwaitMeteorWarning` 추가. 생성형 화산이면 운석 소켓이 있는 방으로 플레이어를 옮겨 예고를 기다리고, 저장 패턴이면 예전처럼 5초만 진행한다.
  - `RunIntegrated`는 순서를 "운석 예고 → 미로 스택"으로 바꿨다. 미로 스택은 미로 밖에서 줄어들기 때문이다. 죽기 직전에 스택과 운석이 둘 다 살아 있는지는 그대로 검증한다.
  - 지운 검증은 없다.
- 결과: `RunVolcano` exit 0 (19 assertions), `RunIntegrated` exit 0 (19 assertions).

### 씬 검사 (고치지 않음)

- 증상: `ExpeditionSceneChecks.RunBatch`가 43번째 줄에서 실패. 패턴 검증은 성공했고(오류 문구가 null) 조합 수가 81이 아니었다.
- 원인: 검사 전체가 옛 맵 기준이다. 씬은 검사와 같은 커밋(`95ee910`)에서 이미 지금 모습이었으므로 이 검사는 처음부터 이 씬과 맞지 않았다.

| 검사의 가정 | 실제 씬 |
| --- | --- |
| 조합 81개 (둥지 4 × 패턴 3) | 화산은 `generated-volcano` 1개, 나머지 3개씩 → 27개 |
| 둥지마다 프리팹 패턴 3개 (45, 119행) | 화산은 런타임 템플릿 1개 |
| 경계 100×60 (81행) | `fieldWidth: 1000` (기구 검사는 1000×600을 기대) |
| 바닥 4,716칸 (123행) | 1000폭 맵 |
| 둥지 내부 창 20×14, 외곽 60 이내 (142, 173행) | 화산 둥지 440×340 |
| 물리 감사가 3×3×3×3 루프 (126행) | 화산은 생성 지형 |

- 81을 27로만 바꿔도 바로 다음 줄들에서 다시 실패한다. 물리 감사를 큰 맵과 생성 화산에서 어떻게 할지는 설계 판단이라 손대지 않았다.

## Next

- 사용자: 커밋 (아직 안 함)
  - `test: 화산 운석 검사를 방 단위 발동에 맞춤` — `Assets/Editor/ExpeditionMechanicChecks.cs`, `handoff/expedition-checks-repair.md`
- `ExpeditionSceneChecks` 방향 결정:
  1. 큰 맵 기준으로 다시 쓴다. 조합 27, 경계 1000×600으로 맞추고 물리 감사는 화산을 뺀 세 둥지(27조합)와 허브 앵커만 본다. 화산 내부 도달성은 생성기 쪽 검증에 맡긴다.
  2. 입력·UI·캡처 부분(`CheckInputAndUI`, `CaptureTours`)만 남기고 맵 감사는 `ExpeditionMapChecks`로 넘긴다.
  3. 전장을 무작위 지형으로 바꿀 때까지 그대로 둔다. 그때 어차피 다시 써야 한다.
- `ExpeditionMapChecks`(81 가정이 196행에도 있음), `RunMaze`, `RunFlood`, `RunColony`는 돌리지 않았다.
- 배치 검사를 돌리면 `ProjectSettings/TimeManager.asset`이 새 직렬화 형식으로 바뀐다. 매번 git에서 되돌렸다.

## Blockers

- 없음
