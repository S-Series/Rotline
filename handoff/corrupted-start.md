---
owner: claude
status: review
branch: claude/project-thread-vpzbhf
updated: 2026-12-11
---

# 오염된 시작: 출발점 정화 구역 + 나머지 전부 오염

오염 원정이 썩은 땅에서 시작한다(사용자 지시, 2026-12-11). 출발점 둘레에 걸을 수 있는 땅의 약 10%를 시드로 정해지는 불규칙한 정화 구역으로 만들고, 나머지는 전부 오염시킨다. 설계는 `Docs/CorruptionExpedition.md` 3.7. worktree는 `.worktrees/corrupted-start`.

## Done

- `Assets/Scripts/GamePlay/Corruption/CorruptionField.StartRegion.cs`(신규): `CorruptAllButStart`. 인스펙터 값 `startPurifiedShare`, `startRegionRoughness`, `startRegionFeatureSize`, `startRegionPermanent`.
- `CorruptionField.cs`: `Awake`에서 호출, `MarkPurified` 분리, `SetTileFlags`를 `RefreshTile`로 옮김(한꺼번에 칠한 칸도 색이 먹게).
- `ExpeditionMap.cs`: `ReachableCells`(출발점에서 걸어갈 수 있는 칸 집합) 노출.
- `Assets/Scenes/CorruptionExpedition.unity`: `CorruptionField`에 값 4줄만 추가(0.1 / 0.6 / 25 / 켬). 다른 씬은 기본값 0이라 그대로다.
- `Assets/Editor/CorruptionExpeditionChecks.cs`: 시작 구역 검사(넓이, 시드 재현, 불규칙한 테두리) 추가. 기존 규칙 검사는 중립 땅이 필요해 `NeutralGround`로 출발점 둘레를 중립으로 만든 뒤 돈다. `RunSpread`는 "중립이 된 땅으로 오염이 되돌아온다"로 고쳐 썼다(예전: 씨앗 20곳이 각자 자란다). `RunPerf`의 구멍 위치는 20 → 80.
- 사용자 확정(2026-12-11): 시작 구역은 영구 유지, 구조물을 놓을 예정. 오염핵은 시작 구역 안에 생기지 않게 했다(`IsStartRegion`, `CorruptionExpedition.TrySpawnCore`). 규칙 검사 215개 항목 통과.
- 사용자 수정(2026-12-11): 영구 정화지는 구조물(성역) 안뿐이다. `PurifiedSanctuary.cs`(반경) 추가, `startRegionPermanent` 제거, 시작 구역 나머지는 15초 정화지. 오염핵은 `IsSanctuary` 밖에만. 씬에는 `SanctuarySceneAuthoring.AddBatch`로 출발 지점 아래 `Sanctuary` 하나를 추가했다(이미 있으면 건드리지 않음). 저장하면서 Unity가 `CorruptionShop`의 예전 필드 이름을 새 이름으로 다시 썼다(값은 코드 기본값과 같다). 다시 돌린 검사: RunBatch 218개 항목, RunSpread, RunPerf, RunSoak, PocketChestChecks 통과.
- 검사 결과는 아래 "검사" 참고.

## 검사

worktree에서 2026-12-11에 돌렸고 전부 종료 코드 0이다.

- `CorruptionExpeditionChecks.RunBatch`: 155개 항목. 시드 42는 땅 60032칸의 10.0%, 테두리까지 36~60. 시드 43은 28~51.
- `RunSpread`: 20초에 53912 → 54439칸. `RunPerf`: 확산 한 번 2.2 ms, 마스크 0.12 ms. `RunSoak`: 99초 방치, 오류 없음.
- `PocketChestChecks`, `EnemyAttackTelegraphChecks`, `AttackAreaChecks`: 통과.

## Next

- 사용자 결정 대기(문서 9절 0번): 재오염 속도, 구역 밖 적 강화·오염도 수치, 되찾은 비율 HUD.
- 씬 로딩 때 약 0.9초(에디터)가 든다. 줄이려면 오염 Tilemap 일괄 칠하기(약 0.35초)를 렌더러가 꺼진 씬에서 건너뛰는 방법이 있다.

## Blockers

- 없음
