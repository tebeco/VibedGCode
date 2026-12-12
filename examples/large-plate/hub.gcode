G21 G90 G18
T6 M6           ; 3 mm turning tool

; Seal groove on the raised hub
G0 X10.5
G1 Z-3.5 F150
G0 Z6
G0 X0

; Stop the table and drill on axis
T7 M6           ; 3 mm pilot
G17 G81 X0 Y0 R2 Z-17 F360
G80
T8 M6           ; 10 mm center bore
G81 X0 Y0 R2 Z-16 F270
G80
G0 Z6
M30
