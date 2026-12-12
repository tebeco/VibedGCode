G21 G90
T2 M6         ; Pilot drill, 3 mm
G81 X-20 Y-12 R2 Z-10 F420
X20
Y12
X-20
G80

T3 M6         ; Open out to 8 mm
G81 X-20 Y12 R2 Z-10 F420
X20
Y-12
X-20
G80
G0 X0 Y20 Z6
M30
