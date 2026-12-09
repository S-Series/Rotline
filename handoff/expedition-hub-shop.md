---
owner: claude
status: review
branch: main
updated: 2026-12-09
---

# 원정 문서와 허브 상점 연결

원정 한 판의 규칙을 `Docs/Expedition.md`로 정하고, 원정(OvalExpedition)에서 막혀 있던 허브 상점을 기존 상점 화면에 연결한다.

## Done

- `Docs/Expedition.md` 새로 작성 (결정 5개는 2026-12-09 사용자 승인). `Docs/SPEC.md`의 미문서화 목록에서 원정 항목을 이 문서 참조로 변경.
- `ExpeditionRunSettings.shopRadius`(기본 3) 추가, `IsValid`에 포함. `.asset`에는 값이 없어 코드 기본값 3이 쓰인다(Inspector에서 저장하면 직렬화된다).
- `ExpeditionRun.NearShop` 추가(`Map.ShopPosition` 기준). 목표 문구에 근처일 때 " · F: 상점" 표시.
- `AlphaRunController`가 `ExpeditionRun.FieldInteractRequested`를 구독해 `NearShop`이면 `OpenPage("shop")`. `PhaseChanged`에서 `purchases` 초기화(페이즈당 한 번 구매). `OnDestroy`에서 구독 해제.
  - 조각 수집, 귀환 시작, 귀환 중 차단은 `ExpeditionRun.OnInteract`가 먼저 처리하므로 상점 쪽에 따로 조건이 없다.
- `ExpeditionMechanicChecks.RunShop` 추가: 멀리서는 안 열림, 앵커에서 열림, 구매 시 동전 차감, 같은 페이즈 재구매 불가, 페이즈 변경 후 재구매.
- 씬은 수정하지 않았다. 텍스트로 확인한 내용:
  - 상점 앵커 `Shop`(로컬 0, 4)에 `Marker`(SpriteRenderer, 노란색)와 `Label`(TextMesh "SHOP")이 저장돼 있다.
  - `AlphaSystemView`의 `shopPage`, `shopOffers` 3개, `AlphaRunController.ui`가 연결돼 있다.
- 로컬 커밋 2개(문서 / 상점). 푸시는 하지 않았다.

## 돌린 검사 (2026-12-09, batch-mode Editor)

| 검사 | 결과 |
| --- | --- |
| `ExpeditionMechanicChecks.RunShop` | 통과 (12 assertions, exit 0) |
| `ExpeditionMechanicChecks.RunIntegrated` | 실패 (exit 1) `Meteor is pending when the run ends.` |
| `ExpeditionSceneChecks.RunBatch` | 실패 (exit 1) `ExpeditionSceneChecks.cs:43`, 패턴 검증 또는 `count != 81` |

실패 두 건은 이번 변경을 되돌린 `faf9296` 상태에서도 똑같이 실패한다. 이번 작업이 만든 회귀가 아니다.

## Next

- 기존 검사 실패 두 건을 따로 조사한다(화산 미로 생성기 교체 `60d66b1`, 노이즈 화산 `1a6f088` 이후 검사가 따라오지 못한 것으로 보이나 확인하지 않았다).
- 배치 검사를 돌리면 `ProjectSettings/TimeManager.asset`이 새 직렬화 형식으로 바뀐다. 이번에는 git에서 되돌렸다.
- 상점 화면 문구 "각 물품은 한 번씩 구입할 수 있습니다."는 원정에서는 "페이즈마다 한 번씩"이 맞다. `AlphaSystemView.Refresh`에 있고 이번에는 건드리지 않았다.
- 직접 플레이 확인: 상점 앵커에서 F로 열리는지, 페이즈가 바뀐 뒤 다시 살 수 있는지, 목표 문구의 "F: 상점"이 보이는지.
- 2단계 나머지(정산, 귀환 버티기)는 `expedition-settlement.md`, `expedition-return-hold.md`로 이어졌다.

## Blockers

- 없음
