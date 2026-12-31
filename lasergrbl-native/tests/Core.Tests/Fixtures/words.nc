G1 X10 Y20 F1000 S500
g1x11y21f1100
G01 X10.0 Y007
G1 X.5 Y-.5
G1 X5. Y+5
G1 X-0 Y-0.0
G 1 X 1 2 Y 3
G1   X10    Y20
G1 X1E3
M03 S0500
M3S600
T1 M6
X10 Y10
G1 (fast move) X11
G1 (a (nested) X9) X12
G1 (never closed X13
G1 X14 ; the rest is a comment (even X15)
(only a comment)
; only a comment
()
N10 G1 X15
/G1 X16
%
G92 X0 Y0
G4 P0.5
G38.2 Z-10 F50
$H
$$
$110=5000
$110 = 5000
$j=g91 x10 f1000
$N0=G21 (kept) ; kept
G10 L2 P1 X1 Y1 Z1
O100 Q5 X1
  G1 X17  
	G1 X18	
G1	X19	Y1
G1 X١
G1 X20 (è €)
