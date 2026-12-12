G21 G90 G18
G0 X7 Z6        ; X is a radius
G1 Z-3 F240     ; Cut a circular groove
G3 X6 Z-4 I-1 F120  ; Round the profile
G0 Z6
G0 X24
M30
