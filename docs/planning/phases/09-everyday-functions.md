# Phase 09 — Everyday functions

**Status:** pending. **Needs:** v0.1. Each part is independent and is a phase of its own. Choose the order by what is missed most
after v0.1.

| Part | Contents |
|---|---|
| 09A | Live power and speed |
| 09B | Custom buttons, focus and blink |
| 09C | Windows package |
| 09D | Resume from a line, check without burning |

## 09A — Live power and speed

- Real-time bytes. Feed: `0x90` 100%, `0x91` +10, `0x92` −10, `0x93` +1, `0x94` −1. Rapid: `0x95` 100%, `0x96` 50%, `0x97` 25%. Power: `0x99` 100%,
  `0x9A` +10, `0x9B` −10, `0x9C` +1, `0x9D` −1.
- GRBL limits feed and power to 10–200%. The wanted value is reached with steps of 10, then 1. **Compare with `Ov:` in the status, not
  with what was sent.** Send the next step only when the status shows the previous one, or after 1 s.
- At the start of a job: 100% each, after telling the user. Phase 05 already warns.
- Tests: from 100 to 137 (+10 three times, +1 seven times); limits; a missing status; the simulated GRBL.

## 09B — Custom buttons, focus and blink

- A button has a name, an icon from a fixed set, a type (once, on/off, while pressed), and G-code with expressions in brackets, such as
  `G0 X[left+width/2]`. Names as in the original: `left right top bottom width height`, `$30` and other settings. Only `+ - * /`, parentheses and
  numbers.
- The evaluated text goes through `GrblCheck` and is shown before it runs for the first time.
- **Focus:** on `M3 S[$30*3/100]`, `G1 F1000`; off `M5 S0`, `G0`. **Blink:** the same with 10%. The laser stands still while it is on, so: a warning
  on every start, off automatically after 60 s, off when the window loses focus, the connection ends or anything else is started.
- `G1` without axes is needed because with `$32=1` the laser is on only in modes `G1`, `G2` and `G3`.
- Add `G90 G21` before the standard buttons. The original does not, so they move wrongly after a file that ended in `G91`.
- Storage: `buttons.json` next to the settings. The original's `.zbn` files are not read.
- **Hardware rule:** focus and blink need their own stages in the hardware test, on scrap.

## 09C — Windows package

- `win-x64`, self-contained, as ZIP. `SetThreadExecutionState` for keeping awake. Test with a virtual COM pair or on a real Windows
  computer supplied by the project owner; otherwise mark it experimental.
- Install next to the original without conflict: other name, other settings folder.

## 09D — Resume and check

- **Resume from a line:** start with the parser's state before that line: header, all modal words (`GetSettledModals`), units, offsets, F, and
  `G0` to the start position with the laser off, then `M3` or `M4` with S. Refuse if `PositionIsUncertain`. The user confirms the position first.
  Suggest the first line that was **not** answered, minus the moves in GRBL's buffer. The parser's positions, offsets and F are always in
  mm, so send them before restoring `G20`.
- **Test:** for 200 random lines of generated files, the path after resuming equals the rest of the original path in the simulated GRBL.
- **Check:** `$C`, send the file, `$C`. GRBL only parses and does not move. Leaving check mode restarts GRBL and clears the `G92` offset, so
  restore it as in Phase 05.
