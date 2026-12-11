---
owner: claude
status: review
branch: claude/project-thread-4m3q7b
updated: 2026-12-11
---

# 오염 원정 상점: 아이작 아이템 등급 재분류

사용자 보고: 아이작 기반 아이템이 고성능인데 오염 원정 상점에 너무 자주 나온다.

## 원인

- `CorruptionShop.Roll`은 칸마다 등급을 뽑고(희귀 20%, 전설 3%, 핵마다 증가) 그 등급 풀에서 고르게 고른다.
- 아이작 50종 중 48종이 `rarity` 값 없이 일반(0)이었다. 일반 풀 53종 중 48종이 아이작이라 칸당 약 79%가 아이작, 가격은 일반가 8이었다.

## Done

- `Assets/Data/Isaac/Items/*.asset` 48개에 `rarity`를 넣었다. 전설 12종, 나머지 희귀(목록은 `Docs/CorruptionExpedition.md` 5.1). 코드 변경 없음.
- `CorruptionExpeditionChecks.Shop`에 검사 추가: 보물 풀 아이템이 일반이면 실패, 진열 300회에서 희귀 이상 비율이 상점 확률과 8%p 안, 전설 해금 전 전설 없음.
- `Docs/CorruptionExpedition.md` 5.1에 규칙과 임시 등급을 적었다.
- `ExpeditionMechanicChecks.RunShop`은 옛 원정(허브 상점, `AlphaRunController`) 검사라 이번 변경과 무관하다. 건드리지 않았다.

## 돌린 검사

- `CorruptionExpeditionChecks.RunBatch` (2026-12-11, worktree batch-mode): 통과, 132 assertions, exit 0. 로그: `shop: 37.3 % of 900 goods are rare or better (odds 38.0 %), 0 legendary` (검사 중 핵을 부숴 확률이 38%).

## Next

- 전설 12종 목록은 추측이다. 사용자 확인 필요.
- 가격(8/12/20)은 그대로다. 핵 보상 15에 비해 희귀 12가 싼지는 플레이 후 조정.
- 등급 변경은 `FieldEquipmentRun`의 등급 테두리·문구에도 반영된다(그 모드가 아이작 아이템을 쓰는 경우).

## Blockers

- 없음
