G21 G90 G17
T4 M6           ; 8 mm end mill

; Left pocket, first level
G0 X-52 Y-6
G1 Z-4 F240
G1 X-42 F720
G3 X-42 Y6 J6
G1 X-52
G3 X-52 Y-6 J-6
G1 Y0
G1 X-42

; Clear the center then the wall
G1 Z-8 F240
G1 X-52 F600
G1 Y-6
G1 X-42
G3 X-42 Y6 J6
G1 X-52
G3 X-52 Y-6 J-6
G0 Z6

; Mirror the pocket on the right
G0 X52 Y-6
G1 Z-4 F240
G1 X42 F720
G2 X42 Y6 J6
G1 X52
G2 X52 Y-6 J-6
G1 Y0
G1 X42

G1 Z-8 F240
G1 X52 F600
G1 Y-6
G1 X42
G2 X42 Y6 J6
G1 X52
G2 X52 Y-6 J-6
G0 Z6
G0 X0 Y30
M30
