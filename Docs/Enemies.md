# 적 목록

적 정의는 `Assets/Data/Alpha/*.asset`(`EnemyDefinition`)이다. 지금은 모두 `Assets/Prefabs/Enemies/Slime.prefab` 하나를 쓰고 색(`tint`)과 크기(`size`)만 다르다. 종류별 그림은 에셋이 생기면 넣는다.

| 적 | 이동 | 공격 | 등장 |
| --- | --- | --- | --- |
| Chaser | 추적 (`MoveChase_Default`) | 근접: 사거리 안에서 멈춰 준비 동작 뒤 타격 | 알파 방, 원정 1~3페이즈 |
| Hopper | 홉 (`MoveHop_Slime`) | 접촉 | 알파 방, 원정 1~3페이즈 |
| Shooter | 거리 유지 (`MoveKeepDistance_Default`) | 조준 사격 | 알파 방, 원정 2~3페이즈 |
| Charger | 돌진 (`MoveCharge_Default`) | 조준 → 방향 고정 → 일직선 돌진, 닿으면 즉시 피해 | 원정 1~3페이즈 |
| Bomber | 빠른 추적 (`MoveChase_Default`) | 자폭 | 원정 1~3페이즈 |
| Mortar | 느림, 원거리 유지 (`MoveKeepDistance_Default`) | 포격: 플레이어가 선 자리에 포탄을 던짐 | 원정 2~3페이즈 |
| Spreader | 배회, 플레이어를 피해 달아남 (`MoveWander_Default`) | 공격하지 않음. 지나간 땅을 오염시킴 | 원정 2~3페이즈 |
| Splitter | 느린 홉 (`MoveHop_Slime`) | 접촉. 처치하면 Splitling 둘로 분열 | 원정 2~3페이즈 |
| Splitling | 빠른 홉 (`MoveHop_Slime`) | 접촉 | Splitter가 죽은 자리 |
| PocketGuardian | 홉 (`MoveHop_Slime`) | 접촉 | 원정 포켓 상자 수호자 |
| Boss | 추적, 원거리 유지 (`MoveChase_Default`) | 탄막 사격 | 알파 런 보스 방 |

원정 페이즈별 등장 목록은 `Assets/Expedition/ExpeditionRunSettings.asset`의 `phases[].enemies`다. 같은 적을 여러 번 넣으면 그만큼 자주 나온다(아래 숫자가 넣은 횟수). 2026-12-14에 처음 잡은 값이고 플레이테스트로 고친다.

| 적 | 1페이즈 | 2페이즈 | 3페이즈 |
| --- | --- | --- | --- |
| Chaser | 3 | 2 | 1 |
| Hopper | 2 | 2 | 1 |
| Shooter | – | 2 | 2 |
| Charger | 1 | 1 | 2 |
| Bomber | 1 | 1 | 2 |
| Splitter | – | 1 | 1 |
| Mortar | – | 1 | 1 |
| Spreader | – | 1 | 1 |
| 합계 | 7 | 11 | 11 |

## 돌진 (Charger)

이동 정의가 공격까지 맡는다. 자세한 동작은 [EnemySteering.md](EnemySteering.md)의 Charge movement 절.

## 자폭 (Bomber)

`EnemyDefinition`의 `Explosion Radius`가 0보다 크면 자폭형이다. 플레이어가 `Melee Attack Range` 안에 들어오면 멈춰 서서 `Fuse Seconds` 동안 도화선이 탄다. 그동안 근접 준비 동작과 같은 원이 폭발 반경만큼 그려져 차오른다. 도화선이 끝나면 터지면서 죽고, 그 순간 반경 안에 있는 플레이어만 `Contact Damage`를 입는다.

- 피하는 법: 반경 밖으로 나가거나, 도화선이 타는 동안 처치한다. 처치하면 터지지 않는다.
- 스스로 터진 적은 처치가 아니다. `SpawnDirector.EnemyKilled`가 불리지 않아 처치 보상이 없다(사망 위치의 오염 씨앗은 그대로 남는다).
- 도화선은 `EnemyActor`의 근접 준비 동작을 그대로 쓴다. `EnemyAttackTelegraphs`가 없는 씬에서도 도화선은 타지만 원은 보이지 않는다.
- 폭발 반경은 도화선에 불이 붙는 거리(`Melee Attack Range`)보다 넓게 잡는다. 같으면 불이 붙자마자 한 걸음만 물러나도 피해진다.
- 검사: `EnemyAttackTelegraphChecks.RunBatch`의 Bomber 시나리오.

