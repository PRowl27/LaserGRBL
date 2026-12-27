# Risk register

| Risk                              | Current mitigation                                                                 | Status     |
|-----------------------------------|------------------------------------------------------------------------------------|------------|
| Native dependency incompatibility | Verify architecture and bindings; evaluate managed alternatives where appropriate. | Unverified |
| Upstream divergence               | Preserve reference and document changes; prefer small migrations.                  | Open       |
| Protocol behavior regression      | Existing emulator, mocks and regression tests after verification.                  | Unverified |
| Physical machine safety           | Hardware isolation and human-gated validation.                                     | Open       |
| Cross-platform build mismatch     | Separate build, launch and runtime verification.                                   | Open       |
| Legacy UI coupling                | Audit source boundaries before choosing migration sequence.                        | Unverified |
| Dependency or licensing issues    | Verify packages, binaries, attribution and distribution requirements.              | Unverified |
| Agent overwriting user work       | Git status checks, focused branches and explicit approval for destructive actions. | Open       |

Update status, evidence and ownership as risks are investigated.
