M3 S100
G1 F600
; relative end point
G91
G2 X5 Y5 I5 J0
G90
; helix
G2 X9 Y5 Z-1 I2 J0
; end point almost on the circle
G3 X5.004 Y5 I-2
; full circle with one axis
G2 X5.004 I2
; long and short way between the same points
G0 X5 Y5
G2 X8 Y8 I3
G0 X5 Y5
G3 X8 Y8 I3
M5