## 분열 (Splitter)

`EnemyDefinition`의 `Split Into`에 적 정의를 넣으면, 그 적이 처치될 때 죽은 자리 양옆에 `Split Count`마리가 나온다. 옆자리가 벽이면 죽은 자리에 나온다. Splitter(크고 느림, 체력 45)는 Splitling(작고 빠름, 체력 10) 둘로 갈라지고, Splitling은 `Split Into`가 비어 있어 더 갈라지지 않는다.

- 새끼는 부모의 스폰 배율(체력·피해·이동, 원정 페이즈)과 소속(둥지 증원인지, 화면 밖에서 사라지는 떠돌이인지)을 물려받는다.
- 새끼도 처치로 센다. Splitter 하나를 다 잡으면 `EnemyKilled`가 세 번 불린다.
- 처치가 아닌 소멸은 분열하지 않는다: 화면 밖 디스폰, `ClearEnemies`, 자폭.
- 적 수가 상한(`maximumEnemies`)에 닿으면 새끼가 덜 나온다.
- 검사: `EnemyMovementChecks.RunSplitBatch`.

## 포격 (Mortar)

`Ranged Style` 3. `Shot Interval`(3.5초)마다, 플레이어가 11 거리 안에 있으면 그 순간 플레이어가 선 자리로 포탄을 던진다. 벽 너머로도 쏜다(시야가 필요 없다는 점이 Shooter와 다르다). 떨어질 자리에 반경 1.8의 원이 1.2초 동안 차오르고, 떨어지는 순간 원 안에 있는 플레이어만 피해 8(원정 페이즈 피해 배율 적용)을 입는다. 원 밖으로 걸어 나가면 피한다.

- 포탄은 `AlphaHostileShots`가 들고 있다(`Lob` / `Shells`). 쏜 적이 죽어도 날아가던 포탄은 떨어지고, `AlphaHostileShots.Clear`가 일반 탄과 함께 지운다.
- 사거리·반경·비행 시간·피해는 `AlphaEnemyOffense`의 `Lob*` 상수다(다른 사격 방식도 값이 코드에 있다).
- 착탄 예고와 섬광은 `EnemyAttackTelegraphs`가 근접 준비 동작의 원·섬광 견본으로 그린다. 그 컴포넌트가 없는 씬에서는 예고 없이 떨어진다.
- 검사: `EnemyAttackTelegraphChecks.RunBatch`의 Mortar 시나리오.

## 오염 살포 (Spreader)

약하고(체력 12) 꽤 빠른(이동 3.0, 플레이어는 7.5~8) 적. 플레이어를 쫓지 않고 필드를 돌아다니며 지나간 땅을 오염시킨다. 내버려 두면 정화한 땅 주변이 다시 썩으므로 쫓아가 잡아야 한다.

- 이동(`WanderMovementDefinition`): 자기 주변 `Wander Radius`(6) 안의 걸을 수 있는 임의 지점으로 걷고, 도착하거나 `Retarget Seconds`(4초)가 지나면 새 지점을 고른다. 플레이어가 `Minimum Distance`(5) 안에 들어오면 반대쪽으로 달아나고, `Maximum Distance`(9) 밖으로 벗어나야 다시 배회한다. 모든 방향은 `EnemySteering`을 거쳐 벽을 따라 미끄러진다.
- 자국: `EnemyDefinition`의 `Trail Seconds`(0.6초)마다 `SpawnDirector`가 그 적이 선 칸 하나를 `CorruptionField.SeedCell`로 오염시킨다. 처치 때 쓰는 `Seed`(반경 1의 덩어리)보다 약한 한 칸짜리이고, 서서히 차오른 뒤에는 다른 오염처럼 번진다. 정화된 땅(보호 중인 칸)과 오염 상한은 그대로 지켜진다.
- 오염 필드가 없는 씬에서는 그냥 돌아다니기만 한다. 죽거나 화면 밖에서 디스폰되면 자국도 멈춘다.
- 검사: `EnemyMovementChecks.RunWanderBatch`(이동), `CorruptionExpeditionChecks.RunBatch`의 Trail(자국).
