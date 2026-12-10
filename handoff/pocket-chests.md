---
owner: claude
status: review
branch: claude/project-thread-cxlf9j
updated: 2026-12-10
---

# 막힌 구석의 잠긴 상자

사용자 요청(지형 스크린샷의 막힌 구석을 가리키며): 이런 공간을 찾아 중견급 몹과 함께 잠긴 상자 보상을 넣자. 설계는 `Docs/CorruptionExpedition.md` 4.5.

## Done

- 탐지는 새로 만들지 않았다. 지형 스레드가 넣은 `ExpeditionRandomTerrain.Pockets`를 그대로 읽는다.
- `Assets/Scripts/GamePlay/Expedition/PocketChestRewards.cs`: 포켓에 상자 배치(앵커 거리, 상자 간격, 최대 수), 플레이어가 다가오면 수호 적 생성, 처치 시 해제, 접근 시 개봉과 보상(동전 20, 보물 선택).
- `Assets/Scripts/GamePlay/Expedition/PocketChest.cs`: 상자 상태(Locked / Unlocked / Opened)와 임시 표시.
- `Assets/Editor/PocketChestSceneAuthoring.cs`: 씬의 `Map` 아래 `Pocket Chests`와 꺼진 원본 `Pocket Chest`를 한 번 추가(`AddBatch`). 이미 있으면 아무것도 하지 않는다. `Assets/Data/Alpha/PocketGuardian.asset`(Hopper 복사, 체력 150, 피해 8, 크기 1.7)도 없을 때만 만든다.
- `Assets/Scenes/CorruptionExpedition.unity`: 위 오브젝트만 추가됨(271줄 추가, 삭제 없음).
- 기존 런타임 파일은 고치지 않았다.

## 돌린 검사 (2026-12-10, worktree `.worktrees/pocket-chests`)

| 검사 | 결과 |
| --- | --- |
| `PocketChestChecks.RunBatch` | 통과 (22, 시드 16: 포켓 1, 상자 1). 화면은 `Logs/pocket-chest.png` |
| `CorruptionExpeditionChecks.RunBatch` | 통과 (76, 시드 42: 포켓 2) |
| `CorruptionExpeditionChecks.RunSoak` | 통과 |

## Next

- 포켓이 맵당 1~2개뿐이다. 더 원하면 씬 `Map`의 `pocketNeckWidth`(5)나 `maximumPocketArea`를 키운다(지형 스레드 영역).
- 수호 적은 나타나자마자 플레이어를 쫓는다. 방을 지키며 기다리게 하려면 적 이동에 "대기" 상태가 필요하다.
- 상자 방향 표시, 개봉 효과, 실제 보상 내용과 그림은 사용자 결정 대기.
- 씬 병합 충돌이 나면 main 쪽 씬을 받고 `PocketChestSceneAuthoring.AddBatch`를 다시 돌리면 된다.

## Blockers

- 없음
