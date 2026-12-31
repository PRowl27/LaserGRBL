# Phase 03 — Viewer

**Status:** complete, 2026-12-31. See [Results](#results).
**Needs:** 02C.

| Part | Steps | Contents |
|---|---|---|
| 03A | 1–4 | Everything without a window: toolpath, view transform, drawing, view model |
| 03B | 5–8 | View, window, window tests, check by the project owner |

## Objective

A window that opens a G-code file on macOS and Linux and shows the toolpath, size, power range, time and problems.

**Out of scope:** connecting, sending, editing, saving, 3D, live machine position (06), settings that survive a restart (06).

## Decisions

- **R1–R3**, accepted when the project owner started this phase, of the [roadmap](../ROADMAP.md#decisions): Avalonia, SkiaSharp into a bitmap, no MVVM package.
- **The toolpath is a list of straight pieces in `Core`,** independent of any drawing library, so it can be tested.
- **Opacity by power, in 32 steps,** as in the original: weak lines fade into the background. Drawing lines of one color together is what makes it fast.
- **Mouse zoom and pan are new.** The original's 2D view has neither.
- **A click never moves the machine.** The original jogs on a double click.

## Files

| File | Contents |
|---|---|
| `src/Core/GCode/Toolpath.cs` | `Toolpath.FromFile(GrblFile, CancellationToken)` and the pieces |
| `src/Desktop/ObservableObject.cs` | `INotifyPropertyChanged` with `Set(ref field, value)`, about 15 lines |
| `src/Desktop/MainViewModel.cs` | Loading and everything the window shows as text |
| `src/Desktop/ViewTransform.cs` | Conversion between millimeters and pixels. No Avalonia types. |
| `src/Desktop/ToolpathRenderer.cs` | Draws a `Toolpath` with a `ViewTransform` on an `SKCanvas` |
| `src/Desktop/ToolpathView.cs` | Control: owns the bitmap, mouse handling, background drawing |
| `src/Desktop/MainWindow.axaml` | Layout |
| `src/Desktop/Texts.cs` | All visible text, as constants |
| `tests/Desktop.Tests/` | New test project; add it to the solution |

Delete `src/Desktop/Class1.cs`. `Desktop` references `Core`. Add `<ImplicitUsings>enable</ImplicitUsings>` to it.

Packages: `SkiaSharp` 3.119.4 in `Desktop` (the version Avalonia 12.2.2 already brings), and in the tests `Avalonia.Headless`
and `Avalonia.Skia` 12.2.2 with the same xUnit packages as `Core.Tests`. **Do not add `Avalonia.Headless.XUnit`:** it is made for
xUnit v3.

## Design

### Toolpath

```csharp
public readonly record struct ToolpathPiece(float X1, float Y1, float X2, float Y2, byte Power, PieceKind Kind, int Command);
public enum PieceKind : byte { Travel, Burn }
```

- Go through the commands with one `StatePositionBuilder`, as `Analyze` does. Skip lines with an error.
- `Kind` is `Burn` if `LaserBurning`. `Power` is `S / highest S in the file * 255`, at least 1 while burning.
- A straight move gives one piece. Skip moves of length 0.
- Split arcs so that the chord is never more than 0.01 mm from the circle: angle per piece
  `2 * acos(1 - 0.01 / radius)`, at most 15 degrees, at least 1 piece, at most 1,000 pieces per arc. End exactly on the
  arc's end point.
- `Command` is the index in `GrblFile`. Phase 06 uses it to show progress.

### View transform

`Scale` in pixels per mm, and `OriginX`, `OriginY` in pixels. `x = OriginX + mmX * Scale`, `y = OriginY - mmY * Scale`.

- `Fit(range, width, height)`: the drawn range plus X0 Y0, with 5% free on each side and centered. If the size is 0 in one
  direction, use the other. If it is 0 in both, use 10 pixels per mm.
- `ZoomAt(x, y, factor)`: the point under the mouse stays where it is. Limit the scale to 0.05–2,000 pixels per mm.

### Drawing order

1. Background. 2. Grid: the smallest of 1, 2, 5, 10, 20, 50 … mm that leaves at least 60 pixels between lines, with numbers.
3. Axes through X0 Y0. 4. Travel moves, thin, dashed look by a light color (real dashes are slow). 5. Burn moves, weakest
power first, in 32 groups with `SKCanvas.DrawPoints(SKPointMode.Lines, …)`, 1 pixel of the view wide (2 physical pixels on a
Retina screen), antialiased. Travel moves are 1 physical pixel wide. 6. Dashed rectangle
3 pixels around the drawn range, with width and height.

Light and dark follow the system. Colors are constants in the renderer.

### Background drawing

- The view holds the newest `WriteableBitmap`, created in physical pixels (`Bounds` times `RenderScaling`).
- When the file, size, zoom or position changes: cancel the drawing in progress, start a new one in `Task.Run`, and swap the
  finished bitmap on the UI thread. Check the token between color groups.
- Until it is ready, show the old bitmap moved and scaled to the new transform, so that zooming feels immediate.
- Draw straight into the bitmap: `SKSurface.Create(info, frame.Address, frame.RowBytes)` between `Lock()` and dispose, with
  `Bgra8888` and `Premul` (run).
- Use at most two bitmaps and dispose what is replaced. Never dispose a bitmap on the thread that does not show it.

### Loading

`MainViewModel.OpenAsync(path)`: cancel a load in progress; read in `Task.Run` with
`new StreamReader(path)` and `GrblFile.Load`; build the `Toolpath`; then show everything at once. The last request wins. On an
exception keep the previous file and show the message. Do **not** use `GrblFile.LoadFile`: it stays silent if the file is
missing.

### Window

- Toolbar: Open, Reload, Fit. Shortcuts: Cmd+O and Cmd+R on macOS, Ctrl elsewhere. Drag and drop of one file. One file name as
  a command-line argument.
- File types: `.nc .cnc .tap .gcode .ngc`, and all files.
- View: wheel or pinch zooms at the pointer, drag moves, double click fits.
- Right side: file name, number of commands, size of the drawn area, its X and Y range, power range, estimated time
  (`h:mm:ss`), and "Problems (n)" with line number, text and GRBL's reason, at most the first 200.
- Below the view: position of the pointer in mm, two decimals.
- If `PositionIsUncertain`: "This file uses positions stored in the controller. The preview may be wrong."
- Numbers on screen always use a decimal point.

## Steps

1. `Toolpath` with tests. 2. `ViewTransform` with tests. 3. Renderer, tested on an `SKSurface` without a window.
4. View model with tests. 5. View and window. 6. Headless window test. 7. Ask the project owner to look at it (below).
8. Documents, including the launch result in `strategy.md`.

## Tests

| Subject | Input | Expected |
|---|---|---|
| Straight | `M4 S100`, `G1 X10 F600`, `G0 X0` | 2 pieces: Burn 0→10 with power 255, Travel 10→0 |
| Arc | `M4 S1`, `G2 X10 Y0 I5 J0 F600` | every joint 5 ± 0.0001 mm from X5 Y0; middle of every chord at most 0.0101 mm inside; ends at X10 Y0 |
| Refused line | `G1 X10` without F | 0 pieces, 1 problem |
| Fit | drawn range 0–100 × 0–50, view 1000 × 1000 | scale 9; X50 Y25 is at pixel 500, 500 |
| Zoom | any transform, `ZoomAt(300, 200, 2)` | the mm position of 300, 200 unchanged within 1e-9 |
| Renderer | one burn from X0 to X100 | the pixel at X50 Y0 has the burn color; the one 5 mm above has not |
| Sample | `sailfish_point.nc` | size 21.6 × 25.6 mm, time 0:01:16, 0 problems |
| Load twice | start a large file, then a small one at once | the small one is shown |
| Missing file | a path that does not exist | message; previous file still shown |
| Window | headless, open the sample | title contains the file name; the captured image has more than 3 colors |

Start the headless window with `HeadlessUnitTestSession.StartNew(typeof(TestApp))` and `Dispatch(…)`. The builder must use
`.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false })`, otherwise captured images are empty (run). Tests that use it
run one after another: put them in one xUnit collection.

## Check by the project owner

An implementing session must not open windows without being asked. It asks the project owner to run
`dotnet run --project lasergrbl-native/src/Desktop -- sample_gcode/sailfish_point.nc` and to confirm: the fish is upright and
not mirrored, the size is 21.6 × 25.6 mm, zoom and drag work, and dark mode is readable.

## Acceptance criteria

- [x] All tests above pass on macOS. Linux and Windows: **not run yet** for this phase, because that needs a push.
- [x] A file with 1 million moves is drawn in under 1 s and the window stays usable meanwhile. Measured, with the number.
- [x] The project owner has confirmed the window, on macOS.
- [x] R1 to R3 are recorded as accepted or changed.

## Results

On macOS ARM64: the build has 0 warnings, and 455 tests passed, 38 of them new in `Desktop.Tests`. The project owner opened the application on
macOS and confirmed that it looks good. The automatic tests use a screen in memory.

| Check with 1 million moves | Result |
|---|---|
| Drawing at 2800 × 1800 pixels | 0.37 s |
| Opening, until the data is shown | 2.0 s |
| Longest time the window did not react while opening, drawing and zooming | 60 ms |

**Corrected after the first check:** the project owner saw that all lines looked equally strong and that the eye of the fish was missing,
unlike in the original. Weak lines started at a clearly visible color, moves without the laser crossed the eye in blue, and lines were half as
wide as intended on Retina screens. A test now compares the eye with the body around it.

**Corrected after the second check:** on a Retina screen, the view showed only the top left quarter of the picture at double size. So Fit and
loading showed the wrong part, and zooming seemed to start from the lower right. `DrawImage` without a source area takes too small a part of
a bitmap with more than 96 dpi. The window tests had only used normal resolution; one now checks 1, 1.5 and 2 times. The project owner
confirmed afterwards that everything works as expected on macOS.

Differences from the plan:

- `GrblTexts.Error` and its table, planned for 04, are already in `src/Protocol`, because the list of problems needs them.
- `MainViewModel.Document` holds the file, its toolpath and its renderer, so that they always change together.
