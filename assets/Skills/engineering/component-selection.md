# Component selection heuristics

description: Engineering heuristics for choosing common parts: decoupling caps, pull-up/pull-down, LED resistors, regulators, MOSFETs, crystals, protection. Use when selecting or validating a component value/part for the design.

topics: component, selection, decoupling, pull-up, pull-down, led, regulator, mosfet, crystal, bypass, capacitor, protection

## Applicability
All numerical examples below are starting estimates, not normative requirements.
The exact device/reference design, operating corners and fabricator constraints govern.
Load engineering-design-basis for decisions; report assumptions and unresolved margins.


## When to use
The user asks "which value", "what part", "do I need a cap here", "is this the right regulator". Select values from engineering practice, then verify the part against its datasheet (abs max, derating, package, availability).

## Decoupling (bypass)
- 100 nF (0.1 uF) MLCC per digital IC power pin, placed as close as possible (under 2-3 mm from the pin).
- Add 1 x 1-10 uF bulk cap per 5-10 ICs, near the power entry / regulator output.
- Use X7R or X5R ceramic; avoid Y5V/Z5U (huge capacitance drop with voltage/temperature).
- For analog: 100 nF + 10 uF local; keep analog supplies separate from digital.

## Pull-up / pull-down
- I2C: calculate pull-ups from sink-current/VOL and rise-time/capacitance bounds using
  interface-design. Account for all parallel pull-ups and translator limits.
- Open-drain / open-collector: 10 kohm typical; 1-4.7 k for higher speed.
- MCU reset: 10 k pull-up to VDD, with 100 nF to GND (RC debounce).
- Switch inputs: 10 k pull-down (or pull-up to VDD for active-low with GND for active-high).

## Series termination and filtering
- Clock/signal series resistor: 22-33 ohm typical at the driver.
- RC filter on buttons/slow signals: 100 ohm + 100 nF (f ~ 16 kHz), or 1k + 100n (1.6 kHz).
- USB: use the exact controller and connector reference circuit. Series termination,
  ESD capacitance, VBUS capacitance and common-mode chokes are implementation-specific.

## Power
- Linear regulator: pick dropout < (Vin_min - Vout), e.g. LDO with 0.3 V dropout for 5->3.3 V is fine, for 3.3->3.0 V too tight. Add input/output caps per datasheet (1-10 uF + 100 nF).
- Buck converter: inductor value per the IC's datasheet formula (usually 2.2-10 uH for a few A), output cap with low ESR, feedback divider from the datasheet's values - never invent the divider (use the recommended 1% resistors).
- MOSFET: require an Rds(on) specification at the actual gate drive, not just Vgs(th)
  (threshold is measured at a small current and does not prove full enhancement).
  Check Vds/transient margin, SOA, switching losses, Rds(on) vs temperature, thermal
  resistance and the specified junction-temperature limit under the actual cooling conditions.

## Clocks / crystals
- 8-16 MHz fundamental crystal: load caps = 2 * (Cload - Cstray), Cstray ~ 3-5 pF. Cload from the crystal datasheet (commonly 18-20 pF -> caps ~30-33 pF).
- 32.768 kHz watch crystal: 6-12 pF load caps typical.
- Series resistor on the oscillator output when the datasheet shows one.

## LED
- Current-limiting resistor per LED (see electrical-calc). Indicator: 1-5 mA is enough for modern LEDs; 10-20 mA for brightness.
- Never parallel LEDs with one resistor (current hogging) - one resistor per LED.

## Protection
- Reverse polarity: series Schottky (drop) or series P-MOSFET (low loss), TVS on input.
- ESD: TVS on every external connector line; series resistor + clamp for MCU pins.
- Fuse: >1.25x normal load, slow-blow for inrush (capacitive) loads.

## Validation workflow
1. Compute/choose the value with the heuristics above.
2. Verify against the datasheet: absolute max ratings, derating (<80% voltage, <70% power), package, pinout, availability (web_search for the part + distributor stock).
3. Confirm the footprint (IPC-7351) matches the part you actually order.
4. Apply source-verified choices within the requested design scope. Ask only about
   unresolved requirements or material tradeoffs; never invent an MPN.

## Rules
- A recommended value is a starting point - the datasheet's typical application circuit wins over any heuristic.
- Never guess an MPN; find it (web_search, distributor) and verify the datasheet.
