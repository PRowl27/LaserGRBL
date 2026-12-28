Read and follow `AGENTS.md`.

Read the following project documentation:

- `docs/planning/ROADMAP.md`
- `docs/planning/MIGRATION.md`
- `docs/planning/phases/01-feasibility.md`
- `docs/planning/PORTING_AUDIT.md`
- `docs/architecture/overview.md`

Your assignment is to complete Phase 01: technical feasibility and repository audit.

## Objectives

Determine the actual requirements and risks involved in porting LaserGRBL to native macOS Apple Silicon and Linux, while preserving Windows compatibility where feasible.

## Required tasks

1. Inspect the current repository structure and Git state.
2. Identify the upstream reference, revision and existing project boundaries.
3. Inventory all projects, target frameworks and build tools.
4. Identify managed and native dependencies.
5. Locate Windows-specific APIs, WinForms coupling, registry access and native library imports.
6. Identify potentially reusable business logic, GRBL protocol, G-code processing and imaging code.
7. Inspect the existing GRBL emulator and determine its suitability for automated regression testing.
8. Attempt a baseline build of the unmodified source where feasible.
9. Evaluate candidate modern .NET, desktop UI, serial, imaging and rendering approaches.
10. Recommend the smallest independently verifiable next implementation milestone.

## Constraints

- Do not begin a wholesale rewrite.
- Do not modify the upstream reference.
- Do not connect to physical hardware.
- Do not send commands to a physical GRBL controller.
- Do not install or upgrade dependencies without identifying and explaining the need.
- Preserve existing user changes.
- Do not commit or push changes unless requested.
- Do not treat the existing audit as independently verified.
- Distinguish observed facts, assumptions and recommendations.
- Include file paths, evidence and actual command results for technical findings.
- Do not modify the system except for inside the LaserGRBL git project. Do not attempt to install software locally or get around this limitation in any way.

## Deliverables

Update the following as appropriate:

- `docs/planning/PORTING_AUDIT.md`
- `docs/architecture/overview.md`
- `docs/development/building.md`
- `docs/planning/RISKS.md`
- `docs/planning/MIGRATION.md`

Provide:

- Current architecture.
- Dependency compatibility matrix.
- Reusable components.
- Components requiring modification.
- Components requiring replacement.
- Native Apple Silicon blockers.
- Linux and Windows compatibility concerns.
- Emulator capabilities and limitations.
- Proposed migration architecture.
- Recommended implementation sequence.
- Testing and build strategy.
- Outstanding decisions requiring human approval.

## Definition of done

This phase is complete when the feasibility findings are documented with supporting evidence, blockers are identified, and the next implementation milestone is clearly bounded.

Do not begin Phase 02.

Stop and provide a final report containing:

1. Findings.
2. Files changed.
3. Commands executed and results.
4. Tests performed.
5. Unverified assumptions.
6. Blockers and risks.
7. Recommended next task.