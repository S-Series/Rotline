---
owner: claude
status: review
branch: corruption-expedition
updated: 2026-12-10
---

# 오염 원정 한 판 루프 구현

`Docs/CorruptionExpedition.md`의 루프를 새 씬 `Assets/Scenes/CorruptionExpedition.unity`에서 돌아가게 만든다. 기존 `OvalExpedition` 씬은 건드리지 않는다.

## Done

- 새 런타임 (`Assets/Scripts/GamePlay`)
  - `Corruption/PlayerCorruptionStatus.cs`: 오염도 게이지, 과오염 페널티, 정화지 강화. 새 씬에서 `AlphaCorruptionHazard`를 대체.
  - `Expedition/CorruptionExpedition.cs`: 오염 위 적 강화, 오염핵 생성·오염 전파·보상, B 키 귀환, 목표 문구.
  - `Expedition/CorruptionCore.cs`: 오염핵(씬에 저장된 꺼진 원본을 복제해 풀로 씀).
  - `Expedition/CorruptionShop.cs`, `CorruptionShopView.cs`: 시간이 흐르는 상점, 등급 확률, 새로고침, 투자.
  - `Expedition/CorruptionExpeditionHud.cs`: 목표, 오염도 게이지, 귀환 막대, 오염핵 화살표.
- 기존 코드 변경 (다른 씬 동작은 그대로여야 함)
  - `ExpeditionMap`: 둥지와 슬롯이 0개면 열린 전장으로 초기화(`InitializeOpenField`).
  - `ExpeditionRun`: 둥지 없이 바인딩 가능(`OpenField`), `FieldSpawnRate`, 마지막 페이즈 뒤 상승(`ExpeditionRunSettings.PhaseTable`).
  - `CorruptionField`: 정화지(`purifiedTilemap`이 비어 있으면 꺼짐), `sharePowerAcrossCells`.
  - `EnemyActor`: `SetGroundBuff`, 죽은 고정 표적 재사용. `SpawnDirector.EnemySpawned`.
  - `PlayerHealth`: `HealingMultiplier`, `LifeStealBlocked`/`LifeSteal`, `Drain`.
  - `PlayerPurificationController`: `Variant`(Aimed / WalkOver / AimedBeamDamage).
  - `AlphaRunController`: 동전 지갑이 직접 Play에서도 동작, `TrySpendCoins`, 정산에 오염핵 파괴 수. `AlphaProfile.invested`와 `Invest`.
  - `AlphaMainMenu`: 네 번째 모드 "오염 원정"(씬 저장 없이 코드만). `SurvivalRunHUD`: 종료 문구.
- 에디터: `CorruptionExpeditionSceneAuthoring`(씬을 한 번 만듦, 이미 있으면 거부), `CorruptionExpeditionChecks`(`RunBatch`, `RunSoak`).
- `ProjectSettings/EditorBuildSettings.asset`에 새 씬 추가.

## 맵 축소 (2026-12-10 추가)

사용자 요청: 맵이 너무 넓으니 랜덤 지형으로 지금의 1/8 크기로.

- `Expedition/ExpeditionRandomTerrain.cs`(새 파일): 시드 기반 노이즈로 땅 한 덩어리를 만들고, 해안 테두리와 바위를 `Obstacle Tilemap`에 런타임으로 칠한다. 값은 씬의 `Map` 오브젝트 인스펙터에 있다.
- `ExpeditionMap.InitializeOpenField`가 이 컴포넌트가 있으면 호출하고, `ExpeditionTerrain.RestrictTo`로 걸을 수 있는 칸을 땅으로 제한한다. 컴포넌트가 없는 씬은 동작이 같다.
- `CorruptionExpeditionSceneAuthoring.AddRandomTerrainBatch`로 기존 씬에 컴포넌트만 추가했다(레이아웃과 저장값은 그대로).
- 검사: `CorruptionExpeditionChecks.RunBatch` 67 통과(땅 51718칸, 전장의 11.0%, 목표 12.5%), `RunSoak` 통과, `ExpeditionMapChecks` 2089 통과, `ExpeditionMechanicChecks.RunIntegrated` 통과. 검사는 `Logs/corruption-expedition-terrain.png`에 땅 모양을 남긴다.
- 확정: 면적 1/8(354)에서 가로세로 1.2배 해 `landWidth` 425 (사용자 지시).

## 칸 크기 절반 (2026-12-10 추가)

사용자 요청: 한 칸이 너무 커서 투박해 보이니 더 촘촘하게.

- 씬: Grid 아래 Tilemap 스케일 0.5(`CorruptionExpeditionSceneAuthoring.RefineGridBatch`). 칠해져 있던 타일은 2×2칸으로 다시 칠해 위치와 크기를 유지했다. `Terrain Rim Tilemap`(충돌 없음) 추가.
- `CorruptionField`: `Unit`(월드 1단위당 칸 수)로 칸 단위 설정을 환산. 칸 크기 1인 다른 씬은 값이 그대로다.
- `ExpeditionTerrain`: 타원 모드가 1 이하의 정사각 칸을 허용. `ExpeditionRandomTerrain`: 칸 크기 반영, 좁은 틈 메우기, 깊은 테두리는 충돌 없는 Tilemap으로.
- 검사: `CorruptionExpeditionChecks.RunBatch` 67 통과(땅 206887칸, 넓이는 전과 같은 11.0%), `RunSoak`, `ExpeditionMapChecks` 2089, `ExpeditionMechanicChecks.RunIntegrated`, `PurificationChecks` 통과. 씬 로딩은 약 0.8초에서 1.3초로 늘었다.
- 볼 것: 적이 바위 모서리에서 걸리는지. 길찾기는 칸 중심을 따라가므로 벽에서 0.25 떨어진 경로가 나올 수 있다.

