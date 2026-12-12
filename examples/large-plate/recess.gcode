G21 G90 G18
T5 M6           ; 6 mm turning tool

; Face an annulus around the hub
G0 X25 Z6
G1 Z-2 F240
G1 X18 F150
G0 Z2

; Blend both edges into the floor
G0 X25
G1 Z-2 F180
G3 X23 Z-4 I-2 F120
G1 X20
G3 X18 Z-2 K2
G0 Z6
G0 X0
M30
