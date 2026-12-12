G90
G0 X-20 Y-12
G1 Z-10 F420    ; Drill first hole
G0 Z6           ; Retract

G0 X20 Y-12
G1 Z-10
G0 Z6

G0 X20 Y12
G1 Z-10
G0 Z6

G0 X-20 Y12
G1 Z-10
G0 Z6

G0 X0 Y20       ; Clear the holes
M30
