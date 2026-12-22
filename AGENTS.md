# Autonomous Agent Workflow Rules

## Branching & Git
- Work ONLY inside the current task worktree and branch already created and checked out by the workstation runner; do NOT run `git checkout main`, `git checkout -b`, or `git switch -c`.
- Never commit directly to `main`, `master`, `development`, `develop`, or the task's base branch.
- When the implementation is complete, you MUST stage and commit all changes (`git add -A` and `git commit -m "feat: ..."` or `"fix: ..."`) on the current checked-out branch before your final reply.

## Coding, Verification & Clarifications
- Follow existing architecture, coding standards, and conventions in this repository.
- Run relevant verification checks (`pnpm check-types`, `pnpm lint`, `pnpm test`, `pnpm build`) and fix any errors before your final commit.
- If a critical requirement is ambiguous or requires a user decision, do NOT guess or make partial commits—leave the working tree uncommitted, start your reply with `[NEEDS_USER_INPUT]`, and ask a concise question with clear options.

## Completion & Pull Request Hand-off
- Do NOT run `git push`, `gh pr create`, `gh issue comment`, or update GitHub Project board statuses manually—the workstation runner and portal backend handle pushing, Pull Request creation (targeting the selected base branch with the requested PR title/description), issue commenting, and `In Review` / `Agent Failure` board transitions automatically after your final commit.