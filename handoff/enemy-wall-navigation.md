---
owner: claude        # claude | codex | gemini | human
status: review       # todo | in-progress | blocked | review | done
branch: main
updated: 2026-12-14
---

# 적 추적 경로와 벽 미끄러짐 개선

적이 벽 뒤의 플레이어를 돌아서 찾아오고, 벽에 붙었을 때 느려지지 않게 한다.

## Done

- 원인: 마찰이 아니었다. 적 콜라이더는 이미 `NoFriction`(마찰 0, Minimum)이다. 벽 쪽으로 비스듬히 밀면 물리가 속도의 옆 성분만 남겨서 느려졌고, 기존 스티어링은 몸 중심 0.55 앞 한 점만 검사해서 큰 적은 벽을 못 봤다. 경로(`GetDirection`)는 그 한 점이 막혔을 때만 한 틱씩 썼다.
- `EnemySteering`: 직선 3유닛 앞이 몸 폭만큼 열려 있으면 직진, 막히면 경로를 따르고, 목표까지 전체 직선이 열려야 직진으로 돌아온다(0.25초마다 검사). 모든 이동 방향은 몸 상자로 0.25 앞을 검사해 막힌 축을 버리고 벽을 따라 최고 속도로 간다.
- `HopMovementDefinition`: 홉 방향을 같은 스티어링에서 받는다. 전에는 경로 방향만 써서 원정에서 십자 방향으로만 뛰고, 경로가 아직 없으면 제자리에서 뛰었다.
- `EnemyTargeting.Toward`, `EnemyMovementContext`(스티어링에 목표 전달), `Docs/EnemySteering.md` 벽 절 추가.
- `EnemyMovementChecks.RunWallBatch` 추가: 슬라임과 플레이어 사이에 3칸 벽을 세우고 돌아서 6초 안에 도착하는지 본다.
- `FlowField.BuildDirections` 동점 수정: 비용이 같은 이웃을 평균하되, 이웃이 반대편에 있어 평균이 어느 쪽도 향하지 않으면(대칭 벽 바로 뒤) 첫 이웃 하나를 고른다. 전에는 벽 뒤 두 칸이 서로를 가리켜 적이 제자리에서 떨었다.
- 검사 결과(2026-12-14): `EnemyMovementChecks.RunBatch` 종료 코드 0, 단언 30개 통과.
  `[EnemyMovement] Around wall: arrived in 2.62976933s, distance=1.4978435.`

## Next

- 원정 씬에서 플레이 확인: 바위 뒤로 숨었을 때 적이 돌아오는지, Brute처럼 큰 적이 모서리에 걸리지 않는지.
- Boss(크기 2.5)는 몸이 칸보다 넓어 좁은 모서리에서 A* 경로를 그대로 못 따른다. 문제가 보이면 경로 탐색에 몸 폭 여유를 넣는다.
- 벽 타일 이음매에 걸리는 현상이 남으면 벽 Tilemap에 CompositeCollider2D를 붙인다(씬 수정이라 사용자 확인 필요).

## Blockers

- 없음
