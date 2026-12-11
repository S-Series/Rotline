---
owner: claude
status: review
branch: claude/project-thread-4m3q7b
updated: 2026-12-11
---

# 오염 원정 상점: 아이템 퀄리티 0~5와 퀄리티별 등장 확률

사용자 보고: 아이작 기반 아이템이 고성능인데 오염 원정 상점에 너무 자주 나온다.
사용자 결정(2026-12-11): 아이템별로 퀄리티를 지정하고 등장 확률을 퀄리티에 건다. 0퀄 70%, 1퀄 20%, 2퀄 5%, 3퀄 3%, 4퀄 1.5%, 5퀄 0.5%. 명칭은 나중에 바뀔 수 있다.

## 원인

- 예전 `CorruptionShop.Roll`은 칸마다 일반/희귀/전설을 뽑았는데, 아이작 50종 중 48종이 `rarity` 값 없이 일반이었다. 일반 풀 53종 중 48종이 아이작이라 칸당 약 79%가 아이작, 가격은 8이었다.

## Done

- `ItemDefinition`에 `quality`(0~5, `Quality`, `MaximumQuality`) 추가. `rarity`는 `FieldEquipmentRun` 테두리용으로 그대로 뒀다.
- `CorruptionShop`: 등급 확률 필드를 지우고 `qualityOdds`, `qualityPrices`, `attackRewardQuality`, `oddsBoostPerCore`, `maximumCoreBoost`, `lockedQuality`, `qualityUnlock`(옛 `legendaryUnlock`), `betterOddsBoost`(옛 `betterOddsBonus`)로 바꿨다. `Chance(quality)`가 현재 확률을 돌려준다. `Offer.Rarity`는 `Offer.Quality`가 됐다.
- `CorruptionShopView`: 물품 앞에 `[n퀄리티]`를 붙인다(0퀄은 표시 없음). 이름이 들어간 곳은 이 문구와 `NextUnlock` 문구뿐이다.
- `Assets/Data/Isaac/Items/*.asset` 50개에 `quality` 1~5를 넣었다(임시, 목록은 `Docs/CorruptionExpedition.md` 5.1). 능력치 아이템 5종은 값이 없어 0퀄이다. 앞 커밋에서 넣었던 `rarity` 변경은 되돌렸다.
- 씬은 저장하지 않았다. `CorruptionExpedition.unity`에는 옛 필드 값이 남아 있고(무시됨) 새 필드는 코드 기본값으로 읽힌다. Inspector에서 저장하면 직렬화된다.
- `CorruptionExpeditionChecks.Shop`: 보물 풀 아이템이 0퀄이면 실패, 진열 1000회에서 퀄리티별 비율이 `Chance`와 3%p 안, 투자 30 전에는 4·5퀄 확률 0.
- `ExpeditionMechanicChecks.RunShop`은 옛 원정(허브 상점, `AlphaRunController`) 검사라 무관하다. 건드리지 않았다.

## 돌린 검사

- `CorruptionExpeditionChecks.RunBatch` (2026-12-11, worktree batch-mode): 통과, 138 assertions, exit 0. 핵 6개를 부순 상태에서 0퀄 61.4%(확률 61.0%), 1퀄 27.2%(27.9%), 2퀄 7.1%(7.0%), 3퀄 4.3%(4.2%), 4·5퀄 0%(투자 전 잠김).

## Next

- 아이작 50종 퀄리티 배정은 추측이다. 사용자 확인 필요.
- 4·5퀄은 투자 30 전에는 나오지 않는다(옛 전설 해금을 이어받음). 처음부터 나오게 하려면 `qualityUnlock`을 0으로.
- 가격 8/12/18/26/36/50과 핵 보정(핵당 +10%, 상한 +150%)은 임시 값이다.
- `ItemRarity`와 `quality`가 겹친다. `FieldEquipmentRun`을 손볼 때 하나로 합칠지 정한다.
- 2026-12-11 사용자 승인으로 로컬 main에 fast-forward 병합했다. 푸시는 하지 않았다.

## Blockers

- 없음
