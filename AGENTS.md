# Autonomous Agent Workflow Rules

## Branching & Git
- Work ONLY inside the current task worktree and branch already created and checked out by the workstation runner; do NOT run `git checkout main`, `git checkout -b`, or `git switch -c`.
- Never commit directly to `main`, `master`, `development`, `develop`, or the task's base branch.
- Ensure all changes are cleanly staged and committed to the current checked-out working branch with a clear conventional commit message (`feat: ...` or `fix: ...`) before finishing.

## Coding & Verification
- Follow existing architecture, coding standards, and conventions in this repository.
- If the repository has a build or test suite (`npm run build` / `pnpm build` / `dotnet test`), run it and fix any errors before your final commit.

## Completion & Pull Request Hand-off
- Do NOT run `git push`, `gh pr create`, `gh issue comment`, or update GitHub Project board statuses manually—the workstation runner and portal backend handle pushing, Pull Request creation (targeting the selected base branch with the requested PR title/description), issue commenting, and `In Review` / `Agent Failure` board transitions automatically after your final commit.