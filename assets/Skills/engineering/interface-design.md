# Digital, analog and external interface design

description: Design and check interfaces from actual voltage, timing, topology and protection requirements. Use for I2C, SPI, UART, USB, Ethernet, CAN, clocks, ADC inputs and external connectors.
topics: interfaces, i2c, spi, uart, usb, ethernet, can, adc, level-shifting
requires: engineering-design-basis
tools: sch_get_component, sch_list_nets, datasheet_fetch, pdf_find_text

## Workflow
1. Establish interface revision/mode, endpoints, direction, voltage domains, data/edge
   rates, cable/load, power sequence and connector pin/mating view from primary sources.
2. Compare VIH/VIL and VOH/VOL over worst-case supplies/load/temperature; check absolute
   maximum, injection/backpower currents and behavior while either endpoint is unpowered.
   A nominal 3.3 V label or a 5 V tolerant marketing claim is insufficient.
3. I2C/open-drain: size pull-ups from sink current/VOL and rise time with bus capacitance;
   Rmin=(Vpullup-VOLmax)/IOL, Rmax=trmax/(0.8473*Cbus) for a lumped RC approximation.
   Include parallel pull-ups, translators, rise-time accelerators and mode restrictions.
4. SPI/UART/clocks: inspect timing/edge rate, loading, stubs, return paths and termination
   at the actual driver. Do not insert a universal series resistor in every interface.
5. USB: verify exact controller/reference design, speed, connector orientation, CC/ID,
   power-role behavior and ESD capacitance. USB 2/3 and PCIe have different impedance and
   AC-coupling requirements. Never apply a generic 22-ohm resistor or VBUS capacitor rule.
6. Ethernet/CAN/RS-485: establish PHY/transceiver, topology, termination/bias, isolation,
   common-mode range, magnetics/chassis connection and cable protection as applicable.
7. Analog/ADC: check input range, acquisition settling, source impedance, RC bandwidth,
   reference drive/decoupling, common-mode range, noise and protection leakage.
8. External connectors: verify top/bottom/mating pin numbering, shields, ESD surge path,
   connector ratings and mechanical orientation. Load high-speed-design or power-design
   when PCB constraints matter; use actual datasheet limits rather than generic tables.

## Verification
Compare intended pin-to-net membership, configured ERC, actual constraints and layout.
Record calculations/source pages. DRC cannot prove protocol compliance or signal integrity.
