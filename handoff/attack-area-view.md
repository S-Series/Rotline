---
owner: claude
status: review
branch: attack-area
updated: 2026-12-10
---

# 플레이어 공격 범위 표시

플레이어가 공격할 때마다 실제 판정 범위(근접은 휘두른 부채꼴, 투사체는 지나온 자취)를 그린다. 대상 씬은 `Assets/Scenes/CorruptionExpedition.unity`. 설계는 `Docs/CorruptionExpedition.md` 7.3.

## Done

- 새 파일
  - `Assets/Scripts/GamePlay/Player/Combat/AttackAreaTrace.cs`: 판정 코드가 검사하는 자세를 알리는 정적 이벤트(`Swing`, `Body`, `Ended`). 듣는 쪽이 없으면 아무 일도 없다.
  - `Assets/Scripts/GamePlay/Player/Actions/AttackAreaView.cs`: 이벤트를 받아 메시 하나에 부채꼴과 자취를 채운다. 값은 전부 인스펙터.
  - `Assets/Editor/AttackAreaSceneAuthoring.cs`: 씬에 `Attack Area` 오브젝트를 한 번만 추가(`AddBatch`, 이미 있으면 건드리지 않음). 메뉴 `Tools/Rotline/Add Attack Area View To Open Scene`.
  - `Assets/Editor/AttackAreaChecks.cs`: `RunBatch`.
- 기존 코드에는 알림 줄만 넣었다(동작 변화 없음)
  - `AttackHitbox.Scan` / `End`: 근접 콜라이더 자세와 끝.
  - `AttackBodyRuntime.Scan` / `Dispose`: 모듈 공격 몸체(투사체, 빔, 고리).
  - `AttackBranchRunner`: 아이작 계열 몸체의 이동 표본, 빔, 종료.
- 씬: 루트에 `Attack Area`(MeshFilter, MeshRenderer, AttackAreaView) 추가. 재질 `Assets/Resources/PurificationLine.mat`, 정렬 Play Field 0. 다른 오브젝트는 그대로다.
- 문서: `Docs/CorruptionExpedition.md` 7.3.

## 펄스 원 제거 (2026-12-10 추가)

사용자 결정으로 공격마다 퍼지던 원형 펄스를 이 씬에서 껐다. 씬의 `Attack Feedback` / `AttackFeedbackView.pulseDuration`을 0.18에서 0으로 바꾼 것이 전부다(코드 변경 없음, 다른 씬은 그대로). `AttackAreaChecks`, `CorruptionExpeditionChecks.RunBatch` 통과.

## 돌린 검사 (2026-12-10, worktree `.worktrees/attack-area`의 batch-mode Editor)

| 검사 | 결과 |
| --- | --- |
| `AttackAreaChecks.RunBatch` | 통과 (11). 검: 그려진 호 140.0도, 반경 3.00 = 판정 100 + 40도, 사거리 3.00 |
| `CorruptionExpeditionChecks.RunBatch` / `RunSoak` | 통과 |
| `CombatPlayModeChecks.RunBatch` | 통과 |
| `CombatRegressionChecks.RunBatch` | 로그상 전부 통과(Combat 34, CombatModules 38, PlayerStats, ModifierScope, ModifierCollection). 이 진입점은 Editor를 스스로 끝내지 않아 프로세스를 직접 멈췄다 |
| `IsaacAdvancedChecks.RunBatch` | 실패(종료 코드 1). 548개 통과 뒤 `Acquire advanced-passive-Pyromaniac: Needs authored IsaacPassiveRuntime.` Gameplay 씬에 컴포넌트가 없다는 내용이고 이 작업은 그 씬을 건드리지 않았다. main에서 같은 결과인지는 확인하지 못했다 |

main(f083cf4, 적 공격 예고와 잠긴 상자 포함)을 병합한 뒤 다시 돌린 것: `AttackAreaChecks`, `CorruptionExpeditionChecks.RunBatch`, `EnemyAttackTelegraphChecks`, `PocketChestChecks` 모두 통과. 씬 충돌은 main의 씬을 받고 `AddBatch`를 다시 돌려 풀었다.

## Next

- 사용자 플레이 확인: 색과 유지 시간이 읽히는지.
- 다른 씬(`Gameplay`, `OvalExpedition`)에는 넣지 않았다. 메뉴로 추가할 수 있다.
- 병합 때 씬이 충돌하면 main의 씬을 받고 `AttackAreaSceneAuthoring.AddBatch`를 다시 돌리면 된다(추가만 한다). 그 뒤 `trailSeconds` 0.35, `trailColor` 알파 0.55는 스크립트 기본값이라 그대로 들어간다.
- 정지한 채 지속되는 몸체(고정 빔 등)는 쓸고 간 넓이가 없어 따로 그려지지 않는다. 몸체 자체의 선은 원래대로 보인다.

## Blockers

- 없음
