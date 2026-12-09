# Rotline 참고 사양

AGENTS.md에 넣기엔 긴 참고 자료. 사실이 바뀌면 이 파일을 고친다.

## 씬

| 씬 | 용도 |
| --- | --- |
| `Bootstrap` | 시작 진입점 |
| `MainMenu` | 메뉴, 캐릭터·모드 선택, 영구 강화 (빌드 첫 장면) |
| `Gameplay` | 생존 런·방 탐험. `Survival Run > Run HUD`, `Alpha System Pages`에 UI 저장 |
| `OvalExpedition` | 원정 모드 (둥지 4종: Volcano / Maze / Flood / Colony) |
| `ItemTest`, `EquipmentFieldTest`, `VolcanoNoiseTest` | 개발용 시험 씬 |

## 배치 검사 (Assets/Editor)

공통 진입은 `BatchCheckGuard.Run(key, timeoutSeconds, prepare)`. batch-mode가 아니거나 Play 중이면 예외, 그래픽 디바이스가 없으면 실패한다. 검사용 프로필은 `Logs/BatchProfiles/<guid>.json`에 따로 만든다.

| 영역 | 검사 파일 |
| --- | --- |
| 알파 전반·저장 | `AlphaChecks`(100s), `AlphaPersistenceChecks`, `AlphaHostileShotsChecks`, `MenuHierarchyChecks` |
| 페이싱 관찰 | `AlphaPacingProbe`(120s) — 판정이 아니라 측정. 결과는 `Docs/BalancePlaytest.md` |
| 생존 런 | `SurvivalRunChecks`(75s, `CombatRegressionChecks` 포함) |
| 전투 | `Combat*Checks`, `ChargeInputChecks`, `Modifier*Checks`, `PlayerStatsRegressionChecks`, `PlayerHealthContractChecks` |
| 아이템 | `Item*Checks`, `RewardCompatibilityChecks` |
| Isaac 아이템 세트 | `IsaacBatch1Checks`(180s), `IsaacAdvancedChecks*`, `IsaacPassiveChecks`, `IsaacCompanionChecks`, `IsaacContent*` |
| 원정 | `ExpeditionMapChecks`(120s), `ExpeditionMechanicChecks`, `ExpeditionSceneChecks` |
| 적·정화 | `EnemyMovementChecks`, `PurificationChecks` |

`RunBatch`가 없는 파일은 다른 검사가 호출하는 보조 검사일 수 있다. 돌리기 전에 해당 클래스에 `RunBatch`가 있는지 확인한다.

`ExpeditionMechanicChecks`에는 `RunBatch`가 없다. `RunShop`, `RunIntegrated`, `RunVolcano`, `RunMaze`, `RunFlood`, `RunColony`를 따로 실행한다.

`ExpeditionSceneChecks.RunBatch`는 현재 씬에서 실패한다(2026-12-09 확인). 패턴 조합 81개, 경계 100×60 같은 옛 맵 가정으로 쓰였고, 실제 씬은 화산이 생성형 패턴 하나라 조합이 27개다. `ExpeditionMapChecks`에도 같은 81 가정이 있다(실행해 보지는 않았다). 전장 지형을 교체할 때 다시 쓴다.

저작·셋업 도구(검사 아님, 실행 전 사용자 확인): `AlphaSetup`, `AlphaSceneAuthoring`, `RunUISceneAuthoring`, `RunUIRepair`, `SurvivalRunSetup`, `CombatExampleAssets`, `TemporaryItemAssets`, `IsaacContentAuthoring`, `VolcanoTerrainBaker`.

## 저장 데이터

프로필은 `Application.persistentDataPath/alpha-profile.json`. 임시 파일에 쓴 뒤 교체하고 `.bak`으로 복구한다. 검사는 실제 프로필을 건드리지 않는다.

## 문서화되지 않은 시스템 (2026-12-08 기준)

- 원정 모드: 한 판의 흐름과 작업 순서는 [Expedition.md](Expedition.md). 둥지 기믹·코어·페이즈 수치의 세부는 아직 문서가 없다.
- Isaac 기반 아이템 50종 (`Assets/Data/Isaac`, `IsaacPassiveRuntime`, 동료)

이 영역을 고치는 에이전트는 이해한 내용을 `Docs/`에 새 문서로 남긴다.
