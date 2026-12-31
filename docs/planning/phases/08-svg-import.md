# Phase 08 — SVG import

**Status:** pending. **Needs:** v0.1. Independent of 07.

## Objective

Turn the outlines of an SVG drawing into G-code, in the right size and place, without burning anything that is not visible.

**Out of scope:** text (convert it to paths first), embedded pictures, fills, patterns, gradients, masks, animation.

## Decision: a new reader (R12)

The original's converter (`SvgConverter/GCodeFromSVG.cs`, from GRBL-Plotter, GPLv3) was run with small test files on 2026-12-31:

| # | Input | Original |
|---|---|---|
| 1 | Hidden groups or elements | **Are burned** |
| 2 | Points of up to 3 characters, such as `5,5` | Dropped without a message |
| 3 | Points separated only by spaces | Whole shape missing |
| 4 | Compact arcs, `a20 20 0 0110 10` | Import fails |
| 5 | `width="100%"` | Drawing 0.26 mm wide |
| 6 | `skewX`, `skewY` | Ignored |
| 7 | 10 groups inside each other | Import fails |
| 8 | Mirrored rounded rectangle, circle stretched in one direction | Wrong arcs |
| 9 | `viewBox` without size | 1 unit = 1 mm instead of 1 px |
| 10 | `<use>`, `<a>`, inner `<svg>` | Skipped without a message |
| 11 | Color filter with an element without `style` | Import fails |
| 12 | `<path>` without `d` | Import fails |

It also changes the drawing order: shapes, then paths, then groups. These faults come from the way it is built, so correcting it would
mean rewriting it. The original remains the reference for simple files, where both must agree. `SvgLibrary/` is not needed.

## Design, in `src/Imaging/Svg/`

1. **Read** with `XDocument`. Forbid DTD processing and external references. At most 50 MB, 100 levels, 1,000,000 elements.
2. **Size:** units px, mm, cm, in, pt, pc; 96 px per inch. `width` or `height` missing or in percent: take them from the `viewBox`, 1 unit =
   1 px. `preserveAspectRatio` as in the standard, default `xMidYMid meet`. Ask the user to confirm the size, always.
3. **Style:** `display`, `visibility`, `stroke`, `fill`, `stroke-width`, `opacity` from attributes, `style`, and simple `<style>` rules (element, class,
   id). Inherit where the standard does. `display:none` hides everything inside. `visibility:hidden` can be reversed further inside.
4. **Elements:** `svg, g, a, use, symbol, switch, path, rect, circle, ellipse, line, polyline, polygon`. `defs`, `clipPath`, `mask`, `marker` and
   `pattern` draw nothing themselves. Detect `use` loops.
5. **Transforms:** full 3 × 2 matrices, all six functions.
6. **Paths:** the complete grammar, including compact numbers (`1.5.5`, `1-2`), arc flags without spaces, and repeated commands. An error in a
   path: draw up to it, as the standard says, and report it.
7. **Curves:** apply the matrix first, then split into straight pieces of at most 0.01 mm deviation. Use `G2`/`G3` only for circles whose
   matrix keeps them circles; mirrored matrices swap the direction.
8. **Place:** flip Y, then move the lower left corner of the drawing or of the page to X0 Y0. The user chooses; default page, as in the
   original.
9. **Order:** as in the file. Option: nearest neighbor, inner paths before outer ones.
10. **Report** everything skipped, with count and name: "3 text elements were not imported. Convert them to paths."

**Output** as in the original: `M3 S0` (`M4` by default, see 07), and per path `S0`, `G0 X… Y…`, `S{power}`, `G1 X… Y… F…`; at the end `M5 S0`. Skip moves
under 0.001 mm.

## Expected results

Page 100 × 100 mm with `viewBox="0 0 100 100"`, power 500, F1000, `M4`:

| Input | Result |
|---|---|
| `<rect x="10" y="10" width="20" height="10"/>` | `G0 X10 Y90`, then X30 Y90, X30 Y80, X10 Y80, X10 Y90 |
| The same in a hidden group | Nothing |
| `<polyline points="0,0 5,5 10 0"/>` | X0 Y100, X5 Y95, X10 Y100 |
| `<path d="M10 10a20 20 0 0110 10"/>` | Ends at X20 Y80 |
| `<circle cx="50" cy="50" r="10"/>` with `scale(2,1)` | An ellipse 40 × 20 mm |
| `<rect …/>` with `skewX(45)`, x=0 y=0 w=10 h=10 | Corners X0 Y100, X10 Y100, X20 Y90, X10 Y90 |
| `<use>` that refers to itself | Message, no endless loop |
| Page `width="100%"`, `viewBox="0 0 96 96"`, rectangle over the whole page | 25.4 × 25.4 mm |

Compare simple files (rectangles, lines, paths with `M L H V C S Q T Z`) with recordings of the original, made with Mono: end points
within 0.001 mm, and the greatest distance between the two outlines at most 0.2 mm, the original's curve tolerance.

## Steps

1. Numbers, path grammar and arcs. 2. Matrices and units. 3. Tree and style. 4. Shapes. 5. Flattening. 6. Output. 7. Comparison with the
original. 8. Dialog: size, power, speed, passes 1, skipped elements, colors as a filter. 9. Files from Inkscape, Illustrator and Figma,
supplied by the project owner. 10. Documents.

## Acceptance criteria

- [ ] The 12 faults above each have a test with the right result.
- [ ] 100,000 random or damaged inputs cause no crash and no endless loop.
- [ ] Every result has 0 problems and passes in the simulated GRBL.
- [ ] The three real files have the right size, confirmed by the project owner.
