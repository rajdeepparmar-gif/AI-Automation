# Autonomous PR Workflow Rules

## Branching & Git
- Always run `$env:GIT_TERMINAL_PROMPT=0; git checkout main; git pull origin main` before starting work.
- Create a new branch named `feat/issue-<number>-<short-slug>` (or `fix/issue-<number>-<short-slug>`).
- Never commit directly to `main`.

## Coding & Verification
- Follow existing architecture, coding standards, and conventions in this repository.
- Run the full build and test suite (`npm run build` / `dotnet test`) and fix any errors before pushing.

## Pull Request
- Push the branch using `$env:GIT_TERMINAL_PROMPT=0; git push -u origin <branch-name>`.
- Do NOT use the interactive MCP Pull Request form. Create the Pull Request directly via the terminal using:
  `gh pr create --base main --head <branch-name> --title "<pr-title>" --body "Closes #<number>"`
- Capture the resulting PR URL, post it as a comment on the issue via `gh issue comment <number> --body "Created PR: <pr-url>"`, and update the Project board card status to "In Review".   