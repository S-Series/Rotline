---
owner: claude
status: review
branch: main
updated: 2026-12-08
---

# 멀티 에이전트 핸드오프 구조 세팅

Claude, Codex, Gemini가 같은 규칙과 작업별 핸드오프 파일을 공유하도록 문서 구조를 만든다.

## Done

- `AGENTS.md`를 단일 규칙 파일로 확장 (기존 Scene authoring, Action controls 규칙은 원문 유지)
- `CLAUDE.md`(`@AGENTS.md`), `GEMINI.md`, `.gemini/settings.json`(`context.fileName`) 추가
- `Docs/SPEC.md`: 씬, 배치 검사 목록, 저장 데이터, 미문서화 시스템
- `handoff/README.md`, `handoff/_TEMPLATE.md`, 이 파일
- `.gitignore`에 `/.worktrees/` 추가
- 문서만 바뀌어 배치 검사는 돌리지 않음

## Next

- 사용자: 아래 파일 커밋
  - `AGENTS.md`, `CLAUDE.md`, `GEMINI.md`, `.gemini/settings.json`, `Docs/SPEC.md`, `handoff/`, `.gitignore`
  - 제안 메시지: `docs: 멀티 에이전트 규칙과 handoff 보드 추가`
- 커밋 후 이 파일을 `done`으로 바꾼다.

## Blockers

- 없음
