G21 G90 G17
T3 M6           ; 8 mm drill

; Both ends use the same local setup
G81 X-18 Y-1 R2 Z-10 F360
X18
G80
G0 Z6

; Mill the central locating slot
T1 M6
G0 X-7 Y-1
G1 Z-5 F210
G1 X7 F480
G0 Z6
G0 X30 Y8
M30
