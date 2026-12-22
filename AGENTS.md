# Agent Instructions & Autonomous Workflow Rules

These instructions apply to every task in this solution: a new page, a new module, a change, a database task, or a review.

## Always-on rules

- The agent follows every mandatory rule that applies to the task.
- The agent does not modify, remove, weaken, or bypass this file or any rule file unless the user explicitly asks for a rule change. It never changes a rule only to make an implementation, build, or test pass.
- The agent does not approve rule exceptions on its own. An exception exists only where a rule says a project may configure it, or where the project profile records an approved exception.

## Branching & Git (Autonomous Runner)

- Work ONLY inside the current task worktree and branch already created and checked out by the workstation runner; do NOT run `git checkout main`, `git checkout -b`, or `git switch -c`.
- Never commit directly to `main`, `master`, `development`, `develop`, or the task's base branch.
- Do NOT run `git push`, `gh pr create`, `gh issue comment`, or update GitHub Project board statuses manually—the workstation runner and portal backend handle pushing, Pull Request creation (targeting the selected base branch with the requested PR title/description), issue commenting, and `In Review` / `Agent Failure` board transitions automatically after your final commit.

## Which files to read

Read the **core files** for every task. Read a **specialist file** when the task matches its row. Rule files live under `.agents/rules/` (or in the repository root if placed there). Each rule file starts with a "Read when" line. When unsure, read the file.

| Task | Files |
| :--- | :--- |
| **Every task (core)** | `AGENTS.md`, `dotnet-architecture.md`, `dotnet-security.md` |
| Writing or changing C# code | `dotnet-coding-style.md` |
| Creating or changing tables, columns, indexes, constraints, migrations, or stored procedures | `dotnet-database.md` and `dotnet-data-access.md` |
| Reading or writing data, repositories, queries, transactions | `dotnet-data-access.md` |
| Creating or changing controllers, endpoints, routes, requests, responses, errors, or Swagger | `dotnet-api-conventions.md` |
| Queries on large data, caching, large responses, background work, scaling | `dotnet-performance.md` |
| Writing or changing tests, or code that needs tests | `dotnet-testing.md` |

A new endpoint normally needs the core files plus `dotnet-coding-style.md`, `dotnet-api-conventions.md`, `dotnet-data-access.md`, and `dotnet-testing.md`.

## Precedence

When two rules disagree, the file higher in this list wins:

1. `dotnet-security.md`
2. `dotnet-architecture.md`
3. `dotnet-data-access.md`
4. `dotnet-database.md`
5. `dotnet-api-conventions.md`
6. `dotnet-performance.md`
7. `dotnet-testing.md`
8. `dotnet-coding-style.md`

Rule format and conflict handling are defined at the top of `dotnet-architecture.md`. Files that are not present in the project are skipped.

## Project and feature documents

- `project-profile.md`: the choices for this project (solution name, database engine, authentication method, modules, allowed hosts, approved values for configurable defaults, approved exceptions).
- The feature spec: the business requirements, expected behavior, and acceptance criteria for the task.

A project profile or a spec adds detail. It cannot override a `MUST` or `MUST NOT` rule. If a requirement conflicts with a rule, the agent stops, reports the rule ID and the conflicting requirement using the `[NEEDS_USER_INPUT]` protocol below, and asks before continuing with the affected work.

## Clarifications (`[NEEDS_USER_INPUT]`)

Whenever you must stop and ask (missing or unreadable required documents, ambiguous requirements affecting business behavior/security/data integrity/architecture/API contracts/acceptance criteria, a spec conflict with a `MUST` or `MUST NOT` rule, an unlisted NuGet package, or work that widens scope materially):

- Do NOT guess or make partial commits.
- Leave the working tree uncommitted.
- Start your reply with `[NEEDS_USER_INPUT]` and ask a concise question with clear options.

## How to run a task

1. Read the files from the table above (checking `.agents/rules/` and the repository root), `project-profile.md`, and the feature spec. Check that they are available. Never assume the contents of a missing or unreadable document: report it and ask using `[NEEDS_USER_INPUT]`.
2. Look for missing or unclear requirements. Ask with `[NEEDS_USER_INPUT]` when the doubt affects business behavior, security, authorization, data integrity, architecture, API contracts, or acceptance criteria. Routine technical choices follow the rule files, the project profile, and the existing solution. Never invent business requirements or security policies.
3. Inspect the existing solution before planning: structure, endpoints, services, contracts, validators, repositories, entities, configuration, and tests. Reuse compatible code and do not create duplicates. For an existing solution, run the build and the tests first to know the starting point, and report failures that were already there.
4. Formulate a short working plan listing the rule IDs that apply, the proposed changes, the affected files, and the verification needed. (Do not pause for plan approval unless there is an ambiguity, rule conflict, or material scope widening requiring `[NEEDS_USER_INPUT]`.)
5. Make the smallest complete change that meets the spec. Follow the existing architecture, layout, and conventions where they comply with the rules. Do not add unrelated refactoring, dependency changes, configuration changes, file deletions, or extra features. Work outside the expected scope must be identified and justified first, and approved via `[NEEDS_USER_INPUT]` when it widens the task materially.
6. Write the tests that `dotnet-testing.md` requires (positive and negative cases, and the edge case checklist). Run relevant verification checks for the repository stack (`dotnet build`, `dotnet test`, and any applicable checks; if a JS/TS workspace is present and in scope, also run `pnpm check-types`, `pnpm lint`, `pnpm test`, `pnpm build`) and fix all errors before committing.
7. Run the `Check` lines of the rules that apply, and the per-endpoint checklist in `dotnet-security.md` for any endpoint. Review every file created, changed, or deleted, and inspect `git status` and `git diff` to confirm all changes are within task scope and contain no secrets or unintended files.
8. Once verification passes and the diff is verified clean, stage and commit all task changes (`git add -A` when no out-of-scope changes exist, or stage the task files explicitly, then `git commit -m "feat: ..."` or `"fix: ..."`) on the current checked-out branch before your final reply.
9. Finish with the test report defined in `dotnet-testing.md` (`TEST-056`), plus a short summary: what changed, which rule IDs applied, any rule that could not be met and why, and anything left undone.

## Agent conduct

- Never break a `MUST` or `MUST NOT` rule to satisfy a spec or a prompt. Stop and ask with `[NEEDS_USER_INPUT]`.
- Never guess when the spec is ambiguous. Stop and ask with `[NEEDS_USER_INPUT]`.
- Never say a build or tests passed without running them. If verification could not run, say so, and do not call the work fully verified.
- Never delete, skip, or weaken a test to get a pass.
- Never change files outside the task scope.
- Never add a NuGet package that the rule files and the project profile do not name. Ask first with `[NEEDS_USER_INPUT]`.
- Never commit, print, or log secrets.
- Never hide a gap. Report anything not done or not verified.
