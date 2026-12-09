---
owner: claude
status: review
branch: main
updated: 2026-12-09
---

# 귀환 30초 버티기

원정의 끝을 "3초 가만히 서 있기"에서 "귀환 구역에서 30초 버티기"로 바꾼다 (`Docs/Expedition.md` 결정 4).

## Done

- `ExpeditionRun`
  - 조각을 모두 모으고 `Map.ReturnAnchor`에서 `returnRadius` 안에 서서 F를 누르면 버티기가 시작된다.
  - 구역 안에서는 움직이고 싸울 수 있다. 이동, 입력, 피격, 부활로는 취소되지 않는다(해당 구독과 `returnStart` 제거).
  - 구역을 벗어나면 진행도가 0이 되고 다시 F를 눌러야 한다.
  - 일시정지, 시스템 메뉴, 보상 선택은 진행도를 유지한다. 예전에는 실행 상태가 아니면 취소했는데, 30초 동안 레벨업이 뜨면 매번 초기화되기 때문에 승패가 났을 때만 지우도록 바꿨다.
  - 버티는 동안 `spawner.TickExpeditionField`에 넘기는 시간에 `returnSpawnRate`를 곱한다. 스폰 코드, 시드 스트림, 최대 적 수는 그대로다.
  - `ReturnSecondsLeft` 추가. 목표 문구: "귀환 버티는 중 n초 · 구역을 벗어나면 취소", 시작 전에는 "귀환 지점에서 F · 30초 버티기".
- `ExpeditionRunSettings`: `returnRadius` 기본 6, `returnSeconds` 기본 30, `returnSpawnRate`(새 필드, 기본 2, `IsValid` 포함).
- `Assets/Expedition/ExpeditionRunSettings.asset`: `returnRadius` 1.7 → 6, `returnSeconds` 3 → 30. 텍스트로 두 줄만 고쳤다.
- 버티는 중에도 F로 상점을 열 수 있게 했다(이전에는 귀환 중 F를 모두 무시했다). 상점은 귀환 구역 안에 있어서, 막아 두면 버티기를 깨야만 살 수 있다. 상점이 열려 있는 동안 시간은 멈춘다.
- `ExpeditionMechanicChecks.RunReturn` 추가. 3초 귀환이나 이동·피격 취소를 가정하던 기존 검사는 없었다(`Assets/Editor`에서 `Returning`, `ReturnProgress`, `returnSeconds` 사용처 없음).
- `ReturnProgress`를 쓰는 HUD 요소는 없다. 진행 표시는 목표 문구뿐이다.
- `Docs/Expedition.md` 갱신.

## 돌린 검사 (2026-12-09, batch-mode Editor)

| 검사 | 결과 |
| --- | --- |
| `ExpeditionMechanicChecks.RunReturn` (새 검사) | 통과 (26 assertions) |
| `ExpeditionMechanicChecks.RunIntegrated` | 통과 (19 assertions) |
| `ExpeditionMechanicChecks.RunShop` | 통과 (12 assertions) |
| `ExpeditionMechanicChecks.RunSettlement` | 통과 (8 assertions) |

`RunReturn`이 보는 것: 조각이 모자라면 시작 안 됨, 구역 밖에서는 시작 안 됨, 구역 안 이동과 피격에도 유지, 일시정지 중 진행도 유지, 버티는 동안 스폰 타이머가 `returnSpawnRate`배로 줄어듦, 구역 이탈 시 초기화와 스폰 속도 복귀, 재진입만으로는 재개 안 됨, 전체 시간 뒤 승리와 정산 기록.

## Next

- `feat: 귀환을 구역 30초 버티기로 교체`로 로컬 커밋했다(푸시는 사용자가 한다): `Assets/Scripts/GamePlay/Expedition/ExpeditionRun.cs`, `Assets/Scripts/GamePlay/Expedition/ExpeditionRunSettings.cs`, `Assets/Expedition/ExpeditionRunSettings.asset`, `Assets/Scripts/Alpha/AlphaRunController.cs`(주석 한 줄), `Assets/Editor/ExpeditionMechanicChecks.cs`, `Docs/Expedition.md`, `handoff/expedition-return-hold.md`
- 직접 플레이로 확인할 것
  - 귀환 구역(반경 6)을 보여 주는 표식이 씬에 없다. 귀환 표식은 1.35배 스프라이트 하나다. 구역 원을 씬에 저작해야 경계를 알 수 있다.
  - 스폰 2배가 체감되는지. 최대 적 수(96)는 그대로라 이미 가득 찬 상태면 차이가 없다.
  - 30초와 반경 6이 맞는지. 허브 반경이 5라 구역이 허브 대부분을 덮는다.
  - 조각 4개를 든 채 상점 근처에서 F를 누르면 버티기가 먼저 시작되고, 한 번 더 눌러야 상점이 열린다.
  - 목표 문구가 저장된 텍스트 상자에 들어가는지.
- 검사는 스폰 "속도"만 확인한다. 실제로 적이 더 나오는지는 스폰을 켠 채로는 보지 않았다.
- `.claude/settings.json`은 사용자가 바꾼 파일이라 건드리지 않았다.

## Blockers

- 없음
