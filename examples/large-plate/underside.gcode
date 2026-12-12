G21 G90 G17 G99
T3 M6           ; Finish holes from below

; Meet the eight bores from Mounts
G81 X-56 Y-23 R2 Z-10 F420
X-34
X34
X56
Y23
X34
X-34
X-56
G80
G0 Z6

; A shallow oval seating groove
T1 M6
G0 X-19 Y-13
G1 Z-3.5 F240
G1 X19 F780
G3 X19 Y13 J13
G1 X-19
G3 X-19 Y-13 J-13
G0 Z6
G0 X0 Y30
M30
