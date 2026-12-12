G21 G90 G17
T1 M6           ; 5 mm end mill

; Mounted on either long edge
; Y0 is halfway through the plate
G0 X-54 Y-1
G1 Z-5 F240
G1 X-34 F600
G0 Z6
G0 X-12
G1 Z-5 F240
G1 X12 F600
G0 Z6
G0 X34
G1 Z-5 F240
G1 X54 F600
G0 Z6

; Two blind holes between slots
T3 M6
G81 X22 Y-1 R2 Z-10 F360
X-22
G80
G0 Z6
G0 X0 Y8
M30
