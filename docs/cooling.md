# Cooling

![Cooling: the curve in its editor, the cooler in 3D, and a strip for each fan below](screenshots/cooling.png)

## Curves

- **Graph:** speed by temperature. Drag a point, double-click to add one, right-click to remove it, or type the numbers under **Points**.
- **Mix:** the highest, lowest or average of other curves.
- **Flat:** one speed.
- **Shape** gives a curve a silent, balanced or performance form. **Tuning** sets how small and how short a change it ignores.

## Fans

Each fan has a strip: pick the curve it follows, or move the slider for a fixed speed. Click its name for the rest:

- name, location and airflow;
- minimum, start, stop and step limits;
- **Identify** stops the fan for 8 seconds so that you can see which it is (a pump runs at full speed instead);
- **Calibrate** finds where it stops and starts again, in about a minute, and sets the limits. Pumps are never calibrated;
- **Swap with…** exchanges two fans' settings.

**Profiles** keep whole sets of curves and fan settings. Temperatures can be renamed under **Sensors**.

## Graphics card fans

They're always shown and stay on **Automatic**: the card decides. Switch a fan to **RigControl** to give it a curve; the first time it
says what changes and asks. The card gets its fans back when RigControl stops.

## What keeps it safe

- A fan whose temperature sensor disappears goes to 100 %.
- Pumps never go below 50 %.
- On exit every fan goes back to the hardware's own control. NZXT controllers keep the last speed they were given, so they're set
  to 60 %.
- After a crash RigControl starts itself again. If it keeps crashing, it hands every fan back.
- While FanControl runs, RigControl leaves the fans alone.
