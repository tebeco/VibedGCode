G21 G90 G17 G99
T2 M6           ; 3 mm pilots
G81 X-56 Y-23 R2 Z-16 F480
X-34
X34
X56
Y23
X34
X-34
X-56
G80
G0 Z6

; Enlarge in reverse order
T3 M6           ; 8 mm drill
G81 X-56 Y23 R2 Z-16 F420
X-34
X34
X56
Y-23
X34
X-34
X-56
G80
G0 Z6
G0 X0 Y0
M30
