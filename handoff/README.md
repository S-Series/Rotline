# handoff

작업 하나당 파일 하나. 에이전트가 바뀌어도 이 파일만 읽고 이어받을 수 있게 쓴다.

## 쓰는 법

1. `_TEMPLATE.md`를 `<slug>.md`로 복사한다. slug는 짧은 영어 kebab-case (예: `volcano-maze-tuning`).
2. front-matter를 채운다.
   - `owner`: `claude` | `codex` | `gemini` | `human`
   - `status`: 아래 흐름 참고
   - `branch`: 작업 브랜치 (worktree를 쓰면 그 경로도 본문에)
   - `updated`: `YYYY-MM-DD`
3. 작업을 멈출 때마다 Done / Next / Blockers를 갱신한다.
4. `done`이 된 파일은 사용자가 확인한 뒤 지우거나 그대로 둔다.

## 상태 흐름

```
todo → in-progress → review → done
              ↘ blocked ↗
```

- `todo`: 아무도 안 잡음. 누구나 가져갈 수 있다.
- `in-progress`: owner가 작업 중. **다른 에이전트는 이 작업과 관련 파일을 건드리지 않는다.**
- `blocked`: 사용자 결정·외부 요인 대기. Blockers에 무엇을 기다리는지 쓴다.
- `review`: 사용자 확인·커밋 대기. 커밋할 파일 목록과 커밋 메시지 제안을 Next에 쓴다.
- `done`: 사용자가 커밋까지 마쳤다.

owner를 바꿀 때는 이전 owner가 `review`/`blocked`/`todo`로 내려놓은 뒤에만 가져간다.
