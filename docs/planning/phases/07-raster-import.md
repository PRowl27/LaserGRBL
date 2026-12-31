# Phase 07 — Raster import

**Status:** pending. **Needs:** v0.1. Details can be adjusted to what v0.1 teaches.

## Objective

Turn an image into G-code with the original's line-to-line method and dithering, in **07A**. Vector outlines with Potrace
follow in **07B**, as a separate piece of work.

**Out of scope:** centerline tracing, Marlin and Smoothieware output, output for controllers without variable power, test
patterns.

## Decisions

- **Port the generator, replace the image library.** Reading and resizing use SkiaSharp. Everything after that works on a plain
  `byte[]` of gray values, in `Imaging`, and can be tested without images.
- **The original cannot serve as a reference on this Mac,** because its image library is missing. Expected results were
  derived from its source by hand.
- **The result is an ordinary `GrblFile`.** Preview, checks and job control stay the same.
- **`M4` is the default; the original uses `M3`.** `M4` adapts the power when the machine slows down at line ends. Phase 05
  requires laser mode, so `M4` always works. `M3` stays available.
- **No overscan at first,** as in the original. If v0.1 shows dark edges, add it as an option that is off by default.

## Source

| In `LaserGRBL/` | Contents |
|---|---|
| `GrblFile.cs:195-330` | Segments and number format |
| `GrblFile.cs:515-560` | `LoadImageL2L`: frame of the program |
| `GrblFile.cs:880-985` | `ImageLine2Line`, `OptimizeLine2Line` |
| `GrblFile.cs:990-1130` | `GetSegments`, `ExtractSegment`, `GetColor` |
| `RasterConverter/ImageTransform.cs` | Resize, gray, threshold, white |
| `RasterConverter/ImageProcessor.cs` | Order of the steps, limits |
| Dithering classes (Cyotek, MIT license) | 8 matrices and Random. Keep the license text. |
| `CsPotrace/`, `Clipper/` | 07B |

## 07A — Order of processing

1. **Read** with SkiaSharp: JPEG, PNG, BMP, GIF (first picture). Apply the EXIF orientation. The original does not: a difference to
   record.
2. **Size:** default 100 mm for the longer side; keep proportions. Pixels are `(int)(mm * lines per mm)`. Default 3 lines per mm,
   at most 20, and 50 with a warning. At most 22,000 × 22,000 pixels, otherwise lower the resolution and say so.
3. **Resize** with cubic resampling. The last bits differ from Windows, so do not compare them.
4. **Gray:** simple 0.333 each; by weight 0.333, 0.444, 0.222; optical 0.299, 0.587, 0.114 (default for color images); own values.
   Multiply by contrast, add `-(100 - brightness) / 100`, and limit to 0–255.
5. **White:** pixels within 5 of white on all channels become transparent.
6. **Either** dithering (black if gray < 128; default Floyd–Steinberg) **or** threshold (off by default) **or** grayscale.
7. **Flip** top and bottom.
8. **Power:** `v = (255 - gray) * alpha / 255`. 0 stays 0, otherwise `v * (max - min) / 255 + min`, in whole numbers.
9. **Lines:** horizontal (default), vertical or diagonal; in both directions, or one direction only.

The original's dithering never passes errors into column 0 and row 0 (`offsetX > 0 && offsetY > 0`). **Correct this** (`>= 0`)
and record it: a visible seam on the left edge has no benefit.

### Expected result, worked out from the source

3 × 2 pixels, 1 line per mm, horizontal, both directions, offset 0, `M3`, F1000, power 0 to 1000. After flipping, the bottom row is
white, black, black, and the top row is black, white, white:

```
G0 X0 Y0 F1000
M3 S0
G0 X1 Y0 S0
G1 X3 S1000
S0
G0 X1 Y1 S0
G1 X0 S1000
M5
```

Write further cases by hand in the same way: one pixel; all white (`G0 X0 Y0 F1000`, `M3 S0`, `M5` and no burn); vertical; one
direction; min power 100. Numbers have at most 3 decimals and always a point. Format through `decimal`: .NET 11 writes and rounds
`double` differently from the original (`PORTING_AUDIT.md` §12).

### Dialog

Preview on the left with the dithered picture, settings on the right: size, resolution, mode, brightness, contrast, direction, speed
(1000), power min and max (0 and `$30`, or 1000 if not connected), `M3` or `M4`, offset. Show size, number of lines and time. Compute
in the background; the newest settings win. Save the settings as defaults. Also new: **File → Save G-code.**

### Steps

1. Gray buffer and power. 2. Dithering with small matrices computed by hand. 3. Segments and lines, then the optimization.
4. Reading and resizing. 5. Dialog. 6. Save. 7. Run a generated program in the simulated GRBL. 8. Documents.

### Acceptance

- [ ] Hand-computed cases match exactly.
- [ ] For 200 random pictures, the burned area computed back from the G-code equals the input pixel by pixel. This is the
      strongest test, because it does not depend on the original.
- [ ] Every generated program has 0 problems and passes in the simulated GRBL.
- [ ] 300 × 300 mm at 10 lines per mm: under 5 s and under 1 GB. Measured.
- [ ] The project owner has engraved a test picture under the hardware rules.

## 07B — Outlines and fills

- Port `CsPotrace` (GPL 2 or later, compatible). Replace its `Bitmap` input with the gray buffer, and its GDI+ output and
  `GraphicsPath.Flatten` with own code: flatten curves to 0.01 mm.
- Defaults: spots up to 2 pixels removed, corners not smoothed, optimization 0.2. Output `G1` and arcs `G2`/`G3` from biarcs.
- `Clipper` stays as managed source. Fills: horizontal, vertical, diagonal, grid, cross, zigzag, Hilbert, inset. Port one at a time.
- Order of paths: nearest neighbor in blocks of 2,048, inner paths before outer ones when cutting.
- Tests: a square and a circle with known area (within 1%), a ring (inner path first), an empty picture. Every arc has to pass
  `GrblCheck`.
