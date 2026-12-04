# Electrical calculations for board design

description: Formulas for common board-design calculations: trace resistance and voltage drop, RC filters, voltage dividers, LED current, impedance of microstrip/stripline, via current. Load when you need to compute or check an electrical value.

topics: calc, formulas, electrical, impedance, rc-filter, voltage-divider, led, resistance, microstrip, stripline, trace

## Applicability
All numerical examples below are starting estimates, not normative requirements.
The exact device/reference design, operating corners and fabricator constraints govern.
Load engineering-design-basis for decisions; report assumptions and unresolved margins.


## When to use
The user asks "compute", "how big", "what value", "does this drop too much" for resistors, capacitors, traces, vias, impedances. Do the math in the answer, show the numbers, and verify component values against E-series / datasheet limits.

## Trace resistance and voltage drop
- Copper resistivity: 1.68e-8 ohm*m at 20 C (0.0043 /C temperature coefficient).
- R = rho * L / A, A = width x thickness (m^2).
- Worked example: 1 oz (35 um) trace, 1 mm wide, 100 mm long:
  A = 35e-6 * 1e-3 = 3.5e-8 m^2; R = 1.68e-8 * 0.1 / 3.5e-8 = 0.048 ohm.
  At 1 A: drop = 48 mV. At 3 A: 144 mV. Good enough for most signals; for power use wider/plane.
- Rule of thumb: 1 oz copper sheet is ~0.5 mOhm per square. Squares = length/width;
  a 1 mm wide, 0.5 mm long segment is 0.5 squares (about 0.25 mOhm at 20 C).

## RC and filtering
- RC low-pass cutoff: f = 1 / (2 * pi * R * C).
  Example: R=1k, C=100n -> f = 1/(6.283*1e3*1e-7) = 1592 Hz.
- RC time constant tau = R*C; 5*tau to settle to ~1%.
- Decoupling rule of thumb: 100 nF per digital IC + 1 x 1-10 uF per 5-10 ICs, place next to the power pins, X7R/X5R MLCC preferred (low ESR).

## Voltage divider
- Vout = Vin * R2 / (R1 + R2). Pick the divider current ~10x the load current so the load does not sag the ratio.

## LED current
- R = (Vsupply - Vf) / I. Vf: red 1.8-2.2 V, green 2-3 V, blue/white 2.8-3.4 V; typical I = 10-20 mA.
- Example: 5 V supply, Vf=2 V, I=15 mA -> R = 3/0.015 = 200 ohm -> use 220 ohm (E24).

## Transmission-line impedance (FR4, Er ~ 4.2-4.5)
- Microstrip (trace over one plane): Z0 ~ 87/sqrt(Er+1.41) * ln(5.98*H / (0.8*W + T)).
  For 50 ohm on 1.6 mm FR4 (H=1.6 mm, T=35 um) the trace is ~3 mm wide - verify with a calculator, do NOT trust a single formula for high-speed.
- Stripline (trace between two planes): Z0 ~ 60/sqrt(Er) * ln(4*H / (0.67*pi*(0.8*W+T))).
- Differential pair (edge-coupled microstrip): spacing (edge-to-edge) roughly equals or slightly exceeds the trace width for ~100 ohm on 0.8 mm FR4. Always verify with a field solver / calculator (the formula is an approximation).
- Keep the reference plane unbroken under the trace (no slot), keep traces over solid ground.

## Via current and thermal
- A 0.4 mm drill via (35 um plating) carries ~1-2 A; use several parallel vias for 2+ A.
- Thermal relief: connect a plane to a pad via 3-4 short spokes (~0.25 mm) so soldering does not starve heat.

## Derating
- Resistors: use <70% of rated power continuous; capacitors: <80% of rated voltage (e.g. 25 V cap for 12 V rail is standard, 16 V is too tight for 15 V).

## Rules
- Show the formula and the substituted numbers in your answer - the user must be able to re-check.
- A formula result is an approximation; for impedance/signal-integrity always recommend a field-solver (Saturn PCB Toolkit, Altium impedance calculator).
