# Rotline 에이전트 규칙

Claude, Codex, Gemini가 함께 쓰는 유일한 규칙 파일이다. `CLAUDE.md`, `GEMINI.md`는 이 파일을 가리키기만 한다. 규칙을 바꿀 때는 이 파일만 고친다.

## 스택

| 항목 | 값 |
| --- | --- |
| 엔진 | Unity 6000.3.15f1, URP 2D |
| 입력 | Input System 1.19 |
| 언어 | C# (Assets/Scripts 런타임, Assets/Editor 에디터 전용) |
| 장르 | 탑다운 로그라이트 서바이버, 오프라인 싱글 |
| 설계 문서 | `Docs/` (한국어). 긴 참고 자료는 [Docs/SPEC.md](Docs/SPEC.md) |

주요 폴더: `Assets/Scripts/{Alpha,App,Core,GamePlay,Input}`, `Assets/Editor`(검사·저작 도구), `Assets/Data`, `Assets/Expedition`, `Assets/Scenes`, `Docs`.

## 빌드와 검증

검증은 Unity Test Framework가 아니라 `Assets/Editor`의 `*Checks.RunBatch` 배치 검사다. 검사는 **별도의 batch-mode Editor**에서 Play Mode로 돈다(`BatchCheckGuard.Run`). `-nographics`는 쓰지 않는다.

```
Unity.exe -batchmode -projectPath <프로젝트 경로> -executeMethod SurvivalRunChecks.RunBatch -logFile <로그 경로>
```

- 종료 코드 0이 통과다. 실패 원인은 로그의 `[BatchCheck]` 줄과 예외를 본다.
- 바꾼 영역의 검사만 돌린다. 예: 원정 맵 → `ExpeditionMapChecks`, 아이템 → `Item*Checks`/`Isaac*Checks`, 전투 → `Combat*Checks`, 생존 런 → `SurvivalRunChecks`.
- 사용자가 같은 프로젝트를 Editor로 열어 두는 경우가 많다. 같은 폴더에 두 번째 Editor는 뜨지 않으므로, 배치 검사는 별도 worktree에서 돌리거나 사용자에게 요청한다.
- 열려 있는 Editor를 닫거나 씬을 저장하지 않는다. 필요하면 먼저 묻는다.

## 브랜치와 커밋

- 기준 브랜치는 `main`. 에이전트는 `main`을 포함해 **로컬 커밋을 해도 된다.** 동시 작업이면 worktree 브랜치를 쓴다.
- 커밋은 작업 단위로 나누고, 커밋 전에 파일 목록과 한 줄 메시지를 사용자에게 알린다.
- **푸시와 GitHub PR은 하지 않는다.** 푸시는 사용자가 한다. 작업은 로컬에서만 한다.
- 커밋에는 해당 에셋의 `.meta` 파일을 함께 포함한다.

## 코드 규칙

- 10년차 게임 프로그래머가 읽기 쉬울 것: 간결하게, 과설계하지 않는다.
- 기존 네이밍과 폴더 구조를 따른다. 에디터 전용 코드는 `Assets/Editor`에 둔다.
- 공유 ScriptableObject에 실행 상태(쿨타임, 횟수 등)를 저장하지 않는다.
- 설계를 바꾸면 해당 `Docs/*.md`를 같이 고친다.

### Scene authoring

Place UI and other scene-authored objects in the saved Unity hierarchy so they can be edited in the Inspector before Play. Runtime code should bind behavior, update data, and activate existing panels instead of rebuilding their layout. Apply this to new work; convert existing runtime-generated systems when working on them. Dynamic gameplay entities such as spawned enemies/projectiles may still be instantiated or pooled as gameplay requires.

Preserve hand-edited scenes and prefabs. Setup/installation tools must not replace authored layouts. Item icons remain empty unless the user provides or requests assets.

### Action controls

Normal attacks and purification run automatically in their selected mode, aimed with the mouse. Reserve primary-button press/hold/release for charge actions. Keep pause, run-end and mode-change cancellation intact.

## 핸드오프 프로토콜

작업마다 `handoff/<slug>.md` 파일 하나를 쓴다. 공용 보드 파일 하나에 몰아 쓰지 않는다. 자세한 사용법은 [handoff/README.md](handoff/README.md).

1. 시작 전에 `handoff/`를 훑는다. 다른 에이전트가 `in-progress`로 잡은 작업과 그 파일은 건드리지 않는다.
2. 새 작업은 `handoff/_TEMPLATE.md`를 복사해 만들고 `owner`, `status: in-progress`, `branch`, `updated`를 채운다.
3. 끝내거나 멈출 때 Done / Next / Blockers를 갱신하고 상태를 `review`·`blocked`·`done` 중 하나로 바꾼다.
4. 다음 사람이 이 파일만 읽고 이어받을 수 있게 쓴다(바꾼 파일, 돌린 검사와 결과, 남은 일).

## 동시 작업: git worktree

여러 에이전트가 동시에 일하면 각자 worktree를 쓴다. worktree는 `.worktrees/` 아래에 두며 git에서 무시된다.

```
git worktree add -b <branch> .worktrees/<slug> main
git worktree remove .worktrees/<slug>
```

새 worktree는 Unity가 `Library/`를 처음부터 다시 임포트하므로 첫 실행이 오래 걸린다.

## 금지

- 푸시, force-push, PR 생성 (사용자가 한다)
- `git stash` 공유 사용, 다른 에이전트의 브랜치·worktree 수정
- 사용자의 Editor 종료, 묻지 않은 씬·프리팹 저장
- 저작된 씬·프리팹 레이아웃을 셋업 도구로 덮어쓰기
- 에셋·패키지 설치 (사용자가 직접 입력한 승인이 있을 때만)