## 판정과 화면 분리 (2026-12-10 추가)

사용자 승인: 타일맵은 판정용, 화면은 더 자잘한 픽셀. 벽은 듀얼 그리드, 오염·정화는 마스크 셰이더. 임시 그림으로 구조만.

- 새 파일: `Corruption/CorruptionMaskView.cs`, `Assets/Expedition/Visual/CorruptionMask.shader`와 `.mat`, `Assets/Editor/TerrainEdgeTileBaker.cs`, `Assets/Expedition/Tiles/TerrainEdge/`(PNG 15장과 Tile 15개).
- `ExpeditionRandomTerrain`: `wallVisual`과 `edgeTiles`가 있으면 듀얼 그리드로 벽을 그리고, 충돌 타일은 해안 3단위까지만 칠한다. `CellBounds` 공개.
- `CorruptionField`: `VisualChanged`, `VisualCells`, `ReadVisual` 추가. 타일맵 갱신은 그대로라 다른 씬은 영향이 없다.
- 씬(`SplitVisualsBatch`): 판정용 타일맵 렌더러 3개를 끄고, `Terrain Rim Tilemap`을 `Terrain Visual Tilemap`으로 바꿔 반 칸 옮기고, `Map/Corruption Visual`을 추가했다.
- 검사: `CorruptionExpeditionChecks.RunBatch` 69 통과, `RunSoak`, `ExpeditionMapChecks`, `ExpeditionMechanicChecks.RunIntegrated`/`RunSpawn`, `PurificationChecks` 통과. 화면은 `Logs/corruption-expedition-hud.png`로 확인.
- 남은 것: 실제 타일 그림, 마스크 색과 질감 조정. 마스크 텍스처는 바뀐 프레임마다 통째로 올린다(약 1000×630 RGBA). 느리면 바뀐 영역만 올리도록 바꾼다.

## 돌린 검사 (2026-12-10, worktree의 batch-mode Editor)

| 검사 | 결과 |
| --- | --- |
| `CorruptionExpeditionChecks.RunBatch` | 통과 (62 assertions) |
| `CorruptionExpeditionChecks.RunSoak` | 통과 (5배속 100초 자동 진행, 오류 로그 없음) |
| `ExpeditionMechanicChecks.RunShop` / `RunReturn` / `RunSettlement` / `RunSpawn` / `RunIntegrated` | 통과 (12 / 26 / 8 / 9 / 19) |
| `ExpeditionMapChecks.RunBatch` | 통과 (2089) |
| `PurificationChecks.RunBatch` | 통과 |
| `AlphaPersistenceChecks.RunBatch` | 통과 (16) |
| `PlayerHealthContractChecks.RunBatch` | 통과 (65) |
| `SurvivalRunChecks.RunBatch` | 실패 3회: `Treasure must offer and grant a supported attack modifier.` 이번 변경 전부터 있던 간헐 실패(`handoff/enemy-offscreen-spawn.md` 참고) |

주의: 새 worktree에 `UserSettings/Search.index`가 없으면 Unity가 시작할 때 `UnityEditor.Search.SearchDatabase` 예외를 로그에 남기고, "런타임 오류 없음"을 확인하는 검사가 전부 실패한다. main의 `UserSettings/Search.index`를 복사하면 사라진다.

## 피격 표시와 지형 보강 (2026-12-10 추가)

- `Assets/Scripts/GamePlay/Enemies/HitFeedbackView.cs` 신규. 적·오염핵 피격 시 번쩍임, 타격 불꽃, 피해 숫자. 씬의 `Hit Feedback` 아래 꺼진 견본 두 개를 풀로 복사한다(정렬 레이어 Front UI).
- `CorruptionExpeditionSceneAuthoring.AddHitFeedbackBatch`: 기존 씬에 한 번만 추가한다(이미 있으면 건드리지 않음).
- `ExpeditionRandomTerrain`: `landWidth` 425, 용암지대 방식의 큰 암벽(`ridge*`)과 구불구불한 길(`trail*`) 추가.
- 검사: `CorruptionExpeditionChecks.RunBatch` 74개, `RunSoak`, `ExpeditionMapChecks` 2089개, `PurificationChecks` 통과. 그림은 `Logs/corruption-expedition-{terrain,hit}.png`.
- 남은 일: 플레이어 공격 모양(실제 판정 범위)과 적 공격 예고 표시는 아직 손대지 않았다. 사용자 답을 기다린다.

## Next

- 사용자 플레이 확인: 메뉴에서 "오염 원정" 모드. 캠핑이 여전히 최선인지, 화살표가 읽히는지, 정화 변형 셋 중 무엇이 좋은지, 상점 패널 위치.
- 남은 결정은 `Docs/CorruptionExpedition.md` 9절.
- 만들지 않은 것: E 토글, 오염핵 근처 정화지 수명 절반, 가장 오래된 오염핵 화살표 색, 직접 Play 시 정산.
- `Docs/Purification.md`, `Docs/Expedition.md`는 사용자가 main에서 고치는 중이라 건드리지 않았다. 새 씬의 오염도 규칙은 `CorruptionExpedition.md` 3.2b에 있다.
- 배치 검사를 돌리면 `.vscode/settings.json`, `ProjectSettings/TimeManager.asset` 등이 바뀔 수 있다. 커밋하지 않고 되돌렸다.

## Blockers

- 없음
