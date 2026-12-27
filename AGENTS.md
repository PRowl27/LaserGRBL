# LaserGRBL Native Port — Agent Instructions

## Purpose and priority

This repository is a maintainable cross-platform port of LaserGRBL, a Windows GUI for GRBL laser controllers. Primary target: native macOS Apple Silicon. Secondary target: Linux. Preserve Windows compatibility where feasible.

Read this file before making changes. It contains standing instructions, not the current task backlog.

Follow this file, then the user’s explicit task, the applicable phase plan, and accepted architecture decisions. If instructions conflict, stop and report the conflict rather than silently choosing. Do not treat proposed decisions or unverified audit findings as established facts.

## Required context

Before substantial work, read:

1.  `docs/planning/ROADMAP.md` for objectives and phase status.
2.  The applicable document under `docs/planning/phases/`.
3.  `docs/architecture/overview.md` and relevant ADRs under `docs/architecture/decisions/`.
4.  `docs/planning/PORTING_AUDIT.md` when working on migration or dependency compatibility.

Read `docs/testing/strategy.md` for testing and hardware-related work. Read `docs/development/building.md` before configuring the SDK or running builds.

If a referenced document or path is missing, report it. Do not invent its contents. Do not reread every document for a trivial task; load the relevant context.

## Engineering principles

- Prefer incremental migration over a wholesale rewrite.
- Preserve upstream behavior and reuse existing algorithms when verified suitable.
- Keep business logic, GRBL protocol, serial transport, imaging and UI concerns separated.
- Do not introduce platform-specific dependencies into shared code without documenting the reason.
- Preserve existing G-code compatibility and controller behavior unless explicitly approved otherwise.
- Treat Avalonia, target framework versions and dependency replacements as proposals until verified and accepted.
- Keep the original upstream reference untouched. Confirm its actual location and repository state before relying on it.
- Do not modify upstream reference files, submodule contents or unrelated code without explicit authorization.
- Preserve applicable licensing and attribution requirements.
- Avoid unnecessary dependencies and document the rationale for new ones.
- Prefer simple, maintainable solutions over speculative abstractions.
- Do not silently remove features or degrade behavior. Record intentional deferrals and compatibility gaps.
- Keep changes small, focused and independently reviewable.

## Source of truth and documentation

- `AGENTS.md`: stable agent instructions.
- `docs/planning/ROADMAP.md`: objectives, scope and phase status.
- `docs/planning/PORTING_AUDIT.md`: findings, evidence, dependencies and blockers.
- `docs/planning/MIGRATION.md`: progress, verification and handoffs.
- `docs/architecture/`: architecture and accepted decisions.
- Phase plans: scope, deliverables and acceptance criteria for each task.
- `docs/testing/strategy.md`: testing and physical hardware validation.
- `docs/development/building.md`: verified environment and commands.

Update the relevant documents when work changes their contents. Do not update `AGENTS.md` after every milestone. Modify it only when standing instructions materially change.

Separate verified observations, source-reported findings, assumptions and proposals. Record evidence for technical claims, including relevant file paths, commands and actual results.

## Build and testing

Use the commands in `docs/development/building.md` once verified. Never invent commands or claim a build or test passed without running it.

- Run the smallest relevant verification first, then broader checks appropriate to the change.
- Preserve and extend regression coverage for migrated behavior.
- Use the existing GRBL emulator where verified suitable; use mocks where necessary.
- Test protocol changes without physical hardware by default.
- Record unavailable platforms, skipped tests, failures and reasons.
- Do not mark cross-platform compatibility as verified solely because cross-compilation succeeded.
- Do not mark a milestone complete solely because code was written.

For documentation-only tasks, verify paths, links and consistency; do not require unrelated builds.

## Hardware safety

- Never connect to, discover through active probing, or operate physical hardware without explicit approval.
- Never automatically execute generated G-code against a physical machine.
- Never send motion, homing, laser activation or machine configuration commands to physical hardware without explicit human authorization and an approved validation plan.
- Use mocks or an emulator for automated tests. Confirm the endpoint is simulated before sending commands.
- Do not weaken safety checks or suppress machine errors.
- Physical validation is a separate, human-gated activity. Report what was and was not verified.

These instructions are not a technical security boundary. Keep physical hardware disconnected or otherwise isolated during autonomous work.

## Git workflow

- Inspect `git status` and the active branch before modifying files.
- Use focused branches and small logical commits when authorized.
- Preserve existing user changes. Never overwrite, discard, reset or clean them without explicit approval.
- Do not modify unrelated files or reformat the entire repository.
- Do not force-push, rewrite shared history, merge pull requests or create releases without explicit approval.
- Do not assume permission to push, open pull requests or commit; follow the user’s requested workflow.
- Review `git diff` before committing or reporting completion.
- Keep upstream synchronization practical; document intentional divergence.
- Stop at the assigned milestone. Do not automatically begin the next phase.

## Completion and handoff

A task is complete only when its acceptance criteria have been met or any unmet criteria are explicitly reported.

For each substantial task, report:

1.  What changed and why.
2.  Files modified.
3.  Commands executed and results.
4.  Tests passed, failed or not run.
5.  Assumptions, blockers and remaining risks.
6.  Documentation updated.
7.  Recommended next step.

Do not claim completion of an unverified capability. If a blocker prevents progress, document the blocker and propose the smallest useful next action.
